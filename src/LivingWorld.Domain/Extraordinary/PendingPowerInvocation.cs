using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>Seleção volátil de poder no momento da decisão —
/// setada quando <see cref="ActionType.UsePower"/> vence utility; consumida na execução.
/// Nunca canônica nem parte do NPC salvo; o snapshot do mundo a leva à parte (#771).</summary>
public sealed record PendingPowerInvocation(
    string PowerId,
    string MechanicToken,
    NpcId? SuggestedTarget);
