using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Population.Presence;

/// <summary>Presença nas interações (#68): o que passa de uma pessoa a outra só passa com as duas no mesmo lugar, no fim de uma ida que
/// gasta tempo. Cada mecânica tem o seu bloco; bloco nulo = o de antes (sem encontro). O mundo sem regra nenhuma guarda nulo: fora do
/// snapshot e do hash.</summary>
public sealed record PresenceRules
{
    /// <summary>#202: a ajuda de água entre casas.</summary>
    public WaterAidRules? Water { get; init; }

    /// <summary>Alguma mecânica exige encontro.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Any => Water is not null;

    /// <summary>Todas as mecânicas que já têm encontro, com os números padrão.</summary>
    public static PresenceRules Default { get; } = new() { Water = new WaterAidRules() };

    public static Result<PresenceRules> Validate(PresenceRules rules)
    {
        if (rules.Water is { } water && water.Problem() is { } field)
            return Result<PresenceRules>.Fail($"Presence.Water.{field}");
        return Result<PresenceRules>.Ok(rules);
    }
}

/// <summary>A água que uma casa leva a outra (#202). A casa que não tem quem busque (só criança pequena, gente de cama, mãe de recém-nascido
/// até <see cref="RecentMotherDays"/> dias) e está abaixo de <see cref="AskBelowDays"/> dias de água vira um pedido a quem se importa: a
/// vontade é a de sempre (altruísmo × proximidade), menor com a distância e nula além de <see cref="MaxWalkHours"/> horas a pé. Quem aceita
/// tira do que passa de <see cref="ReserveDays"/> dias da própria casa, ou enche na fonte, e leva nas mãos até <see cref="ReliefDays"/> dias
/// da casa. A sede que aperta é um pedido urgente ao vizinho mais perto; sem saída dele em <see cref="UrgentPatienceHours"/> horas, ao
/// seguinte. O pedido que ninguém cumpre em <see cref="ExpireDays"/> dias acaba.</summary>
public sealed record WaterAidRules
{
    public int AskBelowDays { get; init; } = 2;
    public int ReliefDays { get; init; } = 7;
    public int ReserveDays { get; init; } = 3;
    public int MaxWalkHours { get; init; } = 3;
    public int RecentMotherDays { get; init; } = 30;
    public int UrgentPatienceHours { get; init; } = 2;
    public int ExpireDays { get; init; } = 3;

    /// <summary>O primeiro campo fora do intervalo, com o intervalo; nulo = tudo certo.</summary>
    internal string? Problem() =>
        AskBelowDays is < 1 or > 30 ? "AskBelowDays: inteiro de 1 a 30"
        : ReliefDays < AskBelowDays || ReliefDays > 60 ? "ReliefDays: de AskBelowDays a 60"
        : ReserveDays is < 0 or > 60 ? "ReserveDays: inteiro de 0 a 60"
        : MaxWalkHours is < 1 or > 48 ? "MaxWalkHours: inteiro de 1 a 48"
        : RecentMotherDays is < 0 or > 365 ? "RecentMotherDays: inteiro de 0 a 365"
        : UrgentPatienceHours is < 1 or > 24 ? "UrgentPatienceHours: inteiro de 1 a 24"
        : ExpireDays is < 1 or > 60 ? "ExpireDays: inteiro de 1 a 60"
        : null;
}
