using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>
/// Capacidade extraordinária autorada como dados composicionais. Os textos são ids de catálogo
/// do cenário, não categorias fechadas do motor; nenhum arquétipo exige um tipo C# próprio.
/// </summary>
public sealed record PowerDescriptor(
    string Id,
    string Source,
    IReadOnlyList<string> Effects,
    string Mode,
    IReadOnlyList<string> Costs,
    string Reliability,
    IReadOnlyList<string> FailureModes,
    IReadOnlyList<string> IntrinsicVulnerabilities,
    IReadOnlyList<string> Manifestations,
    IReadOnlyList<string> AcquisitionRules,
    ExtraordinaryAppearanceDescriptor? Appearance = null,
    NeedSubstitutionDescriptor? NeedSubstitution = null,
    double SenescenceRateMultiplier = 1,
    string? ManifestationCondition = null,
    IReadOnlyList<PowerEvolutionStage>? Stages = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerEnergyDescriptor? Energy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PowerFormDescriptor>? Forms = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerCastDescriptor? Cast = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerTollDescriptor? Toll = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerBreathDescriptor? Breath = null);

/// <summary>Indícios visuais genéricos; strings são tokens autorados, nunca arquétipos.</summary>
public sealed record ExtraordinaryAppearanceDescriptor(
    double ScaleMultiplier,
    string SkinTint,
    string MovementTrail);

/// <summary>Troca uma necessidade por consumo de um recurso específico do catálogo.</summary>
public sealed record NeedSubstitutionDescriptor(
    string ReplacesNeed,
    ResourceType Resource,
    long UnitsPerUse);

/// <summary>Estado resolvido de apresentação que uma projeção pode consumir sem interpretar poder.</summary>
public sealed record ExtraordinaryAppearanceState(
    double ScaleMultiplier,
    string SkinTint,
    string MovementTrail);

/// <summary>
/// Estado canônico de um portador. Senescência zero impede envelhecimento, não outras mortes.
/// </summary>
public sealed record ExtraordinaryCarrierState(
    NpcId CarrierId,
    IReadOnlyList<string> PowerIds,
    bool IsManifested,
    string ManifestationState,
    ExtraordinaryAppearanceState Appearance,
    NeedSubstitutionDescriptor? NeedSubstitution,
    double SenescenceRateMultiplier,
    IReadOnlyDictionary<string, double>? PreAlterationTraits = null,
    IReadOnlySet<FactId>? ForgottenFactIds = null,
    NpcId? BondPartnerId = null,
    int LuckCurseAmount = 0,
    long LuckCurseUntilTick = 0,
    double GravityTargetMultiplier = 1,
    IReadOnlySet<FactId>? ImplantedFactIds = null,
    IReadOnlyList<DimensionalPocketEntry>? DimensionalPocket = null,
    IReadOnlyList<DimensionalPortal>? DimensionalPortals = null,
    PendingReincarnationPayload? PendingReincarnation = null,
    NpcId? PossessedBy = null,
    NpcId? BodySwapPartner = null,
    NpcId? ImpersonatingId = null,
    int UseCount = 0,
    int CurrentStageIndex = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerRuntime? Runtime = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Gifts = null); // #1368: os que lhe foram dados; nulo = nunca lhe deram nenhum

/// <summary>Fração de skills/traços a aplicar no próximo nascimento natural.</summary>
public sealed record PendingReincarnationPayload(
    IReadOnlyDictionary<int, double> Skills,
    Personality Personality,
    int FractionPercent,
    long QueuedTick,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    PastLifeKept? Kept = null); // #217: lembranças e vínculos, se o poder os guarda

/// <summary>Recurso fora do estoque/mapa normal, associado ao portador.</summary>
public sealed record DimensionalPocketEntry(int ResourceId, long Quantity);

/// <summary>Portal bidirecional entre duas células enquanto o poder existir.</summary>
public sealed record DimensionalPortal(CellCoord CellA, CellCoord CellB, string PowerId, long SourceInvocationId);

