using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#178: ir pelo ar no mundo — a peça muda a travessia, a queda fere ou mata com causa, e sem a regra nada muda.</summary>
public class AirWorldTests
{
    private static readonly AirRules Air = new();
    private static readonly InventionRules Rules = InventionRules.Default with { Air = Air };

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static DesignPart Rod(short length, short width, short thick) => new(PartShape.Box, length, width, thick, 0, 1, 0, JointKind.Fixed, 0, 0, 0, 1);

    /// <summary>Lâmina de linho de 2 m com duas varas em cruz que aguentam a rajada: ergue a linha.</summary>
    internal static readonly IReadOnlyList<DesignPart> Kite =
        [new(PartShape.Box, 2000, 2000, 1, 0, 6, 0, JointKind.Fixed, -1, 0, 0, 0), Rod(2000, 26, 26), Rod(26, 2000, 26)];

    internal static IReadOnlyList<DesignPart> Bag(short diameter) => [new(PartShape.Sphere, diameter, diameter, diameter, 1, 6, 0, JointKind.Fixed, -1, 0, 0, 0)];

    private static Npc Give(WorldState world, IReadOnlyList<DesignPart> parts)
    {
        var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20);
        var design = Design.Create(parts, npc.Id.Value, 1, 0, 0, DesignOrigin.Invented);
        world.Invention!.AddDesign(design);
        world.Invention.MarkAirDesign(design.Id);
        world.Invention.Learn(new KnownDesign(npc.Id.Value, design.Id, 1000, DesignOrigin.Invented, 1));
        InventionSystem.AddItem(world, npc, design, 100, world.CurrentDate.TotalHours);
        return npc;
    }

    private static (CellCoord From, CellCoord To, int Water) Trip(WorldState world, int minWater, int maxWater)
    {
        for (int y = 0; y < world.Map.Height; y++)
            for (int x = 0; x + 12 < world.Map.Width; x++)
                for (int span = 2; span <= 14 && x + span < world.Map.Width; span++)
                {
                    var (a, b) = (new CellCoord(x, y), new CellCoord(x + span, y));
                    if (WaterCrossing.CellsBetween(world.Map, a, b) is var w && w >= minWater && w <= maxWater) return (a, b, w);
                }
        throw new InvalidOperationException("sem água no mapa");
    }

    /// <summary>Mapa de região com vento de 5 m/s de oeste em toda parte.</summary>
    private static WorldState World(InventionRules? rules = null)
    {
        var (world, clock) = ScenarioRunner.Create(1, inventionRules: rules ?? Rules, costWeights: ScenarioRunner.RegionalCostWeights);
        clock.Run(world, 25); // o tempo do primeiro dia
        Assert.NotNull(LivingWorld.Simulation.Climate.WeatherNow.RowAt(world, new CellCoord(0, 0)));
        for (int y = 0; y < world.Map.Height; y++)
            for (int x = 0; x < world.Map.Width; x++) Blow(world, new CellCoord(x, y), 50, 270);
        return world;
    }

    private static void Blow(WorldState world, CellCoord cell, int decims, int from)
    {
        if (LivingWorld.Simulation.Climate.WeatherNow.RowAt(world, cell) is { } row) (row.WindDecims, row.WindFromDeg) = (decims, from);
    }

    /// <summary>A peça de ar exposta conta no mercado dela, e só como peça de ar: com a chave de antes, valia como embarcação no mercado seguinte.</summary>
    [Fact]
    public void An_air_piece_for_sale_counts_only_as_an_air_piece_in_its_own_market()
    {
        var world = World();
        Give(world, Kite);
        var ledger = world.Invention!;
        int at = ledger.Items.FindIndex(i => ledger.IsAir(i.DesignId));
        ledger.Items[at] = ledger.Items[at] with { SellerId = 1, MarketId = 5, Price = 5 };
        ledger.Touch();
        Assert.Equal(1, ledger.ListingsAt(5, AirInvention.Function));
        for (byte function = 0; function < AirInvention.Function; function++) Assert.Equal((0, 0), (ledger.ListingsAt(5, function), ledger.ListingsAt(6, function)));
    }

    [Fact]
    public void The_line_over_the_water_shortens_the_ford_and_the_craft_on_board_even_more()
    {
        var bare = World();
        var (from, to, water) = Trip(bare, 4, 5);
        double foot = WaterCrossing.ExtraCost(bare.Map, Rules, water, 0);
        var who = bare.Npcs.First(n => n.IsAlive && n.Household is not null);
        Assert.Null(AirCrossing.Of(bare, who, who.Household!.Value.Value, water, from, to));

        var withLine = World();
        var a = Give(withLine, Kite);
        var line = AirCrossing.Of(withLine, a, a.Household!.Value.Value, water, from, to);
        Assert.True(line is { Aboard: false } l && l.ExtraCost < foot, $"{line} a pé {foot}");

        var (nearFrom, nearTo, near) = Trip(bare, 1, 1); // num vau curto soltar a linha custa mais do que poupa
        Assert.True(AirCrossing.Of(withLine, a, a.Household!.Value.Value, near, nearFrom, nearTo)!.Value.ExtraCost > WaterCrossing.ExtraCost(bare.Map, Rules, near, 0));
        var (farFrom, farTo, far) = Trip(bare, 9, 12); // a linha de dois quilômetros e meio pesa mais do que esta lâmina ergue
        Assert.Null(AirCrossing.Of(withLine, a, a.Household!.Value.Value, far, farFrom, farTo));

        var light = Rules with { Air = Air with { Materials = [Air.Materials[0] with { DensityKgM3 = 20, TensileMPa = 100, ImpermeabilityPm = 1000 }] } };
        var aloft = World(light);
        var b = Give(aloft, Bag(11_000));
        var over = AirCrossing.Of(aloft, b, b.Household!.Value.Value, water, from, to);
        Assert.True(over is { Aboard: true } o && o.ExtraCost < line!.Value.ExtraCost, $"{over} linha {line}");
        Assert.True(Mobility.TravelMs(aloft, b, from, to, 1.0) < Mobility.TravelMs(bare, who, from, to, 1.0));

        Blow(aloft, from, 50, 90); // contra o vento ninguém deriva, e no vendaval ninguém sobe
        Assert.False(AirCrossing.Of(aloft, b, b.Household!.Value.Value, water, from, to) is { Aboard: true });
        Blow(aloft, from, 150, 270);
        Assert.False(AirCrossing.Of(aloft, b, b.Household!.Value.Value, water, from, to) is { Aboard: true });
        Blow(withLine, from, 10, 270); // sem vento a lâmina não sobe
        Assert.Null(AirCrossing.Of(withLine, a, a.Household!.Value.Value, water, from, to));
    }

    /// <summary>Um pano fino e forte: um balão dele leva gente.</summary>
    private static readonly InventionRules Light = Rules with { Air = Air with { Materials = [Air.Materials[0] with { DensityKgM3 = 20, TensileMPa = 100, ImpermeabilityPm = 1000 }] } };

    /// <summary>A pessoa sai para o outro lado da água com a peça na mão e o vento que se dá; devolve o que a chegada precisa.</summary>
    private static (WorldState World, Npc Who, CellCoord From, CellCoord To, TickContext Ctx) Leave(bool cargo, int wind)
    {
        var world = World(cargo ? new CargoRules().ApplyTo(Light) : Light);
        var who = Give(world, Bag(11_000));
        var (from, to, _) = Trip(world, 4, 5);
        long now = world.CurrentDate.TotalHours;
        if (cargo) world.Invention!.HoldAlso(who.Id.Value, world.Invention.Items[^1].Id);
        who.MoveTo(from, now);
        Blow(world, from, wind, 270);
        who.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Travel, now);
        AirCrossing.OnDeparture(world, who);
        world.InventionTally.FootWaterTrips = world.InventionTally.AirAboardTrips = 0;
        return (world, who, from, to, new TickContext(world, world.Rng, world.Scheduler, null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_left_on_foot_stays_on_foot_when_the_wind_turns_on_the_way(bool cargo)
    {
        var (world, who, from, to, ctx) = Leave(cargo, wind: 150);
        long left = Mobility.TravelMs(world, who, from, to, 1.0);
        Blow(world, from, 50, 270); // saiu no vendaval, em que ninguém sobe; agora daria

        Assert.Equal(left, Mobility.TravelMs(world, who, from, to, 1.0));
        InventionIntake.OnTravelArrived(world, who, from, to, world.CurrentDate.TotalHours, ctx);
        Assert.Equal((0, 1), (world.InventionTally.AirAboardTrips, world.InventionTally.FootWaterTrips));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_left_by_air_has_flown_even_if_the_wind_turns_on_the_way(bool cargo)
    {
        var (world, who, from, to, ctx) = Leave(cargo, wind: 50);
        long left = Mobility.TravelMs(world, who, from, to, 1.0);
        Blow(world, from, 150, 90); // vendaval ao contrário
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)); // e o mundo salvo no meio da ida também sabe

        Assert.Equal(left, Mobility.TravelMs(world, who, from, to, 1.0));
        Assert.Equal(left, Mobility.TravelMs(back, back.FindNpc(who.Id)!, from, to, 1.0));
        InventionIntake.OnTravelArrived(world, who, from, to, world.CurrentDate.TotalHours, ctx);
        Assert.Equal((1, 0), (world.InventionTally.AirAboardTrips, world.InventionTally.FootWaterTrips));
        Assert.Null(world.Invention!.AirMindOf(who.Id.Value)); // não perdeu tempo na água
    }

    /// <summary>#872: quem vira no meio paga o trecho andado pelo que a ida inteira foi (o vento da saída e o rumo que tinha), e a ida nova sai dali com o vento de agora.</summary>
    [Theory]
    [InlineData(50, 1, 0)]
    [InlineData(150, 0, 1)]
    public void Who_turns_midway_pays_the_stretch_by_the_way_it_was_left(int wind, int flown, int waded)
    {
        var (world, who, from, to, ctx) = Leave(cargo: false, wind);
        who.ExitBuilding();
        who.SetTravelPurpose(LivingWorld.Domain.Behavior.ActionType.Work);
        who.SetTravelLeg(to, who.ActionStartedAtMs + 4 * WorldMillis.PerHour);
        world.CurrentDate = world.CurrentDate.AddHours(3);
        world.TickDeltaMs = 2000;
        long now = world.CurrentDate.TotalMilliseconds;
        var here = TravelPose.CellAt(world, who, now);
        Assert.True(here != from && here != to && WaterCrossing.CellsBetween(world.Map, from, here) > 0, "a premissa é estar no meio, com água atrás");
        for (int y = 0; y < world.Map.Height; y++)
            for (int x = 0; x < world.Map.Width; x++) Blow(world, new CellCoord(x, y), 200 - wind, 270); // o tempo virou: quem voou não voaria, e quem foi a pé também não

        Assert.True(BehaviorDecisionSystem.TurnOnTheWay(world, ctx, who, from, now));

        Assert.Equal((flown, waded), (world.InventionTally.AirAboardTrips, world.InventionTally.FootWaterTrips));
        Assert.Equal(here, who.TravelOrigin);
    }

    /// <summary>#772: a ida ao trabalho acaba no posto guardado; a chegada conta o voo até ele, com o rumo da saída, e não até o centro do lugar.</summary>
    [Fact]
    public void The_arrival_counts_the_flight_to_the_reserved_post()
    {
        var world = World(Light);
        var who = Give(world, Bag(11_000));
        var post = world.Workplaces.Where(w => w.Building is { } b && world.FindBuilding(b)!.Position is not null).OrderBy(w => w.Id.Value).First();
        int Water(CellCoord a, CellCoord b) => LivingWorld.Simulation.Cities.Streets.StreetRoutes.WaterCells(world, a, b);
        var cells = (from y in Enumerable.Range(0, world.Map.Height) from x in Enumerable.Range(0, world.Map.Width) select new CellCoord(x, y)).ToList();
        var from = cells.First(c => c.X > post.Location.X + 1 && Water(c, post.Location) > 0 && cells.Any(s => Stand(c, s))); // o lugar fica contra o vento
        var stand = cells.First(s => Stand(from, s)); // e o posto, a favor
        bool Stand(CellCoord a, CellCoord s) => s.Y == a.Y && s.X > a.X && s.X - a.X <= 14 && Water(a, s) is >= 4 and <= 5;

        world.TickDeltaMs = 2000;
        long now = world.CurrentDate.TotalHours;
        who.Hire(post.Id);
        who.ExitBuilding();
        who.MoveTo(from, now);
        who.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Travel, now);
        who.SetTravelPurpose(LivingWorld.Domain.Behavior.ActionType.Work);
        who.SetTravelStand(stand);
        Assert.Equal(stand, LivingWorld.Simulation.Cities.StandReservation.EndOf(world, who, post.Location));
        who.SetTravelLeg(stand, who.ActionStartedAtMs + Mobility.TravelMs(world, who, from, stand, 1.0));
        AirCrossing.OnDeparture(world, who);
        world.CurrentDate = world.CurrentDate.AddHours(60);

        foreach (var other in world.Npcs) world.ReplaceNpcWakeAtMs(other.Id.Value, world.CurrentDate.TotalMilliseconds + (other == who ? 0 : WorldMillis.PerHour)); // só ela
        world.PrepareNpcWakeBatch(world.CurrentDate.TotalMilliseconds);
        world.InventionTally.AirAboardTrips = 0;
        new BehaviorDecisionSystem().Tick(world, new TickContext(world, world.Rng, world.Scheduler));

        Assert.NotEqual(from, who.CurrentLocation); // chegou
        Assert.Equal(1, world.InventionTally.AirAboardTrips); // até o centro do lugar, contra o vento, teria ido a pé
    }

    /// <summary>#614: quem parte da bancada ou da cama sai de onde o corpo está: é dali que a ida pelo ar conta.</summary>
    [Fact]
    public void The_flight_counts_from_where_the_body_left()
    {
        var (world, who, from, to, ctx) = Leave(cargo: false, wind: 50);
        long usual = Mobility.TravelMs(world, who, from, to, 1.0);
        who.MoveTo(new CellCoord(from.X, from.Y + 1), world.CurrentDate.TotalHours);
        who.SetTravelFrom(from);
        AirCrossing.OnDeparture(world, who);
        Blow(world, from, 150, 90);

        Assert.Equal(usual, Mobility.TravelMs(world, who, from, to, 1.0));
        InventionIntake.OnTravelArrived(world, who, from, to, world.CurrentDate.TotalHours, ctx);
        Assert.Equal(1, world.InventionTally.AirAboardTrips);
    }

    [Fact]
    public void A_piece_finished_after_the_departure_does_not_carry_who_is_already_on_the_way()
    {
        var (world, who, from, to, ctx) = Leave(cargo: false, wind: 50);
        long bag = world.Invention!.Items[^1].Id;
        world.Invention.PutAirTrip(world.Invention.AirTripOf(who.Id.Value)!.Value with { NextItemId = bag });

        InventionIntake.OnTravelArrived(world, who, from, to, world.CurrentDate.TotalHours, ctx);
        Assert.Equal((0, 1), (world.InventionTally.AirAboardTrips, world.InventionTally.FootWaterTrips));
    }

    /// <summary>A rotina guarda o vento de quem sai de uma casa com peça que voa, e só dela.</summary>
    [Fact]
    public void The_routine_keeps_the_wind_of_who_leaves_a_house_with_a_flying_piece()
    {
        var (world, clock) = ScenarioRunner.Create(1, inventionRules: Rules, costWeights: ScenarioRunner.RegionalCostWeights);
        clock.Run(world, 25);
        var home = Give(world, Kite).Household!.Value;
        clock.Run(world, 72);

        var trips = world.Invention!.AirTrips;
        Assert.NotNull(trips);
        Assert.All(trips!, t => Assert.Equal(home, world.FindNpc(new NpcId(t.NpcId))!.Household));
        Assert.All(trips!, t => Assert.True(t.WindDecims >= 0));
    }

    [Theory]
    [InlineData("fica")]
    [InlineData("saiu do mundo")]
    [InlineData("preso")]
    public void The_fall_scheduled_for_the_next_hour_is_void_for_who_left_the_world_or_was_arrested(string since)
    {
        var world = World();
        var sink = new Sink();
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        var who = Give(world, Bag(3000));
        int health = who.Health;
        long now = world.CurrentDate.TotalHours;
        if (since == "saiu do mundo") who.LeaveWorld(world.CurrentDate.TotalMilliseconds, now);
        if (since == "preso") LivingWorld.Simulation.Crime.CourtCustody.Put(world, who, LivingWorld.Simulation.Crime.CustodyKind.Awaiting, 1, who.CurrentLocation, null, now);

        new InventionSystem().HandleEvent(world, ctx, new ScheduledEvent(now, 0, InventionSystem.SystemName, $"F|{who.Id.Value}|{world.Invention!.Items[^1].DesignId}|3000"));

        Assert.Equal(since == "fica" ? 1 : 0, sink.Events.Count(e => e.Kind == WorldEventKind.FlightFell));
        if (since != "fica") Assert.Equal(health, who.Health);
    }

    /// <summary>#178, pela decisão da #179: quem usa ou possui vê quanto ela ergue com o vento de hoje e o que falta para levá-lo; os outros, a ideia.</summary>
    [Fact]
    public void The_sheet_of_a_flying_piece_tells_its_owner_what_it_lifts_today_and_the_others_only_the_idea()
    {
        var world = World(new CargoRules().ApplyTo(Rules) with { Haul = new HaulRules() });
        var owner = Give(world, Kite);
        var kite = world.Invention!.Items[^1];
        var at = world.FindHousehold(owner.Household!.Value)!.Location;
        var f = PhysicsEvaluator.Fly(Kite, world.InventionRules!, world.InventionRules!.AllMaterials);

        Blow(world, at, 50, 270);
        var mine = ItemReading.Of(world, kite, owner)!;
        Assert.Equal(("less", f.MassG, f.LineG(Air, 5000) * kite.QualityPm / 1000), (mine.Load, mine.MassG!.Value, mine.CapacityG!.Value));
        Assert.Equal(InventionSystem.RiderKg(owner, world.InventionRules!) * 1000L, mine.PersonShortG); // a linha não leva ninguém
        Assert.Equal(new ItemReading("less", "good", Flies: true), ItemReading.Of(world, kite, null));

        Blow(world, at, 10, 270); // quase sem vento ela não sobe
        Assert.Equal(("none", 0L), (ItemReading.Of(world, kite, owner)!.Load, ItemReading.Of(world, kite, owner)!.CapacityG!.Value));

        var light = World(new CargoRules().ApplyTo(Light) with { Haul = new HaulRules() });
        var pilot = Give(light, Bag(11_000));
        Blow(light, light.FindHousehold(pilot.Household!.Value)!.Location, 50, 270);
        Assert.Equal(("more", 0L), (ItemReading.Of(light, light.Invention!.Items[^1], pilot)!.Load, ItemReading.Of(light, light.Invention.Items[^1], pilot)!.PersonShortG!.Value));
    }

    [Fact]
    public void The_wind_of_the_day_decides_where_one_drifts()
    {
        Assert.True(AirCrossing.BlowsTowards(270, new CellCoord(0, 0), new CellCoord(10, 3)));
        Assert.False(AirCrossing.BlowsTowards(270, new CellCoord(10, 0), new CellCoord(0, 0)));
        Assert.False(AirCrossing.BlowsTowards(270, new CellCoord(0, 0), new CellCoord(0, 10)));
        // do norte: sopra para o sul, que é +y
        Assert.True(AirCrossing.BlowsTowards(0, new CellCoord(0, 0), new CellCoord(0, 10)));
    }

    [Fact]
    public void A_fall_hurts_or_kills_with_the_cause_told()
    {
        int hurt = 0, dead = 0;
        foreach (int height in (int[])[3000, 60_000])
        {
            var world = World();
            var sink = new Sink();
            var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
            var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null && n.Health > 60);
            int before = npc.Health;

            AirInvention.Fall(world, ctx, npc, Bag(3000), 7, height, new WorldRng(5));

            var fell = Assert.Single(sink.Events, e => e.Kind == WorldEventKind.FlightFell);
            Assert.StartsWith($"{npc.Id.Value}|7|{height}|", fell.Payload);
            if (npc.IsAlive) { hurt++; Assert.True(npc.Health < before); Assert.EndsWith("|ferido", fell.Payload); }
            else { dead++; Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.Accident && e.Payload.EndsWith("|" + AirInvention.FallCause)); }
        }
        Assert.Equal((1, 1), (hurt, dead));
    }

    [Fact]
    public void An_open_panel_brakes_the_fall()
    {
        int Harm(IReadOnlyList<DesignPart> parts)
        {
            var world = World();
            var sink = new Sink();
            AirInvention.Fall(world, new TickContext(world, world.Rng, world.Scheduler, sink), world.Npcs.First(n => n.IsAlive), parts, 1, 12_000, new WorldRng(5));
            return int.Parse(sink.Events.First(e => e.Kind == WorldEventKind.FlightFell).Payload.Split('|')[3]);
        }

        Assert.True(Harm([new(PartShape.Box, 8000, 8000, 1, 0, 6, 0, JointKind.Fixed, -1, 0, 0, 0)]) < Harm(Bag(3000)));
    }

    [Fact]
    public void Who_never_crossed_water_never_thinks_of_the_air_and_who_did_does()
    {
        var world = World(Rules with { Air = Air with { IdeaPm = 1000 } });
        var npc = world.Npcs.First(n => n.IsAlive);
        var water = new InventionMind(npc.Id.Value, 0, 0, 3, 0, FailureMode.None, null, 0);

        Assert.False(AirInvention.Thinks(world, npc, water, new WorldRng(1)));
        AirInvention.Crossed(world, npc, 4);
        Assert.True(AirInvention.Thinks(world, npc, water, new WorldRng(1)));
        Assert.Equal(AirCrossing.Metres(world, 4), world.Invention!.AirMindOf(npc.Id.Value)!.Value.NeedMl);
    }

    /// <summary>A mesma pessoa com a mesma ideia: começa o que termina no prazo que aceita e larga o que levaria a vida inteira.</summary>
    [Fact]
    public void Nobody_starts_what_would_take_longer_than_the_days_they_accept()
    {
        (long Tried, long Dropped) Of(int days)
        {
            var world = World(Rules with { Air = Air with { MaxBuildDays = days } });
            var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null);
            AirInvention.Crossed(world, npc, 4);
            for (ulong i = 0; i < 20; i++)
                AirInvention.Start(world, new TickContext(world, world.Rng, world.Scheduler, null), npc, new InventionMind(npc.Id.Value, 900, 0, 0, 0, FailureMode.None, null, 0), 0, new WorldRng(i), 0);
            long now = world.CurrentDate.TotalHours;
            Assert.All(world.PendingEvents.Where(e => e.Payload?.StartsWith("A|", StringComparison.Ordinal) == true),
                e => Assert.InRange((e.TargetTick - now) / world.Calendar.HoursPerDay, 0, days));
            return (world.InventionTally.AirAttempts, world.InventionTally.AirIdeasDiscarded);
        }

        Assert.Equal((0L, 20L), Of(1));
        Assert.True(Of(360).Tried > 0);
    }

    /// <summary>Copiar o que viu voar, ou fazer de novo o que já sabe, tem o mesmo prazo de quem inventa.</summary>
    [Theory]
    [InlineData(360, true)]
    [InlineData(1, false)]
    public void A_copy_and_a_known_piece_respect_the_days_too(int days, bool starts)
    {
        var world = World(Rules with { Air = Air with { MaxBuildDays = days } });
        var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null);
        var ctx = new TickContext(world, world.Rng, world.Scheduler, null);
        Assert.Equal(starts, AirInvention.InTime(world, npc, Kite)); // a mesma conta decide quem refaz o que sabe

        AirInvention.StartCopy(world, ctx, npc, Design.Create(Kite, 1, 0, 0, 0, DesignOrigin.Invented), DesignOrigin.Copied, Kite, world.CurrentDate.TotalHours);

        Assert.Equal(starts, world.InventionTally.AirAttempts == 1);
        Assert.Equal(starts, world.PendingEvents.Any(e => e.Payload?.StartsWith("A|", StringComparison.Ordinal) == true));
    }

    [Fact]
    public void Absent_the_block_the_world_keeps_its_hash_and_the_snapshot_brings_the_idea_back()
    {
        var plain = ScenarioRunner.Create(1, inventionRules: InventionRules.Default).World;
        Assert.DoesNotContain("AirDesigns", WorldSnapshot.Serialize(plain));
        Assert.DoesNotContain("\"Air\"", WorldSnapshot.Serialize(plain));

        var world = World();
        AirInvention.Crossed(world, Give(world, Kite), 4);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(world.Invention!.AirDesigns, back.Invention!.AirDesigns);
    }

    /// <summary>#196: o protótipo do ar também só anda pelas horas de quem está na bancada, e quem passa e tem água a vencer guarda o que viu.</summary>
    [Fact]
    public void The_flying_piece_is_made_at_the_bench_and_who_saw_it_remembers()
    {
        var world = World(Rules with { PrototypeNeedsPresence = true });
        var ctx = new TickContext(world, world.Rng, world.Scheduler, null);
        var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null);
        npc.GainSkill(new LivingWorld.Domain.Population.Skills.SkillType(world.InventionRules!.CraftSkillId), 100, 100);
        var other = world.Npcs.First(n => n.IsAlive && n.Household != npc.Household && n.City == npc.City);
        world.Invention!.PutMind(new InventionMind(other.Id.Value, 500, 0, 0, 0, FailureMode.None, null, 0));
        var kite = Design.Create(Kite, 1, 0, 0, 0, DesignOrigin.Invented);

        AirInvention.StartCopy(world, ctx, npc, kite, DesignOrigin.Copied, Kite, world.CurrentDate.TotalHours);

        var work = PrototypeBench.Of(world, npc)!;
        Assert.DoesNotContain(world.Scheduler.Snapshot(), e => e.Payload?.StartsWith("A|", StringComparison.Ordinal) == true);
        work.Steps.RemoveRange(0, work.Steps.Count - 1);
        work.Steps[0] = work.Steps[0] with { MinutesLeft = 1, Indoors = true };
        long now = world.CurrentDate.TotalHours;
        var bench = new CellCoord(work.Steps[0].X, work.Steps[0].Y);
        npc.MoveTo(bench, now);
        other.MoveTo(bench, now);
        work.SessionTick = now - 2;
        PrototypeBench.Clock(world, ctx, npc, now - 2, now);

        Assert.Null(PrototypeBench.Of(world, npc));
        int seen = world.Invention.Minds[world.Invention.MindIndex(other.Id.Value)].SeenDesignId;
        Assert.True(world.Invention.IsAir(seen));
        Assert.Contains(world.Invention.KnownBy(npc.Id.Value), k => k.DesignId == seen);
    }
}
