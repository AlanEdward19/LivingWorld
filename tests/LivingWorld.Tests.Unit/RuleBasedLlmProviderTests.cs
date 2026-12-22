using LivingWorld.AI;
using LivingWorld.Domain.Llm;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit;

/// <summary>#237: o jogo sem LLM. O NPC responde por regra a partir do estado do motor; nunca ecoa o jogador nem usa o prefixo do falso.</summary>
public class RuleBasedLlmProviderTests
{
    private static readonly string[] Intents = ["greet", "ask", "farewell"];

    private static LlmContext Ctx(string utterance, NpcDialogueState? state = null, IReadOnlyList<string>? beliefs = null) =>
        new("Ana, Farmer, Vila", utterance, Intents, BeliefFacts: beliefs, SessionId: 1, State: state);

    private static NpcDialogueState State(string? need = null, int health = 90, double? affection = null) =>
        new(health, need, affection, null, 50, 50, 50);

    private static async Task<LlmResponse> Reply(LlmContext context) => await new RuleBasedLlmProvider().GetResponseAsync(context);

    [Theory]
    [InlineData("Bom dia! Como vai?")]
    [InlineData("Tem alguma novidade por aqui?")]
    [InlineData("Preciso de ajuda.")]
    [InlineData("Posso ajudar em algo?")]
    [InlineData("Até logo.")]
    [InlineData("qualquer outra coisa")]
    public async Task Never_echoes_the_player_nor_uses_the_fake_prefix(string utterance)
    {
        var response = await Reply(Ctx(utterance, State()));
        Assert.DoesNotContain("[fake:", response.Dialogue);
        Assert.NotEqual(utterance, response.Dialogue);
        Assert.False(string.IsNullOrWhiteSpace(response.Dialogue));
        Assert.Contains(response.Intent, Intents);
    }

    [Fact]
    public async Task Same_context_same_answer()
    {
        var a = await Reply(Ctx("Bom dia! Como vai?", State("hunger")));
        var b = await Reply(Ctx("Bom dia! Como vai?", State("hunger")));
        Assert.Equal(a, b);
    }

    [Fact]
    public async Task Intent_follows_what_the_player_said()
    {
        Assert.Equal("greet", (await Reply(Ctx("Bom dia! Como vai?"))).Intent);
        Assert.Equal("ask", (await Reply(Ctx("Tem alguma novidade por aqui?"))).Intent);
        Assert.Equal("ask", (await Reply(Ctx("Preciso de ajuda."))).Intent);
        Assert.Equal("farewell", (await Reply(Ctx("Até logo."))).Intent);
    }

    [Fact]
    public async Task An_urgent_need_from_the_engine_shows_in_the_speech_and_mood()
    {
        var hungry = await Reply(Ctx("Bom dia! Como vai?", State("hunger")));
        Assert.Contains("fome", hungry.Dialogue);
        Assert.Equal("concerned", hungry.Emotion);
        var offered = await Reply(Ctx("Posso ajudar em algo?", State("hunger")));
        Assert.Contains("fome", offered.Dialogue);
        var fine = await Reply(Ctx("Bom dia! Como vai?", State()));
        Assert.DoesNotContain("fome", fine.Dialogue);
    }

    [Fact]
    public async Task Affection_changes_the_tone()
    {
        var friend = await Reply(Ctx("Bom dia! Como vai?", State(affection: 80)));
        var stranger = await Reply(Ctx("Bom dia! Como vai?", State(affection: 0)));
        Assert.Equal("friendly", friend.Emotion);
        Assert.Equal("neutral", stranger.Emotion);
        Assert.NotEqual(friend.Dialogue, stranger.Dialogue);
    }

    [Fact]
    public async Task News_uses_only_what_the_npc_believes()
    {
        var withBelief = await Reply(Ctx("Tem alguma novidade por aqui?", State(), ["o ferreiro casou"]));
        Assert.Contains("O ferreiro casou", withBelief.Dialogue);
        var none = await Reply(Ctx("Tem alguma novidade por aqui?", State()));
        Assert.DoesNotContain("casou", none.Dialogue);
    }

