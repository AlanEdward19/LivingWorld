using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Performance;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Ecology;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Shared.Performance;

/// <summary>Cenário de escala com demografia estável (PERF-01) — calibrado para não colapsar
/// como o default (que cai a ~13% dos iniciais em pop 1k/5k). Ajustes vs default (AD-047):
/// mortalidade adulta mais baixa, salários e produção maiores, riscos perinatais menores.</summary>
public static class ScaleScenarioFixture
{
    public const int PopulationSmall = 1_000;
    public const int PopulationLarge = 5_000;

    /// <summary>População viva mínima aceitável após 1 ano-sim = 20% do inicial (tasks T-A2).</summary>
    public static int MinimumAliveAfterOneYear(int initialPopulation) =>
        (int)(initialPopulation * 0.2);

    private static readonly LifeTable ScaleLifeTable = LifeTable.Create(
        maxLongevityYears: 90,
        brackets:
        [
            new LifeTableBracket(0, 1, 0.03),
            new LifeTableBracket(2, 14, 0.005),
            new LifeTableBracket(15, 39, 0.002),
            new LifeTableBracket(40, 59, 0.006),
            new LifeTableBracket(60, 79, 0.025),
            new LifeTableBracket(80, 89, 0.10),
        ]).Value ?? throw new InvalidOperationException("scale life table inválida");

    public static readonly PopulationRules ScalePopulationRules = PopulationRules.Create(
        ScaleLifeTable, fertilityMinAge: 16, fertilityMaxAge: 45, annualConceptionChance: 0.22, gestationDays: 270,
        conditionalInitialMortality: true)
        .Value ?? throw new InvalidOperationException("scale population rules inválida");

    public static readonly EconomyRules ScaleEconomyRules = EconomyRules.Create(
        enabled: true, foodResourceId: 1, waterResourceId: 2,
        capacityByResourceLocation: new Dictionary<(int, int), long>
        {
            [(1, 1)] = 50_000,
            [(2, 1)] = 50_000,
            [(4, 2)] = 50_000,
        },
        // AD-135: a despensa da casa passou a estragar na mesma taxa; 0,5%/dia (84%/ano) comia a reserva anual do fixture
        spoilagePerDayByResource: new Dictionary<int, double> { [1] = 0.00045 },
        wageByProfession: new Dictionary<int, long> { [1] = 150, [2] = 180 },
        priceFloor: new Dictionary<int, long> { [1] = 1, [2] = 1, [4] = 1 },
        priceCeiling: new Dictionary<int, long> { [1] = 25, [2] = 20, [4] = 100 },
        priceSensitivity: 0.15,
        demandBaselinePerNpc: new Dictionary<int, double> { [1] = 0.45, [2] = 0.25 })
        .Value ?? throw new InvalidOperationException("scale economy rules inválida");

    public static readonly FamilyRules ScaleFamilyRules = FamilyRules.Create(
        relationshipDeltas: ScenarioRunner.DefaultFamilyRules.RelationshipDeltas,
        decayPerDay: 0.25,
        contactLossThresholdDays: 30,
        neutralAxisValue: 0,
        attractionWeights: Enum.GetValues<AttractionFactor>().ToDictionary(f => f, _ => 1.0),
        courtshipThreshold: 0.55,
        courtshipDurationDays: 90,
        marriageInitialStock: new Dictionary<int, long> { [1] = 80, [2] = 80 },
        conceptionHealthFloor: 25,
        conceptionRelationshipFloor: 15,
        conceptionResourceFloor: new Dictionary<int, long> { [1] = 3, [2] = 3 },
        maternalDeathRisk: 0.005,
        infantDeathRisk: 0.01,
        vitalityMotherWeight: 0.5,
        vitalityFatherWeight: 0.5,
        vitalityMutationStdDev: 5,
        vitalityMortalityWeight: 0.35,
        upbringingWealthWeight: 0.6,
        environmentalWealthChannelEnabled: true,
        neutralDriftEnabled: false,
        vitalityMortalitySelectionEnabled: true,
        // Sem teto, um workplace de escala (ScaleEconomyCatalog permite milhares de trabalhadores
        // simultâneos) faz RelationshipSystem formar par-a-par O(k²) — 8.000² = 64M pares/dia num
        // único workplace, achado real que tornava LongRunScaleTests impraticável (baseline-
        // timings.md, fase 16 T5). 30 é "círculo social" plausível (mais que qualquer household,
        // bem menos que centenas de colegas) — não afeta nenhum household/workplace pequeno
        // (default de outros cenários nem declara este campo, cai no int.MaxValue sem teto).
        maxCohabitationGroupSize: 30,
        // mesmo modelo social do cenário padrão (AD-128): no trabalho cada um convive com poucos por dia
        bonds: SocialBondRules.Default).Value
        ?? throw new InvalidOperationException("scale family rules inválida");

