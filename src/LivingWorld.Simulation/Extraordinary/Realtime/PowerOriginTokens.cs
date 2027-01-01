using System.Collections.Concurrent;
using System.Globalization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>O que emana: um recurso no chão, um lugar, um lugar a tantas células da cidade, uma espécie de animal, um objeto que dá poder ou um evento do céu (#1012).</summary>
public enum PowerEmissionKind { Resource, Place, Near, Animal, Artifact, Sky }

public readonly record struct PowerEmission(PowerEmissionKind Kind, string Key, int X, int Y);

/// <summary>Como o objeto aceita quem o porta.</summary>
public enum PowerBondKind { Touch, Hours, Genotype }

/// <summary>#697: com quem fugiu de outro mundo, do céu, ou feito de outro objeto.</summary>
public enum PowerArrivalKind { Stranger, Fall, Made }

/// <summary>#1155: em quem uma fraqueza age.</summary>
public enum PowerSubjectKind { Stranger, Culture, Source }

/// <summary>#1155: o que barra o que emana: a parede de um prédio (<see cref="Wall"/>) ou uma caixa fechada do material, com ao menos essa parede.</summary>
public readonly record struct PowerBarrier(BuildingMaterial? Wall, int Material, int WallMm);

public readonly record struct PowerBond(PowerBondKind Kind, int Hours);

// Os tokens das origens (ADR-0073), no mesmo parser único da carga e do motor.
public static partial class PowerFormTokens
{
    internal const int MaxNearCells = 500;

    /// <summary><c>near:town:&lt;n&gt;</c>: a <c>n</c> células do centro da cidade, em qualquer mapa (<see cref="PowerPlaces.Near"/>).</summary>
    public static Result<int> Near(string token) =>
        token.Split(':') is ["near", "town", var cells] && Whole(cells, out int far) && far <= MaxNearCells
            ? Result<int>.Ok(far) : Result<int>.Fail($"token '{token}' inválido (use near:town:<0-{MaxNearCells} células>)");

    /// <summary><c>resource:&lt;id&gt;</c>, <c>place:&lt;x&gt;:&lt;y&gt;</c>, <c>near:town:&lt;n&gt;</c>, <c>animal:&lt;espécie&gt;</c>, <c>artifact:&lt;id&gt;</c>
    /// ou <c>sky:&lt;evento&gt;</c> (#1012).</summary>
    public static Result<PowerEmission> Emission(string token)
    {
        var parts = token.Split(':');
        if (parts is ["resource", var id] && Whole(id, out int resource)) return Result<PowerEmission>.Ok(new(PowerEmissionKind.Resource, id, resource, 0));
        if (parts is ["place", var px, var py] && Whole(px, out int x) && Whole(py, out int y)) return Result<PowerEmission>.Ok(new(PowerEmissionKind.Place, "", x, y));
        if (parts[0] == "near") return Near(token) is { IsSuccess: true, Value: var far } ? Result<PowerEmission>.Ok(new(PowerEmissionKind.Near, "", far, 0)) : Result<PowerEmission>.Fail(Near(token).Error!);
        if (parts is ["animal", { Length: > 0 } species]) return Result<PowerEmission>.Ok(new(PowerEmissionKind.Animal, species, 0, 0));
        if (parts is ["artifact", { Length: > 0 } artifact]) return Result<PowerEmission>.Ok(new(PowerEmissionKind.Artifact, artifact, 0, 0));
        if (parts is ["sky", var seen] && PowerSkySources.KindOf(seen) is not null) return Result<PowerEmission>.Ok(new(PowerEmissionKind.Sky, seen, 0, 0));
        return Result<PowerEmission>.Fail($"token '{token}' inválido (use resource:<id>, place:<x>:<y>, near:town:<n>, animal:<espécie>, artifact:<id> ou sky:<eclipse|storm|comet|shower|supernova>)");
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

    /// <summary>#1155: <c>box:&lt;material&gt;:&lt;parede mm&gt;</c> (uma caixa fechada em que cabe o objeto) ou <c>wall:&lt;stone|wood&gt;</c> (a parede de um prédio
    /// no caminho).</summary>
    public static Result<PowerBarrier> Barrier(string token) => Read(BarrierRead, token, static t => t.Split(':') switch
    {
        ["box", var material, var wall] when Whole(material, out int of) && Whole(wall, out int mm) && of > 0 && mm > 0 => Result<PowerBarrier>.Ok(new(null, of, mm)),
        ["wall", "stone"] => Result<PowerBarrier>.Ok(new(BuildingMaterial.StoneWall, 0, 0)),
        ["wall", "wood"] => Result<PowerBarrier>.Ok(new(BuildingMaterial.WoodWall, 0, 0)),
        _ => Result<PowerBarrier>.Fail($"token '{t}' inválido (use box:<material>:<parede mm> ou wall:<stone|wood>)"),
    });

    private static readonly ConcurrentDictionary<string, Result<PowerBarrier>> BarrierRead = new(StringComparer.Ordinal);

    /// <summary>#1155: <c>&lt;traço&gt;:&lt;±n&gt;</c>, os traços de <c>mind.alter-trait</c>.</summary>
    public static Result<(string Name, int Amount)> Trait(string token) => Read(TraitRead, token, static t =>
        t.Split(':') is [var trait, var amount] && MindMechanic.TryCanonicalTrait(trait, out string name)
            && int.TryParse(amount, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) && n is >= -100 and <= 100 and not 0
            ? Result<(string, int)>.Ok((name, n)) : Result<(string, int)>.Fail($"token '{t}' inválido (use <traço>:<±1-100>)"));

    private static readonly ConcurrentDictionary<string, Result<(string, int)>> TraitRead = new(StringComparer.Ordinal);

    /// <summary>#1155: <c>&lt;fear|anger|joy|grief|shame&gt;:&lt;1-100&gt;</c>.</summary>
    public static Result<(string Name, int Amount)> Emotion(string token) => Read(EmotionRead, token, static t =>
        t.Split(':') is [var emotion, var level] && Emotions.Contains(emotion) && Level(level, out int strong)
            ? Result<(string, int)>.Ok((emotion, strong)) : Result<(string, int)>.Fail($"token '{t}' inválido (use <fear|anger|joy|grief|shame>:<1-100>)"));

    private static readonly ConcurrentDictionary<string, Result<(string, int)>> EmotionRead = new(StringComparer.Ordinal);

    /// <summary>#1155: <c>stranger</c> (veio de outro mundo), <c>culture:&lt;id&gt;</c> ou <c>source:&lt;origem do poder&gt;</c>.</summary>
    public static Result<(PowerSubjectKind Kind, string Key, int Id)> Subject(string token) => Read(SubjectRead, token, static t => t.Split(':') switch
    {
        ["stranger"] => Result<(PowerSubjectKind, string, int)>.Ok((PowerSubjectKind.Stranger, "", 0)),
        ["culture", var id] when Whole(id, out int culture) => Result<(PowerSubjectKind, string, int)>.Ok((PowerSubjectKind.Culture, "", culture)),
        ["source", { Length: > 0 } source] => Result<(PowerSubjectKind, string, int)>.Ok((PowerSubjectKind.Source, source, 0)),
        _ => Result<(PowerSubjectKind, string, int)>.Fail($"token '{t}' inválido (use stranger, culture:<id> ou source:<origem do poder>)"),
    });

    private static readonly ConcurrentDictionary<string, Result<(PowerSubjectKind, string, int)>> SubjectRead = new(StringComparer.Ordinal);

    private static bool Whole(string text, out int value) =>
        int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value);
}
