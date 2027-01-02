using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#255: reação de uma necessidade do catálogo quando o nível cai abaixo de <c>Below</c> (0–100). <c>Target</c> é um
/// mecanismo genérico do motor, nunca uma regra de uma necessidade: <c>health</c> (saúde por hora de mundo), <c>social</c> (a solidão cresce
/// mais rápido, por hora) e <c>bond</c> (cada conversa da pessoa com alguém pesa no laço dos dois). <c>PerHour</c> é a magnitude (negativa: piora).
/// <c>sickness</c> (#1150) não tira nada na hora: abaixo da linha corre o risco de adoecer que cada doença declara para a necessidade (<see cref="IllnessProfile.Neglect"/>); não tem magnitude.</summary>
public sealed record NeedEffect(double Below, string Target, double PerHour);

/// <summary>Alvos de <see cref="NeedEffect"/> que o motor conhece.</summary>
public static class NeedEffectTargets
{
    public const string Health = "health";
    public const string Social = "social";
    public const string Bond = "bond";
    public const string Sickness = "sickness";
    public static readonly IReadOnlyList<string> Known = [Health, Social, Bond, Sickness];

    /// <summary>#1150: o efeito faz mal ao corpo: tira saúde por hora ou expõe a uma doença.</summary>
    public static bool Harms(NeedEffect effect) => effect.PerHour < 0 && effect.Target is Health or Sickness;
}

/// <summary>#255: uma necessidade declarada no cenário (higiene, diversão, bexiga...): nome, nível de partida, taxa de queda por hora, abaixo de
/// quanto é urgente (a pessoa a atende e a barra a destaca) e o que acontece quando está baixa. <c>SeekBelow</c> (#261, acima de <c>UrgentBelow</c>): quem ninguém
/// conduz e está à toa já procura um uso que a atenda abaixo deste nível, não só quando urgente (variedade de rotina). Ids <c>hunger</c>, <c>thirst</c>, <c>sleep</c> e
/// <c>social</c> são as necessidades de sempre do motor (<see cref="NeedIds.Builtin"/>); o resto vive em <c>Npc.ExtraNeeds</c>.</summary>
public sealed record NeedDef(
    string Id, string Name, double Start, double DecayPerHour, double UrgentBelow, string? Color = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<NeedEffect>? Effects = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Alert = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Icon = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NeedVariation? Variation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? SeekBelow = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NeedWater? Water = null);

/// <summary>#301: a necessidade que enche com a água do corpo (a bexiga). A taxa <c>DecayPerHour</c> (com a variação da pessoa) vale com o corpo hidratado (<c>From</c>, a sede, em 100); com ele seco
/// cai até <c>DryShare</c> dela (os rins poupam água), em linha com a hidratação: quem bebe ao longo do dia enche mais e vai mais ao vaso. Dormindo, vezes <c>SleepFactor</c> (o hormônio da noite segura a urina).
/// A taxa é refeita quando a água entra (a sede sobe), ao deitar e levantar e de hora em hora, então segue a sede de perto sem estado novo.</summary>
public sealed record NeedWater(string From, double DryShare, double SleepFactor);

/// <summary>#261: cada pessoa sente a necessidade a seu modo: o nível de partida varia até <c>Jitter</c> pontos (sorteio semeado do mundo, por pessoa) e a
/// taxa de queda muda pela personalidade: fator = 1 + soma de peso × (traço − 50) / 50 (traços 0–100, nome como no catálogo social, ex. <c>conscientiousness</c>),
/// limitado a 0,5–1,5. Sem o bloco, todos iguais (como antes).</summary>
public sealed record NeedVariation(double Jitter, IReadOnlyDictionary<string, double>? Traits = null);

public static class NeedIds
{
    public static readonly IReadOnlyList<string> Builtin = ["hunger", "thirst", "sleep", "social"];
    public static bool IsBuiltin(string id) => id is "hunger" or "thirst" or "sleep" or "social";
}

