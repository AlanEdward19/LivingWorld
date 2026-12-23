using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Api.Multiverse;

/// <summary>Quem atravessa com o pedido. <paramref name="PlayerId"/> assume o corpo que chega; <paramref name="ByOrder"/> (admin) não
/// precisa de meio nem rola; <paramref name="Paid"/>: o poder já foi invocado dentro do mundo, falta só a história ceder.</summary>
public sealed record Voyager(NpcId Npc, string? PlayerId = null, bool ByOrder = false, bool Paid = false);

// Parte de MultiverseService: a pessoa que atravessa (o corpo, a cápsula, a chegada) e as travessias que o próprio mundo pediu.
public sealed partial class MultiverseService
{
    /// <summary>Uma travessia em curso grava mundos: o aviso de gravação não coleta nem abre outra no meio.</summary>
    private bool _moving;

    /// <summary>Quem é o viajante do pedido de um jogador: o corpo que ele conduz agora.</summary>
    public Voyager? VoyagerOf(string playerId)
    {
        lock (_library.Gate)
            return LivingWorld.Simulation.Players.PlayerCommands.ControlledBy(_host.Current, playerId) is { } npc ? new Voyager(npc.Id, playerId) : null;
    }

    private static string? Unfit(WorldState world, Voyager voyager, out Npc? npc, out int status)
    {
        npc = world.FindNpc(voyager.Npc);
        status = npc is null ? 404 : 409;
        if (npc is null) return "npcId: pessoa desconhecida neste universo";
        if (!npc.IsAlive) return "npcId: só quem está vivo e presente atravessa";
        // trocar de universo troca o mundo de todos: como dormir acelerando, só quem joga sozinho decide por si
        return voyager is { ByOrder: false, PlayerId: { } player } && world.Npcs.Any(n => n.IsAlive && n.ControllerId is { } other && other != player)
            ? "Só dá para atravessar jogando sozinho: há outro jogador neste universo." : null;
    }

    /// <summary>Paga e rola a travessia. O erro (com status) é a recusa sem custo: sem meio, longe demais.</summary>
    private Outcome<Rolled> Try(WorldState world, Npc npc, Voyager voyager, long? toMs)
    {
        if (voyager.ByOrder) return new Rolled(new CrossingAttempt(ResolutionResult.Success, toMs, 0));
        var ctx = _library.ContextOf(world);
        if (voyager.Paid) return new Rolled(CrossingRoll.Attempt(world, ctx, npc, toMs));
        if (CrossingMeans.Of(world, npc, jump: toMs is not null) is not { } means)
            return Outcome<Rolled>.Refuse(403, "Quem atravessa precisa de um poder ou de um artefato que abra o caminho.");
        if (toMs is { } to && means.ReachMs is { } reach && world.CurrentDate.TotalMilliseconds - to > reach)
            return Outcome<Rolled>.Refuse(409, "toMs: longe demais para esse poder");
        var used = means.Use(world, ctx, npc, toMs);
        return used.IsSuccess ? new Rolled(used.Value) : Outcome<Rolled>.Refuse(409, used.Error!);
    }

    private sealed record Rolled(CrossingAttempt Attempt);

    private static string Label(ResolutionResult result) => char.ToLowerInvariant(result.ToString()[0]) + result.ToString()[1..];

    private static string? Detail(CrossingAttempt attempt) => attempt.Result switch
    {
        ResolutionResult.PartialSuccess => $"A passagem saiu torta: custou {attempt.Injury} de saúde.",
        ResolutionResult.Failure => $"A história não cedeu: custou {attempt.Injury} de saúde.",
        ResolutionResult.CriticalFailure => $"A passagem se desfez em quem a abriu: custou {attempt.Injury} de saúde.",
        _ => null,
    };

