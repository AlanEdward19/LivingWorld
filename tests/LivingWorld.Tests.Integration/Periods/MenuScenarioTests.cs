using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;

namespace LivingWorld.Tests.Integration.Periods;

/// <summary>#1435: em todo mundo do menu os sistemas estão todos ligados: não há um mundo que funciona menos que o outro.</summary>
public class MenuScenarioTests
{
    public static TheoryData<string> Offered =>
    [
        .. DefaultPeriodSeeder.PresetIds,
        .. DefaultPeriodSeeder.DataPeriodIds.Where(id => (string?)JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id)!)!["Presentation"]!["Menu"] != PeriodCards.Hidden),
    ];

    [Theory]
    [MemberData(nameof(Offered))]
    public void A_world_of_the_menu_turns_no_system_off(string id) =>
        Assert.Empty(Off(JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id) ?? DefaultPeriodSeeder.PayloadFor(id))!));

    [Fact]
    public void The_career_worlds_are_among_them() => Assert.True(Offered.Count > DefaultPeriodSeeder.PresetIds.Count);

    [Fact]
    public void An_unknown_place_in_the_menu_is_told()
    {
        Assert.Equal("carreira", PeriodCards.UnknownMenu("""{"Presentation":{"Menu":"carreira"}}"""));
        Assert.Null(PeriodCards.UnknownMenu("""{"Presentation":{"Menu":"career"}}"""));
        Assert.Null(PeriodCards.UnknownMenu("""{"Presentation":{}}"""));
        Assert.Null(PeriodCards.From("x", "X", """{"Presentation":{"Menu":"carreira"}}""").Menu);
    }

    /// <summary>A vida selvagem está ligada e o mundo decide que ali não se caça: é uma regra do lugar, não um sistema a menos.</summary>
    private const string NoHunting = "$.Wildlife.Hunting.Enabled";

    private static IEnumerable<string> Off(JsonNode node) => node switch
    {
        JsonObject block => block.SelectMany(p => p.Key.EndsWith("Enabled", StringComparison.Ordinal) && p.Value is JsonValue v && v.TryGetValue(out bool on) && !on
            && p.Value.GetPath() != NoHunting ? [p.Value.GetPath()] : p.Value is null ? [] : Off(p.Value)),
        JsonArray list => list.OfType<JsonNode>().SelectMany(Off),
        _ => [],
    };
}
