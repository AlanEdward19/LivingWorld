using LivingWorld.Domain.Cosmos;
using LivingWorld.Simulation.Cosmos;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cosmos.CosmosFixtures;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#1179: a viagem até aqui: combustível, avaria e perigos do caminho decidem se alguém chega. Função pura da semente, do dado e das ordens.</summary>
public sealed class PassageTests(ITestOutputHelper output)
{
    private const long Century = 36525L * Day;

    /// <summary>Uma nave em que nada dá errado: tanque e suporte de sobra, sem radiação nem perigo.</summary>
    internal static readonly CraftRules Calm = new() { FuelMargin = new(2, 2), SupportMargin = new(3, 3), RadiationSvPerYear = 0, FoundPerYear = 0 };

    private static CosmosRules Rules(CraftRules? craft, double perCentury = 30) =>
        new() { Events = new() { Ends = new() { PerCentury = perCentury }, Exodus = new() { PerEnd = 1, Craft = craft } } };

    private static CraftRules MenuCraft() => CosmosScenarioBlock.Load(File.ReadAllText(Path.Combine(Cities.SandboxFixtures.RepoRoot(), "scenarios", "cosmos", "menu.json"))).Value!.Events.Exodus!.Craft!;

    /// <summary>A primeira viagem longa de um universo com esta nave, no instante em que parte.</summary>
    private static (CosmosWorld World, Castaway Who) First(CraftRules craft, ulong seed = 1)
    {
        var world = Of(Rules(craft), seed);
        var plain = Of(Rules(null), seed).Events.Castaways(0, Century)[0];
        return (world, world.Events.Underway(plain.Voyage.DepartMs).Single(c => c.Id == plain.Id));
    }

    private static long At(Castaway who, double share) => who.Voyage.DepartMs + (long)((who.Voyage.ArriveMs - who.Voyage.DepartMs) * share);

    private static VoyageOrder Order(Castaway who, double share, VoyageOrderKind kind) => new(who.Id, who.End.StartMs, At(who, share), kind);

    [Fact]
    public void A_craft_in_which_nothing_goes_wrong_brings_the_same_people_at_the_same_instant()
    {
        var before = Of(Rules(null)).Events.Castaways(0, Century);
        var after = Of(Rules(Calm)).Events.Castaways(0, Century);
        Assert.NotEmpty(before);
        Assert.Equal(before.Select(c => (c.Id, c.Voyage, c.DepartAgeYears)), after.Select(c => (c.Id, c.Voyage, c.DepartAgeYears)));
        Assert.All(after, c => Assert.InRange(c.EndMs - c.Voyage.ArriveMs, -1, 1)); // um milissegundo em séculos
        Assert.All(after, c => Assert.Equal(1, c.Passage!.Health));
        Assert.All(before.Zip(after), p => Assert.Equal(p.First.ArriveAgeYears, p.Second.ArriveAgeYears, 6));
    }

    [Fact]
    public void Along_the_way_the_place_is_the_one_of_the_plain_voyage()
    {
        var (_, who) = First(Calm);
        foreach (double share in new[] { 0.001, 0.02, 0.3, 0.5, 0.97, 0.9999 })
        {
            var state = who.Passage!.At(At(who, share));
            Assert.InRange((state.PosLy - who.Voyage.PositionLy(At(who, share))).Length, 0, 1e-5);
            Assert.Equal(PassageStatus.Underway, state.Status);
        }
        var there = who.Passage!.At(who.EndMs);
        Assert.Equal(PassageStatus.Arrived, there.Status);
        // equação do foguete: o dobro do tanque é também mais massa a frear, e o que sobra é bem menos que a outra metade
        double trip = who.Passage.At(who.Voyage.DepartMs).Fuel / 2;
        Assert.Equal(1, trip, 6);
        Assert.InRange(there.Fuel, 1e-5, 0.1);
    }

