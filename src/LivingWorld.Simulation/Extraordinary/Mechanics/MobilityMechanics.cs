using System.Globalization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Realtime;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>Voo com altura: teto (m), subida (m/s) e gasto de energia por segundo no ar.</summary>
public readonly record struct PowerAscend(double MaxM, double ClimbMps, double EnergyPerSecond);

/// <summary>Salto: alcance e ápice do arco, em metros.</summary>
public readonly record struct PowerLeap(double RangeM, double ApexM);

/// <summary>Amarra: alcance do fio (m), altura mínima do prédio (m) e velocidade do balanço (m/s).</summary>
public readonly record struct PowerTether(double RangeM, double MinHeightM, double Mps);

/// <summary>Escalada: velocidade na parede (m/s) e gasto de energia por segundo grudado (no telhado não gasta).</summary>
public readonly record struct PowerClimb(double Mps, double EnergyPerSecond);

/// <summary>Corrida longa: velocidade (m/s) e gasto de energia por segundo correndo.</summary>
public readonly record struct PowerSprint(double Mps, double EnergyPerSecond);

/// <summary>ADR-0073: os números de um token <c>chave:n1:n2…</c>, todos finitos; o último pode ser opcional (vale 0).</summary>
internal static class TokenNumbers
{
    internal static bool TryRead(string token, string key, int required, int optional, out double[] values)
    {
        values = [];
        if (!token.StartsWith(key + ":", StringComparison.Ordinal)) return false;
        var parts = token[(key.Length + 1)..].Split(':');
        if (parts.Length < required || parts.Length > required + optional) return false;
        var read = new double[required + optional];
        for (int i = 0; i < parts.Length; i++)
            if (!double.TryParse(parts[i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out read[i]) || !double.IsFinite(read[i])
                || i < required && read[i] <= 0 || read[i] > 1_000_000)
                return false;
        values = read;
        return true;
    }
}

/// <summary>Um movimento que só sai por vontade (o poder é usado): a carga recusa o token num poder que age sozinho.</summary>
public abstract class LaunchMechanic : ExtraordinaryMechanic
{
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;
    public override bool OncePerUse => true;

    protected static ExtraordinaryPrimitive<T> Token<T>(string key, string format, int required, int optional, Func<double[], T> build) => new(
        key, format, false, "carrier", PrimitiveSyntax.From<T>(
            (string token, out T value) =>
            {
                bool ok = TokenNumbers.TryRead(token, key, required, optional, out var numbers);
                value = ok ? build(numbers) : default!;
                return ok;
            },
            token => $"Effects: '{token}' não segue {format}"), allowTyped: false);

    /// <summary>Confere sem mudar o mundo; o que sai é a mutação pronta.</summary>
    protected static Result<PreparedMutation?> Launch(string declaration, Result<PowerLaunch> planned, ExtraordinaryMechanicContext ctx) =>
        planned.IsSuccess
            ? Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, _ => PowerMobility.Begin(ctx.World, ctx.Tick, ctx.Carrier, planned.Value)))
            : Result<PreparedMutation?>.Fail(planned.Error!);
}

/// <summary><c>movement.ascend:&lt;teto m&gt;:&lt;subida m/s&gt;[:&lt;energia/s&gt;]</c>: decola e voa numa altura.</summary>
public sealed class AscendMechanic : LaunchMechanic
{
    public const string Key = "movement.ascend";
    public override string Prefix => Key;
    public static readonly ExtraordinaryPrimitive<PowerAscend> Ascend = Token(
        Key, "movement.ascend:<teto m>:<subida m/s>[:<energia/s>]", 2, 1, static n => new PowerAscend(n[0], n[1], n[2]));
    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Ascend];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration)
    {
        var parsed = Ascend.Parse(declaration);
        return parsed.IsSuccess
            ? Launch(declaration, PowerMobility.PlanAscent(ctx.World, ctx.Carrier, ctx.Invocation.PowerId, parsed.Value, ctx.Invocation.TargetHeightM), ctx)
            : Result<PreparedMutation?>.Fail(parsed.Error!);
    }
}

