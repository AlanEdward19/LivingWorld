using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Economy.Mining;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#184: a água funda barra quem anda, a cidade ergue ponte quando a volta custa mais que a obra, e a reta usa a régua da rede.</summary>
public class RiverCrossing184Tests(ITestOutputHelper output)
{
    private static readonly CellCoord Village = new(RiverVillage.CentreX, RiverVillage.CentreY), Farm = new(RiverVillage.FarmX, RiverVillage.CentreY);

    private static bool Deep(WorldState world, CellCoord c) { var st = StreetRoutes.StateOf(world); return st.Deep[c.Y * st.W + c.X]; }

    private static int Bridges(WorldState world) { var st = StreetRoutes.StateOf(world); return Enumerable.Range(0, st.Water.Length).Count(i => st.Water[i] && st.Net[i]); }

    private static void Crossing(JsonObject root, string field, JsonNode value) => root["CityLayout"]!["Streets"]!["Crossing"]![field] = value;

    private static void Month(WorldState world) => new StreetGroundSystem().Tick(world, new TickContext(world, world.Rng, world.Scheduler));

    [Fact]
    public void No_route_steps_into_deep_water_and_the_ford_is_the_only_way_across()
    {
        var (world, _) = RiverVillage.Load(7);
        var random = Enumerable.Range(0, 60).Select(i => (A: new CellCoord(2 + i * 37 % 44, 3 + i * 53 % 90), B: new CellCoord(58 + i * 29 % 36, 3 + i * 41 % 90))).ToList();
        foreach (var (a, b) in random.Append((A: Village, B: Farm)))
        {
            var path = StreetRoutes.PathOf(world, a, b);
            Assert.Equal((a, b), (path[0], path[^1]));
            Assert.DoesNotContain(path, c => Deep(world, c));
            // o vau e as duas linhas encostadas na ponta seca dele, rasas pela mesma conta
            Assert.Contains(path, c => c.Y is >= RiverVillage.FordY - 1 and <= RiverVillage.FordY + 3 && RiverVillage.IsWater(c));
        }
        var (open, _) = RiverVillage.Load(7, deep: false); // o controle: sem a regra, atravessa-se o rio em qualquer ponto
        Assert.Contains(StreetRoutes.PathOf(open, Village, Farm), c => RiverVillage.IsWater(c) && c.Y < RiverVillage.FordY);
        Assert.True(StreetRoutes.CostOf(world, Village, Farm).Cost > 2 * StreetRoutes.CostOf(open, Village, Farm).Cost);
    }

    [Fact]
    public void A_river_without_ford_leaves_the_far_bank_out_of_reach_and_a_village_that_lives_on_both_has_a_bridge_from_the_start()
    {
        var (alone, _) = RiverVillage.Load(7, ford: false, farmAcross: false);
        Assert.Equal(0, Bridges(alone));
        Assert.False(StreetRoutes.Reachable(alone, Village, Farm));
        Assert.Equal([Village], StreetRoutes.PathOf(alone, Village, Farm)); // não sai do lugar

        var (both, _) = RiverVillage.Load(7, ford: false);
        Assert.True(Bridges(both) >= RiverVillage.RiverWidth);
        Assert.True(StreetRoutes.Reachable(both, Village, Farm));
        Assert.DoesNotContain(StreetRoutes.PathOf(both, Village, Farm), c => Deep(both, c));
        Assert.Contains(both.Technologies, t => t.Category == BridgeDecision.Category);
    }

    /// <summary>A água funda barra quem anda; quem voa por poder passa por cima dela, e em tempo de voo.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_flies_by_power_crosses_the_river_that_stops_who_walks(bool flies)
    {
        var (world, _) = RiverVillage.Load(7, ford: false, farmAcross: false, edit: root =>
        {
            root["Extraordinary"] = JsonNode.Parse($$"""{ "Enabled": true, "Descriptors": [{{Extraordinary.Realtime.PowerArena.Power("asas", "\"movement.flight:4\", \"movement.ascend:30:10\"")}}] }""");
        });
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var who = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 20);
        if (flies) Assert.True(LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.GrantAuthored(world, ctx, who.Id, "asas").IsSuccess);
        world.TickDeltaMs = 1000;

