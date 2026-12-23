using LivingWorld.Domain.Fire;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#106 com #210: o bloco <c>Fire</c> num pacote: uma causa nova de incêndio entra só com dado.</summary>
public class FirePackTests
{
    private static readonly string Burning = PackFixtures.Edit(PackFixtures.Village, root =>
        root["Fire"] = System.Text.Json.Nodes.JsonNode.Parse("""{"Causes":[{"Id":"cozinha","Kind":"hearth","Rate":0.01}]}"""));

    [Fact]
    public void A_pack_adds_a_cause_of_fire_and_keeps_the_ones_of_the_world()
    {
        var world = PackFixtures.World(Burning, PackFixtures.Pack("festa", """{"Fire":{"Causes":[{"Id":"fogueira","Kind":"external","HeatPm":300}]}}""")).World;
        Assert.Equal(["cozinha", "fogueira"], world.FireRules!.Causes.Select(c => c.Id));
        Assert.Equal(FireCause.External, world.FireRules.Causes[1].Kind);
    }

    [Theory]
    [InlineData("""{"Causes":[{"Id":"cozinha","Kind":"hearth"}]}""", "blocks.Fire.Causes[0].Id: 'cozinha' já existe")]
    [InlineData("""{"Causes":[{"Id":"fogueira","Kind":"magia"}]}""", "blocks.Fire.Causes")]
    [InlineData("""{"Faisca":2}""", "blocks.Fire")]
    public void What_the_fire_does_not_accept_names_the_pack_and_the_field(string block, string expected) =>
        Assert.StartsWith($"pacote 'festa': {expected}", PackFixtures.Refusal(Burning, PackFixtures.Pack("festa", $$$"""{"Fire":{{{block}}}}""")));
}
