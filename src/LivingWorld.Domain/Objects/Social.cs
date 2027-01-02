using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#259 (S3 do sandbox): as interações sociais como dado do cenário (<c>scenarios/catalog/social.json</c>). O motor só tem mecanismos genéricos
/// (requisito, aceitação por termos pesados, efeitos, duração, pose); nome, categoria, números e frases são do catálogo. Nulo = cenário sem vida social
/// (omitido do snapshot e do hash).</summary>
public sealed record SocialCatalog(
    SocialRules Rules,
    IReadOnlyList<SocialCategory> Categories,
    IReadOnlyList<SocialInteractionDef> Interactions,
    IReadOnlyList<RelationStateDef> States,
    MoodDef Mood,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DialogueRules? Dialogue = null)
{
    public SocialInteractionDef? Find(string id)
    {
        for (int i = 0; i < Interactions.Count; i++)
            if (Interactions[i].Id == id) return Interactions[i];
        return null;
    }

    public SocialCategory? CategoryOf(string id)
    {
        for (int i = 0; i < Categories.Count; i++)
            if (Categories[i].Id == id) return Categories[i];
        return null;
    }
}

/// <summary>Regras gerais: idade adulta, alcance para começar (metros), a pausa entre uma iniciativa e outra de quem ninguém conduz, e a necessidade
/// que pede companhia (<c>InitiateNeed</c>, abaixo de <c>InitiateBelow</c> a pessoa procura alguém), com a sondagem a cada <c>CheckEveryMin</c> minutos de mundo.
/// <c>Texts</c> são as frases dos motivos gerais (<c>actorBusy</c>, <c>targetBusy</c>, <c>targetAsleep</c>, <c>adults</c>, <c>state</c>, <c>affection</c>, <c>trust</c>,
/// <c>noPlace</c>, <c>far</c>, <c>targetUsing</c>, #268: <c>callAccepted</c>, <c>callRefused</c>), com <c>{actor}</c> e <c>{target}</c>. #268: <c>Call</c> é a chance de o alvo ocupado com um móvel levantar quando chamado (os mesmos termos da aceitação). <c>SpouseAffection</c>/<c>SpouseTrust</c>: o que um casal (sem laço registrado ainda) sente um pelo outro desde o começo.</summary>
public sealed record SocialRules(
    int AdultYears, double ReachM, int CooldownMin, string InitiateNeed, double InitiateBelow, int CheckEveryMin, int HistoryHours,
    IReadOnlyDictionary<string, string> Texts, double SpouseAffection = 0, double SpouseTrust = 0, double ApproachM = 8,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SocialAccept? Call = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VisitRules? Visits = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkTalkRules? Work = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OutingRules? Outing = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LeaveRules? Leave = null);

/// <summary>#1450: quando afastar-se encerra a conversa (<c>Social.rules.leave</c>), num lugar só para morador e jogador: mais de <c>DistanceM</c> metros (ou outro prédio,
/// andar ou altura) por <c>Seconds</c> segundos. <c>Minds</c> dá de 0 a 100 o quanto quem ficou se importa (os termos de sempre: <c>actor</c> é quem saiu, <c>target</c> quem
/// ficou), <c>Reactions</c> a frase por faixa e se ela pesa (<c>Hurts</c>), e <c>Effects</c> o que quem ficou passa a sentir, na fração do que se importa. <c>StayMin</c>: quem aceita conversar para onde está por até esses minutos, ou até uma necessidade urgente; aí segue o dia dele.</summary>
public sealed record LeaveRules(double DistanceM, int Seconds, SocialAccept? Minds, SocialSide? Effects, IReadOnlyList<LeaveReaction> Reactions, int StayMin = 30)
{
    public static readonly LeaveRules Default = new(6, 3, null, null, []);
}

/// <summary>A reação de quem se importa menos que <c>Below</c>.</summary>
public sealed record LeaveReaction(double Below, string Text, bool Hurts);

