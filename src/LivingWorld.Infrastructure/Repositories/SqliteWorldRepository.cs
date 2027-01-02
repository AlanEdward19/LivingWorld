using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.Records;
using LivingWorld.Simulation.Core;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Infrastructure.Repositories;

/// <summary>Implementação EF Core de <see cref="IWorldRepository"/>. Nenhum recurso
/// exclusivo de SQLite entra no mapeamento — trocar de provider é trocar a
/// connection string do <see cref="WorldDbContext"/>.</summary>
public sealed class SqliteWorldRepository(WorldDbContext context, bool resetOnTickZero = true) : IBranchRepository
{
    /// <summary>#156: o pool dos tipos do event log de cada branch, com a última linha que este repositório gravou. Reler o log inteiro
    /// a cada gravação custava mais a cada ano do mundo; se a última linha do banco não é a guardada (outro escritor), relê.</summary>
    private readonly Dictionary<long, (StringInternPool Pool, long Tick, int Sequence)> _kindPools = [];

    public void SaveSnapshotWithEvents(
        BranchId branch, long tick, string json, string canonicalHash, string volatileHash,
        IReadOnlyList<WorldEvent> events, byte[]? binary = null, long? baseTick = null)
    {
        // Tick zero representa a criação de um novo mundo no slot único. Snapshots mais altos
        // pertencem ao mundo anterior e, se sobreviverem, LoadLatest() os escolherá no próximo
        // boot em vez do mundo recém-criado.
        bool newWorld = tick == 0 && resetOnTickZero;
        if (newWorld)
        {
            context.Snapshots.RemoveRange(
                context.Snapshots.Where(s => s.BranchId == branch.Value && s.Tick > 0));
            context.EventLog.RemoveRange(
                context.EventLog.Where(e => e.BranchId == branch.Value));
        }

        // Upsert por (BranchId, Tick): `worldRepository` é um único DbContext de vida longa
        // (Program.cs), então re-salvar o mesmo tick — ex.: tick 0 de um mundo novo criado via
        // POST /worlds/create, mesma chave do snapshot inicial de bootstrap — colide na
        // identity map do EF antes mesmo de chegar no banco se sempre inserirmos. `Find` olha o
        // set rastreado em memória e o banco, então cobre os dois casos.
        var existing = context.Snapshots.Find(branch.Value, tick);
        if (existing is not null)
        {
            existing.Json = json;
            existing.CanonicalHash = canonicalHash;
            existing.VolatileHash = volatileHash;
            existing.Binary = binary;
            existing.BaseTick = baseTick;
        }
        else
        {
            context.Snapshots.Add(new WorldSnapshotRecord
            {
                BranchId = branch.Value,
                Tick = tick,
                Json = json,
                CanonicalHash = canonicalHash,
                VolatileHash = volatileHash,
                Binary = binary,
                BaseTick = baseTick,
            });
        }

        // o log do mundo anterior sai nesta mesma transação: o mundo novo começa o pool do zero
        var last = newWorld ? null : LastEventOf(branch);
        var kindPool = events.Count == 0 ? null : newWorld ? new StringInternPool() : KindPoolOf(branch, last);

        // O tipo é gravado como índice do pool na ordem de gravação e lido na ordem (tick, sequência): se um lote traz eventos
        // fora de ordem de tick, gravar na ordem de emissão faz a leitura atribuir índices a tipos errados. Ordenar por tick
        // (estável) antes de gravar mantém as duas ordens iguais.
        // #690: o mesmo tick pode receber um segundo lote (salvar, agir com o mundo parado e salvar de novo): a sequência continua
        var sequenceByTick = new Dictionary<long, int>();
        var onDisk = last;
        if (onDisk is { } stored)
        {
            sequenceByTick[stored.Tick] = stored.Sequence + 1;
            // evento anterior ao último gravado: recomeçar do 0 batia com os que já estão no tick dele, e o lote, recusado, voltava em todo save seguinte
            foreach (var some in events.Where(e => e.Tick < stored.Tick).Select(e => e.Tick).Distinct().Chunk(200))
                foreach (var row in context.EventLog.Where(l => l.BranchId == branch.Value && some.Contains(l.Tick))
                    .GroupBy(l => l.Tick).Select(g => new { Tick = g.Key, Sequence = g.Max(l => l.Sequence) }))
                    sequenceByTick[row.Tick] = row.Sequence + 1;
        }
        foreach (var evt in events.OrderBy(e => e.Tick))
        {
            int sequence = sequenceByTick.GetValueOrDefault(evt.Tick);
            sequenceByTick[evt.Tick] = sequence + 1;

            if (last is null || (evt.Tick, sequence).CompareTo((last.Value.Tick, last.Value.Sequence)) > 0) last = (evt.Tick, sequence);
            context.EventLog.Add(new EventLogRecord
            {
                BranchId = branch.Value,
                Tick = evt.Tick,
                Sequence = sequence,
                Kind = onDisk is { } end && evt.Tick < end.Tick ? EventLogKindEncoding.EncodeLate(evt.Kind.ToString()) : EventLogKindEncoding.Encode(evt.Kind.ToString(), kindPool!),
                Payload = evt.Payload,
                EventId = evt.EventId,
                CauseEventId = evt.CauseEventId,
                SourceSystem = evt.SourceSystem,
            });
        }

        // Uma chamada a SaveChanges = uma transação (rules/database-entities.md).
        try
        {
            context.SaveChanges();
            if (newWorld) _kindPools.Remove(branch.Value);
            if (kindPool is not null) _kindPools[branch.Value] = (kindPool, last!.Value.Tick, last.Value.Sequence);
        }
        catch
        {
            _kindPools.Remove(branch.Value); // os tipos novos do lote podem não ter chegado ao banco
            throw;
        }
        finally
        {
            // #156, #690: o contexto vive o processo inteiro: rastreado, cada bloco e evento gravado ficava em memória; e o lote recusado
            // voltaria, com tipos numerados por um pool que já não vale, junto da gravação seguinte
            context.ChangeTracker.Clear();
        }
    }