/// <summary><c>movement.leap:&lt;alcance m&gt;:&lt;ápice m&gt;</c>: salta em arco até a célula de alvo, por cima do que o arco vence.</summary>
public sealed class LeapMechanic : LaunchMechanic
{
    public const string Key = "movement.leap";
    public override string Prefix => Key;
    public static readonly ExtraordinaryPrimitive<PowerLeap> Leap = Token(
        Key, "movement.leap:<alcance m>:<ápice m>", 2, 0, static n => new PowerLeap(n[0], n[1]));
    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Leap];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration)
    {
        var parsed = Leap.Parse(declaration);
        return parsed.IsSuccess
            ? Launch(declaration, PowerMobility.PlanLeap(ctx.World, ctx.Carrier, ctx.Invocation.PowerId, parsed.Value, ctx.Invocation.TargetCell), ctx)
            : Result<PreparedMutation?>.Fail(parsed.Error!);
    }
}

/// <summary><c>movement.tether:&lt;alcance m&gt;:&lt;prédio de ao menos m&gt;:&lt;m/s&gt;</c>: prende o fio num prédio alto e balança até a célula.</summary>
public sealed class TetherMechanic : LaunchMechanic
{
    public const string Key = "movement.tether";
    public override string Prefix => Key;
    public static readonly ExtraordinaryPrimitive<PowerTether> Tether = Token(
        Key, "movement.tether:<alcance m>:<prédio de ao menos m>:<m/s>", 3, 0, static n => new PowerTether(n[0], n[1], n[2]));
    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Tether];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration)
    {
        var parsed = Tether.Parse(declaration);
        return parsed.IsSuccess
            ? Launch(declaration, PowerMobility.PlanTether(ctx.World, ctx.Carrier, ctx.Invocation.PowerId, parsed.Value, ctx.Invocation.TargetCell), ctx)
            : Result<PreparedMutation?>.Fail(parsed.Error!);
    }
}

/// <summary><c>movement.climb:&lt;m/s&gt;[:&lt;energia/s&gt;]</c>: gruda na parede ao lado e sobe por fora, até a altura pedida ou até ficar de pé no telhado; quem o
/// tem também pousa em telhado, voando ou saltando.</summary>
public sealed class ClimbMechanic : LaunchMechanic
{
    public const string Key = "movement.climb";
    public override string Prefix => Key;
    public static readonly ExtraordinaryPrimitive<PowerClimb> Climb = Token(
        Key, "movement.climb:<m/s>[:<energia/s>]", 1, 1, static n => new PowerClimb(n[0], n[1]));
    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Climb];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration)
    {
        var parsed = Climb.Parse(declaration);
        return parsed.IsSuccess
            ? Launch(declaration, PowerMobility.PlanClimb(ctx.World, ctx.Carrier, ctx.Invocation.PowerId, parsed.Value, ctx.Invocation.TargetCell, ctx.Invocation.TargetHeightM), ctx)
            : Result<PreparedMutation?>.Fail(parsed.Error!);
    }
}

/// <summary>#1163: um degrau da percepção de quem corre: a partir de <paramref name="FromMps"/> m/s o mundo dele anda a <paramref name="Percent"/>% do tempo.</summary>
public readonly record struct PowerTimeStep(double FromMps, double Percent);

