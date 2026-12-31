using System.Globalization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>Um item do que a casa precisa ter: quantos precisa, quantos já tem no lugar, quantos já estão pagos e a caminho, e a peça mais barata que resolve com o que custa completar.</summary>
public sealed record HomeNeedView(string Id, string Name, int Need, int Have, int Coming, string? Buy, string? BuyName, long Cost, string? Room);

/// <summary>A conta da casa: o dinheiro de quem joga e o dos adultos da casa, o que já foi em obra e em móvel, por quanto a loja recompra os móveis, o que falta comprar para morar e quanto falta de dinheiro para isso.</summary>
public sealed record HomeAccountView(long Wallet, long Household, long Works, long Furniture, long Resale, long ToLive, long Short, int Residents);

public sealed record HomeRoofView(string Id, string Name, string Form, string Color, long Price, double Beauty);

public sealed record HomeRoomPlanView(string Id, string Name, string Kind, int Width, int Depth, int MinCells);

public sealed record HomeWindowView(int Floor, int AX, int AY, int BX, int BY, bool Open);

/// <summary>#1365: o que o modo construção mostra além da compra: a conta, o que falta para morar, os telhados, os cômodos prontos, as janelas mudadas, o andar novo e o que dá para desfazer.</summary>
public sealed record HomeStudioView(HomeAccountView Account, IReadOnlyList<HomeNeedView> Needs, bool Livable, IReadOnlyList<HomeRoofView> Roofs, string? Roof, IReadOnlyList<HomeRoomPlanView> Plans,
    IReadOnlyList<string> Kinds, long WindowPrice, long WindowClose, double WindowBeauty, bool CanWindow, IReadOnlyList<HomeWindowView> Windows, long StoreyPrice, int MaxFloors, int AddedFloors, string? Undo, long UndoBack, string? UndoVerb);

/// <summary>#1365: a conta do dinheiro e o que ainda falta para morar na casa, lidos do motor (só leitura, sob pedido). O que é preciso vem do dado (<see cref="HomeBuild.Essentials"/>); conta a peça que está
/// no lugar, a do catálogo, a comprada e a inventada que a leva embutida.</summary>
public static class HomeLiving
{
    public static HomeStudioView Of(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home)
    {
        var build = home.Build;
        var needs = Needs(world, npc, building, catalog, home);
        var household = npc.Household is { } h ? world.FindHousehold(h) : null;
        int residents = 0;
        long money = 0;
        foreach (var member in household?.Members ?? [])
            if (world.FindNpc(member) is { IsAlive: true } person)
            {
                residents++;
                money += person.Wallet.Amount;
            }

        long furniture = 0, resale = 0;
        foreach (var piece in building.Edit?.Added ?? []) if (!piece.Gone) furniture += piece.Paid;
        foreach (var parcel in building.Edit?.Parcels ?? []) furniture += parcel.Paid;
        foreach (var piece in HomeFurniture.Of(building, catalog))
            if (piece.Spot is not null && home.Item(piece.Id) is { } item) resale += item.Price * home.Rules.ResalePercent / 100;
        long toLive = needs.Sum(n => n.Cost);
        var account = new HomeAccountView(npc.Wallet.Amount, money, building.Edit?.WorkPaid ?? 0, furniture, resale, toLive, Math.Max(0, toLive - npc.Wallet.Amount), residents);
        var undo = HomeUndo.Last(world, npc, building);
        return new HomeStudioView(account, needs, needs.All(n => n.Have >= n.Need),
            [.. (build.Roofs ?? []).Select(r => new HomeRoofView(r.Id, r.Name, r.Form, r.Color, r.Price * BuildingLayoutCache.Of(building).Layout.FloorLayouts[0].Cells.Count, r.Beauty))], building.Edit?.Roof,
            [.. (build.Rooms ?? []).Select(r => new HomeRoomPlanView(r.Id, r.Name, r.Kind, r.Width, r.Depth, catalog.Rooms?.Kinds.FirstOrDefault(k => k.Id == r.Kind)?.MinCells ?? 1))],
            [.. (catalog.Rooms?.Kinds ?? []).Select(k => k.Id)], build.Window?.Price ?? 0, build.Window?.Close ?? 0, build.Window?.Beauty ?? 0, build.Window is not null,
            [.. (building.Edit?.Windows ?? []).Select(w => new HomeWindowView(w.Floor, w.AX, w.AY, w.BX, w.BY, w.Open))],
            HomeBuilding.StoreyPrice(building, home), HomeBuilding.MaxFloors(home), building.Edit?.Storeys ?? 0, undo?.Note, undo?.Paid ?? 0, undo?.Did);
    }

