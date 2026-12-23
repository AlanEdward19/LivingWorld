using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Workers;

/// <summary>Medição da criança pequena com quem cuida dela (#201), só para os relatórios: <c>LW_SMALLCHILD</c> vazio = padrão; <c>off</c> =
/// desligado; <c>nocarry</c> = ninguém a leva; <c>nomilk</c> = mama de longe, como antes.</summary>
public static class SmallChildSwitch
{
    public static FamilyRules? FamilyRules(FamilyRules? baseRules)
    {
        var raw = Environment.GetEnvironmentVariable("LW_SMALLCHILD");
        if (string.IsNullOrWhiteSpace(raw)) return baseRules;
        var rules = baseRules ?? ScenarioRunner.DefaultFamilyRules;
        return raw.Trim() switch
        {
            "off" => rules with { SmallChild = null },
            "nocarry" => rules with { SmallChild = SmallChildRules.Default with { MaxPerCarrier = 0 } },
            "nomilk" => rules with { SmallChild = SmallChildRules.Default with { MilkNeedsPresence = false } },
            _ => throw new ArgumentException($"LW_SMALLCHILD: '{raw}' desconhecido"),
        };
    }
}