    /// <summary>Aceite: com metade do combustível que a viagem pede não chega; reabastecida por ordem, chega.</summary>
    [Fact]
    public void Half_the_fuel_does_not_get_there_and_a_refuel_does()
    {
        var (world, who) = First(Calm with { FuelMargin = new(0.5, 0.5) });
        Assert.Equal(PassageEnd.Adrift, who.Passage!.End);
        var dry = Assert.Single(who.Passage.Moments, m => m.Kind == PassageMomentKind.FuelOut);
        var adrift = who.Passage.At(dry.AtMs + 1000 * Day);
        Assert.Equal((PassageStatus.Adrift, 0), (adrift.Status, adrift.Fuel));
        Assert.True(adrift.VelocityC > 0.1); // sem com que frear, passa reto
        Assert.Empty(world.Events.Castaways(who.Voyage.ArriveMs - Day, who.Voyage.ArriveMs + Day));

        // antes de secar: chega no instante de sempre
        VoyageOrder[] early = [Order(who, 0.5, VoyageOrderKind.Refuel)];
        var saved = Assert.Single(world.Events.Castaways(who.Voyage.ArriveMs - Day, who.Voyage.ArriveMs + Day, early));
        Assert.InRange(saved.EndMs - who.Voyage.ArriveMs, -1000, 1000);

        // já à deriva: freia, volta e chega mais tarde
        VoyageOrder[] late = [new(who.Id, who.End.StartMs, dry.AtMs + 1000 * Day, VoyageOrderKind.Refuel)];
        var back = Passage.Of(world, who, late);
        Assert.Equal(PassageEnd.Arrived, back.End);
        Assert.True(back.EndMs > who.Voyage.ArriveMs + 1000 * Day);
        Assert.Single(world.Events.Castaways(back.EndMs, back.EndMs + 1, late));
        // pouco combustível não basta para voltar
        Assert.Equal(PassageEnd.Adrift, Passage.Of(world, who, [late[0] with { Amount = 1e-4 }]).End);
    }

