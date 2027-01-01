using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Objects;

/// <summary>#788: uma barraca da feira: a célula de quem compra nela e o lado (norte, leste, sul, oeste: 0 a 3) em que a mesa se encosta.</summary>
public readonly record struct FairStall(CellCoord Cell, int Side);

/// <summary>#788: a feira de rua aberta agora, só para quem desenha: onde ficam as barracas, o horário e quem está nela. Lê o mundo e não muda nada: a feira (caixa, estoque, idas) segue em
/// <see cref="Groceries"/>. As barracas se encostam nas paredes do largo (o meio da célula, por onde se passa, fica livre) e nunca ficam na frente de uma porta nem na passagem dela.</summary>
public static class FairGround
{
    private const long HourMs = WorldMillis.PerHour, MinuteMs = 60_000L;

    /// <summary>Até onde do ponto da feira se procura lugar para barraca, em células: o raio do largo (<c>CityLayout.SquareRadiusCells</c>) e as duas da calçada até a parede das casas em volta dele.</summary>
    private static int ReachOf(WorldState world) => Math.Max(0, world.CityRules.EffectiveLayout().SquareRadiusCells) + 2;

    private static readonly (int X, int Y)[] Sides = [(0, -1), (1, 0), (0, 1), (-1, 0)];

    private sealed record Layout((long Buildings, long Plans, long Living, long Moves, CityId City, long Pool, int Count) Key, IReadOnlyList<FairStall> Stalls, IReadOnlyList<CellCoord> Beside);

    /// <summary>As barracas já escolhidas, por local: derivado do chão (fora do estado e do hash), refeito quando os prédios, a gente ou a cidade do local mudam (#1143: não quando a hora vira).</summary>
    private static readonly ConditionalWeakTable<Workplace, Layout> Known = new();

    /// <summary>A regra da feira deste local; nula se ele não é uma feira.</summary>
    internal static FairRun? RuleOf(WorldState world, Workplace store)
    {
        if (Groceries.RulesOf(world)?.Groceries?.Stores is not { } stores) return null;
        foreach (var rule in stores) if (rule.LocationType == store.LocationType.Id) return rule.Fair;
        return null;
    }

    /// <summary>As feiras abertas agora nesta cidade, na ordem do mundo.</summary>
    public static IReadOnlyList<Workplace> OpenIn(WorldState world, CityId city)
    {
        if (Groceries.RulesOf(world)?.Groceries?.Stores is not { } stores || !stores.Any(s => s.Fair is not null)) return [];
        List<Workplace>? open = null;
        foreach (var store in world.Workplaces)
            if (store.City == city && !store.Closed && RuleOf(world, store) is not null && Groceries.HasStallNow(world, store)) (open ??= []).Add(store);
        return open ?? (IReadOnlyList<Workplace>)[];
    }

    /// <summary>Quando a feira que está aberta abriu e quando fecha (<c>Careers.places</c>); nulo sem horário no dado.</summary>
    public static (long OpensAtMs, long ClosesAtMs)? HoursOf(WorldState world, Workplace store)
    {
        if (CareerWork.CatalogOf(world)?.PlaceOf(store.LocationType.Id) is not { } place) return null;
        long now = world.CurrentDate.TotalMilliseconds, day = world.Calendar.HoursPerDay * HourMs, midnight = Math.DivRem(now, day, out _) * day;
        long opens = midnight + place.OpenHour * HourMs, closes = midnight + place.CloseHour * HourMs;
        if (opens > now) opens -= day;
        if (closes <= now) closes += day;
        return (opens, closes);
    }

    /// <summary>As barracas abertas agora, na ordem em que se montam. #1027: com quem venda no dado (<c>fair.sellers</c>), só as que têm alguém vendendo.</summary>
    public static IReadOnlyList<FairStall> StallsOf(WorldState world, Workplace store)
    {
        var all = PlacesOf(world, store);
        if (RuleOf(world, store)?.Sellers is null) return all;
        var open = FairSellers.StallsAt(world, store, world.CurrentDate.TotalMilliseconds);
        return all.Where((_, i) => open.Contains(i)).ToList();
    }

    /// <summary>Os lugares de barraca da feira (<c>fair.stalls</c>), com ou sem alguém: do ponto dela para fora.</summary>
    internal static IReadOnlyList<FairStall> PlacesOf(WorldState world, Workplace store)
    {
        if (RuleOf(world, store) is not { Stalls: > 0 and var count }) return [];
        return LayoutOf(world, store, count).Stalls;
    }

    private static Layout LayoutOf(WorldState world, Workplace store, int count)
    {
        var city = world.FindActiveCity(store.City);
        var key = (world.BuildingsStamp, Building.LayoutVersion, world.AliveNpcIndex.Version, world.AliveNpcIndex.CityMoves, city?.Id ?? default, (long)(city?.AggregatePool.Count ?? 0), count);
        if (Known.TryGetValue(store, out var known) && known.Key == key) return known;
        var doorsteps = new HashSet<CellCoord>();
        foreach (var building in world.Buildings)
            if (PlayerGround.DoorOf(building) is { } door) doorsteps.Add(door.Doorstep);
        var stalls = Choose(world, store, count, RuleOf(world, store)?.Sellers is not null, doorsteps);
        var layout = new Layout(key, stalls, Besides(world, stalls, doorsteps) ?? stalls.ConvertAll(s => NextTo(world, stalls, s, doorsteps) is [var cell, ..] ? cell : s.Cell));
        Known.AddOrUpdate(store, layout);
        return layout;
    }