    /// <summary>O que a casa precisa ter e o que já tem, na ordem do dado.</summary>
    public static IReadOnlyList<HomeNeedView> Needs(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home)
    {
        var household = npc.Household is { } h ? world.FindHousehold(h) : null;
        int residents = Math.Max(1, household?.Members.Count(m => world.FindNpc(m) is { IsAlive: true }) ?? 1);
        var pieces = HomeFurniture.Of(building, catalog);
        string? kinBed = catalog.FamilyBedsFor(building)?.Object; // a cama que a própria casa dá a cada morador também conta
        var shop = HomeCommands.Shop(world, home);
        var views = new List<HomeNeedView>();
        foreach (var essential in home.Build.Essentials ?? [])
        {
            int need = essential.Sleeps ? residents : essential.PerResidents > 0 ? (residents + essential.PerResidents - 1) / essential.PerResidents : 1;
            int have = 0, coming = 0;
            foreach (var piece in pieces) if (piece.Spot is not null) have += essential.Sleeps && piece.Id == kinBed ? Math.Max(1, Worth(catalog, home, essential, piece.Id)) : Worth(catalog, home, essential, piece.Id);
            foreach (var parcel in building.Edit?.Parcels ?? []) coming += Worth(catalog, home, essential, parcel.Id);
            string? buy = null;
            long cost = 0;
            int missing = need - have - coming;
            if (missing > 0)
                foreach (var item in home.Items)
                {
                    int worth = Worth(catalog, home, essential, item.Object);
                    if (worth < 1 || Price(shop, home, item) is not { } price) continue;
                    long total = price * ((missing + worth - 1) / worth);
                    if (buy is null || total < cost) (buy, cost) = (item.Object, total);
                }

            views.Add(new HomeNeedView(essential.Id, essential.Name, need, have, coming, buy, buy is null ? null : catalog.Find(buy)?.Name, cost, buy is null ? null : home.Item(buy)?.Rooms?.FirstOrDefault()));
        }

        return views;
    }

    /// <summary>Quanto a peça conta para o que é preciso: os lugares de dormir dela, ou 1; 0 se não serve.</summary>
    private static int Worth(ObjectCatalog catalog, HomeCatalog home, HomeEssential essential, string id)
    {
        bool serves = false;
        foreach (var wanted in essential.Objects) serves |= id == wanted || home.Item(id)?.Includes(wanted) == true;
        if (!serves) return 0;
        return essential.Sleeps ? Math.Max(1, (catalog.Find(id)?.Uses ?? []).Select(u => u.SleepPlaces).DefaultIfEmpty(1).Max()) : 1;
    }

    /// <summary>O preço de hoje na loja: do estoque, ou por encomenda; nulo se ela não tem como entregar.</summary>
    private static long? Price(Workplace? shop, HomeCatalog home, HomeItem item)
    {
        if (shop is null) return null;
        if (shop.Stock.GetValueOrDefault(new ResourceType(item.Resource)) >= 1) return item.Price;
        if (item.Craft is not { } craft) return null;
        foreach (var (key, need) in craft.Materials)
            if (shop.Stock.GetValueOrDefault(new ResourceType(int.Parse(key, CultureInfo.InvariantCulture))) < need) return null;
        return item.Price * (100 + home.Rules.OrderMarkupPercent) / 100;
    }
}
