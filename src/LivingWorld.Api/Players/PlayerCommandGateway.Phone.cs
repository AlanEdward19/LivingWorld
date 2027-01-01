using LivingWorld.Simulation.Phones;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

/// <summary>#1366: o celular lido do motor. Só leitura; mandar, pagar, procurar e alugar passam por <c>interact {kind:"phone"}</c>.</summary>
public sealed partial class PlayerCommandGateway
{
    public PlayerReply PhoneState(string playerId)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            if (PlayerCommands.ControlledBy(world, playerId) is not { } npc) return NoBody(playerId);
            return PhoneViews.Of(world, npc) is { } view
                ? new PlayerReply(StatusCodes.Status200OK, view, null)
                : new PlayerReply(StatusCodes.Status404NotFound, null, $"{PlayerCommands.NotFound} sem celular neste mundo ou nesta idade");
        }
    }
}
