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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanWake? Wake = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanRhythm? Rhythm = null);

/// <summary>#280: quem acorda descansado antes da hora de se levantar (o sono cheio às 03:40, a rotina manda dormir até as 06:00). Antes, a rotina o mandava de volta à cama toda vez que o sono caía 1 ponto, e o corpo
/// virava Dormir/Parado a cada 10 minutos. Aqui a pessoa decide pelo estado: <c>ReBedBelow</c>: acordada, só volta a se deitar se o sono caiu abaixo disto (cansaço de verdade, não 0,5 ponto); <c>DozeWithinMin</c>: ao
/// descansar, se a hora de se levantar (o fim da faixa de sono da rotina) está a até esse tempo (mais o desvio da personalidade) <b>e</b> ainda é escuro (<c>DozeInDark</c>: a luz do dia do motor), fica deitada, dormitando,
/// até a hora (que é a do compromisso da própria pessoa, a saída do turno menos <c>PrepMin</c>, se vier antes do fim da faixa da rotina: a faixa só vale como pressão suave sem compromisso); senão se levanta e começa o dia em silêncio. <c>Traits</c>/<c>ShiftMin</c>: o tempo de cochilo muda por pessoa como a janela de um hábito (quem tem mais conscienciosidade levanta mais cedo).</summary>
public sealed record PlanWake(
    double ReBedBelow, int DozeWithinMin, bool DozeInDark = true, int ShiftMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Traits = null,
    int PrepMin = 0, int MateUpWithinMin = 180, int BackToBedMin = 120,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanNight? Night = null);

/// <summary>#361: quem acordou de madrugada antes da hora dela (no escuro, vai dormitar ou voltar à cama) não começa o dia: nem o café da manhã nem a troca de roupa. Só come ou bebe se a necessidade de <c>Lines</c> está
/// abaixo da linha (a fome que aperta de verdade) e só pelo uso curto (até <c>MaxMin</c> minutos: o lanche da geladeira, o copo d'água). Sem o bloco, nada muda.</summary>
public sealed record PlanNight(IReadOnlyDictionary<string, double> Lines, int MaxMin);

/// <summary>#279 (15c): um estado da casa (não da pessoa) que o uso de um móvel liga e outro desliga, e que não vence sozinho: a louça na pia é da cozinha, de quem a sujou ou não. <c>SetOnUse</c>: os usos do catálogo que, ao terminar,
/// ligam a marca naquela casa; <c>ClearOnUse</c>: os que a desligam. O <c>when</c> dos passatempos a lê pela cláusula <c>mark</c> (<c>min</c> 1 ligada, <c>max</c> 0 desligada).</summary>
public sealed record PlanMark(string Id, IReadOnlyList<string> SetOnUse, IReadOnlyList<string> ClearOnUse);

/// <summary>#279 (P1.3): o que fazer com a tarde livre. Sem janela de relógio (#281): quem está acordado, descansado o bastante para não ir à cama, a cada <c>CheckMin</c> minutos, a pessoa em casa, à toa, com o corpo livre e sem turno nas próximas <c>LeaveSlackMin</c>
/// pesa os <c>Items</c> (o uso de um móvel da casa: TV, sofá, jornal de vagas, a louça) e faz um, sorteado com o RNG semeado do mundo. <c>ApplyAfterSearch</c>: quem procurou vaga se candidata à primeira que há (o mesmo caminho do jogador). <c>SessionWeight</c> (#295): o peso a mais de continuar a sessão aberta (a TV que a pessoa via) no sorteio de cada trecho; conversa, visita e afazer seguem concorrendo. <c>SettleWeight</c> (#295): o programa acabou e a pessoa segue livre: ficar no mesmo lazer (mais um episódio) pesa isto a mais no primeiro sorteio depois do fim (até um <c>CheckMin</c>), em vez de pular para outro.
/// <c>SettleDark</c> (#297, AD-327): a acomodação é da noite: de dia, o programa que acaba não puxa mais um episódio (o passatempo que esperava o fim dele concorre de igual para igual).</summary>
public sealed record PlanPastimes(int CheckMin, IReadOnlyList<PlanPastime> Items, int LeaveSlackMin = 120, bool ApplyAfterSearch = true, int MinAgeYears = 16, double SessionWeight = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double SettleWeight = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? SkillNames = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool SettleDark = false)
{
    /// <summary>Os pontos de sono que a saída mais cansativa do catálogo (a caminhada longa) tira além da vigília: a folga de quem prevê o sono de alguém que ainda pode sair.</summary>
    [JsonIgnore]
    public double OutingTires { get; } = Items.Select(i => i.Outing is { } o
        ? o.Effects.Where(e => e.Need == "sleep").Sum(e => -e.PerHour) * (o.StayMaxMin + 2 * o.WalkMin) / 60 : 0).DefaultIfEmpty(0).Max();
}

