using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

/// <summary>#707: o texto livre da conversa também chama pelo nome.</summary>
public sealed partial class PlayerCommandGateway
{
    /// <summary>Se <paramref name="text"/> chama <paramref name="npcId"/> por um nome que quem possui ainda não sabia, faz o mesmo comando da fala
    /// escolhida na conversa (vai ao registro, então o replay repete) e devolve a frase do motor sobre o que houve; senão nulo.</summary>
    public string? CallInText(string playerId, long npcId, string text)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            if (PlayerCommands.ControlledBy(world, playerId) is not { } body || world.FindNpc(new NpcId(npcId)) is not { } other
                || SpokenName.Of(world, body, other, text) is not { } named) return null;
            var reply = Execute(playerId, new PlayerCommandRequest(PlayerCommandKind.Interact, Interaction: DialogueOffers.Kind, TargetId: npcId,
                Verb: PossessorLore.NameVerb + named.Id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            return (reply.Body as InteractedView)?.Note;
        }
    }
}
