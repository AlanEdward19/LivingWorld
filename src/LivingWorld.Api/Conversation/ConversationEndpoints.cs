using LivingWorld.AI;
using LivingWorld.Api.Players;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Api.Conversation;

public sealed record ConversationStartRequest(long NpcId);

public sealed record ConversationStartResponse(string Decision, long? SessionId,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Why = null);

/// <summary>#707: <c>PlayerId</c> diz de quem é o corpo que fala, no modo local; com sessão, o token já diz. Sem nenhum, a fala é de ninguém.</summary>
public sealed record ConversationSendRequest(long SessionId, string Message, string? PlayerId = null);

/// <summary>#303: <c>source</c> diz quem respondeu (<c>claude</c>, <c>rules</c>...), <c>fallback</c> por que caiu na reserva (<c>none</c>,
/// <c>no-credential</c>, <c>auth-expired</c>, <c>budget</c>, <c>timeout</c>, <c>error</c>, <c>invalid</c>; #60: <c>rate-limited</c>, <c>no-credit</c>,
/// <c>offline</c>, <c>overloaded</c>) e <c>ended</c> se o motor fechou a conversa pela proposta validada. #60: <c>usage</c> é o que a conta Claude do
/// jogador gastou (latência e tokens do turno, da conversa e da sessão, e quanto falta para voltar a chamar a API); nulo quando o
/// jogador conversa sem o Claude. #707: <c>note</c> é o que o motor viu na fala do jogador (chamou a pessoa pelo nome certo ou errado). Campo
/// novo opcional: o cliente antigo o ignora.</summary>
public sealed record ConversationSendResponse(
    string Dialogue, string Emotion, string Intent, IReadOnlyList<string> ProposedActions, string Source, string Fallback, bool Ended,
    LlmTurnUsage? Usage = null, string? Note = null);

public sealed record ConversationEndRequest(long SessionId);

public sealed record ConversationEndResponse(string Result);

/// <summary>Liga os endpoints HTTP ao pipeline já pronto (<see cref="ConversationSessionStore"/>,
/// <see cref="ConversationOrchestrator"/>) — nenhuma lógica de decisão nova aqui, só tradução
/// request/response e os 404/409 que a spec pede.</summary>
public static class ConversationEndpoints
{
    // #303: intenções e ações permitidas vêm do estado do NPC (ConversationProposals), não de lista fixa.
    internal const long ExpireAfterTicks = 100;

    internal static readonly NeedsRules NeedsRules = ScenarioRunner.DefaultNeedsRules;

    // Sleep é a única ação declarada Forbidden: não dá para acordar alguém para conversar. Mesmas regras da interação do jogador.
    internal static readonly LlmRules ConversationLlmRules = ConversationAvailabilityPolicy.PlayerRules;

