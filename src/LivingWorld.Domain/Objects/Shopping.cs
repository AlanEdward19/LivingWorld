using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#298: uma ida ao mercado (a grande da semana ou a rápida): abaixo de <c>BelowDays</c> dias de comida por morador (ou, na rápida, de <c>FreshBelowDays</c> dias de comida fresca), a casa
/// vai e compra até <c>TargetDays</c> dias; a grande também vai a cada <c>EveryDays</c> dias desde a última. <c>FreshOnly</c>: a ida rápida traz só o perecível (pão, leite, verdura). <c>StayMin</c>:
/// o tempo no mercado. <c>MinGapDays</c> (#382): a rápida só pelo fresco não sai antes desses dias desde a volta da última ida (quem tem comida em casa come o que tem até lá; 0 = sem espera). <c>EarlyHours</c> (#349):
/// na grande, a tantas horas de vencer o ritmo da semana ela vai no lugar da rápida pelo fresco (ninguém volta ao mercado na mesma noite; 0 = só no vencimento).</summary>
public sealed record GroceryRun(double BelowDays, double TargetDays, int StayMin, double EveryDays = 0, double FreshBelowDays = 0, bool FreshOnly = false, double MinGapDays = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double EarlyHours = 0);

/// <summary>#298: as compras de comida da casa em dado (<c>Shopping.groceries</c>). <c>Resource</c>: o alimento da lista (o do mercado); <c>MealResource</c>: a refeição pronta, que conta como
/// comida da casa; <c>PerMemberPerDay</c>: quanto um morador come por dia (a conta da lista). <c>LocationType</c>: o tipo de lugar que vende (o mercado). <c>Big</c> e <c>TopUp</c>: as duas idas.
/// <c>WalkMin</c>: a caminhada sem rota; <c>SlackMin</c>: a folga antes do turno; <c>MinAgeYears</c>: quem vai; <c>LeaveHungerAbove</c>: com fome abaixo disso e comida em casa, come antes de sair;
/// <c>RetryMin</c>: de quanto em quanto tempo a casa que precisa ir olha de novo. <c>WaitRain</c> (#362): com chuva na porta, a casa que ainda tem comida espera a chuva passar.
/// <c>HungryBelow</c> (#404): com a casa sem comida e a fome de quem vai abaixo disto, a ida (ou a entrega) não espera a cama: ninguém deita com fome e a despensa vazia com o mercado aberto; 0 desliga.
/// <c>FirstBelowDays</c> (#475): com a casa abaixo destes dias de comida e uma ida devida, a compra entra na decisão antes do cuidado que pode esperar (o banho, a roupa, a TV), e não só no despertar
/// sem nada a fazer; 0 desliga (só a casa sem comida, a linha de #404). <c>Stores</c> (#349): os outros lugares do bairro que vendem o mesmo alimento; <c>MinuteCost</c>: quantas moedas vale um minuto de
/// caminhada (a casa escolhe a loja pelo preço da lista mais o caminho); <c>ShelfWear</c>: a fração da validade que o fresco do mercado já viveu na prateleira.
/// <c>AloneMinAgeYears</c> (#694): na casa sem ninguém de <c>MinAgeYears</c>, o mais velho vai com esta idade ou mais; 0 = ninguém vai.</summary>
public sealed record GroceryRules(
    int Resource, int MealResource, double PerMemberPerDay, int LocationType, GroceryRun Big, GroceryRun TopUp,
    int WalkMin = 10, int SlackMin = 30, int MinAgeYears = 16, double LeaveHungerAbove = 40, int RetryMin = 30,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GroceryDelivery? Delivery = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GroceryRainWait? WaitRain = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double HungryBelow = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double FirstBelowDays = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<GroceryStore>? Stores = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double MinuteCost = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double ShelfWear = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int AloneMinAgeYears = 0);

/// <summary>#349: outro lugar que vende o alimento da lista (<c>groceries.stores</c>): o supermercado longe e barato, a feira de rua. O horário e os dias são os do tipo de lugar (<c>Careers.places</c>), o preço
/// e o estoque os do local. <c>WalkMin</c>: a caminhada do canto do mapa até ele, somada à de casa até esse canto. <c>FreshOnly</c>: só vende o fresco (não entra na compra grande). <c>ShelfWear</c>: a fração
/// da validade que o fresco já viveu ali. <c>Fair</c>: aberto, o lugar é motivo de ida para quem mora perto (a feira da semana); nulo: só concorre nas idas que a casa já faria.</summary>
public sealed record GroceryStore(
    int LocationType, int WalkMin,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool FreshOnly = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double ShelfWear = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FairRun? Fair = null);

/// <summary>#349: a ida à feira: uma por dia de feira, de quem mora a até <c>NearMin</c> minutos dela, com o fresco fora do freezer abaixo de <c>BelowDays</c> dias; leva fresco para <c>TargetDays</c>. <c>Stalls</c> (#788): quantas barracas se veem no largo
/// enquanto ela está aberta (só desenho: 0 deixa a feira como antes, sem aparecer).</summary>
public sealed record FairRun(int NearMin, double BelowDays, double TargetDays, int StayMin,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Stalls = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FairSellerRules? Sellers = null);

