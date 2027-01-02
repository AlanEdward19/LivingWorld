using System.Globalization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Realtime;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

public enum PowerShotKind { Projectile, Beam, Burst }

/// <summary>Um disparo: o tipo do dano, a velocidade (m/s; 0 = instantâneo), o alcance e o raio (m) e o dano cheio.</summary>
public readonly record struct PowerShot(PowerShotKind Kind, string Type, double Mps, double RangeM, double RadiusM, int Damage, double? PitchDeg = null);

/// <summary>Agarrão ou atadura: alcance (m) e quanto prende quem tem a mesma força (ms).</summary>
public readonly record struct PowerGrab(double RangeM, long HoldMs);

/// <summary>Resistência: o tipo de dano (<c>all</c> = qualquer um) e a parte que ela segura (%).</summary>
public readonly record struct PowerResist(string Type, double Percent);

/// <summary>ADR-0073: o disparo que só sai por vontade. Confere alvo e alcance antes de cobrar; o resto acontece no tempo do mundo
/// (<see cref="PowerShots"/>).</summary>
public abstract class ShotMechanic(string key, string format, PowerShotKind kind, int numbers, Func<string, double[], PowerShot> build) : ExtraordinaryMechanic
{
    public override string Prefix => key;
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;
    public override bool OncePerUse => true;

    public ExtraordinaryPrimitive<PowerShot> Shot { get; } = new(key, format, false, "target", PrimitiveSyntax.From<PowerShot>(
        (string token, out PowerShot shot) =>
        {
            shot = default;
            if (!TypedNumbers.TryRead(token, key, numbers, out string type, out var values)) return false;
            shot = build(type, values);
            return shot.Kind == kind && shot.Damage > 0;
        },
        token => $"Effects: '{token}' não segue {format}"), allowTyped: false);

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives => [Shot];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration)
    {
        var parsed = Shot.Parse(declaration);
        if (!parsed.IsSuccess) return Result<PreparedMutation?>.Fail(parsed.Error!);
        return PowerShots.Refusal(ctx.World, ctx.Carrier, ctx.Target, ctx.Invocation.TargetCell, parsed.Value with { PitchDeg = ctx.Invocation.AimPitchDeg }) is { } refused
            ? Result<PreparedMutation?>.Fail(refused)
            : Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, resolution => PowerShots.Begin(ctx.World, ctx.Tick, ctx.Carrier, ctx.Target,
                ctx.Invocation, declaration, parsed.Value with { Damage = CombatMechanic.DamageOf(parsed.Value.Damage, resolution), PitchDeg = ctx.Invocation.AimPitchDeg })));
    }
}

/// <summary><c>combat.projectile:&lt;tipo&gt;:&lt;m/s&gt;:&lt;alcance m&gt;:&lt;dano&gt;</c>: voa até onde o alvo estava; sair do caminho é desviar.</summary>
public sealed class ProjectileMechanic() : ShotMechanic(Key, "combat.projectile:<tipo>:<m/s>:<alcance m>:<dano>", PowerShotKind.Projectile, 3,
    static (type, n) => new PowerShot(PowerShotKind.Projectile, type, n[0], n[1], 0, (int)n[2]))
{
    public const string Key = "combat.projectile";
}

/// <summary><c>combat.beam:&lt;tipo&gt;:&lt;alcance m&gt;:&lt;dano&gt;</c>: instantâneo, atinge todos na linha até uma parede.</summary>
public sealed class BeamMechanic() : ShotMechanic(Key, "combat.beam:<tipo>:<alcance m>:<dano>", PowerShotKind.Beam, 2,
    static (type, n) => new PowerShot(PowerShotKind.Beam, type, 0, n[0], 0, (int)n[1]))
{
    public const string Key = "combat.beam";
}

/// <summary><c>combat.burst:&lt;tipo&gt;:&lt;raio m&gt;:&lt;alcance m&gt;:&lt;dano&gt;</c>: explode num ponto; o dano cai até a metade na borda.</summary>
public sealed class BurstMechanic() : ShotMechanic(Key, "combat.burst:<tipo>:<raio m>:<alcance m>:<dano>", PowerShotKind.Burst, 3,
    static (type, n) => new PowerShot(PowerShotKind.Burst, type, 0, n[1], n[0], (int)n[2]))
{
    public const string Key = "combat.burst";
}

