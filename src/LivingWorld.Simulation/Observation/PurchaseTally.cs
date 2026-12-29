namespace LivingWorld.Simulation.Observation;

/// <summary>Contagem da compra de comida e água (AD-148): por que se vai ao mercado e por que a ida traz pouco. Só para a sonda
/// <c>provision-trace</c> e os relatórios; nenhum sistema decide por ela, e o hash não a vê.</summary>
public sealed class PurchaseTally
{
    // de onde veio a decisão de ir comprar
    public long BuyByUtility, BuyByRestock;

    // tentativas no mercado
    public long Attempts, AttemptsNothingBought;

    // comida: o que impediu ou cortou a compra
    public long FoodNoMoney, FoodTargetMet, FoodWalletCapped, FoodCargoCut, FoodStockShort, FoodBought, FoodUnits, FoodWantedUnits;
    /// <summary>#163: moeda que os impacientes gastaram no dia do pagamento.</summary>
    public long PaydaySplurge;
    /// <summary>#150: lições do próprio ofício que a gente pagou.</summary>
    public long Training;
    public long FoodPantryUnitsBefore, FoodPantryMembers, MarketFoodAtShort;

    // água
    public long WaterFromWell, WaterBought, WaterUnits, WaterStockShort;

    // AD-148: idas de reposição que a casa não fez (outra pessoa da casa já foi; no turno, com despensa para ele)
    public long SkippedHouseholdCovered, SkippedDuringWork, SkippedWeather; // SkippedWeather: AD-180, a ida adiada pelo mau tempo

    // AD-149: comida e água tiradas do estoque da oficina como ração (o lavrador come da venda da fazenda), longe de casa ou não
    public long FoodRations, WaterRations, FoodRationsAway;

    // AD-151: a refeição do empregador na caderneta (moeda): lançada, descontada do salário, paga em espécie pela oficina (o que o
    // líquido do mês não cobre), cobrada da carteira de quem saiu, perdoada (morreu ou saiu sem moeda) e negadas (ofício sem salário)
    public long BoardCharged, BoardWithheld, BoardInKind, BoardCollected, BoardForgiven, BoardRefused;

    // AD-182 (08c item 151): primeiros filhos que o adiamento pelos meios tirou, em milésimos de concepção esperada por ciclo
    // (soma de chance × (1 − prontidão))
    public long FirstBirthHeldBackMilli;

    // AD-182 (08c item 148): compras de comida cortadas à ração da carestia
    public long FoodDearthCapped;

    // #168: a circulação da moeda — ferro vendido às casas, minério cavado, grão pago como salário, a cidade cobrindo a fazenda e a partilha
    public long HomeWaresUnits, HomeWaresCoin, OreDug, WageKindUnits, FarmTopUps, FarmTopUpCoin, CommonsSharedCoin, GranariesRenewed;

    // #168: a moeda que saiu do mundo com quem partiu sem deixar parente, na hora em que o arquivo frio guarda a ficha dele
    public long ArchivedCoin;

    // Diagnóstico da hora de trabalho (só a sonda liga): o empregado na hora da rotina de trabalho, o que a decisão fez dela
    public static bool Diagnose;
    public long[] UrgentAtWork = new long[16];
    public long NonUrgentAtWork, RestockAtWork, MoodAtWork, PerceptionAtWork, DevelopmentAtWork, SickAtWork, CareAtWork;

    public PurchaseTally Copy()
    {
        var c = (PurchaseTally)MemberwiseClone();
        c.UrgentAtWork = (long[])UrgentAtWork.Clone();
        return c;
    }
}
