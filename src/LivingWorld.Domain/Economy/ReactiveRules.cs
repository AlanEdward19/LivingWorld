namespace LivingWorld.Domain.Economy;

/// <summary>#170: salário, preço e quadro da oficina que reagem ao estado. Cada peça nula = como antes (tabela fixa).</summary>
public sealed record ReactiveRules
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WageRules? Wage { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CraftPriceRules? CraftPrice { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FoodDemandRules? FoodDemand { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LayoffRules? Layoff { get; init; }

    public static readonly ReactiveRules Default = new() { Wage = new(), CraftPrice = new(), FoodDemand = new(), Layoff = new() };

    /// <summary>Nulo se tudo cabe no domínio; senão a peça errada.</summary>
    public string? Invalid()
    {
        if (Wage is { } w && !(w.RaisePm is >= 0 and <= 1000 && w.CutPm is >= 0 and <= 1000 && w.FloorPm > 0 && w.CeilingPm >= w.FloorPm
            && w.SkillSpread is >= 0 and <= 2 && w.IdleShare >= 0 && w.OwnerMargin is >= 0 and < 1)) return "Wage";
        if (CraftPrice is { } p && !(p.Margin >= 0 && p.ScarcityMax >= 1 && p.MovePerWeek is > 0 and <= 1 && p.Undercut is >= 0 and < 1)) return "CraftPrice";
        if (FoodDemand is { } f && !(f.Elasticity is >= 0 and <= 2 && f.MinShare is > 0 and <= 1 && f.UsualDays > 0)) return "FoodDemand";
        if (Layoff is { } l && !(l.SlackMonths > 0)) return "Layoff";
        return null;
    }
}

/// <summary>O salário da oficina, em milésimos da tabela do ofício: sobe quando falta gente do ofício e a mão a mais rende mais do que
/// custa, cai devagar quando sobra gente ou o caixa não aguenta. Dentro da oficina, quem é mais hábil e combina mais ganha mais.</summary>
public sealed record WageRules
{
    /// <summary>Alta máxima por mês (milésimos da tabela), com falta de gente.</summary>
    public int RaisePm { get; init; } = 40;
    /// <summary>Queda máxima por mês: o salário é rígido para baixo (cai quatro vezes mais devagar do que sobe).</summary>
    public int CutPm { get; init; } = 10;
    public int FloorPm { get; init; } = 800;
    public int CeilingPm { get; init; } = 1600;
    /// <summary>Quanto a diferença de rendimento (habilidade × gosto) em relação à média da oficina entra no salário: 0 = todos iguais,
    /// 1 = na proporção do que rende. A folha da oficina não muda.</summary>
    public double SkillSpread { get; init; } = 0.6;
    /// <summary>Gente do ofício sem emprego na cidade, como fração do quadro, a partir da qual o salário cede.</summary>
    public double IdleShare { get; init; } = 0.10;
    /// <summary>Parte da venda que fica com a oficina (dono, material, mês ruim) antes de virar salário.</summary>
    public double OwnerMargin { get; init; } = 0.10;
}

/// <summary>O preço do que se faz por encomenda (ferramenta): o custo de fazer (a folha da oficina repartida pelo que a cidade compra por
/// mês), a margem do mestre, a encomenda sem estoque que a cubra e o concorrente mais barato da cidade.</summary>
public sealed record CraftPriceRules
{
    public double Margin { get; init; } = 0.25;
    /// <summary>Até quanto o preço passa do custo com a encomenda toda por atender.</summary>
    public double ScarcityMax { get; init; } = 2.0;
    /// <summary>Quanto do caminho até o preço pretendido o mestre anda por semana.</summary>
    public double MovePerWeek { get; init; } = 0.10;
    /// <summary>Quanto abaixo do concorrente mais barato (com estoque) ele tenta ficar, nunca abaixo do custo.</summary>
    public double Undercut { get; init; } = 0.05;
}

/// <summary>A compra de comida reage ao preço: com o pão acima do preço de costume da venda a casa compra menos dias, na proporção
/// (costume ÷ preço)^<see cref="Elasticity"/>; quem tem despensa a gasta antes.</summary>
public sealed record FoodDemandRules
{
    public double Elasticity { get; init; } = 0.4;
    /// <summary>A menor parte da compra de sempre que a casa ainda leva.</summary>
    public double MinShare { get; init; } = 0.4;
    /// <summary>Em quantos dias o preço novo vira costume.</summary>
    public int UsualDays { get; init; } = 360;
}

/// <summary>A oficina por encomenda que encolhe solta a mão que não paga, da última contratada para a primeira, depois de
/// <see cref="SlackMonths"/> meses seguidos de folga; nunca o dono, nunca a última mão.</summary>
public sealed record LayoffRules
{
    public int SlackMonths { get; init; } = 2;
}
