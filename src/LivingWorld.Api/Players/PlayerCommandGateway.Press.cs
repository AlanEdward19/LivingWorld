using LivingWorld.Simulation.Press;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

/// <summary>#1566: o jornal lido do motor. Só leitura; ler uma edição, cobrir uma pauta e responder passam por <c>interact {kind:"press"}</c>.</summary>
public sealed partial class PlayerCommandGateway
{
    public PlayerReply PressState(string playerId)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            if (PlayerCommands.ControlledBy(world, playerId) is not { } npc) return NoBody(playerId);
            return PressViews.Of(world, npc) is { } view
                ? new PlayerReply(StatusCodes.Status200OK, view, null)
                : new PlayerReply(StatusCodes.Status404NotFound, null, $"{PlayerCommands.NotFound} sem jornal neste mundo");
        }
    }
}