/// <summary>#378 (AD-317): a saída para ver gente (o largo, o mercado) como dado (<c>Social.rules.outing</c>). A pessoa só sabe o que viu: chegando a um desses lugares, se não há ninguém ao alcance de uma
/// conversa (o mesmo andar, os dois fora ou no mesmo prédio), espera até <c>AloneGiveUpMin</c> minutos e desiste, voltando para casa; e lembra, por <c>EmptyMemoryHours</c>, que lá àquela hora
/// (<c>EmptyHourSpan</c> horas para cada lado) não havia ninguém: a vontade de ir de novo nessa hora vale <c>EmptyFactor</c> (0 a 1). Ver gente lá apaga a lembrança. Sem o bloco, nada muda.</summary>
/// <remarks>#508 (AD-363): <c>WorthMin</c> são os minutos que uma saída precisa durar para valer a pena; quem está em casa não sai se uma necessidade que a casa atende ou a hora do hábito o chamaria de volta
/// antes disso (passa no vaso, toma o café e então sai). 0: sem a regra (a saída de antes).</remarks>
public sealed record OutingRules(int AloneGiveUpMin, int EmptyMemoryHours, int EmptyHourSpan, double EmptyFactor, int WorthMin = 0);

/// <summary>#357 (AD-307): a conversa no posto de trabalho como dado (<c>Social.rules.work</c>). Quem trabalha com o corpo no posto (o cargo no local) conversa com o freguês no balcão (a compra do mercado,
/// da roupa, do remédio: o freguês é <c>actor</c>, quem atende é <c>target</c>) e com o colega do mesmo posto na pausa do turno (quem está na pausa é <c>actor</c>). A chance é <c>Want</c> (os termos da aceitação);
/// conversa aceita: <c>Effects</c> nos dois e o par registra <c>Interaction</c>. Uma por par a cada <c>CooldownMin</c>. Custo: a conversa no balcão tira <c>PauseMin</c> minutos do tempo trabalhado de quem atende
/// (a pausa curta; a da pausa do turno já é folga). O turno fora do mapa já traz a companhia dos colegas em <c>awayEffects</c>; esta regra é a do corpo que está no posto.</summary>
public sealed record WorkTalkRules(string Interaction, int CooldownMin, int PauseMin, SocialAccept Want, SocialEffects Effects);

/// <summary>#272: as visitas de vizinhos como dado (<c>Social.rules.visits</c>). Quem ninguém conduz, em casa, acordado e com <c>Need</c> abaixo de <c>NeedBelow</c>, entre <c>FromHour</c> e <c>ToHour</c>, pode ir à casa de
/// quem mora a até <c>MaxDistanceM</c> (porta a porta), onde há alguém em casa e a última conversa do par tem mais de <c>CooldownHours</c>: a chance por sondagem é <c>Want</c> (termos como os da aceitação, mais <c>mine.affection|trust</c>, o
/// que o visitante sente). Chegando, toca a campainha: o morador (o jogador, por <c>RingWaitMin</c> minutos, se está em casa ou a até <c>AnswerReachM</c> da porta, ou o NPC, depois de <c>AnswerSec</c> segundos) recebe pela chance <c>Welcome</c> ou manda embora. Recebido, fica
/// <c>StayMin</c> minutos e começa <c>StayInteraction</c>. Efeitos: <c>Welcomed</c>, <c>FirstImpression</c> (soma na primeira vez do par), <c>TurnedAway</c>, <c>Ignored</c>, <c>Dismissed</c> (o morador manda embora quem já entrou; sem ele vale <c>TurnedAway</c>). <c>MinMood</c>: humor mínimo para sair.
/// <c>CannotAnswer</c> (#280): os usos do catálogo (id de uso: <c>shower</c>, <c>toilet</c>...) em que ninguém atende a campainha; qualquer outra coisa (conversa, TV, sofá, louça) é interrompível: quem está ocupada com ela levanta e atende, o jogador (oferta) e o NPC pela mesma regra; o NPC ocupado interrompe o que fazia ao aceitar a visita.
/// <c>SlackMin</c> (#336): a folga, além da ida, da porta, da estada e da volta, que a visita inteira deixa antes do próximo turno de quem vai e de quem recebe (a regra da ida à loja). <c>PartnerAnswers</c> (#279): acabada a espera do jogador sem ele atender, quem mais está acordado em casa (o cônjuge) atende a porta em vez de o visitante ir embora sem resposta. <c>Texts</c>: as frases (<c>doorbell</c>, <c>receive</c>, <c>send</c>, <c>ring</c>, <c>entered</c>, <c>left</c>, <c>gaveUp</c>, <c>welcomedAt</c>, <c>turnedAt</c>, <c>noOne</c>), com <c>{actor}</c> (quem visita) e <c>{target}</c>.</summary>
public sealed record VisitRules(
    string Need, double NeedBelow, double MinMood, int CooldownHours, double MaxDistanceM, double AnswerReachM, int RingWaitMin, int AnswerSec, int StayMin, string StayInteraction,
    SocialAccept Want, SocialAccept Welcome, SocialEffects Welcomed, SocialEffects FirstImpression, SocialEffects TurnedAway, SocialEffects Ignored,
    IReadOnlyDictionary<string, string> Texts, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SocialEffects? Dismissed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VisitRetry? Retry = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool PartnerAnswers = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? CannotAnswer = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VisitCustom? Custom = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int HostCheckMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int SlackMin = 0);

