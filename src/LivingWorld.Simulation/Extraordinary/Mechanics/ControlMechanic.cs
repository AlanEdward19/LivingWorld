using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>
/// Possessão contínua e troca de corpo. Decisões do possuído delegam ao portador/regras
/// declaradas; o log causal atribui ações ao possuído. Identidade mutada via
/// <see cref="WorldEventKind.IdentityChanged"/>.
/// Resistência à possessão modula por
/// <see cref="Npc.Vitality"/> — atributo genético já causal (mortalidade/concepção), sem
/// campo novo.
/// </summary>
public sealed class ControlMechanic : ExtraordinaryMechanic
{
    /// <summary>Atributo de hospedeiro usado por <see cref="TryResist"/>.</summary>
    public const string PossessionResistanceAttribute = nameof(Npc.Vitality);

    public const string PossessToken = "control.possess";
    public const string PossessPrefix = "control.possess:";
    public const string BodySwapToken = "control.body-swap";

    public override string Prefix => "control.";
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;

    /// <summary>Parser único de <c>control.possess[:&lt;ActionType&gt;...]</c>.</summary>
    public static readonly ExtraordinaryPrimitive<IReadOnlyList<ActionType>> Possess = new(
        "control.possess", "control.possess[:<ActionType>...]", false, "target",
        PrimitiveSyntax.From<IReadOnlyList<ActionType>>(ParsePossess, NotSupported));

    public static readonly ExtraordinaryPrimitive<bool> BodySwap = new(
        "control.body-swap", "control.body-swap", false, "target", PrimitiveSyntax.Flag(BodySwapToken));

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [BodySwap, Possess];

    private static string NotSupported(string token) => $"Effects: alvo não suportado '{token}'";

    public override Result<PreparedMutation?> PrepareEffect(
        ExtraordinaryMechanicContext ctx, string declaration)
    {
        if (BodySwap.Accepts(declaration))
            return PrepareBodySwap(ctx, declaration);
        if (declaration == PossessToken || declaration.StartsWith(PossessPrefix, StringComparison.Ordinal))
            return PreparePossess(ctx, declaration);
        return Result<PreparedMutation?>.Fail($"Effects: alvo não suportado '{declaration}'");
    }

    internal static bool IsPossessed(WorldState world, Npc npc)
    {
        if (!world.Extraordinary.Enabled) return false;
        var possessed = world.CarrierOf(npc.Id);
        if (possessed?.PossessedBy is not { } ownerId) return false;
        var owner = world.CarrierOf(ownerId);
        return owner is { IsManifested: true };
    }

    /// <summary>AD-197g: o descritor do poder de possessão de quem possui <paramref name="npc"/>, ou nulo se ninguém o possui por
    /// poder. A força do controle na disputa de vontade sai dele (<c>PossessionContest.PowerControl</c>).</summary>
    internal static PowerDescriptor? PossessingPower(WorldState world, Npc npc)
    {
        if (!IsPossessed(world, npc)) return null;
        var owner = world.CarrierOf(world.CarrierOf(npc.Id)!.PossessedBy!.Value)!;
        foreach (string powerId in owner.PowerIds)
            if (world.Extraordinary.Descriptors.FirstOrDefault(p => p.Id == powerId) is { } descriptor
                && descriptor.Effects.Any(e => e == PossessToken || e.StartsWith(PossessPrefix, StringComparison.Ordinal)))
                return descriptor;
        return null;
    }

    internal static bool TryDelegatedAction(
        WorldState world, Npc npc, bool justCompleted, out ActionType action)
    {
        action = default;
        if (!IsPossessed(world, npc)) return false;
        var possessed = world.ExtraordinaryCarriers.First(item => item.CarrierId == npc.Id);
        var ownerId = possessed.PossessedBy!.Value;
        var ownerState = world.ExtraordinaryCarriers.First(item => item.CarrierId == ownerId);
        if (!TrySequence(world, ownerState, out var sequence))
            return false;
        if (sequence.Count == 0)
        {
            action = world.FindNpc(ownerId)?.CurrentAction ?? ActionType.Idle;
            return true;
        }

        int index = 0;
        if (npc.CurrentAction is { } current)
        {
            for (int i = 0; i < sequence.Count; i++)
            {
                if (sequence[i] == current)
                {
                    index = i;
                    break;
                }
            }
        }

        if (justCompleted)
            index = (index + 1) % sequence.Count;
        action = sequence[index];
        return true;
    }