    public static void MapConversationEndpoints(
        this WebApplication app, WorldHost host, ConversationSessionStore sessions, ConversationOrchestrator orchestrator,
        object? worldGate = null, string providerName = "rules", ClaudeAccount? account = null, PlayerCommandGateway? players = null,
        PlayerSessionTokens? tokens = null, PlayerAuthPolicy? policy = null)
    {
        app.MapPost("/conversations/start", (HttpContext http, ConversationStartRequest request) =>
        {
            var world = host.Current;
            var npc = FindNpc(world, request.NpcId);
            if (npc is null) return Results.NotFound();

            // #1295: quem pede é o jogador da sessão; a recusa hostil tem motivo e ele vai à tela
            string? why = tokens?.PlayerOf(PlayerEndpoints.BearerOf(http)) is { } player ? players?.HostilityOf(player, npc.Id.Value) : null;
            var ctx = NewRequestScopedTickContext(world);
            var (decision, session) = sessions.StartConversation(npc, NeedsRules, ConversationLlmRules, why, ctx, ExpireAfterTicks);

            return Results.Ok(new ConversationStartResponse(decision.ToString(), session?.SessionId, decision == ConversationStartDecision.RejectedHostile ? why : null));
        });

        app.MapPost("/conversations/send", async (HttpContext http, IConfiguration config, ConversationSendRequest request) =>
        {
            string? playerId = request.PlayerId ?? tokens?.PlayerOf(PlayerEndpoints.BearerOf(http)); // #707
            if (request.PlayerId is not null && tokens is not null && PlayerEndpoints.Identify(http, tokens, policy?.Required ?? false, request.PlayerId) is { } refused) return refused;
            var world = host.Current;
            var session = sessions.Find(request.SessionId);
            if (session is null) return Results.NotFound();

            var npc = FindNpc(world, session.NpcId.Value);
            if (npc is null || !npc.IsAlive)
            {
                sessions.EndConversation(session.SessionId);
                return Results.Conflict("npc-dead");
            }

            // #1450: um dos dois já foi embora: quem diz é o mundo
            if (session is { IsActive: true, Player: { } speaker } && players?.StillTalks(speaker, npc.Id.Value) == false)
                sessions.EndConversation(session.SessionId);
            if (sessions.Find(session.SessionId) is not { IsActive: true }) return Results.Conflict("session-ended");

            string? note = playerId is null ? null : players?.CallInText(playerId, npc.Id.Value, request.Message); // antes da resposta: quem foi chamado já reagiu
            var ctx = NewRequestScopedTickContext(world);
            IReadOnlyList<string> intents, actions;
            lock (worldGate ?? new object())
            {
                intents = ConversationProposals.IntentsFor(world, npc);
                actions = ConversationProposals.ActionsFor(world, npc);
            }

            // #1458: o Claude só fala com quem ligou a conta dele neste computador; os outros seguem pelo provedor do servidor, sem aviso
            var claude = account?.Voice is { } voice && AccountOwner.Is(http, config) ? voice : null;
            var turn = await orchestrator.SendMessageAsync(world, npc, session, request.Message, intents, actions, ctx, worldGate,
                claude, claude is null ? null : VoiceBudget(claude), SpeechLanguage.Of(http.Request.Headers.AcceptLanguage));
            string source = turn.Fallback != LlmFallbackReason.None ? "rules" : claude is null ? providerName : AnthropicLlmProvider.ProviderName;
            if (turn.Fallback != LlmFallbackReason.None)
                app.Logger.LogInformation("LLM: conversa {Session} caiu nas regras ({Reason})", session.SessionId, turn.Fallback);
            // #60: o gasto do turno na conta do jogador (só medida: nada disto entra no mundo).
            var usage = claude?.Meter.EndTurn(session.SessionId, turn.Fallback, claude.RetryIn);

            return Results.Ok(new ConversationSendResponse(
                turn.Dialogue, turn.Emotion, turn.Intent, turn.ProposedActions, source, FallbackCode(turn.Fallback), turn.Ended, usage, note));
        });

        app.MapPost("/conversations/end", (ConversationEndRequest request) =>
        {
            if (sessions.Find(request.SessionId) is { IsActive: true, Player: { } speaker } session) players?.SayGoodbye(speaker, session.NpcId.Value); // #1450
            var result = sessions.EndConversation(request.SessionId);
            return result == EndConversationResult.Ok ? Results.Ok(new ConversationEndResponse("Ok")) : Results.NotFound();
        });
    }

    /// <summary>O prazo da chamada mais folga: quem corta primeiro é o provedor, que diz o motivo.</summary>
    internal static TimeSpan VoiceBudget(AnthropicLlmProvider claude) => claude.Options.Timeout + TimeSpan.FromSeconds(1);

    /// <summary>O motivo da reserva em código curto para o cliente (nunca a mensagem da exceção).</summary>
    internal static string FallbackCode(LlmFallbackReason reason) => LlmFallbackCodes.Of(reason);

    private static Npc? FindNpc(WorldState world, long id)
    {
        var npcId = new NpcId(id);
        foreach (var npc in world.Npcs)
            if (npc.Id == npcId) return npc;
        return null;
    }

    // ponytail: `WorldState.Rng`/`.Scheduler` são `internal` (só Simulation/LivingWorld.Tests via
    // InternalsVisibleTo) — Api não pode pegar os streams/scheduler reais do mundo sem uma nova
    // API pública em WorldState.cs, fora do escopo deste arquivo (só arquivos de Api). Nenhum
    // código de conversa consome `ctx.Rng(...)`, e `ctx.ScheduleEvent` só grava num scheduler
    // descartável — sem custo, porque este host ainda não roda `WorldClock` (mesma limitação já
    // registrada no SPEC_DEVIATION de `Program.cs`: mundo efêmero, sem loop de tick). O tick
    // corrente (`ctx.CurrentTick`) continua correto porque vem de `world.CurrentDate`, não do
    // scheduler/rng descartáveis.
    private static TickContext NewRequestScopedTickContext(WorldState world) =>
        new(world, new WorldRngRegistry(world.Seed), new EventScheduler());
}
