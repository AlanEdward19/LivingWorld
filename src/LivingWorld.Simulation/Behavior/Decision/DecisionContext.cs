using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Opportunity;

namespace LivingWorld.Simulation.Behavior.Decision;

/// <summary>Snapshot efêmero por (NpcId, wake) para scoring de decisão — nunca persistido, nunca
/// <c>[Canonical]</c>, nunca carrega referência a
/// <see cref="WorldState"/>. #145: memória e crença chegam por tipo, pessoa e lugar (<see cref="Knowledge"/>), nunca por texto. Coleções são listas vazias quando sem fatores, nunca <c>null</c>.
/// <see cref="ForesightPreviews"/> é volátil por tick; omitido/
/// <c>null</c> ≡ <see cref="ForesightMechanic.EmptyPreviews"/> (sem alocação no caminho comum). <see cref="Inner"/> traz a vida
/// interior (AD-138); nulo = calmo, sem lembrança de fome e sem hormônio que pese (AD-139).</summary>
public sealed record DecisionContext(
    NpcId NpcId,
    long Tick,
    NeedsSnapshot Needs,
    BodySnapshot Body,
    HouseholdSnapshot? Household,
    IReadOnlyList<Knowledge> RelevantMemories,
    IReadOnlyList<Knowledge> RelevantBeliefs,
    IReadOnlyList<RelationshipFact> KnownRelationships,
    IReadOnlyList<PowerOpportunity> PowerOpportunities,
    Personality Personality,
    ActionType? CurrentAction,
    IReadOnlyDictionary<ActionType, ResolutionResult>? ForesightPreviews = null,
    long WalletAmount = 0,
    double ProvisionTargetDays = 2.0,
    LivingWorld.Simulation.Objects.ObjectComfort Comfort = default,
    InnerLifeSnapshot? Inner = null,
    long FoodUnitPrice = 0,
    bool ShopperOut = false,
    bool FoodStallKnownEmpty = false,
    float SiteOffer = 0,
    bool CanEarn = true,
    double PlanHungerLine = 0,
    double PlanThirstLine = 0,
    int[]? CultureValues = null,
    LivingWorld.Domain.Cultures.CultureModel? Culture = null,
    LivingWorld.Simulation.Cognition.BiasSnapshot Bias = default)
{
    // AD-197m: as propriedades têm set interno para a decisão reaproveitar o mesmo contexto de NPC em NPC no tick (Reset); por fora,
    // o contexto segue imutável (só leitura e `with`).
    /// <summary>#1358: a comida que há em casa fica para a criança com fome: para esta pessoa, a despensa está vazia.</summary>
    public bool LeavesMeal { get; internal set; }
    public NpcId NpcId { get; internal set; } = NpcId;
    public long Tick { get; internal set; } = Tick;
    public NeedsSnapshot Needs { get; internal set; } = Needs;
    public BodySnapshot Body { get; internal set; } = Body;
    public HouseholdSnapshot? Household { get; internal set; } = Household;
    public IReadOnlyList<Knowledge> RelevantMemories { get; internal set; } = RelevantMemories;
    public IReadOnlyList<Knowledge> RelevantBeliefs { get; internal set; } = RelevantBeliefs;
    public IReadOnlyList<RelationshipFact> KnownRelationships { get; internal set; } = KnownRelationships;
    public IReadOnlyList<PowerOpportunity> PowerOpportunities { get; internal set; } = PowerOpportunities;
    public Personality Personality { get; internal set; } = Personality;
    public ActionType? CurrentAction { get; internal set; } = CurrentAction;
    public IReadOnlyDictionary<ActionType, ResolutionResult>? ForesightPreviews { get; internal set; } = ForesightPreviews;
    public long WalletAmount { get; internal set; } = WalletAmount;
    public double ProvisionTargetDays { get; internal set; } = ProvisionTargetDays;
    public LivingWorld.Simulation.Objects.ObjectComfort Comfort { get; internal set; } = Comfort;
    public InnerLifeSnapshot? Inner { get; internal set; } = Inner;
    public long FoodUnitPrice { get; internal set; } = FoodUnitPrice;
    public bool ShopperOut { get; internal set; } = ShopperOut;
    public bool FoodStallKnownEmpty { get; internal set; } = FoodStallKnownEmpty;
    public float SiteOffer { get; internal set; } = SiteOffer;
    public bool CanEarn { get; internal set; } = CanEarn;

    /// <summary>#278 (ADR-0054 b): o fator de urgência do plano do dia: o nível (0–100) abaixo do qual a fome ou a sede já pesa agora (hora do hábito, projeção do turno). 0 = o plano não pressiona.
    /// A utilidade de Comer o lê como o sandbox lê em <c>CriticalNeeds.OnWake</c>.</summary>
    public double PlanHungerLine { get; internal set; } = PlanHungerLine;
    public double PlanThirstLine { get; internal set; } = PlanThirstLine;

    /// <summary>#115: os valores de quem decide e as regras que dizem o peso deles por ação. Nulos sem cultura: nada pesa.</summary>
    public int[]? CultureValues { get; internal set; } = CultureValues;
    public LivingWorld.Domain.Cultures.CultureModel? Culture { get; internal set; } = Culture;

    /// <summary>#163: os vieses da pessoa (paciência, medo de perder, hábito, a casa em volta, o perigo da banca).</summary>
    public LivingWorld.Simulation.Cognition.BiasSnapshot Bias { get; internal set; } = Bias;

    /// <summary>AD-197m: reaproveita o contexto para outra decisão do mesmo tick (o tick é serial e o contexto sem rastro não sai da
    /// decisão). Mesma ordem dos parâmetros do construtor.</summary>
    internal DecisionContext Reset(
        NpcId npcId,
        long tick,
        NeedsSnapshot needs,
        BodySnapshot body,
        HouseholdSnapshot? household,
        IReadOnlyList<Knowledge> relevantMemories,
        IReadOnlyList<Knowledge> relevantBeliefs,
        IReadOnlyList<RelationshipFact> knownRelationships,
        IReadOnlyList<PowerOpportunity> powerOpportunities,
        Personality personality,
        ActionType? currentAction,
        IReadOnlyDictionary<ActionType, ResolutionResult>? foresightPreviews,
        long walletAmount,
        double provisionTargetDays,
        LivingWorld.Simulation.Objects.ObjectComfort comfort,
        InnerLifeSnapshot? inner,
        long foodUnitPrice,
        bool shopperOut,
        bool foodStallKnownEmpty,
        float siteOffer,
        bool canEarn,
        double planHungerLine = 0,
        double planThirstLine = 0,
        int[]? cultureValues = null,
        LivingWorld.Domain.Cultures.CultureModel? culture = null,
        LivingWorld.Simulation.Cognition.BiasSnapshot bias = default)
    {
        NpcId = npcId;
        Tick = tick;
        Needs = needs;
        Body = body;
        Household = household;
        RelevantMemories = relevantMemories;
        RelevantBeliefs = relevantBeliefs;
        KnownRelationships = knownRelationships;
        PowerOpportunities = powerOpportunities;
        Personality = personality;
        CurrentAction = currentAction;
        ForesightPreviews = foresightPreviews;
        WalletAmount = walletAmount;
        ProvisionTargetDays = provisionTargetDays;
        Comfort = comfort;
        Inner = inner;
        FoodUnitPrice = foodUnitPrice;
        ShopperOut = shopperOut;
        FoodStallKnownEmpty = foodStallKnownEmpty;
        SiteOffer = siteOffer;
        CanEarn = canEarn;
        PlanHungerLine = planHungerLine;
        PlanThirstLine = planThirstLine;
        CultureValues = cultureValues;
        Culture = culture;
        Bias = bias;
        return this;
    }

    /// <summary>AD-148: ir comprar comida adianta: a carteira paga uma unidade no mercado mais perto (preço desconhecido = paga,
    /// como antes) e a casa não acabou de achar a banca vazia.</summary>
    public bool CanPayFood => (FoodUnitPrice <= 0 || WalletAmount >= FoodUnitPrice) && !FoodStallKnownEmpty;

    /// <summary>Emoções atuais; calmo sem vida interior.</summary>
    public LivingWorld.Domain.Cognition.Affect Mood => Inner?.Mood ?? default;

    /// <summary>Força (0..100) da lembrança de fome; 0 sem ela.</summary>
    public double FamineMemory => Inner?.FamineMemory ?? 0;

    /// <summary>Hormônios que pesam (AD-139): ciclo e adolescência; nenhum efeito sem vida interior.</summary>
    public LivingWorld.Simulation.Population.Body.HormonalSnapshot Hormones => Inner?.Hormones ?? default;
}

