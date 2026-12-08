using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#298: uma ida ao mercado (a grande da semana ou a rápida): abaixo de <c>BelowDays</c> dias de comida por morador (ou, na rápida, de <c>FreshBelowDays</c> dias de comida fresca), a casa
/// vai e compra até <c>TargetDays</c> dias; a grande também vai a cada <c>EveryDays</c> dias desde a última. <c>FreshOnly</c>: a ida rápida traz só o perecível (pão, leite, verdura). <c>StayMin</c>:
/// o tempo no mercado.</summary>
public sealed record GroceryRun(double BelowDays, double TargetDays, int StayMin, double EveryDays = 0, double FreshBelowDays = 0, bool FreshOnly = false);

/// <summary>#298: as compras de comida da casa em dado (<c>Shopping.groceries</c>). <c>Resource</c>: o alimento da lista (o do mercado); <c>MealResource</c>: a refeição pronta, que conta como
/// comida da casa; <c>PerMemberPerDay</c>: quanto um morador come por dia (a conta da lista). <c>LocationType</c>: o tipo de lugar que vende (o mercado). <c>Big</c> e <c>TopUp</c>: as duas idas.
/// <c>WalkMin</c>: a caminhada sem rota; <c>SlackMin</c>: a folga antes do turno; <c>MinAgeYears</c>: quem vai; <c>LeaveHungerAbove</c>: com fome abaixo disso e comida em casa, come antes de sair;
/// <c>RetryMin</c>: de quanto em quanto tempo a casa que precisa ir olha de novo. <c>WaitRain</c> (#362): com chuva na porta, a casa que ainda tem comida espera a chuva passar.</summary>
public sealed record GroceryRules(
    int Resource, int MealResource, double PerMemberPerDay, int LocationType, GroceryRun Big, GroceryRun TopUp,
    int WalkMin = 10, int SlackMin = 30, int MinAgeYears = 16, double LeaveHungerAbove = 40, int RetryMin = 30,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GroceryDelivery? Delivery = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GroceryRainWait? WaitRain = null);

/// <summary>#362 (AD-299): a ida ao mercado espera a chuva (<c>groceries.waitRain</c>): chovendo na porta, a casa com ao menos <c>AboveDays</c> dias de comida e <c>FreshAboveDays</c> dias de fresco
/// fora do freezer não sai (olha de novo a cada <c>retryMin</c>); abaixo disso a comida acabou de verdade e vai mesmo na chuva. Vale para o NPC e para a sugestão do jogador, que ainda pode ir.</summary>
public sealed record GroceryRainWait(double AboveDays, double FreshAboveDays);

/// <summary>#298: a entrega do mercado em casa (<c>groceries.delivery</c>): quem está de cama pela doença, ou não tem como ir, e vê a casa com menos de <c>BelowDays</c> dias de comida pede pelo
/// telefone; paga a lista e a taxa <c>Fee</c> e a compra chega <c>Hours</c> depois.</summary>
public sealed record GroceryDelivery(long Fee, double Hours, double BelowDays);

/// <summary>#298 (da #321): a entrega do fornecedor numa loja (<c>Shopping.supply</c>): a cada <c>EveryDays</c> dias, na hora <c>Hour</c>, a loja do tipo <c>LocationType</c> recebe o
/// <c>Resource</c> até ficar com <c>Keep</c> unidades e paga <c>UnitCost</c> por unidade do caixa (o fornecedor é de fora do mapa: a moeda sai, a mercadoria entra). Sem caixa, recebe o que paga.</summary>
public sealed record SupplyRule(int LocationType, int Resource, long Keep, double EveryDays, long UnitCost, int Hour = 6);

/// <summary>#298: a água da torneira (<c>Shopping.tap</c>): a caixa d'água da casa enche da rede até <c>KeepPerMember</c> unidades por morador a cada hora (a água do sandbox não se compra no mercado).</summary>
public sealed record TapRule(int Resource, long KeepPerMember);

/// <summary>#298 (AD-279): o bloco <c>Shopping</c> do catálogo: as compras de comida da casa, a entrega dos fornecedores nas lojas e a torneira. Sem o bloco, nada disso roda (a casa do cenário
/// antigo continua indo à banca pelo caminho da vila, AD-148).</summary>
public sealed record ShoppingRules(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GroceryRules? Groceries,
    IReadOnlyList<SupplyRule> Supply,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TapRule? Tap = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null);
