using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Multiverse;

/// <summary>#1172: a assinatura do universo de origem, o preço de ficar longe dele e o que a esconde.</summary>
public class SignatureTests
{
    private const string Veil = "veu", Eye = "olho";
    private const int Talisman = 1;

    /// <summary>Todo mundo sente igual, para medir uma coisa por vez.</summary>
    private static readonly SignatureRules Even = new()
    {
        ImmuneShare = 0,
        Spread = 0,
        StartDays = 10,
        FullDays = 100,
        HealDays = 20,
        SisterPerYear = 0.3,
        SisterMax = 0.4,
        Effects = [new(SignatureEffectKind.Health, 0.1, 5)],
        Readers = new() { Powers = [Eye] },
    };

    private static WorldState World(ulong seed, SignatureRules? rules, int days = 2)
    {
        var (world, clock) = ScenarioRunner.Create(seed, initialPopulation: 30, extraordinary: new ExtraordinaryScenarioData(true,
            [.. new[] { Veil, Eye }.Select(id => new PowerDescriptor(id, "test", ["attribute.strength:1"], "Passive", [], "Guaranteed", [], [], [], []))]));
        world.UseMultiverse(new MultiverseRules { Signature = rules });
        clock.Run(world, 24 * days);
        return world;
    }

    private static WorldState Fork(WorldState mother)
    {
        var tree = JsonNode.Parse(WorldSnapshot.Serialize(mother))!.AsObject();
        WorldFork.Rewrite(tree, new BranchId(1), "teste");
        return WorldSnapshot.Deserialize(tree.ToJsonString());
    }

    /// <summary>Só o relógio e a conta do dia: o resto da vida não interfere na medida.</summary>
    private static void Days(WorldState world, int days) => new WorldClock([new PassageSystem()]).Run(world, 24 * days);

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static Npc Send(WorldState from, Npc who, WorldState to)
    {
        var capsule = Crossing.Leave(from, Ctx(from), who, to.Seed);
        Crossing.Settle(from, capsule.CrossingId);
        return Crossing.Arrive(to, Ctx(to), capsule);
    }

    private static Npc Adult(WorldState world, int index = 0) => world.Npcs.Where(n => n is { IsAlive: true, IsAway: false } && n.AgeYears(world.CurrentDate) is > 20 and < 45).ElementAt(index);

    private static double Level(WorldState world, Npc npc) => world.Multiverse!.SignatureOf(npc.Id)?.Level ?? 0;

