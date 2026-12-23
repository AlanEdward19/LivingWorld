using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>O que emana: um recurso no chão, um lugar, um lugar a tantas células da cidade, uma espécie de animal ou um objeto que dá poder.</summary>
public enum PowerEmissionKind { Resource, Place, Near, Animal, Artifact }

public readonly record struct PowerEmission(PowerEmissionKind Kind, string Key, int X, int Y);

/// <summary>Como o objeto aceita quem o porta.</summary>
public enum PowerBondKind { Touch, Hours, Genotype }

/// <summary>#697: com quem fugiu de outro mundo, do céu, ou feito de outro objeto.</summary>
public enum PowerArrivalKind { Stranger, Fall, Made }

public readonly record struct PowerBond(PowerBondKind Kind, int Hours);

// Os tokens das origens (ADR-0073), no mesmo parser único da carga e do motor.
public static partial class PowerFormTokens
{
    internal const int MaxNearCells = 500;

    /// <summary><c>near:town:&lt;n&gt;</c>: a <c>n</c> células do centro da cidade, em qualquer mapa (<see cref="PowerPlaces.Near"/>).</summary>
    public static Result<int> Near(string token) =>
        token.Split(':') is ["near", "town", var cells] && Whole(cells, out int far) && far <= MaxNearCells
            ? Result<int>.Ok(far) : Result<int>.Fail($"token '{token}' inválido (use near:town:<0-{MaxNearCells} células>)");

    /// <summary><c>resource:&lt;id&gt;</c>, <c>place:&lt;x&gt;:&lt;y&gt;</c>, <c>near:town:&lt;n&gt;</c>, <c>animal:&lt;espécie&gt;</c> ou <c>artifact:&lt;id&gt;</c>.</summary>
    public static Result<PowerEmission> Emission(string token)
    {
        var parts = token.Split(':');
        if (parts is ["resource", var id] && Whole(id, out int resource)) return Result<PowerEmission>.Ok(new(PowerEmissionKind.Resource, id, resource, 0));
        if (parts is ["place", var px, var py] && Whole(px, out int x) && Whole(py, out int y)) return Result<PowerEmission>.Ok(new(PowerEmissionKind.Place, "", x, y));
        if (parts[0] == "near") return Near(token) is { IsSuccess: true, Value: var far } ? Result<PowerEmission>.Ok(new(PowerEmissionKind.Near, "", far, 0)) : Result<PowerEmission>.Fail(Near(token).Error!);
        if (parts is ["animal", { Length: > 0 } species]) return Result<PowerEmission>.Ok(new(PowerEmissionKind.Animal, species, 0, 0));
        if (parts is ["artifact", { Length: > 0 } artifact]) return Result<PowerEmission>.Ok(new(PowerEmissionKind.Artifact, artifact, 0, 0));
        return Result<PowerEmission>.Fail($"token '{token}' inválido (use resource:<id>, place:<x>:<y>, near:town:<n>, animal:<espécie> ou artifact:<id>)");
    }

    /// <summary><c>touch</c>, <c>hours:&lt;n&gt;</c> ou <c>genotype</c>.</summary>
    public static Result<PowerBond> Bond(string token) => token.Split(':') switch
    {
        ["touch"] => Result<PowerBond>.Ok(new(PowerBondKind.Touch, 0)),
        ["genotype"] => Result<PowerBond>.Ok(new(PowerBondKind.Genotype, 0)),
        ["hours", var text] when Whole(text, out int hours) && hours > 0 => Result<PowerBond>.Ok(new(PowerBondKind.Hours, hours)),
        _ => Result<PowerBond>.Fail($"token '{token}' inválido (use touch, hours:<n> ou genotype)"),
    };

    /// <summary>#697: <c>stranger</c>, <c>fall</c> ou <c>made:&lt;id&gt;</c> (devolve o id).</summary>
    public static Result<(PowerArrivalKind Kind, string Of)> Arrival(string token) => token.Split(':') switch
    {
        ["stranger"] => Result<(PowerArrivalKind, string)>.Ok((PowerArrivalKind.Stranger, "")),
        ["fall"] => Result<(PowerArrivalKind, string)>.Ok((PowerArrivalKind.Fall, "")),
        ["made", { Length: > 0 } of] => Result<(PowerArrivalKind, string)>.Ok((PowerArrivalKind.Made, of)),
        _ => Result<(PowerArrivalKind, string)>.Fail($"token '{token}' inválido (use stranger, fall ou made:<id>)"),
    };

    private static bool Whole(string text, out int value) =>
        int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value);
}
