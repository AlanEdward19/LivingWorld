namespace LivingWorld.Simulation.Careers;

/// <summary>#263: o emprego de uma pessoa: a carreira e o nível (do catálogo <c>Careers</c>), o empregador (um <c>Workplace</c> com caixa: quem paga é ele), a
/// sequência de bons e maus turnos (promoção e rebaixamento), as faltas seguidas e, durante o turno, o instante em que o corpo volta (<see cref="ReturnMs"/> &gt; 0 =
/// fora, no trabalho). Nada de sistema paralelo: o salário sai do <c>Treasury</c> do empregador para a carteira (<c>Npc.Wallet</c>), a cidade retém a mesma alíquota da folha.</summary>
public sealed class CareerJob
{
    public long Npc { get; set; }
    public string Career { get; set; } = "";
    public int Level { get; set; }
    public long Employer { get; set; }
    public int Good { get; set; }
    public int Bad { get; set; }
    public int Absences { get; set; }

    /// <summary>Desempenho do último turno (0–100); -1 enquanto nunca trabalhou.</summary>
    public int Score { get; set; } = -1;
    public int Shifts { get; set; }
    public long Earned { get; set; }

    /// <summary>#423: turnos seguidos que o empregador pagou a menos (caixa curto); o turno pago inteiro zera. Chega a <c>unpaidShiftsToLeave</c> e o empregador dispensa.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Unpaid { get; set; }

    /// <summary>#694: quando a pessoa foi contratada, no mundo com a folga da folha (<c>cashReserveDays</c>): quem sai primeiro é o mais novo de casa. Nulo: sem a regra, ou contratada antes dela.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? HiredMs { get; set; }

    /// <summary>Último dia (do calendário do mundo) com turno cumprido ou falta registrada: um turno por dia.</summary>
    public long ShiftDay { get; set; } = -1;

    /// <summary>Do turno em curso: a saída, a chegada (nunca antes do começo), o fim do trabalho, a volta e o desempenho já medido na saída. 0 = em casa.</summary>
    public long DepartMs { get; set; }
    public long ArriveMs { get; set; }
    public long WorkEndMs { get; set; }
    public long ReturnMs { get; set; }
    public int PendingScore { get; set; }

    /// <summary>#270: até onde o turno em curso já deu seus efeitos (hora a hora e as pausas). 0 = nada ainda.</summary>
    public long AwayAppliedMs { get; set; }

    /// <summary>#278 (P1-c): o tempo de ida de casa ao empregador, do caminho real, guardado de forma canônica (salvo e no hash) em vez de recalculado a cada leitura (gerar a planta e o caminho custava mais que o plano todo).
    /// Vale enquanto a casa (<see cref="CommuteHome"/>), o empregador (<see cref="CommuteEmployer"/>) e o dia (<see cref="CommuteDay"/>, dia + 1; 0 = nunca calculado) são os de agora; quem renova é o <c>CareerSystem</c> (uma vez por dia) e a contratação.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long CommuteMs { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long CommuteHome { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long CommuteEmployer { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long CommuteDay { get; set; }

    /// <summary>#349: a marmita deste turno: a fração da fome da pausa que ela mata (0: não levou, ou já comeu).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double Lunchbox { get; set; }

    /// <summary>#285: do turno no local (cargo <c>OnSite</c>) em curso: o tempo já contado no posto (paga, treina e mede o desempenho no fim) e se o corpo estava no posto na última passada horária
    /// (a hora que começa no posto conta inteira; quem sai no meio deixa de contar da próxima). 0/falso fora do turno no local.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long WorkedMs { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool OnPost { get; set; }

    /// <summary>#491: o chamado de fora do mapa em curso (o ofício fora do bairro): a volta (0 = nenhum; o corpo está fora do mapa até lá) e a mão de obra que a economia de fora paga na volta.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long CallBackMs { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long CallLabor { get; set; }
}

