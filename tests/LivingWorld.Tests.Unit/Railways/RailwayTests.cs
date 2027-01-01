using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Railways;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergencies;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Railways;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Packs;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Railways;

/// <summary>#1505: as linhas de trem do cenário: o horário sai só do relógio; quem joga embarca, paga e viaja; o morador passeia e volta; sem o bloco, nada muda.</summary>
public class RailwayTests
{
    private const int West = 20, East = 110, Row = 100;

    /// <summary>A mesma linha e as mesmas contas de <c>test_rails_1505.gd</c>: o cliente põe o trem onde o motor o tem.</summary>
    private static RailLine Line(int trains = 2) => new("expresso", "Expresso", [[0.0, 10.0], [100.0, 10.0], [100.0, 210.0]], [new("A", [10, 9]), new("B", [90, 9]), new("C", [100, 190])])
    { Mps = 20, Accel = 2, DwellSeconds = 10, Trains = trains };

    private static string Block(double trips = 0, string more = "") =>
        $$$"""{"Railways":{"TripsPerYear":{{{trips.ToString(System.Globalization.CultureInfo.InvariantCulture)}}},"Spend":1,"StayHours":1{{{more}}},"Lines":[{"Id":"expresso","Name":"Expresso","Path":[[10,100],[118,100]],"Stops":[{"Name":"Oeste","At":[{{{West}}},{{{Row}}}]},{"Name":"Leste","At":[{{{East}}},{{{Row}}}]}],"Price":2}]}}""";

    private static (WorldState, WorldClock) World(double trips = 0) => PackFixtures.World(PackFixtures.Village, PackFixtures.Pack("trem", trips == 0 ? Block() : Block(trips).Replace("[20,100]", "[44,60]").Replace("[110,100]", "[64,60]").Replace(",100]", ",60]")));

    [Fact]
    public void The_timetable_is_the_one_the_client_draws()
    {
        var times = new RailTimes(Line(), 1.5);
        Assert.Equal([15.75, 135.75, 420.75], times.MarksM);
        Assert.Equal(2 * (15492 + 24250 + 20000), times.CycleMs);
        Assert.Equal(15.75, times.MetresAt(9_999));
        Assert.Equal(15.75 + 4, times.MetresAt(12_000), 3);
        Assert.Equal(135.75 + 180, times.MetresAt(10_000 + 15_492 + 10_000 + 14_000), 3);
        Assert.Equal(420.75 - 4, times.MetresAt(times.CycleMs / 2 + 12_000), 3);
    }

    [Fact]
    public void No_tree_stands_by_the_rails_and_the_rest_of_the_map_keeps_its_own()
    {
        var (world, _) = World();
        var zones = new List<PlayerNature.ClearZone>();
        RailTrips.AddClearings(world, zones);
        bool Free(int x, int y) => zones.Any(z => x >= z.X && x < z.X + z.Width && y >= z.Y && y < z.Y + z.Height);
        foreach (int x in new[] { 10, West, 64, East, 118 })
            Assert.True(Free(x, Row - 5) && Free(x, Row) && Free(x, Row + 5));
        Assert.False(Free(64, Row - 9) || Free(64, Row + 9) || Free(1, Row));
        var (plain, _) = PackFixtures.World(PackFixtures.Village);
        zones.Clear();
        RailTrips.AddClearings(plain, zones);
        Assert.Empty(zones);
    }

    [Theory]
    [InlineData(0, 2), InlineData(2, 0), InlineData(1, 0), InlineData(0, 1)]
    public void Who_boards_when_the_doors_close_arrives_when_the_ride_ends(int from, int to)
    {
        var (line, times) = (Line(), new RailTimes(Line(), 1.5));
        long now = 987_654_321, wait = times.WaitMs(from, to, now), ride = times.RideMs(from, to);
        Assert.InRange(wait, 0, times.CycleMs / line.Trains);
        var (sx, sy) = times.Spot(times.MarksM[from]);
        var (ex, ey) = times.Spot(times.MarksM[to]);
        Assert.Equal((sx, sy), times.On(from, to, 0));
        var end = times.On(from, to, ride);
        Assert.Equal(ex, end.X, 6);
        Assert.Equal(ey, end.Y, 6);
        // e um dos trens sai mesmo naquela hora
        Assert.Contains(Enumerable.Range(0, line.Trains), k => Math.Abs(times.MetresAt(now + wait + 1000 + times.CycleMs * k / line.Trains) - times.MarksM[from]) is > 0.9 and < 1.1);
    }