/// <summary>#297 (AD-326): o gosto da pessoa por um passatempo, que soma ao peso (nunca portão): <c>Traits</c> (peso × (traço − 50)/50, como a afinidade da aspiração), <c>Aspirations</c> (pontos a mais para quem tem
/// aquela aspiração do catálogo de humor) e a prática (<c>Skill</c>, <c>PerSkill</c> pontos por ponto da habilidade: quem já ficou bom numa coisa a escolhe mais; o hábito se firma com o tempo).
/// #305: <c>Faith</c>: peso × (fé − 50)/50, como um traço (a pessoa devota reza, quem não tem fé nem pensa nisso).</summary>
public sealed record PlanTaste(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Traits = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Aspirations = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Skill = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double PerSkill = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Faith = 0);

/// <summary>#297 (AD-326): o passatempo que sai de casa (<c>kind: outing</c>). <c>Place</c>: <c>walk</c> (caminhar pelo bairro: fora do mapa, a pé, sem loja), <c>shop</c> (ir olhar a loja do tipo de lugar <c>Store</c>, fora do mapa
/// pelo caminho das idas às lojas, só aberta na chegada) <c>trip</c> (#296: um passeio longe, <c>WalkMin</c> a pé, que só se faz com o carro da casa) ou <c>square</c> (o largo da cidade, no mapa: a saída para ver gente de #378, pelo costume que a pessoa lembra e pelo que ela vê ao chegar). <c>StayMin</c>: quanto fica
/// (sorteado); <c>WalkMin</c>: a caminhada até a loja sem as portas. Na volta, os <c>Effects</c> (por hora fora: a diversão, o cansaço no sono, a fome do exercício) e a <c>Practice</c> (a habilidade que sobe andando); o humor
/// pelo momento do catálogo cujo gatilho é o uso com o id do passatempo. <c>Daylight</c>: só com a luz do dia que ela vê da janela; <c>Dry</c>: não sai na chuva. <c>MinAge</c> (#1281): a idade de quem vai (o bar).</summary>
public sealed record PlanOuting(
    string Place, int StayMinMin, int StayMaxMin, IReadOnlyList<UseEffect> Effects,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<UsePractice>? Practice = null,
    int WalkMin = 10, int Store = 0, bool Daylight = true, bool Dry = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int MinAge = 0);