        Assert.False(StreetRoutes.Reachable(world, Village, Farm));
        Assert.Equal(flies, PowerMobility.Reaches(world, who, Village, Farm));
        long trip = PowerMobility.TripMs(world, who, Village, Farm);
        if (!flies) { Assert.True(trip > 1000L * WorldMillis.PerHour); return; }
        Assert.InRange(trip, WorldMillis.PerSecond, WorldMillis.PerHour / 4); // 28 células são uns 40 m
        var cells = PowerMobility.TripCells(world, who, Village, Farm);
        Assert.Equal((Village, Farm), (cells[0], cells[^1]));
        Assert.Contains(cells, c => Deep(world, c));
    }

    /// <summary>#872 com a ponte: quem está no meio da ida quando ela cai acaba na margem de onde saiu, e nada do caminho é cobrado.</summary>
    [Fact]
    public void Who_is_on_the_way_when_the_bridge_falls_ends_where_the_trip_began_and_pays_nothing()
    {
        var (world, clock) = RiverVillage.Load(7, ford: false);
        clock.Tick(world, 1000);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var farm = world.Workplaces.First(w => w.Location == Farm);
        var who = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 20 && n.CurrentLocation.X < RiverVillage.RiverX);
        who.Hire(farm.Id);
        BehaviorDecisionSystem.GoToWorkNow(world, ctx, who);
        Assert.Equal(Domain.Behavior.ActionType.Travel, who.CurrentAction);
        var from = who.TravelOrigin; // na margem da vila
        Assert.True(from.X < RiverVillage.RiverX);
        long mostWay = who.ActionStartedAtMs + (who.TravelLegEndMs - who.ActionStartedAtMs) * 8 / 10;
        while (world.CurrentDate.TotalMilliseconds < mostWay) clock.Tick(world, 200);
        Assert.True(BehaviorDecisionSystem.RoadOf(world, who)!.Value.Here.X >= RiverVillage.RiverX); // já passou a cabeceira

        var state = StreetRoutes.StateOf(world);
        foreach (int c in Enumerable.Range(0, state.Water.Length).Where(i => state.Water[i] && state.Net[i]).ToList())
        {
            world.Ground!.SetPaving(c, GroundSurface.None, 0);
            world.Ground.SetSurface(c, GroundSurface.None);
        }
        world.Ground!.SurfaceVersion++;

        Assert.False(StreetRoutes.Reachable(world, from, Farm));
        var road = BehaviorDecisionSystem.RoadOf(world, who)!.Value;
        Assert.Equal((from, from), (road.From, road.Here));
        int trips = world.Ground!.PendingTripPairs;
        BehaviorDecisionSystem.PayRoad(world, ctx, who, road);
        Assert.Equal(trips, world.Ground.PendingTripPairs);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_bridge_the_city_builds_cuts_the_travel_time_in_eighteen_of_twenty_seeds()
    {
        const int seeds = 20;
        var rows = new (double Before, double With, double Without, int Cells)[seeds];
        Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var (world, clock) = RiverVillage.Load((ulong)(i + 1));
            double before = StreetRoutes.CostOf(world, Village, Farm).Cost;
            clock.Run(world, 24 * 30 * 5);
            var (control, controlClock) = RiverVillage.Load((ulong)(i + 1), edit: r => Crossing(r, "MaxCells", 1)); // o vão não se vence: sem ponte
            controlClock.Run(control, 24 * 30 * 5);
            Assert.Equal(0, Bridges(control));
            rows[i] = (before, StreetRoutes.CostOf(world, Village, Farm).Cost, StreetRoutes.CostOf(control, Village, Farm).Cost, Bridges(world));
        });
        output.WriteLine(string.Join("\n", rows.Select((r, i) => $"semente {i + 1}: {r.Before * 60:F2} min → com ponte {r.With * 60:F2}, sem {r.Without * 60:F2}, {r.Cells} células")));
        int faster = rows.Count(r => r.Cells > 0 && r.With < r.Without * 0.8);
        Assert.True(faster >= 18, $"a ponte encurtou a ida em {faster} de {seeds} sementes");
    }

    [Fact]
    public void The_bridge_is_paid_work_with_crew_and_wood_and_coin_only_changes_hands()
    {
        var (world, clock) = RiverVillage.Load(7);
        long Coins() => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.Cities.Sum(c => c.Treasury.Amount)
            + world.Ground!.Builds.Sum(b => b.Escrow);
        PavingWork? work = null;
        for (int month = 0; month < 3 && work is null; month++) { clock.Run(world, 24 * 30); work = world.Ground!.Works.FirstOrDefault(BridgeDecision.IsBridge); }
        Assert.NotNull(work);
        Assert.Equal(0, Bridges(world)); // sem turma não há tabuleiro
        Assert.True(work.HoursTotal >= RiverVillage.RiverWidth * world.StreetRules.Crossing!.BridgeHoursPerCell);
        Assert.Equal("ponte", work.Label);
        long city = world.Cities.First().Treasury.Amount, coins = Coins();
        for (int day = 0; day < 60 && Bridges(world) == 0; day++) clock.Run(world, 24);
        Assert.True(Bridges(world) > 0, "a turma ergueu a ponte");
        Assert.True(work.HoursWorked >= work.HoursTotal && work.Paid > 0, $"{work.HoursWorked} de {work.HoursTotal} h, pago {work.Paid}");
        Assert.Contains(world.Technologies, t => t.Category == BridgeDecision.Category); // quem fez aprendeu
        output.WriteLine($"moeda {coins} → {Coins()}; tesouro {city} → {world.Cities.First().Treasury.Amount}");
        Assert.Equal(coins, Coins());
    }

    [Theory]
    [InlineData(LivingWorld.Domain.History.WorldEventKind.StreetWorkStarted, "4|1|2|0|9|360|tesouro|5|6", "Começou a obra de uma ponte")]
    [InlineData(LivingWorld.Domain.History.WorldEventKind.StreetWorkDone, "4|1|2|0|9|300|5|6", "Uma ponte ficou pronta")]
    public void The_news_calls_a_bridge_a_bridge_and_paving_paving(LivingWorld.Domain.History.WorldEventKind kind, string payload, string news)
    {
        var (world, _) = ScenarioRunner.Create(1);
        (string Label, string? Outcome) Told(string text)
        {
            var evt = new WorldEvent(0, kind, text);
            return (LivingWorld.Api.Visual.Catalogs.LivingEventPresentationCatalog.Describe(evt),
                LivingWorld.Api.Visual.Observable.EventInvolvementReader.Read(world, evt).Outcome);
        }
        Assert.Equal((news, "ponte"), Told(payload + "|ponte"));
        Assert.Equal((LivingWorld.Api.Visual.Catalogs.LivingEventPresentationCatalog.Describe(kind), "calcamento"), Told(payload));
    }

    [Fact]
    public void A_worn_bridge_asks_for_repair_and_without_it_falls_back_to_river()
    {
        var (world, _) = RiverVillage.Load(7, ford: false);
        var ground = world.Ground!;
        var deck = Enumerable.Range(0, ground.Count).Where(i => StreetRoutes.StateOf(world).Water[i] && ground.PavingAt(i) != GroundSurface.None).ToList();
        foreach (int c in deck) ground.SetPaving(c, GroundSurface.Gravel, world.StreetRules.RepairBelowPm / 2);
        world.Cities.First().CreditTreasury(new LivingWorld.Domain.Shared.Money(100_000));
        Month(world);
        var repair = Assert.Single(ground.Works, BridgeDecision.IsBridge);
        Assert.True(repair.Repair);
        Assert.True(repair.HoursTotal < deck.Count * (world.StreetRules.Crossing!.BridgeHoursPerCell + world.StreetRules.Crossing.GatherHoursPerCell)); // conserta só o gasto
        BridgeDecision.Finish(world, new TickContext(world, world.Rng, world.Scheduler), repair);
        Assert.All(deck, c => Assert.Equal(1000, ground.ConditionAt(c)));

        ground.Works.Clear();
        foreach (var city in world.Cities) if (city.Treasury.Amount > 0) Assert.True(city.TryDebitTreasury(city.Treasury).IsSuccess); // ninguém paga o conserto
        foreach (int c in deck) ground.SetPaving(c, GroundSurface.Gravel, 1);
        for (int month = 0; month < world.StreetRules.ReviewMonths + 1; month++) Month(world);
        Assert.Equal(0, Bridges(world));
        Assert.False(StreetRoutes.Reachable(world, Village, Farm));
    }

    [Fact]
    public void Nobody_lives_through_the_river_people_eat_and_drink_on_both_banks()
    {
        var (world, clock) = RiverVillage.Load(7);
        int alive = world.Npcs.Count(n => n.IsAlive);
        clock.Run(world, 24 * 90);
        Assert.DoesNotContain(world.Npcs, n => n.IsAlive && n.TravelLegTo is null && Deep(world, n.CurrentLocation));
        Assert.DoesNotContain(world.Facts, f => f.Kind is LivingWorld.Domain.History.WorldEventKind.Starvation or LivingWorld.Domain.History.WorldEventKind.Dehydration);
        Assert.True(world.Npcs.Count(n => n.IsAlive) >= alive - 3);
    }

    // ---------------------------------------------------------------- uma régua só

    [Fact]
    public void The_way_around_the_hill_is_longer_in_cells_and_shorter_in_time()
    {
        var (world, _) = MountainVillage.Load();
        var state = StreetRoutes.StateOf(world);
        int found = 0;
        for (int y = 8; y < state.H - 8 && found < 5; y += 11)
            for (int x = 8; x + 60 < state.W && found < 5; x += 13)
            {
                CellCoord a = new(x, y), b = new(x + 48, y);
                if (state.Owner[y * state.W + x] != 0 || state.Owner[y * state.W + x + 48] != 0 || StreetRoutes.Get(world, a, b) is not { Trail: not null } route) continue;
                var line = StreetRoutes.Line(state, y * state.W + x, y * state.W + x + 48);
                var path = StreetRoutes.PathOf(world, a, b, stairs: true); // em passos retos: a diagonal (#660) encurta a conta de células
                Assert.True(path.Count > 49, $"{a}→{b}: {path.Count} células");
                Assert.True(route.Cost + route.Water * state.FordPerCell < line.Cost + line.Water * state.FordPerCell, $"{a}→{b}: {route.Cost} contra {line.Cost}");
                found++;
            }
        Assert.True(found >= 3, $"só {found} morros contornados");
    }

    [Fact]
    public void A_straight_line_costs_the_same_as_the_path_network_over_the_same_cells()
    {
        // a mesma fileira de células mistas (campo, brejo, campo): a reta fora do caminho e o trecho da rede têm de dar o mesmo tempo
        void Mixed(JsonObject root)
        {
            foreach (var c in root["Cells"]!.AsArray()) if ((int)c!["X"]! is >= 12 and < 20) c["Terrain"] = 2;
            root["CityLayout"]!["Streets"]!["DirtPm"] = 1000; // o caminho batido anda como o campo: sobra só a régua do terreno
        }
        foreach (bool byCell in new[] { true, false })
        {
            var (world, _) = RiverVillage.Load(7, deep: false, edit: r => { Mixed(r); if (!byCell) r["CityLayout"]!["Streets"]!.AsObject().Remove("LineByCell"); });
            Assert.NotEqual(world.Map.Cost.WeightOf(world.Map.CellAt(new CellCoord(5, 10)).Terrain), world.Map.Cost.WeightOf(world.Map.CellAt(new CellCoord(15, 10)).Terrain));
            var state = StreetRoutes.StateOf(world);
            int a = 10 * state.W + 4, b = 10 * state.W + 28;
            double line = StreetRoutes.Line(state, a, b).Cost;
            var ground = world.Ground!;
            for (int c = a; c <= b; c++) ground.SetSurface(c, GroundSurface.Dirt);
            ground.SurfaceVersion++;
            double net = StreetRoutes.LegCost(StreetRoutes.StateOf(world), a, b);
            if (byCell) Assert.Equal(net, line, 9);
            else Assert.True(line < net * 0.98, $"o controle, só pelas pontas, não vê o brejo: {line} contra {net}");
        }
    }

    // ---------------------------------------------------------------- mundo antigo e dado errado

    [Fact]
    public void Without_the_block_nothing_is_written_and_with_it_the_saved_world_reopens_the_same()
    {
        string plain = WorldSnapshot.Serialize(MountainVillage.Load().World);
        foreach (string field in new[] { "\"Crossing\"", "\"LineByCell\"", "\"Bridge\"" }) Assert.DoesNotContain(field, plain);

        var (world, clock) = RiverVillage.Load(7);
        for (int week = 0; week < 13 && !world.Ground!.Works.Any(BridgeDecision.IsBridge); week++) clock.Run(world, 24 * 7);
        Assert.Contains(world.Ground!.Works, BridgeDecision.IsBridge);
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        Assert.Contains(reopened.Ground!.Works, BridgeDecision.IsBridge);
        Assert.Equal(StreetRoutes.CostOf(world, Village, Farm).Cost, StreetRoutes.CostOf(reopened, Village, Farm).Cost);
    }

    [Theory]
    [InlineData("DeepFromShoreCells", -1)]
    [InlineData("BridgeHoursPerCell", 0)]
    [InlineData("MaterialUnitsPerCell", -2)]
    [InlineData("GatherHoursPerCell", -1)]
    [InlineData("MaxCells", 0)]
    [InlineData("FirstTrialPm", 999)]
    [InlineData("FordExtraCellsPm", -1)]
    public void The_loader_refuses_a_wrong_number_and_names_it(string field, int value)
    {
        var root = MountainVillage.Scenario();
        root["CityLayout"]!["Streets"] = new JsonObject { ["Crossing"] = new JsonObject { [field] = value } };
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains($"CityLayout.Streets.Crossing.{field}", loaded.Error);
    }
}
