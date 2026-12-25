using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Opportunity;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>O que uma travessia cobrou de quem a abriu: os custos do poder, já na medida cobrada, e o objeto que se gastou.</summary>
public sealed record CrossingPrice(IReadOnlyList<string> Costs, ResourceType? Artifact = null);

/// <summary>Com o que alguém atravessa por conta própria: um poder manifestado ou um objeto que leva consigo.</summary>
/// <param name="PowerId">O poder; nulo = o artefato.</param>
/// <param name="Artifact">O objeto, quando não há poder.</param>
/// <param name="ReachMs">Até quando para trás o meio alcança (nulo = sem limite, ou travessia para outro universo).</param>
public sealed record CrossingMeans(string? PowerId, TravelArtifact? Artifact, long? ReachMs)
{
    /// <summary>O meio de <paramref name="npc"/>, ou nulo sem nenhum. O poder vem antes do objeto (não se gasta); entre poderes, o de
    /// maior alcance.</summary>
    public static CrossingMeans? Of(WorldState world, Npc npc, bool jump)
    {
        if (world.Multiverse is not { } state) return null;
        CrossingMeans? best = null;
        foreach (var opportunity in PowerOpportunityProvider.ApplicableTo(world, npc, world.CurrentDate.TotalHours))
        {
            if (jump && MultiverseMechanic.Jump.TryParse(opportunity.MechanicToken, out int days))
            {
                long reach = days * (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;
                if (best is null || reach > best.ReachMs) best = new CrossingMeans(opportunity.PowerId, null, reach);
            }
            else if (!jump && MultiverseMechanic.Cross.Accepts(opportunity.MechanicToken)) best ??= new CrossingMeans(opportunity.PowerId, null, null);
        }
        if (best is not null || Hands.Of(world, npc) is not { Quantity: > 0 } held) return best;
        return state.Rules.Artifacts.FirstOrDefault(a => a.ResourceId == held.ResourceId && (jump ? a.Jump : a.Cross)) is { } artifact
            ? new CrossingMeans(null, artifact, null) : null;
    }

    /// <summary>Usa o meio e rola contra a inércia. O poder passa pelo motor de poderes (custo, confiabilidade, modo de falha) e, se
    /// falha ali, a travessia nem começa. O objeto que se gasta se gasta em qualquer resultado; a falha crítica o destrói sempre. <paramref name="paid"/> é o que se devolve
    /// (<see cref="CrossingRoll.CallOff"/>) se o hospedeiro não puder levá-lo.</summary>
    public Result<CrossingAttempt> Use(WorldState world, TickContext ctx, Npc npc, long? toMs, out CrossingPrice paid)
    {
        paid = new CrossingPrice([]);
        if (PowerId is { } power)
        {
            var invoked = ExtraordinaryInvocationEngine.InvokeAuthored(world, ctx, npc.Id, power, npc.Id);
            if (invoked.Error?.StartsWith("resolution:", StringComparison.Ordinal) == true)
                return Result<CrossingAttempt>.Ok(Unopened(invoked.Error));
            if (!invoked.IsSuccess) return Result<CrossingAttempt>.Fail(invoked.Error!);
            var state = world.TouchMultiverse();
            foreach (var request in state.Requests.Where(r => r.Npc == npc.Id).ToArray()) // o destino é o deste pedido
            {
                paid = new CrossingPrice(request.Costs ?? []);
                state.Answered(request);
            }
            if (!npc.IsAlive) return Result<CrossingAttempt>.Fail(Killed); // #1158
        }
        var attempt = CrossingRoll.Attempt(world, ctx, npc, toMs);
        if (Artifact is { } artifact && Spend(world, npc, artifact, attempt.Result) is { } spent) paid = new CrossingPrice([], spent);
        return Result<CrossingAttempt>.Ok(attempt);
    }

    private const string Killed = "npcId: o preço do poder matou quem ia atravessar";

    /// <summary>A passagem deste meio (#1166); nulo = atravessa na hora.</summary>
    public PassageRules? PassageIn(WorldState world) => world.Multiverse?.Rules.PassageOf(PowerId, Artifact?.ResourceId);

    /// <summary>Começa a travessia em etapas com destino escolhido. O poder passa pelo motor de poderes; se falha ali, devolve o resultado e nada começa.
    /// Nulo dentro do sucesso: começou.</summary>
    public Result<CrossingAttempt?> Begin(WorldState world, TickContext ctx, Npc npc, long? toMs, ulong? toSeed, string? lineName)
    {
        if (PowerId is not { } power)
        {
            var (passage, source) = (PassageIn(world)!, $"object:{Artifact!.ResourceId}");
            if (Passages.Refusal(world, ctx, npc, passage, source, []) is { } refused) return Result<CrossingAttempt?>.Fail(refused);
            Passages.Begin(world, ctx, npc, passage, source, toMs, Artifact.ResourceId, toSeed, lineName);
            return Result<CrossingAttempt?>.Ok(null);
        }
        var invoked = ExtraordinaryInvocationEngine.InvokeAuthored(world, ctx, npc.Id, power, npc.Id);
        if (invoked.Error?.StartsWith("resolution:", StringComparison.Ordinal) == true) return Result<CrossingAttempt?>.Ok(Unopened(invoked.Error));
        if (!invoked.IsSuccess) return Result<CrossingAttempt?>.Fail(invoked.Error!);
        if (!npc.IsAlive) return Result<CrossingAttempt?>.Fail(Killed);
        if (world.Multiverse!.OngoingOf(npc.Id) is { } begun) world.TouchMultiverse().Put(begun with { ToMs = toMs, ToSeed = toSeed, LineName = lineName });
        return Result<CrossingAttempt?>.Ok(null);
    }

    private static CrossingAttempt Unopened(string error) => new(error.EndsWith(nameof(ResolutionResult.CriticalFailure), StringComparison.Ordinal)
        ? ResolutionResult.CriticalFailure : ResolutionResult.Failure, null, 0);

    /// <summary>Gasta o objeto que se gasta (a falha crítica o destrói sempre); nulo = ele ficou.</summary>
    internal static ResourceType? Spend(WorldState world, Npc npc, TravelArtifact artifact, ResolutionResult result)
    {
        if (!artifact.Consumed && result != ResolutionResult.CriticalFailure) return null;
        byte owner = Hands.OwnerOf(world, npc);
        var (resource, quantity) = Hands.Take(world, npc);
        if (owner != Hands.Work) world.RecordResourceConsumed(new ResourceType(resource), 1);
        if (quantity > 1) Hands.PickUp(world, npc, new ResourceType(resource), quantity - 1, quantity, owner);
        return new ResourceType(resource);
    }

    /// <summary>Ele ainda tem com que manter a passagem aberta?</summary>
    internal static bool Still(WorldState world, Npc npc, OngoingCrossing crossing) =>
        crossing.Artifact is { } thing ? Hands.Of(world, npc) is { Quantity: > 0 } held && held.ResourceId == thing
            : world.CarrierOf(npc.Id) is { IsManifested: true } carrier && Extraordinary.Realtime.PowerEffects.Has(world, carrier, crossing.Source);
}