/// <summary>#268: quando uma necessidade passa a ser crítica (abaixo do limiar de cada uma, de sempre ou do catálogo): o motor avisa (<c>need-critical</c>, que desce o tempo) e o corpo
/// conduzido sem ordem se cuida sozinho (livre-arbítrio, ligado por padrão se <c>FreeWillDefault</c>). <c>RepeatHours</c>: o aviso da mesma necessidade não se repete antes disso.
/// <c>RetryMin</c> (#278: do crítico, não do plano): de quanto em quanto tempo quem já cruzou uma linha e não achou como se atender tenta de novo (0 = de hora em hora). <c>Said</c>: as frases do diário do cuidado (<c>care</c>, <c>careBeforeBed</c>; <c>{who}</c>, <c>{use}</c>).</summary>
public sealed record NeedCritical(IReadOnlyDictionary<string, double> Below, int RepeatHours = 3, bool FreeWillDefault = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null,
    int QueueMax = 3, bool QuietWithFreeWill = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NeedBedtime? Bedtime = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Seek = null,
    bool WakeForCritical = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NeedInterrupt? Interrupt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, NeedGoalWords>? GoalTexts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool PayBills = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Leisure = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int RetryMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Said = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? SleepFirst = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool EatByUse = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? VitalFirst = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WashWorkRule? WashWork = null)
{
    /// <summary>As linhas de procura em lista ordenada pelo id (percorrer o dicionário aloca um enumerador por chamada no caminho quente do despertar).</summary>
    [JsonIgnore] public KeyValuePair<string, double>[] SeekOrdered { get; } = Seek is null ? [] : [.. Seek.OrderBy(m => m.Key, StringComparer.Ordinal)];
}

/// <summary>#1223 (<c>washWork</c>, em <see cref="NeedCritical"/>): quem não tem teto nem moeda ajuda na banca por <c>Minutes</c> minutos em troca da água do banho, a partir de <c>MinAgeYears</c>
/// anos; com o sono acima de <c>SleepAbove</c>, o banho vem antes do cochilo; <c>Label</c> é o que o cliente mostra enquanto isso. Sem a chave, quem não pode pagar a água segue sujo, como antes.</summary>
public sealed record WashWorkRule(int Minutes, int MinAgeYears, double SleepAbove, string Label);

/// <summary>#396 (<c>SleepFirst</c>, em <see cref="NeedCritical"/>): o sono vence o cuidado que pode esperar. Com o sono abaixo do crítico (<c>Below.sleep</c>) só as necessidades da lista, críticas também (a bexiga, a fome, a sede),
/// reabrem a vigília: a higiene, a refeição de procura, a roupa, o passatempo esperam a manhã. O mesmo depois de <c>bedtime.routineMin</c> passados da hora de deitar da pessoa
/// (a rotina da noite tem fim: de madrugada, ainda acordado, vai à cama); na hora da cama, a procura de antes de deitar é só a do corpo (<c>Seek</c> e <c>bedtime.before</c>: a TV espera); e a lavagem da peça que vai faltar (#389) não começa na hora da cama
/// se, lavada ao acordar, ainda secar a tempo. O mesmo para o corpo do jogador livre e para o parceiro.</summary>
/// <summary>#443 (<c>VitalFirst</c>, em <see cref="NeedCritical"/>): as necessidades vitais (a fome, a sede) que, abaixo da linha de procura (<c>Seek</c>) e com o que as atende em casa, vêm antes do cuidado que
/// pode esperar (a TV, o banho, a roupa, o passatempo); abaixo da linha crítica (<c>Below</c>) passam também na frente do uso não vital que está na fila (a roupa depois do banho). A mesma regra para o parceiro e
/// para o corpo do jogador livre. Sem a chave, o de antes (o cuidado do catálogo pela folga, a fome só quando urgente).</summary>
/// <summary>#410 (<c>EatByUse</c>, em <see cref="NeedCritical"/>): em casa, comer é sempre um uso do catálogo (a refeição à mesa, o lanche da geladeira). O copo do pote (AD-184) só mata a sede, não tira
/// refeição da despensa por fora do uso; e a ação <c>Eat</c> do motor, escolhida em casa por quem se cuida sozinho, vira o uso de comer em vez da retirada abstrata. Sem a chave, o de antes.</summary>
/// <summary>#274 (<c>PayBills</c>, em <see cref="NeedCritical"/>): o corpo livre (livre-arbítrio ligado, sem ordem) paga a conta da casa vencida quando tem com que pagar, como cuida do vaso: sem isso a conta cortada por atraso (água, luz) fechava o vaso e o banho e o corpo chegava a saúde 0 em dias.</summary>

