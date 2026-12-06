using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#277 (AD-249, ADR-0054): o plano do dia de quem ninguém conduz, tudo em dado (o bloco <c>DayPlan</c> do catálogo de vida, #278: fora de <c>NeedCritical</c>). Gente de verdade não espera a barra cruzar a linha: tem hora de
/// refeição (<see cref="PlanHabit"/>), pensa no que vem a seguir (<see cref="PlanAnticipate"/>) e gasta com um motivo (<see cref="PlanGoals"/>). Nada aqui é regra de código: o motor só lê a hora, o estado e a personalidade.
/// Hábito e antecipação são <b>fatores de urgência</b> (<c>HomePlan.Pressures</c>): o nível abaixo do qual a necessidade já pesa agora, que a utilidade do mundo e o cuidado do sandbox (<c>CriticalNeeds.OnWake</c>) consomem do mesmo jeito.
/// <c>CareDuring</c>: as ações de rotina
/// (nome de <c>ActionType</c>, ex. <c>Work</c>) durante as quais quem está em casa ainda se cuida (a "rotina de trabalho" antes de sair não prende em casa). <c>HabitRetryMin</c>: quando o hábito pede e não deu (ocupado), olha de novo
/// em tantos minutos; <c>DayJitterShare</c>: a fração do sorteio de <c>JitterMin</c> que muda de dia para dia. <c>Texts</c>: as frases do diário (<c>{who}</c>, <c>{item}</c>, <c>{spouse}</c>, <c>{what}</c>, <c>{old}</c>).</summary>
public sealed record NeedPlan(
    IReadOnlyList<PlanHabit> Habits, int JitterMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanAnticipate? Anticipate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanGoals? Goals = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? CareDuring = null,
    int HabitRetryMin = 20, double DayJitterShare = 0.3333,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanPastimes? Pastimes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PlanMark>? Marks = null,
    int TogetherWindowMin = 15,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanWake? Wake = null);

/// <summary>#280: quem acorda descansado antes da hora de se levantar (o sono cheio às 03:40, a rotina manda dormir até as 06:00). Antes, a rotina o mandava de volta à cama toda vez que o sono caía 1 ponto, e o corpo
/// virava Dormir/Parado a cada 10 minutos. Aqui a pessoa decide pelo estado: <c>ReBedBelow</c>: acordada, só volta a se deitar se o sono caiu abaixo disto (cansaço de verdade, não 0,5 ponto); <c>DozeWithinMin</c>: ao
/// descansar, se a hora de se levantar (o fim da faixa de sono da rotina) está a até esse tempo (mais o desvio da personalidade) <b>e</b> ainda é escuro (<c>DozeInDark</c>: a luz do dia do motor), fica deitada, dormitando,
/// até a hora (que é a do compromisso da própria pessoa, a saída do turno menos <c>PrepMin</c>, se vier antes do fim da faixa da rotina: a faixa só vale como pressão suave sem compromisso); senão se levanta e começa o dia em silêncio. <c>Traits</c>/<c>ShiftMin</c>: o tempo de cochilo muda por pessoa como a janela de um hábito (quem tem mais conscienciosidade levanta mais cedo).</summary>
public sealed record PlanWake(
    double ReBedBelow, int DozeWithinMin, bool DozeInDark = true, int ShiftMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Traits = null,
    int PrepMin = 0);

/// <summary>#279 (15c): um estado da casa (não da pessoa) que o uso de um móvel liga e outro desliga, e que não vence sozinho: a louça na pia é da cozinha, de quem a sujou ou não. <c>SetOnUse</c>: os usos do catálogo que, ao terminar,
/// ligam a marca naquela casa; <c>ClearOnUse</c>: os que a desligam. O <c>when</c> dos passatempos a lê pela cláusula <c>mark</c> (<c>min</c> 1 ligada, <c>max</c> 0 desligada).</summary>
public sealed record PlanMark(string Id, IReadOnlyList<string> SetOnUse, IReadOnlyList<string> ClearOnUse);

