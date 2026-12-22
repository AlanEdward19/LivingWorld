using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.AI;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Llm;

/// <summary>#303: conversa com o NPC pelo Claude, sem rede (um <see cref="HttpMessageHandler"/> falso faz o papel da API): o pedido
/// leva o estado do motor, o que a LLM propõe passa pela validação do motor, toda falha cai nas regras sem quebrar a conversa, o
/// orçamento corta, e a chave nunca aparece em log, resposta ou exceção.</summary>
public class ClaudeConversationTests
{
    internal const string Key = "sk-ant-test-NAO-VAZAR-123";
    private static readonly WorldCalendar Calendar = new(24, 30, 12);
    internal static readonly string[] Emotions = ["neutral", "friendly", "concerned", "annoyed", "curious"];

    internal sealed record Fixture(WorldState World, TickContext Ctx, Npc Npc, ConversationSessionStore Store, ConversationSession Session);

    internal static Fixture Build(bool withHome = true, bool sick = false, bool hungry = false)
    {
        var map = ScenarioRunner.DefaultMap(seed: 1);
        var needs = NeedsRules.Create(0, 0, 0, 0, urgencyThreshold: 70, maxActionSelectionSteps: 10, hysteresisEnabled: false,
            continuityBonus: 0, homelessSleepEfficiency: 0.5).Value!;
        var actions = ActionCatalog.Create(Enum.GetValues<ActionType>().ToDictionary(a => a, _ => 8), [], ActionType.Idle).Value!;
        var world = new WorldState(Calendar, seed: 1, map, ScenarioRunner.DefaultPopulationCatalog, ScenarioRunner.DefaultPopulationRules,
            needs, actions, LifeStageRules.Create(childMaxAge: 14, adultMaxAge: 64).Value!, familyRules: ScenarioRunner.DefaultFamilyRules);
        var here = new CellCoord(1, 1);
        var npc = new Npc(new NpcId(1), "Ana", Sex.Female, WorldDate.Epoch(Calendar).AddYears(-30), new CultureId(1), here,
            motherId: null, fatherId: null, household: withHome ? new HouseholdId(1) : null, health: 100,
            personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!, profession: ProfessionType.None, currentLocation: here);
        world.AddNpc(npc);
        world.AdvanceNpcIdTo(2);
        if (withHome)
        {
            world.AddHousehold(new Household(new HouseholdId(1), here, npc.Id, [npc.Id]));
            world.AdvanceHouseholdIdTo(2);
        }

        if (hungry) npc.SetHunger(10, 0);
        if (sick) world.AddInfection(new Infection(npc.Id, 1, 500) { Symptomatic = true });
        npc.SetCurrentAction(ActionType.Work, 0);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var store = new ConversationSessionStore();
        var (_, session) = store.StartConversation(npc, needs, LlmRules.Default, null, ctx, expireAfterTicks: 100);
        return new Fixture(world, ctx, npc, store, session!);
    }

    /// <summary>A API falsa: devolve o que o teste manda, guarda os pedidos e pode demorar ou falhar.</summary>
    internal sealed class FakeApi(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Bodies.Add(body);
            return await respond(request, cancellationToken);
        }