    /// <summary>Reprodução/predação desligadas — sensor mede custo O(n) de entidades em massa;
    /// pares O(n²) ficam nos testes de ecologia (REALISM-03/04).</summary>
    public static readonly IReadOnlyList<AnimalSpeciesRules> ScaleAnimalSpeciesRules =
    [
        new("wolf", HungerDecayPerTick: 0.5, ReproduceEnergyThreshold: 99, ReproduceRadius: 3,
            ReproduceProbability: 0, PredatorOf: null, PredationProbability: 0),
        new("rabbit", HungerDecayPerTick: 0.35, ReproduceEnergyThreshold: 99, ReproduceRadius: 2,
            ReproduceProbability: 0, PredatorOf: null, PredationProbability: 0),
    ];

    public static readonly IReadOnlyList<PlantSpeciesRules> ScalePlantSpeciesRules =
    [
        new("wheat", MinToleratedTemp: 5, MaxToleratedTemp: 35, MaturityStage: 3,
            CropResourceId: 1, YieldPerMaturePlant: 10, ReproduceRadius: 2, ReproduceProbability: 0),
    ];

    /// <summary>AD-192: <c>LW_AD192=off|nohygiene|noregard|noleft</c> mede o custo do código com a fatia (ou parte dela) desligada.</summary>
    private static LivingWorld.Domain.Cities.CityLayoutRules? Ad192(LivingWorld.Domain.Cities.CityLayoutRules? rules) =>
        Environment.GetEnvironmentVariable("LW_AD192") is { } mode
            ? (rules ?? LivingWorld.Domain.Cities.CityLayoutRules.Default) with
            { Streets = (rules ?? LivingWorld.Domain.Cities.CityLayoutRules.Default).Streets.WithAd192Mode(mode) }
            : rules;

    /// <summary>Ligam a regra no mundo de escala, que tem economia própria; sem elas a medida não passa pelo código novo:
    /// LW_MEASURE_DAY_LABOUR=1 (#172), LW_MEASURE_CIRCULATION=1 (#168), LW_MEASURE_REACTIVE=1 (#170) e LW_MEASURE_TENURE=1 (#171).</summary>
    private static EconomyRules MeasuredEconomy => ScaleEconomyRules with
    {
        DayLabour = Environment.GetEnvironmentVariable("LW_MEASURE_DAY_LABOUR") == "1" ? DayLabourRules.Default : null,
        Circulation = Environment.GetEnvironmentVariable("LW_MEASURE_CIRCULATION") == "1" ? CirculationRules.Default : null,
        Reactive = Environment.GetEnvironmentVariable("LW_MEASURE_REACTIVE") == "1" ? ReactiveRules.Default : null,
        Tenure = Environment.GetEnvironmentVariable("LW_MEASURE_TENURE") == "1" ? TenureRules.Default : null,
    };

    private static bool Ad185Off => Environment.GetEnvironmentVariable("LW_AD185") == "off";

