using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.Records;
using LivingWorld.Simulation.Core;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Infrastructure.Repositories;

/// <summary>Implementação EF Core de <see cref="IWorldRepository"/>. Nenhum recurso
/// exclusivo de SQLite entra no mapeamento — trocar de provider é trocar a
/// connection string do <see cref="WorldDbContext"/>.</summary>
public sealed class SqliteWorldRepository(WorldDbContext context, bool resetOnTickZero = true) : IWorldRepository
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
        var sequenceByTick = new Dictionary<long, int>();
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
                Kind = EventLogKindEncoding.Encode(evt.Kind.ToString(), kindPool!),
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

        // #156: o que já está no banco sai do contexto, que vive com o host: antes todo bloco e todo evento da vida do mundo ficavam na
        // memória, e cada SaveChanges os percorria.
        foreach (var entry in context.ChangeTracker.Entries().Where(e => e.Entity is WorldSnapshotRecord or EventLogRecord).ToList())
            entry.State = EntityState.Detached;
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
}