/// <summary>#498: uma peça na bancada da oficina de um empregador (<see cref="Employer"/>): o objeto do catálogo de comprar e o recurso em que a loja o guarda, a encomenda de fora (<see cref="Price"/>
/// &gt; 0: o preço que a economia de fora paga quando a peça sai; 0 = para a prateleira), se o material já saiu do estoque (<see cref="Started"/>), o tempo de trabalho já feito e o que a peça pede.
/// Canônico: a próxima hora do marceneiro, o caixa da loja e o estoque dependem dela.</summary>
public sealed class CraftOrder
{
    public long Seq { get; set; }
    public long Employer { get; set; }
    public string Object { get; set; } = "";
    public int Resource { get; set; }
    public long Price { get; set; }
    public long AtMs { get; set; }
    public bool Started { get; set; }
    public long DoneMs { get; set; }
    public long NeedMs { get; set; }

    /// <summary>#304: a peça de um inventor (o protótipo dele) ou a primeira cópia de quem ainda não a sabe fazer: só <see cref="Maker"/> a leva adiante. Nulo = peça comum da bancada (0 é um morador).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? Maker { get; set; }
}

/// <summary>#263: a conta de uma casa (<c>Household</c>) para um tipo de conta do catálogo: o uso medido desde a última emissão, a conta aberta (valor, multa, vencimento),
/// o próximo dia de emissão e se o serviço está cortado.</summary>
public sealed class BillState
{
    public long Household { get; set; }
    public string Bill { get; set; } = "";
    public double Usage { get; set; }
    public long Open { get; set; }

    /// <summary>#1426: quanto de <see cref="Open"/> é o imposto sobre a poupança da casa.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long SavingsTax { get; set; }

    public long Fee { get; set; }
    public long DueMs { get; set; }
    public long NextIssueDay { get; set; }
    public bool Warned { get; set; }
    public bool Cut { get; set; }
    public long Paid { get; set; }

    /// <summary>#263: o aviso de despejo desta conta em atraso já saiu (volta a falso quando ela é paga).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool EvictWarned { get; set; }
}

/// <summary>#263: a casa <see cref="Household"/> mora de aluguel: o imóvel é de <see cref="Landlord"/> (a pessoa que recebe o aluguel).</summary>
public sealed class Tenancy
{
    public long Household { get; set; }
    public long Landlord { get; set; }

    /// <summary>#1366: o aluguel combinado de quem alugou por anúncio (0 = o do catálogo de contas) e o prédio do contrato (nulo = o da casa autorada).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long Rent { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? Building { get; set; }
}

/// <summary>#263: um aviso para a tela (a casa toda quando <see cref="Npc"/> é 0): pagamento, conta, promoção, hora do trabalho. <see cref="Id"/> cresce sempre, o cliente
/// mostra o que ainda não viu; <see cref="Verb"/> é a ação que o aviso oferece (<c>go</c>, <c>pay</c>).</summary>
public sealed class CareerNotice
{
    public long Id { get; set; }
    public long Ms { get; set; }
    public long Npc { get; set; }
    public long Household { get; set; }
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
    public long Amount { get; set; }
    public string? Verb { get; set; }
}

/// <summary>#263: uma busca de emprego feita (o jornal, o computador): vale por <c>searchValidHours</c> e lista as vagas do mundo naquele momento.</summary>
public sealed class JobSearched
{
    public long Npc { get; set; }
    public long AtMs { get; set; }

    /// <summary>#268: a candidatura que espera o corpo chegar ao empregador (o "ir até" do jornal): a carreira e o empregador; vazia = nenhuma.</summary>
    public string? PendingCareer { get; set; }
    public long PendingEmployer { get; set; }

    /// <summary>#246 (5º teste, AD-237): o instante da entrevista marcada (a abertura do empregador, quando a candidatura veio fora do atendimento); a vaga fica em
    /// <see cref="PendingCareer"/>/<see cref="PendingEmployer"/>. Zero = nenhuma (omitido do snapshot, o mundo de antes não muda).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long InterviewAtMs { get; set; }

    /// <summary>#279 (15c): a ida de quem ninguém conduz ao empregador é uma viagem de verdade, como a do turno: o corpo sai de casa em <see cref="LeaveMs"/>, fica no empregador (fora do mapa, <c>IsAway</c>) e só volta em
    /// <see cref="BackMs"/>. Zero = nenhuma viagem.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long LeaveMs { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long BackMs { get; set; }
    /// <summary>O corpo já saiu de casa para a candidatura (e ainda não voltou).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Out { get; set; }
}

