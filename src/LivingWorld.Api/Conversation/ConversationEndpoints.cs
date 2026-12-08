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

public sealed record ConversationStartResponse(string Decision, long? SessionId);

public sealed record ConversationSendRequest(long SessionId, string Message);

/// <summary>#303: <c>source</c> diz quem respondeu (<c>claude</c>, <c>rules</c>...), <c>fallback</c> por que caiu na reserva (<c>none</c>,
/// <c>no-credential</c>, <c>auth-expired</c>, <c>budget</c>, <c>timeout</c>, <c>error</c>, <c>invalid</c>) e <c>ended</c> se o motor fechou a conversa pela proposta validada.</summary>
public sealed record ConversationSendResponse(
    string Dialogue, string Emotion, string Intent, IReadOnlyList<string> ProposedActions, string Source, string Fallback, bool Ended);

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
        object? worldGate = null, string providerName = "rules")
    {
        app.MapPost("/conversations/start", (ConversationStartRequest request) =>
        {
            var world = host.Current;
            var npc = FindNpc(world, request.NpcId);
            if (npc is null) return Results.NotFound();

            var ctx = NewRequestScopedTickContext(world);
            var (decision, session) = sessions.StartConversation(npc, NeedsRules, ConversationLlmRules, relationshipToInitiator: null, ctx, ExpireAfterTicks);

            return Results.Ok(new ConversationStartResponse(decision.ToString(), session?.SessionId));
        });

        app.MapPost("/conversations/send", async (ConversationSendRequest request) =>
        {
            var world = host.Current;
            var session = sessions.Find(request.SessionId);
            if (session is null) return Results.NotFound();

            var npc = FindNpc(world, session.NpcId.Value);
            if (npc is null || !npc.IsAlive)
            {
                sessions.EndConversation(session.SessionId);
                return Results.Conflict("npc-dead");
            }

            if (!session.IsActive) return Results.Conflict("session-ended");

            var ctx = NewRequestScopedTickContext(world);
            IReadOnlyList<string> intents, actions;
            lock (worldGate ?? new object())
            {
                intents = ConversationProposals.IntentsFor(world, npc);
                actions = ConversationProposals.ActionsFor(world, npc);
            }

            var turn = await orchestrator.SendMessageAsync(world, npc, session, request.Message, intents, actions, ctx, worldGate);
            string source = turn.Fallback == LlmFallbackReason.None ? providerName : "rules";
            if (turn.Fallback != LlmFallbackReason.None)
                app.Logger.LogInformation("LLM: conversa {Session} caiu nas regras ({Reason})", session.SessionId, turn.Fallback);

            return Results.Ok(new ConversationSendResponse(
                turn.Dialogue, turn.Emotion, turn.Intent, turn.ProposedActions, source, FallbackCode(turn.Fallback), turn.Ended));
        });

        app.MapPost("/conversations/end", (ConversationEndRequest request) =>
        {
            var result = sessions.EndConversation(request.SessionId);
            return result == EndConversationResult.Ok ? Results.Ok(new ConversationEndResponse("Ok")) : Results.NotFound();
        });
    }

    /// <summary>O motivo da reserva em código curto para o cliente (nunca a mensagem da exceção).</summary>
    internal static string FallbackCode(LlmFallbackReason reason) => reason switch
    {
        LlmFallbackReason.None => "none",
        LlmFallbackReason.NoCredential => "no-credential",
        LlmFallbackReason.AuthExpired => "auth-expired",
        LlmFallbackReason.Budget => "budget",
        LlmFallbackReason.Timeout => "timeout",
        LlmFallbackReason.Invalid => "invalid",
        LlmFallbackReason.Unconscious => "unconscious",
        _ => "error",
    };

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