    public IReadOnlyList<long> SnapshotTicks(BranchId branch) =>
        context.Snapshots.Where(s => s.BranchId == branch.Value).OrderBy(s => s.Tick).Select(s => s.Tick).ToList();

    public IReadOnlyList<(long Tick, long? BaseTick)> SnapshotIndex(BranchId branch) =>
        [.. context.Snapshots.Where(s => s.BranchId == branch.Value).OrderBy(s => s.Tick).Select(s => new { s.Tick, s.BaseTick }).AsEnumerable().Select(s => (s.Tick, s.BaseTick))];

    public void DeleteSnapshots(BranchId branch, IReadOnlyList<long> ticks)
    {
        foreach (var some in ticks.Chunk(200)) context.Snapshots.Where(s => s.BranchId == branch.Value && some.Contains(s.Tick)).ExecuteDelete();
    }

    public long? LatestTick(BranchId branch) =>
        context.Snapshots.Where(s => s.BranchId == branch.Value).Max(s => (long?)s.Tick);

    public long SnapshotBytes(BranchId branch) =>
        context.Snapshots.Where(s => s.BranchId == branch.Value).Sum(s => (long)(s.Binary == null ? 0 : s.Binary.Length) + s.Json.Length);

    public void DeleteBranch(BranchId branch)
    {
        if (branch == BranchId.Root) throw new InvalidOperationException("a raiz não é um ramo apagável: apague o mundo");
        context.Snapshots.Where(s => s.BranchId == branch.Value).ExecuteDelete();
        context.EventLog.Where(l => l.BranchId == branch.Value).ExecuteDelete();
        context.ChangeTracker.Clear();
        _kindPools.Remove(branch.Value);
    }

    private StringInternPool KindPoolOf(BranchId branch, (long Tick, int Sequence)? last)
    {
        if (_kindPools.TryGetValue(branch.Value, out var kept) && last == (kept.Tick, kept.Sequence)) return kept.Pool;
        var pool = new StringInternPool();
        EventLogKindEncoding.SeedPool(
            pool,
            context.EventLog
                .Where(l => l.BranchId == branch.Value)
                .OrderBy(l => l.Tick)
                .ThenBy(l => l.Sequence)
                .Select(l => l.Kind));
        return pool;
    }

    private (long Tick, int Sequence)? LastEventOf(BranchId branch) =>
        context.EventLog.Where(l => l.BranchId == branch.Value)
            .OrderByDescending(l => l.Tick).ThenByDescending(l => l.Sequence)
            .Select(l => new { l.Tick, l.Sequence }).FirstOrDefault() is { } row ? (row.Tick, row.Sequence) : null;

