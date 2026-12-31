using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Economy;

/// <summary>O socorro na carestia (#191): o celeiro que serve comida a quem não tem e o furto de comida com alvo plausível. Cada parte é
/// opcional; sem nenhuma, o mundo guarda nulo (fora do snapshot e do hash) e é o de antes.</summary>
public sealed record DearthRules
{
    public DearthKitchenRules? Kitchen { get; init; }
    public DearthTheftRules? Theft { get; init; }

    /// <summary>Alguma parte ligada.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Any => Kitchen is not null || Theft is not null;

    public static DearthRules Default { get; } = new() { Kitchen = new DearthKitchenRules(), Theft = new DearthTheftRules() };

    public static Result<DearthRules> Validate(DearthRules rules) =>
        (rules.Kitchen?.Problem() is { } k ? $"Dearth.Kitchen.{k}" : rules.Theft?.Problem() is { } t ? $"Dearth.Theft.{t}" : null) is { } field
            ? Result<DearthRules>.Fail(field) : Result<DearthRules>.Ok(rules);
}

/// <summary>A cozinha do celeiro. Abre quando o celeiro raciona a venda e tira das refeições no máximo <see cref="ShareOfRation"/> do que o
/// racionamento solta no dia, então o socorro nunca apressa o fim do grão; a semente do ano seguinte sai da conta antes. Serve, a qualquer
/// hora em que a fome chame, quem é de casa sem comida e sem como comprar, a até <see cref="MaxWalkHours"/> horas a pé. A pessoa come ali;
/// para casa vai só a refeição de quem não pode ir (<see cref="MealsForHousebound"/> por pessoa).</summary>
public sealed record DearthKitchenRules
{
    public double ShareOfRation { get; init; } = 0.8;
    public double MealsPerMouth { get; init; } = 2;
    public int MaxWalkHours { get; init; } = 3;
    public int MealsForHousebound { get; init; } = 1;

    /// <summary>Quando a panela não dá para todas as bocas, por estas horas ela é de quem está no rol do dia; o que sobrar é de quem vier.</summary>
    public int RollHours { get; init; } = 6;

    /// <summary>Na ceifa que não dá a semente toda e a mesa, a parte do grão cortado no dia que vira a comida de quem não tem o que comer, até a
    /// comida de um dia; o resto vai para a semente. Zero = primeiro a semente toda. Nulo = <see cref="DefaultTableShare"/>, e fica fora do JSON:
    /// o mundo gravado antes do campo reabre com o hash que tinha.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? TableShareOfReaping { get; init; }

    /// <summary>Metade para cada lado: escolha de projeto, sem fonte. A comparação com 0,25 e 0,75 está em <c>docs/domain/dearth-relief.md</c>.</summary>
    public const double DefaultTableShare = 0.5;

    [System.Text.Json.Serialization.JsonIgnore]
    public double TableShare => TableShareOfReaping ?? DefaultTableShare;

    /// <summary>#1206: refeições por boca e por dia que a mesa da cidade guarda até a próxima ceifa antes de semear, na fome (uma a cada poucos dias salva
    /// quase todos), até <see cref="TableShare"/> do grão que há. Nulo = <see cref="DefaultFastMeals"/>, e fica fora do JSON, como o campo acima.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? FastMealsPerMouth { get; init; }

    public const double DefaultFastMeals = 0.25;

    [System.Text.Json.Serialization.JsonIgnore]
    public double FastMeals => FastMealsPerMouth ?? DefaultFastMeals;

    /// <summary>O primeiro campo fora do intervalo, com o intervalo; nulo = tudo certo.</summary>
    public string? Problem() =>
        ShareOfRation is not (> 0 and <= 1) ? "ShareOfRation: maior que 0, até 1"
        : MealsPerMouth is not (> 0 and <= 10) ? "MealsPerMouth: maior que 0, até 10"
        : MaxWalkHours is < 1 or > 24 ? "MaxWalkHours: de 1 a 24"
        : MealsForHousebound is < 0 or > 5 ? "MealsForHousebound: de 0 a 5"
        : RollHours is < 0 or > 24 ? "RollHours: de 0 a 24"
        : TableShare is not (>= 0 and <= 1) ? "TableShareOfReaping: de 0 a 1"
        : FastMeals is not (>= 0 and <= 10) ? "FastMealsPerMouth: de 0 a 10" : null;
}

/// <summary>O furto de comida que compensa. Com a banca vazia, o ladrão olha as despensas que têm mais de <see cref="WorthDays"/> dias de comida
/// por morador e a comida que a cozinha do celeiro pôs para fora (com o ganho valendo <see cref="GranaryAppeal"/>, pelo risco de gente por perto), e escolhe pelo que se leva e
/// pela distância; a casa tão pobre quanto a dele não é alvo. Furtar de quem comeu do socorro nos últimos <see cref="ReliefMemoryDays"/> dias
/// pesa <see cref="ReliefTheftGravity"/> vezes no caso, e a mágoa vem mesmo de quem não confiava no ladrão.</summary>
public sealed record DearthTheftRules
{
    public double WorthDays { get; init; } = 3;
    public double GranaryAppeal { get; init; } = 0.5;

    /// <summary>Quantas refeições um furto alcança na cozinha: o que se apanha da panela com gente em volta, não a comida do dia.</summary>
    public int GranaryReach { get; init; } = 1;
    public int ReliefMemoryDays { get; init; } = 30;
    public double ReliefTheftGravity { get; init; } = 2;

    /// <summary>O primeiro campo fora do intervalo, com o intervalo; nulo = tudo certo.</summary>
    public string? Problem() =>
        WorthDays is not (>= 0 and <= 60) ? "WorthDays: de 0 a 60"
        : GranaryAppeal is not (>= 0 and <= 10) ? "GranaryAppeal: de 0 a 10"
        : GranaryReach is < 0 or > 100 ? "GranaryReach: de 0 a 100"
        : ReliefMemoryDays is < 0 or > 360 ? "ReliefMemoryDays: de 0 a 360"
        : ReliefTheftGravity is not (>= 1 and <= 10) ? "ReliefTheftGravity: de 1 a 10" : null;
}
