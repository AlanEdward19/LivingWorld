namespace LivingWorld.Simulation.Players;

/// <summary>O estranhamento de <see cref="Observer"/> com o corpo <see cref="Body"/> (AD-197f): quanto a conduta dele fugiu do que
/// a pessoa faria (<see cref="Value"/>), desde quando, se já comentou (boato), se concluiu possessão (crença, não verdade) e se
/// passou a vigiar. Canônico: alimenta o boato, a conclusão e a reação.</summary>
public sealed class Suspicion
{
    public long Observer { get; set; }
    public long Body { get; set; }
    public double Value { get; set; }
    /// <summary>Desde quando (ADR-0050: guardado em ms; no save e no hash, <c>Tick</c> em horas na hora cheia).</summary>
    [System.Text.Json.Serialization.JsonPropertyName("Tick")]
    [System.Text.Json.Serialization.JsonConverter(typeof(LivingWorld.Domain.Shared.HourCompatibleMillisJsonConverter))]
    public long AtMs { get; set; }

    /// <summary>A hora do calendário de <see cref="AtMs"/> (piso), a unidade dos sistemas de fronteira.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long Tick
    {
        get => LivingWorld.Domain.Shared.WorldMillis.ToHourFloor(AtMs);
        set => AtMs = LivingWorld.Domain.Shared.WorldMillis.FromHours(value);
    }
    public bool Rumored { get; set; }
    public bool Concluded { get; set; }
    public bool Vigil { get; set; }

    /// <summary>#1059: onde <see cref="Observer"/> viu o corpo por último, ou onde lhe contaram que ele estava. Nulo = não viu nem ouviu.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BodySighting? Seen { get; set; }

    /// <summary>#1059: quem mora com <see cref="Observer"/> e ainda não ouviu o boato dele (dormia, ou não estava por perto). Nulo = ninguém falta.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<long>? Untold { get; set; }

    /// <summary>#1462: o que fez <see cref="Observer"/> estranhar por último (as causas de <see cref="PossessionManner"/>). Nulo no mundo salvo antes.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Why { get; set; }

    /// <summary>#1085: o que <see cref="Observer"/> ainda não viu porque dormia: a cama vazia, a noite em claro de quem mora com ele. Repara ao acordar.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double Overnight { get; set; }
}

/// <summary>#1059: a célula, o andar e o prédio (<see cref="Street"/> = na rua) em que o corpo foi visto, e quando (ms do mundo).</summary>
public sealed record BodySighting(int X, int Y, int Floor, long Building, long AtMs)
{
    internal const long Street = -1; // o id 0 é de um prédio
}

public enum RiteStage : byte { Waiting, Going, Holding }

/// <summary>O tratamento de um corpo tido por possuído (#208): quem chamou, quem trata, em que pé está e quando anda de novo
/// (<see cref="AtMs"/>), e quanto o último ritual que deu certo ainda tira da força do controle.</summary>
public sealed class RiteCase
{
    /// <summary>Em <see cref="Healer"/>: procurou e a cidade não tem quem saiba.</summary>
    public const long Nobody = -1;

    public long Body { get; set; }

    /// <summary>#1279: o jogador que disse sim a tratar, conduzindo <see cref="Healer"/>. Nulo = quem trata decide por si.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? LedBy { get; set; }
    public long Seeker { get; set; }
    public long Healer { get; set; }
    public RiteStage Stage { get; set; }
    public long AtMs { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double Cut { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long CutUntilMs { get; set; }

    /// <summary>Quem chamou é conduzido pelo jogador, que o pediu: o corpo dele fica livre e a próxima vez é outra escolha.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Asked { get; set; }

    /// <summary>Como acabou o último ritual deste caso; nulo antes do primeiro e durante um.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? How { get; set; }

    /// <summary>Quando mudou de pé pela última vez (saíram, começou, acabou), em ms do mundo.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long SinceMs { get; set; }
}

/// <summary>Livro do estranhamento (AD-197f), ordenado por (observador, corpo). Nulo no mundo enquanto ninguém estranhou ninguém:
/// o mundo sem jogador fica com o hash de antes.</summary>
public sealed class PossessionLedger
{
    public List<Suspicion> Suspicions { get; set; } = [];

    /// <summary>#209: o que cada possuidor já aprendeu, por possuidor. Nulo enquanto ninguém aprendeu nada.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<PossessorMemory>? Lore { get; set; }

    internal PossessorMemory? LoreOf(string possessor) => Lore?.Find(m => m.Possessor == possessor);

    internal PossessorMemory LearnerOf(string possessor)
    {
        if (LoreOf(possessor) is { } known) return known;
        var created = new PossessorMemory { Possessor = possessor };
        Lore ??= [];
        int i = Lore.FindIndex(m => string.CompareOrdinal(m.Possessor, possessor) > 0);
        Lore.Insert(i < 0 ? Lore.Count : i, created);
        return created;
    }

    /// <summary>#208: os tratamentos em aberto, um por corpo, em ordem do corpo. Nulo (fora do save e do hash) sem nenhum.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<RiteCase>? Rites { get; set; }

    internal RiteCase? CaseOf(long body)
    {
        if (Rites is not { } rites) return null;
        foreach (var rite in rites)
            if (rite.Body == body) return rite;
        return null;
    }

    internal void Open(RiteCase rite)
    {
        Rites ??= [];
        int at = Rites.FindIndex(r => r.Body > rite.Body);
        Rites.Insert(at < 0 ? Rites.Count : at, rite);
    }

    internal void Close(RiteCase rite)
    {
        Rites?.Remove(rite);
        if (Rites is { Count: 0 }) Rites = null;
    }

    internal Suspicion Of(long observer, long body)
    {
        int i = Suspicions.BinarySearch(new Suspicion { Observer = observer, Body = body }, Order.Instance);
        if (i >= 0) return Suspicions[i];
        var created = new Suspicion { Observer = observer, Body = body };
        Suspicions.Insert(~i, created);
        return created;
    }

    private sealed class Order : IComparer<Suspicion>
    {
        public static readonly Order Instance = new();
        public int Compare(Suspicion? a, Suspicion? b) =>
            a!.Observer != b!.Observer ? a.Observer.CompareTo(b.Observer) : a.Body.CompareTo(b.Body);
    }
}