    [Theory]
    [InlineData("\"Path\":[[10,100],[118,100]]", "\"Path\":[[10,100]]", "Path")]
    [InlineData("\"Price\":2", "\"Price\":-1", "Price")]
    [InlineData("\"At\":[110,100]", "\"At\":[15,100]", "ordem do trilho")]
    public void A_line_that_cannot_run_is_refused_with_the_reason(string was, string becomes, string why)
    {
        var merged = LivingWorld.Simulation.Packs.WorldPackMerger.Apply(PackFixtures.Village, [PackFixtures.Pack("trem", Block())]);
        string json = System.Text.Json.Nodes.JsonNode.Parse(merged.Value!.Json)!.ToJsonString();
        Assert.Contains(was, json);
        var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(json.Replace(was, becomes));
        Assert.False(loaded.IsSuccess);
        Assert.Contains(why, loaded.Error);
    }

    [Fact]
    public void The_player_waits_pays_rides_along_the_rails_and_gets_off()
    {
        var (w, clock) = World();
        w.UsePlayers(w.Players with { BodyPace = false });
        clock.Run(w, 1);
        clock.Run(w, 1, 1000); // daqui em diante, segundo a segundo
        var hero = w.AliveNpcIndex.Alive.First(n => n.AgeYears(w.CurrentDate) >= 18);
        hero.Incarnate("jogo");
        Assert.DoesNotContain(LifeRequests.ForSelf(w, hero), u => u.Id.StartsWith("rail:"));
        Place(w, hero, new CellCoord(West, Row));
        var use = Assert.Single(LifeRequests.ForSelf(w, hero), u => u.Id.StartsWith("rail:"));
        Assert.Contains("Leste", use.Name);
        hero.CreditWallet(new Money(10));
        long money = hero.Wallet.Amount, treasury = w.ActiveCities().Sum(c => c.Treasury.Amount);
        Assert.True(RailTrips.Board(w, new TickContext(w, w.Rng, w.Scheduler, new AllEvents()), hero, "expresso:1").IsSuccess);
        Assert.Equal(money, hero.Wallet.Amount); // só paga ao subir

        var seen = new List<int>();
        for (int s = 0; s < 400 && !(seen.Count > 0 && w.Railways!.Of(hero.Id.Value) is null); s++)
        {
            clock.Run(w, 1, 1000);
            if (RailTrips.Aboard(w, hero.Id) is not null && (seen.Count == 0 || seen[^1] != hero.CurrentLocation.X)) seen.Add(hero.CurrentLocation.X);
        }

        Assert.Equal(new CellCoord(East, Row), hero.CurrentLocation);
        Assert.Equal((money - 2, treasury + 2), (hero.Wallet.Amount, w.ActiveCities().Sum(c => c.Treasury.Amount)));
        Assert.True(seen.Count >= 4 && seen.SequenceEqual(seen.Order()), string.Join(' ', seen));
    }

    [Fact]
    public void Who_left_the_platform_or_has_no_money_misses_the_train()
    {
        var (w, clock) = World();
        clock.Run(w, 1);
        clock.Run(w, 1, 1000);
        var hero = w.AliveNpcIndex.Alive.First(n => n.AgeYears(w.CurrentDate) >= 18);
        hero.Incarnate("jogo");
        var (home, ctx) = (hero.CurrentLocation, new TickContext(w, w.Rng, w.Scheduler, new AllEvents()));
        Assert.Contains("parada", RailTrips.Board(w, ctx, hero, "expresso:1").Error);
        Place(w, hero, new CellCoord(West, Row));
        hero.CreditWallet(new Money(10));
        Assert.True(RailTrips.Board(w, ctx, hero, "expresso:1").IsSuccess);
        Place(w, hero, home);
        long money = hero.Wallet.Amount;
        clock.Run(w, 200, 1000);
        Assert.Equal((home, money), (hero.CurrentLocation, hero.Wallet.Amount));
        Assert.Null(w.Railways!.Of(hero.Id.Value));
    }

