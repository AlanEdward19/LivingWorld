namespace LivingWorld.Domain.Population;

/// <summary>#1444: o que se pede. <c>Line</c> é o limiar da necessidade na medida dela (dias de despensa, meses de atraso, emoção de 0 a 1, dano em milésimos, mágoa de 0 a 100);
/// <c>Relief</c>, o que a ajuda repõe (dias de comida, parte da emoção); <c>MinCare</c>, o afeto sem o qual não se pede; <c>CanClaim</c>, se dá para dizer que fez sem ter feito; <c>Pays</c>, se quem pede oferece moedas; <c>Low</c>, o convívio (0 a 100) abaixo do qual a solidão também conta.</summary>
public sealed record FavorKindRule(string Id, string Name, string Text, string Act, int Days, double Line, double Relief, double MinCare, bool CanClaim, bool Pays, int Low);

/// <summary>#1444: os pedidos entre moradores (<c>scenarios/catalog/favors.json</c>): a mesma regra para todos, quem o jogador conduz inclusive.</summary>
public sealed record FavorRules(
    IReadOnlyList<FavorKindRule> Kinds, int AskHour, int MaxAsked, int QuietDays, int PromiseDays, double LieShare, double LieSeen, double RewardShare, double HaggleFactor,
    int BrokenGrudge, int BrokenInfamy)
{
    /// <summary>Dias até poder pedir a mesma coisa outra vez, e dias em que a desculpa falsa ainda pode aparecer.</summary>
    public required int RetryDays { get; init; }
    public required int ExcuseDays { get; init; }

    /// <summary>O que o morador guarda para cada um dos seus antes de dar: dias de comida, e dias de comida em moedas.</summary>
    public required int KeepFoodDays { get; init; }
    public required int KeepCoinDays { get; init; }

    /// <summary>A vontade: a parte que vale mesmo sem afeto, o teto, quanto a recompensa puxa e quanto pesa ser dado à briga.</summary>
    public required double WillFloor { get; init; }
    public required double WillCap { get; init; }
    public required double RewardPull { get; init; }

    /// <summary>Quanto cansa ajudar quem nada devolve (0: nunca; 1: com a ajuda fresca na memória, não se ajuda de novo).</summary>
    public required double Weary { get; init; }
    public required double FightShare { get; init; }

    /// <summary>A parte da carteira até onde sobe a oferta de quem regateia.</summary>
    public required double HaggleCap { get; init; }

    /// <summary>A chance de o morador cumprir a cada dia: a de qualquer um e o que a responsabilidade soma.</summary>
    public required double DoChance { get; init; }
    public required double DoDuty { get; init; }

    /// <summary>Até quantas células se vê a pessoa; mais longe, o que se sabe é onde ela mora.</summary>
    public required int SightCells { get; init; }

    public FavorKindRule? Find(string id)
    {
        foreach (var kind in Kinds) if (kind.Id == id) return kind;
        return null;
    }
}

/// <summary>Os tipos de pedido que o motor sabe reconhecer numa necessidade real.</summary>
public static class FavorKinds
{
    public const string Food = "food", Debt = "debt", Sick = "sick", Loss = "loss", Fear = "fear", News = "news", Repair = "repair", Company = "company", Revenge = "revenge";
    public static readonly IReadOnlyList<string> All = [Food, Debt, Sick, Loss, Fear, News, Repair, Company, Revenge];
}
