using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;

namespace LivingWorld.Simulation.Objects;

/// <summary>O que as peças de uma casa oferecem, achado uma vez por mobília: a lista de <see cref="HomeFurniture.Of"/> é a mesma enquanto a casa não muda, e o catálogo e as regras são fixos.
/// Quem escolhe o que usar, a hora do desgaste e a melhor cama leem daqui em vez de varrer peça por peça. Só cache: fora do estado, do save e do hash.</summary>
internal sealed class PieceIndex
{
    private static readonly ConditionalWeakTable<IReadOnlyList<HomePiece>, PieceIndex> All = new();

    private readonly IReadOnlyList<HomePiece> _pieces;
    private readonly ObjectCatalog _catalog;
    private readonly ConcurrentDictionary<string, (int Piece, ObjectUseDef Use, double Rate)[]> _raising = new(StringComparer.Ordinal);
    private Tuple<WearRules, (int Piece, WearItem Item)[]>? _runners;

    private PieceIndex(IReadOnlyList<HomePiece> pieces, ObjectCatalog catalog)
    {
        (_pieces, _catalog) = (pieces, catalog);
        var beds = new List<int>();
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Spot is not null && catalog.Find(pieces[i].Id) is { } descriptor && descriptor.UsePoints.Any(p => p.Action == (int)ActionType.Sleep)) beds.Add(i);
        Beds = [.. beds];
    }

    /// <summary>As camas postas, na ordem das peças.</summary>
    public int[] Beds { get; }

    public static PieceIndex Of(IReadOnlyList<HomePiece> pieces, ObjectCatalog catalog)
    {
        if (All.TryGetValue(pieces, out var known) && ReferenceEquals(known._catalog, catalog)) return known;
        known = new PieceIndex(pieces, catalog);
        All.AddOrUpdate(pieces, known);
        return known;
    }

    /// <summary>Os usos à vista das peças postas que sobem <paramref name="need"/>, na ordem das peças e do dado, com quanto sobem por hora. Dormir (a cama, o uso que delega à ação do motor) vale pela
    /// qualidade dela (#273).</summary>
    public (int Piece, ObjectUseDef Use, double Rate)[] Raising(string need) => _raising.TryGetValue(need, out var known) ? known : _raising[need] = Raisers(need);

    private (int, ObjectUseDef, double)[] Raisers(string need)
    {
        var found = new List<(int, ObjectUseDef, double)>();
        for (int i = 0; i < _pieces.Count; i++)
        {
            if (_pieces[i].Spot is null || _catalog.Find(_pieces[i].Id) is not { Uses: { } uses } descriptor) continue;
            foreach (var use in uses)
            {
                if (use.Hidden || use.Action is not null && use.Action != (int)ActionType.Sleep) continue;
                double rate = need == "sleep" && use.Action == (int)ActionType.Sleep ? 1 + 4 * BedQuality.Of(descriptor) : ObjectUsage.Raises(use, need);
                if (rate > 0) found.Add((i, use, rate));
            }
        }

        return [.. found];
    }

    /// <summary>#428: as peças postas que gastam pelo tempo ligado (<see cref="WearItem.Run"/>).</summary>
    public (int Piece, WearItem Item)[] Runners(WearRules rules)
    {
        if (_runners is { } known && ReferenceEquals(known.Item1, rules)) return known.Item2;
        var found = new List<(int, WearItem)>();
        for (int i = 0; i < _pieces.Count; i++)
            if (_pieces[i].Spot is not null && rules.Item(_pieces[i].Id) is { Run: not null } item) found.Add((i, item));
        _runners = new(rules, [.. found]);
        return _runners.Item2;
    }
}