/// <summary>#279 (P1.3): o que fazer com a tarde livre. Na janela <c>From</c>..<c>To</c> (horas), a cada <c>CheckMin</c> minutos, a pessoa em casa, à toa, com o corpo livre e sem turno nas próximas <c>LeaveSlackMin</c>
/// pesa os <c>Items</c> (o uso de um móvel da casa: TV, sofá, jornal de vagas, a louça) e faz um, sorteado com o RNG semeado do mundo. <c>ApplyAfterSearch</c>: quem procurou vaga se candidata à primeira que há (o mesmo caminho do jogador).</summary>
public sealed record PlanPastimes(int CheckMin, double From, double To, IReadOnlyList<PlanPastime> Items, int LeaveSlackMin = 120, bool ApplyAfterSearch = true, int MinAgeYears = 16);

/// <summary>Um passatempo: o uso <c>Use</c> (id de uso do catálogo de objetos) vale quando o <c>When</c> vale; o peso é <c>Weight</c> mais <c>PerDeficit</c> por ponto que falta à necessidade <c>Need</c> (a diversão baixa pesa a TV).
/// <c>Kind</c> (#279, P1-e: um só ranking): <c>use</c> (o padrão: o uso de um móvel da casa), <c>talk</c> (puxar conversa com quem está ao alcance, pela iniciativa social do catálogo) ou <c>visit</c> (ir à casa de um vizinho, pela
/// decisão de visita do catálogo social). <c>visit</c> só para quem ninguém conduz. Todos sorteados pelos mesmos pesos. <c>Name</c> é o que o diário diz quando não há um uso. <c>OncePerDay</c> (playtest 14): a pessoa faz o item uma vez por dia do mundo (o jornal de vagas do dia é o mesmo), lembrado por pessoa no livro de hábitos.</summary>
public sealed record PlanPastime(
    string Id, string Use, double Weight, IReadOnlyList<PlanClause> When,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Need = null, double PerDeficit = 0,
    string Kind = "use", [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool OncePerDay = false);

/// <summary>Um hábito do dia: na janela <c>From</c>..<c>To</c> (horas, fracionárias) a pessoa atende <c>Need</c> se ela está abaixo de <c>Below</c> e <b>ainda não cumpriu o hábito hoje</b> (o livro lembra "já almocei hoje";
/// o nível já diz se acabou de comer, mas não se a fome volta antes do fim da janela). A janela se desloca por pessoa (<c>Traits</c>: peso de cada traço × (traço−50)/50 × <c>ShiftMin</c> minutos; mais um sorteio semeado de até
/// <c>JitterMin</c> do plano) e no dia de folga (<c>DayOffMin</c> a mais). <c>Together</c>: com o cônjuge em casa que acabou de cumprir o mesmo hábito, a pessoa o acompanha até esse nível a mais (comer junto); <c>WaitMin</c>:
/// espera até tantos minutos o cônjuge em casa cuja janela do mesmo hábito abre logo (esperar o outro). <c>JoinEarlyMin</c> (#279): quem vê o cônjuge começar a refeição se junta mesmo com a janela própria ainda fechada, até tantos minutos antes dela (os dois começam juntos). <c>Name</c> é o que o diário diz.</summary>
public sealed record PlanHabit(
    string Id, string Name, string Need, double From, double To, double Below, int ShiftMin = 0, int DayOffMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Traits = null,
    double Together = 0, int WaitMin = 0, int JoinEarlyMin = 0);

/// <summary>Antecipação por projeção: até <c>LeadMin</c> minutos antes de sair para o turno a pessoa pergunta, para cada necessidade de <c>Margin</c>, "vou ficar N horas fora: chego à volta com pelo menos esse nível?". O que cai
/// no turno (a queda da necessidade, o que o cargo dá por hora e as pausas do cargo) vem do dado; a margem é o nível mínimo que a pessoa aceita na volta. Quem projeta abaixo da margem atende a necessidade já, na fila, a mais abaixo primeiro.
/// Sem turno nas próximas horas, nada.</summary>
public sealed record PlanAnticipate(int LeadMin, IReadOnlyDictionary<string, double> Margin)
{
    /// <summary>As margens em lista ordenada pela necessidade (percorrer o dicionário aloca um enumerador por chamada no caminho quente).</summary>
    [JsonIgnore] public KeyValuePair<string, double>[] Ordered { get; } = [.. Margin.OrderBy(m => m.Key, StringComparer.Ordinal)];
}

/// <summary>Metas de gasto: a cada <c>CheckHour</c> (hora do dia, por <c>WindowHours</c> horas, em casa, de quem tem <c>MinAgeYears</c>) a pessoa pesa os desejos de <c>Items</c>. Compra pelo mesmo caminho do jogador (a loja, a
/// entrega, o lugar na casa): a moeda sai da carteira para o caixa da loja. Só gasta o que passa da <b>reserva</b> mais o preço: a reserva são as contas abertas da casa (com multa) e as que o livro emite nos próximos
/// <c>BillsAheadDays</c> dias, mais a folga <c>Reserve</c>. No máximo <c>MaxPending</c> pedidos a caminho por casa (e um sorteio por casa, meta e dia). Os minutos de olhar de novo: <c>RecheckMin</c> (não estava em casa na primeira
/// vez), <c>ShopRecheckMin</c> (pedido na loja), <c>PlaceMin</c> (pedido no depósito) e <c>PlaceRetryMin</c> (o móvel velho está em uso). <c>TraitScale</c>: pontos de chance por peso de traço.</summary>
public sealed record PlanGoals(
    int CheckHour, double Reserve, int MaxPending, IReadOnlyList<PlanGoal> Items,
    int WindowHours = 2, int RecheckMin = 30, int ShopRecheckMin = 60, int PlaceMin = 1, int PlaceRetryMin = 20, int MinAgeYears = 18, double TraitScale = 100, int BillsAheadDays = 7, double HelpShare = 0, int SaveDays = 14);

/// <summary>Um desejo de compra: o móvel <c>Buy</c> (id do catálogo de compra) que a pessoa quer quando <c>When</c> vale e que o sorteio semeado de hoje deixa (<c>Chance</c> % mais o que os <c>Traits</c> pesam).
/// <c>Replaces</c>: o móvel velho que sai (vendido à loja) quando o novo é posto. <c>Gift</c>: id de uma interação social cujos efeitos o parceiro sente quando ganha a peça (presente). <c>Save</c> (#279): se o desejo vale mas o dinheiro não chega, a casa passa a guardar para ele (as outras compras respeitam a meta até <c>SaveDays</c>). <c>Reason</c> é o motivo dito
/// no diário (<c>{who}</c>, <c>{item}</c>, <c>{spouse}</c>).</summary>
public sealed record PlanGoal(
    string Id, string Buy, string Reason, double Chance, IReadOnlyList<PlanClause> When,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Traits = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Replaces = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Gift = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Room = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Save = false);

/// <summary>Uma condição do motivo: <c>Kind</c> <c>need</c> (nível de <c>Id</c> abaixo de <c>Below</c> ou acima de <c>Above</c>), <c>owns</c> (quantas peças de <c>Id</c> a casa tem: no máximo <c>Max</c>, no mínimo <c>Min</c>),
/// <c>spouse</c> (tem cônjuge em casa), <c>mood</c> (nota do humor abaixo ou acima), <c>trait</c> (traço <c>Id</c> abaixo ou acima), <c>moment</c> (#279: o momento do humor <c>Id</c> está vivo: <c>Min</c> 1; ou não: <c>Max</c> 0; a experiência
/// que vira desejo: ficou exausto, entediado, o cômodo feio) e <c>unemployed</c>/<c>employed</c>.</summary>
public sealed record PlanClause(
    string Kind, string Id = "", double? Below = null, double? Above = null, int? Max = null, int? Min = null);
