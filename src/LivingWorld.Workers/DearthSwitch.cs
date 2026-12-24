using System.Globalization;
using LivingWorld.Domain.Economy;

namespace LivingWorld.Workers;

/// <summary>Medição do socorro na carestia (#191), só para os relatórios: <c>LW_DEARTH</c> vazio = o padrão do cenário; <c>on</c> = tudo ligado;
/// <c>off</c> = nada; <c>kitchen</c> e <c>theft</c> ligam só a cozinha do celeiro ou só o alvo que compensa. Depois da vírgula, números trocados:
/// <c>share=x</c> (fatia da ração), <c>meals=x</c> (refeições por boca), <c>home=n</c> (refeições levadas
/// a cada um que não pode ir), <c>worth=x</c> (dias que fazem uma despensa valer o furto).</summary>
public static class DearthSwitch
{
    public static DearthRules? Rules()
    {
        if (Environment.GetEnvironmentVariable("LW_DEARTH") is not { Length: > 0 } raw) return null;
        var parts = raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        double Number(string key, double fallback) =>
            parts.FirstOrDefault(p => p.StartsWith(key + "=", StringComparison.Ordinal)) is { } p
                ? double.Parse(p[(key.Length + 1)..], CultureInfo.InvariantCulture) : fallback;
        var kitchen = new DearthKitchenRules();
        kitchen = kitchen with
        {
            ShareOfRation = Number("share", kitchen.ShareOfRation),
            MealsPerMouth = Number("meals", kitchen.MealsPerMouth),
            MealsForHousebound = (int)Number("home", kitchen.MealsForHousebound)
        };
        var theft = new DearthTheftRules();
        theft = theft with { WorthDays = Number("worth", theft.WorthDays) };
        return parts[0] switch
        {
            "on" => new DearthRules { Kitchen = kitchen, Theft = theft },
            "kitchen" => new DearthRules { Kitchen = kitchen },
            "theft" => new DearthRules { Theft = theft },
            _ => new DearthRules(),
        };
    }
}
