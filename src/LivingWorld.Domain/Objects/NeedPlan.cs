using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#277 (AD-249): o plano do dia de quem ninguém conduz, tudo em dado (<c>NeedCritical.plan</c>). Gente de verdade não espera a barra cruzar a linha: tem hora de refeição (<see cref="PlanHabit"/>),
/// pensa no que vem a seguir (<see cref="PlanAnticipate"/>) e gasta com um motivo (<see cref="PlanGoals"/>). Nada aqui é regra de código: o motor só lê a hora, o estado e a personalidade. <c>RetryMin</c>: de quanto em quanto tempo quem já está abaixo de uma linha e não achou como se atender tenta de novo (0 = de hora em hora, como antes): quem acorda com fome não espera o relógio.</summary>
public sealed record NeedPlan(
    IReadOnlyList<PlanHabit> Habits, int JitterMin = 0, int RetryMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanAnticipate? Anticipate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanGoals? Goals = null);

/// <summary>Um hábito do dia: na janela <c>From</c>..<c>To</c> (horas, fracionárias) a pessoa atende <c>Need</c> se ela está abaixo de <c>Below</c> (o nível já diz se acabou de comer: sem estado novo).
/// A janela se desloca por pessoa (<c>Traits</c>: peso de cada traço × (traço−50)/50 × <c>ShiftMin</c> minutos; mais um sorteio semeado de até <c>JitterMin</c> do plano) e no dia de folga (<c>DayOffMin</c> a mais:
/// dorme-se mais, janta-se mais tarde). <c>Name</c> é o que o diário diz.</summary>
public sealed record PlanHabit(
    string Id, string Name, string Need, double From, double To, double Below, int ShiftMin = 0, int DayOffMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Traits = null);

/// <summary>Antecipação: até <c>LeadMin</c> minutos antes de sair para o turno, a pessoa olha o que vem a seguir e atende já o que não vai aguentar (comer antes de sair, banheiro antes de sair, banho antes de uma
/// manhã longe): cada necessidade de <c>Needs</c> abaixo do nível dado é cuidada, na fila, a mais baixa primeiro. Sem turno nas próximas horas, nada.</summary>
public sealed record PlanAnticipate(int LeadMin, IReadOnlyDictionary<string, double> Needs);

/// <summary>Metas de gasto: a cada <c>CheckHour</c> (hora do dia, em casa) a pessoa pesa os desejos de <c>Items</c>. Compra pelo mesmo caminho do jogador (a loja, a entrega, o lugar na casa): a moeda sai da
/// carteira para o caixa da loja. Só gasta o que passa de <c>Reserve</c> (as contas e a folga) mais o preço; no máximo <c>MaxPending</c> pedidos a caminho por casa.</summary>
public sealed record PlanGoals(int CheckHour, double Reserve, int MaxPending, IReadOnlyList<PlanGoal> Items);

/// <summary>Um desejo de compra: o móvel <c>Buy</c> (id do catálogo de compra) que a pessoa quer quando <c>When</c> vale e que o sorteio semeado de hoje deixa (<c>Chance</c> % mais o que os <c>Traits</c> pesam).
/// <c>Replaces</c>: o móvel velho que sai (vendido à loja) quando o novo é posto. <c>Gift</c>: id de uma interação social cujos efeitos o parceiro sente quando ganha a peça (presente). <c>Reason</c> é o motivo dito
/// no diário (<c>{who}</c>, <c>{item}</c>, <c>{spouse}</c>).</summary>
public sealed record PlanGoal(
    string Id, string Buy, string Reason, double Chance, IReadOnlyList<PlanClause> When,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Traits = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Replaces = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Gift = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Room = null);

/// <summary>Uma condição do motivo: <c>Kind</c> <c>need</c> (nível de <c>Id</c> abaixo de <c>Below</c> ou acima de <c>Above</c>), <c>owns</c> (quantas peças de <c>Id</c> a casa tem: no máximo <c>Max</c>, no mínimo <c>Min</c>),
/// <c>spouse</c> (tem cônjuge em casa), <c>mood</c> (nota do humor abaixo ou acima) e <c>trait</c> (traço <c>Id</c> abaixo ou acima).</summary>
public sealed record PlanClause(
    string Kind, string Id = "", double? Below = null, double? Above = null, int? Max = null, int? Min = null);