    /// <summary>Tira a pessoa do universo aberto e a põe a caminho de <paramref name="to"/>. A ordem de gravação é a que não perde nem
    /// duplica ninguém numa queda: a origem com a cápsula, o registro com ela a caminho, a origem quitada.</summary>
    private TravelerCapsule Depart(MultiverseRegistry registry, WorldState origin, Npc npc, UniverseRecord to, long arrivesAtMs)
    {
        var from = registry.ActiveId;
        var capsule = Crossing.Leave(origin, _library.ContextOf(origin), npc, to.Seed);
        _library.Save(origin);
        var home = registry.Universes.FirstOrDefault(u => u.Seed == capsule.HomeSeed)?.Id ?? from;
        registry.Open(new OpenCrossing(capsule.CrossingId, home, capsule.Home, to.Id, capsule, arrivesAtMs));
        registry.Append("crossed", [from, to.Id], npc.Name, [origin.CurrentDate.TotalMilliseconds, arrivesAtMs]);
        _store.Save(registry);
        Crossing.Settle(origin, capsule.CrossingId);
        return capsule;
    }

    /// <summary>Quem estava a caminho de <paramref name="id"/> e cuja hora já passou por lá chega. Repetir não duplica: quem já está, está.</summary>
    private static List<(string Crossing, NpcId Body)> Receive(MultiverseRegistry registry, Guid id, WorldState world, TickContext ctx)
    {
        var arrived = new List<(string, NpcId)>();
        foreach (var crossing in registry.Crossings)
        {
            if (crossing.To != id || crossing.Waiting is not { } capsule || crossing.ArrivesAtMs > world.CurrentDate.TotalMilliseconds) continue;
            arrived.Add((crossing.Id, Crossing.Here(world, capsule) ?? Crossing.Arrive(world, ctx, capsule).Id));
        }
        return arrived;
    }

    /// <summary>Troca o universo aberto, com <paramref name="voyager"/> se alguém atravessa. Quem conduz outro corpo aqui o solta pela
    /// regra da saída (o corpo segue a vida dele); a velocidade e a pausa continuam como estavam. Devolve o corpo de quem chegou.</summary>
    private NpcId? Arrive(MultiverseRegistry registry, Guid id, WorldState world, Voyager? voyager = null)
    {
        var from = registry.ActiveId;
        var origin = _host.Current;
        _moving = true;
        try
        {
            NpcId? body = null;
            bool own = false;
            var mode = PossessionMode.Common;
            string? crossing = null;
            if (voyager is not null)
            {
                if (Unfit(origin, voyager, out var npc, out _) is { } unfit) throw new InvalidOperationException(unfit);
                own = voyager.PlayerId is not null && npc!.PlayerCharacterOf == voyager.PlayerId;
                mode = npc!.ControlMode ?? PossessionMode.Common;
                crossing = Depart(registry, origin, npc, registry.Find(id)!, world.CurrentDate.TotalMilliseconds).CrossingId;
            }
            var sink = new BufferingWorldEventSink();
            var arrived = Receive(registry, id, world, new TickContext(world, world.Rng, world.Scheduler, sink));
            _players.ReleaseBodiesOnOpen();
            _library.Switch(id, world, _host, _clockFor(world), sink);
            foreach (var (done, npc) in arrived)
            {
                registry.Arrived(done);
                if (done == crossing) body = npc;
            }
            _players.ReleaseBodiesOnOpen(); // o save pode ter vindo com alguém conduzido
            if (body is { } mine && voyager!.PlayerId is { } player)
            {
                if (own) world.FindNpc(mine)!.MarkPlayerCharacter(player);
                _players.Embody(player, mine, mode);
            }
            registry.Append("entered", [from, id], "");
            _store.Save(registry);
            return body;
        }
        finally { _moving = false; }
    }

