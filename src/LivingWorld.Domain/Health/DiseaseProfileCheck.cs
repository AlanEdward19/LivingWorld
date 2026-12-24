using System.Globalization;
using LivingWorld.Domain.Population.Body;

namespace LivingWorld.Domain.Health;

/// <summary>Os limites de um perfil de doença, os mesmos para o cenário, o console e o "e se" (#166).</summary>
public static class DiseaseProfileCheck
{
    private const int MaxDays = 36_000;

    /// <summary>Nulo = coerente; senão "Campo: motivo".</summary>
    public static string? Validate(DiseaseProfile p)
    {
        if (p.Name?.Contains('|') == true) return "Name: não pode ter '|'"; // o separador do registro: deslocaria a cidade e as pessoas do acontecimento
        if (!Unit(p.ContagionPerContactDay)) return "ContagionPerContactDay: fora de [0,1]";
        if (!Unit(p.Lethality)) return "Lethality: fora de [0,1]";
        if (p.DurationDays is < 1 or > MaxDays) return "DurationDays: deve ser >= 1";
        if (p.ImmunityDays < 0) return "ImmunityDays: não pode ser negativo";
        if (!Enum.IsDefined(p.Route)) return "Route: via desconhecida";
        foreach (var (name, days) in new[]
        {
            (nameof(p.IncubationDays), p.IncubationDays), (nameof(p.IncubationJitterDays), p.IncubationJitterDays),
            (nameof(p.ContagiousBeforeOnsetDays), p.ContagiousBeforeOnsetDays), (nameof(p.ContagiousDays), p.ContagiousDays ?? 0),
        })
            if (days is < 0 or > MaxDays) return $"{name}: fora de [0,{MaxDays}]";
        foreach (var (name, value) in new[]
        {
            (nameof(p.HouseholdContagionPerDay), p.HouseholdContagionPerDay ?? 0), (nameof(p.CrewContagionPerDay), p.CrewContagionPerDay ?? 0),
            (nameof(p.CommunityContagionPerContact), p.CommunityContagionPerContact ?? 0), (nameof(p.BedriddenShare), p.BedriddenShare),
            (nameof(p.MildSeverity), p.MildSeverity), (nameof(p.LethalityReductionAtFullCare), p.LethalityReductionAtFullCare),
            (nameof(p.DurationReductionAtFullCare), p.DurationReductionAtFullCare), (nameof(p.SequelaChance), p.SequelaChance), (nameof(p.Avoidance), p.Avoidance),
        })
            if (!Unit(value)) return $"{name}: fora de [0,1]";
        foreach (var (name, value, max) in new[]
        {
            (nameof(p.ImportAnnualChance), p.ImportAnnualChance ?? 0, 360.0), (nameof(p.HealthPenalty), p.HealthPenalty, 100.0),
            (nameof(p.MalnutritionLethalityFactor), p.MalnutritionLethalityFactor, 100.0), (nameof(p.SequelaFrailtyYears), p.SequelaFrailtyYears, 100.0),
        })
            if (!(value >= 0 && value <= max)) return $"{name}: fora de [0,{max.ToString(CultureInfo.InvariantCulture)}]";
        if (!(p.ColdSensitivityPerC is >= -1 and <= 1)) return $"{nameof(p.ColdSensitivityPerC)}: fora de [-1,1]";
        if (p.SeasonByMonth is { } season && (season.Count != 12 || season.Any(v => !(v >= 0) || !double.IsFinite(v))))
            return $"{nameof(p.SeasonByMonth)}: precisa de 12 valores >= 0";
        return Curve(nameof(p.EnvironmentalIncidenceByAge), p.EnvironmentalIncidenceByAge, 360)
            ?? Curve(nameof(p.LethalityByAge), p.LethalityByAge, 1000) ?? Curve(nameof(p.FounderImmunityByAge), p.FounderImmunityByAge, 1);
    }

    /// <summary>Curva por idade: ao menos um ponto, idades em ordem crescente e valores de 0 a <paramref name="max"/>.</summary>
    public static string? Curve(string name, AgeCurve? curve, double max)
    {
        if (curve is null) return null;
        if (curve.Points is not { Count: > 0 } points) return $"{name}: precisa de ao menos um ponto";
        for (int i = 0; i < points.Count; i++)
        {
            if (!(points[i].Value >= 0 && points[i].Value <= max)) return $"{name}: valor fora de [0,{max.ToString(CultureInfo.InvariantCulture)}]";
            if (!double.IsFinite(points[i].Age) || (i > 0 && points[i].Age <= points[i - 1].Age)) return $"{name}: idades em ordem crescente";
        }

        return null;
    }

    private static bool Unit(double value) => value is >= 0 and <= 1;
}
