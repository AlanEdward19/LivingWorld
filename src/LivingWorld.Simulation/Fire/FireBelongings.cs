using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Fire;

/// <summary>#745: os móveis e os objetos da casa queimam com ela, na proporção do estrago. A peça que a loja vende sai da mobília (ou do depósito) com o valor contado e fica na lista
/// do que falta (<see cref="HomeEdit.Burnt"/>), que o plano de compras repõe; o objeto inventado guardado em casa também se perde. A peça que ninguém vende não tem como ser reposta:
/// é da construção, e volta com o conserto.</summary>
internal static class FireBelongings
{
    /// <summary>Leva <paramref name="part"/> de cada <paramref name="of"/> do que ainda resta na casa.</summary>
    internal static void Burn(WorldState world, ActiveFire fire, Building building, List<Household> homes, long part, long of)
    {
        if (homes.Count == 0) return;
        Furniture(world, fire, building, homes, part, of);
        foreach (var home in homes) Crafted(world, fire, home, part, of);
    }

    private static void Furniture(WorldState world, ActiveFire fire, Building building, List<Household> homes, long part, long of)
    {
        if (world.ObjectCatalog is not { Home: { } shop } catalog) return;
        // por posição na mobília; as do depósito vêm depois, com o número do pedido negativo
        var left = new List<(double Draw, int Piece, string Id, long Value)>();
        double Draw(int piece) => world.Rng.OneShot($"fire-goods:{fire.Id}:{piece}").NextDouble();
        var pieces = HomeFurniture.Of(building, catalog);
        int first = HomeFurniture.BaseCount(building, catalog);
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Spot is not null && shop.Item(pieces[i].Id) is { } item)
                left.Add((Draw(i), i, pieces[i].Id, i >= first && building.Edit!.Added[i - first].Paid is > 0 and var paid ? paid : item.Price));
        foreach (var parcel in building.Edit?.Parcels ?? [])
            if (parcel.Where == "depot" && shop.Item(parcel.Id) is { } item) left.Add((Draw(-1 - parcel.Seq), -1 - parcel.Seq, parcel.Id, parcel.Paid > 0 ? parcel.Paid : item.Price));
        long gone = left.Count * part / of;
        if (gone == 0) return;
        left.Sort(static (a, b) => a.Draw != b.Draw ? a.Draw.CompareTo(b.Draw) : a.Piece.CompareTo(b.Piece));
        foreach (var (_, piece, id, value) in left)
        {
            if (gone == 0) break;
            if (piece >= 0 && HomeCommands.Busy(world, building, piece)) continue; // alguém ainda está nela: vai no próximo décimo
            HomeCommands.Burn(world, building, catalog, piece, id, value, homes);
            fire.GoodsLost++;
            fire.GoodsValue += value;
            gone--;
        }
    }

    private static void Crafted(WorldState world, ActiveFire fire, Household home, long part, long of)
    {
        if (world.Invention is not { Items.Count: > 0 } ledger) return;
        var kept = ledger.ItemsOf(home.Id.Value).Where(i => !i.ForSale && !ledger.OutOfHouse(i.Id))
            .Select(i => (Draw: world.Rng.OneShot($"fire-crafted:{fire.Id}:{i.Id}").NextDouble(), i.Id)).Order().ToList();
        int gone = (int)(kept.Count * part / of);
        if (gone == 0) return;
        var burnt = kept.Take(gone).Select(k => k.Id).ToHashSet();
        ledger.Items.RemoveAll(i => burnt.Contains(i.Id));
        ledger.Touch();
        fire.GoodsLost += gone;
    }

    /// <summary>O que a casa lê no diário sobre o que perdeu; vazio se não perdeu nada.</summary>
    internal static string Told(ActiveFire fire) => fire.GoodsLost == 0 ? ""
        : (fire.GoodsLost == 1 ? " Queimou 1 peça da casa" : $" Queimaram {fire.GoodsLost} peças da casa") + (fire.GoodsValue > 0 ? $", no valor de {fire.GoodsValue}." : ".");
}
