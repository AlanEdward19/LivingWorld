using System.Text.Json.Serialization;
using LivingWorld.Domain.Multiverse.Incursions;

namespace LivingWorld.Domain.Multiverse;

/// <summary>Regras do multiverso (bloco opcional <c>Multiverse</c> do cenário; ausente = desligado). Todo número é dado validado na
/// borda por <see cref="Validate"/>, com o campo no erro.</summary>
public sealed record MultiverseRules
{
    /// <summary>Teto de universos guardados (a raiz conta). Cheio, não nasce outro: nada é apagado sem ordem.</summary>
    public int MaxUniverses { get; init; } = 16;

    /// <summary>Teto de disco do que o multiverso acrescenta à raiz (linhas e universos próprios), em MB. Cheio, não nasce outro.</summary>
    public int MaxMegabytes { get; init; } = 1024;

    /// <summary>De quanto em quanto tempo o passado fica gravado: mais espaçado quanto mais antigo.</summary>
    public InstantRules Instants { get; init; } = new();

    /// <summary>Quantos dias de mundo uma entrada simula no máximo por pedido; o que faltar fica para o próximo.</summary>
    public int CatchUpMaxDays { get; init; } = 3600;

    /// <summary>Dias (no relógio do multiverso) até uma linha sem âncora ficar solta, contados da última visita: só então a coleta pedida a leva.</summary>
    public int AbandonDays { get; init; } = 30;

    public TravelRules Travel { get; init; } = new();

    /// <summary>Recursos que, carregados por alguém, valem como meio de travessia (e o consomem, se o dado diz).</summary>
    public IReadOnlyList<TravelArtifact> Artifacts { get; init; } = [];

    /// <summary>A correspondência deste mundo com os outros (#756); nulo = entre períodos diferentes nada se traduz.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CatalogWords? Words { get; init; }

    /// <summary>Universos que colidem (#691). Nulo = não acontece; é o que diz todo mundo salvo antes dela.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IncursionRules? Incursions { get; init; }

    /// <summary>#1166: as travessias que levam tempo, por meio; nulo = todas são na hora.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PassageRules>? Passages { get; init; }

    /// <summary>#1172: a assinatura do universo de origem. Nulo = ninguém estranha o lugar; é o que diz todo mundo salvo antes dela.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SignatureRules? Signature { get; init; }

    /// <summary>#1173: o rastro de quem altera a história. Nulo = ninguém repara; é o que diz todo mundo salvo antes dele.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AlterationRules? Alteration { get; init; }

    /// <summary>#1174: quem zela pela história. Nulo = ninguém; é o que diz todo mundo salvo antes dele. Só age com <see cref="Alteration"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GuardianRules? Guardian { get; init; }

    /// <summary>#1453: dar de cara consigo mesmo. Nulo = ninguém repara; é o que diz todo mundo salvo antes dele.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MeetingRules? Meeting { get; init; }

    /// <summary>#1463: o caminho de volta de quem não tem mais com que voltar. Nulo = o de sempre (<see cref="WayHomeRules.Default"/>), também em mundo salvo antes dele.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WayHomeRules? WayHome { get; init; }

    /// <summary>A passagem deste meio: a que o nomeia, senão a que vale para qualquer um; nulo = atravessa na hora.</summary>
    public PassageRules? PassageOf(string? power, int? resource)
    {
        PassageRules? any = null;
        foreach (var passage in Passages ?? [])
        {
            if (power is not null && passage.Powers.Contains(power, StringComparer.Ordinal) || resource is { } id && passage.Resources.Contains(id)) return passage;
            if (passage.Powers.Count == 0 && passage.Resources.Count == 0) any = passage;
        }
        return any;
    }

    /// <summary>A passagem que nomeia um poder fora de <paramref name="powers"/>, com o campo; nulo = nenhuma.</summary>
    public string? UnknownPower(IEnumerable<string> powers)
    {
        var known = powers.ToHashSet(StringComparer.Ordinal);
        for (int i = 0; i < (Passages?.Count ?? 0); i++)
            for (int j = 0; j < Passages![i].Powers.Count; j++)
                if (!known.Contains(Passages[i].Powers[j])) return $"Multiverse.Passages[{i}].Powers[{j}]: poder desconhecido '{Passages[i].Powers[j]}'";
        return Signature?.UnknownPower(known) ?? Alteration?.UnknownPower(known);
    }

    public string? Validate()
    {
        if (WayHome?.Validate() is { } way) return way;
        if (MaxUniverses is < 1 or > 256) return "Multiverse.MaxUniverses: de 1 a 256";
        if (MaxMegabytes is < 1 or > 1_048_576) return "Multiverse.MaxMegabytes: de 1 a 1048576";
        if (Instants is null) return "Multiverse.Instants: objeto obrigatório quando declarado";
        if (Instants.Validate() is { } instants) return instants;
        if (CatchUpMaxDays is < 1 or > 360_000) return "Multiverse.CatchUpMaxDays: de 1 a 360000";
        if (AbandonDays is < 0 or > 360_000) return "Multiverse.AbandonDays: de 0 a 360000";
        if (Travel is null) return "Multiverse.Travel: objeto obrigatório quando declarado";
        if (Travel.Validate() is { } travel) return travel;
        if (Artifacts is null) return "Multiverse.Artifacts: lista";
        for (int i = 0; i < Artifacts.Count; i++)
        {
            var artifact = Artifacts[i];
            if (artifact is null || artifact.ResourceId < 1) return $"Multiverse.Artifacts[{i}].ResourceId: inteiro positivo";
            if (!artifact.Jump && !artifact.Cross) return $"Multiverse.Artifacts[{i}]: Jump ou Cross precisa ser true";
            if (Artifacts.Take(i).Any(other => other.ResourceId == artifact.ResourceId))
                return $"Multiverse.Artifacts[{i}].ResourceId: repetido";
        }
        return Words?.Validate() ?? ValidatePassages() ?? Incursions?.Validate() ?? Signature?.Validate() ?? Alteration?.Validate() ?? Guardian?.Validate() ?? Meeting?.Validate();
    }

