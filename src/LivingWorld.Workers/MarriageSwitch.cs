using System.Globalization;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Workers;

/// <summary>Medição do costume do casamento (#192), só para os relatórios: <c>LW_MARRIAGE</c> vazio = padrão (ligado); <c>off</c> =
/// desligado (o de antes); ou uma lista com vírgula do que tirar, uma coisa por braço: <c>-age</c> (idade usual), <c>-home</c> (casa
/// própria), <c>-setup</c> (enxoval), <c>-income</c> (renda), <c>-dowry</c>, <c>-single</c> (gosto pela vida a dois), <c>-service</c>.
/// <c>Campo=valor</c> troca um número (UsualAgeWomen, UsualAgeMen, AgeNormWeight, SetupMonths, DowryShare, TownDowryShare, SingleLifeWeight, LeanYearWeight, Leaning).</summary>
public static class MarriageSwitch
{
    public static FamilyRules? FamilyRules(FamilyRules? baseRules)
    {
        var raw = Environment.GetEnvironmentVariable("LW_MARRIAGE");
        if (string.IsNullOrWhiteSpace(raw)) return baseRules;
        var rules = baseRules ?? ScenarioRunner.DefaultFamilyRules;
        if (raw.Trim() == "off") return rules with { Marriage = null };
        var c = MarriageCustomRules.Default.Common;
        foreach (var key in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = key.Split('=');
            double v = pair.Length > 1 ? double.Parse(pair[1], CultureInfo.InvariantCulture) : 0;
            c = pair[0] switch
            {
                "-age" => c with { AgeNormWeight = 0 },
                "-home" => c with { OwnHome = false },
                "-setup" => c with { SetupMonths = 0 },
                "-income" => c with { Income = false },
                "-dowry" => c with { DowryShare = 0 },
                "-single" => c with { SingleLifeWeight = 0 },
                "-service" => c with { Service = null },
                "UsualAgeWomen" => c with { UsualAgeWomen = (int)v },
                "UsualAgeMen" => c with { UsualAgeMen = (int)v },
                "AgeNormWeight" => c with { AgeNormWeight = v },
                "SetupMonths" => c with { SetupMonths = v },
                "DowryShare" => c with { DowryShare = v },
                "TownDowryShare" => c with { TownDowryShare = v },
                "SingleLifeWeight" => c with { SingleLifeWeight = v },
                "LeanYearWeight" => c with { LeanYearWeight = v },
                "Leaning" => c with { Service = c.Service! with { Leaning = v } },
                _ => throw new ArgumentException($"LW_MARRIAGE: '{key}' desconhecido"),
            };
        }
        var custom = new MarriageCustomRules { Common = c };
        return custom.Validate() is { } error ? throw new ArgumentException(error) : rules with { Marriage = custom };
    }
}
