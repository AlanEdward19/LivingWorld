using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#812: o campo <c>Packs</c> na raiz de um período.</summary>
public class PeriodPacksTests
{
    private static string With(string packs) => PackFixtures.Village.TrimEnd()[..^1] + $",\"Packs\":{packs}}}";

    [Fact]
    public void A_period_without_the_field_keeps_its_text_untouched()
    {
        var (json, ids) = PeriodPacks.Split(PackFixtures.Sandbox).Value;
        Assert.Same(PackFixtures.Sandbox, json);
        Assert.Empty(ids);
    }

    [Fact]
    public void The_ids_come_in_the_order_of_the_file_and_the_field_leaves_the_scenario()
    {
        var (json, ids) = PeriodPacks.Split(With("""["vento","farol","bruma"]""")).Value;
        Assert.Equal(["vento", "farol", "bruma"], ids);
        Assert.DoesNotContain("\"Packs\"", json);
        Assert.True(ScenarioLoaderV2.LoadWorld(json).IsSuccess);
        Assert.Empty(PeriodPacks.Split(With("[]")).Value.Ids);
    }

    [Theory]
    [InlineData("\"farol\"")]
    [InlineData("null")]
    [InlineData("[1]")]
    [InlineData("[null]")]
    [InlineData("[\"../fora\"]")]
    [InlineData("[\"farol\",\"farol\"]")]
    [InlineData("[\"a1\",\"a2\",\"a3\",\"a4\",\"a5\",\"a6\",\"a7\",\"a8\",\"a9\",\"b1\",\"b2\",\"b3\",\"b4\",\"b5\",\"b6\",\"b7\",\"b8\"]")]
    public void A_list_that_is_not_of_distinct_pack_ids_is_refused(string packs)
        => Assert.StartsWith("Packs: lista de ids de pacote", PeriodPacks.Split(With(packs)).Error);

    /// <summary>Quem abre o período sem somar os pacotes teria um mundo sem eles, calado.</summary>
    [Fact]
    public void The_engine_refuses_a_scenario_whose_packs_nobody_applied()
    {
        Assert.Contains("[\"farol\"]", ScenarioLoaderV2.LoadWorld(With("""["farol"]""")).Error);
        Assert.True(ScenarioLoaderV2.LoadWorld(With("[]")).IsSuccess);
    }

    [Fact]
    public void A_pack_does_not_turn_on_another_one_through_the_field()
        => Assert.Contains("use requires", WorldPack.Parse(PackFixtures.Json("a", """{"Packs":["farol"]}""")).Error);
}