/// <summary>#1027: quem vende na feira (<c>fair.sellers</c>); nulo: a feira abre sozinha, como antes. Com ele a barraca só abre com alguém nela, e cada casa vai à feira numa hora sua. Na manhã de feira, o adulto que
/// mora perto e está livre até ela fechar decide vender com a chance <c>Chance</c> mais <c>Jobless</c> (sem emprego), se há freguesia para mais uma barraca (uma a cada <c>HomesPerStall</c> casas que moram perto) e mercadoria (<c>PerStall</c> unidades); chega até <c>SetupMin</c> minutos
/// antes de abrir, e não vai por menos de <c>MinHours</c> horas. Ganha <c>Cut</c> do que a barraca dele vende, na hora. A cada <c>PauseHours</c> horas faz a pausa (<c>PauseGains</c>) e come uma unidade da banca, paga
/// (<c>Snack</c>: a fome que ela mata, também a de quem passeia na feira). <c>Effects</c>: o que a hora de barraca dá e tira.
/// <c>Doubt</c> (#1122): quanto a vontade de ir cai a cada vez seguida que a casa deu com a feira vazia (ausente: metade).</summary>
public sealed record FairSellerRules(
    int MinAgeYears, double Chance, double Jobless, double Cut, int HomesPerStall, int PerStall, int SetupMin, double MinHours, double PauseHours, double Snack,
    IReadOnlyList<NeedGain> PauseGains, IReadOnlyList<UseEffect> Effects,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Doubt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Greets = false); // #868: quem chega cumprimenta quem já está na feira

/// <summary>#349: a comida de fora (<c>Shopping.mealsOut</c>), a mesma regra para o NPC e para o corpo do jogador. <c>Resource</c>: a refeição que os lugares vendem. Quem está em casa com a fome abaixo de
/// <c>HungerBelow</c> sai para comer quando a casa está sem comida, quando não há refeição pronta e o compromisso sai antes de dar para cozinhar (<c>CookMin</c>), ou quando está cansado demais para cozinhar
/// (o sono abaixo de <c>TiredBelow</c>; a casa faz isso no máximo uma vez a cada <c>TiredEveryHours</c>). <c>PointCoins</c>: quantas moedas vale um ponto de necessidade na escolha do lugar. <c>Takeaway</c>: traz
/// a refeição de quem ficou em casa com fome, até onde vai o dinheiro (a criança e quem tem mais fome primeiro; se não há para todos, a refeição fica guardada para eles por <c>TakeawayHoldMin</c>). <c>Lunch</c>: o almoço do turno (a marmita ou a compra perto do trabalho); nulo: a pausa alimenta de graça, como antes.
/// <c>ChoresWait</c>: o afazer que fica para depois da refeição (a louça) espera também quem está cozinhando agora, fora do hábito da casa: quem volta do turno sem ter comido cozinha a qualquer hora.</summary>
public sealed record MealsOutRules(
    int Resource, IReadOnlyList<MealPlace> Places, double HungerBelow, int CookMin, int SlackMin = 10,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double TiredBelow = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double TiredEveryHours = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double PointCoins = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Takeaway = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LunchRules? Lunch = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ChoresWait = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int TakeawayHoldMin = 0);

/// <summary>#349: um lugar de comer (a lanchonete, o restaurante): a caminhada (como em <see cref="GroceryStore"/>), quanto fica, o que a refeição dá na hora e o que ela vale na dieta (0 a 1).</summary>
public sealed record MealPlace(int LocationType, int WalkMin, int StayMin, IReadOnlyList<NeedGain> Gains, double Diet);

/// <summary>#349: quanto uma necessidade sobe de uma vez.</summary>
public sealed record NeedGain(string Need, double Amount);

/// <summary>#349: o almoço do turno. <c>Box</c>: o que vai na marmita, na ordem, e quanto da pausa cada um dá; quem saiu de casa com menos de <c>PackMin</c> minutos de pé não teve tempo de preparar. Sem
/// marmita, na pausa compra a refeição mais barata aberta perto do trabalho; sem isso também, a pausa não mata a fome. <c>Plate</c> (#1147): quantos pontos de fome dá o prato inteiro da marmita (a comprada dá os do
/// lugar que a vendeu); nulo: os pontos da pausa do cargo.</summary>
public sealed record LunchRules(IReadOnlyList<LunchItem> Box, int PackMin, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Plate = null);

/// <summary>#349: um alimento que serve de marmita: o recurso e a fração da fome da pausa que ele mata.</summary>
public sealed record LunchItem(int Resource, double Share);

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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ShortfallRules? Shortfall = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MealsOutRules? MealsOut = null);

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