/// <summary>Vida interior que pesa na decisão (AD-138). Nulo no contexto quando o NPC está calmo e sem lembrança de fome — o
/// caso comum —, para não aumentar a alocação de cada decisão.</summary>
/// AD-197l: segue objeto (como struct, cada leitura de humor, fome e hormônio na pontuação copiava o valor inteiro).
/// AD-287 (#245): a decisão sem rastro reaproveita a mesma instância de NPC em NPC (como o contexto, AD-197m); só se lê por valor.
public sealed record InnerLifeSnapshot(
    LivingWorld.Domain.Cognition.Affect Mood, double FamineMemory,
    LivingWorld.Simulation.Population.Body.HormonalSnapshot Hormones = default)
{
    private LivingWorld.Domain.Cognition.Affect _mood = Mood;
    private double _famineMemory = FamineMemory;
    private LivingWorld.Simulation.Population.Body.HormonalSnapshot _hormones = Hormones;

    public LivingWorld.Domain.Cognition.Affect Mood { get => _mood; init => _mood = value; }
    public double FamineMemory { get => _famineMemory; init => _famineMemory = value; }
    public LivingWorld.Simulation.Population.Body.HormonalSnapshot Hormones { get => _hormones; init => _hormones = value; }

    /// <summary>#147: pontos por ação das necessidades de dentro que estão baixas; nulo = nenhuma.</summary>
    public double[]? NeedPulls { get; internal set; }

    /// <summary>#147: a casa de <see cref="NeedPulls"/> da instância reaproveitada (uma por decisor).</summary>
    internal double[] PullBuffer => field ??= new double[LivingWorld.Domain.Behavior.Needs.NeedTables.ActionCount];

    internal InnerLifeSnapshot Reset(LivingWorld.Domain.Cognition.Affect mood, double famineMemory,
        LivingWorld.Simulation.Population.Body.HormonalSnapshot hormones)
    {
        _mood = mood;
        _famineMemory = famineMemory;
        _hormones = hormones;
        NeedPulls = null;
        return this;
    }
}

public readonly record struct NeedsSnapshot(int Hunger, int Thirst, int Sleep, int Social);

public readonly record struct BodySnapshot(
    double Height,
    double Weight,
    double MuscleMass,
    double WorkCapacityMultiplier,
    double MovementCostMultiplier);

/// <summary>AD-197l: struct no contexto (sem objeto por decisão); as visões do domicílio são as do próprio domicílio.</summary>
public readonly record struct HouseholdSnapshot(
    HouseholdId Id,
    IReadOnlyDictionary<ResourceType, long> Stock,
    IReadOnlyList<NpcId> Members);

/// <summary>4 eixos de <see cref="Relationship"/> expostos ao scoring — <c>Familiarity</c>
/// espelha o eixo Debt (4º eixo canônico) no shape do DecisionContext (design P1b).</summary>
public readonly record struct RelationshipFact(
    NpcId With,
    int Trust,
    int Affection,
    int Respect,
    int Familiarity);