/// <summary>Playtest 11 (<c>Leisure</c>, em <see cref="NeedCritical"/>): o corpo conduzido com livre-arbítrio, à toa e fora da hora de deitar, procura diversão e companhia abaixo destes níveis (como uma pessoa que liga a TV
/// ou telefona antes de chegar ao fundo); a noite não acorda por isso (não entra em <c>Seek</c>).</summary>
/// <summary>#274: o texto da meta de uma necessidade (<c>GoalTexts</c> em <see cref="NeedCritical"/>): <c>Mild</c> enquanto a necessidade está só baixa, <c>Critical</c> quando passa do limiar crítico do mesmo bloco (a dica "exausto" só nasce
/// onde a crítica nasce, não com o sono em 43%).</summary>
public sealed record NeedGoalWords(string Mild, string Critical,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MildFemale = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CriticalFemale = null)
{
    /// <summary>#534: o texto no gênero de quem joga ("Você está cansada"): a forma do dado; sem ela, a mesma.</summary>
    public string For(bool critical, LivingWorld.Domain.Population.Sex sex) =>
        critical ? Gendered.Pick(Critical, CriticalFemale, sex) : Gendered.Pick(Mild, MildFemale, sex);
}

/// <summary>#273 (rodada 9): a necessidade que cai a nível crítico interrompe a ação longa em curso. <c>Below</c>: o nível de cada necessidade abaixo do qual interrompe; <c>Actions</c>: as ações do motor que cedem
/// (nome de <c>ActionType</c>: Eat, Travel, Socialize); <c>Tasks</c>: as tarefas do corpo que cedem (<c>use</c>, <c>social</c>, <c>go</c>); <c>Serves</c>: o que cada ação já atende (Eat atende fome e sede: não é interrompida por elas);
/// <c>Resume</c>: o uso interrompido volta à fila depois do cuidado; <c>BackToSleep</c>: de madrugada, depois do cuidado, volta a dormir; <c>Labels</c>: como o aviso chama cada ação. Em <c>Serves</c> a chave <c>use:id</c> vale para um uso do catálogo. Vale para o corpo que o motor conduz e para o corpo livre (livre-arbítrio).
/// #368 <c>Away</c>: fora de casa, a necessidade que cruza a linha é atendida pelo uso do catálogo do lugar onde a pessoa está (necessidade → id do uso): na casa visitada, a peça dela que tem o uso; no posto, na loja ou no
/// médico (o turno, a ida fora do mapa), o efeito do mesmo uso. Sem a chave, quem está fora segue sem cuidado até voltar.
/// #1150 <c>MidHour</c>: no passo de uma hora, o que está em <c>Away</c> também se atende em casa no meio da hora, sem gastar a vez da pessoa.</summary>
public sealed record NeedInterrupt(IReadOnlyDictionary<string, double> Below, IReadOnlyList<string>? Actions = null, IReadOnlyList<string>? Tasks = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? Serves = null, bool Resume = true, bool BackToSleep = true, IReadOnlyDictionary<string, string>? Labels = null,
    IReadOnlyDictionary<string, string>? Away = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool MidHour = false);

/// <summary>#271 (<c>Before</c>, o <c>bedtime.before</c> do dado): antes de deitar, quem ainda está abaixo do nível de cada necessidade listada (bexiga, higiene) passa por ela primeiro (o vaso, o banho), para ninguém acordar de madrugada com a bexiga em 9; vale para o corpo livre e para o parceiro. #270: a hora de deitar do corpo livre (livre-arbítrio ligado) NÃO é mais uma janela de relógio (#281): vem do estado da pessoa (<c>DayPlan.rhythm.bed</c>: cansaço, escuro, cronotipo, hábito, o cônjuge, o compromisso), sem ordem do jogador, ele vai à cama
/// sem esperar o sono ficar crítico. <c>QueueMax</c> (em <see cref="NeedCritical"/>): quantas necessidades críticas ele atende em fila num só despertar; <c>QuietWithFreeWill</c>: com o livre-arbítrio ligado o aviso crítico não derruba o tempo. <c>Seek</c> (playtest 7): os níveis abaixo dos quais o corpo livre já procura atender a necessidade, antes do crítico (como o parceiro, que procura abaixo de <c>SeekBelow</c>): fome, sede, bexiga, higiene. <c>WakeForCritical</c>: quem dorme (ordem de Sono que o livre-arbítrio ou a cama deu) acorda para uma necessidade crítica que não é o sono, se ainda não está exausto (sono acima do crítico).
/// #289 (AD-321): <c>TopUp</c> — antes de deitar, sem urgência, a pessoa completa o que falta com o uso mais curto que já enche (o lanche), não com uma segunda janta três horas depois do jantar.
/// #396 (AD-311): <c>RoutineMin</c> — passada a hora de deitar da pessoa mais esses minutos, a rotina não começa outro cuidado (só o pijama e a cama).
/// #412: <c>Chain</c> — de hora em hora, os cuidados curtos de antes de deitar correm um atrás do outro dentro da mesma hora (o próximo começa quando o anterior acabou), como no passo fino; falso, um por hora.</summary>
public sealed record NeedBedtime(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Before = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int RoutineMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool TopUp = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Chain = false);

