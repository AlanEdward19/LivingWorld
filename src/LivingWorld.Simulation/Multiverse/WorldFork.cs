using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>A identidade de uma linha nova, aplicada à árvore do snapshot da mãe antes de o mundo ser montado: ramo, seed e linhagem.
/// Tudo o mais (gente, casa, dívida, lembrança, sorteio em curso) é o da mãe naquele instante. A travessia que a mãe tinha pedida ou
/// em trânsito é ato dela, não da filha.</summary>
public static class WorldFork
{
    public static void Rewrite(JsonObject tree, BranchId branch, string intervention)
    {
        if (tree[nameof(WorldState.Multiverse)]?.Deserialize<MultiverseState>(WorldSnapshot.SnapshotJsonOptions) is not { } parent)
            throw new InvalidOperationException("Multiverse: o cenário deste mundo não liga o bloco");
        ulong motherSeed = tree[nameof(WorldState.Seed)].Deserialize<ulong>();
        long divergeMs = tree[nameof(WorldState.CurrentDate)].Deserialize<WorldDate>(WorldSnapshot.SnapshotJsonOptions).TotalMilliseconds;
        ulong seed = UniverseSeed.Branch(motherSeed, divergeMs, intervention);
        var lineage = UniverseLineage.ChildOf(parent.Lineage, motherSeed, divergeMs, intervention, seed,
            tree[nameof(WorldState.NextMemoryId)]?.GetValue<long>(), tree[nameof(WorldState.NextFactId)]?.GetValue<long>());
        tree[nameof(WorldState.Seed)] = JsonValue.Create(seed);
        tree[nameof(WorldState.BranchId)] = JsonSerializer.SerializeToNode(branch, WorldSnapshot.SnapshotJsonOptions);
        var child = new MultiverseState(parent.Rules, lineage, parent.Travelers.Select(Split).ToList(),
            parent.Absent.Select(a => a with { InTransit = null, Bound = null }).ToList(), nextCrossing: parent.NextCrossing, recollections: parent.Recollections, waiting: parent.Waiting,
            marks: parent.Marks, undated: parent.Undated, stays: parent.Stays, portals: parent.Portals, // a travessia em curso é da mãe, como a pedida: na filha a pessoa segue onde estava
            incursions: parent.Incursions?.Where(i => i.Over).ToList(), signatures: Signatures.Forked(parent.Signatures, motherSeed, seed, lineage), guardian: parent.Guardian, alteration: parent.Alteration); // a colisão em curso é da mãe com outro universo; a cicatriz já é do lugar
        tree[nameof(WorldState.Multiverse)] = JsonSerializer.SerializeToNode(child, WorldSnapshot.SnapshotJsonOptions);

        // o visitante presente passa a ser dois, e o daqui é a cópia; do que já partiu fica só o corpo, à espera de quem o deixou
        // quem é da mãe e já voltou para casa é daqui como qualquer morador: a casa dele passa a ser esta linha
        TravelerLink Split(TravelerLink link) => parent.Absent.Any(a => a.Home == link.Body) ? link
            : link.HomeSeed == motherSeed && link.SplitAt is null ? link with { HomeSeed = seed, HomeLineage = lineage }
            : link with { SplitAt = seed };
    }
}