    private string? ValidatePassages()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var powers = new HashSet<string>(StringComparer.Ordinal);
        var resources = new HashSet<int>();
        bool any = false;
        for (int i = 0; i < (Passages?.Count ?? 0); i++)
        {
            string at = $"Multiverse.Passages[{i}]";
            if (Passages![i] is not { } passage) return $"{at}: objeto";
            if (passage.Validate(at) is { } error) return error;
            if (!ids.Add(passage.Id)) return $"{at}.Id: repetido";
            foreach (string power in passage.Powers)
                if (!powers.Add(power)) return $"{at}.Powers: {power} já tem passagem";
            foreach (int resource in passage.Resources)
                if (!resources.Add(resource)) return $"{at}.Resources: {resource} já tem passagem";
                else if (Artifacts.All(a => a.ResourceId != resource)) return $"{at}.Resources: {resource} não está em Multiverse.Artifacts";
            if (passage.Powers.Count > 0 || passage.Resources.Count > 0) continue;
            if (any) return $"{at}: só uma passagem pode valer para qualquer meio (sem Powers nem Resources)";
            any = true;
        }
        return null;
    }
}

/// <summary>Um objeto que atravessa: <see cref="Jump"/> volta no tempo, <see cref="Cross"/> vai a outro universo.</summary>
public sealed record TravelArtifact(int ResourceId, bool Jump = true, bool Cross = true, bool Consumed = false);

/// <summary>O quanto a história resiste a ser reescrita (inércia, ADR-0008) e o preço de errar. A dificuldade da volta soma a base, a
/// distância e o que aconteceu entre o destino e agora; quem tenta rola contra ela (perfil dramático do <c>Resolver</c>).</summary>
public sealed record TravelRules
{
    public int BaseDifficulty { get; init; } = 6;
    /// <summary>Dificuldade por década de distância no tempo.</summary>
    public double PerDecade { get; init; } = 1;
    /// <summary>Dificuldade pela história pesada no caminho: a soma da significância dos fatos, em raiz, vezes isto.</summary>
    public double FactWeight { get; init; } = 0.5;
    /// <summary>Fato registrado em livro (o escrito sobrevive às testemunhas) pesa isto a mais.</summary>
    public double WrittenBonus { get; init; } = 1;
    /// <summary>#1070: o que cada testemunha viva pesa a mais no fato que viu, em raiz: a primeira conta mais que a vigésima. Nulo = <see cref="DefaultWitnessBonus"/>, e fora do snapshot.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? WitnessBonus { get; init; }
    public const double DefaultWitnessBonus = 0.25;
    public int MaxDifficulty { get; init; } = 18;
    /// <summary>Saúde perdida numa travessia que falha (a crítica custa o dobro). Nunca mata sozinha.</summary>
    public int Injury { get; init; } = 20;
    /// <summary>Erro de instante numa chegada parcial, em dias (sorteado até isto).</summary>
    public int DriftDays { get; init; } = 30;

    public string? Validate()
    {
        if (BaseDifficulty is < 0 or > 40) return "Multiverse.Travel.BaseDifficulty: de 0 a 40";
        if (!(PerDecade is >= 0 and <= 20)) return "Multiverse.Travel.PerDecade: de 0 a 20";
        if (!(FactWeight is >= 0 and <= 20)) return "Multiverse.Travel.FactWeight: de 0 a 20";
        if (!(WrittenBonus is >= 0 and <= 10)) return "Multiverse.Travel.WrittenBonus: de 0 a 10";
        if (WitnessBonus is { } seen && !(seen is >= 0 and <= 10)) return "Multiverse.Travel.WitnessBonus: de 0 a 10";
        if (MaxDifficulty is < 0 or > 40) return "Multiverse.Travel.MaxDifficulty: de 0 a 40";
        if (Injury is < 0 or > 100) return "Multiverse.Travel.Injury: de 0 a 100";
        if (DriftDays is < 0 or > 3600) return "Multiverse.Travel.DriftDays: de 0 a 3600";
        return null;
    }
}

/// <summary>Os instantes a que dá para voltar: todo dia por <see cref="DailyDays"/>, toda virada de mês por <see cref="MonthlyYears"/>, e
/// daí para trás toda virada de ano.</summary>
public sealed record InstantRules
{
    public int DailyDays { get; init; } = 30;
    public int MonthlyYears { get; init; } = 10;

    public string? Validate()
    {
        if (DailyDays is < 1 or > 360_000) return "Multiverse.Instants.DailyDays: de 1 a 360000";
        if (MonthlyYears is < 0 or > 1000) return "Multiverse.Instants.MonthlyYears: de 0 a 1000";
        return null;
    }
}
