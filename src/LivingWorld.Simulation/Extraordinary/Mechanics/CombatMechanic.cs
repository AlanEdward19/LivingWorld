using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Systems;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>
/// Confronto NPC-vs-NPC. <c>combat.strike:&lt;magnitude&gt;</c>
/// permanece resolução imediata single-shot; multi-round entra por <c>combat.engage:</c>
/// criando <see cref="CombatEncounter"/> persistente via <see cref="CombatEncounterSystem"/>.
/// </summary>
public sealed class CombatMechanic : ExtraordinaryMechanic
{
    public const string StrikePrefix = "combat.strike:";

    /// <summary>Token multi-round — não reusa <see cref="StrikePrefix"/>.</summary>
    public const string EngagePrefix = "combat.engage:";

    public override string Prefix => "combat.";
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;

    /// <summary>Parser único de <c>combat.strike:&lt;dano&gt;</c>; lê só a magnitude, sem conferir a chave.</summary>
    public static readonly ExtraordinaryPrimitive<(string Key, int Amount)> Strike = new(
        StrikePrefix, "combat.strike:<dano>", false, "target", PrimitiveSyntax.AnyKeyAmount(false),
        looseHead: true);

    /// <summary>Parser único de <c>combat.engage:&lt;rounds&gt;</c>; idem.</summary>
    public static readonly ExtraordinaryPrimitive<(string Key, int Amount)> Engage = new(
        EngagePrefix, "combat.engage:<rounds>", false, "target", PrimitiveSyntax.AnyKeyAmount(false),
        looseHead: true);

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Strike, Engage];

    public override Result<PreparedMutation?> PrepareEffect(
        ExtraordinaryMechanicContext ctx, string declaration)
    {
        if (declaration.StartsWith(EngagePrefix, StringComparison.Ordinal))
            return PrepareEngage(ctx, declaration);

        if (!declaration.StartsWith(StrikePrefix, StringComparison.Ordinal))
        {
            int separator = declaration.LastIndexOf(':');
            string key = separator > 0 ? declaration[..separator] : declaration;
            return Result<PreparedMutation?>.Fail($"Effects: alvo não suportado '{key}'");
        }

        var parsed = Strike.Parse(declaration);
        if (!parsed.IsSuccess) return Result<PreparedMutation?>.Fail(parsed.Error!);

        int magnitude = parsed.Value.Amount;
        var world = ctx.World;
        var attacker = ctx.Carrier;
        var target = ctx.Target;
        var tick = ctx.Tick;
        var invocation = ctx.Invocation;

        return Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, _ =>
        {
            int difficulty = 10 + Math.Clamp((100 - target.Health) / 20, 0, 5);
            int baseCapacity = (int)Math.Clamp(
                Math.Round(attacker.Vitality / 10d + attacker.RateGene.Value * 5d), 0, 20);
            int strengthBonus = (int)Math.Round((AttributeMechanic.StrengthMultiplier(world, attacker) - 1) * 10);
            int bodyBonus = (int)Math.Round((BodyMechanic.CombatOffenseMultiplier(world, attacker) - 1) * 10);
            int capacity = LuckMechanic.AdjustCapacity(
                world, attacker, tick.CurrentTick, baseCapacity + strengthBonus + bodyBonus);
            string stream =
                $"combat-strike-{attacker.Id.Value}-{target.Id.Value}-{invocation.InvocationId}";
            var resolution = Resolver.Resolve(
                difficulty, capacity, VarianceProfile.Dramatico("extraordinary"), tick.Rng(stream));
            int damage = ApplyBodyToDamage(world, target, DamageOf(magnitude, resolution));
            LivingWorld.Simulation.Extraordinary.Realtime.PowerCombat.Wounds(world, tick, attacker, target, ctx.DamageType ?? ResistMechanic.Impact, damage, ctx.Invocation.PowerId);
            tick.LogEvent(
                WorldEventKind.CombatResolved,
                $"{attacker.Id.Value}|{target.Id.Value}|{resolution}", sourceSystem: "CombatMechanic");
        }));
    }

    /// <summary>Inicia encontro persistente — sem dano imediato de strike.</summary>
    private static Result<PreparedMutation?> PrepareEngage(
        ExtraordinaryMechanicContext ctx, string declaration)
    {
        var parsed = Engage.Parse(declaration);
        if (!parsed.IsSuccess) return Result<PreparedMutation?>.Fail(parsed.Error!);

        int magnitude = parsed.Value.Amount;
        var world = ctx.World;
        var attacker = ctx.Carrier;
        var target = ctx.Target;
        var tick = ctx.Tick;

        return Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, _ =>
            CombatEncounterSystem.StartEncounter(world, attacker.Id, target.Id, magnitude, tick)));
    }

    internal static int DamageOf(int magnitude, ResolutionResult resolution) => resolution switch
    {
        ResolutionResult.CriticalSuccess => magnitude + ExtraordinaryMechanicSupport.HalfAwayFromZero(magnitude),
        ResolutionResult.Success => magnitude,
        ResolutionResult.PartialSuccess => ExtraordinaryMechanicSupport.HalfAwayFromZero(magnitude),
        _ => 0,
    };

    /// <summary>Aplica <see cref="BodyMechanic.CombatDamageTakenMultiplier"/> ao dano bruto
    /// (Height/Weight do alvo). 0 permanece 0.</summary>
    internal static int ApplyBodyToDamage(WorldState world, Npc target, int rawDamage)
    {
        if (rawDamage <= 0)
            return 0;
        double taken = BodyMechanic.CombatDamageTakenMultiplier(world, target);
        return Math.Max(0, (int)Math.Round(rawDamage * taken));
    }
}