        public static FakeApi Replying(string json, long input = 900, long output = 60, long cacheRead = 700) => new((_, _) =>
            Task.FromResult(Ok(json, input, output, cacheRead)));
    }

    internal static HttpResponseMessage Ok(string json, long input, long output, long cacheRead)
    {
        var message = new JsonObject
        {
            ["id"] = "msg_1",
            ["type"] = "message",
            ["role"] = "assistant",
            ["model"] = AnthropicOptions.DefaultModel,
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = json }),
            ["stop_reason"] = "end_turn",
            ["stop_sequence"] = null,
            ["usage"] = new JsonObject
            {
                ["input_tokens"] = input,
                ["output_tokens"] = output,
                ["cache_read_input_tokens"] = cacheRead,
                ["cache_creation_input_tokens"] = 0,
            },
        };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(message.ToJsonString(), Encoding.UTF8, "application/json") };
    }

    internal static string Reply(string dialogue = "Oi! Estou morrendo de fome, mas tudo bem.", string intent = "greet", params string[] actions) =>
        JsonSerializer.Serialize(new { dialogue, emotion = "concerned", intent, proposedActions = actions });

    /// <summary>#329: sem <paramref name="credentials"/>, nenhuma credencial resolve (nunca a cadeia do SDK, que leria a máquina).</summary>
    internal static (AnthropicLlmProvider Provider, List<string> Log) Claude(FakeApi api, string? key = Key, AnthropicOptions? options = null, LlmTokenBudget? budget = null,
        ILlmCredentialSource? credentials = null, TimeProvider? time = null)
    {
        var log = new List<string>();
        var o = (options ?? new AnthropicOptions()) with { ApiKey = key, BaseUrl = "http://fake.anthropic.local", Emotions = Emotions };
        // #342: o provedor monta o HttpClient sem o limite de 100 s: nenhum temporizador de parede corre no caminho do teste.
        return (new AnthropicLlmProvider(o, api, budget, log.Add, credentials ?? new FakeCredentials(LlmCredentialInfo.None), time), log);
    }

    internal static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);

    internal static ConversationOrchestrator Orchestrator(Fixture f, ILlmProvider provider, TimeProvider? time = null) =>
        new(f.Store, new ConversationEffectsApplier(), provider, Emotions, Budget, fallbackProvider: new RuleBasedLlmProvider(), time: time);

    /// <summary>#342: a API que nunca responde (como um socket parado): avisa quando o pedido chega e só sai pelo cancelamento.</summary>
    internal static (FakeApi Api, Task<CancellationToken> Reached) HangingApi()
    {
        var reached = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new FakeApi(async (_, cancel) =>
        {
            reached.TrySetResult(cancel);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancel);
            return Ok(Reply(), 1, 1, 0);
        });
        return (api, reached.Task);
    }

    internal static Task<ValidatedLlmTurn> Say(Fixture f, ConversationOrchestrator o, string text) => o.SendMessageAsync(
        f.World, f.Npc, f.Session, text, ConversationProposals.IntentsFor(f.World, f.Npc), ConversationProposals.ActionsFor(f.World, f.Npc), f.Ctx);

    [Fact]
    public async Task The_request_carries_the_npc_state_from_the_engine_and_the_stable_rules_are_cached()
    {
        var f = Build(sick: true, hungry: true);
        var api = FakeApi.Replying(Reply());
        var (claude, _) = Claude(api);

        var turn = await Say(f, Orchestrator(f, claude), "Oi, Ana! Tudo bem?");

        Assert.Equal(LlmFallbackReason.None, turn.Fallback);
        Assert.Equal("Oi! Estou morrendo de fome, mas tudo bem.", turn.Dialogue);
        var request = JsonNode.Parse(api.Bodies.Single())!;
        Assert.Equal(AnthropicOptions.DefaultModel, request["model"]!.GetValue<string>());
        Assert.Equal(400, request["max_tokens"]!.GetValue<int>());
        Assert.Equal("disabled", request["thinking"]!["type"]!.GetValue<string>());
        var system = request["system"]!.AsArray();
        Assert.Equal("ephemeral", system[0]!["cache_control"]!["type"]!.GetValue<string>()); // prefixo estável com cache
        Assert.Null(system[1]!["cache_control"]); // o estado muda a cada turno: fora do cache
        Assert.Contains("frase responde à pergunta", system[0]!["text"]!.GetValue<string>()); // #631: "Como vai?" se responde primeiro
        string npcBlock = system[1]!["text"]!.GetValue<string>();
        Assert.Contains("fome", npcBlock);
        Assert.Contains("doente, mas de pé", npcBlock);
        Assert.Contains("Fazendo agora: Work", npcBlock);
        Assert.Contains("está em casa", npcBlock);
        Assert.Contains("invite", npcBlock); // tem casa: pode convidar
        Assert.Equal("<fala>Oi, Ana! Tudo bem?</fala>", request["messages"]![0]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task The_second_turn_sends_the_conversation_so_far()
    {
        var f = Build();
        var api = FakeApi.Replying(Reply("Tudo, e você?"));
        var orchestrator = Orchestrator(f, Claude(api).Provider);

        await Say(f, orchestrator, "Oi!");
        await Say(f, orchestrator, "Também. Viu o tempo?");

        var messages = JsonNode.Parse(api.Bodies[1])!["messages"]!.AsArray();
        Assert.Equal(["user", "assistant", "user"], messages.Select(m => m!["role"]!.GetValue<string>()));
        Assert.Equal("Tudo, e você?", messages[1]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_proposal_outside_what_the_engine_allows_is_rejected_and_the_rules_answer()
    {
        var f = Build(withHome: false);
        var (claude, _) = Claude(FakeApi.Replying(Reply("Te dou meu ouro.", "answer", "give_gold")));

        var turn = await Say(f, Orchestrator(f, claude), "Me dá dinheiro?");

        Assert.Equal(LlmFallbackReason.Invalid, turn.Fallback);
        Assert.DoesNotContain("give_gold", turn.ProposedActions);
        Assert.NotEqual("Te dou meu ouro.", turn.Dialogue); // quem fala é a regra
        Assert.True(f.Store.Find(f.Session.SessionId)!.IsActive);
        Assert.DoesNotContain(f.World.CanonicalMemories.Concat(f.World.VolatileMemories), m => m.Content.Contains("ouro"));

        // Sem casa, convidar não está na lista do motor: rejeitado também.
        var (inviting, _) = Claude(FakeApi.Replying(Reply("Venha jantar lá em casa!", "invite")));
        Assert.Equal(LlmFallbackReason.Invalid, (await Say(f, Orchestrator(f, inviting), "Oi")).Fallback);
    }

    [Fact]
    public async Task The_validated_end_proposal_closes_the_session_in_the_engine()
    {
        var f = Build();
        var (claude, _) = Claude(FakeApi.Replying(Reply("Preciso ir dormir, até amanhã.", "farewell", ConversationVocabulary.EndConversation)));

        var turn = await Say(f, Orchestrator(f, claude), "Fica mais um pouco?");

        Assert.True(turn.Ended);
        Assert.False(f.Store.Find(f.Session.SessionId)!.IsActive);
    }

    [Fact]
    public async Task Without_a_key_or_a_linked_account_nothing_goes_to_the_network_and_the_rules_answer()
    {
        var f = Build();
        var api = FakeApi.Replying(Reply());
        var (claude, _) = Claude(api, key: null);

        var turn = await Say(f, Orchestrator(f, claude), "Bom dia!");

        Assert.Equal(LlmFallbackReason.NoCredential, turn.Fallback);
        Assert.Empty(api.Bodies);
        Assert.False(string.IsNullOrWhiteSpace(turn.Dialogue));
        Assert.DoesNotContain("não responde no momento", turn.Dialogue); // a regra fala de verdade, não a mensagem muda
    }

    /// <summary>#342: o relógio é do teste (<see cref="ManualTimeProvider"/>), não da parede: o tempo do provedor corta a chamada
    /// exatamente no limite configurado, antes do orçamento da interação, e as regras respondem. Nada aqui mede a máquina.</summary>
    [Fact]
    public async Task A_slow_api_times_out_and_the_rules_answer_within_the_budget()
    {
        var f = Build();
        var time = new ManualTimeProvider();
        var (api, reached) = HangingApi();
        var limit = TimeSpan.FromMilliseconds(200);
        var (claude, log) = Claude(api, options: new AnthropicOptions { Timeout = limit }, time: time);

        var pending = Say(f, Orchestrator(f, claude, time), "Oi!");
        var call = await reached;
        time.Advance(limit - TimeSpan.FromMilliseconds(1));
        Assert.False(call.IsCancellationRequested); // antes do limite a chamada segue esperando
        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(call.IsCancellationRequested); // no limite o provedor corta a rede, sem esperar a API
        var turn = await pending;

        Assert.Equal(LlmFallbackReason.Timeout, turn.Fallback);
        Assert.True(time.Elapsed < Budget, $"o corte veio em {time.Elapsed}, fora do orçamento de {Budget}");
        Assert.False(string.IsNullOrWhiteSpace(turn.Dialogue));
        Assert.DoesNotContain("não responde no momento", turn.Dialogue); // a regra fala de verdade, não a mensagem muda
        Assert.Contains(log, l => l == "claude: tempo esgotado em 200 ms");
    }

    /// <summary>#342: se o provedor não corta sozinho, o orçamento da interação corta: a chamada é interrompida no orçamento, nunca
    /// esperada até o fim, e as regras respondem.</summary>
    [Fact]
    public async Task A_provider_that_never_gives_up_is_cut_by_the_interaction_budget()
    {
        var f = Build();
        var time = new ManualTimeProvider();
        var (api, reached) = HangingApi();
        var (claude, _) = Claude(api, options: new AnthropicOptions { Timeout = TimeSpan.FromHours(1) }, time: time);

        var pending = Say(f, Orchestrator(f, claude, time), "Oi!");
        var call = await reached;
        time.Advance(Budget - TimeSpan.FromMilliseconds(1));
        Assert.False(call.IsCancellationRequested);
        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(call.IsCancellationRequested);
        var turn = await pending;

        Assert.Equal(LlmFallbackReason.Timeout, turn.Fallback);
        Assert.Equal(Budget, time.Elapsed);
        Assert.False(string.IsNullOrWhiteSpace(turn.Dialogue));
    }

    [Fact]
    public async Task The_token_budget_cuts_the_session_and_measures_what_was_spent()
    {
        var f = Build();
        var api = FakeApi.Replying(Reply(), input: 900, output: 60, cacheRead: 700);
        var budget = new LlmTokenBudget(perSession: 1_000, perDay: 100_000);
        var (claude, log) = Claude(api, budget: budget);
        var orchestrator = Orchestrator(f, claude);

        var first = await Say(f, orchestrator, "Oi!");
        var second = await Say(f, orchestrator, "E aí?");

        Assert.Equal(LlmFallbackReason.None, first.Fallback);
        Assert.Equal(new LlmUsage("claude", AnthropicOptions.DefaultModel, first.Usage!.LatencyMs, 900, 60, 700, 0), first.Usage);
        Assert.Equal(1_660, budget.UsedToday);
        Assert.Equal(LlmFallbackReason.Budget, second.Fallback);
        Assert.Single(api.Bodies); // a segunda nem saiu
        Assert.Contains(log, l => l.Contains("saída 60"));
    }

    [Fact]
    public async Task The_key_never_shows_in_logs_replies_or_errors_even_when_the_server_echoes_it()
    {
        var f = Build();
        // O pior servidor: devolve 401 com todos os cabeçalhos do pedido (a chave inclusa) no corpo.
        var api = new FakeApi((request, _) =>
        {
            string headers = string.Join("\n", request.Headers.Select(h => h.Key + ": " + string.Join(",", h.Value)));
            Assert.Contains(Key, headers); // a chave foi mesmo enviada
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("{\"type\":\"error\",\"error\":{\"type\":\"authentication_error\",\"message\":\"" + headers.Replace("\n", " ") + "\"}}",
                    Encoding.UTF8, "application/json"),
            });
        });
        var (claude, log) = Claude(api);

        var turn = await Say(f, Orchestrator(f, claude), "Oi!");
        var direct = await Assert.ThrowsAsync<LlmUnavailableException>(() => claude.GetResponseAsync(new LlmContext("Ana", "Oi", ["greet"])));

        Assert.Equal(LlmFallbackReason.AuthExpired, turn.Fallback); // #329: um 401 agora tem nome (antes caía no genérico Error)
        Assert.NotEmpty(log);
        Assert.DoesNotContain(log, l => l.Contains(Key));
        Assert.DoesNotContain(Key, JsonSerializer.Serialize(turn));
        Assert.DoesNotContain(Key, direct.ToString());
        Assert.DoesNotContain(Key, new AnthropicOptions { ApiKey = Key }.ToString());
    }

    [Fact]
    public async Task Context_assembly_reads_only_state_and_does_not_change_the_world()
    {
        var f = Build(sick: true, hungry: true);
        string before = JsonSerializer.Serialize(f.World.Npcs.Select(n => (n.Id.Value, n.Health, n.CurrentLocation.X)));

        var context = LlmContextAssembler.Assemble(f.World, f.Npc, f.Session, "oi", ["greet"], [], tick: 0);

        Assert.Equal("hunger", context.State!.UrgentNeed);
        Assert.Equal("sick", context.State.Illness);
        Assert.Equal("Work", context.State.Activity);
        Assert.True(context.State.HasHome);
        Assert.True(context.State.AtHome);
        Assert.Equal(before, JsonSerializer.Serialize(f.World.Npcs.Select(n => (n.Id.Value, n.Health, n.CurrentLocation.X))));
        await Task.CompletedTask;
    }

    /// <summary>#320: os sintomas do corpo entram no contexto em palavras por intensidade (nunca o número cru), e o "acabou de desmaiar"
    /// enquanto dura o episódio que o desmaio começa; o pedido ao Claude leva isso no bloco do NPC.</summary>
    [Fact]
    public async Task Body_symptoms_reach_the_context_as_words_by_intensity()
    {
        var run = LivingWorld.Tests.Unit.Cities.Playtest13Tests.Couple(body: false, 10, 275);
        var (world, rafael) = (run.World, run.Rafael);
        long ms = world.CurrentDate.TotalMilliseconds;
        Assert.Null(LlmContextAssembler.SymptomsOf(world, rafael, ms)); // corpo bem: nada
        rafael.SetBuiltinNeedAtMs("thirst", 0, ms); // desidratação no fundo: tontura 90, fraqueza 60, náusea 35, dor 30 (dado); o desmaio soma tontura 45 e fraqueza 25
        Assert.True(LivingWorld.Simulation.Objects.BodySymptoms.Start(world, rafael, "after-faint", ms));

        var felt = LlmContextAssembler.SymptomsOf(world, rafael, ms + 60_000)!;

        Assert.Equal("acabou de desmaiar", felt[0]);
        Assert.True(felt.Contains("tontura muito forte"), string.Join(" | ", felt));
        Assert.True(felt.Contains("fraqueza muito forte"), string.Join(" | ", felt));
        Assert.True(felt.Contains("náusea forte"), string.Join(" | ", felt));
        Assert.True(felt.Contains("dor leve"), string.Join(" | ", felt));
        Assert.DoesNotContain(felt, f => f.Any(char.IsDigit));
        Assert.Null(LlmContextAssembler.SymptomsOf(world, run.Marina, ms)); // só o corpo de quem sente

        var store = new ConversationSessionStore();
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var (_, session) = store.StartConversation(rafael, world.NeedsRules, ConversationAvailabilityPolicy.PlayerRules, null, ctx, 100);
        var api = FakeApi.Replying(Reply("Tô meio tonto, preciso de água."));
        var turn = await new ConversationOrchestrator(store, new ConversationEffectsApplier(), Claude(api).Provider, Emotions, TimeSpan.FromSeconds(5),
            new RuleBasedLlmProvider()).SendMessageAsync(world, rafael, session!, "Tudo bem?", ConversationProposals.IntentsFor(world, rafael),
            ConversationProposals.ActionsFor(world, rafael), ctx);

        Assert.Equal(LlmFallbackReason.None, turn.Fallback);
        string npcBlock = JsonNode.Parse(api.Bodies.Single())!["system"]![1]!["text"]!.GetValue<string>();
        Assert.Contains("O corpo sente: acabou de desmaiar, náusea forte, tontura muito forte, dor leve, fraqueza muito forte", npcBlock);
    }

    /// <summary>#320: desmaiado não conversa. O motor recusa abrir a conversa e, com uma já aberta, encerra antes de chamar qualquer
    /// provedor (nem Claude nem regra falam por um corpo caído).</summary>
    [Fact]
    public async Task A_fainted_npc_cannot_talk_and_no_provider_is_called()
    {
        var f = Build();
        var api = FakeApi.Replying(Reply());
        var (claude, _) = Claude(api);
        f.Npc.SetBodyTask(new BodyTask(LivingWorld.Simulation.Objects.Fainting.FaintAction, 0, 120_000));

        var turn = await Say(f, Orchestrator(f, claude), "Ana? Ana, acorda!");

        Assert.Equal(LlmFallbackReason.Unconscious, turn.Fallback);
        Assert.True(turn.Ended);
        Assert.Contains("desacordad", turn.Dialogue);
        Assert.Empty(api.Bodies);
        Assert.False(f.Store.Find(f.Session.SessionId)!.IsActive);
        Assert.Empty(f.World.CanonicalMemories.Concat(f.World.VolatileMemories)); // nada vira memória de quem não ouviu

        var needs = f.World.NeedsRules;
        var (decision, again) = f.Store.StartConversation(f.Npc, needs, ConversationAvailabilityPolicy.PlayerRules, null, f.Ctx, 100);
        Assert.Equal(ConversationStartDecision.RejectedUnavailable, decision);
        Assert.Null(again);
    }
}
