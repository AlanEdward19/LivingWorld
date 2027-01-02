using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Multiverse;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Api.World;

// Parte de SavedWorldLibrary: as linhas do tempo de um mundo salvo (#690, ADR-0068). Uma linha derivada é um ramo no arquivo da raiz.
public sealed partial class SavedWorldLibrary
{
    /// <summary>Avisado, com o <see cref="Gate"/> preso, depois de o mundo aberto ser gravado (o relógio do multiverso acompanha).</summary>
    public Action<Guid, WorldState>? Saved { get; set; }

    /// <summary>#985: o save do dia deste mundo começou, e ele ainda está no instante que se grava. Quando <see cref="Saved"/> avisar, já terá andado.</summary>
    public Action<Guid, WorldState>? Saving { get; set; }

    /// <summary>Por que o mundo aberto não pode ser trocado agora (há travessia ou simulação sob demanda em curso); nulo = pode.</summary>
    public Func<string?>? Moving { get; set; }

    /// <summary>Verdadeiro enquanto o mundo aberto espera uma travessia: o relógio dele não anda.</summary>
    public Func<bool>? Waits { get; set; }

    /// <summary>#870: quem joga está de partida deste mundo, que não anda mais até ele ir. Quem avança muitos dias de uma vez para aqui.</summary>
    public Func<bool>? Leaving { get; set; }

    /// <summary>#1466: o mundo aberto tem de ser gravado a cada dia, em qualquer ritmo: há outro universo no registro, que aprende (quem morreu longe, quem
    /// voltou) no dia de cada gravação. Sozinho, ele pode gravar mais espaçado.</summary>
    public Func<bool>? SavesEachDay { get; set; }

    /// <summary>#690: apagar este mundo perderia alguém ou algo que ele segura (nulo: não). Vale para o menu como para a rota do multiverso.</summary>
    public Func<Guid, string?>? Held { get; set; }

    /// <summary>#690: um mundo acabou de ser apagado.</summary>
    public Action<Guid>? Deleted { get; set; }

    /// <summary>#1585: faz de antemão as contas que a primeira leitura do mundo aberto faria (com o <see cref="Gate"/> e o relógio parado): quem entra não espera por elas.</summary>
    public Action<WorldState>? Warming { get; set; }

    /// <summary>#691: antes de trocar ou apagar um mundo, espera o trabalho curto que segura o arquivo dele (chamado sem o <see cref="Gate"/>).</summary>
    public Action? Settling { get; set; }

    /// <summary>#691: antes do save final, o trabalho em curso acaba: fechar nunca muda a história (chamado sem o <see cref="Gate"/>).</summary>
    public Action? Closing { get; set; }

    /// <summary>#691: um mundo salvo acabou de ser aberto pelo menu (chamado sem o <see cref="Gate"/>).</summary>
    public Action? Opened { get; set; }

    private void RefuseIfMoving()
    {
        if (Moving?.Invoke() is { } why) throw new WorldBusyException(why);
    }

    /// <summary>O contexto de quem mexe no mundo aberto por fora do relógio: os eventos vão para a história dele.</summary>
    internal TickContext ContextOf(WorldState world) => new(world, world.Rng, world.Scheduler, _sink);

    public SavedWorldInfo? Info(Guid id) { lock (Gate) return _info.GetValueOrDefault(id); }

