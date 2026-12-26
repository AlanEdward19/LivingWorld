using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Opportunity;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse.Incursions;

/// <summary>O que uma pessoa pode fazer com a fronteira, conduzida ou não: rasgar (poder ou artefato) e fechar (poder ou remédio). O
/// resultado é sempre um <see cref="IncursionDeed"/>: quem decide a colisão é o registro.</summary>
public static class IncursionActs
{
    public static IncursionRules? RulesOf(WorldState world) => world.Multiverse is not { } state ? null : state.Rules.Incursions ?? (state.Incursions is null ? null : IncursionRules.Default);

    /// <summary>A incursão em curso neste mundo (há no máximo uma).</summary>
    public static WorldIncursion? Ongoing(WorldState world)
    {
        if (world.Multiverse?.Incursions is { } all)
            foreach (var incursion in all)
                if (!incursion.Over) return incursion;
        return null;
    }

    internal static IncursionCause? BeingCause(IncursionRules rules, string powerId) =>
        rules.Causes.FirstOrDefault(c => c.Kind == IncursionCauseKind.Being && c.PowerId == powerId) ?? rules.Causes.FirstOrDefault(c => c.Kind == IncursionCauseKind.Being && c.PowerId is null);

    internal static void Record(WorldState world, IncursionDeedKind kind, double amount, string? cause = null, string? incursion = null, NpcId? npc = null, ulong? also = null) =>
        world.TouchMultiverse().Deed(new IncursionDeed(kind, amount, world.CurrentDate.TotalMilliseconds, cause, incursion, npc, also));

