using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Integration.Periods;

/// <summary>#183: as épocas chegam ao menu pela mesma rota de sempre, cada uma com o cartão dela, e de cada uma sai um mundo.</summary>
public class EpochMenuTests(LivingWorldApiFactory factory) : IClassFixture<LivingWorldApiFactory>
{
    private static IReadOnlyList<string> Epochs() =>
        [.. DefaultPeriodSeeder.DataPeriodIds.Where(id => LivingWorld.Simulation.Scenarios.Epochs.Declared(JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id)!)))];

    [Fact]
    public async Task The_menu_lists_at_least_two_epochs_each_with_its_own_card()
    {
        using var client = factory.CreateClient();
        var listed = (await client.GetFromJsonAsync<JsonArray>("/periods"))!;
        var cards = Epochs().Select(id => listed.Single(p => (string?)p!["periodId"] == id)!["card"]!).ToList();

        Assert.True(cards.Count >= 2, $"{cards.Count} época(s) no menu");
        Assert.All(cards, card =>
        {
            foreach (string text in new[] { "name", "era", "description", "startingTechnology" })
                Assert.False(string.IsNullOrWhiteSpace((string?)card[text]), $"{text} vazio em {card.ToJsonString()}");
            Assert.True((int)card["initialPopulation"]! > 0 && (int)card["professionCount"]! > 0);
        });
        foreach (string field in new[] { "name", "era", "professions" })
            Assert.Equal(cards.Count, cards.Select(c => c[field]!.ToJsonString()).Distinct().Count()); // cada época é outra no cartão
    }
}
