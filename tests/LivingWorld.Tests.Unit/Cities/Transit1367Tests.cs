using System.Text.Json.Nodes;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Transit;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1367/#1541: o ônibus: com motorista no turno ele atravessa a cidade na hora, e quem trabalha no centro vai e volta nele sem ninguém mandar; quem joga sobe e desce pela mesma porta.</summary>
public class Transit1367Tests
{
    private const int Garage = 316, Minute = 60_000;

    private static JsonObject Map(string id = "serra-clara") => JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", id + ".json")))!.AsObject();

    private static (WorldState World, WorldClock Clock) Open(JsonObject root)
    {
        var open = new LivingWorld.Api.Packs.PackLibrary(null).Open(root.ToJsonString());
        Assert.True(open.IsSuccess, open.Error);
        var loaded = ScenarioLoaderV2.LoadWorld(open.Value!);
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value;
    }

    /// <summary>O mundo anda de hora em hora até as <paramref name="hour"/> do dia <paramref name="day"/> (0 é o primeiro).</summary>
    private static void To(WorldState world, WorldClock clock, int day, int hour) =>
        clock.Run(world, (day * TransitBuses.DayMs(world) + hour * WorldMillis.PerHour - world.CurrentDate.TotalMilliseconds) / WorldMillis.PerHour);

    private static bool Until(WorldState world, WorldClock clock, int minutes, Func<bool> done)
    {
        for (int i = 0; i < minutes && !done(); i++) clock.Tick(world, Minute);
        return done();
    }

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    [Fact]
    public void A_resident_goes_to_work_and_back_by_bus_pays_and_is_seen_on_the_way()
    {
        var (world, clock) = Open(Map());
        To(world, clock, 3, 7);
        var garage = world.Workplaces.Single(w => w.LocationType.Id == Garage);
        bool Bound(TransitSeat s) => s.Phase == TransitSeat.Wait && world.Careers!.JobOf(s.Who) is { ReturnMs: > 0 };
        long till = garage.Treasury.Amount, fares = world.Transit!.Fares;
        Assert.True(Until(world, clock, 180, () => world.Transit!.Seats.Any(Bound)), "ninguém foi à parada");
        var seat = world.Transit!.Seats.First(Bound);
        var who = world.FindNpc(new NpcId(seat.Who))!;
        var job = world.Careers!.JobOf(seat.Who)!;
        var route = world.Transit!.RouteOf(seat.Line, seat.City)!;
        Assert.Equal(route.Stops[seat.Stop].Cell, TransitRides.SpotOf(world, who));
        Assert.Contains(City(world).Npcs, n => n.Id == who.Id); // à vista na parada, e não sumida
        who.CreditWallet(new Money(200)); // a conta da casa vence às 8 h e leva o que houver: sem troco a volta seria a pé
        long purse = who.Wallet.Amount;

        Assert.True(Until(world, clock, 30, () => world.Transit!.Of(seat.Who)?.Phase == TransitSeat.Ride), "não subiu");
        Assert.Equal(purse - world.TransitRules!.Lines[0].Price, who.Wallet.Amount);
        var bus = Assert.Single(City(world).Cars, c => c.Id < 0);
        Assert.Contains(seat.Who, bus.Trip!.Riders!);
        Assert.NotNull(world.FindNpc(new NpcId(bus.Trip.Driver)));
        Assert.Contains(City(world).VehicleModels, m => m.Id == bus.Model);

        Assert.True(Until(world, clock, 30, () => world.Transit!.Of(seat.Who)?.Phase == TransitSeat.Out), "não chegou ao centro");
        Assert.True(world.CurrentDate.TotalMilliseconds <= job.WorkEndMs && job.ArriveMs < job.WorkEndMs);
        Assert.DoesNotContain(City(world).Npcs, n => n.Id == who.Id);
        To(world, clock, 3, (int)(job.WorkEndMs % TransitBuses.DayMs(world) / WorldMillis.PerHour));
        Assert.True(Until(world, clock, 90, () => world.Transit!.Of(seat.Who)?.Phase == TransitSeat.Ride), "não pegou o de volta");
        Assert.True(Until(world, clock, 60, () => !CareerWork.IsAway(world, who)), "não chegou em casa");
        Assert.Null(world.Transit!.Of(seat.Who));
        Assert.True(CriticalNeeds.AtHomeNow(world, who));
        Assert.True(world.Transit!.Fares >= fares + 2 && garage.Treasury.Amount != till);
    }

