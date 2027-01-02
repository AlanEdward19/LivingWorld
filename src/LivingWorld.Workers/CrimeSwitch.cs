using LivingWorld.Domain.Crime;

namespace LivingWorld.Workers;

/// <summary>Medição do crime contra a pessoa (AD-154), só para os relatórios: <c>LW_CRIME_OFF</c> com vírgulas tira a chave
/// de cada crime (<c>domestic</c>, <c>kidnap</c>, <c>sexual</c>) para isolar o efeito de cada um; <c>flog</c> tira o açoite,
/// <c>court</c> a corte como gente e a pena proporcional (#165), <c>journey</c>, <c>aftermath</c>, <c>ransom</c> e <c>danger</c> as partes da #164 e <c>guard=x</c> quantos guardas por 100 moradores;
/// <c>banish</c> o banimento do ladrão reincidente e <c>domestic=x</c> multiplica a chance da doméstica (AD-163). Vazio = padrão.</summary>
public static class CrimeSwitch
{
    public static CrimeRules? CrimeRules()
    {
        var keys = (Environment.GetEnvironmentVariable("LW_CRIME_OFF") ?? "")
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (Ad191.Off) keys.Add("customary"); // AD-191
        if (keys.Count == 0) return null;
        var rules = Domain.Crime.CrimeRules.Default;
        if (keys.Contains("domestic")) rules = rules with { Domestic = null };
        if (keys.FirstOrDefault(k => k.StartsWith("mercy=", StringComparison.Ordinal)) is { } mercy) // AD-191: clemência até n condenações
            rules = rules with { Justice = rules.Justice with { CustomaryMercyConvictions = int.Parse(mercy["mercy=".Length..], System.Globalization.CultureInfo.InvariantCulture) } };
        if (keys.Contains("customary")) rules = rules with { Justice = rules.Justice with { CustomaryValue = false } }; // AD-191
        if (keys.Contains("kidnap")) rules = rules with { Kidnapping = null };
        if (keys.Contains("sexual")) rules = rules with { SexualViolence = null };
        // AD-163 (08b item 80): sem o castigo no corpo (açoite) e sem banir o ladrão grave reincidente
        if (keys.Contains("flog")) rules = rules with { Justice = rules.Justice with { CorporalHarm = 0 } };
        if (keys.Contains("banish")) rules = rules with { Justice = rules.Justice with { BanishAfterConvictions = int.MaxValue } };
        // AD-163 (correções #12): fator na chance anual da violência doméstica, `domestic=x`
        if (keys.FirstOrDefault(k => k.StartsWith("domestic=", StringComparison.Ordinal)) is { } dv && rules.Domestic is { } d)
            rules = rules with { Domestic = d with { PerYear = d.PerYear * double.Parse(dv["domestic=".Length..], System.Globalization.CultureInfo.InvariantCulture) } };
        if (keys.Contains("court")) rules = rules with { Court = null }; // #165
        if (keys.FirstOrDefault(k => k.StartsWith("guard=", StringComparison.Ordinal)) is { } guard && rules.Court is { } court)
            rules = rules with { Court = court with { GuardsPerHundred = double.Parse(guard["guard=".Length..], System.Globalization.CultureInfo.InvariantCulture) } };
        // #164: cada parte do deslocamento e das consequências
        if (keys.Contains("journey")) rules = rules with { Journey = null };
        if (keys.Contains("aftermath")) rules = rules with { Aftermath = null };
        if (keys.Contains("ransom")) rules = rules with { RansomTalks = null };
        if (keys.Contains("danger")) rules = rules with { Danger = null };
        // #1436: liga a gestação interrompida e o infanticídio, com o costume dado (tolerated, shameful, crime) ou os padrões
        if (keys.FirstOrDefault(k => k.StartsWith("+refused", StringComparison.Ordinal)) is { } refused)
        {
            var birth = new RefusedBirthRules();
            if (refused.Split('=') is [_, var name]) birth = birth with { EndingNorm = Enum.Parse<RefusedBirthNorm>(name, true), InfanticideNorm = Enum.Parse<RefusedBirthNorm>(name, true) };
            rules = rules with { RefusedBirth = birth };
        }
        return rules;
    }
}