/// <summary>Um passatempo: o uso <c>Use</c> (id de uso do catálogo de objetos) vale quando o <c>When</c> vale; o peso é <c>Weight</c> mais <c>PerDeficit</c> por ponto que falta à necessidade <c>Need</c> (a diversão baixa pesa a TV).
/// <c>Kind</c> (#279, P1-e: um só ranking): <c>use</c> (o padrão: o uso de um móvel da casa), <c>talk</c> (puxar conversa com quem está ao alcance, pela iniciativa social do catálogo) ou <c>visit</c> (ir à casa de um vizinho, pela
/// decisão de visita do catálogo social). <c>visit</c> só para quem ninguém conduz. Todos sorteados pelos mesmos pesos. <c>Name</c> é o que o diário diz quando não há um uso. <c>OncePerDay</c> (playtest 14): a pessoa faz o item uma vez por dia do mundo (o jornal de vagas do dia é o mesmo), lembrado por pessoa no livro de hábitos.</summary>
public sealed record PlanPastime(
    string Id, string Use, double Weight, IReadOnlyList<PlanClause> When,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Need = null, double PerDeficit = 0,
    string Kind = "use", [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool OncePerDay = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int SessionMinMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int SessionMaxMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AfterSession = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Invite = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanLonely? Lonely = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AfterMeal = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int ReadyWithinMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanTaste? Taste = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanOuting? Outing = null)
{
    /// <summary>#295: o passatempo é uma sessão (o programa inteiro, não 13 minutos até a diversão encher): quem o escolhe fica nele um tempo sorteado entre
    /// <see cref="SessionMinMin"/> e <see cref="SessionMaxMin"/> minutos, em trechos do tempo do catálogo; entre um trecho e outro, refeição, cama, turno e necessidade vêm antes. 0 = sem sessão (o uso de sempre). <see cref="AfterSession"/>: o afazer (a louça, a roupa) espera o fim da sessão aberta, ninguém levanta no meio do filme para lavar a louça.
    /// #289 (AD-321): <see cref="AfterMeal"/>: o afazer espera a refeição da casa que está para começar (a comida no fogão, o cônjuge chegando à mesa): a louça se lava depois de comer, uma vez.
    /// #397: <see cref="ReadyWithinMin"/>: e a comida pronta (o alimento <c>ready</c> da despensa) feita em casa há menos que isso, à espera de quem vai comer, também segura o afazer; 0 desliga.</summary>
    public bool HasSession => SessionMaxMin > 0;

    /// <summary>A chave do item no livro de hábitos (<see cref="OncePerDay"/>), feita uma vez: o ranking a consulta a cada escolha.</summary>
    [JsonIgnore] public string DoneKey { get; } = DonePrefix + Id;
    public const string DonePrefix = "pastime:";

    // #300: Invite = id da interação conjunta do catálogo social (ver TV junto): quem começa este lazer chama antes o cônjuge livre em casa; aceito, os dois fazem a atividade a dois; recusado, a pessoa segue sozinha.
}

/// <summary>#357 (AD-307): a falta de companhia na visita do plano. Quem está sem ninguém acordado em casa e com a necessidade do passatempo abaixo de <c>Below</c> pesa a visita com mais <c>PerDeficit</c> por ponto abaixo
/// da linha, e a escolha do plano é a decisão de ir (a vontade do catálogo social escolhe a casa; o costume do escuro e as guardas da visita seguem valendo).</summary>
public sealed record PlanLonely(double Below, double PerDeficit);

/// <summary>Um hábito do dia (#281: a hora vem da PESSOA, não do relógio): a janela abre <c>AfterWakeMin</c> minutos depois de a pessoa acordar (o acordar real dela, <see cref="PlanRhythm"/>) e dura <c>SpanMin</c>; o que ela aprendeu do próprio histórico
/// (quando costuma comer) e o costume social (<c>Custom</c>: uma hora que puxa, de leve) a deslocam. Dentro da janela a pessoa atende <c>Need</c> se ela está abaixo de <c>Below</c> e <b>ainda não cumpriu o hábito hoje</b> (o livro lembra "já almocei hoje";
/// o nível já diz se acabou de comer, mas não se a fome volta antes do fim da janela). A janela se desloca por pessoa (<c>Traits</c>: peso de cada traço × (traço−50)/50 × <c>ShiftMin</c> minutos; mais um sorteio semeado de até
/// <c>JitterMin</c> do plano) e no dia de folga (<c>DayOffMin</c> a mais). <c>Together</c>: com o cônjuge em casa que acabou de cumprir o mesmo hábito, a pessoa o acompanha até esse nível a mais (comer junto); <c>WaitMin</c>:
/// espera até tantos minutos o cônjuge em casa cuja janela do mesmo hábito abre logo (esperar o outro). <c>JoinEarlyMin</c> (#279): quem vê o cônjuge começar a refeição se junta mesmo com a janela própria ainda fechada, até tantos minutos antes dela (os dois começam juntos). <c>Name</c> é o que o diário diz.</summary>
public sealed record PlanHabit(
    string Id, string Name, string Need, double AfterWakeMin, double SpanMin, double Below, int ShiftMin = 0, int DayOffMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Traits = null,
    double Together = 0, int WaitMin = 0, int JoinEarlyMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HabitCustom? Custom = null);

/// <summary>#281: o costume social de um hábito ("janta-se à noite"): a janela da pessoa é puxada <c>Pull</c> (0 a 1) do caminho até a hora <c>Hour</c> do costume que lhe fica mais perto. Pressão suave: a pessoa que acordou às 15h ainda janta tarde.</summary>
public sealed record HabitCustom(double Hour, double Pull);

/// <summary>Antecipação por projeção: até <c>LeadMin</c> minutos antes de sair para o turno a pessoa pergunta, para cada necessidade de <c>Margin</c>, "vou ficar N horas fora: chego à volta com pelo menos esse nível?". O que cai
/// no turno (a queda da necessidade, o que o cargo dá por hora e as pausas do cargo) vem do dado; a margem é o nível mínimo que a pessoa aceita na volta. Quem projeta abaixo da margem atende a necessidade já, na fila, a mais abaixo primeiro.
/// Sem turno nas próximas horas, nada.</summary>
public sealed record PlanAnticipate(int LeadMin, IReadOnlyDictionary<string, double> Margin)
{
    /// <summary>As margens em lista ordenada pela necessidade (percorrer o dicionário aloca um enumerador por chamada no caminho quente).</summary>
    [JsonIgnore] public KeyValuePair<string, double>[] Ordered { get; } = [.. Margin.OrderBy(m => m.Key, StringComparer.Ordinal)];
}

/// <summary>Metas de gasto: na primeira calma do dia em casa (#281: desperta há <c>ReviewAfterAwakeMin</c> minutos, sem sono nem compromisso perto; não há hora do relógio) a pessoa de <c>MinAgeYears</c> pesa os desejos de <c>Items</c>. Compra pelo mesmo caminho do jogador (a loja, a
/// entrega, o lugar na casa): a moeda sai da carteira para o caixa da loja. Só gasta o que passa da <b>reserva</b> mais o preço: a reserva são as contas abertas da casa (com multa) e as que o livro emite nos próximos
/// <c>BillsAheadDays</c> dias, mais a folga <c>Reserve</c>. No máximo <c>MaxPending</c> pedidos a caminho por casa (e um sorteio por casa, meta e dia). Os minutos de olhar de novo: <c>RecheckMin</c> (não estava em casa na primeira
/// vez), <c>ShopRecheckMin</c> (pedido na loja), <c>PlaceMin</c> (pedido no depósito) e <c>PlaceRetryMin</c> (o móvel velho está em uso). <c>TraitScale</c>: pontos de chance por peso de traço.
/// <c>SmallShare</c> (#298, 0 = desligado): a compra pequena (preço até essa fração da meta guardada) não espera a meta: sai do que passa da reserva, como a casa que junta para a cama e ainda compra a estante de 20.
/// <c>Income</c> (#350): a reserva dos desejos conta a comida até a próxima renda e a poupança de quem vive de renda fixa.
/// <c>WishGapDays</c> (#289, AD-321; 0 = desligado): o desejo sem falta sentida (o <c>when</c> sem <c>need</c>, <c>mood</c> nem <c>moment</c>: o presente, a planta a mais, o fogão melhor) só nasce depois de a casa passar
/// tantos dias sem comprar nada pelo plano; o que vem de uma falta sentida (a cama que não descansa, o tédio, a sala feia) segue valendo no dia. Uma pessoa compra por falta, não por rotina.</summary>
public sealed record PlanGoals(
    double Reserve, int MaxPending, IReadOnlyList<PlanGoal> Items,
    int RecheckMin = 30, int ShopRecheckMin = 60, int PlaceMin = 1, int PlaceRetryMin = 20, int MinAgeYears = 18, double TraitScale = 100, int BillsAheadDays = 7, double HelpShare = 0, int SaveDays = 14,
    double SmallShare = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GoalIncome? Income = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int WishGapDays = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GoalBurnt? Burnt = null);

/// <summary>#745: o desejo de repor cada peça que o fogo levou (<c>goals.burnt</c>): a chance por dia, em %, e a razão dita no diário (<c>{who}</c>, <c>{item}</c>). A casa junta dinheiro para ela, se faltar.</summary>
public sealed record GoalBurnt(double Chance, string Reason);

/// <summary>#350 (AD-309): o orçamento até a próxima renda na reserva dos desejos (<c>goals.income</c>). <c>FoodShare</c>: a fração da comida prevista até a renda (o que a casa ainda vai comprar até lá, até a
/// linha da compra grande, ao preço do fresco) que fica guardada. Quem vive de renda fixa (ninguém da casa trabalha e alguém recebe a aposentadoria) guarda as contas até o próximo pagamento (se ele vem
/// depois de <c>BillsAheadDays</c>) e a poupança <c>FixedKeep</c> da renda de cada pagamento, pesada pelos traços (<c>FixedTraits</c>: peso·(traço−50)/50) e pela idade (<c>FixedPerYear</c> por ano acima
/// da idade da aposentadoria): a pessoa cuidadosa e a mais velha pensam duas vezes antes de gastar.</summary>
public sealed record GoalIncome(
    double FoodShare = 1, double FixedKeep = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? FixedTraits = null,
    double FixedPerYear = 0);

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
/// que vira desejo: ficou exausto, entediado, o cômodo feio) e <c>unemployed</c>/<c>employed</c>.
/// #305: <c>faith</c> (a fé da pessoa abaixo ou acima), <c>weekday</c> (o dia da semana do mundo, de <c>Min</c> a <c>Max</c>, 0 = o primeiro) e <c>hour</c> (a hora do dia, de <c>Above</c> até antes de <c>Below</c>).</summary>
public sealed record PlanClause(
    string Kind, string Id = "", double? Below = null, double? Above = null, int? Max = null, int? Min = null);

/// <summary>#281 (ADR-0055, emenda do ADR-0054): o ritmo pessoal emerge do estado da pessoa, não de um relógio. <c>Chronotype</c>: o traço madrugador/noturno (peso por traço da personalidade e um sorteio fixo da pessoa, em minutos; mais tarde = positivo);
/// <c>AfterSunriseMin</c>: o acordar de quem não tem compromisso nem hábito, depois do nascer do sol do motor (<c>FallbackSunriseHour</c> sem o tempo); <c>LearnShare</c>/<c>MaxLearnMin</c>: quanto cada dia pesa no hábito aprendido (média móvel do que a pessoa de fato fez) e o desvio máximo; <c>MaxCycleHours</c>: um acordar
/// mais velho que isto não é mais o dia de hoje; <c>Bed</c>: o cansaço, o escuro, o cônjuge e o compromisso que mandam deitar; <c>Spouse</c>: o cônjuge que levanta acorda quem dorme de sono leve; <c>Goals</c>: quando olhar as compras (depois de quanto tempo quieto em casa).</summary>
public sealed record PlanRhythm(
    IReadOnlyDictionary<string, double> ChronoTraits, double ChronoSpreadMin, double ChronoDrawMin, double AfterSunriseMin, double FallbackSunriseHour,
    double LearnShare, double MaxLearnMin, double MaxCycleHours, PlanBed Bed, PlanNoise Noise, int ReviewAfterAwakeMin = 600, double MinSleepHours = 4, double TripReturnMin = 90, double StartWakeHour = 7,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanDoors? Doors = null);

/// <summary>#325: a porta como estado do mundo (aberta, fechada, trancada). <c>OpenShare</c>: a fração de <c>noise.wallDb</c> que a porta aberta abafa (a fechada abafa como parede); <c>InnerStart</c>/<c>FrontStart</c>: o estado de
/// partida das portas de dentro e da porta da rua. Quem fecha e por quê: <c>PrivateUses</c> (o banho, o vaso: quem começa fecha a porta do cômodo, e tranca com <c>PrivateLock</c>; quem está fora bate e espera);
/// o quarto ao deitar (<c>CloseIfAwake</c>: alguém acordado em casa, o barulho e a luz; <c>CloseIfMate</c>: outra pessoa dormindo no quarto, o casal; <c>ColdBelowC</c>: o frio; acima de <c>HotAboveC</c> quem dorme só deixa aberta;
/// <c>ShutForNoise</c>: quem vai fazer barulho (um uso ou uma conversa com volume no dado) fecha antes a porta do cômodo de quem dorme);
/// a porta da rua (<c>LockAtNight</c>: o último a deitar tranca; <c>LockWhenEmpty</c>: o último a sair tranca; <c>AirAboveC</c>: de dia, com calor e alguém acordado em casa, fica aberta para ventilar, conferido a cada <c>CheckMin</c>).</summary>
public sealed record PlanDoors(double OpenShare, string InnerStart, string FrontStart, IReadOnlyList<string> PrivateUses, bool PrivateLock, bool CloseIfAwake, bool CloseIfMate,
    double? ColdBelowC, double? HotAboveC, bool LockAtNight, bool LockWhenEmpty, double? AirAboveC, int CheckMin, bool ShutForNoise = false);

/// <summary>#325: o barulho dos passos de quem anda pela casa (um sorteio por trajeto, não por passo). <c>Db</c> na fonte; <c>NightDb</c> no escuro (quem anda de madrugada pisa leve: negativo);
/// <c>HurryDb</c> com uma necessidade crítica (a bexiga a zero corre: soma ao escuro); <c>WeightDb</c> por corpo (a compleição de 0 a 100, ±1 em 0 e 100); <c>StairDb</c> no trajeto que troca de andar; <c>Floors</c> pelo piso
/// da casa (<c>wood</c>, <c>stone</c>: a madeira range); <c>Name</c> é o que se diz a quem os passos acordam ("Passos").</summary>
public sealed record PlanFootsteps(double Db, double NightDb, double HurryDb, double WeightDb, double StairDb, string Name, IReadOnlyDictionary<string, double>? Floors = null);

/// <summary>Quando deitar (#281): a pessoa vai à cama quando o sono cai abaixo da <c>Line</c> de agora: a base mais <c>DarkPts</c> no escuro (luz do motor), o cronotipo (<c>ChronoPts</c> por <c>ChronoSpreadMin</c> de adianto), <c>SpousePts</c> se o cônjuge em casa já dorme,
/// <c>HabitPts</c> perto da hora que ela costuma deitar (aprendida; rampa de <c>HabitRampMin</c>), <c>CustomPts</c> do costume (<see cref="PlanCustom"/>: pressão suave, nunca portão), e a linha vira 100 se, deitando agora, não descansaria antes de sair para o compromisso
/// (<c>NeedMarginMin</c> de folga, mais <c>PrepMin</c>). Não deita com o sono acima de <c>NeverAbove</c>. <c>AwakePts</c>: o cansaço de ficar de pé, que cresce em rampa de <c>AwakeRampMin</c> depois de <c>AwakeFromMin</c> minutos desde o acordar real (quem passa a noite em pé acaba na cama mesmo sem sono medido).
/// <c>MissedNightPts</c> (#387): a noite perdida. Quem passou acordado pelo vale do próprio relógio do corpo (<c>MissedNightBeforeWakeMin</c> antes do acordar esperado dela, o cronotipo e o hábito dentro), já de pé há <c>MissedNightAwakeMin</c>
/// ou mais nesse vale (o turno da noite, a madrugada em claro; não quem só madrugou), soma a pressão até dormir de verdade: o sono do dia depois da noite em claro.
/// <c>NapCycleMin</c> (#399): um ciclo de sono útil. De dia (luz do motor), quem tem o próximo compromisso (a saída menos <c>PrepMin</c>) a menos que isso não deita: nem pela linha da cama nem pela volta à cama depois do barulho (0 desliga).</summary>
public sealed record PlanBed(
    double Line, double DarkPts, double ChronoPts, double SpousePts, double HabitPts, int HabitRampMin, double CustomPts, PlanCustom Custom, int NeedMarginMin, int PrepMin, double NeverAbove, double AwakePts = 0, int AwakeFromMin = 900, int AwakeRampMin = 240,
    double MissedNightPts = 0, int MissedNightBeforeWakeMin = 120, int MissedNightAwakeMin = 180, int NapCycleMin = 0);

/// <summary>Costume social como pressão suave (#281): <c>Hour</c> é a hora do dia que o costume prefere; o efeito cresce em rampa de <c>SpanMin</c> minutos até ela e fica nela. Nunca é um portão: é um peso que soma ao que o corpo já diz.</summary>
public sealed record PlanCustom(double Hour, int SpanMin);

/// <summary>#281: o cônjuge que levanta acorda quem dorme de sono leve (o sono acima de <c>LightAbove</c>); quem o corpo ainda pede não acorda.</summary>
/// <summary>O cônjuge que levanta só acorda quem já está descansado (<c>LightAbove</c>, o sono) e cujo próprio acordar esperado cai em até <c>WithinMin</c> minutos: quem ainda precisa de sono ou tem o turno bem mais tarde continua dormindo.</summary>
/// <summary>#281 (17c): o barulho que acorda. <c>Uses</c>: o volume (dB) de cada uso de objeto ao começar; o que chega ao dorminhoco é o volume menos <c>PerMeterDb</c> por metro e <c>WallDb</c> por parede (cômodo diferente);
/// o limiar dele é <c>ThresholdDb</c> mais o sono fundo (<c>DeepDb</c> no início do sono, caindo até zero em <c>DeepHours</c>), o cansaço (<c>TiredDb</c> com o sono vazio) e a sensibilidade da pessoa (±<c>SensitivityDb</c>, sorteio semeado);
/// a chance de acordar sobe de 0 a 1 em <c>RangeDb</c> acima do limiar. Um sorteio semeado por ruído (não por tick).
/// #283: <c>Social</c> é o volume da conversa por id da interação (ao começar); <c>Events</c> os barulhos de evento (<c>doorbell</c>, <c>alarm</c>, <c>door</c>, <c>car</c>: volume e o nome dito ao jogador);
/// <c>Continuous</c> os usos e conversas que seguem tocando (a TV, o chuveiro), que sorteiam de novo quando o sono de quem dorme muda de faixa (<c>Bands</c> faixas até <c>DeepHours</c>; 0 desliga).</summary>
public sealed record PlanNoise(IReadOnlyDictionary<string, double> Uses, double PerMeterDb, double WallDb, double ThresholdDb, double DeepDb, double DeepHours, double TiredDb, double SensitivityDb, double RangeDb,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Social = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, PlanNoiseEvent>? Events = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Continuous = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Bands = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanFootsteps? Footsteps = null);

/// <summary>#283: um barulho de evento: o volume na fonte e o nome dito a quem ele acorda ("Campainha").</summary>
public sealed record PlanNoiseEvent(double Db, string Name);
