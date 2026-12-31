using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

/// <summary>#207: entrar na mente da pessoa possuída. Lê o mundo sob a trava; a conversa e o pensamento ficam no <see cref="MindHub"/>, fora do
/// mundo e do registro (o hash é o mesmo com e sem conversa).</summary>
public sealed partial class PlayerCommandGateway
{
    /// <summary>O maior texto que quem possui manda de uma vez.</summary>
    public const int MindTextLimit = 500;

    public MindHub Mind { get; } = new();

    /// <summary>#783: o fantasma que o corpo conduzido vê ou ouve.</summary>
    public GhostHub Ghosts { get; } = new();

    /// <summary>Entra (ou sai, com <paramref name="inside"/> falso) na mente de <paramref name="npcId"/>, ou da pessoa que o jogador possui. 403 se
    /// quem a possui é outro; 404 sem posse.</summary>
    public PlayerReply EnterMind(string playerId, long? npcId, bool inside)
    {
        lock (library.Gate)
        {
            var (npc, refused) = MindOf(playerId, npcId);
            if (refused is not null) return refused;
            var world = host.Current;
            var mind = MindState.Of(world, npc!)!;
            var lines = Mind.Enter(playerId, mind, inside);
            return new(StatusCodes.Status200OK, new
            {
                npcId = mind.NpcId,
                name = mind.Name,
                emotion = mind.Emotion,
                facts = mind.Facts.Select(f => f.Text).ToList(),
                lines,
            }, null);
        }
    }

    /// <summary>Uma fala de quem possui para a pessoa presa. Aceita, a resposta vem depois pelo canal.</summary>
    public PlayerReply SayToMind(string playerId, long? npcId, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new(StatusCodes.Status400BadRequest, null, "text: vazio");
        if (text.Length > MindTextLimit) return new(StatusCodes.Status400BadRequest, null, $"text: até {MindTextLimit} letras");
        MindSnapshot mind;
        lock (library.Gate)
        {
            var (npc, refused) = MindOf(playerId, npcId);
            if (refused is not null) return refused;
            mind = MindState.Of(host.Current, npc!)!;
        }
        return Mind.Say(playerId, mind, text.Trim(), () => Holds(playerId, mind.NpcId))
            ? new(StatusCodes.Status200OK, new { npcId = mind.NpcId, accepted = true }, null)
            : new(StatusCodes.Status409Conflict, null, $"{PlayerCommands.Conflict} {mind.Name} ainda responde");
    }

    /// <summary>#1442: quem joga com o próprio personagem não passa a outro corpo nem entra na mente dele; nulo para quem possui alguém. Fica
    /// aqui, e não no motor, para o registro de comandos de um mundo já jogado dar no mesmo mundo.</summary>
    private static PlayerReply? OwnBody(WorldState world, string playerId) =>
        PlayerCommands.ControlledBy(world, playerId) is { } body && BodyCare.IsOwn(body)
            ? new(StatusCodes.Status409Conflict, null, $"{PlayerCommands.Conflict} só vale ao possuir outra pessoa; {body.Name} é o seu personagem") : null;

    private (Npc? Npc, PlayerReply? Refused) MindOf(string playerId, long? npcId)
    {
        var world = host.Current;
        if (OwnBody(world, playerId) is { } own) return (null, own);
        Mind.InWorld(library.CurrentId);
        if (npcId is not { } id)
            return MindState.HeldBy(world, playerId) is { } held ? (held, null) : (null, new(StatusCodes.Status404NotFound, null, $"{PlayerCommands.NotFound} sem posse plena"));
        if (world.FindNpc(new NpcId(id)) is not { } npc) return (null, new(StatusCodes.Status404NotFound, null, $"{PlayerCommands.NotFound} pessoa desconhecida"));
        return MindState.Reads(world, playerId, npc) ? (npc, null) : (null, new(StatusCodes.Status403Forbidden, null, "só quem possui a pessoa entra na mente dela"));
    }

    private bool Holds(string playerId, long npcId)
    {
        lock (library.Gate) return host.Current.FindNpc(new NpcId(npcId)) is { } npc && MindState.Reads(host.Current, playerId, npc);
    }

    /// <summary>A mente presa antes de uma ordem ao corpo; nula se o comando não é ordem (andar é contínuo), se não há posse plena ou se
    /// o corpo é o personagem do jogador: não há outra pessoa presa ali.</summary>
    private (Npc Npc, CaptiveMind Captive, ActionType? Urgent)? BeforeOrder(WorldState world, string playerId, PlayerCommandKind kind) =>
        kind is PlayerCommandKind.Act or PlayerCommandKind.Strike or PlayerCommandKind.Interact or PlayerCommandKind.Go or PlayerCommandKind.Sleep
        && PlayerCommands.ControlledBy(world, playerId) is { Captive: { } captive } npc && !BodyCare.IsOwn(npc) ? (npc, captive, MindState.Urgent(world, npc)) : null;

    /// <summary>A ordem foi cumprida: a pessoa pensa sobre ela. Nunca muda o mundo nem a resposta do comando.</summary>
    private void AfterOrder(WorldState world, string playerId, PlayerCommandRequest command, (Npc Npc, CaptiveMind Captive, ActionType? Urgent) before)
    {
        Mind.InWorld(library.CurrentId);
        if (!MindState.Reads(world, playerId, before.Npc)) return;
        if (command is { Kind: PlayerCommandKind.Act, Action: null }) return; // devolver a escolha ao motor não é ordem
        ActionType? action = command.Kind switch
        {
            PlayerCommandKind.Act => command.Action,
            PlayerCommandKind.Sleep => ActionType.Sleep,
            PlayerCommandKind.Interact => PlayerBody.ForInteraction(command.Interaction ?? "", command.Verb ?? ""),
            _ => null,
        };
        var order = MindState.Judge(world, before.Npc, before.Captive, action, before.Urgent);
        if (MindState.Of(world, before.Npc, order) is not { } mind) return;
        Mind.Think(playerId, mind, OrderText(world, players.Log.Last, before.Npc), () => Holds(playerId, mind.NpcId));
    }

    /// <summary>O que o corpo fez, com as mesmas palavras do diário e sem o nome que o possuidor ainda não sabe (#209).</summary>
    private static string OrderText(WorldState world, PlayerCommandRecord? order, Npc body)
    {
        if (order is null) return "";
        if (order.Kind == PlayerCommandKind.Go)
            return order.TargetId is { } toward && world.FindNpc(new NpcId(toward)) is { } met ? $"Foi até {PossessorLore.NameFor(world, body, met)}" : "Pôs-se a caminho";
        var entry = new DiaryEntry(order.AtMs, "own", order.Kind.ToString(), 0, false, true,
            Verb: order.Action?.ToString() ?? order.Verb ?? order.Interaction, TargetId: order.TargetId, Interaction: order.Interaction);
        var other = order.TargetId is { } id && order.Interaction is (null or "person" or DialogueOffers.Kind) ? world.FindNpc(new NpcId(id)) : null;
        return DiaryText(entry, other is null ? "" : PossessorLore.NameFor(world, body, other), UseName(world, entry.Verb), other?.Sex, body.Sex);
    }
}