/// <summary>#281: o costume de visita como pressão suave (nunca portão): no escuro a vontade de ir vale <c>DarkFactor</c> (0 a 1) do que valeria de dia, e quem está com sono (o sono abaixo da linha de deitar) não sai. Quem quer, de verdade, ainda vai: o fator só multiplica a chance.
/// #289 (AD-320): <c>AwakeMin</c> — ninguém toca a campainha de quem acabou de levantar, nem sai de casa para visitar logo ao acordar: quem visita e quem recebe precisam estar de pé há pelo menos isto
/// (o acordar do ritmo, <c>Rhythm.AnchorMs</c>). 0 desliga. #297 (AD-327) <c>DuskHours</c>/<c>NearM</c>: o escuro pesa pela hora e pela distância, não anula a visita curta do começo da noite de quem está só e
/// sentindo falta de gente (a visita do plano, <c>lonely</c>): até <c>NearM</c> metros, o fator vai de 1 no pôr do sol a <c>DarkFactor</c> em <c>DuskHours</c> horas; longe ou mais tarde, <c>DarkFactor</c>. 0 desliga.
/// #297 (AD-327) <c>AfterMeal</c>: ninguém sai para a casa do vizinho com a refeição da casa para começar (a janela do jantar abrindo, o cônjuge chegando à mesa: <c>HomePlan.MealAtHand</c>, a regra da louça); vai depois de comer.</summary>
public sealed record VisitCustom(double DarkFactor, int AwakeMin = 0, double DuskHours = 0, double NearM = 0, bool AfterMeal = false);

/// <summary>#277: o vizinho com intenção persistente. Quem tocou e não foi atendido (ou foi recusado por um motivo passageiro) não "some": guarda a intenção e o porquê, tenta de novo <c>AfterMin</c> minutos depois (a cada
/// vez que ninguém atende), no máximo <c>MaxTries</c> vezes no dia e sem passar de <c>UntilHour</c>; vencido o prazo desiste, lembrando o motivo por <c>MemoryHours</c> (o par não se visita de novo antes disso).</summary>
public sealed record VisitRetry(int AfterMin, int MaxTries, int MemoryHours, int MaxAgeHours = 24);

/// <summary>Uma categoria do menu (amigável, romântica, má...): <c>Name</c> é o que o jogador lê.</summary>
public sealed record SocialCategory(string Id, string Name);

/// <summary>O estado da relação do par, em ordem (a primeira que casa vence): <c>Spouse</c> exige o casamento; os mínimos olham
/// o que a outra pessoa sente por quem pergunta (afeto e confiança, 0–100); <c>AffectionMax</c> limita por cima (inimizade). #534: <c>LabelFemale</c> é o rótulo
/// do par de duas mulheres ("Amigas"); o par com um homem fica no masculino plural do português ("Amigos").</summary>
public sealed record RelationStateDef(
    string Id, string Label, bool Spouse = false, double AffectionMin = 0, double TrustMin = 0, double? AffectionMax = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LabelFemale = null)
{
    public string LabelFor(LivingWorld.Domain.Population.Sex a, LivingWorld.Domain.Population.Sex b) =>
        Gendered.Pick(Label, LabelFemale, a == b ? a : LivingWorld.Domain.Population.Sex.Male);
}