    private static List<FairStall> Choose(WorldState world, Workplace store, int count, bool sellers, HashSet<CellCoord> doorsteps)
    {
        var center = store.Location;
        int reach = ReachOf(world);
        var shut = new HashSet<CellCoord>(doorsteps); // as portas e as passagens delas
        var streets = new HashSet<CellCoord>();
        if (world.FindActiveCity(store.City) is { } city)
        {
            var network = CityStreets.Of(world, city);
            for (int i = 0; i < network.Count; i++) if (!network.InSquare(i)) streets.Add(network.Cells[i]); // no largo cabe a feira; na rua, não
            if (network.Count > 0) shut.UnionWith(CityStreets.PassagesOf(world, city));
        }

        var free = new List<CellCoord>(); // menos o ponto: ali para quem vem ao largo ver gente
        for (int y = center.Y - reach; y <= center.Y + reach; y++)
            for (int x = center.X - reach; x <= center.X + reach; x++)
            {
                var cell = new CellCoord(x, y);
                if (cell != center && PlayerGround.Walkable(world, cell) && !BuildingGroundIndex.Covered(world, cell) && !shut.Contains(cell) && !streets.Contains(cell)) free.Add(cell);
            }

        long Far(CellCoord c) => (long)(c.X - center.X) * (c.X - center.X) + (long)(c.Y - center.Y) * (c.Y - center.Y);
        var ordered = free.OrderBy(Far).ThenBy(c => c.Y).ThenBy(c => c.X).ToList();
        var stalls = new List<FairStall>(count);
        foreach (var cell in ordered) // encostada numa parede
            for (int side = 0; side < Sides.Length && stalls.Count < count; side++)
                if (BuildingGroundIndex.Covered(world, new CellCoord(cell.X + Sides[side].X, cell.Y + Sides[side].Y))) { Take(new FairStall(cell, side), sellers); break; }
        foreach (var cell in ordered) // sem parede que chegue: no aberto, de costas para fora
            if (!stalls.Exists(s => s.Cell == cell)) Take(new FairStall(cell, Outward(center, cell)), sellers);
        foreach (var cell in ordered) // sem chão que chegue para quem vende: a barraca abre do mesmo jeito, e quem vende fica na frente dela
            if (!stalls.Exists(s => s.Cell == cell)) Take(new FairStall(cell, Outward(center, cell)), beside: false);
        return stalls;

        // #468: três barracas seguidas na mesma parede deixavam quem vende na do meio em cima do freguês: o lugar só serve se cada vendedor tem a célula dele
        void Take(FairStall stall, bool beside)
        {
            if (stalls.Count >= count) return;
            stalls.Add(stall);
            if (beside && Besides(world, stalls, doorsteps) is null) stalls.RemoveAt(stalls.Count - 1);
        }
    }

    private static int Outward(CellCoord center, CellCoord cell)
    {
        int dx = cell.X - center.X, dy = cell.Y - center.Y;
        return Math.Abs(dx) > Math.Abs(dy) ? dx > 0 ? 1 : 3 : dy > 0 ? 2 : 0;
    }

    /// <summary>A barraca para quem chega à feira em <paramref name="atMs"/>: a que terá menos gente enquanto ele estiver lá (no empate, a partir do id). Escolhida na saída e guardada na ida, para
    /// ninguém trocar de barraca quando outro chega ou vai embora. Nula se o dado não tem barracas.</summary>
    internal static int? Pick(WorldState world, Workplace store, Npc npc, long atMs)
    {
        if (RuleOf(world, store) is not { Stalls: > 0 } fair || PlacesOf(world, store).Count is not (> 0 and var count)) return null;
        var open = fair.Sellers is null ? null : FairSellers.StallsAt(world, store, atMs); // #1027: só a barraca com quem venda
        if (open is { Count: 0 }) return null;
        var busy = new int[count];
        long stay = fair.StayMin * MinuteMs;
        foreach (var house in world.Food!.Houses)
            if (house.Trip is { Fair: true, Stall: { } taken } other && other.Store == store.Id.Value && other.Npc != npc.Id.Value && other.AtMs < atMs + stay && atMs < other.AtMs + stay) busy[taken % count]++;
        if (world.Careers?.Outings is { } strolls)
            foreach (var o in strolls)
                if (o.Place == PastimeOuting.Fair && o.Store == store.Id.Value && o.Npc != npc.Id.Value && o.AtMs < atMs + stay && atMs < o.AtMs + o.StayMs) busy[o.Stall % count]++;
        int best = -1;
        for (int i = 0; i < count; i++)
            if ((int)((npc.Id.Value + i) % count) is var next && (open is null || open.Contains(next)) && (best < 0 || busy[next] < busy[best])) best = next;
        return best < 0 ? null : best;
    }