/// <summary>#272: uma visita em curso (esparsa; o NPC que visita, ninguém conduz): <see cref="Stage"/> é <c>walk</c> (anda até a porta), <c>ring</c> (toca a campainha e espera ser atendido), <c>inside</c> (é recebido) ou <c>leave</c>
/// (volta para casa). <see cref="Seq"/> muda a cada fase: o evento agendado de uma fase velha é ignorado. <see cref="Asker"/> é o corpo que o jogador conduz e que foi avisado da campainha (nulo: atende um NPC).</summary>
public sealed class VisitState
{
    public long Visitor { get; set; }
    public long Host { get; set; }
    public long Building { get; set; }
    public long Home { get; set; }
    public string Stage { get; set; } = "walk";
    public long Seq { get; set; }
    public long StartedMs { get; set; }
    public long UntilMs { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? Asker { get; set; }

    /// <summary>#305: a interação do catálogo que levou a pessoa até lá (pedir a bênção); nula na visita de sempre.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Purpose { get; set; }
}

/// <summary>#277: a intenção de visita que não se cumpriu (ninguém atendeu, ou o motivo era passageiro): quem queria ir, a qual casa (<see cref="HomeId"/>: #278, a intenção é para o domicílio, quem atende varia), quantas vezes tentou, a última tentativa e por que não deu. <c>GaveUpMs</c> &gt; 0: desistiu
/// (e lembra o porquê até o prazo da memória do dado). Esparso: nulo até a primeira (fora do snapshot e do hash).</summary>
public sealed class VisitIntent
{
    public long Visitor { get; set; }
    public long Host { get; set; }