    [Fact]
    public async Task Respects_the_allowed_intents_and_proposes_nothing()
    {
        var restricted = new LlmContext("Ana", "Bom dia!", ["ask"], State: State());
        var response = await new RuleBasedLlmProvider().GetResponseAsync(restricted);
        Assert.Equal("ask", response.Intent);
        Assert.Empty(response.ProposedActions);
        Assert.Empty(response.MemoryCandidates);
    }

    [Fact]
    public void The_assembler_hands_over_the_npc_state_read_only()
    {
        var (world, _) = ScenarioRunner.Create(3);
        var npc = world.Npcs[0];
        var session = new ConversationSession(SessionId: 4, npc.Id, OpenedAtTick: 10, LastTurnTick: 10, IsActive: true);
        var context = LlmContextAssembler.Assemble(world, npc, session, "Bom dia!", Intents, [], tick: 10);
        Assert.NotNull(context.State);
        Assert.Equal(npc.Health, context.State!.Health);
        Assert.Null(context.State.Affection); // desconhecidos: ler o estado não cria relação
        Assert.Equal(npc.Personality.Agreeableness, context.State.Agreeableness);
    }

    private static NpcDialogueState At(int hour, string? relation, double? affection = null) =>
        new(90, null, affection, null, 50, 50, 50, relation, hour, 24);

    /// <summary>#260: o cônjuge não é tratado como desconhecido, e ninguém diz "Bom dia!" à meia-noite.</summary>
    [Fact]
    public async Task A_spouse_at_midnight_gets_an_intimate_late_greeting_not_good_morning_nor_a_stranger_offer_of_help()
    {
        var spouse = await Reply(Ctx("Oi! Como vai?", At(0, "spouse", 60)));

        Assert.DoesNotContain("Bom dia", spouse.Dialogue);
        Assert.DoesNotContain("Em que posso ajudar", spouse.Dialogue);
        Assert.Contains("meu bem", spouse.Dialogue);
        Assert.Equal("friendly", spouse.Emotion);
    }

    [Theory]
    [InlineData(8, "Bom dia")]
    [InlineData(15, "Boa tarde")]
    [InlineData(20, "Boa noite")]
    [InlineData(2, "Boa noite")]
    public async Task A_stranger_is_greeted_by_the_part_of_the_day_the_world_clock_says(int hour, string expected)
    {
        var response = await Reply(Ctx("Oi! Como vai?", At(hour, null)));

        Assert.Contains(expected, response.Dialogue);
    }

    [Fact]
    public async Task The_spouse_news_reply_stays_at_home_and_the_greeting_follows_the_time_for_the_spouse_too()
    {
        var morning = await Reply(Ctx("Bom dia! Como vai?", At(8, "spouse", 60)));
        var news = await Reply(Ctx("Tem alguma novidade por aqui?", At(14, "spouse", 60)));

        Assert.Contains("Bom dia", morning.Dialogue);
        Assert.DoesNotContain("Em que posso ajudar", morning.Dialogue);
        Assert.Contains(news.Dialogue, new[] { "Nada de novo que eu tenha ouvido, meu bem.", "Por aqui em casa, o dia segue como sempre." });
    }

    /// <summary>#543 (auditoria AAA): "Oi amor, como foi seu dia?" às 7 h recebia "Bom dia! Que bom começar o dia com você. Estou bem, e você?":
    /// um oi genérico que ignorava a pergunta. A resposta segue a hora do mundo e o que o motor diz que o NPC faz agora.</summary>
    [Theory]
    [InlineData(7, "O dia mal começou")]
    [InlineData(15, "Metade do dia já foi")]
    [InlineData(19, "O dia já está acabando")]
    [InlineData(23, "Já é noite")]
    public async Task How_was_your_day_is_answered_by_the_world_clock_not_with_a_generic_greeting(int hour, string expected)
    {
        var reply = await Reply(Ctx("Oi amor, como foi seu dia?", At(hour, "spouse", 60)));

        Assert.StartsWith(expected, reply.Dialogue);
        Assert.Contains("meu bem", reply.Dialogue);
    }

