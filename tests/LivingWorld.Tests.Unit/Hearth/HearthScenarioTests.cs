using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Hearth;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Hearth;

/// <summary>#189: o bloco opcional <c>Hearth</c> do cenário JSON e os mundos do menu.</summary>
public sealed class HearthScenarioTests
{
    private static JsonObject Menu() => JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(DefaultPeriodSeeder.PresetIds[0]))!.AsObject();

    private static WorldState Load(JsonObject payload)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(payload.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value.World;
    }

    [Fact]
    public void The_menu_village_has_a_wood_yard_wood_in_the_houses_and_the_names_of_both()
    {
        var world = Load(Menu());

        Assert.Contains(world.Workplaces, w => w.LocationType.Id == HearthRules.Default.Yard.LocationTypeId);
        Assert.Contains(world.Households, h => h.Stock.GetValueOrDefault(new ResourceType(HearthRules.Default.FuelResourceId)) > 0);
        Assert.Contains("Lenha", Menu()["Descriptors"]!["Resource"]!.ToJsonString());
        Assert.Contains("Lenheiro", Menu()["Descriptors"]!["LocationType"]!.ToJsonString());
    }

    [Fact]
    public void Without_the_block_the_world_has_no_hearth()
    {
        var payload = Menu();
        payload.Remove("Hearth");
        var world = Load(payload);

        Assert.Null(world.HearthRules);
        Assert.DoesNotContain(world.Workplaces, w => w.LocationType.Id == HearthRules.Default.Yard.LocationTypeId);
    }

    [Fact]
    public void A_field_of_the_block_overrides_the_default_and_the_rest_stays()
    {
        var payload = Menu();
        payload["Hearth"] = JsonNode.Parse("""{"Enabled":true,"ComfortC":18,"Yard":{"WagePerMonth":120}}""");
        var rules = Load(payload).HearthRules!;

        Assert.Equal((18, 120L, HearthRules.Default.StoreDays), (rules.ComfortC, rules.Yard.WagePerMonth, rules.StoreDays));
    }

    [Theory]
    [InlineData("""{"ComfortC":18}""", "Hearth.Enabled")]
    [InlineData("""{"Enabled":true,"Confort":18}""", "Hearth.Confort")]
    [InlineData("""{"Enabled":true,"Yard":{"Wage":1}}""", "Hearth.Yard.Wage")]
    [InlineData("""{"Enabled":true,"ComfortC":"quente"}""", "Hearth.ComfortC")]
    [InlineData("""{"Enabled":true,"StoreDays":0}""", "Hearth.StoreDays")]
    [InlineData("""{"Enabled":true,"FuelPrice":9}""", "Hearth.FuelPrice")]
    [InlineData("""{"Enabled":true,"FuelResourceId":1}""", "Hearth.FuelResourceId")]
    [InlineData("""{"Enabled":true,"Yard":{"LocationTypeId":2}}""", "Hearth.Yard.LocationTypeId")]
    public void An_invalid_block_is_refused_and_the_error_names_the_field(string block, string field)
    {
        var payload = Menu();
        payload["Hearth"] = JsonNode.Parse(block);
        var loaded = ScenarioLoaderV2.LoadWorld(payload.ToJsonString());

        Assert.False(loaded.IsSuccess);
        Assert.StartsWith(field + ":", loaded.Error);
    }
}