    /// <summary>Assumido ou desmaiado no vagão, o corpo segue até a parada: ninguém é solto sobre os trilhos.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_is_taken_over_or_faints_aboard_still_gets_off_at_a_station(bool taken)
    {
        var (w, clock) = World();
        clock.Run(w, 1);
        clock.Run(w, 1, 1000);
        var npc = w.AliveNpcIndex.Alive.First(n => n.AgeYears(w.CurrentDate) >= 18);
        var ctx = new TickContext(w, w.Rng, w.Scheduler, new AllEvents());
        Place(w, npc, new CellCoord(West, Row));
        npc.CreditWallet(new Money(10));
        Scenes.Keep(npc, RailSeat.Go, 0, npc.CurrentLocation, ctx.CurrentMs, ctx.CurrentMs + 6 * WorldMillis.PerHour, RailTrips.Action);
        w.SetRailways(w.Railways!.Put(new RailSeat(npc.Id.Value, "expresso", 0, 1, RailSeat.Wait, ctx.CurrentMs + 1000) { ShopPlus = 1 }));
        ctx.ScheduleEventAtMs(ctx.CurrentMs + 1000, RailSystem.SystemName, $"{RailSystem.Step}|{npc.Id.Value}|{ctx.CurrentMs + 1000}");
        for (int s = 0; s < 60 && !(RailTrips.Aboard(w, npc.Id) is not null && npc.CurrentLocation.X > West + 3); s++) clock.Run(w, 1, 1000);
        Assert.NotNull(RailTrips.Aboard(w, npc.Id));

        if (taken) Assert.True(new PlayerService(new AllEvents()).Incarnate(w, npc.Id, "jogo", PossessionMode.Full).IsSuccess);
        else npc.SetBodyTask(null);
        for (int s = 0; s < 200 && w.Railways!.Of(npc.Id.Value) is not null; s++)
        {
            Assert.NotNull(RailTrips.Aboard(w, npc.Id));
            clock.Run(w, 1, 1000);
        }

        Assert.Equal(new CellCoord(East, Row), npc.CurrentLocation);
        Assert.False(RailTrips.Holds(npc));
    }

    [Fact]
    public void The_routine_never_takes_a_traveller_home_in_the_middle_of_the_trip()
    {
        var (w, clock) = World(300);
        int looked = 0;
        for (int h = 0; h < 24 * 6; h++)
        {
            clock.Run(w, 1);
            foreach (var seat in w.Railways!.Seats.Where(s => s.Phase is RailSeat.Stay))
            {
                var npc = w.FindNpc(new NpcId(seat.Who))!;
                Assert.True(RailTrips.Holds(npc));
                Assert.Equal((ActionType.Idle, npc.BodyTask!.CellX, npc.BodyTask.CellY), (npc.CurrentAction, npc.CurrentLocation.X, npc.CurrentLocation.Y));
                looked++;
            }
        }

        Assert.True(looked > 0, "ninguém ficou de visita");
    }

    [Fact]
    public void Folk_take_a_day_trip_and_sleep_at_home_and_the_same_seed_gives_the_same_world()
    {
        string Run()
        {
            var (w, clock) = World(300);
            int trips = 0, told = 0;
            for (int h = 0; h < 24 * 6; h++)
            {
                clock.Run(w, 1);
                if (w.Railways!.Seats.Count > 0) trips++;
                told += w.CanonicalMemories.Concat(w.VolatileMemories).Count(m => m.Content.Contains("Expresso"));
                if (w.CurrentDate.TotalHours % 24 is >= 20 or < 7) Assert.Empty(w.Railways.Seats); // ninguém dorme fora
            }

            Assert.True(trips > 0, "ninguém viajou");
            Assert.True(told > 0, $"{trips} viagens e nenhuma lembrança");
            return WorldSnapshot.Serialize(w);
        }

        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void Without_the_block_the_world_has_no_trains_and_a_trip_survives_the_save()
    {
        var (plain, _) = PackFixtures.World(PackFixtures.Village);
        Assert.DoesNotContain("Railways", WorldSnapshot.Serialize(plain));
        var (w, clock) = World();
        clock.Run(w, 1);
        clock.Run(w, 1, 1000);
        var hero = w.AliveNpcIndex.Alive.First(n => n.AgeYears(w.CurrentDate) >= 18);
        hero.Incarnate("jogo");
        Place(w, hero, new CellCoord(West, Row));
        hero.CreditWallet(new Money(10));
        Assert.True(RailTrips.Board(w, new TickContext(w, w.Rng, w.Scheduler, new AllEvents()), hero, "expresso:1").IsSuccess);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(w));
        Assert.Equal(w.Railways!.Of(hero.Id.Value), back.Railways!.Of(hero.Id.Value));
        Assert.Equal(w.RailRules!.Lines[0].Name, back.RailRules!.Lines[0].Name);
    }
}