/// <summary>#274: a luz que acende sozinha, tudo em dado (<c>AutoLight</c>). Quem está acordado num cômodo escuro (pela luz do dia do motor, com <c>DarkMarginMin</c> minutos de folga antes do pôr e depois do nascer
/// do sol) tem a luz do cômodo acesa pelo motor, com a conta de luz em dia; ela se apaga quando o cômodo fica sem ninguém acordado ou chega o dia. O motor olha a cada <c>CheckEveryMin</c> minutos de mundo.
/// O que o jogador liga ou desliga pelo interruptor vale por <c>HoldMin</c> minutos (o motor não desfaz a escolha dele).
/// <c>GoOnAfterSwitch</c> (AD-322): quem o motor decide e acende a luz ao escurecer segue no mesmo despertar (o gesto é instantâneo); falso, o de antes (o gesto gastava o despertar).
/// #428 (AD-359): <c>Dark</c>, o cômodo que ficou escuro porque toda luz dele queimou: os usos que pedem luz (<c>Uses</c>: ler, estudar) pesam <c>Weight</c> na escolha do passatempo
/// (quem quer ler vai para onde há luz, ou faz outra coisa). Nulo: nada muda.</summary>
public sealed record AutoLightRules(int DarkMarginMin = 30, int CheckEveryMin = 5, int HoldMin = 120, bool GoOnAfterSwitch = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DarkRoomRules? Dark = null);

/// <summary>#428 (AD-359): o cômodo escuro pela luz queimada (<c>AutoLight.dark</c>): os usos que pedem luz e o peso deles na escolha (0 a 1).</summary>
public sealed record DarkRoomRules(IReadOnlyList<string> Uses, double Weight);

/// <summary>#279 (P2.9): um ponto da curva do nível de partida de uma necessidade pela hora do dia (0 a 24): a pessoa que acorda às 7 não tem a fome cheia (passou a noite sem comer) nem o sono baixo;
/// o nível entre dois pontos é linear e a curva fecha o dia (o último ponto liga ao primeiro, 24 h depois).</summary>
public sealed record StartPoint(double Hour, double Level);

/// <summary>As necessidades do cenário. Nulo no catálogo = cenário sem elas (omitido do snapshot e do hash).</summary>
public sealed record NeedCatalog(
    IReadOnlyList<NeedDef> Needs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? StartJitter = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NeedCritical? Critical = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AutoLightRules? AutoLight = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NeedPlan? DayPlan = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, IReadOnlyList<StartPoint>>? StartCurve = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SymptomRules? Symptoms = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SpoilageRules? Spoilage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClothesRules? Clothes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IllnessRules? Illness = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ShoppingRules? Shopping = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PregnancyRules? Pregnancy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WearRules? Wear = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RepairRules? Repair = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FaithRules? Faith = null)
{
    /// <summary>#301: alguma necessidade enche com a água do corpo (<see cref="NeedWater"/>)? Sem nenhuma, refazer a taxa não custa nada.</summary>
    [JsonIgnore] public bool HasWater { get; } = Needs.Any(n => n.Water is not null);

    public NeedDef? Find(string id)
    {
        for (int i = 0; i < Needs.Count; i++)
            if (Needs[i].Id == id) return Needs[i];
        return null;
    }
}

/// <summary>#255: o que um uso entrega por hora de mundo a uma necessidade (<c>Need</c>: id do catálogo ou uma das de sempre).</summary>
public sealed record UseEffect(string Need, double PerHour);

/// <summary>#255: o que o uso gasta da despensa da casa, por vez (comida do fogão e da geladeira).</summary>
public sealed record UseConsume(int Resource, long Quantity);

/// <summary>#1371: o uso aberto a quem está no lugar, mesmo sem morar nem trabalhar ali (a mesa do salão da escola, o barril da taverna). Num local de trabalho, o que o uso gasta sai do estoque do lugar, e não
/// da despensa de quem usa: <c>Keep</c> é quanto cada peça pede que o lugar tenha guardado (comprado dia a dia na cidade), <c>Price</c> o que se paga ali por vez (o uso sem gasto pode ser só pago: a mesa de sinuca) e <c>Below</c> a necessidade abaixo da qual o
/// morador chamado ao lugar se serve. <c>MinAge</c> (#1281): a idade de quem pode pedir (a bebida do bar). Em casa, a mesma peça gasta a despensa.</summary>
public sealed record PlaceUse(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Keep = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Price = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Below = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int MinAge = 0);

