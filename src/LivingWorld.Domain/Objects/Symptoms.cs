using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#320: um sintoma do corpo (náusea, febre, tontura, dor, fraqueza), tudo em dado (<c>Symptoms.defs</c>). A intensidade (0–100) vem das causas; o que ela faz
/// também é dado: <c>Refuse</c> (necessidade → intensidade a partir da qual a pessoa recusa o uso que a sobe: a náusea tira a vontade de comer), <c>RestAbove</c> (pede deitar),
/// <c>SkipShiftAbove</c> (falta ao turno, avisando), <c>WalkLoss</c> e <c>WorkLoss</c> (fração perdida do passo e do desempenho com a intensidade em 100).</summary>
public sealed record SymptomDef(
    string Id, string Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Refuse = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? RestAbove = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? SkipShiftAbove = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double WalkLoss = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double WorkLoss = 0);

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
public sealed record VomitRules(string From, double Above, double PerHour, string Use,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null);

/// <summary>#320: o bloco <c>Symptoms</c> do catálogo (ADR-0056).</summary>
public sealed record SymptomRules(
    IReadOnlyList<SymptomDef> Defs, IReadOnlyList<SymptomCause> Causes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FaintRules? Faint = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VomitRules? Vomit = null)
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

/// <summary>#320: o estado do corpo que alimenta decisão (canônico): os episódios em curso e os desmaios recentes (ms, para "desmaiou de novo"). Nulo enquanto nada aconteceu (fora do snapshot e do hash).</summary>
public sealed record SymptomState(IReadOnlyList<SymptomEpisode> Episodes, IReadOnlyList<long> Faints)
{
    public static readonly SymptomState Empty = new([], []);

    [JsonIgnore] public bool IsEmpty => Episodes.Count == 0 && Faints.Count == 0;
}
