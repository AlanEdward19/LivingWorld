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
/// servidor conversa sem o Claude. #707: <c>note</c> é o que o motor viu na fala do jogador (chamou a pessoa pelo nome certo ou errado). Campo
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
        object? worldGate = null, string providerName = "rules", AnthropicLlmProvider? claude = null, PlayerCommandGateway? players = null,
        PlayerSessionTokens? tokens = null, PlayerAuthPolicy? policy = null)
    {
        object gate = worldGate ?? new object();

        // #1000: quem conversa. Com o servidor aberto a outras máquinas, só com sessão (401); a conversa de um jogador não é de outro (403).
        IResult? Refusal(HttpContext http, string? stated, out string? player)
        {
            string? session = tokens?.PlayerOf(PlayerEndpoints.BearerOf(http));
            player = stated ?? session;
            return tokens is null ? null : PlayerEndpoints.Identify(http, tokens, policy?.Required ?? false, stated ?? session ?? "");
        }

        IResult? NotTheirs(long sessionId, string? player) =>
            sessions.OwnerOf(sessionId) is { } owner && owner != player && (policy?.Required ?? false) ? Results.StatusCode(StatusCodes.Status403Forbidden) : null;

        app.MapPost("/conversations/start", (HttpContext http, ConversationStartRequest request) =>
        {
            if (Refusal(http, null, out string? player) is { } refused) return refused;
            lock (gate)
            {
                var world = host.Current;
                if (world.FindNpc(new NpcId(request.NpcId)) is not { } npc) return Results.NotFound();

                // #1295: quem pede é o jogador da sessão; a recusa hostil tem motivo e ele vai à tela
                string? why = player is null ? null : players?.HostilityOf(player, npc.Id.Value);
                var ctx = NewRequestScopedTickContext(world);
                var (decision, session) = sessions.StartConversation(npc, NeedsRules, ConversationLlmRules, why, ctx, ExpireAfterTicks);
                if (session is not null && player is not null) sessions.Own(session.SessionId, player);

                return Results.Ok(new ConversationStartResponse(decision.ToString(), session?.SessionId, decision == ConversationStartDecision.RejectedHostile ? why : null));
            }
        });

        app.MapPost("/conversations/send", async (HttpContext http, ConversationSendRequest request) =>
        {
            if (Refusal(http, request.PlayerId, out string? playerId) is { } refused) return refused; // #707
            var world = host.Current;
            ConversationSession? session;
            lock (gate) session = sessions.Find(request.SessionId);
            if (session is null) return Results.NotFound();
            if (NotTheirs(request.SessionId, playerId) is { } foreign) return foreign;

            var npc = world.FindNpc(session.NpcId);
            if (npc is null || !npc.IsAlive)
            {
                lock (gate) sessions.EndConversation(session.SessionId);
                return Results.Conflict("npc-dead");
            }

            if (!session.IsActive) return Results.Conflict("session-ended");

            string? note = playerId is null ? null : players?.CallInText(playerId, npc.Id.Value, request.Message); // antes da resposta: quem foi chamado já reagiu
            var ctx = NewRequestScopedTickContext(world);
            IReadOnlyList<string> intents, actions;
            lock (gate)
            {
                intents = ConversationProposals.IntentsFor(world, npc);
                actions = ConversationProposals.ActionsFor(world, npc);
            }

            var turn = await orchestrator.SendMessageAsync(world, npc, session, request.Message, intents, actions, ctx, gate,
                players is null ? null : reply => players.Talk(world, playerId, npc.Id, ctx.CurrentTick, reply)); // #1000
            string source = turn.Fallback == LlmFallbackReason.None ? providerName : "rules";
            if (turn.Fallback != LlmFallbackReason.None)
                app.Logger.LogInformation("LLM: conversa {Session} caiu nas regras ({Reason})", session.SessionId, turn.Fallback);
            // #60: o gasto do turno na conta do jogador (só medida: nada disto entra no mundo).
            var usage = claude?.Meter.EndTurn(session.SessionId, turn.Fallback, claude.RetryIn);

            return Results.Ok(new ConversationSendResponse(
                turn.Dialogue, turn.Emotion, turn.Intent, turn.ProposedActions, source, FallbackCode(turn.Fallback), turn.Ended, usage, note));
        });

        app.MapPost("/conversations/end", (HttpContext http, ConversationEndRequest request) =>
        {
            if (Refusal(http, null, out string? player) is { } refused) return refused;
            lock (gate)
            {
                if (NotTheirs(request.SessionId, player) is { } foreign) return foreign;
                var result = sessions.EndConversation(request.SessionId);
                return result == EndConversationResult.Ok ? Results.Ok(new ConversationEndResponse("Ok")) : Results.NotFound();
            }
        });
    }

    /// <summary>O motivo da reserva em código curto para o cliente (nunca a mensagem da exceção).</summary>
    internal static string FallbackCode(LlmFallbackReason reason) => LlmFallbackCodes.Of(reason);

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
