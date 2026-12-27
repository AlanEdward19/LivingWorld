using LivingWorld.Simulation.Packs;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#695: um pacote pode trazer o poder de voltar no tempo e ligar as linhas com ele.</summary>
public class MultiversePackTests
{
    [Fact]
    public void A_pack_turns_the_lines_on_and_its_artifacts_add_up()
    {
        var merged = WorldPackMerger.Apply(PackFixtures.Village,
        [
            PackFixtures.Pack("a", """{"Multiverse":{"Artifacts":[{"ResourceId":1}]}}"""),
            PackFixtures.Pack("b", """{"Multiverse":{"Artifacts":[{"ResourceId":2,"Consumed":true}]}}"""),
        ]);
        Assert.True(merged.IsSuccess, merged.Error);
        Assert.Equal([1, 2], LivingWorld.Simulation.Multiverse.MultiverseScenarioBlock.Read(merged.Value!.Json).Value!.Artifacts.Select(a => a.ResourceId));
        Assert.Null(LivingWorld.Simulation.Multiverse.MultiverseScenarioBlock.Read(PackFixtures.Village).Value);
    }

    [Theory]
    [InlineData("""{"Multiverse":{"MaxUniverses":0}}""", "Multiverse.MaxUniverses")]
    [InlineData("""{"Multiverse":{"Linhas":3}}""", "Linhas")]
    public void A_bad_field_is_refused_by_name(string blocks, string field)
        => Assert.Contains(field, PackFixtures.Refusal(PackFixtures.Village, PackFixtures.Pack("a", blocks)));

    [Fact]
    public void The_shipped_pack_puts_people_who_can_go_back_into_the_village()
    {
        var pack = WorldPack.Parse(PackFixtures.Read("packs", "fio-das-horas", "pack.json"));
        Assert.True(pack.IsSuccess, pack.Error);
        var (world, clock) = PackFixtures.World(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor("vila-pequena"), pack.Value!);
        clock.Run(world, 5);
        Assert.NotNull(world.Multiverse);
        var passage = Assert.Single(world.Multiverse.Rules.Passages!); // #1167: o fio leva tempo para se abrir, e soltar no começo devolve o que custou
        Assert.Equal(["fio-das-horas"], passage.Powers);
        Assert.True(passage.Prepare.Ms > 0 && passage.Open.Ms > 0 && passage.Arrive.Ms > 0 && passage.Prepare.Breaks.GiveUp!.Refund);
        int can = world.Npcs.Count(n => world.CarrierOf(n.Id) is not null);
        Assert.InRange(can, 2, world.Npcs.Count - 2);
    }
}