    private static void Give(WorldState world, Npc npc, string power) =>
        world.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(npc.Id, [power], true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1));

    [Fact]
    public void Same_time_in_the_same_foreign_universe_costs_more_to_who_comes_from_farther()
    {
        var mother = World(9, Even);
        var line = Fork(mother);
        Days(line, 360); // um ano separadas
        var near = Send(mother, Adult(mother), line);
        var far = Send(World(77, Even), Adult(World(77, Even)), line);
        foreach (var npc in new[] { near, far }) npc.SetHealth(100);
        Assert.InRange(Signatures.DistanceOf(line, near.Id), 0.25, 0.4);
        Assert.Equal(1, Signatures.DistanceOf(line, far.Id));
        Days(line, 9);
        Assert.Equal((0, 0), (Level(line, near), Level(line, far))); // ainda não sente nada
        Days(line, 60);
        Assert.True(Level(line, far) > 2 * Level(line, near) && Level(line, near) > 0, $"{Level(line, near)} {Level(line, far)}");
        Assert.True(line.FindNpc(far.Id)!.Health < line.FindNpc(near.Id)!.Health);
        Assert.InRange(line.FindNpc(far.Id)!.Health, Even.HealthFloor, 99);
    }

    [Fact]
    public void Suppressor_stops_the_effect_and_without_it_it_resumes_where_it_was()
    {
        var there = World(77, Even with { Suppressors = [new() { Power = Veil, Trace = 1 }] });
        var home = World(9, Even);
        var body = Send(home, Adult(home), there);
        Give(there, Adult(there), Eye);
        Days(there, 40);
        double level = Level(there, body);
        Assert.InRange(level, 0.2, 0.4);
        Assert.Equal(1, Signatures.Read(there, Adult(there), body.Id));
        Give(there, body, Veil);
        body.SetHealth(100);
        Days(there, 30);
        Assert.Equal((level, 100), (Level(there, body), body.Health));
        Assert.Equal(0, Signatures.Read(there, Adult(there), body.Id)); // e o rastro some
        there.RemoveExtraordinaryCarrier(body.Id);
        Days(there, 1);
        Assert.InRange(Level(there, body), level + 0.005, level + 0.015);
    }

    [Fact]
    public void Suppressing_object_protects_who_is_near_and_is_worn_out()
    {
        var there = World(77, Even with { StartDays = 0, Suppressors = [new() { Resource = Talisman, RadiusM = 5, UnitDays = 5 }] });
        var home = World(9, Even);
        var body = Send(home, Adult(home), there);
        var keeper = Adult(there);
        foreach (var npc in new[] { keeper, body })
        {
            npc.ExitBuilding();
            npc.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Idle, there.CurrentDate.TotalHours);
            npc.MoveTo(new CellCoord(1, 1), there.CurrentDate.TotalHours);
            Hands.Take(there, npc);
        }
        Assert.True(Hands.PickUp(there, keeper, new ResourceType(Talisman), 2, 10).IsSuccess);
        Assert.Equal(2, Hands.Of(there, keeper).Quantity);
        Assert.InRange(LivingWorld.Simulation.Players.PlayerCombat.MetersBetween(there, body, keeper), 0, 5);
        Days(there, 4);
        Assert.Equal(0, Level(there, body));
        Days(there, 11); // duas unidades depois, acabou
        Assert.Equal(0, Hands.Of(there, keeper).Quantity);
        Assert.True(Level(there, body) > 0);
    }

    [Fact]
    public void Home_heals_at_the_declared_pace_and_nothing_is_left_behind()
    {
        var there = World(77, Even);
        var home = World(9, Even);
        var who = Adult(home);
        Assert.DoesNotContain("\"Signatures\"", WorldSnapshot.Serialize(home), StringComparison.Ordinal);
        var body = Send(home, who, there);
        Days(there, 60);
        double level = Level(there, body);
        var back = Send(there, body, home);
        Assert.Equal((who.Id, level), (back.Id, Level(home, back)));
        Days(home, 5);
        Assert.Equal(level - 5 / 20.0, Level(home, back), 6);
        Days(home, 20);
        Assert.DoesNotContain("\"Signatures\"", WorldSnapshot.Serialize(home), StringComparison.Ordinal);
        Assert.Equal(WorldSnapshot.CanonicalHash(there), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(there))));
    }

    [Fact]
    public void Child_of_an_outsider_and_a_local_is_half_of_each_place()
    {
        var there = World(77, Even);
        var home = World(9, Even);
        var parent = Send(home, Adult(home), there);
        var (local, baby, other) = (Adult(there, 0), Adult(there, 1), Adult(there, 2));
        Signatures.Born(there, Ctx(there), baby, parent, local);
        Assert.Equal(0.5, Signatures.DistanceOf(there, baby.Id));
        Signatures.Born(there, Ctx(there), other, local, baby);
        Assert.Equal(0.25, Signatures.DistanceOf(there, other.Id));
        Assert.Equal(0.5, Signatures.DistanceOf(home, Send(there, baby, home).Id)); // a outra metade é que estranha
        Signatures.Born(there, Ctx(there), local, Adult(there, 3), null);
        Assert.Null(there.Multiverse!.SignatureOf(local.Id));
    }

    [Fact]
    public void Birth_in_the_other_universe_gives_the_baby_the_mixed_signature()
    {
        var there = World(77, Even);
        var home = World(9, Even);
        long hour = home.CurrentDate.TotalHours;
        var mother = home.Npcs.First(n => n.Sex == Sex.Female && n.IsAlive && n.AgeYears(home.CurrentDate) is > 20 and < 40);
        mother.SetReproduction(new ReproductiveState(Pregnancy: new PregnancyState(hour - 268 * 24, hour + 24, Adult(home).Id.Value, "F", 268, false)));
        mother = Send(home, mother, there);
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(there, 48);
        var baby = there.Npcs.Single(n => n.MotherId == mother.Id);
        Assert.InRange(Signatures.DistanceOf(there, baby.Id), 0.5, 1);
    }

    [Fact]
    public void Some_feel_nothing_and_each_one_is_the_same_in_any_world()
    {
        var rules = Even with { StartDays = 0, ImmuneShare = 0.4, Spread = 0.5 };
        List<double> Levels(ulong to)
        {
            var (home, there) = (World(9, rules), World(to, rules));
            var bodies = Enumerable.Range(0, 6).Select(_ => Send(home, Adult(home), there)).ToList();
            Days(there, 20);
            return [.. bodies.Select(b => Level(there, b))];
        }
        var one = Levels(77);
        Assert.Contains(0, one);
        Assert.True(one.Where(l => l > 0).Distinct().Count() > 1);
        Assert.Equal(one, Levels(78));
    }

    [Fact]
    public void Who_reads_signatures_tells_the_outsider_why_it_hurts()
    {
        var there = World(77, Even);
        var home = World(9, Even);
        var body = Send(home, Adult(home), there);
        var (plain, reader) = (Adult(there, 0), Adult(there, 1));
        LostInTime.Talked(there, body, plain);
        Assert.False(there.Multiverse!.SignatureOf(body.Id)!.Known);
        Give(there, reader, Eye);
        LostInTime.Talked(there, reader, body);
        Assert.True(there.Multiverse!.SignatureOf(body.Id)!.Known);
        Assert.Contains(there.CanonicalMemories.Concat(there.VolatileMemories), m => m.OwnerId == reader.Id && m.Participants.Contains(body.Id) && m.Content.Contains("não é deste universo", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{ "FullDays": 0 }""", "Multiverse.Signature.FullDays")]
    [InlineData("""{ "Spread": 1 }""", "Multiverse.Signature.Spread")]
    [InlineData("""{ "Effects": [{ "Kind": "Lapse", "From": 0, "Amount": 2 }] }""", "Multiverse.Signature.Effects[0].Amount")]
    [InlineData("""{ "Suppressors": [{}] }""", "Multiverse.Signature.Suppressors[0]")]
    [InlineData("""{ "Suppressors": [{ "Power": "a", "Costs": ["nada:1"] }] }""", "Multiverse.Signature.Suppressors[0].Costs[0]")]
    [InlineData("""{ "Enabled": 3 }""", "Multiverse.Signature.Enabled")]
    [InlineData("""{ "Aura": 3 }""", "Multiverse")]
    public void Wrong_rule_is_refused_naming_the_field(string signature, string field) =>
        Assert.StartsWith(field, MultiverseScenarioBlock.Read($$"""{ "Multiverse": { "Signature": {{signature}} } }""").Error!, StringComparison.Ordinal);

    [Fact]
    public void New_world_with_the_block_has_it_and_can_turn_it_off()
    {
        Assert.NotNull(MultiverseScenarioBlock.Read("""{ "Multiverse": {} }""").Value!.Signature);
        Assert.Null(MultiverseScenarioBlock.Read("""{ "Multiverse": { "Signature": { "Enabled": false } } }""").Value!.Signature);
        Assert.Equal("Multiverse.Signature.Readers.Powers[0]: poder desconhecido 'x'", new MultiverseRules { Signature = new() { Readers = new() { Powers = ["x"] } } }.UnknownPower([]));
    }
}
