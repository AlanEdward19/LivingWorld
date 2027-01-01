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

    [Fact]
    public async Task What_the_villager_remembers_stays_in_portuguese()
    {
        Assert.Equal("Nós nos cumprimentamos.", await MemoryOf(SpeechLanguage.English, rules: false));
        Assert.Equal("Hi! I'm starving.", await MemoryOf(null, rules: false)); // em português guarda-se a fala, como antes
        Assert.Equal(await MemoryOf(null, rules: true, "Bom dia!"), await MemoryOf(SpeechLanguage.English, rules: true, "Bom dia!")); // as regras falam português: mesmo mundo
    }

    /// <summary>Sem IA, o morador entende a fala em inglês e responde o mesmo tipo de coisa que à fala em português.</summary>
    [Theory]
    [InlineData("Good morning! How are you?", "greet")]
    [InlineData("Goodbye, see you tomorrow!", "farewell")]
    [InlineData("I'm busy. See you!", "farewell")]
    [InlineData("Hello! It's good to see you.", "greet")] // "see you" só despede no começo da frase
    [InlineData("This is a shirt", "ask")] // "hi" só vale inteira
    public async Task Without_ai_the_rules_understand_english(string said, string intent)
    {
        LlmContext context = new("Lia, Farmer, Vila", said, [], Language: SpeechLanguage.English);
        Assert.Equal(intent, (await new LivingWorld.AI.RuleBasedLlmProvider().GetResponseAsync(context)).Intent);
        Assert.Equal(said, SpeechCues.Heard(said, null));
    }

    private static async Task<string> MemoryOf(string? language, bool rules, string said = "Good morning!")
    {
        var f = Build(hungry: true);
        LivingWorld.Domain.Llm.ILlmProvider provider = rules ? new LivingWorld.AI.RuleBasedLlmProvider() : Claude(FakeApi.Replying(Reply("Hi! I'm starving."))).Provider;
        await Orchestrator(f, provider).SendMessageAsync(f.World, f.Npc, f.Session, said,
            ConversationProposals.IntentsFor(f.World, f.Npc), ConversationProposals.ActionsFor(f.World, f.Npc), f.Ctx, language: language);
        return f.World.VolatileMemories.Last(m => m.OwnerId == f.Npc.Id).Content;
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
