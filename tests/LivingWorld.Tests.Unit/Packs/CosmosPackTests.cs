using System.Text.Json.Nodes;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#106: o bloco <c>Cosmos</c> (#688) num pacote.</summary>
public class CosmosPackTests
{
    private const string Neighbor = """{"Id":"vizinha","Name":"Vizinha","PositionLy":[4,0,0],"Star":{"MassSolar":1}}""";

    private static readonly string Solar = PackFixtures.Edit(PackFixtures.Village, root =>
        root["Cosmos"] = JsonNode.Parse(PackFixtures.Read("cosmos", "solar.json"))!["Cosmos"]!.DeepClone());

    [Fact]
    public void A_pack_adds_a_star_and_a_body_to_the_sky_of_the_world()
    {
        var plain = PackFixtures.World(Solar).World;
        var world = PackFixtures.World(Solar, PackFixtures.Pack("ceu", $$$$"""
            {"Cosmos":{"Systems":[{{{{Neighbor}}}}],"Home":{"Bodies":[{"Id":"errante","Name":"Errante","Kind":"Rocky","RadiusKm":900,"MassKg":1e21,"SemiMajorAxisKm":9e9}]}}}
            """)).World;

        Assert.Equal(plain.CosmosRules!.Systems.Count + 1, world.CosmosRules!.Systems.Count);
        Assert.Contains(world.Cosmos!.Home.Bodies, b => b.Name == "Errante");
        Assert.Equal(plain.Cosmos!.Home.Bodies.Count + 1, world.Cosmos.Home.Bodies.Count);
        Assert.Contains(world.CosmosRules.Systems, x => x.Id == "vizinha");
    }

    [Fact]
    public void A_world_without_a_sky_gains_one_from_the_pack()
    {
        Assert.Null(PackFixtures.World(PackFixtures.Village).World.Cosmos);
        Assert.Contains(PackFixtures.World(PackFixtures.Village, PackFixtures.Pack("ceu", $$$$"""{"Cosmos":{"Systems":[{{{{Neighbor}}}}]}}""")).World.CosmosRules!.Systems, x => x.Id == "vizinha");
    }

    [Theory]
    [InlineData("""{"Systems":[{"Id":"vizinha","Name":"V","PositionLy":[4,0]}]}""", "blocks.Cosmos.Systems[0].PositionLy")] // o índice é o do pacote, não o da lista somada
    [InlineData("""{"Systems":[{"Id":"vizinha","Name":"V","PositionLy":[4,0,0],"Cor":"azul"}]}""", "blocks.Cosmos.Systems[0].Cor: campo desconhecido")]
    [InlineData("""{"systems":[]}""", "blocks.Cosmos.systems: o cenário já escreve este campo como 'Systems'")]
    [InlineData("""{"Events":{"Voyages":[{"Id":"ida","From":"home","To":"lugar-nenhum","DepartDay":1}]}}""", "blocks.Cosmos.Events.Voyages[0].To: 'lugar-nenhum' não é um corpo deste universo")]
    [InlineData("""{"UniverseId":"outro"}""", "blocks.Cosmos.UniverseId: já tem valor (do cenário); declare \"Cosmos.UniverseId\" em replaces")]
    public void What_the_sky_does_not_accept_names_the_pack_and_the_field(string block, string expected) =>
        Assert.StartsWith($"pacote 'ceu': {expected}", PackFixtures.Refusal(Solar, PackFixtures.Pack("ceu", $$$$"""{"Cosmos":{{{{block}}}}}""")));

    [Fact]
    public void Two_packs_cannot_claim_the_same_star()
    {
        var pack = $$$$"""{"Cosmos":{"Systems":[{{{{Neighbor}}}}]}}""";
        Assert.StartsWith("pacote 'b': blocks.Cosmos.Systems[0].Id: 'vizinha' já existe (do pacote 'a')", PackFixtures.Refusal(Solar, PackFixtures.Pack("a", pack), PackFixtures.Pack("b", pack)));
    }
}