/// <summary><c>time.scale:&lt;m/s&gt;:&lt;% do mundo&gt;</c>: contínuo; um token por degrau, com passagem contínua entre eles. Para quem joga sozinho o relógio de todos anda devagar enquanto ele corre a essa
/// velocidade (<see cref="Players.HighSpeed.ScalePercent"/>); o mundo que sai é o mesmo.</summary>
public sealed class TimeScaleMechanic : LaunchMechanic
{
    public const string Key = "time.scale";
    private const string Format = "time.scale:<m/s>:<% do mundo, 1 a 99>";
    public override string Prefix => Key;
    public static readonly ExtraordinaryPrimitive<PowerTimeStep> Step = new(Key, Format, false, "carrier", PrimitiveSyntax.From<PowerTimeStep>(
        (string token, out PowerTimeStep value) =>
        {
            bool ok = TokenNumbers.TryRead(token, Key, 2, 0, out var n) && n[1] is >= 1 and <= 99;
            value = ok ? new PowerTimeStep(n[0], n[1]) : default;
            return ok;
        },
        token => $"Effects: '{token}' não segue {Format}"), allowTyped: false);
    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Step];

    /// <summary>Algum poder do cenário pede a escala?</summary>
    internal static bool Exists(Core.WorldState world)
    {
        var powers = world.Extraordinary.Descriptors;
        for (int i = 0; i < powers.Count; i++)
        {
            var power = powers[i];
            if (Has(power.Effects) || power.Forms is { } forms && forms.Any(f => Has(f.Effects))) return true;
        }
        return false;

        static bool Has(IReadOnlyList<string>? effects)
        {
            for (int i = 0; effects is not null && i < effects.Count; i++)
                if (effects[i].StartsWith(Key, StringComparison.Ordinal)) return true;
            return false;
        }
    }

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration) =>
        Step.Parse(declaration) is { IsSuccess: false, Error: { } error } ? Result<PreparedMutation?>.Fail(error) : Result<PreparedMutation?>.Ok(null);
}

/// <summary><c>movement.sprint:&lt;m/s&gt;[:&lt;energia/s&gt;]</c>: contínuo; quem corre com energia vai a essa velocidade sem cansar.</summary>
public sealed class SprintMechanic : LaunchMechanic
{
    public const string Key = "movement.sprint";
    public override string Prefix => Key;
    public static readonly ExtraordinaryPrimitive<PowerSprint> Sprint = Token(
        Key, "movement.sprint:<m/s>[:<energia/s>]", 1, 1, static n => new PowerSprint(n[0], n[1]));
    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Sprint];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration) =>
        Sprint.Parse(declaration) is { IsSuccess: false, Error: { } error } ? Result<PreparedMutation?>.Fail(error) : Result<PreparedMutation?>.Ok(null);
}

/// <summary>#1361: <c>movement.trail:&lt;id&gt;</c>: contínuo; a aparência (<c>Presentation.runs</c>) de quem corre muito com este poder. Só a tela lê: nenhuma regra depende dela.</summary>
public sealed class TrailMechanic : LaunchMechanic
{
    public const string Key = "movement.trail";
    private const string Format = "movement.trail:<id de Presentation.runs>";
    public override string Prefix => Key;
    public static readonly ExtraordinaryPrimitive<string> Trail = new(Key, Format, false, "carrier", PrimitiveSyntax.From<string>(
        (string token, out string value) =>
        {
            value = token.StartsWith(Key + ":", StringComparison.Ordinal) ? token[(Key.Length + 1)..] : "";
            return Packs.PackIds.IsValid(value);
        },
        token => $"Effects: '{token}' não segue {Format}"), allowTyped: false);
    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Trail];

    /// <summary>A aparência da corrida deste corpo agora, ou nulo.</summary>
    public static string? Of(Core.WorldState world, LivingWorld.Domain.Population.Npc npc)
    {
        if (world.Presentation?.Runs is null || !world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return null;
        string? found = null;
        foreach (string effect in PowerEffects.Of(world, carrier)) // o último vale: a forma vem depois do poder de base
            if (Trail.TryParse(effect, out var id)) found = id;
        return found;
    }

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration) =>
        Trail.Parse(declaration) is { IsSuccess: false, Error: { } error } ? Result<PreparedMutation?>.Fail(error) : Result<PreparedMutation?>.Ok(null);
}