    /// <summary>Aceite: em muitas sementes há chegadas, perdas e derivas, na proporção do dado.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Losses_come_in_the_proportion_the_data_asks()
    {
        const double perLy = 0.002;
        var deadly = Calm with { Hazards = [new() { Id = "wall", PerLy = perLy, Hull = new(1, 1) }] };
        double expected = 0, spread = 0;
        int trips = 0, arrived = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var world = Of(Rules(deadly, 200), seed);
            foreach (var plain in Of(Rules(null, 200), seed).Events.Castaways(0, Century))
            {
                double chance = CosmosMath.Exp(-perLy * plain.Voyage.DistanceLy);
                (expected, spread, trips) = (expected + chance, spread + chance * (1 - chance), trips + 1);
                var end = Passage.Of(world, plain).End;
                Assert.True(end is PassageEnd.Arrived or PassageEnd.Destroyed);
                if (end == PassageEnd.Arrived) arrived++;
            }
        }
        output.WriteLine($"{arrived} de {trips}; esperado {expected:0.0} ± {Math.Sqrt(spread):0.0}");
        Assert.True(trips > 100);
        Assert.InRange(arrived, expected - 3 * Math.Sqrt(spread), expected + 3 * Math.Sqrt(spread));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void In_a_menu_world_most_arrive_and_every_other_end_happens()
    {
        var craft = MenuCraft();
        var ends = new SortedDictionary<PassageEnd, int>();
        int found = 0, hurt = 0, trips = 0;
        double health = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var world = Of(Rules(craft, 200), seed);
            foreach (var plain in Of(Rules(null, 200), seed).Events.Castaways(0, Century))
            {
                var p = Passage.Of(world, plain with { Quality = craft.QualityOf(world.Rules.Life, plain.People.Stage, (plain.Voyage.DepartMs - plain.End.Data.WarningMs!.Value) / (double)Day) });
                trips++;
                ends[p.End] = ends.GetValueOrDefault(p.End) + 1;
                if (p.End == PassageEnd.Arrived) health += p.Health;
                if (p.End == PassageEnd.Arrived && p.Health < 0.6) hurt++;
                if (p.End == PassageEnd.Arrived && p.Moments.Any(m => m.Kind == PassageMomentKind.Found)) found++;
            }
        }
        output.WriteLine($"{trips}: {string.Join(", ", ends)}; achados {found}; muito feridos {hurt}; saúde média de quem chega {health / ends[PassageEnd.Arrived]:0.00}");
        Assert.Equal(4, ends.Count);
        Assert.InRange(ends[PassageEnd.Arrived] / (double)trips, 0.6, 0.9);
        Assert.True(found > 0 && hurt > 0);
    }

    [Fact]
    public void An_order_never_changes_what_already_happened()
    {
        var world = Of(Rules(MenuCraft(), 60), 3);
        int checkedTrips = 0;
        foreach (var plain in Of(Rules(null, 60), 3).Events.Castaways(0, Century).Take(12))
        {
            var who = world.Events.Underway(plain.Voyage.DepartMs).Single(c => c.Id == plain.Id);
            foreach (var kind in Enum.GetValues<VoyageOrderKind>())
            {
                var order = Order(who, 0.6, kind) with { Hazard = kind == VoyageOrderKind.Fault ? "rock" : null };
                if (order.AtMs >= who.EndMs) continue;
                var changed = Passage.Of(world, who, [order]);
                Assert.Equal(who.Passage!.Moments.Where(m => m.AtMs < order.AtMs), changed.Moments.Where(m => m.AtMs < order.AtMs));
                Assert.Equal(who.Passage.At(order.AtMs - 1), changed.At(order.AtMs - 1));
                Assert.Contains(changed.Moments, m => m.Kind == PassageMomentKind.Ordered && m.AtMs == order.AtMs);
                checkedTrips++;
            }
        }
        Assert.True(checkedTrips > 30);
    }

    [Fact]
    public void Who_rules_the_world_may_guarantee_or_forbid_the_arrival_and_the_last_word_counts()
    {
        var doomed = Calm with { Hazards = [new() { Id = "wall", PerLy = 0.5, Hull = new(0.2, 0.2) }] };
        var (world, who) = First(doomed);
        Assert.Equal(PassageEnd.Destroyed, who.Passage!.End);
        var ensure = Order(who, 0.0005, VoyageOrderKind.Ensure);
        Assert.True(ensure.AtMs < who.EndMs);
        var saved = Passage.Of(world, who, [ensure]);
        Assert.Equal(PassageEnd.Arrived, saved.End);
        Assert.InRange(saved.EndMs - who.Voyage.ArriveMs, -1000, 1000);
        var prevent = Order(who, 0.5, VoyageOrderKind.Prevent);
        VoyageOrder Later(int years, VoyageOrderKind kind) => prevent with { AtMs = prevent.AtMs + years * 365 * Day, Kind = kind };
        Assert.Equal(PassageEnd.Adrift, Passage.Of(world, who, [ensure, prevent]).End);
        Assert.Equal(PassageEnd.Adrift, Passage.Of(world, who, [ensure, prevent, Later(3, VoyageOrderKind.Refuel)]).End); // impedida, nem cheia chega
        Assert.Equal(PassageEnd.Arrived, Passage.Of(world, who, [ensure, prevent, Later(5, VoyageOrderKind.Ensure)]).End);
    }

    [Fact]
    public void A_fault_costs_what_the_data_says_and_a_repair_gives_it_back()
    {
        var (world, who) = First(Calm with { Hazards = [new() { Id = "leak", Hull = new(0.6, 0.6), Fuel = new(0.5, 0.5), Support = new(0.25, 0.25), DelayDays = new(100, 100) }] });
        var fault = Order(who, 0.5, VoyageOrderKind.Fault) with { Hazard = "leak" };
        var hit = Passage.Of(world, who, [fault]);
        var (before, after) = (hit.At(fault.AtMs - 1), hit.At(fault.AtMs + 1000));
        Assert.Equal((1, 0.4), (before.Hull, Math.Round(after.Hull, 6)));
        Assert.Equal(before.Fuel / 2, after.Fuel, 4);
        Assert.Equal(before.SupportYears * 0.75, after.SupportYears, 4);
        Assert.Equal(PassageEnd.Arrived, hit.End);
        Assert.InRange((hit.EndMs - who.Voyage.ArriveMs) / (double)Day, 99.9, 100.1);

        var again = Order(who, 0.7, VoyageOrderKind.Fault) with { Hazard = "leak" };
        Assert.Equal(PassageEnd.Destroyed, Passage.Of(world, who, [fault, again]).End); // o casco não aguenta a segunda
        Assert.NotEqual(PassageEnd.Destroyed, Passage.Of(world, who, [fault, Order(who, 0.6, VoyageOrderKind.Repair), again]).End);
    }

    [Fact]
    public void Radiation_and_an_empty_pantry_kill_on_the_way_and_shielding_saves()
    {
        var hot = Calm with { RadiationSvPerYear = 5, HealthPerSv = 0.1, Shielding = new(0, 0) };
        Assert.Equal(PassageEnd.Died, First(hot).Who.Passage!.End);
        var shielded = First(hot with { Shielding = new(0.99, 0.99) }).Who;
        Assert.True(shielded.Arrives);
        Assert.Equal(1 - 0.05 * 0.1 * shielded.Voyage.ShipYears, shielded.Passage!.Health, 6);
        var hungry = First(Calm with { SupportMargin = new(0.5, 0.5) }).Who;
        Assert.Equal(PassageEnd.Died, hungry.Passage!.End);
        Assert.Equal(hungry.Voyage.ShipYears / 2, hungry.Passage.AboardYears, 3);
    }

    [Fact]
    public void The_stars_near_the_way_are_the_ones_of_the_galaxy()
    {
        var (world, who) = First(Calm with { Hazards = [new() { Id = "star", NearStarLy = 1, DelayDays = new(1, 1) }] });
        var (from, to) = (who.Voyage.FromLy, who.Voyage.ToLy);
        var way = (to - from).Unit();
        var near = new HashSet<string>();
        for (double ly = 0; ly <= who.Voyage.DistanceLy; ly += 5) // a galáxia inteira à volta, setor por setor
            for (int i = 0; i < 27; i++)
                foreach (var star in world.StarsIn(SectorCoord.Of(from + way * ly + new Vec3(i % 3 - 1, i / 3 % 3 - 1, i / 9 - 1) * 5, world.Rules.Galaxy.SectorLy)))
                    if ((star.PosLy - from).Dot(way) is var at && at > 0.01 && at < who.Voyage.DistanceLy - 0.01 && (star.PosLy - from - way * at).Length < 1) near.Add(star.Address.ToString());
        Assert.NotEmpty(near);
        Assert.Equal(near.Count, who.Passage!.Moments.Count(m => m.What == "star"));
    }

    [Fact]
    public void A_better_craft_comes_from_who_knows_more_and_had_more_time()
    {
        var life = new LifeRules { InterstellarStage = 3 };
        Assert.Equal(0.25, Calm.QualityOf(life, 3, 500), 9);
        Assert.Equal(0.5, Calm.QualityOf(life, 3, 5000), 9);
        Assert.Equal(1, Calm.QualityOf(life, 4, 1000), 9);
    }

    [Fact]
    public void The_chance_is_of_other_draws_and_a_refuel_raises_it()
    {
        // o que já aconteceu não se sorteia de novo: a primeira semente em que a nave ainda está inteira no instante da pergunta
        var craft = Calm with { FuelMargin = new(0.5, 0.5), Hazards = [new() { Id = "wall", PerLy = 0.001, Hull = new(1, 1) }] };
        var (world, who) = Enumerable.Range(1, 50).Select(s => First(craft, (ulong)s)).First(f => f.Who.Passage!.Moments.All(m => m.What != "wall" || m.AtMs > At(f.Who, 0.1)));
        long now = At(who, 0.1);
        Assert.Equal(0, Passage.Chance(world, who, null, now));
        double chance = Passage.Chance(world, who, [Order(who, 0.1, VoyageOrderKind.Refuel)], now, 400);
        double expected = CosmosMath.Exp(-0.001 * (who.Voyage.DistanceLy - (who.Voyage.PositionLy(now) - who.Voyage.FromLy).Length));
        Assert.InRange(chance, expected - 0.08, expected + 0.08);
    }

    [Theory]
    [InlineData("{\"ExhaustVelocityC\":0}", "Events.Exodus.Craft.ExhaustVelocityC")]
    [InlineData("{\"FuelMargin\":{\"Min\":2,\"Max\":1}}", "Events.Exodus.Craft.FuelMargin")]
    [InlineData("{\"BuildDays\":0}", "Events.Exodus.Craft.BuildDays")]
    [InlineData("{\"DriftYears\":-1}", "Events.Exodus.Craft.DriftYears")]
    [InlineData("{\"Hazards\":[{\"Id\":\"A b\"}]}", "Events.Exodus.Craft.Hazards[0].Id")]
    [InlineData("{\"Hazards\":[{\"Id\":\"a\"},{\"Id\":\"b\",\"Hull\":{\"Min\":-1,\"Max\":1}}]}", "Events.Exodus.Craft.Hazards[1].Hull")]
    [InlineData("{\"Hazards\":[{\"Id\":\"a\",\"PerLy\":1,\"NearStarLy\":1}]}", "Events.Exodus.Craft.Hazards[0].NearStarLy")]
    [InlineData("{\"Hazards\":[{\"Id\":\"a\",\"Speed\":1}]}", "Speed")]
    public void Bad_data_is_refused_with_the_field(string craft, string field)
    {
        var loaded = CosmosScenarioBlock.Load($"{{\"Cosmos\":{{\"Events\":{{\"Exodus\":{{\"Craft\":{craft}}}}}}}}}");
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }

    [Fact]
    public void Without_the_craft_nothing_new_is_written()
    {
        Assert.DoesNotContain("Craft", System.Text.Json.JsonSerializer.Serialize(new ExodusRules()));
        Assert.DoesNotContain("Orders", System.Text.Json.JsonSerializer.Serialize(new SkyLedger()));
    }
}
