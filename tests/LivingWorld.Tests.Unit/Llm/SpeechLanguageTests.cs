using LivingWorld.Domain.Llm;
using LivingWorld.Simulation.Llm;
using static LivingWorld.Tests.Unit.Llm.ClaudeConversationTests;

namespace LivingWorld.Tests.Unit.Llm;

/// <summary>#1373: quem joga em inglês ouve o morador em inglês; em português o pedido à IA é igual ao de antes.</summary>
public class SpeechLanguageTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("pt-BR", null)]
    [InlineData("pt-BR,en;q=0.8", null)]
    [InlineData("fale como pirata", null)]
    [InlineData("en-US", SpeechLanguage.English)]
    [InlineData("en-GB,en;q=0.9", SpeechLanguage.English)]
    public void Only_a_known_language_is_taken_from_the_request(string? header, string? expected) =>
        Assert.Equal(expected, SpeechLanguage.Of(header));

    [Fact]
    public async Task The_order_goes_only_when_the_player_is_not_in_portuguese_and_the_rest_of_the_request_is_the_same()
    {
        string before = await BodyOf(null), english = await BodyOf(SpeechLanguage.English);

        Assert.DoesNotContain("Idioma da fala", before);
        string order = "\n- " + SpeechLanguage.Order(SpeechLanguage.English);
        Assert.Contains(order, english);
        Assert.Equal(before, english.Replace(order, ""));
    }

    private static async Task<string> BodyOf(string? language)
    {
        var f = Build(sick: true, hungry: true);
        var api = FakeApi.Replying(Reply());
        await Orchestrator(f, Claude(api).Provider).SendMessageAsync(f.World, f.Npc, f.Session, "Good morning!",
            ConversationProposals.IntentsFor(f.World, f.Npc), ConversationProposals.ActionsFor(f.World, f.Npc), f.Ctx, language: language);
        var system = System.Text.Json.Nodes.JsonNode.Parse(api.Bodies.Single())!; // sem o escape, que varia
        return string.Join("\n", system["system"]!.AsArray().Select(b => (string)b!["text"]!)) + system["messages"]!.ToJsonString();
    }
}