/// <summary>Humor da pessoa: nota 0–100 = 50 + <c>ValenceWeight</c> × emoção líquida (−1..1) + soma dos <c>Needs</c> (peso × (nível − 50) / 50); o
/// rótulo é o primeiro de <c>Labels</c> cujo <c>Below</c> a nota não passa.</summary>
public sealed record MoodDef(double ValenceWeight, IReadOnlyList<MoodNeedTerm> Needs, IReadOnlyList<MoodLabel> Labels)
{
    /// <summary>#1426: o que se diz de quem levou um golpe há menos de <see cref="StruckMinutes"/> minutos, seja qual for a nota; nulo = só a nota fala.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public MoodLabel? Struck { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double StruckMinutes { get; init; }

    /// <summary>O ícone, o rosto e a cor do mesmo momento; nulo = ficam os da emoção.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public MoodLook? StruckLook { get; init; }
}

public sealed record MoodLook(string Icon, string Face, string Color);

public sealed record MoodNeedTerm(string Need, double Weight);

/// <summary>#534: <c>LabelFemale</c> é o rótulo da mulher ("Tranquila", "Chateada"); nulo = o mesmo ("Bem", "Radiante").</summary>
public sealed record MoodLabel(double Below, string Label, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LabelFemale = null)
{
    public string LabelFor(LivingWorld.Domain.Population.Sex sex) => Gendered.Pick(Label, LabelFemale, sex);
}

/// <summary>Quando a interação vale: mínimos de afeto e confiança (do alvo por quem começa), estados da relação que a permitem (qualquer um da lista),
/// só entre adultos, e o que o alvo precisa não estar fazendo (ocupado, dormindo).</summary>
public sealed record SocialRequire(
    double AffectionMin = 0, double TrustMin = 0, IReadOnlyList<string>? States = null, bool AdultsOnly = false, string? Reason = null);

/// <summary>Um termo da decisão de aceitar: contribuição = <c>Weight</c> × (valor − <c>From</c>). <c>Of</c> é o valor lido: <c>relation.affection</c>,
/// <c>relation.trust</c>, <c>relation.respect</c> (do alvo por quem começa), <c>target.mood</c>, <c>actor.mood</c>, <c>target.need.{id}</c>,
/// <c>actor.need.{id}</c>, <c>target.trait.{personalidade}</c> ou <c>recent.{categoria}</c> (1 se a última interação do par, dentro do histórico, foi
/// dessa categoria; senão 0). <c>Reason</c> é o motivo dito quando este termo é o que mais pesa contra.</summary>
public sealed record SocialTerm(string Of, double Weight, double From = 50, string? Reason = null);

/// <summary>A regra de aceitação: chance (0–100) = <c>Base</c> + soma dos termos; o motor sorteia pelo RNG semeado do mundo. 100 ou mais sempre aceita, 0 ou menos
/// nunca. <c>RefuseReason</c> vale quando nenhum termo pesa contra.</summary>
public sealed record SocialAccept(double Base, IReadOnlyList<SocialTerm> Terms, string? RefuseReason = null);

/// <summary>Efeitos de um lado: o que o lado sente pelo outro (<c>Affection</c>, <c>Trust</c>, <c>Respect</c>; pontos 0–100), o que muda nas necessidades
/// (<c>Needs</c>, pontos de uma vez) e as emoções despertadas (<c>Mood</c>: grief, fear, anger, joy, shame; 0–1) com a marca na memória (<c>Salience</c>).</summary>
public sealed record SocialSide(
    double Affection = 0, double Trust = 0, double Respect = 0, IReadOnlyList<SocialNeedShift>? Needs = null, IReadOnlyDictionary<string, double>? Mood = null, int Salience = 0);

public sealed record SocialNeedShift(string Need, double Amount);

/// <summary>Os efeitos da interação: <c>Actor</c> (quem começou) e <c>Target</c> (quem recebeu). Valem por inteiro ao fim; interrompida, na fração vivida.</summary>
public sealed record SocialEffects(SocialSide Actor, SocialSide Target);