    private Entry OpenLine(Guid id, SavedLine at)
    {
        var file = Open(at.FileId); // abre a raiz e, com ela, todas as linhas do arquivo
        if (_entries.TryGetValue(id, out var opened)) return opened;
        var line = Open(at.ParentId).Line.Child(new BranchId(at.Branch), at.DivergeTick, ColdOf(id));
        line.Kept = _info.GetValueOrDefault(id)?.Kept ?? [];
        var cold = ColdOf(id);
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
            FinishDailySave(wait: true); // #156: o save do dia que ainda se codifica também é um instante
            var line = Open(id).Line;
            var owners = _entries.ToDictionary(e => e.Value.Line, e => e.Key);
            return [.. line.Instants().Select(i => (i.Tick, owners[i.Owner]))];
        }
    }

    /// <summary>#1466: quantos instantes pedidos (<see cref="SaveToReturn"/>) um mundo guarda; o mais velho cede a vez.</summary>
    public const int KeptInstants = 5;

    /// <summary>#1466: grava o mundo aberto agora e guarda este instante da poda, para dar para voltar a ele quantos anos depois for. Devolve o instante;
    /// nulo se este mundo não tem linhas do tempo, e portanto a que voltar.</summary>
    public long? SaveToReturn(WorldState world)
    {
        lock (Gate)
        {
            Save(world);
            if (world.Multiverse is null) return null;
            long tick = world.CurrentDate.TotalHours;
            var info = _info[_current];
            long[] kept = [.. (info.Kept ?? []).Where(t => t != tick).TakeLast(KeptInstants - 1), tick];
            Open(_current).Line.Kept = kept;
            Store(info with { Kept = kept });
            return tick;
        }
    }

    private ColdTierPersistence? ColdOf(Guid id) => _directory is null ? null : new ColdTierPersistence(DatabasePath(id) + ".coldtier");

    /// <summary>Uma linha nova a caminho: de onde sai e os bytes desse instante. <paramref name="Mother"/> é como a mãe estava aberta então.</summary>
    public sealed record ForkPlan(Guid Owner, long Tick, Guid FileId, int Branch, string Intervention, string Name, SnapshotBlocks Blocks, BranchLine Mother,
        Func<Guid, ColdTierPersistence?> ColdOf)
    {
        /// <summary>Monta a linha e serializa o primeiro instante dela, sem banco. É a parte que demora: chame fora do <see cref="Gate"/>.</summary>
        public BuiltFork Build()
        {
            var restored = RestoredWorld.Fork(Blocks, new BranchId(Branch), Intervention);
            var cold = ColdOf(WorldIdentity.WorldIdFor(restored.World.Seed));
            var line = new BranchLine(Mother.Repository, new BranchId(Branch), Mother, Tick, cold);
            var runner = new PersistentWorldRunner(Mother.Repository, line.Branch, 24, cold, line);
            var world = runner.Adopt(restored);
            world.Rename(Name);
            return new BuiltFork(this, world, runner, line, cold, runner.Prepare(world, new BufferingWorldEventSink()));
        }
    }

    public sealed record BuiltFork(ForkPlan Plan, WorldState World, PersistentWorldRunner Runner, BranchLine Line, ColdTierPersistence? Cold, PreparedSnapshot First);

    /// <summary>Lê o que <paramref name="owner"/> tem gravado em <paramref name="tick"/> para abrir dali uma linha; nulo se não há. A mãe só é lida.</summary>
    public ForkPlan? PlanFork(Guid owner, long tick, int branch, string intervention, string name)
    {
        lock (Gate)
        {
            if (!_info.ContainsKey(owner)) return null;
            FinishDailySave(wait: true);
            var mother = Open(owner);
            return mother.Runner.Read(tick) is { } blocks
                ? new ForkPlan(owner, tick, _info[owner].Line?.FileId ?? owner, branch, intervention, name, blocks, mother.Line, ColdOf) : null;
        }
    }

    /// <summary>Grava a linha montada. Nulo se ela não pode mais nascer: a mãe regravou, podou ou fechou esse instante enquanto se montava (vale
    /// tentar de novo), ou a linha já existe.</summary>
    public SavedWorldInfo? AddFork(BuiltFork built)
    {
        lock (Gate)
        {
            FinishDailySave(wait: true); // a mãe pode ser o mundo aberto: a filha confere e grava sobre o que está no banco
            var (plan, world, first) = (built.Plan, built.World, built.First);
            var id = WorldIdentity.WorldIdFor(world.Seed);
            if (_info.ContainsKey(id) || !_info.ContainsKey(plan.Owner)) return null;
            var mother = Open(plan.Owner);
            if (!ReferenceEquals(mother.Line, plan.Mother) || mother.Runner.Read(plan.Tick) is not { } now
                || now.Record.CanonicalHash != plan.Blocks.Record.CanonicalHash || now.Record.BaseTick != plan.Blocks.Record.BaseTick
                || !(now.Record.Binary ?? []).AsSpan().SequenceEqual(plan.Blocks.Record.Binary) || !(now.Base ?? []).AsSpan().SequenceEqual(plan.Blocks.Base)) return null;
            mother.Line.Attach(built.Line);
            try
            {
                built.Runner.Commit(first);
                _entries.Add(id, new Entry(mother.Connection, mother.Context, mother.Repository, built.Runner, built.Cold, built.Line));
                Store(InfoOf(world, _info[plan.Owner]) with { Line = new SavedLine(plan.FileId, plan.Branch, plan.Owner, plan.Tick), Universe = null, Kept = null });
                Weigh(id, first.EventBytes);
                return _info[id];
            }
            catch
            {
                built.Line.Delete();
                throw;
            }
        }
    }

    /// <summary>Os bytes do último instante gravado de um universo parado (com <paramref name="ms"/>, do último até ali). Montar o mundo
    /// (<see cref="RestoredWorld.Of"/>) é com o chamador, fora do <see cref="Gate"/>.</summary>
    public SnapshotBlocks? ReadBlocks(Guid id, long? ms = null)
    {
        lock (Gate)
        {
            if (!_info.ContainsKey(id)) return null;
            // o último instante de um universo parado não depende do save do dia do aberto, que ainda se codifica: esperar por ele aqui prenderia o portão, e o mundo com ele
            if (ms is not null || _dailySave?.Info.WorldId == id) FinishDailySave(wait: true);
            if (ms is not { } until) return Open(id).Runner.Read();
            var instant = Instants(id).LastOrDefault(i => i.Tick * WorldMillis.PerHour <= until, (-1, default));
            return instant.Tick < 0 ? null : Open(instant.Owner).Runner.Read(instant.Tick);
        }
    }

    /// <summary>O universo parado <paramref name="id"/>, já montado, volta a ser gravado de onde estava.</summary>
    public void AdoptDormant(Guid id, RestoredWorld restored)
    {
        lock (Gate)
        {
            if (id == _current) throw new InvalidOperationException("o universo aberto não é lido do disco");
            Open(id).Runner.Adopt(restored);
            ApplyStoredName(id, restored.World);
            Adopted?.Invoke(id);
        }
    }

    /// <summary>#691: um universo parado foi montado do disco: outra cópia dele que ainda estivesse na memória já não vale. Chamado com o <see cref="Gate"/>.</summary>
    internal Action<Guid>? Adopted { get; set; }

    /// <summary>#691: <paramref name="world"/>, montado na memória, ainda é o que está salvo de <paramref name="id"/>?</summary>
    public bool IsSaved(Guid id, WorldState world)
    {
        lock (Gate) return id != _current && _info.ContainsKey(id) && Open(id).Runner.IsAt(world.CurrentDate.TotalHours);
    }

    /// <summary>O mundo gravado de um universo parado, montado à parte.</summary>
    public WorldState LoadDormant(Guid id)
    {
        var restored = RestoredWorld.Of(ReadBlocks(id) ?? throw new InvalidDataException("Mundo salvo sem snapshot."));
        AdoptDormant(id, restored);
        return restored.World;
    }

    /// <summary>Grava um universo parado. A serialização corre fora do <see cref="Gate"/>: só quem o simula conhece este mundo.</summary>
    public void SaveDormant(Guid id, WorldState world, BufferingWorldEventSink sink)
    {
        PersistentWorldRunner runner;
        lock (Gate)
        {
            if (id == _current) throw new InvalidOperationException("o universo aberto se grava por Save");
            runner = Open(id).Runner;
        }
        var ready = runner.Prepare(world, sink);
        lock (Gate)
        {
            runner.Commit(ready);
            Store(InfoOf(world, _info[id]) with { Line = _info[id].Line });
            Weigh(id, ready.EventBytes);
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
            Weigh(id, 0);
            return true;
        }
    }

    /// <summary>Troca o universo aberto por <paramref name="world"/>, já montado, vivido até a hora certa e gravado (<see cref="SaveDormant"/>). O de
    /// antes é gravado e sai da memória; pausa e velocidade seguem como estavam (atravessar não é abrir outro save).</summary>
    /// <param name="leaving">#691: o de antes acabou, e quem o faz acabar o grava ao lado: ele não é gravado aqui, e o que viveu desde o último save vai para este buffer.</param>
    /// <param name="news">O que o novo viveu antes de abrir e ainda não gravou.</param>
    public void Switch(Guid id, WorldState world, WorldHost host, WorldClock clock, BufferingWorldEventSink? leaving = null, BufferingWorldEventSink? news = null)
    {
        lock (Gate)
        {
            if (leaving is null) Save(host.Current);
            else
            {
                var since = leaving.DrainAll(); // o que ele viveu no fim vem depois do dia que ainda estava por gravar
                foreach (var evt in _sink.DrainAll().Concat(since)) leaving.Record(evt);
            }
            foreach (var evt in news?.DrainAll() ?? []) _sink.Record(evt);
            LetReadWhileWriting(id, Open(id)); // a travessia não passa por Restore
            _current = id;
            host.Replace(world, clock);
            RecordInfo(world);
            Saved?.Invoke(id, world);
            CloseIdleFiles();
        }
    }

    /// <summary>Quanto um universo ocupa em disco: instantes, arquivo frio e eventos. Lido do cartão, sem abrir o arquivo dele.</summary>
    public long BytesOf(Guid id) { lock (Gate) return _info.GetValueOrDefault(id)?.Universe?.Bytes ?? 0; }

    private void Weigh(Guid id, long newEventBytes)
    {
        var entry = _entries[id];
        var known = _info[id].Universe ?? new SavedUniverse();
        long events = known.EventBytes + newEventBytes;
        Store(_info[id] with { Universe = known with { EventBytes = events, Bytes = entry.Line.OwnBytes() + (entry.ColdTier?.FileSizeBytes ?? 0) + events } });
    }

    /// <summary>Os números já usados pelo multiverso de <paramref name="rootId"/>, no cartão da raiz: nunca voltam atrás.</summary>
    public void Mark(Guid rootId, long forks, long events)
    {
        lock (Gate)
        {
            if (!_info.TryGetValue(rootId, out var root) || _lostCards.Contains(rootId)) return;
            var known = root.Universe ?? new SavedUniverse();
            if (forks <= known.Forks && events <= known.Events) return;
            Store(root with { Universe = known with { Forks = Math.Max(forks, known.Forks), Events = Math.Max(events, known.Events) } });
        }
    }

    /// <summary>O arquivo de <paramref name="id"/> fica aberto enquanto alguém o simula (nulo: ninguém).</summary>
    internal void KeepOpen(Guid? id) { lock (Gate) _kept = id is { } kept ? _info.GetValueOrDefault(kept)?.Line?.FileId ?? kept : null; }

    private Guid? _kept;
    private HashSet<Guid> _held = [];

    /// <summary>#691: os arquivos destes ficam abertos até a próxima chamada: há mundos deles montados, à espera de abrir ou de acabar.</summary>
    internal void HoldOpen(params Guid?[] ids) { lock (Gate) _held = [.. ids.OfType<Guid>().Select(id => _info.GetValueOrDefault(id)?.Line?.FileId ?? id)]; }

    /// <summary>#691: espera o save do dia de <paramref name="id"/> (nulo = de qualquer mundo), se ainda se codifica, sem prender o <see cref="Gate"/> enquanto isso.</summary>
    internal void WaitDaySave(Guid? id = null)
    {
        while (true)
        {
            lock (Gate)
            {
                if (_dailySave is not { } save || (id is { } only && save.Info.WorldId != only)) return;
                FinishDailySave();
            }
            Thread.Sleep(2);
        }
    }

    /// <summary>Universo parado não segura arquivo aberto: sobra a ficha dele no catálogo.</summary>
    public void CloseIdleFiles()
    {
        lock (Gate)
        {
            if (_directory is null) return; // em memória o banco É a conexão
            var inUse = FileInUse;
            foreach (var (_, entry) in _entries.Where(e => e.Value.Line.Parent is null && e.Key != inUse && e.Key != _kept && !_held.Contains(e.Key)).ToArray()) CloseFile(entry);
        }
    }

    /// <summary>Apaga uma linha recém-aberta a que ninguém chegou, no meio da própria travessia (<see cref="Delete"/> a recusaria: há uma em curso).</summary>
    internal bool DropLine(Guid id)
    {
        lock (Gate) return id != _current && _info.GetValueOrDefault(id)?.Line is not null && DeleteLine(id) == 204;
    }

    private int DeleteLine(Guid id)
    {
        if (_info.Values.Any(w => w.Line?.ParentId == id)) return 409; // outra linha saiu desta: a base dela está aqui
        try { Open(id).Line.Delete(); }
        catch (Exception error) when (_unopenable.Contains(id)) { Tell(id, error); } // #1437: o arquivo não se lê; o ramo sai com ele, quando a raiz for apagada
        Forget(id);
        Deleted?.Invoke(id);
        return 204;
    }

    private void Forget(Guid id)
    {
        _entries.Remove(id);
        _info.Remove(id);
        _unopenable.Remove(id);
        _lostCards.Remove(id);
        _busy.Remove(id);
        if (_directory is null) return;
        File.Delete(MarkPath(id));
        File.Delete(Path.Combine(_directory, $"{id:D}.json"));
        File.Delete(DatabasePath(id) + ".coldtier");
    }

    private SavedWorldInfo InfoOf(WorldState world, SavedWorldInfo? previous) => new(
        WorldIdentity.WorldIdFor(world.Seed), world.Name, world.Seed, 0, world.CurrentDate.TotalHours,
        world.Npcs.Count(n => n.IsAlive) + world.Cities.Sum(c => c.AggregatePool.Count), _time.GetUtcNow(), world.PeriodId, world.CurrentDate.Year,
        previous?.Origin ?? PlayerOrigin, previous?.LastPlayedAtUtc, Universe: previous?.Universe, Kept: previous?.Kept);

    /// <summary>Grava a ficha sem marcar o mundo como o aberto (<see cref="Write"/> marca).</summary>
    private void Store(SavedWorldInfo info)
    {
        if (_directory is not null)
            WriteAtomic(Path.Combine(_directory, $"{info.WorldId:D}.json"), System.Text.Json.JsonSerializer.Serialize(info));
        _info[info.WorldId] = info;
    }
}

/// <summary>#690: o mundo aberto não pode ser trocado agora. A rota responde 409 com esta frase.</summary>
public sealed class WorldBusyException(string message) : InvalidOperationException(message);
