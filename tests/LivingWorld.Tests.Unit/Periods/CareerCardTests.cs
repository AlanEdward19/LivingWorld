using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Periods;

/// <summary>#1435: o cartão de cada mundo de carreira. Mora no Unit porque lê client/ (foto e inglês) e roda também quando só o cliente muda.</summary>
public class CareerCardTests
{
    public static TheoryData<string> Careers =>
        [.. DefaultPeriodSeeder.DataPeriodIds.Where(id => (string?)JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id)!)!["Presentation"]!["Menu"] == PeriodCards.Career)];

    /// <summary>O cartão diz quem se é em duas linhas, tem foto, e o texto existe em inglês.</summary>
    [Theory]
    [MemberData(nameof(Careers))]
    public void A_career_card_is_short_has_a_picture_and_speaks_english(string id)
    {
        var card = PeriodCards.From(id, id, DefaultPeriodSeeder.DataPayloadFor(id)!);
        Assert.InRange(card.Description!.Length, 100, 160);
        string client = Path.Combine(SandboxFixtures.RepoRoot(), "client", "godot");
        Assert.True(File.Exists(Path.Combine(client, "Scenes", "menu", "places", id + ".webp")), id);
        var english = JsonNode.Parse(File.ReadAllText(Path.Combine(client, "lang", "en_US", "worlds.json")))!.AsObject();
        Assert.All([card.Name!, card.Description, card.Era!, card.StartingTechnology!], text => Assert.True(english.ContainsKey(text), text));
    }

    public static TheoryData<string> Places =>
        [.. DefaultPeriodSeeder.PresetIds, .. DefaultPeriodSeeder.DataPeriodIds.Where(id => (string?)JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id)!)!["Presentation"]!["Menu"] != PeriodCards.Hidden)];

    /// <summary>Todo lugar que o menu mostra tem frase curta e sem números, que já vão embaixo.</summary>
    [Theory]
    [MemberData(nameof(Places))]
    public void Every_place_of_the_menu_has_a_short_text_without_numbers(string id)
    {
        string payload = DefaultPeriodSeeder.PresetIds.Contains(id) ? DefaultPeriodSeeder.PayloadFor(id) : DefaultPeriodSeeder.DataPayloadFor(id)!;
        string text = PeriodCards.From(id, id, payload).Description;
        Assert.InRange(text.Length, 60, 170);
        Assert.DoesNotContain(text, char.IsDigit);
    }
}