    public WorldSnapshotRecord? LoadLatestSnapshot(BranchId branch) =>
        VersionedQuery.Latest(context.Snapshots.AsNoTracking(), s => s.BranchId == branch.Value, s => s.Tick);

    public WorldSnapshotRecord? LoadSnapshotAt(BranchId branch, long tick) =>
        VersionedQuery.Exact(context.Snapshots.AsNoTracking(), s => s.BranchId == branch.Value && s.Tick == tick);

    public IReadOnlyList<EventLogRecord> LoadEvents(BranchId branch)
    {
        var kindPool = new StringInternPool();
        var rows = context.EventLog.AsNoTracking()
            .Where(l => l.BranchId == branch.Value)
            .OrderBy(l => l.Tick)
            .ThenBy(l => l.Sequence)
            .ToList();

        var decoded = new List<EventLogRecord>(rows.Count);
        foreach (var row in rows)
        {
            decoded.Add(new EventLogRecord
            {
                BranchId = row.BranchId,
                Tick = row.Tick,
                Sequence = row.Sequence,
                Kind = EventLogKindEncoding.Decode(row.Kind, kindPool),
                Payload = row.Payload,
                EventId = row.EventId,
                CauseEventId = row.CauseEventId,
                SourceSystem = row.SourceSystem,
            });
        }

        return decoded;
    }

    public IReadOnlyList<EventLogRecord> LoadEventsWithCauses(BranchId branch, IReadOnlyCollection<string> kinds, int maxDepth, IReadOnlyCollection<long>? alsoCauses = null,
        long upToTick = long.MaxValue, long beforeEvent = long.MaxValue)
    {
        var whole = context.EventLog.AsNoTracking().Where(l => l.BranchId == branch.Value);
        var log = whole.Where(l => l.Tick < upToTick || (l.Tick == upToTick && (l.EventId == null || l.EventId < beforeEvent)));
        // O índice de cada tipo é a ordem da primeira vez que ele aparece por extenso: basta ler essas linhas para saber todos.
        var pool = new StringInternPool();
        EventLogKindEncoding.SeedPool(pool, whole.Where(l => !l.Kind.StartsWith(EventLogKindEncoding.InternedPrefix))
            .OrderBy(l => l.Tick).ThenBy(l => l.Sequence).Select(l => l.Kind));
        var stored = kinds.Concat(kinds.Select(EventLogKindEncoding.EncodeLate)).Concat(Enumerable.Range(0, pool.Count).Where(i => kinds.Contains(pool.Resolve(i))).Select(i => $"{EventLogKindEncoding.InternedPrefix}{i}")).ToList();

        var found = log.Where(l => stored.Contains(l.Kind)).ToList();
        var known = found.Where(l => l.EventId is not null).Select(l => l.EventId!.Value).ToHashSet();
        var wanted = found.Where(l => l.CauseEventId is not null).Select(l => l.CauseEventId!.Value).Concat(alsoCauses ?? []).Where(known.Add).ToList();
        for (int depth = 0; depth < maxDepth && wanted.Count > 0; depth++)
        {
            var next = new List<long>();
            // O log não tem índice por evento: a lista vai inteira num parâmetro só, e cada nível custa uma varredura, com 5 causas ou 80 mil.
            foreach (var cause in log.Where(l => l.EventId != null && EF.Parameter(wanted).Contains(l.EventId.Value)))
            {
                found.Add(cause);
                if (cause.CauseEventId is { } id && known.Add(id)) next.Add(id);
            }

            wanted = next;
        }

        foreach (var row in found) row.Kind = EventLogKindEncoding.Decode(row.Kind, pool);
        return found.OrderBy(l => l.Tick).ThenBy(l => l.Sequence).ToList();
    }

    // o resumo do ruído do dia (EventLogCompactor) é gravado com número 0: não é o primeiro evento de ninguém
    public long? FirstEventId(BranchId branch) => context.EventLog.AsNoTracking().Where(l => l.BranchId == branch.Value && l.EventId > 0)
        .OrderBy(l => l.Tick).ThenBy(l => l.Sequence).Select(l => l.EventId).FirstOrDefault();
}
