using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Ecology;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Wildlife;

/// <summary>#167: o bloco opcional <c>Wildlife</c> do cenário JSON.</summary>
public sealed class WildlifeScenarioTests
{
    private static JsonObject With(string? block)
    {
        var payload = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(DefaultPeriodSeeder.PresetIds[0]))!.AsObject();
        payload.Remove("Wildlife");
        if (block is not null) payload["Wildlife"] = JsonNode.Parse(block);
        return payload;
    }

    private static WorldState Load(string? block)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(With(block).ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value.World;
    }

    [Fact]
    public void Without_the_block_or_turned_off_the_world_has_no_animals_and_no_trace()
    {
        foreach (var world in new[] { Load(null), Load("""{"Enabled":false}""") })
        {
            Assert.Empty(world.Fauna);
            Assert.DoesNotContain("Wildlife", WorldSnapshot.Serialize(world));
        }
    }

    [Fact]
    public void The_block_brings_the_animals_the_pasture_and_the_hunt()
    {
        var world = Load("""{"Enabled":true,"Hunting":{"Right":"Free"}}""");

        foreach (var body in WildlifeRules.Default.Species) Assert.Equal(body.InitialCount, world.Fauna.Count(a => a.Species == body.Species));
        Assert.NotEmpty(world.Flora);
        Assert.Equal((HuntRight.Free, WildlifeRules.Default.Hunting.CatchPerHour), (world.WildlifeRules!.Hunting.Right, world.WildlifeRules.Hunting.CatchPerHour));
    }

    [Fact]
    public void A_scenario_declares_its_own_species_with_body_and_life_cycle()
    {
        var world = Load("""
            {"Enabled":true,"Species":[{"Species":"cabrito","AdultGrams":25000,"BirthGrams":1500,"InitialCount":6,"Game":true}],
             "Life":[{"Species":"cabrito","HungerDecayPerTick":0.3,"ReproduceEnergyThreshold":50,"ReproduceRadius":3,"ReproduceProbability":0.05,"PredationProbability":0,"Diet":"flora","MealEnergy":25}]}
            """);

        Assert.Equal(6, world.Fauna.Count);
        Assert.All(world.Fauna, a => Assert.Equal("cabrito", a.Species));
        Assert.Equal(["cabrito"], world.AnimalSpeciesRules.Select(r => r.Species));
    }

    [Theory]
    [InlineData("""{"InitialPasture":1}""", "Wildlife.Enabled")]
    [InlineData("""{"Enabled":true,"Pasto":1}""", "Wildlife.Pasto")]
    [InlineData("""{"Enabled":true,"Hunting":{"Direito":1}}""", "Direito")]
    [InlineData("""{"Enabled":true,"Hunting":{"CatchPerHour":2}}""", "Wildlife.Hunting.CatchPerHour")]
    [InlineData("""{"Enabled":true,"Hunting":{"Right":"Rei"}}""", "Wildlife.Hunting.Right")]
    [InlineData("""{"Enabled":true,"Hunting":{"MeatResourceId":1}}""", "Wildlife.Hunting.MeatResourceId")]
    [InlineData("""{"Enabled":true,"Species":[{"Species":"urso"}]}""", "Wildlife.Species[0].Species")]
    [InlineData("""{"Enabled":true,"Species":[{"Species":"wolf","AdultGrams":0}]}""", "Wildlife.Species[0].AdultGrams")]
    [InlineData("""{"Enabled":true,"Life":[{"Species":"wolf","PredatorOf":"ovelha"}]}""", "Wildlife.Life[0].PredatorOf")]
    public void A_bad_block_is_refused_with_the_name_of_the_field(string block, string field)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(With(block).ToJsonString());

        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }
}