    /// <summary>#278: o domicílio visitado (a chave da intenção) e o de quem visita quando a intenção nasceu (quem se mudou ou morreu perde a intenção).</summary>
    public long HomeId { get; set; }
    public long FromHome { get; set; }
    public long FirstMs { get; set; }
    public long LastMs { get; set; }
    public int Tries { get; set; }
    public string Why { get; set; } = "";
    public long GaveUpMs { get; set; }
}

/// <summary>#378 (AD-317): o que a pessoa viu num lugar de ver gente (o largo, o mercado), na célula <see cref="X"/>,<see cref="Y"/>: desde quando está lá sem ninguém ao alcance de uma conversa
/// (<see cref="AloneSinceMs"/>, 0 = não está ou viu gente) e quando desistiu dele por estar vazio (<see cref="GaveUpMs"/>, 0 = não lembra vazio). Crença, não verdade: só o que ela viu. Canônico: alimenta a escolha da saída.</summary>
public sealed class OutingSeen
{
    public long Npc { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public long AloneSinceMs { get; set; }
    public long GaveUpMs { get; set; }

    /// <summary>#525: a lembrança seguinte da mesma pessoa em <see cref="CareerLedger"/>. Derivado, fora do gravado.</summary>
    internal OutingSeen? Next;
}

/// <summary>#278: o hábito do plano do dia que a pessoa cumpriu (<see cref="Day"/> do calendário do mundo, <see cref="AtMs"/> o instante): o hábito não pede de novo no mesmo dia, e o cônjuge o vê para comer junto.</summary>
public sealed class HabitDone
{
    public long Npc { get; set; }
    public string Habit { get; set; } = "";
    public long Day { get; set; }
    public long AtMs { get; set; }
}

/// <summary>#295: a sessão de passatempo em curso de uma pessoa: o item do plano (<see cref="Item"/>) e até quando ela fica nele (<see cref="UntilMs"/>, instante do mundo).</summary>
/// <summary>#297 (AD-326): a saída de casa por passatempo em curso. <c>Item</c>: o id do passatempo; <c>Place</c>: walk/shop/square; <c>Stage</c>: <c>away</c> (fora do mapa, caminhando ou na loja), <c>go</c> (a caminho do largo)
/// ou <c>there</c> (no largo); <c>LeftMs</c>: quando saiu (os efeitos contam dali); <c>BackMs</c>: a volta marcada (fora do mapa) ou o fim da estada no largo; <c>StayMs</c>: quanto fica no largo depois de chegar; <c>X</c>/<c>Y</c>: o largo;
/// <c>Store</c>: a loja olhada. Canônico: a volta, a estada e o que a pessoa faz dependem dele.</summary>
public sealed class OutingState
{
    public long Npc { get; set; }
    public string Item { get; set; } = "";
    public string Place { get; set; } = "";
    public string Stage { get; set; } = "";
    public long LeftMs { get; set; }
    public long BackMs { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long StayMs { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int X { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Y { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long Store { get; set; }

    /// <summary>#1027: na feira (<c>stall</c>, quem vende; <c>fair</c>, quem passeia): a chegada à barraca <see cref="Stall"/> (fica <see cref="StayMs"/> nela) e as moedas que as vendas já renderam a quem vende.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long AtMs { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Stall { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long Earned { get; set; }
}

public sealed class PastimeSession
{
    public long Npc { get; set; }
    public string Item { get; set; } = "";
    public long UntilMs { get; set; }

    /// <summary>#300: a sessão é a dois (ver TV junto): o cônjuge com quem a pessoa a começou; 0 = sozinha. Entre um trecho e outro os dois seguem juntos sem novo convite.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long With { get; set; }
}

/// <summary>#281: o ritmo de uma pessoa, aprendido do próprio histórico e canônico (alimenta a decisão: o acordar de hoje, a hora que ela costuma deitar). <see cref="Asleep"/>: dormia na última vez que o motor olhou; <see cref="WokeMs"/> e <see cref="SleptMs"/>: o último acordar e o último deitar
/// observados (instantes do mundo); <see cref="WakeShiftMin"/>: quanto o acordar real se afasta do esperado (nascer do sol + cronotipo), média móvel; <see cref="BedMin"/>: a hora (minutos do dia) em que ela costuma deitar, média móvel circular, 0 até a primeira vez (<see cref="BedKnown"/>); <see cref="Meals"/>: por hábito, o desvio
/// aprendido do começo da janela, em minutos (<c>Min</c> vale hoje; <c>Pending</c> é o que ela aprendeu hoje e vale desde o próximo acordar).</summary>
public sealed class PersonRhythm
{
    public long Npc { get; set; }
    public bool Asleep { get; set; }
    public long WokeMs { get; set; }
    public long SleptMs { get; set; }
    public double WakeShiftMin { get; set; }
    public double BedMin { get; set; }
    public bool BedKnown { get; set; }
    /// <summary>Acordou de um sono longo e ainda não valeu como o acordar do dia: vale se a pessoa fica de pé por <c>tripReturnMin</c>; volta à cama antes, era só uma ida ao banheiro (0: nada pendente).</summary>
    public long PendingWokeMs { get; set; }
    /// <summary>#281 (17d): quando o barulho acordou a pessoa por último (0: nunca); quem ainda está cansado nesse tempo (`wake.backToBedMin`) volta à cama.</summary>
    public long InterruptedMs { get; set; }
    public List<MealShift>? Meals { get; set; }
}

/// <summary>#281: o desvio aprendido de um hábito de uma pessoa (minutos a mais ou a menos que o da janela do dado).</summary>
public sealed class MealShift
{
    public string Habit { get; set; } = "";

    /// <summary>O que vale no dia de hoje (não muda até o próximo acordar).</summary>
    public double Min { get; set; }

    /// <summary>O que a pessoa aprendeu hoje (vale a partir do próximo acordar).</summary>
    public double Pending { get; set; }
}

/// <summary>#278: o domicílio que já fez a compra do plano do dia no dia <see cref="Day"/> (uma por domicílio por dia: o cônjuge não compra outra na segunda olhada). Um por domicílio, o último dia.</summary>
public sealed class GoalBought
{
    public long Household { get; set; }
    public long Day { get; set; }
}

/// <summary>#279 (15c): até que instante o turno comum de <see cref="Npc"/> já foi pago (a hora cheia e o fim do turno não pagam duas vezes o mesmo pedaço, qualquer que seja a ordem dos sistemas).</summary>
public sealed class PlainPaid
{
    public long Npc { get; set; }
    public long UntilMs { get; set; }
}

/// <summary>#279 (15c): uma marca ligada na casa <see cref="Building"/> (a louça na pia, do bloco <c>DayPlan.marks</c>): estado da casa, não da pessoa; não vence sozinho.</summary>
public sealed class HomeMark
{
    public long Building { get; set; }
    public string Id { get; set; } = "";
}

/// <summary>#279: o desejo para o qual a casa guarda dinheiro (um por domicílio): a meta <see cref="Goal"/> do plano do dia, o preço que falta alcançar e o dia em que começou a guardar. Estado que alimenta decisão: canônico.</summary>
public sealed class GoalSaving
{
    public long Household { get; set; }
    public string Goal { get; set; } = "";
    public long Price { get; set; }
    public long SinceDay { get; set; }
}

/// <summary>#263: o livro de carreiras e contas do mundo (esparso, ordenado por pessoa e por casa). Nulo no mundo enquanto o cenário não emprega ninguém: fora do
/// snapshot e do hash. Quem muda é o motor (turno, pagamento, conta); o cliente só mostra o que ele diz.</summary>
public sealed partial class CareerLedger
{
    public List<CareerJob> Jobs { get; set; } = [];
    public List<BillState> Bills { get; set; } = [];
    public List<CareerNotice> Notices { get; set; } = [];
    public List<JobSearched> Searches { get; set; } = [];
    public long NextNotice { get; set; } = 1;

    /// <summary>#268: quem desligou o livre-arbítrio do corpo (esparso, em ordem): o corpo conduzido sem ordem não se cuida sozinho. O padrão (ligado ou não) é do dado das necessidades.</summary>
    public List<long> FreeWillSet { get; set; } = [];

    /// <summary>#272: as visitas de vizinhos em curso (nulo até a primeira: fora do snapshot e do hash) e o contador que numera cada fase.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<VisitState>? Visits { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long NextVisit { get; set; }

    /// <summary>#278: os hábitos do plano do dia já cumpridos (um por pessoa e hábito, o último dia): "já almocei hoje". Estado que alimenta a decisão, por isso canônico (nulo até o primeiro: fora do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<HabitDone>? HabitsDone { get; set; }

    /// <summary>#278: as compras do plano do dia já feitas (um por domicílio, em ordem de domicílio). Nulo até a primeira.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<GoalBought>? GoalsBought { get; set; }

    /// <summary>#279: o que cada casa está guardando dinheiro para comprar (um por domicílio, em ordem de domicílio). Nulo até o primeiro.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<GoalSaving>? GoalSavings { get; set; }

    /// <summary>#281: o ritmo aprendido de cada pessoa (em ordem de pessoa). Nulo até a primeira. Canônico: o acordar de hoje e a hora que ela costuma deitar alimentam a decisão.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<PersonRhythm>? Rhythms { get; set; }

    /// <summary>#498: as peças nas bancadas das oficinas (encomendas de fora e a da prateleira), em ordem de chegada. Nulo até a primeira (fora do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<CraftOrder>? Crafts { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long NextCraft { get; set; }

    public PersonRhythm? RhythmOf(long npc)
    {
        var list = Rhythms;
        if (list is null) return null;
        int lo = 0, hi = list.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (list[mid].Npc == npc) return list[mid];
            if (list[mid].Npc < npc) lo = mid + 1; else hi = mid - 1;
        }

        return null;
    }

    /// <summary>O ritmo da pessoa, criado na posição ordenada se ainda não há.</summary>
    public PersonRhythm RhythmFor(long npc)
    {
        var list = Rhythms ??= [];
        int lo = 0, hi = list.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (list[mid].Npc == npc) return list[mid];
            if (list[mid].Npc < npc) lo = mid + 1; else hi = mid - 1;
        }

        var created = new PersonRhythm { Npc = npc };
        list.Insert(lo, created);
        return created;
    }

    /// <summary>#277: as intenções de visita pendentes ou desistidas (nulo até a primeira).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<VisitIntent>? VisitIntents { get; set; }

    /// <summary>#378: o que cada pessoa viu nos lugares de ver gente (em ordem de pessoa e célula). Nulo até o primeiro.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<OutingSeen>? OutingsSeen
    {
        get
        {
            if (!HasOutings) return null;
            var all = new List<OutingSeen>(_outings!.Count);
            foreach (var first in _outings.Values)
                for (var seen = first; seen is not null; seen = seen.Next) all.Add(seen);
            all.Sort(static (a, b) => a.Npc != b.Npc ? a.Npc.CompareTo(b.Npc) : a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
            return all;
        }
        set
        {
            _outings = null;
            foreach (var seen in value ?? []) AddOuting(seen);
        }
    }

    // #525 (custo): as lembranças por pessoa. Uma lista só, em ordem, deslocava metade da vila a cada uma que entrava ou saía e a busca nela ia de objeto em objeto; a ordem só importa
    // para o gravado, que a monta em OutingsSeen (uma cópia: quem muda o livro usa AddOuting e RemoveOuting)
    private Dictionary<long, OutingSeen>? _outings;

    /// <summary>#525: alguém lembra algo dos lugares de ver gente.</summary>
    internal bool HasOutings => _outings is { Count: > 0 };

    /// <summary>#525: a primeira lembrança da pessoa (as outras por <see cref="OutingSeen.Next"/>, sem ordem), ou nulo. Só lê.</summary>
    internal OutingSeen? OutingsOf(long npc) => _outings is not null && _outings.TryGetValue(npc, out var first) ? first : null;

    internal void AddOuting(OutingSeen seen)
    {
        seen.Next = OutingsOf(seen.Npc);
        (_outings ??= [])[seen.Npc] = seen;
    }

    /// <summary>#156: tira todas as lembranças da pessoa (quem foi arquivado); diz se havia alguma.</summary>
    internal bool RemoveOutingsOf(long npc) => _outings is not null && _outings.Remove(npc);

    internal void RemoveOuting(OutingSeen seen)
    {
        if (OutingsOf(seen.Npc) is not { } first) return;
        if (ReferenceEquals(first, seen))
        {
            if (seen.Next is { } next) _outings![seen.Npc] = next;
            else _outings!.Remove(seen.Npc);
        }
        else
        {
            var before = first;
            while (before.Next is { } at && !ReferenceEquals(at, seen)) before = at;
            if (before.Next is null) return;
            before.Next = seen.Next;
        }
        seen.Next = null;
    }

    /// <summary>#279 (15c): as marcas ligadas nas casas (em ordem de casa e id). Nulo até a primeira; volta a nulo quando a última se apaga.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<HomeMark>? HomeMarks { get; set; }

    /// <summary>#279 (15c): o turno comum pago até aqui, por pessoa (em ordem de pessoa). Nulo até o primeiro.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<PlainPaid>? PlainPaids { get; set; }

    /// <summary>#263: as casas que moram de aluguel e quem é o locador, em ordem de casa. Nulo sem nenhuma (o hash dos outros mundos não muda).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<Tenancy>? Tenancies { get; set; }

    public Tenancy? TenancyOf(long household)
    {
        if (Tenancies is not { } list) return null;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Household == household) return list[i];
        return null;
    }

    public void SetTenancy(long household, long landlord)
    {
        var list = Tenancies ??= [];
        list.RemoveAll(t => t.Household == household);
        int at = list.FindIndex(t => t.Household > household);
        var tenancy = new Tenancy { Household = household, Landlord = landlord };
        if (at < 0) list.Add(tenancy); else list.Insert(at, tenancy);
    }

    /// <summary>#297: as saídas de casa por passatempo em curso, em ordem de pessoa. Nulo sem nenhuma (fora do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<OutingState>? Outings { get; set; }

    /// <summary>#295: as sessões de passatempo em curso, em ordem de pessoa. Nulo sem nenhuma.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<PastimeSession>? Sessions { get; set; }

    public PastimeSession? SessionOf(long npc)
    {
        if (Sessions is not { } list) return null;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Npc == npc) return list[i];
        return null;
    }

    public void SetSession(long npc, string item, long untilMs, long with = 0)
    {
        var list = Sessions ??= [];
        int at = 0;
        while (at < list.Count && list[at].Npc < npc) at++;
        if (at < list.Count && list[at].Npc == npc) { list[at].Item = item; list[at].UntilMs = untilMs; list[at].With = with; }
        else list.Insert(at, new PastimeSession { Npc = npc, Item = item, UntilMs = untilMs, With = with });
    }

    /// <summary>Tira a sessão da pessoa; devolve se havia uma.</summary>
    public bool ClearSession(long npc)
    {
        if (Sessions is not { } list || list.RemoveAll(s => s.Npc == npc) == 0) return false;
        if (list.Count == 0) Sessions = null;
        return true;
    }

    public long PlainPaidUntil(long npc)
    {
        if (PlainPaids is not { } list) return 0;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Npc == npc) return list[i].UntilMs;
        return 0;
    }

