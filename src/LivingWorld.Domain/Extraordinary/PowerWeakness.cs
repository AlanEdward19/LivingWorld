using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>#1155: o que um tipo que enfraquece faz com quem é vulnerável a ele (<c>IntrinsicVulnerabilities</c>). Tipo sem regra cala todos os poderes
/// enquanto está perto. Os números valem com o efeito inteiro: a distância e a dose dizem quanto dele há agora.</summary>
/// <param name="CutPercent">Quanto corta dos poderes (0 a 100).</param>
/// <param name="Powers">Os poderes que corta; vazio = todos.</param>
/// <param name="AfterSeconds">Por quanto tempo o efeito segue depois do contato.</param>
/// <param name="FullWithinM">Até onde o efeito é inteiro; dali cai em linha reta até nada no alcance do emissor. Nulo = inteiro no alcance todo.</param>
/// <param name="FullDoseSeconds">Quanto contato leva até o efeito inteiro; 0 = já o tem.</param>
/// <param name="HealthPerHour">Quanta saúde tira; pode matar.</param>
/// <param name="Trait">Quanto desvia um traço da pessoa: <c>&lt;traço&gt;:&lt;±n&gt;</c>.</param>
/// <param name="Emotion">A emoção que sustenta: <c>&lt;emoção&gt;:&lt;1-100&gt;</c>.</param>
/// <param name="Form">A forma em que põe a pessoa, com a dose completa.</param>
/// <param name="ActsOn">Em quem age (basta um): <c>stranger</c>, <c>culture:&lt;id&gt;</c> ou <c>source:&lt;origem do poder&gt;</c>; vazio = todos.</param>
/// <param name="Damage">Os tipos de dano que valem como contato.</param>
/// <param name="Sources">As origens de poder (<c>Source</c>) cujo dano vale como contato.</param>
/// <param name="BlockedBy">O que barra: <c>box:&lt;material&gt;:&lt;parede mm&gt;</c> ou <c>wall:&lt;stone|wood&gt;</c>.</param>
public sealed record PowerWeaknessRule(
    string Type, double CutPercent, IReadOnlyList<string> Powers, double AfterSeconds, double? FullWithinM, double FullDoseSeconds,
    double HealthPerHour, string? Trait, string? Emotion, string? Form, IReadOnlyList<string> ActsOn, IReadOnlyList<string> Damage,
    IReadOnlyList<string> Sources, IReadOnlyList<string> BlockedBy)
{
    /// <summary>Como se somam os cortes de mais de uma fraqueza no mesmo poder: vale o maior, somam-se, ou cada um corta do que o outro deixou.</summary>
    public const string Strongest = "strongest", Add = "add", Multiply = "multiply";
}

/// <summary>#1155: uma fraqueza agindo agora num portador. A dose e a saúde perdida são acertadas em <see cref="AtMs"/> e lidas por conta dali em
/// diante: nada roda por tick.</summary>
/// <param name="StrengthPm">Quanto do efeito há (milésimos).</param>
public readonly record struct PowerWeakened(string Type, int StrengthPm, long AtMs)
{
    /// <summary>Quão perto está (milésimos, 1000 = o efeito inteiro da distância); 0 = sem contato.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int NearPm { get; init; }

    /// <summary>O contato acumulado, pesado pela proximidade.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long DoseMs { get; init; }

    /// <summary>Sem contato: até quando o efeito segue.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long UntilMs { get; init; }

    /// <summary>A saúde a perder que ainda não fechou um ponto (milionésimos).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long HurtMicro { get; init; }

    /// <summary>O traço desviado e quanto o foi de fato: é o que volta quando o efeito acaba.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Trait { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int TraitShift { get; init; }

    /// <summary>A forma em que ele pôs a pessoa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? FormId { get; init; }

    /// <summary>Quem estava perto já viu.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Shown { get; init; }
}