/// <summary>Atividade conjunta: dois corpos usam peças da casa ao mesmo tempo (<c>Use</c> o de quem convida, <c>PartnerUse</c> o do convidado; pode ser a
/// mesma peça se ela admite os dois, ou duas peças com o uso). <c>Joins</c> (#300): os usos por vontade (o passatempo) de que o convidado levanta para a atividade (quem está no sofá
/// aceita o convite de deitar junto, de quem tem sono): com ele num desses usos o convite vale, e ao aceitar ele larga o uso (<see cref="BodyTask.Auto"/>); vazio = só quem está livre.</summary>
public sealed record SocialJoint(string Use, string PartnerUse,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Joins = null);

/// <summary>Iniciativa de quem ninguém conduz: <c>Weight</c> (peso na escolha), <c>ToPlayer</c> (pode propor a quem o jogador conduz) e a necessidade que a
/// move (<c>Need</c>, nível abaixo do qual vale; vazio = a de <see cref="SocialRules.InitiateNeed"/>). Sem o bloco, só o jogador começa a interação.
/// <c>Bedtime</c> (#369): a proposta na hora de deitar (<see cref="SocialBedtime"/>).</summary>
public sealed record SocialInitiative(double Weight, bool ToPlayer = true, string? Need = null, double? Below = null, double AffectionMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SocialBedtime? Bedtime = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double FaithMin = 0, // #305: só começa quem tem ao menos esta fé
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool OncePerDay = false); // #305: chama uma vez por dia, seja qual for a resposta (a hora de rezar não se repete a cada conversa)

/// <summary>#369: na hora de deitar, em casa, quem vai para a cama propõe a interação a quem dorme com ele, uma vez por noite, com a vontade (0–100) de <c>Will</c> (base e termos com os
/// mesmos <c>of</c> da aceitação, do ponto de vista de quem propõe: humor, afeto, a briga recente); com o outro ocupado em casa espera de pé até <c>WaitMin</c> minutos. Só quem deita
/// cansado (a necessidade da iniciativa abaixo de <c>Below</c>): quem volta à cama de madrugada, já descansado, não propõe. O outro aceita ou recusa pelo <c>accept</c> da interação.
/// <c>DurationMin</c> (#393): quanto dura o carinho da hora de deitar (0: o tempo do uso), mais curto que a atividade a dois da noite; com pouca folga até o compromisso da manhã
/// (a menor dos dois), dura a folga, nunca menos que <c>ShortMin</c>.</summary>
public sealed record SocialBedtime(SocialAccept Will, double WaitMin = 0, double Below = 100, double DurationMin = 0, double ShortMin = 0);

/// <summary>#261: <c>CompatibleWithUse</c>: vale com quem começa e/ou o alvo sentados ou usando um móvel (bater papo, piada, elogio): o uso não é cancelado; sem isso,
/// quem começa levanta antes (como no The Sims) e o alvo ocupado com um móvel é motivo de a interação não valer agora. <c>ApproachM</c> (regras): até onde a
/// pessoa aparece no menu social (metros, com linha de visão) e o corpo anda até ela ao escolher.
/// Uma interação: nome, categoria, quando vale, quanto dura (<c>DurationSec</c>, segundos de mundo; <c>Joint</c> usa o do uso), o gesto de cada lado,
/// como o alvo decide, o que muda, o que muda se recusa e as frases (<c>accepted</c>, <c>refused</c> com <c>{actor}</c>, <c>{target}</c>, <c>{delta}</c>).</summary>
public sealed record SocialInteractionDef(
    string Id, string Name, string Category, int DurationSec, string? Pose, string? TargetPose,
    SocialRequire Requires, SocialAccept Accept, SocialEffects Effects,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SocialEffects? OnRefuse = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SocialJoint? Joint = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SocialInitiative? Initiative = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AcceptedText = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RefusedText = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool CompatibleWithUse = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SocialGift? Gift = null) // #305
{
    /// <summary>#305: a chave de "já chamou hoje" no livro de hábitos (<see cref="SocialInitiative.OncePerDay"/>), feita uma vez: a iniciativa a consulta a cada pessoa ao alcance.</summary>
    [JsonIgnore] public string InvitedKey { get; } = "invited:" + Id;
}