    public void SetPlainPaid(long npc, long untilMs)
    {
        var list = PlainPaids ??= [];
        int at = 0;
        while (at < list.Count && list[at].Npc < npc) at++;
        if (at < list.Count && list[at].Npc == npc) list[at].UntilMs = untilMs;
        else list.Insert(at, new PlainPaid { Npc = npc, UntilMs = untilMs });
    }

    public bool HomeMarked(long building, string id)
    {
        if (HomeMarks is not { } list) return false;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Building == building && list[i].Id == id) return true;
        return false;
    }

    /// <summary>Liga (<paramref name="on"/>) ou desliga a marca na casa; devolve se algo mudou.</summary>
    public bool SetHomeMark(long building, string id, bool on)
    {
        if (HomeMarked(building, id) == on) return false;
        if (!on)
        {
            HomeMarks!.RemoveAll(m => m.Building == building && m.Id == id);
            if (HomeMarks.Count == 0) HomeMarks = null;
            return true;
        }

        var list = HomeMarks ??= [];
        int at = 0;
        while (at < list.Count && (list[at].Building < building || list[at].Building == building && string.CompareOrdinal(list[at].Id, id) < 0)) at++;
        list.Insert(at, new HomeMark { Building = building, Id = id });
        return true;
    }

    // ---- #278: "já almocei hoje" e "já comprei hoje": listas ordenadas (pessoa e hábito; domicílio), busca binária, ordem canônica independente da ordem dos eventos ----

