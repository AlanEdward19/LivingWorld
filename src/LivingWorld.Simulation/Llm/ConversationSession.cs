using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Llm;

/// <summary>Sessão de conversa jogador↔NPC — nunca canônica: vive só em
/// memória do <see cref="ConversationSessionStore"/>, fora do snapshot/hash do mundo (mesma
/// lógica de "conversa não é fato do mundo" do design). <see cref="SessionId"/> é <c>long</c>
/// monotônico do próprio store — nunca <c>Guid.NewGuid()</c> (banido em Domain/Simulation,
/// rules/simulation-determinism.md), mesmo molde de <see cref="ScheduledEvent.Id"/>. #1450: <see cref="Player"/> é quem fala com um corpo
/// (nulo: o observador, que não tem de onde se afastar); se os dois ainda conversam quem diz é o mundo.</summary>
public sealed record ConversationSession(long SessionId, NpcId NpcId, long OpenedAtTick, long LastTurnTick, bool IsActive, string? Player = null)
{
    internal ConversationSession WithTurn(long turnTick) => this with { LastTurnTick = turnTick };

    internal ConversationSession Ended() => this with { IsActive = false };
}
