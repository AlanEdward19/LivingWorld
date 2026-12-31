using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

public sealed partial class PlayerCommandGateway
{
    /// <summary>#1435: os capítulos da vida de quem o jogador conduz (<see cref="PlayerGoals.CampaignOf"/>), com o passo no mesmo formato das metas. Só lê, sob a trava.</summary>
    public PlayerReply Campaign(string playerId)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            if (PlayerCommands.ControlledBy(world, playerId) is not { } npc) return NoBody(playerId);
            var view = PlayerGoals.CampaignOf(world, npc, players.Log);
            return new PlayerReply(StatusCodes.Status200OK, new { playerId, npcId = npc.Id.Value, at = view?.At ?? 0, chapters = view?.Chapters ?? [] }, null);
        }
    }
}
