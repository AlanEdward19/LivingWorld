using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>#1158: o que usar (ou só portar) um poder faz com o corpo. Tudo é dado; poder sem o bloco não cobra nada além dos <c>Costs</c>.</summary>
/// <param name="StrainPerUse">O esforço que cada uso soma.</param>
/// <param name="RestPerHour">Quanto esforço passa por hora.</param>
/// <param name="CostPercentPerStrain">Quanto cada ponto de esforço encarece os custos (%).</param>
/// <param name="HealthPerMissing">Quanta saúde cobre cada ponto que falta para pagar; 0 = sem ter com que pagar, não sai.</param>
/// <param name="WearPerDay">Quanta saúde máxima portar o poder tira por dia, com ou sem uso.</param>
/// <param name="Harms">O que um uso pode fazer ao corpo.</param>
public sealed record PowerTollDescriptor(
    double StrainPerUse, double RestPerHour, double CostPercentPerStrain, double HealthPerMissing, double WearPerDay, IReadOnlyList<PowerHarmRule> Harms)
{
    /// <summary>Quantos danos um poder pode ter: a chance de morrer é contada em todas as combinações deles.</summary>
    public const int MaxHarms = 12;

    /// <summary>O esforço muda alguma coisa? Senão ninguém o guarda.</summary>
    [JsonIgnore] public bool Tires => StrainPerUse > 0 && (CostPercentPerStrain > 0 || Harms.Any(h => h.AboveStrain > 0));
}

/// <summary>#1158: um dano possível a cada uso.</summary>
/// <param name="Harm"><c>wound:&lt;n&gt;</c> (saúde, sara como qualquer ferida), <c>health:&lt;n&gt;</c> (saúde máxima), <c>sight:&lt;%&gt;</c>,
/// <c>hearing:&lt;%&gt;</c> ou <c>age:&lt;anos&gt;</c>.</param>
/// <param name="Chance">A chance por uso (0 a 1).</param>
/// <param name="AboveStrain">Só com pelo menos este esforço acumulado.</param>
/// <param name="Overdrawn">Só quando a saúde cobriu o que faltava.</param>
/// <param name="CareDays">Em quantos dias de cuidado em casa sara; 0 = nunca. Só para o dano que fica.</param>
public sealed record PowerHarmRule(string Harm, double Chance, double AboveStrain, bool Overdrawn, double CareDays);

/// <summary>#1158: o esforço acumulado num poder, em milésimos no instante <see cref="AtMs"/>; lido por conta dali em diante.</summary>
public sealed record PowerStrain(string PowerId, long Milli, long AtMs);