    internal static void RevertIfCeased(
        WorldState world, TickContext ctx, Npc npc, ExtraordinaryCarrierState previous)
    {
        foreach (var other in world.ExtraordinaryCarriers.OrderBy(item => item.CarrierId.Value).ToList())
        {
            if (other.PossessedBy == npc.Id)
            {
                world.UpsertExtraordinaryCarrier(other with { PossessedBy = null });
                // AD-197g: o poder cessou: quem estava possuído para de cansar (e recupera solto), salvo se um jogador segue nele
                if (world.FindNpc(other.CarrierId) is { ControllerId: null } freed)
                    LivingWorld.Simulation.Players.PossessionContest.End(world, freed, ctx.CurrentTick);
            }
        }

        if (previous.BodySwapPartner is not { } partnerId) return;
        if (world.FindNpc(partnerId) is not { } partner) return;

        var mine = npc.Personality;
        npc.RewritePersonality(partner.Personality);
        partner.RewritePersonality(mine);
        ctx.LogEvent(WorldEventKind.IdentityChanged, $"{npc.Id.Value}|{partnerId.Value}|body-swap-revert", sourceSystem: "ControlMechanic");
        ClearSwap(world, npc.Id);
        ClearSwap(world, partnerId);
    }

    /// <summary>Resistência de cada hospedeiro possuído, a cada hora. AD-197g: com a disputa de vontade ligada
    /// (<c>LW_AD197F</c>), é a mesma regra da posse do jogador (<c>PossessionContest</c>): vontade contra o controle do poder,
    /// sem sorteio. Desligada, o sorteio por vigor de antes (REALISM-33/34).</summary>
    internal static void ApplyPossessionResistance(WorldState world, TickContext ctx)
    {
        if (!world.Extraordinary.Enabled) return;
        foreach (var hostState in PossessedHosts(world))
        {
            if (world.FindNpc(hostState.CarrierId) is not { IsAlive: true } host) continue;
            if (!IsPossessed(world, host)) continue;
            if (LivingWorld.Simulation.Players.PossessionContest.On(world))
            {
                LivingWorld.Simulation.Players.PossessionContest.Begin(world, host, ctx.CurrentTick); // posse anterior à regra: começa agora
                if (LivingWorld.Simulation.Players.PossessionContest.StrugglesAgainstPower(world, host, ctx.CurrentTick))
                    Resisted(world, hostState, host, ctx, "possession-resisted");
                continue;
            }
            TryResist(world, hostState, host, ctx);
        }
    }

    /// <summary>Os possuídos por poder, em ordem de id. Toda hora: sem ninguém possuído não monta a consulta (#765).</summary>
    private static ExtraordinaryCarrierState[] PossessedHosts(WorldState world)
    {
        var carriers = world.ExtraordinaryCarriers;
        for (int i = 0; i < carriers.Count; i++)
            if (carriers[i].PossessedBy is not null)
                return carriers.Where(item => item.PossessedBy is not null).OrderBy(item => item.CarrierId.Value).ToArray();
        return [];
    }

    /// <summary>A pessoa venceu a posse por poder: o corpo volta a ela, o fato fica no cânone.</summary>
    private static void Resisted(WorldState world, ExtraordinaryCarrierState hostState, Npc host, TickContext ctx, string how)
    {
        var possessorId = hostState.PossessedBy!.Value;
        world.UpsertExtraordinaryCarrier(hostState with { PossessedBy = null });
        string payload = $"{host.Id.Value}|{possessorId.Value}|{how}";
        ctx.LogEvent(WorldEventKind.PossessionResisted, payload, sourceSystem: "ControlMechanic");
        world.AddFact(new Fact(world.NextFactIdAndAdvance(), ctx.CurrentTick, WorldEventKind.PossessionResisted, [host.Id, possessorId],
            host.City != default ? host.City : null, 0.75, payload));
    }

    /// <summary>Roll modulado por <see cref="Npc.Vitality"/>; sucesso limpa
    /// <see cref="ExtraordinaryCarrierState.PossessedBy"/> como em
    /// <see cref="RevertIfCeased"/>.</summary>
    internal static bool TryResist(
        WorldState world, ExtraordinaryCarrierState hostState, Npc host, TickContext ctx)
    {
        if (hostState.PossessedBy is not { } possessorId) return false;
        if (!IsPossessed(world, host)) return false;

        double chance = ResistanceChanceOf(host);
        double roll = ctx.Rng($"possession-resist-{host.Id.Value}-{ctx.CurrentTick}").NextDouble();
        if (roll >= chance) return false;

        world.UpsertExtraordinaryCarrier(hostState with { PossessedBy = null });
        string payload = $"{host.Id.Value}|{possessorId.Value}|possession-resisted";
        ctx.LogEvent(WorldEventKind.PossessionResisted, payload, sourceSystem: "ControlMechanic");
        world.AddFact(new Fact(
            world.NextFactIdAndAdvance(),
            ctx.CurrentTick,
            WorldEventKind.PossessionResisted,
            [host.Id, possessorId],
            host.City != default ? host.City : null,
            0.75,
            payload));
        return true;
    }