/// <summary>Footprint físico temporário criado por um efeito extraordinário genérico.</summary>
public sealed record ExtraordinaryConstruct(
    long Id,
    NpcId CreatorId,
    string PowerId,
    long SourceInvocationId,
    CellCoord Origin,
    IReadOnlyList<CellCoord> Footprint,
    int Durability,
    int MaxDurability,
    long CreatedAtTick,
    long ExpiresAtTick,
    string AppearanceToken);

/// <summary>Interpretação social autorada pela cultura, nunca pelo nome ou fonte do poder.</summary>
public sealed record ExtraordinaryCulturalResponseRule(
    int CultureId,
    string Manifestation,
    string Response)
{
    /// <summary>ADR-0073: o que quem vê sente (<c>fear</c>, <c>awe</c> ou <c>hostility</c>, <c>:1-100</c>); nulo = a resposta só fica no registro.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Reaction { get; init; }
}

/// <summary>#825: o bloco opcional <c>Extraordinary.Conduct</c>.</summary>
/// <param name="SightM">Até onde se vê um poder na rua (m); nulo = 20 células.</param>
/// <param name="DefenseSeconds">Por quanto tempo devolver em quem começou é defesa.</param>
/// <param name="SeenStrikes">O crime cometido com poder tem por testemunha quem vê o autor, e não só quem está na célula.</param>
public sealed record PowerConductRules(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? SightM = null, double DefenseSeconds = 60, bool SeenStrikes = false);

/// <summary>Conteúdo extraordinário resolvido na borda do cenário.</summary>
public sealed record ExtraordinaryScenarioData
{
    public bool Enabled { get; init; }
    public double Prevalence { get; init; }
    public IReadOnlyList<PowerDescriptor> Descriptors { get; private set; }
    public IReadOnlyList<ExtraordinaryCulturalResponseRule> CulturalResponses { get; init; }
    /// <summary>Genética dos poderes (AD-156). Null → <see cref="PowerInheritanceRules.Default"/>; nulo no snapshot sem poderes.</summary>
    public PowerInheritanceRules? InheritanceRules { get; init; }

    /// <summary>ADR-0073: ambiente, emissores, exposição e objetos que dão poder. Nulo = nada disso no mundo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PowerOriginRules? Origins { get; init; }

    /// <summary>#825: como a gente vê e julga quem usa poder. Nulo = os números de sempre.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PowerConductRules? Conduct { get; init; }

    /// <summary>#1371: o poder que se estuda (feitiços, peça na mão, aulas, segredo, poções). Nulo = nada disso no mundo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PowerStudyRules? Study { get; init; }

    /// <summary>#1444: os níveis de domínio e como se treina. Nulo = mundo de antes: o domínio só soma pontos.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PowerMasteryRules? Mastery { get; init; }

    /// <summary>#217: a reação das pessoas a quem volta da morte, assombra ou lembra de outra vida. Nulo = o padrão, fora do save e do hash.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AfterlifeRules? Afterlife { get; init; }

    public ExtraordinaryScenarioData(
        bool enabled,
        IReadOnlyList<PowerDescriptor> descriptors,
        IReadOnlyList<ExtraordinaryCulturalResponseRule>? culturalResponses = null,
        double prevalence = 0,
        PowerInheritanceRules? inheritanceRules = null)
    {
        Enabled = enabled;
        Prevalence = prevalence;
        Descriptors = descriptors.ToList();
        CulturalResponses = culturalResponses ?? [];
        InheritanceRules = inheritanceRules;
    }

    /// <summary>Registra descritor gerado em runtime (ex.: mistura genética) sem duplicar Id.</summary>
    public void EnsureDescriptor(PowerDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (Descriptors.Any(d => string.Equals(d.Id, descriptor.Id, StringComparison.Ordinal)))
            return;
        var next = new List<PowerDescriptor>(Descriptors.Count + 1);
        next.AddRange(Descriptors);
        next.Add(descriptor);
        Descriptors = next;
    }

    public static ExtraordinaryScenarioData Disabled { get; } = new(false, [], [], 0);
}
