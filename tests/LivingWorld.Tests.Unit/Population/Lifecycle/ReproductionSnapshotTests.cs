using System.Text.Json.Nodes;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Observation;

namespace LivingWorld.Tests.Unit.Population.Lifecycle;

/// <summary>AD-130: o estado novo (gravidez, histórico reprodutivo, gestação ao nascer, deslocamento de vida) sobrevive ao
/// snapshot; snapshot e cenário JSON sem os campos abrem e herdam o padrão de época.</summary>
public class ReproductionSnapshotTests
{
    [Fact]
    public void Pregnancy_and_reproductive_history_survive_the_snapshot_round_trip()
    {
        var (world, _) = ScenarioRunner.Create(seed: 5);
        var woman = world.AliveNpcIndex.Alive.First(n => n.Sex == LivingWorld.Domain.Population.Sex.Female);
        woman.SetReproduction(new ReproductiveState(Parity: 2, LastBirthTick: 10, InfecundUntilTick: 400,
            Pregnancy: new PregnancyState(20, 6500, 3, "FM", 268, EndsInLoss: false)));
        woman.SetGestationAtBirth(230);
        woman.ShiftLifespanOffset(8640);

        var rehydrated = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        var back = rehydrated.FindNpc(woman.Id)!;

        Assert.Equal((woman.Reproduction, 230, 8640L), (back.Reproduction, back.GestationAtBirthDays!.Value, back.LifespanOffsetHours));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(rehydrated));
    }

    [Fact]
    public void A_snapshot_without_the_new_fields_opens_with_the_period_default()
    {
        var (world, _) = ScenarioRunner.Create(seed: 6, populationRules: ScenarioRunner.DefaultPopulationRules with { Transitions = null });
        string json = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain("\"Reproduction\"", json, StringComparison.Ordinal); // o formato antigo, sem campo novo

        var rehydrated = WorldSnapshot.Deserialize(json);

        Assert.Same(ReproductionRules.Default, rehydrated.PopulationRules.Fertility);
    }

    [Fact]
    public void A_json_scenario_inherits_the_period_reproduction_without_declaring_it_and_may_override_it()
    {
        var root = JsonNode.Parse(ObservatoryFixture.DefaultScenarioJson())!.AsObject();
        var inherited = PopulationScenarioLoader.Load(root.ToJsonString()).Value!;
        root["Reproduction"] = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(ReproductionRules.Default with { TwinRate = 0.02 }));
        var overridden = PopulationScenarioLoader.Load(root.ToJsonString());

        Assert.Same(ReproductionRules.PreIndustrial, inherited.Rules.Fertility);
        Assert.Equal(0.02, overridden.Value!.Rules.Fertility.TwinRate);
        Assert.Equal(ReproductiveTransitionRules.PreIndustrial, overridden.Value.Rules.Fertility.Transitions); // bloco sem o campo herda

        root["Reproduction"]!["Transitions"] = null; // null escrito desliga
        Assert.Null(PopulationScenarioLoader.Load(root.ToJsonString()).Value!.Rules.Fertility.Transitions);
        root["Reproduction"]!["Transitions"] = JsonNode.Parse("""{"LateCycleAnovulation": 2}""");
        Assert.Contains("Reproduction.Transitions", PopulationScenarioLoader.Load(root.ToJsonString()).Error);
    }

    /// <summary>#161: o mundo gravado leva só o bloco pequeno das transições, não as curvas do corpo padrão, e reabre com o mesmo corpo.</summary>
    [Fact]
    public void A_saved_world_writes_only_the_transitions_and_reopens_with_the_same_body()
    {
        var (world, _) = ScenarioRunner.Create(seed: 7);
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(world))!["PopulationRules"]!.AsObject();
        Assert.False(saved.ContainsKey("Reproduction"));

        var custom = ReproductiveTransitionRules.PreIndustrial with { LateCycleYears = 4 };
        (world, _) = ScenarioRunner.Create(seed: 7, populationRules: ScenarioRunner.DefaultPopulationRules with { Transitions = custom });
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).PopulationRules.Fertility;
        Assert.Equal(custom, reopened.Transitions);
        Assert.Equal(ReproductionRules.Default.TwinRate, reopened.TwinRate);
        Assert.Same(ReproductionRules.PreIndustrial, ScenarioRunner.DefaultPopulationRules.Fertility);
    }

    /// <summary>#161: os campos novos (transições, o par de gêmeos, a gravidez de um óvulo só) dão a volta também no formato posicional.</summary>
    [Fact]
    public void The_new_fields_survive_the_positional_round_trip()
    {
        var custom = ReproductiveTransitionRules.PreIndustrial with { LateCycleYears = 4 };
        var (world, clock) = ScenarioRunner.Create(seed: 7, populationRules: ScenarioRunner.DefaultPopulationRules with { Transitions = custom });
        var pair = world.Npcs.Where(n => n.IsAlive).Take(2).ToList();
        pair[0].SetIdenticalTwin(pair[1].Id);
        pair[1].SetIdenticalTwin(pair[0].Id);

        var reopened = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _));

        Assert.Equal(custom, reopened.PopulationRules.Transitions);
        Assert.Equal(pair[1].Id.Value, reopened.FindNpc(pair[0].Id)!.IdenticalTwin);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        clock.Run(world, 24 * 20);
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(reopened, 24 * 20);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
    }

    /// <summary>#161: o mundo de hoje sem os campos novos no JSON é, ao reabrir, o mesmo que a versão anterior gravava.</summary>
    [Fact]
    public void Stripping_the_new_fields_from_a_saved_world_gives_the_hash_of_the_world_before_them()
    {
        var (today, _) = ScenarioRunner.Create(seed: 7);
        var (before, _) = ScenarioRunner.Create(seed: 7, populationRules: ScenarioRunner.DefaultPopulationRules with { Transitions = null });
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(today))!;
        Assert.True(saved["PopulationRules"]!.AsObject().Remove("Transitions"));

        var reopened = WorldSnapshot.Deserialize(saved.ToJsonString());

        Assert.Equal(WorldSnapshot.CanonicalHash(before), WorldSnapshot.CanonicalHash(reopened));
        Assert.NotEqual(WorldSnapshot.CanonicalHash(today), WorldSnapshot.CanonicalHash(reopened));
    }

    /// <summary>#161: o mundo gravado antes das transições do corpo (com ou sem o bloco Reproduction inteiro no estado) reabre com o
    /// mesmo hash, sem ganhar a regra, e segue como seguia.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_world_saved_before_the_transitions_reopens_with_the_same_hash_and_without_them(bool declaresReproduction)
    {
        var rules = ScenarioRunner.DefaultPopulationRules with { Reproduction = declaresReproduction ? ReproductionRules.Default : null, Transitions = null };
        var (world, clock) = ScenarioRunner.Create(seed: 7, populationRules: rules);
        clock.Run(world, 24 * 40);
        string saved = WorldSnapshot.Serialize(world);
        foreach (string field in new[] { "\"Transitions\"", "\"IdenticalTwin\"", "\"Identical\"" }) Assert.DoesNotContain(field, saved, StringComparison.Ordinal);

        var reopened = WorldSnapshot.Deserialize(saved);

        Assert.Null(reopened.PopulationRules.Fertility.Transitions);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        clock.Run(world, 24 * 20);
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(reopened, 24 * 20);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
    }
}