    internal static double ResistanceChanceOf(Npc host) =>
        Math.Clamp(0.001 + host.Vitality / 100.0 * 0.048, 0.001, 0.05);

    private static Result<PreparedMutation?> PreparePossess(
        ExtraordinaryMechanicContext ctx, string declaration)
    {
        var possess = Possess.Parse(declaration);
        if (!possess.IsSuccess)
            return Result<PreparedMutation?>.Fail(possess.Error!);
        if (ctx.Target.Id == ctx.Carrier.Id)
            return Result<PreparedMutation?>.Fail("Effects: control.possess exige alvo distinto");

        var world = ctx.World;
        var carrier = ctx.Carrier;
        var target = ctx.Target;
        var tick = ctx.Tick;
        return Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, _ =>
        {
            var state = CarrierOf(world, target);
            world.UpsertExtraordinaryCarrier(state with { PossessedBy = carrier.Id });
            if (!LivingWorld.Simulation.Players.PossessionContest.On(world)) return;
            // AD-197g: a mesma regra do jogador: vontade bastante contra o controle inicial do poder impede a entrada
            double initial = LivingWorld.Simulation.Players.PossessionContest.PowerControl(world, target, 0) ?? 0;
            if (LivingWorld.Simulation.Players.PossessionContest.Prevents(world, target, tick.CurrentTick, initial))
            {
                Resisted(world, CarrierOf(world, target), target, tick, "possession-prevented");
                return;
            }
            LivingWorld.Simulation.Players.PossessionContest.Begin(world, target, tick.CurrentTick);
        }));
    }

    private static Result<PreparedMutation?> PrepareBodySwap(
        ExtraordinaryMechanicContext ctx, string declaration)
    {
        if (ctx.Target.Id == ctx.Carrier.Id)
            return Result<PreparedMutation?>.Fail("Effects: control.body-swap exige alvo distinto");

        var world = ctx.World;
        var carrier = ctx.Carrier;
        var target = ctx.Target;
        var tick = ctx.Tick;
        return Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, _ =>
        {
            var carrierState = CarrierOf(world, carrier);
            if (carrierState.BodySwapPartner is not null) return;

            var mine = carrier.Personality;
            carrier.RewritePersonality(target.Personality);
            target.RewritePersonality(mine);
            world.UpsertExtraordinaryCarrier(carrierState with
            {
                BodySwapPartner = target.Id,
                ImpersonatingId = target.Id,
            });
            world.UpsertExtraordinaryCarrier(CarrierOf(world, target) with
            {
                BodySwapPartner = carrier.Id,
                ImpersonatingId = carrier.Id,
            });
            tick.LogEvent(WorldEventKind.IdentityChanged, $"{carrier.Id.Value}|{target.Id.Value}|body-swap", sourceSystem: "ControlMechanic");
        }));
    }

    internal static bool TryParsePossess(string declaration, out IReadOnlyList<ActionType> sequence) =>
        Possess.TryParse(declaration, out sequence);

    private static bool ParsePossess(string declaration, out IReadOnlyList<ActionType> sequence)
    {
        sequence = [];
        if (declaration == PossessToken) return true;
        if (!declaration.StartsWith(PossessPrefix, StringComparison.Ordinal)) return false;
        var parts = declaration[PossessPrefix.Length..].Split(':', StringSplitOptions.RemoveEmptyEntries);
        var list = new List<ActionType>(parts.Length);
        foreach (var part in parts)
        {
            if (!Enum.TryParse(part, ignoreCase: false, out ActionType parsed) || !Enum.IsDefined(parsed))
                return false;
            list.Add(parsed);
        }

        sequence = list;
        return list.Count > 0;
    }

    private static bool TrySequence(
        WorldState world, ExtraordinaryCarrierState owner, out IReadOnlyList<ActionType> sequence)
    {
        sequence = [];
        foreach (var powerId in owner.PowerIds)
        {
            var descriptor = world.Extraordinary.Descriptors.FirstOrDefault(
                item => string.Equals(item.Id, powerId, StringComparison.Ordinal));
            if (descriptor is null) continue;
            foreach (var effect in descriptor.Effects)
            {
                if (TryParsePossess(effect, out sequence))
                    return true;
            }
        }

        return false;
    }

    private static void ClearSwap(WorldState world, NpcId id)
    {
        var state = world.CarrierOf(id);
        if (state is null) return;
        world.UpsertExtraordinaryCarrier(state with { BodySwapPartner = null, ImpersonatingId = null });
    }

    internal static ExtraordinaryCarrierState CarrierOf(WorldState world, Npc npc) =>
        world.CarrierOf(npc.Id)
        ?? new ExtraordinaryCarrierState(
            npc.Id, [], false, "dormant",
            new ExtraordinaryAppearanceState(1, "", ""), null, 1);
}