    private static LivingScopeState City(WorldState world) => LivingScopeProjector.Build(world, new VisualScope(VisualScopeKind.City, world.ActiveCities().Single().Id.ToString()));

    [Fact]
    public void Without_a_driver_there_is_no_bus_and_people_reach_work_another_way()
    {
        var root = Map();
        root["Workplaces"]!.AsArray().Single(w => (int)w!["LocationTypeId"]! == Garage)!["MaxVacancies"] = 0;
        var starts = root["CareerStart"]!.AsArray();
        foreach (var s in starts.Where(s => s!["Career"]!.ToString().StartsWith("onibus", StringComparison.Ordinal)).ToList()) starts.Remove(s);
        var (world, clock) = Open(root);
        To(world, clock, 3, 12);
        Assert.True(world.Transit!.Routes.Single().Stops.Count > 1); // as placas estão lá
        Assert.Equal((0, 0), (world.Transit.Made, world.Transit.Fares));
        Assert.Empty(world.Transit.Seats);
        var town = world.Workplaces.Single(w => w.LocationType.Id == 2 && w.Building is null);
        Assert.Contains(world.Careers!.Jobs, j => j.Employer == town.Id.Value && j.ReturnMs > 0);
    }

    /// <summary>Foi trabalhar de ônibus, e os motoristas morrem à tarde: a volta não é de graça nem na hora. Ela vem a pé, mais tarde, sem pagar passagem.</summary>
    [Fact]
    public void When_the_bus_back_does_not_come_the_resident_walks_home_late_and_pays_nothing()
    {
        var (world, clock) = Open(Map());
        To(world, clock, 3, 7);
        Assert.True(Until(world, clock, 240, () => world.Transit!.Seats.Any(s => s.Phase == TransitSeat.Out && world.Careers!.JobOf(s.Who) is { ReturnMs: > 0 })), "ninguém chegou ao centro de ônibus");
        var seat = world.Transit!.Seats.First(s => s.Phase == TransitSeat.Out && world.Careers!.JobOf(s.Who) is { ReturnMs: > 0 });
        var who = world.FindNpc(new NpcId(seat.Who))!;
        long planned = world.Careers!.JobOf(seat.Who)!.ReturnMs, fares = world.Transit.Fares;
        var garage = world.Workplaces.Single(w => w.LocationType.Id == Garage);
        foreach (var driver in world.Careers.Jobs.Where(j => j.Employer == garage.Id.Value).Select(j => world.FindNpc(new NpcId(j.Npc))!).ToList()) driver.Die(world.CurrentDate);
        Assert.True(Until(world, clock, 16 * 60, () => !CareerWork.IsAway(world, who)), "não voltou");
        Assert.True(world.CurrentDate.TotalMilliseconds >= planned + 10 * Minute, $"voltou às {CareerWork.Clock(world, world.CurrentDate.TotalMilliseconds)}, na hora do ônibus que não veio");
        Assert.Equal(fares, world.Transit!.Fares);
        Assert.Null(world.Transit.Of(seat.Who));
        Assert.Empty(world.Transit.Runs);
    }

    /// <summary>Com a quebra certa no dado, dali até a noite nenhuma viagem sai; de manhã ele volta. Sem ela no dado, nunca quebra.</summary>
    [Fact]
    public void A_broken_bus_stays_in_the_garage_until_the_next_day()
    {
        var (whole, _) = Open(Map());
        var line = whole.TransitRules!.Lines[0] with { Breakdown = 1 };
        var city = whole.ActiveCities().Single().Id.Value;
        long day = TransitBuses.DayMs(whole);
        for (int d = 0; d < 5; d++)
        {
            Assert.False(TransitBuses.Broken(whole, line, city, d * day)); // de madrugada já está consertado
            Assert.True(TransitBuses.Broken(whole, line, city, d * day + line.ToHour * WorldMillis.PerHour));
            Assert.False(TransitBuses.Broken(whole, line with { Breakdown = 0 }, city, d * day + line.ToHour * WorldMillis.PerHour));
        }
    }

