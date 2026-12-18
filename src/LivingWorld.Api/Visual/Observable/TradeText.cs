using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities.Queries;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#449 (AD-348): o ofício como se diz da pessoa, com a concordância de gênero do português ("lavradora", "artesã",
/// "ferreira", "camponesa"), e a linha da troca guardada pelo motor: "ex-artesão, lavrador desde o dia 3 do mês 2 do ano 6" (o ano 5 do motor: o 6º ano, #557). Só
/// apresentação: o motor guarda ids e o tick; os nomes vêm do período.</summary>
public static class TradeText
{
    // formas que a regra da terminação não acerta (ladrão → ladra, não "ladrã")
    private static readonly IReadOnlyDictionary<string, string> Irregular = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["ladrão"] = "ladra",
        ["patrão"] = "patroa",
        ["peão"] = "peoa",
        ["barão"] = "baronesa",
        ["sacerdote"] = "sacerdotisa",
        ["monge"] = "monja",
        ["rei"] = "rainha",
        ["abade"] = "abadessa",
        ["conde"] = "condessa",
        ["duque"] = "duquesa",
        ["príncipe"] = "princesa",
        ["plebeu"] = "plebeia",
        ["judeu"] = "judia",
    };

    /// <summary>O nome do ofício em minúscula, no gênero da pessoa (só a primeira palavra concorda: "mestre de obras" fica).</summary>
    public static string For(string name, Sex sex)
    {
        string lower = name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
        if (sex != Sex.Female || lower.Length == 0) return lower;
        int cut = lower.IndexOf(' ');
        string head = cut < 0 ? lower : lower[..cut], tail = cut < 0 ? "" : lower[cut..];
        return Feminine(head) + tail;
    }

    /// <summary>#534: o nome como o período o escreve, na forma feminina pela concordância (a inicial fica): só para o período que não
    /// declara <c>NameFemale</c> (cadastro antigo do operador); os períodos do jogo escrevem a forma no dado.</summary>
    public static string FeminineName(string name)
    {
        if (name.Length == 0) return name;
        int cut = name.IndexOf(' ');
        string head = cut < 0 ? name : name[..cut], tail = cut < 0 ? "" : name[cut..];
        string female = Feminine(char.ToLowerInvariant(head[0]) + head[1..]);
        return (char.IsUpper(head[0]) ? char.ToUpperInvariant(female[0]) + female[1..] : female) + tail;
    }

    /// <summary>"ex-artesã, lavradora desde o dia 3 do mês 2 do ano 6"; ofício sem nome no período vira "ofício nº N".</summary>
    public static string Summary(Sex sex, string? previous, string? current, int currentId, NpcTradeHistoryDto trade) =>
        $"ex-{For(previous ?? $"ofício nº {trade.PreviousProfessionId}", sex)}, {For(current ?? $"ofício nº {currentId}", sex)} "
        + $"desde o dia {trade.Day} do mês {trade.Month} do ano {CalendarText.ShownYear(trade.Year)}"; // #557: o ano a partir de 1

    private static string Feminine(string word)
    {
        if (Irregular.TryGetValue(word, out var irregular)) return irregular;
        if (word.EndsWith("ão", StringComparison.Ordinal)) return word[..^2] + "ã";
        if (word.EndsWith("or", StringComparison.Ordinal)) return word + "a";
        if (word.EndsWith("ês", StringComparison.Ordinal)) return word[..^2] + "esa";
        if (word.EndsWith('o')) return word[..^1] + "a";
        return word;
    }
}
