using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>O chão das cidades, <c>Monthly</c> (AD-176): as viagens do mês viram pisoteio nas células da rota que cada uma fez; o
/// pisoteio velho se desfaz (o mato volta); o chão sob prédio novo some e os prédios do mês passam a ser obstáculo da rota; o
/// calçamento se desgasta pelo tempo e pelas passagens (sem conserto, volta a terra); e, a cada revisão, a superfície em vigor
/// muda pelo pisoteio (trilha, terra batida) ou pelo calçamento — a rede de caminhos que as rotas seguintes usam. Depois, quem
/// tem a técnica decide calçar ou consertar (<see cref="PavingDecision"/>).</summary>
[LivingCapability("STREETS", Events = [WorldEventKind.StreetWorkStarted], Consumers = ["behavior.travel", "economy.market", "invention.haul"])]
public sealed class StreetGroundSystem : ISimulationSystem
{
    public const string SystemName = "street-ground";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!world.StreetsOn) return;
        var ground = world.Ground!;
        var rules = world.StreetRules;

        var detours = rules.Crossing is null ? null : new List<BridgeDecision.Detour>();
        Deposit(world, ground, detours);
        for (int i = 0; i < ground.Count; i++)
        {
            int wear = ground.WearAt(i);
            if (wear > 0) ground.SetWear(i, (int)((long)wear * rules.WearRetainPm / 1000));
        }

        if (rules.RecordAuthoredLots) RecordDerivedLots(world, ground);
        // os prédios concluídos até aqui viram obstáculo da rota; o chão debaixo deles some (construíram em cima do caminho)
        ground.ObstacleTick = ctx.CurrentTick;
        var state = StreetRoutes.StateOf(world);
        ClearTaken(ground, state);

        Weather(ground, rules);
        ground.Months++;
        if (ground.Months % Math.Max(1, rules.ReviewMonths) == 0) Review(ground, rules, rules.Crossing is null ? null : state.Water);
        if (detours is not null) BridgeDecision.Monthly(world, ctx, detours); // #184: antes da rua: a ponte serve a cidade toda

        Works.WorkFavors.Monthly(world, ctx.CurrentTick); // #206
        PavingDecision.MeasureMud(world); // #244
        PavingDecision.Monthly(world, ctx);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    /// <summary>AD-192 (08d 182): um prédio passou a ocupar o chão agora (obra pronta, prédio erguido): vira obstáculo
    /// da rota no ato, não na virada do mês, e o chão pisado e o calçamento debaixo dele somem. A rota de quem sai depois já o contorna.
    /// Sem a chave, espera a virada do mês como antes.</summary>
    internal static void Occupied(WorldState world, long now)
    {
        if (!world.StreetsOn || !world.StreetRules.ObstacleOnCompletion) return;
        var ground = world.Ground!;
        ground.ObstacleTick = now;
        if (world.RouteState is { } cached) cached.ObstacleTick = long.MinValue; // refaz mesmo no mesmo tick (o prédio já existia)
        var state = StreetRoutes.StateOf(world);
        ClearTaken(ground, state);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    /// <summary>O chão que deixou de ser de passagem perde o pisoteio e o calçamento: debaixo de prédio e, #674, dentro da cerca de um quintal (ali a
    /// trilha some já, à vista: a horta não tem caminho dos outros).</summary>
    private static void ClearTaken(GroundLedger ground, StreetRouteState state)
    {
        bool trails = false;
        for (int i = 0; i < ground.Count; i++)
        {
            bool yard = state.Kind[i] == StreetRoutes.Fenced;
            if (state.Owner[i] == 0 && !yard) continue;
            if (ground.WearAt(i) != 0) ground.SetWear(i, 0);
            if (ground.PavingAt(i) != GroundSurface.None) ground.SetPaving(i, GroundSurface.None, 0);
            if (!yard || ground.SurfaceAt(i) == GroundSurface.None) continue;
            ground.SetSurface(i, GroundSurface.None);
            trails = true;
        }
        if (trails) ground.SurfaceVersion++;
    }

    /// <summary>AD-192 (08d 170): o prédio sem posição gravada (snapshot antigo, obra que não achou lote) nem era obstáculo nem tinha
    /// porta na rota, e a orientação vinha do hash: a porta podia dar para o nada. Na virada do mês ele grava o lote em que já está —
    /// a mesma posição e as mesmas células — virado (entre as rotações que ocupam as mesmas células) para a porta dar na rua, no
    /// caminho pisado ou na passagem; sem nenhuma, a orientação de antes. Em ordem de id, sem sorteio.</summary>
    internal static void RecordDerivedLots(WorldState world, GroundLedger ground)
    {
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            List<LivingWorld.Domain.Cities.Buildings.Building>? derived = null;
            foreach (var b in world.Buildings)
                if (b.City == city.Id && b.Position is null) (derived ??= []).Add(b);
            if (derived is null) continue;
            var network = CityStreets.Of(world, city);
            var bounds = CityOccupancy.ResolveGrownBounds(world, city, Queries.CityPopulationQuery.Population(world, city.Id)).Bounds;
            foreach (var building in derived.OrderBy(b => b.Id.Value))
            {
                if (Construction.BuildingPlacementResolver.ResolveLot(building, city, world, bounds) is not { } lot) continue;
                var cells = LivingWorld.Domain.Cities.Buildings.BuildingFootprintGenerator.Generate(building.Id, building.BuildingTypeId, lot.Orientation, building.Shape)
                    .Select(c => c.Cell).ToHashSet();
                int chosen = lot.Orientation;
                for (int r = 0; r < 4; r++)
                {
                    int o = (lot.Orientation + r * 90) % 360;
                    var shape = LivingWorld.Domain.Cities.Buildings.BuildingFootprintGenerator.Generate(building.Id, building.BuildingTypeId, o, building.Shape);
                    if (shape.Count != cells.Count || !shape.All(c => cells.Contains(c.Cell))) continue;
                    var (door, facing) = Layout.LotGeometry.DoorOf(shape);
                    var front = new LivingWorld.Domain.Geography.CellCoord(lot.Position.X + door.X + facing.X, lot.Position.Y + door.Y + facing.Y);
                    int i = ground.IndexOf(front);
                    bool walk = network.Contains(front) || (i >= 0 && ground.SurfaceAt(i) != GroundSurface.None);
                    if (walk) { chosen = o; break; }
                }
                building.RecordLot(lot.Position, chosen, lot.Croft);
            }
        }
    }

    /// <summary>AD-179 (08d item 180): o mundo começa no meio da história. A vila semeada existe há anos, então nasce com o chão
    /// que o uso de sempre deixou: o mês típico (cada empregado vai e volta do trabalho em todo dia do mês; cada casa vai
    /// <see cref="StreetRules.HistoryMarketTripsPerMonth"/> vezes ao mercado mais perto e volta) deposita as passagens pelas rotas
    /// de hoje, e o pisoteio vai ao valor estacionário do próprio processo mensal (passagens ÷ (1 − o que sobra por mês)); a
    /// revisão vira trilha e terra batida. Repetido <see cref="StreetRules.HistoryRounds"/> vezes (as rotas seguem a rede que acabou
    /// de nascer). Só lê o mundo e escreve o chão; em ordem de id, sem sorteio. 0 rodadas: nasce sem caminho (o modelo da AD-176).</summary>
    public static void SeedHistory(WorldState world)
    {
        if (!world.StreetsOn) return;
        BridgeDecision.SeedHistory(world);
        var ground = world.Ground!;
        var rules = world.StreetRules;
        // #674: o chão nasce com o mundo, antes da hora em que ele começa (o mundo do menu começa às 9 h); as casas da vila semeada estão de pé desde essa
        // hora e já são obstáculo. Sem isto o primeiro mês, e a trilha com que a vila nasce, passava por dentro de quase toda casa e de todo quintal
        ground.ObstacleTick = Math.Max(ground.ObstacleTick, world.CurrentDate.TotalHours);
        if (rules.HistoryRounds <= 0 || rules.WearRetainPm >= 1000) return;
        var marketTypes = world.EconomyCatalog.MarketLocationTypeIds;
        var markets = world.Workplaces.Where(w => !w.Closed && marketTypes.Contains(w.LocationType.Id)).OrderBy(w => w.Id.Value).ToList();
        int days = world.Calendar.DaysPerMonth;
        for (int round = 0; round < rules.HistoryRounds; round++)
        {
            foreach (var home in world.Households.OrderBy(h => h.Id.Value))
            {
                if (home.IsEmpty || home.IsHomeless) continue;
                foreach (var member in home.Members.OrderBy(m => m.Value))
                {
                    if (world.FindNpc(member) is not { IsAlive: true } npc || HistoricWorkplace(world, npc, home.Location) is not { } work) continue;
                    ground.RecordTrips(home.Location, work, days);
                    ground.RecordTrips(work, home.Location, days);
                }
                if (markets.Count == 0 || rules.HistoryMarketTripsPerMonth <= 0) continue;
                var market = markets.OrderBy(m => StreetRoutes.CostOf(world, home.Location, m.Location).Cost).ThenBy(m => m.Id.Value).First();
                ground.RecordTrips(home.Location, market.Location, rules.HistoryMarketTripsPerMonth);
                ground.RecordTrips(market.Location, home.Location, rules.HistoryMarketTripsPerMonth);
            }
            Deposit(world, ground);
            for (int i = 0; i < ground.Count; i++)
                ground.SetWear(i, (int)Math.Min(int.MaxValue, (long)ground.PassesAt(i) * 1000 / (1000 - rules.WearRetainPm)));
            Review(ground, rules, rules.Crossing is null ? null : StreetRoutes.StateOf(world).Water);
        }
        ground.ClearPasses(); // o mês de verdade começa vazio: as passagens do primeiro mês são as do mundo
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    /// <summary>Onde o adulto trabalhou na história: o emprego, se já tem; senão a oficina aberta do ofício dele mais perto de casa
    /// pela rota (no mundo recém-criado ninguém foi contratado ainda: o primeiro dia contrata).</summary>
    private static LivingWorld.Domain.Geography.CellCoord? HistoricWorkplace(WorldState world, LivingWorld.Domain.Population.Npc npc,
        LivingWorld.Domain.Geography.CellCoord home)
    {
        if (npc.Employer is { } employer) return world.FindWorkplace(employer)?.Location;
        if (world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != LivingWorld.Domain.Population.Body.LifeStage.Adult) return null;
        if (!world.EconomyCatalog.LocationTypeByProfession.TryGetValue(npc.Profession.Id, out int type)) return null;
        LivingWorld.Domain.Geography.CellCoord? best = null;
        double bestCost = double.MaxValue;
        foreach (var place in world.Workplaces)
        {
            if (place.Closed || place.LocationType.Id != type || place.City != npc.City) continue;
            double cost = StreetRoutes.CostOf(world, home, place.Location).Cost;
            if (cost < bestCost || cost == bestCost && best is { } b && (place.Location.Y, place.Location.X).CompareTo((b.Y, b.X)) < 0)
            {
                bestCost = cost;
                best = place.Location;
            }
        }
        return best;
    }

    /// <summary>Cada viagem do mês deixa uma passagem em cada célula da rota que fez (com a rede e os obstáculos do mês).</summary>
    /// #184: as que deram a volta na água funda vão para <paramref name="detours"/>: é delas que nasce a ponte.
    internal static void Deposit(WorldState world, GroundLedger ground, List<BridgeDecision.Detour>? detours = null)
    {
        ground.ClearPasses();
        var trips = ground.DrainTrips();
        if (trips.Count == 0) return;
        var state = StreetRoutes.StateOf(world);
        var cells = new List<int>();
        foreach (var (from, to, count) in trips)
        {
            var route = StreetRoutes.Get(world, ground.CellOf(from), ground.CellOf(to));
            if (route.Blocked) continue;
            if (detours is not null && BridgeDecision.IsDetour(state, route)) detours.Add(new(ground.CellOf(from), ground.CellOf(to), count));
            cells.Clear();
            StreetRoutes.CellsOf(state, route, cells);
            foreach (int c in cells)
                if (world.Mines is not { } mines || !mines.Keeps(new CellCoord(c % ground.Width, c / ground.Width))) ground.AddPasses(c, count); // #308: ninguém pisa o monte
        }
    }

    /// <summary>Desgaste do calçamento: o tempo (cascalho mais que pedra) e as passagens do mês; a zero, o calçamento acabou.</summary>
    private static void Weather(GroundLedger ground, StreetRules rules)
    {
        for (int i = 0; i < ground.Count; i++)
        {
            var paving = ground.PavingAt(i);
            if (paving == GroundSurface.None) continue;
            int loss = (paving == GroundSurface.Stone ? rules.StoneDecayPm : rules.GravelDecayPm)
                + ground.PassesAt(i) / Math.Max(1, rules.PassesPerDecayPoint);
            int condition = ground.ConditionAt(i) - loss;
            ground.SetPaving(i, condition <= 0 ? GroundSurface.None : paving, Math.Max(0, condition));
        }
    }

    /// <summary>Superfície em vigor pela revisão: calçamento com condição; senão terra batida ou trilha pelo pisoteio, com folga
    /// (só some abaixo da metade do limiar que a criou). Mudou alguma, a rede de caminhos muda de versão.</summary>
    /// #184: em cima d'água (<paramref name="water"/>) só há a ponte: gasta de todo, a célula volta a ser rio, por mais pisada que fosse.
    internal static void Review(GroundLedger ground, StreetRules rules, bool[]? water = null)
    {
        bool changed = false;
        for (int i = 0; i < ground.Count; i++)
        {
            var current = ground.SurfaceAt(i);
            var next = SurfaceFor(current, ground.WearAt(i), ground.PavingAt(i), ground.ConditionAt(i), rules);
            if (water is not null && water[i] && ground.PavingAt(i) == GroundSurface.None) next = GroundSurface.None;
            if (next == current) continue;
            ground.SetSurface(i, next);
            changed = true;
        }
        if (changed) ground.SurfaceVersion++;
    }

    internal static GroundSurface SurfaceFor(GroundSurface current, int wear, GroundSurface paving, int condition, StreetRules rules)
    {
        if (paving != GroundSurface.None && condition > 0) return paving;
        bool wasDirt = current >= GroundSurface.Dirt, wasTrail = current >= GroundSurface.Trail;
        if (wear >= rules.DirtWear || (wasDirt && wear >= rules.DirtWear / 2)) return GroundSurface.Dirt;
        if (wear >= rules.TrailWear || (wasTrail && wear >= rules.TrailWear / 2)) return GroundSurface.Trail;
        return GroundSurface.None;
    }
}