    /// <summary>O que o mundo aberto deve ao multiverso a cada gravação: quem ficou no meio de uma travessia interrompida, quem morreu
    /// longe de casa, quem chega agora e quem pediu para partir.</summary>
    private void Attend(MultiverseRegistry registry, Guid id, WorldState world)
    {
        _moving = true;
        try
        {
            bool changed = Recover(registry, world);
            foreach (var crossing in registry.Crossings.Where(c => c.To == id && c.Waiting is null).ToArray())
                if (world.Multiverse!.Travelers.LastOrDefault(t => t.CrossingId == crossing.Id) is { } link && world.FindNpc(link.Body) is null or { DeathDate: not null })
                    registry.Close(crossing.Id); // ninguém volta: a casa dele e esta linha já não se seguram por ele
            foreach (var (crossing, _) in Receive(registry, id, world, _library.ContextOf(world))) { registry.Arrived(crossing); changed = true; }
            foreach (var request in world.Multiverse!.Requests.ToArray())
            {
                world.TouchMultiverse().Answered(request);
                changed = true;
                Grant(registry, world, request);
            }
            if (changed) _library.Save(world);
        }
        finally { _moving = false; }
    }

    /// <summary>Uma cápsula que o registro não conhece é travessia que caiu no meio: a pessoa volta a si. As outras estão quitadas.</summary>
    private bool Recover(MultiverseRegistry registry, WorldState world)
    {
        bool changed = false;
        foreach (var absent in world.Multiverse!.Absent.Where(a => a.InTransit is not null).ToArray())
        {
            changed = true;
            if (registry.Crossings.Any(c => c.Id == absent.CrossingId)) Crossing.Settle(world, absent.CrossingId);
            else Crossing.Undo(world, _library.ContextOf(world), absent);
        }
        return changed;
    }

    /// <summary>Leva adiante a travessia que um poder abriu dentro do mundo. O jogador vai junto do corpo que conduz (fora desta
    /// gravação); os outros partem sozinhos, e chegam quando a história do destino for vivida até ali.</summary>
    private void Grant(MultiverseRegistry registry, WorldState world, CrossingRequest request)
    {
        if (world.FindNpc(request.Npc) is not { IsAlive: true } npc) return;
        if (npc.ControllerId is { } player)
        {
            var voyager = new Voyager(npc.Id, player, Paid: true);
            var target = request.ToMs is null ? Nearest(registry, world, npc) : null;
            if (request.ToMs is null && target is null) return;
            Following = Task.Run(() => { if (request.ToMs is { } back) Jump(back, true, null, request.Source, voyager); else Enter(target!.Id, voyager); });
            return;
        }
        if (request.ToMs is null)
        {
            if (Nearest(registry, world, npc) is not { } target) return; // não há para onde: o poder se perdeu no vazio
            if (CrossingRoll.Attempt(world, _library.ContextOf(world), npc, null).Opened) Depart(registry, world, npc, target, registry.NowMs(target));
            return;
        }
        var attempt = CrossingRoll.Attempt(world, _library.ContextOf(world), npc, request.ToMs);
        if (!attempt.Opened) return;
        var opened = OpenBranch(registry, world, attempt.ToMs!.Value, null, request.Source);
        if (opened.Ok) Depart(registry, world, npc, registry.Find(opened.Value!.Id)!, opened.Value.AtMs);
    }

    /// <summary>A travessia do jogador pedida por poder dentro do mundo (os testes esperam por ela).</summary>
    public Task Following { get; private set; } = Task.CompletedTask;

    /// <summary>Para onde vai quem só abre a porta: para casa, se está longe dela; senão o universo mais próximo (empate por id).</summary>
    private UniverseRecord? Nearest(MultiverseRegistry registry, WorldState world, Npc npc)
    {
        if (world.Multiverse!.LinkOf(npc.Id) is { } link && registry.Universes.FirstOrDefault(u => u.Seed == link.HomeSeed) is { } home) return home;
        double[] here = registry.PositionOf(registry.Find(registry.ActiveId)!);
        return registry.Universes.Where(u => u.Id != registry.ActiveId)
            .OrderBy(u => registry.PositionOf(u).Zip(here, (a, b) => (a - b) * (a - b)).Sum()).ThenBy(u => u.Id).FirstOrDefault();
    }
}