    [Fact]
    public void The_same_seed_gives_the_same_trips_and_a_save_in_the_middle_of_one_goes_on()
    {
        var (a, ca) = Open(Map());
        var (b, cb) = Open(Map());
        To(a, ca, 3, 8);
        To(b, cb, 3, 8);
        Assert.NotEmpty(a.Transit!.Seats);
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(b));
        var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a));
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(again));
        Assert.Equal(a.Transit.Seats, again.Transit!.Seats);
        Assert.Equal(a.TransitRules!.Lines.Select(l => l.Id), again.TransitRules!.Lines.Select(l => l.Id));
        ca.Run(a, 12);
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(again, 12);
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(again)); // o reaberto segue igual até a volta do trabalho
    }

    [Fact]
    public void A_player_boards_at_a_stop_rides_seated_and_gets_off_at_the_chosen_one()
    {
        var (world, clock) = Open(Map());
        To(world, clock, 3, 9);
        var route = world.Transit!.Routes.Single();
        var who = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 20 and <= 60 && !CareerWork.IsAway(world, n) && n.Employer is null && n.Wallet.Amount >= 10);
        world.Careers!.Jobs.RemoveAll(j => j.Npc == who.Id.Value); // de folga: o turno não chama ninguém no meio da viagem
        Assert.True(who.Incarnate("p").IsSuccess);
        who.ExitBuilding();
        who.MoveTo(route.Stops[1].Cell, 0);
        Assert.Contains(LifeRequests.ForSelf(world, who), u => u.Id == "bus:centro:1:4");
        long purse = who.Wallet.Amount;
        var asked = LifeRequests.Do(world, Ctx(world), who, -1, "bus:centro:1:4");
        Assert.True(asked.IsSuccess, asked.Error);
        Assert.False(LifeRequests.Do(world, Ctx(world), who, -1, "bus:centro:3:4").IsSuccess); // não está naquela parada

        bool rode = false;
        for (int i = 0; i < 90 * 60 && world.Transit!.Of(who.Id.Value) is { } seat; i++)
        {
            if (seat.Phase == TransitSeat.Ride) { rode = true; Assert.NotNull(TransitRides.Aboard(world, who)); }
            clock.Tick(world, 1000);
        }

        Assert.True(rode, "o ônibus não a levou");
        Assert.Null(world.Transit!.Of(who.Id.Value));
        Assert.Equal(route.Stops[4].Cell, who.CurrentLocation);
        Assert.Equal(purse - 4, who.Wallet.Amount);
    }

    [Fact]
    public void When_the_driver_dies_on_the_way_the_passenger_gets_off_near_the_bus_and_not_where_it_got_on()
    {
        var (world, clock) = Open(Map());
        To(world, clock, 3, 9);
        var route = world.Transit!.Routes.Single();
        var who = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 20 and <= 60 && !CareerWork.IsAway(world, n) && n.Employer is null && n.Wallet.Amount >= 10);
        world.Careers!.Jobs.RemoveAll(j => j.Npc == who.Id.Value);
        Assert.True(who.Incarnate("p").IsSuccess);
        who.ExitBuilding();
        who.MoveTo(route.Stops[1].Cell, 0);
        Assert.True(LifeRequests.Do(world, Ctx(world), who, -1, "bus:centro:1:4").IsSuccess);
        for (int i = 0; i < 90 * 60 && Far(who.CurrentLocation, route.Stops[3].Cell) > 4; i++) clock.Tick(world, 1000);
        Assert.Equal(TransitSeat.Ride, world.Transit!.Of(who.Id.Value)!.Phase);

        world.FindNpc(new NpcId(world.Transit.Runs.Single().Driver))!.Die(world.CurrentDate);
        for (int i = 0; i < 30 * 60 && world.Transit!.Of(who.Id.Value) is not null; i++) clock.Tick(world, 1000);
        Assert.Null(world.Transit!.Of(who.Id.Value));
        Assert.True(Far(who.CurrentLocation, route.Stops[1].Cell) > Far(who.CurrentLocation, route.Stops[3].Cell), $"desceu em {who.CurrentLocation}");

        static int Far(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }

    [Theory]
    [InlineData("altos-do-varal")]
    [InlineData("bairro-das-horas")]
    [InlineData("campina-do-poente")]
    [InlineData("ladeira-das-andorinhas")]
    [InlineData("noite-do-berco")]
    [InlineData("porto-aurora")]
    [InlineData("sandbox-casal")]
    [InlineData("serra-clara")]
    [InlineData("vale-da-brasa")]
    public void Every_modern_map_has_a_line_through_its_streets_with_stops_off_the_road(string map)
    {
        var (world, clock) = Open(Map(map));
        clock.Run(world, 1);
        int depots = world.Workplaces.Count(w => w.LocationType.Id == Garage);
        Assert.True(depots > 0);
        Assert.Equal(depots, world.Transit!.Routes.Count(r => r.Stops.Count >= 2));
        int reach = world.TransitRules!.Lines.Single().ReachCells; // no mapa de várias cidades ligadas por rodovia, a linha de cada uma não atravessa para a vizinha
        foreach (var route in world.Transit.Routes)
        {
            Assert.All(route.Stops, s => Assert.True(world.Map.TryGetCell(s.Cell, out _)));
            var at = world.ActiveCities().Single(c => c.Id.Value == route.City).Location;
            Assert.All(route.Points, p => Assert.True(Math.Max(Math.Abs(p.X / 2 - at.X), Math.Abs(p.Y / 2 - at.Y)) <= reach, $"{p.X / 2},{p.Y / 2} fora do alcance de {at}"));
        }
    }

    [Theory]
    [InlineData("Price", "-1", "Price")]
    [InlineData("EveryMin", "1", "EveryMin")]
    [InlineData("Vehicle", "\"nave\"", "'nave'")]
    [InlineData("AwayMin", "3", "AwayMin")]
    [InlineData("Color", "\"azul\"", "Color")]
    [InlineData("ReachCells", "20", "ReachCells")]
    public void Wrong_data_is_refused_with_the_field(string field, string value, string says)
    {
        var line = JsonNode.Parse("""{"Id": "a", "Name": "Linha", "Toward": "Centro", "EmployerType": 316, "Vehicle": "bus"}""")!.AsObject();
        Assert.True(WorldRulesScenarioLoader.LoadTransit(new JsonObject { ["Transit"] = new JsonObject { ["Lines"] = new JsonArray(line.DeepClone()) } }.ToJsonString()).IsSuccess);
        line[field] = JsonNode.Parse(value);
        var loaded = WorldRulesScenarioLoader.LoadTransit(new JsonObject { ["Transit"] = new JsonObject { ["Lines"] = new JsonArray(line) } }.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(says, loaded.Error);
    }

    /// <summary>Na metrópole mais comprida, o trajeto feito no primeiro dia continua valendo nos outros: nenhuma parada cai no quintal de alguém, e ele não é refeito a cada manhã.</summary>
    [Fact]
    public void The_route_made_on_the_first_day_is_still_good_on_the_next()
    {
        var (world, clock) = Open(Map("campina-do-poente"));
        To(world, clock, 0, 23);
        var first = world.Transit!.Routes.Where(r => r.Points.Count > 0).ToList();
        Assert.True(first.Count >= 2, $"{first.Count} trajetos");
        To(world, clock, 2, 23);
        foreach (var route in first) Assert.Same(route.Points, world.Transit!.RouteOf(route.Line, route.City)!.Points);
    }

    /// <summary>Onde a rua da borda está apertada pelas vagas (esta semente), o ônibus entra pela boca da avenida em vez de a linha não existir.</summary>
    [Fact]
    public void A_line_uses_the_mouth_of_the_avenue_when_the_border_street_is_too_tight()
    {
        var root = Map("vale-da-brasa");
        root["Seed"] = 22;
        var (world, clock) = Open(root);
        To(world, clock, 0, 9);
        Assert.True(Assert.Single(world.Transit!.Routes).Stops.Count >= 2);
    }

    [Fact]
    public void A_world_without_the_block_has_no_bus_in_its_state()
    {
        var root = Map("sandbox-casal");
        var names = root["CatalogExtends"]!.AsArray();
        names.Remove(names.Single(n => n!.ToString() == "transit"));
        var (world, _) = Open(SandboxFixtures.WithoutNewShops(root));
        Assert.Null(world.TransitRules);
        Assert.DoesNotContain("\"TransitRules", WorldSnapshot.Serialize(world));
    }
}
