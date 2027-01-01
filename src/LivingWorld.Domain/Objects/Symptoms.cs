using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#320: um sintoma do corpo (náusea, febre, tontura, dor, fraqueza), tudo em dado (<c>Symptoms.defs</c>). A intensidade (0–100) vem das causas; o que ela faz
/// também é dado: <c>Refuse</c> (necessidade → intensidade a partir da qual a pessoa recusa o uso que a sobe: a náusea tira a vontade de comer), <c>RestAbove</c> (pede deitar),
/// <c>SkipShiftAbove</c> (falta ao turno, avisando), <c>WalkLoss</c> e <c>WorkLoss</c> (fração perdida do passo e do desempenho com a intensidade em 100).
/// #322: <c>Drain</c> (necessidade → pontos perdidos por hora com a intensidade em 100): a diarreia esvazia a bexiga (o banheiro aperta) e tira a água do corpo (a sede, #301).
/// #1147: <c>Yields</c> (necessidade → nível dela abaixo do qual a recusa moderada, menos que o dobro de <c>Refuse</c>, cede no passo de uma hora: entre uma onda e outra desce um pouco de comida). Sem ele, a linha crítica
/// (<c>NeedCritical.below</c>).
/// #837, #971: <c>Floor</c> (necessidade → nível dela abaixo do qual nenhuma intensidade recusa, em qualquer passo): o corpo com fome de verdade aceita um pouco de comida mesmo enjoado. Sem ele, o enjoo forte não tem piso.</summary>
public sealed record SymptomDef(
    string Id, string Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Refuse = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? RestAbove = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? SkipShiftAbove = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double WalkLoss = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double WorkLoss = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Drain = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Yields = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Floor = null);

/// <summary>#320: o pico de um sintoma que uma causa dá.</summary>
public sealed record SymptomPeak(string Symptom, double Peak);

/// <summary>#320: uma causa de sintomas, em dado (<c>Symptoms.causes</c>). Com <c>Need</c>, a causa é o corpo de agora: abaixo de <c>Below</c> a intensidade cresce em linha até o pico com a
/// necessidade em 0 (sede, fome, sono no fundo), sem estado guardado. Sem <c>Need</c>, é um episódio que alguém começa (o desmaio, e depois a doença, a comida estragada, a gravidez):
/// sobe em <c>RiseMin</c>, fica no pico <c>HoldMin</c> e cai em <c>FallMin</c>.</summary>
public sealed record SymptomCause(
    string Id, IReadOnlyList<SymptomPeak> Peaks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Need = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Below = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int RiseMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int HoldMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int FallMin = 0);

/// <summary>#320: o desmaio (síncope), em dado. <c>From</c>: o peso de cada sintoma na nota de risco (0–100); acima de <c>Above</c> a chance por hora é <c>PerHour</c> × (nota − Above)/(100 − Above),
/// sorteada pelo RNG do mundo uma vez por hora (só quem passa da linha sorteia). O corpo fica no chão de <c>DownMin</c> a <c>DownMaxMin</c> minutos e acorda com o episódio <c>After</c>.
/// Quem está no mesmo prédio, acordado, acode e fica ao lado até <c>AidMin</c> depois de ele acordar. <c>RepeatHours</c>/<c>RepeatCount</c>: desmaiar de novo nesse prazo pede médico.
/// <c>Texts</c>: <c>fainted</c>, <c>aided</c>, <c>again</c> (<c>{who}</c>, <c>{by}</c>); <c>Labels</c>/<c>Poses</c>: <c>fainted</c> e <c>aiding</c> para o cliente.</summary>
public sealed record FaintRules(
    IReadOnlyDictionary<string, double> From, double Above, double PerHour, int DownMin, int DownMaxMin,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? After = null,
    int AidMin = 3, int RepeatHours = 24, int RepeatCount = 2,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Labels = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Poses = null);

/// <summary>#322: vomitar, em dado. Com o sintoma <c>From</c> (a náusea) a partir de <c>Above</c>, a chance por hora é <c>PerHour</c> × (intensidade − Above)/(100 − Above), sorteada uma vez
/// por hora pelo RNG do mundo como o desmaio; sorteado, num instante da hora o corpo em casa larga o que fazia e vai à peça que tem o uso <c>Use</c> (o vaso). <c>Texts.vomited</c> vai ao livro da casa.</summary>
/// <c>Relief</c>: a causa de episódio que vomitar começa (o alívio da náusea: pico negativo). Longe do vaso (na rua, numa visita, no turno) o corpo vomita onde está por <c>OutMin</c> minutos
/// (<c>Texts.street</c>, <c>Texts.work</c>) e volta para casa: do turno, sai mais cedo (paga só as horas feitas).</summary>
public sealed record VomitRules(string From, double Above, double PerHour, string Use,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Relief = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int OutMin = 0);

