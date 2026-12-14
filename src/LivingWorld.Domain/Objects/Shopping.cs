using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#298: uma ida ao mercado (a grande da semana ou a rápida): abaixo de <c>BelowDays</c> dias de comida por morador (ou, na rápida, de <c>FreshBelowDays</c> dias de comida fresca), a casa
/// vai e compra até <c>TargetDays</c> dias; a grande também vai a cada <c>EveryDays</c> dias desde a última. <c>FreshOnly</c>: a ida rápida traz só o perecível (pão, leite, verdura). <c>StayMin</c>:
/// o tempo no mercado. <c>MinGapDays</c> (#382): a rápida só pelo fresco não sai antes desses dias desde a volta da última ida (quem tem comida em casa come o que tem até lá; 0 = sem espera).</summary>
public sealed record GroceryRun(double BelowDays, double TargetDays, int StayMin, double EveryDays = 0, double FreshBelowDays = 0, bool FreshOnly = false, double MinGapDays = 0);

/// <summary>#298: as compras de comida da casa em dado (<c>Shopping.groceries</c>). <c>Resource</c>: o alimento da lista (o do mercado); <c>MealResource</c>: a refeição pronta, que conta como
/// comida da casa; <c>PerMemberPerDay</c>: quanto um morador come por dia (a conta da lista). <c>LocationType</c>: o tipo de lugar que vende (o mercado). <c>Big</c> e <c>TopUp</c>: as duas idas.
/// <c>WalkMin</c>: a caminhada sem rota; <c>SlackMin</c>: a folga antes do turno; <c>MinAgeYears</c>: quem vai; <c>LeaveHungerAbove</c>: com fome abaixo disso e comida em casa, come antes de sair;
/// <c>RetryMin</c>: de quanto em quanto tempo a casa que precisa ir olha de novo. <c>WaitRain</c> (#362): com chuva na porta, a casa que ainda tem comida espera a chuva passar.
/// <c>HungryBelow</c> (#404): com a casa sem comida e a fome de quem vai abaixo disto, a ida (ou a entrega) não espera a cama: ninguém deita com fome e a despensa vazia com o mercado aberto; 0 desliga.
/// <c>FirstBelowDays</c> (#475): com a casa abaixo destes dias de comida e uma ida devida, a compra entra na decisão antes do cuidado que pode esperar (o banho, a roupa, a TV), e não só no despertar
/// sem nada a fazer; 0 desliga (só a casa sem comida, a linha de #404).</summary>
public sealed record GroceryRules(
    int Resource, int MealResource, double PerMemberPerDay, int LocationType, GroceryRun Big, GroceryRun TopUp,
    int WalkMin = 10, int SlackMin = 30, int MinAgeYears = 16, double LeaveHungerAbove = 40, int RetryMin = 30,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GroceryDelivery? Delivery = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GroceryRainWait? WaitRain = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double HungryBelow = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double FirstBelowDays = 0);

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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ShortfallRules? Shortfall = null);

/// <summary>#360 (AD-306): o aperto de dinheiro da casa (<c>Shopping.shortfall</c>), a mesma regra para o NPC e para o corpo do jogador. <c>Basic</c>: o alimento barato do mercado (arroz, feijão,
/// macarrão: o mantimento seco que não estraga) que a casa leva quando o dinheiro da casa não paga a lista do fresco. <c>Tab</c>: o fiado da venda do bairro. <c>Ask</c>: o pedido de ajuda a parente ou a
/// quem tem laço. <c>KeepDays</c>: ao pagar as dívidas com a renda que chegou, a casa guarda o básico de tantos dias (o resto da dívida espera a próxima renda). <c>UntilIncome</c> (#350): a compra planejada até a renda.</summary>
public sealed record ShortfallRules(
    int Basic,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ShortfallTab? Tab = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ShortfallAsk? Ask = null,
    double KeepDays = 2,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ShortfallUntilIncome? UntilIncome = null);

/// <summary>#350 (AD-309): a compra de quem conta o dinheiro até a próxima renda (<c>shortfall.untilIncome</c>). No balcão, a casa vê se o dinheiro paga a lista do fresco, a comida que ainda vai comprar
/// antes da renda (até a linha da compra grande mais <c>ExtraDays</c>) e, com a comida acabando, as contas que vencem antes dela. Não paga: leva a comida só até a renda (o resto da lista espera a renda) e,
/// se nem isso dá em fresco, o fresco até onde o dinheiro dá e o resto no básico. Sem o bloco: o aperto de antes (o básico inteiro no lugar do fresco).
/// #297 (AD-327) <c>WaitCovered</c>: no aperto, com a comida de casa chegando até a renda (os dias de comida não menos que os dias até ela), a ida espera a renda em vez de levar o básico e o fiado
/// (a margem <c>ExtraDays</c> e a linha da compra grande são folga, não fome).
/// #297 (AD-327) <c>Lean</c>: no aperto, o dinheiro até a renda (menos as contas que vencem antes) não paga em fresco a comida até a renda com a linha da compra grande, mas paga a comida até a renda e a
/// ida depois dela (<c>ExtraDays</c>, sem a linha): a sacola leva essa, em fresco, e guarda o resto (a linha é folga; o básico e o fiado são para quando nem isso dá).</summary>
public sealed record ShortfallUntilIncome(double ExtraDays = 0, bool WaitCovered = false, bool Lean = false);

/// <summary>#360: o fiado da venda do bairro (<c>shortfall.tab</c>): sem dinheiro e com a comida acabando, o freguês (quem já comprou ali) leva o básico na caderneta até <c>Limit</c> moedas; paga no dia
/// em que a renda chega. Quem passou de <c>GraceDays</c> dias com a conta aberta não leva mais fiado até pagar.</summary>
public sealed record ShortfallTab(long Limit, double GraceDays);

/// <summary>#360: o pedido de ajuda (<c>shortfall.ask</c>): sem dinheiro, sem fiado e com a comida acabando, a pessoa liga para um parente ou para quem tem laço com ela (afeto de quem empresta por ela de
/// ao menos <c>MinAffection</c>; parente não precisa) e pede o básico até a renda (no máximo <c>Days</c> dias), de novo só depois de <c>EveryHours</c>. Quem é pedido empresta até <c>Share</c> do que tem
/// acima da própria reserva, se aceitar: a chance é <c>Base</c> mais os pesos do altruísmo dele, do afeto e da confiança dele pela pessoa, do favor que ele deve a ela (eixo Dívida: a reciprocidade) e do
/// parentesco (<c>Kin</c>). Quem ainda deve a ele não pede de novo. Quem recebe passa a gostar mais (<c>Gratitude</c>) e a dever o favor (<c>Debt</c>, no eixo Dívida); paga quando a renda chega e quem
/// emprestou confia mais (<c>RepaidTrust</c>); a dívida passada de <c>GraceDays</c> sem pagar tira confiança (<c>LateTrust</c>, uma vez). <c>AnswerHours</c> (&gt; 0): o corpo de um jogador também é pedido;
/// quem decide é o jogador (empresta ou recusa), e sem resposta nesse prazo conta como recusa. 0: o corpo do jogador não é pedido.</summary>
public sealed record ShortfallAsk(
    double MinAffection, double Days, double EveryHours, double Share,
    double Base, double Altruism, double Affection, double Trust, double Favor, double Kin,
    double GraceDays, double Gratitude, double Debt, double RepaidTrust, double LateTrust,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double AnswerHours = 0);