    [Fact]
    public async Task How_was_your_day_tells_what_the_engine_says_the_npc_is_doing_and_the_urgent_need()
    {
        var state = new NpcDialogueState(90, "hunger", 60, null, 50, 50, 50, "spouse", 12, 24, Activity: "Work");

        var reply = await Reply(Ctx("Como está sendo o seu dia?", state));

        Assert.Contains("Agora estou no trabalho.", reply.Dialogue);
        Assert.Contains("fome", reply.Dialogue);
        Assert.Equal("ask", reply.Intent);
    }

    /// <summary>#631 (auditoria AAA): "Oi, Torisis Qualorow! Como vai?" às 9 h recebia "Bom dia. Em que posso ajudar? Vou levando.": a oferta de
    /// ajuda no meio e a resposta à pergunta no fim. Agora a pergunta se responde primeiro, depois o cumprimento da hora, e a fala fecha com no
    /// máximo uma pergunta, no fim. Vale para toda variação do hash (sessões 1 a 12) e toda hora do dia.</summary>
    [Theory]
    [InlineData(9)]
    [InlineData(15)]
    [InlineData(20)]
    [InlineData(2)]
    public async Task How_are_you_is_answered_first_and_the_reply_ends_with_at_most_one_question(int hour)
    {
        for (long session = 1; session <= 12; session++)
        {
            var context = new LlmContext("Torisis Qualorow, Farmer, Vila", "Oi, Torisis Qualorow! Como vai?", Intents, SessionId: session, State: At(hour, null));

            string reply = (await Reply(context)).Dialogue;

            Assert.True(reply.StartsWith("Vou levando.") || reply.StartsWith("Tudo em ordem."), $"sessão {session}, {hour} h: \"{reply}\"");
            int question = reply.IndexOf('?');
            Assert.True(question < 0 || question == reply.Length - 1, $"a pergunta só no fim: \"{reply}\"");
        }
    }

    [Fact]
    public async Task How_are_you_is_answered_first_for_a_friend_a_spouse_and_someone_hungry()
    {
        var friend = await Reply(Ctx("Oi! Como vai?", At(9, null, 80)));
        var spouse = await Reply(Ctx("Oi, amor! Tudo bem?", At(9, "spouse", 60)));
        var hungry = await Reply(Ctx("Bom dia! Como vai?", new NpcDialogueState(90, "hunger", null, null, 50, 50, 50, null, 9, 24)));

        Assert.True(friend.Dialogue.StartsWith("Vou bem, agradeço por perguntar.") || friend.Dialogue.StartsWith("Por aqui está tudo em ordem."), friend.Dialogue);
        Assert.True(spouse.Dialogue.StartsWith("Estou bem.") || spouse.Dialogue.StartsWith("Aqui em casa está tudo em ordem."), spouse.Dialogue);
        Assert.StartsWith("Estou com tanta fome", hungry.Dialogue);
    }

    /// <summary>#631: o "oi" sem pergunta não ganha um "vou levando" que ninguém pediu; se a fala pergunta algo, é no fim.</summary>
    [Fact]
    public async Task A_plain_hello_is_not_answered_with_how_the_npc_is()
    {
        for (long session = 1; session <= 12; session++)
        {
            string reply = (await Reply(new LlmContext("Ana, Farmer, Vila", "Bom dia!", Intents, SessionId: session, State: At(9, null)))).Dialogue;

            Assert.DoesNotContain("Vou levando", reply);
            Assert.DoesNotContain("Tudo em ordem", reply);
            Assert.StartsWith("Bom dia", reply);
            int question = reply.IndexOf('?');
            Assert.True(question < 0 || question == reply.Length - 1, reply);
        }
    }
}
