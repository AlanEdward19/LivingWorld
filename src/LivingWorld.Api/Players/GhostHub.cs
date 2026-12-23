using System.Collections.Concurrent;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Afterlife;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

/// <summary>#783: o que o corpo conduzido percebe de um fantasma, como vai ao cliente. <c>How</c>: <c>saw</c> (com quem é, onde está e a figura
/// dele), <c>heard</c> (só o aviso: quem só ouve não sabe quem nem onde) ou <c>gone</c> (a aparição acabou, ou o corpo saiu de lá).
/// <c>Body</c> é o corpo que o percebeu: ao trocar de corpo, o cliente sabe de qual dos dois é.</summary>
public sealed record GhostMessage(string How, string? Text = null, long? NpcId = null, int? X = null, int? Y = null, int? Floor = null,
    NpcObservable? Observable = null, Appearance? Appearance = null, long? Body = null);

/// <summary>#783: leva a aparição a quem a percebe, só pelo canal persistente do jogador; a projeção do escopo não a tem. Sem assombração no
/// mundo nada é lido. Só lê; nada entra no mundo nem no registro.</summary>
public sealed class GhostHub
{
    private sealed class Channel(Action<GhostMessage> push)
    {
        public Action<GhostMessage> Push { get; } = push;
        public GhostSight? Now;
        public long Body = -1;
    }

    private readonly ConcurrentDictionary<Guid, (string Player, Channel Channel)> _channels = new();

    /// <summary>O canal passa a receber o que o corpo do jogador percebe, até o retorno ser descartado. Um canal novo recebe a aparição em curso.</summary>
    public IDisposable Listen(string playerId, Action<GhostMessage> push)
    {
        var id = Guid.NewGuid();
        _channels[id] = (playerId, new Channel(push));
        return new Subscription(() => _channels.TryRemove(id, out _));
    }

    private sealed class Subscription(Action end) : IDisposable { public void Dispose() => end(); }

    /// <summary>Diz a cada canal o que mudou para o corpo dele. Quem chama já tem a trava do mundo.</summary>
    public void Tell(WorldState world, PresentationNameResolver? names)
    {
        if (_channels.IsEmpty) return;
        bool haunted = world.Afterlife is { Hauntings.Count: > 0 };
        foreach (var (player, channel) in _channels.Values)
        {
            if (!haunted && channel.Now is null) continue;
            var body = haunted ? PlayerCommands.ControlledBy(world, player) : null;
            bool same = channel.Body == (body?.Id.Value ?? -1); // outro corpo percebe outra coisa, e pode saber outro nome
            var now = body is null ? null : GhostSights.Of(world, body, same ? channel.Now : null);
            channel.Body = body?.Id.Value ?? -1;
            if (now == channel.Now && (same || now is null)) continue;
            channel.Now = now;
            channel.Push(now is null ? new GhostMessage("gone") : Of(world, names?.For(world.PeriodId), body!, now));
        }
    }

    private static GhostMessage Of(WorldState world, PresentationNames? names, Npc body, GhostSight sight)
    {
        if (sight.Ghost is not { } ghost) return new GhostMessage("heard", "Passos e uma voz, e não há ninguém ali.", Body: body.Id.Value);
        // quem o corpo nunca conheceu não tem nome; #209: e quem possui ainda pode não saber o de quem ele conhece
        string name = PossessorLore.Acquainted(world, body, ghost) ? PossessorLore.NameFor(world, body, ghost) : "";
        return new GhostMessage("saw", name.Length > 0 ? $"Um fantasma: {name}." : "Um fantasma. Você não sabe quem é.", ghost.Id.Value, sight.Cell!.Value.X, sight.Cell.Value.Y, sight.Floor,
            ObservableProjector.Npc(new ObservableContext(world, names), ghost) with { Name = name }, ghost.Appearance, body.Id.Value);
    }
}
