namespace LivingWorld.Domain.Population;

/// <summary>#1444: o que se pede. <c>Line</c> é o limiar da necessidade na medida dela (dias de despensa, meses de atraso, emoção de 0 a 1, dano em milésimos, mágoa de 0 a 100);
/// <c>Relief</c>, o que a ajuda repõe (dias de comida, parte da emoção); <c>MinCare</c>, o afeto sem o qual não se pede; <c>CanClaim</c>, se dá para dizer que fez sem ter feito; <c>Pays</c>, se quem pede oferece moedas; <c>Low</c>, o convívio (0 a 100) abaixo do qual a solidão também conta.</summary>
public sealed record FavorKindRule(string Id, string Name, string Text, string Act, int Days, double Line, double Relief, double MinCare, bool CanClaim, bool Pays, int Low);

/// <summary>#1444: os pedidos entre moradores (<c>scenarios/catalog/favors.json</c>): a mesma regra para todos, quem o jogador conduz inclusive.</summary>
public sealed record FavorRules(
    IReadOnlyList<FavorKindRule> Kinds, int AskHour, int MaxAsked, int QuietDays, int PromiseDays, double LieShare, double LieSeen, double RewardShare, double HaggleFactor,
    int BrokenGrudge, int BrokenInfamy)
{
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
