using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Records;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Population.Archive;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Infrastructure;

/// <summary>Um arquivo frio como está no disco e até que hora ele vale para quem lê (o da mãe, só até a divergência); nulo = ainda não gravado.</summary>
public sealed record ColdBlock(byte[]? Bytes, long UpToTick);

/// <summary>#690: os bytes de um instante gravado (o bloco, a base dele e os arquivos frios), lidos com o banco preso. Montar o mundo a
/// partir daqui (<see cref="RestoredWorld"/>) custa dezenas de vezes mais e não precisa de banco nem de trava.</summary>
public sealed record SnapshotBlocks(WorldSnapshotRecord Record, byte[]? Base, bool OnParent, IReadOnlyList<ColdBlock> Cold);

/// <summary>Uma gravação já serializada, à espera do banco. <paramref name="Instants"/>: a regra da poda naquele tick (nula sem o multiverso).</summary>
public sealed record PreparedSnapshot(long Tick, SnapshotWrite Write, long? BaseTick, IReadOnlyList<WorldEvent> Events, byte[]? Cold,
    WorldCalendar Calendar, InstantRules? Instants)
{
    /// <summary>Quanto os eventos desta gravação ocupam (texto e colunas fixas, aproximado).</summary>
    public long EventBytes => Events.Sum(e => 40L + e.Payload.Length + (e.SourceSystem?.Length ?? 0));
}

/// <summary>O mundo montado e a cadeia de diffs de onde a próxima gravação continua. Função pura dos bytes.</summary>
public sealed class RestoredWorld
{
    public required WorldState World { get; init; }
    internal SnapshotBase? Base { get; init; }
    internal long InheritedLimit { get; init; }
    internal long LastBlock { get; init; }
    /// <summary>Mortos que vieram do arquivo frio da mãe: a filha não os copia para o dela.</summary>
    internal IReadOnlySet<long>? InheritedCold { get; init; }

    /// <summary>Linha antiga (só JSON) pelo leitor JSON; linha nova pelo bloco binário e sua base. O hash canônico tem de bater com o
    /// gravado: base sobrescrita ou corrompida não passa calada.</summary>
    public static RestoredWorld Of(SnapshotBlocks blocks)
    {
        var record = blocks.Record;
        if (record.Binary is null)
        {
            var old = WorldSnapshot.Deserialize(record.Json);
            MisplacedPeople.Repair(old);
            return new RestoredWorld { World = old, InheritedCold = RestoreCold(old, blocks.Cold, long.MaxValue) };
        }
        var world = PositionalSnapshot.Decode(record.Binary, record.Tick, record.BaseTick, _ => blocks.Base, out var restored, out string? savedHash);
        // #175: o gravado com uma regra que já saiu confere-se como estava, antes da conversão
        if ((savedHash ?? WorldSnapshot.CanonicalHash(world)) != record.CanonicalHash)
            throw new InvalidDataException($"snapshot do tick {record.Tick} não reconstrói o hash canônico gravado");
        MisplacedPeople.Repair(world); // #1077: depois de conferir o hash gravado; mundo sadio não muda
        // base nova na próxima gravação quando o mundo veio de um diff: a cadeia não cresce sem fim a cada reabertura
        // (na linha derivada, o diff sobre a base da mãe continua sobre ela)
        return new RestoredWorld
        {
            World = world,
            Base = savedHash is null && (record.BaseTick is null || blocks.OnParent) ? restored : null, // convertido: recomeça com uma base completa
            InheritedLimit = blocks.OnParent ? Half(blocks.Base) : 0,
            LastBlock = blocks.OnParent ? record.Binary.Length : 0,
            InheritedCold = RestoreCold(world, blocks.Cold, long.MaxValue),
        };
    }

    /// <summary>Uma linha nova saída do instante gravado da mãe (ADR-0068). A primeira gravação dela é o diff da identidade nova.</summary>
    public static RestoredWorld Fork(SnapshotBlocks mother, BranchId branch, string intervention)
    {
        var record = mother.Record;
        if (record.Binary is null) throw new InvalidDataException("snapshot antigo, só JSON: salve o mundo antes de ramificar");
        var world = PositionalSnapshot.DecodeFork(record.Binary, record.Tick, record.BaseTick, _ => mother.Base,
            tree => WorldFork.Rewrite(tree, branch, intervention), out var motherBase, out bool converted);
        MisplacedPeople.Repair(world);
        var cold = RestoreCold(world, mother.Cold, record.Tick);
        return new RestoredWorld
        {
            World = world,
            Base = converted ? null : motherBase,
            InheritedLimit = Half(record.BaseTick is null ? record.Binary : mother.Base),
            InheritedCold = cold is null ? null : world.ColdArchive.AllNpcSummaries.Keys.ToHashSet(), // tudo o que ela sabe dos mortos veio da mãe
        };
    }

    private static long Half(byte[]? block) => Math.Max(1, (block?.Length ?? 0) / 2);

    /// <summary>Junta o arquivo frio da linha com o que ela herdou das de cima, menos quem ainda está no mundo dela (a mãe o arquivou depois da
    /// divergência). Devolve os herdados; nulo = não há arquivo frio.</summary>
    private static HashSet<long>? RestoreCold(WorldState world, IReadOnlyList<ColdBlock> cold, long upToTick)
    {
        if (cold.Count == 0) return null;
        HashSet<long> present = cold.Count == 1 ? [] : world.Npcs.Select(n => n.Id.Value).ToHashSet();
        var entries = new Dictionary<long, ColdTierArchive.NpcSummary>();
        var inherited = new HashSet<long>();
        for (int level = 0; level < cold.Count; level++)
        {
            if (cold[level].Bytes is not { } file) continue;
            long limit = Math.Min(upToTick, cold[level].UpToTick);
            foreach (var (id, person) in ColdTierPersistence.Parse(file, world.Calendar))
            {
                if (level > 0 && present.Contains(id)) continue;
                if ((limit == long.MaxValue || person.DeathDate is { } death && death.TotalHours <= limit) && entries.TryAdd(id, person) && level > 0) inherited.Add(id);
            }
        }
        world.RestoreColdArchive(entries);
        return inherited;
    }
}