    /// <summary>O poder manifestado de <paramref name="npc"/> com o efeito pedido, e o tamanho dele em centésimos.</summary>
    private static string? PowerFor(WorldState world, Npc npc, ExtraordinaryPrimitive<int> effect)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is null) return null;
        foreach (var opportunity in PowerOpportunityProvider.ApplicableTo(world, npc, world.CurrentDate.TotalHours))
            if (effect.Accepts(opportunity.MechanicToken)) return opportunity.PowerId;
        return null;
    }

    internal static bool CanTear(WorldState world, Npc npc) => RulesOf(world) is { } rules && (PowerFor(world, npc, MultiverseMechanic.Tear) is not null || Artifact(world, rules, npc) is not null);

    private static IncursionCause? Artifact(WorldState world, IncursionRules rules, Npc npc) => Hands.Of(world, npc) is { Quantity: > 0 } held
        ? rules.Causes.FirstOrDefault(c => c.Kind == IncursionCauseKind.Artifact && c.Force > 0 && c.ResourceId == held.ResourceId) : null;

    /// <summary>Rasga a fronteira com o que <paramref name="npc"/> tem. O poder cobra o que cobra; o artefato continua na mão: enquanto existir, sustenta a fenda.</summary>
    public static Result<bool> Tear(WorldState world, TickContext ctx, Npc npc)
    {
        if (RulesOf(world) is not { } rules) return Result<bool>.Fail("Multiverse.Incursions: este mundo não liga o bloco no cenário");
        if (Ongoing(world) is not null) return Result<bool>.Fail("Este universo já está em rota de colisão.");
        if (PowerFor(world, npc, MultiverseMechanic.Tear) is { } power) return Invoke(world, ctx, npc, power);
        if (Artifact(world, rules, npc) is not { } cause) return Result<bool>.Fail("Rasgar a fronteira pede um poder ou um artefato que a rasgue.");
        Record(world, IncursionDeedKind.Tear, cause.Force, cause.Id, npc: npc.Id);
        return Result<bool>.Ok(true);
    }

    internal static bool CanMend(WorldState world, IncursionRules rules, Npc npc) => Remedy(world, rules, npc) is not null || PowerFor(world, npc, MultiverseMechanic.Mend) is not null;

    private static IncursionRemedy? Remedy(WorldState world, IncursionRules rules, Npc npc) => Hands.Of(world, npc) is { Quantity: > 0 } held ? rules.Relief.Remedies.FirstOrDefault(r => r.ResourceId == held.ResourceId) : null;

    /// <summary>O que <paramref name="npc"/> leva nas mãos faz algo à fronteira agora? Rasga quando nada vem vindo; fecha a fenda que há.</summary>
    internal static (int ResourceId, string Verb)? InHand(WorldState world, Npc npc)
    {
        if (RulesOf(world) is not { } rules) return null;
        if (Ongoing(world) is null) return Artifact(world, rules, npc) is { ResourceId: { } tool } ? (tool, TearVerb) : null;
        return Remedy(world, rules, npc) is { } remedy ? (remedy.ResourceId, MendVerb) : null;
    }

    internal const string TearVerb = "tear";
    internal const string MendVerb = "mend";

    /// <summary>Tira força da incursão em curso: o poder pelo motor de poderes; o remédio, gastando uma unidade.</summary>
    public static Result<bool> Mend(WorldState world, TickContext ctx, Npc npc)
    {
        if (RulesOf(world) is not { } rules || Ongoing(world) is not { } incursion) return Result<bool>.Fail("Não há fenda a fechar neste universo.");
        if (PowerFor(world, npc, MultiverseMechanic.Mend) is { } power) return Invoke(world, ctx, npc, power);
        if (Remedy(world, rules, npc) is not { } remedy) return Result<bool>.Fail("Fechar a fenda pede um poder ou um remédio que a feche.");
        byte owner = Hands.OwnerOf(world, npc);
        var (resource, quantity) = Hands.Take(world, npc);
        if (owner != Hands.Work) world.RecordResourceConsumed(new ResourceType(resource), 1); // o material de obra já saiu da conta ao ser pego
        if (quantity > 1) Hands.PickUp(world, npc, new ResourceType(resource), quantity - 1, quantity, owner);
        Record(world, IncursionDeedKind.Mend, remedy.Power, incursion: incursion.Id, npc: npc.Id);
        return Result<bool>.Ok(true);
    }

    private static Result<bool> Invoke(WorldState world, TickContext ctx, Npc npc, string power)
    {
        var invoked = ExtraordinaryInvocationEngine.InvokeAuthored(world, ctx, npc.Id, power, npc.Id);
        if (invoked.IsSuccess) return Result<bool>.Ok(true);
        return invoked.Error?.StartsWith("resolution:", StringComparison.Ordinal) == true ? Result<bool>.Ok(false) : Result<bool>.Fail(invoked.Error!);
    }

    /// <summary>A causa que <paramref name="incursion"/> tem aqui ainda existe? Um ser vive e tem o poder; o artefato está na mão de alguém; a máquina está
    /// de pé. Quem está em outro universo continua existindo.</summary>
    internal static bool CauseStands(WorldState world, IncursionRules rules, WorldIncursion incursion)
    {
        if (rules.CauseOf(incursion.CauseId) is not { } cause) return true;
        switch (cause.Kind)
        {
            case IncursionCauseKind.Being:
                if (incursion.CauseNpc is not { } id || world.FindNpc(id) is not { DeathDate: null } being) return false;
                return being.IsAway || PowerFor(world, being, MultiverseMechanic.Tear) is not null;
            case IncursionCauseKind.Artifact:
                if (incursion.CauseNpc is { } owner && world.FindNpc(owner) is { IsAway: true }) return true;
                foreach (var npc in world.AliveNpcIndex.Alive)
                    if (Hands.Of(world, npc) is { Quantity: > 0 } held && held.ResourceId == cause.ResourceId) return true;
                return false;
            case IncursionCauseKind.Machine:
                return Machines(world, cause) > 0;
            default:
                return true;
        }
    }

    internal static int Machines(WorldState world, IncursionCause cause)
    {
        int standing = 0;
        foreach (var building in world.Buildings)
            if (building.BuildingTypeId == cause.BuildingTypeId && building.UnderWork is null && building.CompletedAtTick <= world.CurrentDate.TotalHours) standing++;
        return standing;
    }
}
