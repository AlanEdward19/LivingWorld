using System.Globalization;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Workers;

/// <summary>Medição da criação e do parentesco (#173), só para os relatórios: <c>LW_KIN</c> vazio = padrão; <c>off</c> = desligado; ou lista
/// com vírgula: <c>-serve</c> (servir antes dos 15), <c>-teach</c>, <c>-social</c> (pai pelo casamento), <c>-inbreeding</c>,
/// <c>-shelter</c>, <c>-founding</c>, <c>ServeFromAge=n</c>, <c>InbreedingVitalityLoss=n</c>, <c>AffairPerYear=n</c>.</summary>
public static class KinSwitch
{
    public static FamilyRules? FamilyRules(FamilyRules? baseRules)
    {
        var raw = Environment.GetEnvironmentVariable("LW_KIN");
        if (string.IsNullOrWhiteSpace(raw)) return baseRules;
        var rules = baseRules ?? ScenarioRunner.DefaultFamilyRules;
        if (raw.Trim() == "off") return rules with { Kin = null };
        var kin = KinRules.Default;
        foreach (var key in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = key.Split('=');
            double v = pair.Length > 1 ? double.Parse(pair[1], CultureInfo.InvariantCulture) : 0;
            kin = pair[0] switch
            {
                "-serve" => kin with { ServeFromAge = 15 },
                "-teach" => kin with { ServiceTeaches = false },
                "-social" => kin with { HusbandIsFather = false, RearingYearsToBeFather = 30, AbsentFatherPressure = 0 },
                "-inbreeding" => kin with { InbreedingVitalityLoss = 0 },
                "-shelter" => kin with { AbandonmentFindsShelter = false },
                "-founding" => kin with { FoundingFamilies = 0, FoundingPeople = 1 },
                "ServeFromAge" => kin with { ServeFromAge = (int)v },
                "AffairPerYear" => kin with { AffairPerYear = v },
                "InbreedingVitalityLoss" => kin with { InbreedingVitalityLoss = v },
                _ => throw new ArgumentException($"LW_KIN: '{key}' desconhecido"),
            };
        }
        return kin.Validate() is { } error ? throw new ArgumentException(error) : rules with { Kin = kin };
    }
}