    private static int Compare(HabitDone d, long npc, string habit) => d.Npc != npc ? d.Npc.CompareTo(npc) : string.CompareOrdinal(d.Habit, habit);

    /// <summary>O registro do hábito <paramref name="habit"/> da pessoa (nulo se nunca cumpriu); busca binária.</summary>
    public HabitDone? HabitDoneOf(long npc, string habit)
    {
        var list = HabitsDone;
        if (list is null) return null;
        int lo = 0, hi = list.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1, c = Compare(list[mid], npc, habit);
            if (c == 0) return list[mid];
            if (c < 0) lo = mid + 1; else hi = mid - 1;
        }

        return null;
    }

    /// <summary>Marca o hábito como cumprido no dia <paramref name="day"/>, no instante <paramref name="atMs"/> (cria na posição ordenada ou atualiza o registro da pessoa e do hábito).</summary>
    public void MarkHabitDone(long npc, string habit, long day, long atMs)
    {
        var list = HabitsDone ??= [];
        int lo = 0, hi = list.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1, c = Compare(list[mid], npc, habit);
            if (c == 0) { list[mid].Day = day; list[mid].AtMs = atMs; return; }
            if (c < 0) lo = mid + 1; else hi = mid - 1;
        }

        list.Insert(lo, new HabitDone { Npc = npc, Habit = habit, Day = day, AtMs = atMs });
    }

    public GoalSaving? SavingOf(long household)
    {
        if (GoalSavings is not { } list) return null;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Household == household) return list[i];
        return null;
    }

    public void SetSaving(long household, string goal, long price, long day)
    {
        var list = GoalSavings ??= [];
        int at = 0;
        while (at < list.Count && list[at].Household < household) at++;
        if (at < list.Count && list[at].Household == household) { list[at].Goal = goal; list[at].Price = price; list[at].SinceDay = day; }
        else list.Insert(at, new GoalSaving { Household = household, Goal = goal, Price = price, SinceDay = day });
    }

    public void ClearSaving(long household)
    {
        if (GoalSavings is not { } list) return;
        list.RemoveAll(g => g.Household == household);
        if (list.Count == 0) GoalSavings = null;
    }

    public bool GoalBoughtOn(long household, long day)
    {
        if (GoalsBought is not { } list) return false;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Household == household) return list[i].Day == day;
        return false;
    }

    /// <summary>#289 (AD-321): o dia da última compra do plano da casa (nulo sem nenhuma).</summary>
    public long? LastGoalDay(long household)
    {
        if (GoalsBought is not { } list) return null;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Household == household) return list[i].Day;
        return null;
    }

    public void MarkGoalBought(long household, long day)
    {
        var list = GoalsBought ??= [];
        int at = 0;
        while (at < list.Count && list[at].Household < household) at++;
        if (at < list.Count && list[at].Household == household) list[at].Day = day;
        else list.Insert(at, new GoalBought { Household = household, Day = day });
    }

    public CareerJob? JobOf(long npc)
    {
        int low = 0, high = Jobs.Count - 1; // em ordem de pessoa (AddJob): procura-se pelo meio
        while (low <= high)
        {
            int middle = (low + high) / 2;
            var job = Jobs[middle];
            if (job.Npc == npc) return job;
            if (job.Npc < npc) low = middle + 1; else high = middle - 1;
        }

        return null;
    }

    public void AddJob(CareerJob job)
    {
        int at = Jobs.FindIndex(j => j.Npc > job.Npc);
        if (at < 0) Jobs.Add(job); else Jobs.Insert(at, job);
    }

    public void RemoveJob(long npc) => Jobs.RemoveAll(j => j.Npc == npc);

    public BillState? BillOf(long household, string bill)
    {
        foreach (var b in Bills)
            if (b.Household == household && b.Bill == bill) return b;
        return null;
    }

    public bool HasAccount(long household)
    {
        foreach (var b in Bills)
            if (b.Household == household) return true;
        return false;
    }

    public void AddBill(BillState bill)
    {
        int at = Bills.FindIndex(b => b.Household > bill.Household || b.Household == bill.Household && string.CompareOrdinal(b.Bill, bill.Bill) > 0);
        if (at < 0) Bills.Add(bill); else Bills.Insert(at, bill);
    }

    /// <summary>Põe a busca no livro, uma por pessoa e em ordem de pessoa (a que havia sai).</summary>
    public void AddSearch(JobSearched search)
    {
        Searches.RemoveAll(s => s.Npc == search.Npc);
        int at = Searches.FindIndex(s => s.Npc > search.Npc);
        if (at < 0) Searches.Add(search); else Searches.Insert(at, search);
    }

    public JobSearched? SearchOf(long npc)
    {
        int low = 0, high = Searches.Count - 1; // em ordem de pessoa (AddSearch)
        while (low <= high)
        {
            int middle = (low + high) / 2;
            var search = Searches[middle];
            if (search.Npc == npc) return search;
            if (search.Npc < npc) low = middle + 1; else high = middle - 1;
        }

        return null;
    }

    public void Notify(long ms, long npc, long household, string kind, string text, long amount, string? verb, int keep)
    {
        if (kind is "hired" or "rejected") Notices.RemoveAll(n => n.Npc == npc && n.Kind == "interview"); // #269: a entrevista já teve o desfecho: o aviso de "entrevista marcada" sai do livro
        Notices.Add(new CareerNotice { Id = NextNotice++, Ms = ms, Npc = npc, Household = household, Kind = kind, Text = text, Amount = amount, Verb = verb });
        if (Notices.Count > keep) Notices.RemoveRange(0, Notices.Count - keep);
    }
}
