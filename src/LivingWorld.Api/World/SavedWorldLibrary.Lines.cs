using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Api.World;

// Parte de SavedWorldLibrary: as linhas do tempo de um mundo salvo (#690, ADR-0068). Uma linha derivada é um ramo no arquivo da raiz.
public sealed partial class SavedWorldLibrary
{
    /// <summary>Avisado, com o <see cref="Gate"/> preso, depois de o mundo aberto ser gravado (o relógio do multiverso acompanha).</summary>
    public Action<Guid, WorldState>? Saved { get; set; }

    /// <summary>O contexto de quem mexe no mundo aberto por fora do relógio: os eventos vão para a história dele.</summary>
    internal TickContext ContextOf(WorldState world) => new(world, world.Rng, world.Scheduler, _sink);

    public SavedWorldInfo? Info(Guid id) { lock (Gate) return _info.GetValueOrDefault(id); }

    private Entry OpenLine(Guid id, SavedLine at)
    {
        var file = Open(at.FileId); // abre a raiz e, com ela, todas as linhas do arquivo
        if (_entries.TryGetValue(id, out var opened)) return opened;
        var line = Open(at.ParentId).Line.Child(new BranchId(at.Branch), at.DivergeTick);
        var cold = _directory is null ? null : new ColdTierPersistence(DatabasePath(id) + ".coldtier");
        var entry = new Entry(file.Connection, file.Context, file.Repository, new PersistentWorldRunner(file.Repository, line.Branch, 24, cold, line), cold, line);
        _entries.Add(id, entry);
        return entry;
    }

    /// <summary>Os instantes a que dá para voltar a partir de <paramref name="id"/> (os da linha e, antes da divergência, os da mãe).</summary>
    public IReadOnlyList<(long Tick, Guid Owner)> Instants(Guid id)
    {
        lock (Gate)
        {
            if (!_info.ContainsKey(id)) return [];
            var line = Open(id).Line;
            var owners = _entries.ToDictionary(e => e.Value.Line, e => e.Key);
            return [.. line.Instants().Select(i => (i.Tick, owners[i.Owner]))];
        }
    }

    /// <summary>Abre uma linha nova do que <paramref name="owner"/> tem gravado em <paramref name="tick"/>. A mãe só é lida.</summary>
    public (SavedWorldInfo Info, WorldState World) Fork(Guid owner, long tick, string intervention, string name)
    {
        lock (Gate)
        {
            var mother = Open(owner);
            var fileId = _info[owner].Line?.FileId ?? owner;
            int branch = 1 + _info.Values.Where(w => w.Line?.FileId == fileId).Select(w => w.Line!.Branch).DefaultIfEmpty(0).Max();
            var line = mother.Line.Child(new BranchId(branch), tick);
            try
            {
                var opener = new PersistentWorldRunner(mother.Repository, line.Branch, 24, null, line);
                var world = opener.OpenFork(intervention, mother.ColdTier);
                var id = WorldIdentity.WorldIdFor(world.Seed);
                if (_info.ContainsKey(id)) throw new InvalidOperationException("esta ramificação já existe");
                world.Rename(name);
                var cold = _directory is null ? null : new ColdTierPersistence(DatabasePath(id) + ".coldtier");
                cold?.Save(world.ColdArchive.AllNpcSummaries, world.Calendar);
                _entries.Add(id, new Entry(mother.Connection, mother.Context, mother.Repository,
                    cold is null ? opener : new PersistentWorldRunner(mother.Repository, line.Branch, 24, cold, line), cold, line));
                var info = InfoOf(world, _info[owner]) with { Line = new SavedLine(fileId, branch, owner, tick) };
                Store(info);
                return (info, world);
            }
            catch
            {
                if (!_info.Values.Any(w => w.Line?.FileId == fileId && w.Line.Branch == branch)) line.Delete();
                throw;
            }
        }
    }

    /// <summary>O mundo gravado de um universo que não está aberto, montado à parte (o chamador o simula e devolve por
    /// <see cref="SaveDormant"/>).</summary>
    public WorldState LoadDormant(Guid id)
    {
        lock (Gate)
        {
            if (id == _current) throw new InvalidOperationException("o universo aberto não é lido do disco");
            var world = Open(id).Runner.LoadLatest() ?? throw new InvalidDataException("Mundo salvo sem snapshot.");
            ApplyStoredName(id, world);
            return world;
        }
    }