    public static (WorldState World, WorldClock Clock) CreateWorld(
        ulong seed, int initialPopulation, HistoryRules? historyRules = null, LivingWorld.Domain.Objects.ObjectCatalog? objectCatalog = null,
        LivingWorld.Domain.Extraordinary.ExtraordinaryScenarioData? extraordinary = null, LivingWorld.Domain.Behavior.NeedsRules? needsRules = null,
        LivingWorld.Domain.Climate.ClimateRules? climateRules = null, LivingWorld.Domain.Behavior.ActionCatalog? actionCatalog = null)
    {
        int vacancyMult = Math.Max(1, initialPopulation / 100);
        var scenario = ScenarioRunner.Create(
            seed,
            initialPopulation: initialPopulation,
            historyRules: historyRules,
            economyRules: MeasuredEconomy,
            familyRules: ScaleFamilyRules,
            populationRules: ScalePopulationRules,
            perfRules: PerfRules.ScaleSensorInitial,
            workplaceVacancyMultiplier: vacancyMult,
            actionCatalog: actionCatalog ?? MeasuredActions(),
            // AD-173: LW_CITY_LAYOUT=off mede o custo do código com a colocação de antes (separa custo de código de mundo diferente)
            // AD-176: LW_STREETS=off mede sem a rua de verdade (linha reta, sem pisoteio)
            cityLayout: Ad192((Environment.GetEnvironmentVariable("LW_CITY_LAYOUT") == "off", Environment.GetEnvironmentVariable("LW_STREETS") == "off") switch
            {
                // AD-179: LW_AD179=off tira o chão da história e a carga no passo (separa custo de código de mundo com rua desde o dia 0)
                (false, false) => (Environment.GetEnvironmentVariable("LW_AD179") == "off", Environment.GetEnvironmentVariable("LW_AD184") == "off") switch
                {
                    (true, var off184) => ScenarioRunner.DefaultCityLayout with { Streets = (off184 ? ScenarioRunner.DefaultCityLayout.Streets.WithoutAd184() : ScenarioRunner.DefaultCityLayout.Streets) with { HistoryRounds = 0, CarryPmPerKg = 0, SiteLoadKg = 0, NearestJob = !Ad185Off } },
                    // AD-184: LW_AD184=off mede a obra como na AD-179 (casa e oficina sem obra)
                    (false, true) => ScenarioRunner.DefaultCityLayout with { Streets = ScenarioRunner.DefaultCityLayout.Streets.WithoutAd184() with { NearestJob = !Ad185Off } },
                    // AD-185: LW_AD185=off tira a ida de verdade à água e o emprego mais perto de casa
                    _ => Ad185Off ? ScenarioRunner.DefaultCityLayout with { Streets = ScenarioRunner.DefaultCityLayout.Streets with { NearestJob = false } } : null,
                },
                (true, false) => LivingWorld.Domain.Cities.CityLayoutRules.Off,
                (var off, true) => (off ? LivingWorld.Domain.Cities.CityLayoutRules.Off : ScenarioRunner.DefaultCityLayout)
                    with
                { Streets = LivingWorld.Domain.Cities.StreetRules.Off },
            }),
            economyCatalog: ScenarioRunner.ScaleEconomyCatalog(vacancyMult),
            animalSpeciesRules: ScaleAnimalSpeciesRules,
            plantSpeciesRules: ScalePlantSpeciesRules,
            objectCatalog: objectCatalog,
            needsRules: needsRules ?? MeasuredNeeds(),
            extraordinary: extraordinary,
            climateRules: climateRules,
            naturalWaterRules: Ad185Off ? LivingWorld.Domain.Economy.NaturalWaterRules.Default with { Fetch = LivingWorld.Domain.Economy.WaterFetchRules.Off } : null);

        // PERF-01 mede custo e estabilidade demográfica, não a capacidade de um único mercado
        // central alimentar uma metrópole. Depois que cada household ganhou residência física,
        // os moradores mais distantes passaram a consumir o buffer default antes de completar
        // o primeiro deslocamento. Uma reserva anual mantém o fixture causalmente estável sem
        // alterar a economia dos mundos reais nem esconder fome nos respectivos testes.
        const long annualReservePerMember = 400;
        foreach (var household in scenario.World.Households)
        {
            long reserve = annualReservePerMember * household.Members.Count;
            household.Deposit(new ResourceType(1), reserve);
            household.Deposit(new ResourceType(2), reserve);
        }

        EcologyScenarioSeeder.SeedMass(scenario.World, initialPopulation);

        return scenario;
    }

    /// <summary>Mede com o que os mundos do menu trazem: LW_MEASURE_NEEDS=1 o catálogo de necessidades (#147), LW_MEASURE_ASPIRATIONS=1 as aspirações (#148).</summary>
    private static LivingWorld.Domain.Behavior.NeedsRules? MeasuredNeeds()
    {
        bool needs = Environment.GetEnvironmentVariable("LW_MEASURE_NEEDS") == "1", aspirations = Environment.GetEnvironmentVariable("LW_MEASURE_ASPIRATIONS") == "1";
        if (!needs && !aspirations) return null;
        var rules = ScenarioRunner.DefaultNeedsRules;
        if (needs) rules = LivingWorld.Simulation.Behavior.Needs.DefaultNeeds.ApplyTo(rules);
        return aspirations ? LivingWorld.Simulation.Cognition.Aspirations.DefaultAspirations.ApplyTo(rules) : rules;
    }

    /// <summary>O ritmo que a medida pede: <c>LW_MEASURE_LIGHT=1</c> (#606), a cama seguindo o sol; <c>LW_MEASURE_YEAR</c> (#149), <c>1</c> para o calendário e o turno que
    /// segue a luz, <c>luz</c> e <c>calendario</c> para cada parte. Nulo sem nenhum dos dois.</summary>
    private static LivingWorld.Domain.Behavior.ActionCatalog? MeasuredActions()
    {
        string? year = Environment.GetEnvironmentVariable("LW_MEASURE_YEAR");
        bool light = Environment.GetEnvironmentVariable("LW_MEASURE_LIGHT") == "1";
        if (!light && year is not ("1" or "luz" or "calendario")) return null;
        var rhythm = year switch
        {
            "1" => ScenarioRunner.OfTheYear(ScenarioRunner.DefaultLivingRhythm),
            "luz" => ScenarioRunner.OfTheYear(ScenarioRunner.DefaultLivingRhythm) with { Calendar = null },
            "calendario" => ScenarioRunner.DefaultLivingRhythm with { Calendar = ScenarioRunner.DefaultSocialCalendar },
            _ => ScenarioRunner.DefaultLivingRhythm,
        };
        return ScenarioRunner.DefaultActionCatalog with { Rhythm = light ? rhythm with { Light = ScenarioRunner.DefaultLight } : rhythm };
    }
}