/// <summary>#320: o calor como causa (<c>Symptoms.heat</c>). A sensação térmica onde o corpo está (dentro de casa, sem ventilação nem ar, só a sombra: <c>IndoorDropC</c> a menos) acima da linha
/// (<c>RestAboveC</c> parado; <c>ExertAboveC</c> no esforço do <c>effort</c>: trabalhando, andando) sorteia uma vez por hora a exaustão pelo calor (<c>Cause</c>), com chance <c>PerHour</c> × excesso/<c>SpanC</c>.
/// Com sede abaixo de <c>ThirstBelow</c> (o corpo sem água para suar) a chance dobra.</summary>
public sealed record HeatRules(string Cause, double RestAboveC, double ExertAboveC, double SpanC, double PerHour, double IndoorDropC, double ThirstBelow);

/// <summary>#320: o esforço como causa (<c>Symptoms.effort</c>): a ação do corpo (nome do <c>ActionType</c>: <c>Work</c>, <c>Travel</c>) feita sem parar por mais de <c>AfterHours</c> horas começa o episódio
/// <c>Cause</c> (dor no corpo, fraqueza). Também diz quem está "no esforço" para o calor.</summary>
public sealed record EffortRules(string Cause, IReadOnlyDictionary<string, double> AfterHours);

/// <summary>#320: o susto como causa (<c>Symptoms.fright</c>): ver alguém desmaiar perto (mesmo prédio e andar) ou ser acordado por um barulho que chega acima de <c>NoiseDb</c>. Chance <c>Chance</c>,
/// mais <c>StabilityWeight</c> × (50 − estabilidade emocional)/50 (quem é mais nervoso se assusta mais), sorteada pelo RNG do mundo (<c>OneShot</c>).</summary>
public sealed record FrightRules(string Cause, double Chance, double NoiseDb, double StabilityWeight);

/// <summary>#320: "chama ajuda" (<c>Symptoms.help</c>). Quem está muito mal (algum sintoma ≥ <c>UnwellAbove</c>) recebe a visita de quem está no mesmo prédio, acordado e livre (o morador, o vizinho
/// em visita): vai até o lado e fica <c>CheckMin</c> minutos, no máximo uma vez a cada <c>EveryH</c> horas. É grave (desmaiou de novo no prazo, ou um sintoma ≥ <c>CallAbove</c>): quem acode liga
/// para o posto de saúde (#321) e o doente vai à consulta no horário dele. <c>Texts</c>: <c>checked</c>, <c>called</c>, <c>closed</c> (<c>{who}</c>, <c>{by}</c>).</summary>
public sealed record HelpRules(double UnwellAbove, int CheckMin, int EveryH, double CallAbove,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null);

/// <summary>#320: o bloco <c>Symptoms</c> do catálogo (ADR-0056).</summary>
public sealed record SymptomRules(
    IReadOnlyList<SymptomDef> Defs, IReadOnlyList<SymptomCause> Causes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FaintRules? Faint = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VomitRules? Vomit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HeatRules? Heat = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EffortRules? Effort = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FrightRules? Fright = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HelpRules? Help = null)
{
    /// <summary>As causas que vêm de uma necessidade (avaliadas a cada leitura, sem estado).</summary>
    [JsonIgnore] public SymptomCause[] NeedCauses { get; } = [.. Causes.Where(c => c.Need is not null)];

    public SymptomDef? Find(string id)
    {
        for (int i = 0; i < Defs.Count; i++)
            if (Defs[i].Id == id) return Defs[i];
        return null;
    }

    public SymptomCause? Cause(string id)
    {
        for (int i = 0; i < Causes.Count; i++)
            if (Causes[i].Id == id) return Causes[i];
        return null;
    }
}

/// <summary>#320: um episódio de sintomas em curso: a causa, quando começou e a curva (copiada da causa ao começar: mudar o dado não mexe no episódio que já corre).</summary>
public sealed record SymptomEpisode(string Cause, long StartMs, int RiseMin, int HoldMin, int FallMin, IReadOnlyList<SymptomPeak> Peaks)
{
    [JsonIgnore] public long EndMs => StartMs + (RiseMin + HoldMin + FallMin) * 60_000L;

    /// <summary>A fração do pico em <paramref name="ms"/> (0 a 1): sobe em linha, fica, cai em linha.</summary>
    public double ShareAt(long ms)
    {
        double min = (ms - StartMs) / 60_000.0;
        if (min < 0) return 0;
        if (min < RiseMin) return min / RiseMin;
        min -= RiseMin;
        if (min <= HoldMin) return 1;
        min -= HoldMin;
        return min < FallMin ? 1 - min / FallMin : 0;
    }
}

/// <summary>#320: o estado do corpo que alimenta decisão (canônico): os episódios em curso e os desmaios recentes (ms, para "desmaiou de novo"). Nulo enquanto nada aconteceu (fora do snapshot e do hash).
/// <c>HelpedMs</c>: a última vez que alguém veio ver como ele está (o "chama ajuda" não repete antes do prazo); <c>CallMs</c>: a ligação ao posto que ainda espera o horário dele (0 = nenhuma).</summary>
public sealed record SymptomState(IReadOnlyList<SymptomEpisode> Episodes, IReadOnlyList<long> Faints,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long HelpedMs = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long CallMs = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? SeenMs = null)
{
    public static readonly SymptomState Empty = new([], []);

    [JsonIgnore] public bool IsEmpty => Episodes.Count == 0 && Faints.Count == 0 && HelpedMs == 0 && CallMs == 0 && SeenMs is null;
}