    /// <summary>O mundo de <paramref name="id"/> no último instante gravado até <paramref name="ms"/>, só para ler; nulo se não há.</summary>
    public WorldState? LoadAt(Guid id, long ms)
    {
        lock (Gate)
        {
            var instant = Instants(id).LastOrDefault(i => i.Tick * WorldMillis.PerHour <= ms, (-1, default));
            return instant.Tick < 0 ? null : Open(instant.Owner).Runner.LoadAt(instant.Tick);
        }
    }

    public void SaveDormant(Guid id, WorldState world, BufferingWorldEventSink sink)
    {
        lock (Gate)
        {
            if (id == _current) throw new InvalidOperationException("o universo aberto se grava por Save");
            Open(id).Runner.Snapshot(world, sink);
            Store(InfoOf(world, _info[id]) with { Line = _info[id].Line });
        }
    }

    /// <summary>Guarda um universo próprio recém-criado sem abri-lo. Falso se a seed já existe.</summary>
    public bool AddDormant(WorldState world)
    {
        lock (Gate)
        {
            if (Contains(world.Seed)) return false;
            var id = WorldIdentity.WorldIdFor(world.Seed);
            Open(id).Runner.Snapshot(world, new BufferingWorldEventSink());
            Store(InfoOf(world, null));
            return true;
        }
    }

    /// <summary>Troca o universo aberto por <paramref name="world"/>, já montado e vivido até a hora certa. O de antes é gravado e sai da
    /// memória; pausa e velocidade seguem como estavam (atravessar não é abrir outro save).</summary>
    public void Switch(Guid id, WorldState world, WorldHost host, WorldClock clock, BufferingWorldEventSink? arrivals = null)
    {
        lock (Gate)
        {
            Save(host.Current);
            Open(id);
            _current = id;
            host.Replace(world, clock);
            foreach (var evt in arrivals?.DrainAll() ?? []) _sink.Record(evt); // o que aconteceu ao chegar é da história de lá
            Save(world);
            CloseIdleFiles();
        }
    }

    /// <summary>Os fatos de um universo parado, lidos do último instante gravado sem montar o mundo.</summary>
    public IReadOnlyList<Fact> FactsOf(Guid id) { lock (Gate) return Open(id).Runner.ReadFacts(); }

    public long BytesOf(Guid id) { lock (Gate) return Open(id).Line.OwnBytes(); }

    /// <summary>Universo parado não segura arquivo aberto: sobra a ficha dele no catálogo.</summary>
    public void CloseIdleFiles()
    {
        lock (Gate)
        {
            if (_directory is null) return; // em memória o banco É a conexão
            var inUse = _info.GetValueOrDefault(_current)?.Line?.FileId ?? _current;
            foreach (var (id, entry) in _entries.Where(e => e.Value.Line.Parent is null && e.Key != inUse).ToArray())
            {
                foreach (var line in _entries.Where(e => ReferenceEquals(e.Value.Context, entry.Context)).Select(e => e.Key).ToArray()) _entries.Remove(line);
                entry.Context.Dispose();
                entry.Connection.Dispose();
            }
        }
    }

    private int DeleteLine(Guid id)
    {
        if (_info.Values.Any(w => w.Line?.ParentId == id)) return 409; // outra linha saiu desta: a base dela está aqui
        Open(id).Line.Delete();
        Forget(id);
        return 204;
    }

    private void Forget(Guid id)
    {
        _entries.Remove(id);
        _info.Remove(id);
        if (_directory is null) return;
        File.Delete(Path.Combine(_directory, $"{id:D}.json"));
        File.Delete(DatabasePath(id) + ".coldtier");
    }

    private static SavedWorldInfo InfoOf(WorldState world, SavedWorldInfo? previous) => new(
        WorldIdentity.WorldIdFor(world.Seed), world.Name, world.Seed, 0, world.CurrentDate.TotalHours,
        world.Npcs.Count(n => n.IsAlive) + world.Cities.Sum(c => c.AggregatePool.Count), DateTimeOffset.UtcNow, world.PeriodId, world.CurrentDate.Year,
        previous?.Origin ?? PlayerOrigin, previous?.LastPlayedAtUtc);

    /// <summary>Grava a ficha sem marcar o mundo como o aberto (<see cref="Write"/> marca).</summary>
    private void Store(SavedWorldInfo info)
    {
        if (_directory is not null)
            WriteAtomic(Path.Combine(_directory, $"{info.WorldId:D}.json"), System.Text.Json.JsonSerializer.Serialize(info));
        _info[info.WorldId] = info;
    }
}