/// <summary>#255: um uso de objeto, tudo em dado: o que a pessoa faz (<c>Name</c>), quanto leva (<c>DurationMin</c> de mundo; com
/// <c>UntilFull</c>, até a necessidade citada encher, no máximo isso), o que entrega (<c>Effects</c>), o que gasta (<c>Consumes</c>), a pose do
/// corpo (nome declarado aqui; sem animação própria o cliente usa <c>PoseFallback</c>, uma de <see cref="ObjectPoses"/>), o lugar onde o corpo fica (<c>Slot</c>: deslocamento x, z em
/// metros a partir do centro da peça, no referencial dela) e para onde olha. <c>Action</c> (id de <c>ActionType</c>) delega o uso à ação do motor
/// (dormir, comer à mesa) depois de o corpo chegar ao lugar; sem ela, a duração e os efeitos daqui valem. <c>Occupies</c>: só uma pessoa por vez. <c>Hidden</c> (#259): uso só de convite (atividade conjunta
/// da <see cref="SocialJoint"/>): fora da roda do objeto e da escolha de quem cuida de si. <c>Produces</c> (#258): o que o uso põe na despensa da casa ao
/// terminar de verdade (o fogão transforma o que gastou em refeição; interromper antes perde o preparo). <c>Toggle</c> (#258): <c>light:on</c> ou
/// <c>light:off</c>, o uso liga ou desliga a luz do objeto (estado do mundo, <c>LightLedger</c>); acontece na hora em que o corpo chega. <c>Sleeps</c> (#314): quantas pessoas dormem
/// na peça por este uso (a cama de casal, 2; o sofá, 1 cochilando); 0 = não é lugar de dormir, mas o uso que delega a dormir vale 1 (<c>SleepPlaces</c>). <c>Remedy</c> (#321): o uso toma
/// uma dose do remédio (gasta o que <c>Consumes</c> diz e começa o alívio de <c>Illness.medicine</c>). <c>Rare</c> (#300): por que o uso pode passar semanas sem acontecer numa casa comum (só quem passa mal vomita):
/// o motor não o lê; o teste que confere todo uso de toda peça da casa aceita a falta só com este motivo escrito no dado. <c>Resumes</c> (#407): o que o uso gasta já está na mão (o prato, o copo): a interrupção
/// (a campainha, a necessidade crítica) o pausa, e a pessoa volta a ele com o que sobrou, sem servir de novo.</summary>
public sealed record ObjectUseDef(
    string Id, string Name, int DurationMin, IReadOnlyList<UseEffect> Effects,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<UseConsume>? Consumes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Pose = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<double>? Slot = null,
    double Facing = 0.0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Action = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UntilFull = null,
    bool Occupies = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PoseFallback = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Hidden = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<UseConsume>? Produces = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Toggle = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<UsePractice>? Practice = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Sleeps = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Remedy = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Rare = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Resumes = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlaceUse? Place = null)
{
    /// <summary>#314: quantas pessoas dormem na peça por este uso: o <c>Sleeps</c> do dado; sem ele, 1 se o uso delega a dormir (a cama), senão 0.</summary>
    [JsonIgnore] public int SleepPlaces => Sleeps > 0 ? Sleeps : Action == (int)LivingWorld.Domain.Behavior.ActionType.Sleep ? 1 : 0;
}

/// <summary>#271: o uso exercita uma habilidade (<c>Skill</c>, id do cenário) <c>PerHour</c> pontos por hora de uso (ler um livro, estudar no computador): o consumidor é o que a habilidade já faz no mundo (desempenho e promoção da carreira,
/// chance na vaga). O motor só soma; qual habilidade e quanto é do dado.</summary>
public sealed record UsePractice(int Skill, double PerHour);

/// <summary>#255: uma entrada da fila de ações do corpo conduzido: o uso de um objeto de um prédio (índice da peça na mobília). #407: <c>LeftMs</c> &gt; 0 é o resto de um uso já servido
/// (<see cref="ObjectUseDef.Resumes"/>: o prato que ficou na mesa quando a campainha tocou): retomar não serve de novo da despensa e dura o que faltava.</summary>
public sealed record QueuedUse(long Building, int Piece, string Use, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long LeftMs = 0);

/// <summary>#258: os valores de <see cref="ObjectUseDef.Toggle"/> que o motor conhece.</summary>
public static class ObjectToggles
{
    public const string LightOn = "light:on";
    public const string LightOff = "light:off";

    /// <summary>#263: o uso (um jornal, um computador) lista as vagas reais do mundo ao terminar; candidatar-se é uma oferta do corpo (<c>CareerLedger</c>).</summary>
    public const string JobSearch = "job:search";
}