/// <summary><c>combat.grab:&lt;alcance m&gt;:&lt;ms&gt;</c>: prende o alvo; quem é mais forte se solta antes.</summary>
public sealed class GrabMechanic : ExtraordinaryMechanic
{
    public const string Key = "combat.grab";
    private const string Format = "combat.grab:<alcance m>:<ms>";
    public override string Prefix => Key;
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;
    public override bool OncePerUse => true;

    public static readonly ExtraordinaryPrimitive<PowerGrab> Grab = new(Key, Format, false, "target", PrimitiveSyntax.From<PowerGrab>(
        (string token, out PowerGrab grab) =>
        {
            bool ok = TokenNumbers.TryRead(token, Key, 2, 0, out var n);
            grab = ok ? new PowerGrab(n[0], (long)n[1]) : default;
            return ok && grab.HoldMs > 0;
        },
        token => $"Effects: '{token}' não segue {Format}"), allowTyped: false);

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Grab];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration)
    {
        var parsed = Grab.Parse(declaration);
        if (!parsed.IsSuccess) return Result<PreparedMutation?>.Fail(parsed.Error!);
        return PowerCombat.GrabRefusal(ctx.World, ctx.Carrier, ctx.Target, parsed.Value) is { } refused
            ? Result<PreparedMutation?>.Fail(refused)
            : Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, _ => PowerCombat.Grab(ctx.World, ctx.Tick, ctx.Carrier, ctx.Target, parsed.Value)));
    }
}

/// <summary><c>combat.resist:&lt;tipo|all&gt;:&lt;%&gt;</c>: contínuo; segura parte do dano daquele tipo (o soco é <c>impact</c>).</summary>
public sealed class ResistMechanic : ExtraordinaryMechanic
{
    public const string Key = "combat.resist", All = "all", Impact = "impact";
    private const string Format = "combat.resist:<tipo|all>:<%>";
    public override string Prefix => Key;
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;

    public static readonly ExtraordinaryPrimitive<PowerResist> Resist = new(Key, Format, false, "carrier", PrimitiveSyntax.From<PowerResist>(
        (string token, out PowerResist resist) =>
        {
            bool ok = TypedNumbers.TryRead(token, Key, 1, out string type, out var n);
            resist = ok ? new PowerResist(type, n[0]) : default;
            return ok && resist.Percent <= 100;
        },
        token => $"Effects: '{token}' não segue {Format}"), allowTyped: false);

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Resist];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration) =>
        Resist.Parse(declaration) is { IsSuccess: false, Error: { } error } ? Result<PreparedMutation?>.Fail(error) : Result<PreparedMutation?>.Ok(null);
}

/// <summary><c>combat.danger-sense:&lt;m&gt;</c>: contínuo; acordado, sente o ataque de quem está a até tantos metros e já se esquiva.</summary>
public sealed class DangerSenseMechanic : ExtraordinaryMechanic
{
    public const string Key = "combat.danger-sense";
    public override string Prefix => Key;
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;

    public static readonly ExtraordinaryPrimitive<double> Sense = new(
        Key, Key + ":<m>", false, "carrier", PrimitiveSyntax.PositiveNumber(Key), allowTyped: false);

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Sense];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration) =>
        Sense.Parse(declaration) is { IsSuccess: false, Error: { } error } ? Result<PreparedMutation?>.Fail(error) : Result<PreparedMutation?>.Ok(null);
}

/// <summary>ADR-0073: <c>chave:tipo:n1:n2…</c>, com o tipo em texto livre (sem <c>:</c> nem <c>|</c>) e os números todos positivos.</summary>
internal static class TypedNumbers
{
    internal static bool TryRead(string token, string key, int count, out string type, out double[] values)
    {
        (type, values) = ("", []);
        if (!token.StartsWith(key + ":", StringComparison.Ordinal)) return false;
        int start = key.Length + 1, end = token.IndexOf(':', start);
        if (end <= start) return false;
        type = token[start..end];
        return !type.Contains('|') && !double.TryParse(type, NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            && TokenNumbers.TryRead(key + token[end..], key, count, 0, out values);
    }
}