    /// <summary>A célula em que se compra na feira aberta mais perto de <paramref name="at"/>: o ponto dela ou a frente de uma barraca (as barracas podem ficar longe do ponto).</summary>
    public static CellCoord CounterNear(WorldState world, Workplace store, CellCoord at)
    {
        static int Cheb(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        var best = store.Location;
        if (store.Building is null)
            foreach (var stall in StallsOf(world, store))
                if (Cheb(stall.Cell, at) < Cheb(best, at)) best = stall.Cell;
        return best;
    }

    /// <summary>A barraca em que esta pessoa está agora: entre a chegada e a saída da ida à feira aberta. Nulo a caminho, em outra loja ou em casa, e para o corpo do jogador (a cena de fora do cliente é que o mostra).</summary>
    public static FairStall? StallOf(WorldState world, Npc npc)
    {
        if (FairSellers.AtFair(world, npc) is { } outing) // #1027: quem vende ou passeia
            return npc.ControllerId is null && world.FindWorkplace(new WorkplaceId(outing.Store)) is { } fairStore && PlacesOf(world, fairStore) is { Count: > 0 } places
                ? outing.Place == FairSellers.Selling ? BesideOf(world, fairStore, places, outing.Stall % places.Count) : FairSellers.At(world, fairStore, outing.Stall, world.CurrentDate.TotalMilliseconds) is null ? null : places[outing.Stall % places.Count] : null; // #1122: na barraca vazia não há o que ver
        if (world.Food is not { Out: > 0 } food || npc.ControllerId is not null || npc.Household is not { } home || food.TripOf(home.Value, npc.Id.Value) is not { } trip) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        if (now < trip.AtMs || now >= trip.BackMs || world.FindWorkplace(new WorkplaceId(trip.Store)) is not { } store || RuleOf(world, store) is not { } fair
            || fair.Sellers is not null && trip.Stall is null && world.NeedsRules.SelfCare is not null // #1201: sem quem venda, ninguém fica diante de uma banca vazia
            || now >= trip.AtMs + fair.StayMin * MinuteMs || !Groceries.HasStallNow(world, store)) return null;
        var stalls = PlacesOf(world, store);
        return stalls.Count == 0 ? null : stalls[(int)((trip.Stall ?? npc.Id.Value) % stalls.Count)];
    }

    /// <summary>#1027: onde fica quem vende: ao lado da mesa, na célula vizinha junto da mesma parede, para a frente dela ficar livre ao freguês; sem vizinha livre, na frente.</summary>
    private static FairStall BesideOf(WorldState world, Workplace store, IReadOnlyList<FairStall> places, int index) =>
        places[index] with { Cell = LayoutOf(world, store, RuleOf(world, store)!.Stalls).Beside[index] };

    /// <summary>As células vizinhas à mesa, junto da mesma parede, em que cabe quem vende.</summary>
    private static List<CellCoord> NextTo(WorldState world, IReadOnlyList<FairStall> places, FairStall stall, HashSet<CellCoord> doorsteps)
    {
        var (dx, dy) = Sides[stall.Side];
        var cells = new List<CellCoord>(2);
        foreach (int way in (int[])[1, -1])
        {
            var beside = new CellCoord(stall.Cell.X - dy * way, stall.Cell.Y + dx * way);
            if (PlayerGround.Walkable(world, beside) && !BuildingGroundIndex.Covered(world, beside) && !places.Any(p => p.Cell == beside) && !doorsteps.Contains(beside)) cells.Add(beside);
        }

        return cells;
    }

    /// <summary>Uma célula por vendedor, sem dois na mesma (a primeira combinação, na ordem das barracas); nulo se não cabe um ao lado de cada mesa.</summary>
    private static List<CellCoord>? Besides(WorldState world, IReadOnlyList<FairStall> places, HashSet<CellCoord> doorsteps)
    {
        var options = places.Select(p => NextTo(world, places, p, doorsteps)).ToList();
        var taken = new List<CellCoord>(places.Count);
        return Fits(0) ? taken : null;

        bool Fits(int i)
        {
            if (i == options.Count) return true;
            foreach (var cell in options[i])
            {
                if (taken.Contains(cell)) continue;
                taken.Add(cell);
                if (Fits(i + 1)) return true;
                taken.RemoveAt(taken.Count - 1);
            }

            return false;
        }
    }

    /// <summary>A célula do lado da mesa, no texto dos alvos por célula ("x,y").</summary>
    public static string TableOf(FairStall stall) => FormattableString.Invariant($"{stall.Cell.X + Sides[stall.Side].X},{stall.Cell.Y + Sides[stall.Side].Y}");

    /// <summary>A pessoa está fora do mapa e não se vê: <see cref="CareerWork.IsAway"/>, menos quem está numa barraca da feira do largo.</summary>
    public static bool OutOfSight(WorldState world, Npc npc) => CareerWork.IsAway(world, npc) && StallOf(world, npc) is null;
}
