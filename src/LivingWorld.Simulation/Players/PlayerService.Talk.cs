using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Llm;

namespace LivingWorld.Simulation.Players;

/// <summary>#1000: o que uma resposta de conversa deixa no mundo (a lembrança e a relação de quem falou) entra no registro como todo comando: a
/// resposta já validada vai escrita nele, então o replay a repete sem perguntar de novo a quem a escreveu.</summary>
public sealed partial class PlayerService
{
    private static readonly ConversationEffectsApplier TalkEffects = new();

    /// <summary><paramref name="tick"/> é a hora em que o jogador falou; a resposta pode chegar depois.</summary>
    public Result<Unit> Talk(WorldState world, string playerId, NpcId npcId, string intent, string reply, long tick)
    {
        if (world.FindNpc(npcId) is not { IsAlive: true } npc) return Result<Unit>.Fail($"{PlayerCommands.NotFound} NPC ausente ou morto");
        TalkEffects.Apply(world, npc, tick, new ValidatedLlmTurn(reply, "neutral", intent, [], []));
        Record(world, playerId, PlayerCommandKind.Talk, null, new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Talk, TargetId: npcId.Value, Verb: intent, Text: reply, Ticks: tick));
        return Result<Unit>.Ok(Unit.Value);
    }
}
