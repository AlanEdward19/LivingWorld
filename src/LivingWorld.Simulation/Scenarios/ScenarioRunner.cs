using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Performance;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Ecology;
using LivingWorld.Simulation.Population;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>Monta o cenário "default" (vila medieval: 24h/dia, 30 dias/mês, 12 meses/ano, 100
/// NPCs iniciais) e roda N ticks, devolvendo os dois hashes. Usado pelos testes de determinismo
/// (mesmo processo e entre processos, via LivingWorld.Workers) e pelos golden hashes.</summary>
public static partial class ScenarioRunner
{
    public const int DefaultInitialPopulation = 100;

    /// <summary>Teto de disco (blocos e log) por pessoa viva por ano da vila padrão (#156): a pior das 20 seeds de
    /// <c>tests/baselines/bytes-per-npc-year.json</c>, anos 4 a 10, mais 10% de folga. Era 80.000, o de <see cref="DefaultPerfRules"/>, que
    /// segue como está porque entra no hash do mundo.</summary>
    public const long DefaultMaxBytesPerNpcPerYear = 15_300;

    public static readonly PerfRules DefaultPerfRules = PerfRules.Default;

    public static WorldCalendar DefaultCalendar { get; } = new(HoursPerDay: 24, DaysPerMonth: 30, MonthsPerYear: 12);

    private static readonly GeographyCatalog DefaultCatalog = new(
        TerrainIds: new HashSet<int> { 1, 2, 3 }, BiomeIds: new HashSet<int> { 1 }, ResourceIds: new HashSet<int>());

    private static readonly CostWeights DefaultCostWeights = new(
        // O grid procedural cresceu para materializar casas/workplaces; 1h por célula fazia uma
        // travessia urbana ocupar dias. Cada célula default representa 30 minutos de caminhada.
        // AD-197o2 (ADR-0052): a escala única, 1,5 m por célula a 1,4 m/s: uma célula de terreno leve em ~1,07 s; a subida escala junto
        Base: LivingWorld.Domain.Geography.WorldScale.CellBaseHours, AltitudeWeight: LivingWorld.Domain.Geography.WorldScale.CellBaseHours,
        TerrainWeight: new Dictionary<int, double> { [1] = 1.0, [2] = 1.5, [3] = 3.0 });

    /// <summary>AD-197o2: o custo de andar de um mapa de região (célula de ~250 m, 3 min a pé por célula de terreno leve), para os
    /// mundos em que a pergunta é "longe" no sentido de uma hora de caminhada (despensa, espólio, obra de rua), que nos 1,5 m da
    /// vila não existe: a vila toda se atravessa em um minuto.</summary>
    public static readonly CostWeights RegionalCostWeights = new(
        Base: 0.05, AltitudeWeight: 0.05,
        TerrainWeight: new Dictionary<int, double> { [1] = 1.0, [2] = 1.5, [3] = 3.0 });

    public static readonly CultureId DefaultCulture = new(1);

    public static readonly CellCoord DefaultVillageLocation = new(5, 5);

    // Profissão 1 = lavrador, 2 = ferreiro (nome só neste comentário — o motor só vê o id).
    // Sorteadas por peso uniforme na criação do NPC.
    public static readonly PopulationCatalog DefaultPopulationCatalog = new(
        CultureIds: new HashSet<int> { 1 }, ProfessionIds: new HashSet<int> { 1, 2 }, LocationTypeIds: new HashSet<int>());

    // Tábua de época (AD-130): dado em LifeTable.PreIndustrial.
    private static readonly LifeTable DefaultLifeTable = LifeTable.PreIndustrial;

    public static readonly PopulationRules DefaultPopulationRules = PopulationRules.Create(
        DefaultLifeTable, fertilityMinAge: 16, fertilityMaxAge: 45, annualConceptionChance: 0.25, gestationDays: 270,
        conditionalInitialMortality: true)
        .Value is { } populationDefaults
        ? populationDefaults with { Transitions = ReproductiveTransitionRules.PreIndustrial } // #161: mundo novo nasce com as transições do corpo
        : throw new InvalidOperationException("population rules default inválida — bug no cenário, não no gerador");

    // Conteúdo real do cenário medieval: decaimento por hora tal que sede
    // (33h) e sono (67h) esgotam antes de fome (50h) sem comer/dormir — pressão de sobrevivência
    // mensurável em dias, não em minutos.
    public static readonly NeedsRules DefaultNeedsRules = NeedsRules.Create(
        hungerDecayPerHour: 2.0, thirstDecayPerHour: 3.0, sleepDecayPerHour: 1.5, socialDecayPerHour: 1.0,
        urgencyThreshold: 70, maxActionSelectionSteps: 10, hysteresisEnabled: true,
        continuityBonus: 5.0, homelessSleepEfficiency: 0.5,
        starvationSurvivalHours: NeedsRules.DefaultStarvationSurvivalHours)
        .Value is { } needsDefaults
        ? needsDefaults with { SelfCare = SelfCareRules.Default } // mundo novo nasce com o cuidado do dia a dia
        : throw new InvalidOperationException("needs rules default inválida — bug no cenário, não no gerador");

    // Criança até 14 (mesmo corte de fertilidade mínima não se aplica ainda), adulto até 64,
    // idoso dali em diante — coerente com DefaultLifeTable (mortalidade sobe de novo aos 60).
    public static readonly LifeStageRules DefaultLifeStageRules = LifeStageRules.Create(childMaxAge: 14, adultMaxAge: 64)
        .Value ?? throw new InvalidOperationException("life stage rules default inválida — bug no cenário, não no gerador");

    // Teto único compartilhado pelas 13 habilidades; taxas-base
    // por fonte — Tutoring/Parental maiores que Observation (mestre dedicado ensina melhor que
    // colega de trabalho, mesmo raciocínio de SkillTeachingSystem.GainFromTutoring); lavrador
    // (profissão 1) pratica Agriculture, ferreiro (profissão 2) pratica Craft, mesmo par de
    // DefaultEconomyCatalog.LocationTypeByProfession.
    public static readonly SkillsRules DefaultSkillsRules = SkillsRules.Create(
        cap: 100,
        baseRateBySource: new Dictionary<SkillGainSource, double>
        {
            [SkillGainSource.Practice] = 0.02, // AD-132: maestria em anos de prática, não meses
            [SkillGainSource.DeliberateTraining] = 0.03,
            [SkillGainSource.School] = 0.0, // vila medieval sem escola
            [SkillGainSource.Parental] = 0.025, // o que a casa ensina, até metade do que os adultos dela sabem
            [SkillGainSource.Observation] = 0.004,
            [SkillGainSource.Tutoring] = 0.012,
        },
        skillByProfession: new Dictionary<int, SkillType> { [1] = new SkillType(0), [2] = new SkillType(7) },
        teachingSkill: new SkillType(6))
        .Value ?? throw new InvalidOperationException("skills rules default inválida — bug no cenário, não no gerador");

    public static readonly FamilyRules DefaultFamilyRules = FamilyRules.Create(
        relationshipDeltas: BuildDefaultRelationshipDeltas(),
        decayPerDay: 0.25,
        contactLossThresholdDays: 30,
        // 0 = desconhecido: sem contato o vínculo esfria até ser esquecido, em vez de subir para o meio da escala (AD-128)
        neutralAxisValue: 0,
        // Appearance fica de fora: o peso só entra com AppearanceRules (WithAppearanceAttraction), senão o hash mudaria
        attractionWeights: Enum.GetValues<AttractionFactor>().Where(f => f != AttractionFactor.Appearance).ToDictionary(f => f, _ => 1.0),
        courtshipThreshold: 0.55,
        courtshipDurationDays: 90,
        marriageInitialStock: new Dictionary<int, long> { [1] = 50, [2] = 50 },
        conceptionHealthFloor: 30,
        conceptionRelationshipFloor: 20,
        conceptionResourceFloor: new Dictionary<int, long> { [1] = 5, [2] = 5 },
        // base 0,7%: com os fatores de idade e paridade o efetivo fica perto dos ~10 por mil partos da Inglaterra 1650–1800
        maternalDeathRisk: 0.007,
        infantDeathRisk: 0.03,
        vitalityMotherWeight: 0.5,
        vitalityFatherWeight: 0.5,
        vitalityMutationStdDev: 5,
        vitalityMortalityWeight: 0.4,
        upbringingWealthWeight: 0.6,
        environmentalWealthChannelEnabled: true,
        neutralDriftEnabled: false,
        vitalityMortalitySelectionEnabled: true,
        personalityHeritability: 0.7,
        bonds: SocialBondRules.Default).Value is { } familyDefaults
        ? familyDefaults with
        {
            Pressure = PopulationPressureRules.Measured, // AD-148: freios preventivos ligados (backlog 08, item 38)
            Care = HouseholdCareRules.PreIndustrial, // #151: gestação, resguardo e velhice na rotina da casa
            Kin = KinRules.Default, // #173: criação e parentesco
            SmallChild = SmallChildRules.Default, // #201: criança pequena não fica só
        }
        : throw new InvalidOperationException("family rules default inválida — bug no cenário, não no gerador");

    /// <summary>#192: as regras padrão mais o costume de casar tarde. Como num arquivo de cenário, o costume só existe no mundo que o declara.</summary>
    public static readonly FamilyRules LateMarriageFamilyRules = DefaultFamilyRules with { Marriage = MarriageCustomRules.Default };

    private static Dictionary<(RelationshipEventType, RelationshipAxis), double> BuildDefaultRelationshipDeltas()
    {
        var deltas = new Dictionary<(RelationshipEventType, RelationshipAxis), double>();
        foreach (var type in Enum.GetValues<RelationshipEventType>())
            foreach (var axis in Enum.GetValues<RelationshipAxis>())
                deltas[(type, axis)] = 0;
        deltas[(RelationshipEventType.Cohabitation, RelationshipAxis.Trust)] = 1.5;
        deltas[(RelationshipEventType.Cohabitation, RelationshipAxis.Affection)] = 1.0;
        // Conversa validada com o jogador: ganho leve de
        // Trust/Affection por turno, menor que Cohabitation (convivência diária pesa mais que um
        // único turno de diálogo); Respect/Debt ficam no default 0 (conversa não demonstra
        // competência nem cria obrigação).
        deltas[(RelationshipEventType.Conversation, RelationshipAxis.Trust)] = 0.5;
        deltas[(RelationshipEventType.Conversation, RelationshipAxis.Affection)] = 0.5;
        // Ser socorrido cria gratidão e obrigação: a relação de quem recebeu com quem ajudou ganha confiança,
        // afeto, respeito e dívida (Debt). Aplicado só no sentido receptor→ajudante (MutualAidSystem).
        deltas[(RelationshipEventType.Help, RelationshipAxis.Trust)] = 2.0;
        deltas[(RelationshipEventType.Help, RelationshipAxis.Affection)] = 2.0;
        deltas[(RelationshipEventType.Help, RelationshipAxis.Respect)] = 1.0;
        deltas[(RelationshipEventType.Help, RelationshipAxis.Debt)] = 3.0;
        // Comprar de alguém é negócio repetido: confiança e respeito crescem devagar, a cada compra, com quem atende.
        deltas[(RelationshipEventType.Trade, RelationshipAxis.Trust)] = 0.5;
        deltas[(RelationshipEventType.Trade, RelationshipAxis.Respect)] = 0.2;
        // Herdar de quem morreu: gratidão e saudade, uma vez por morte.
        deltas[(RelationshipEventType.Inheritance, RelationshipAxis.Trust)] = 1.0;
        deltas[(RelationshipEventType.Inheritance, RelationshipAxis.Affection)] = 1.5;
        // Ser furtado e descobrir quem foi: a vítima perde confiança, afeto e respeito pelo ladrão (só no sentido vítima→ladrão).
        deltas[(RelationshipEventType.Betrayal, RelationshipAxis.Trust)] = -8.0;
        deltas[(RelationshipEventType.Betrayal, RelationshipAxis.Affection)] = -5.0;
        deltas[(RelationshipEventType.Betrayal, RelationshipAxis.Respect)] = -3.0;
        return deltas;
    }

    /// <summary>#282 (ADR-0065): o ritmo pessoal do mundo grande, em dado (o mesmo bloco vai para os mundos do menu). Os pesos do cronotipo
    /// são os validados no sandbox (consciencioso madruga; impulsivo e extrovertido atrasam); o turno é do LUGAR: a lavoura começa
    /// meia hora depois do nascer do sol do motor, a forja às 7 e folga no 7º dia da semana; o diarista (adulto sem ofício com turno), às 8.
    /// Sem tabela global: cada pessoa acorda, trabalha, procura companhia e deita pelo próprio estado.</summary>
    public static readonly LivingRhythmRules DefaultLivingRhythm = new()
    {
        ChronoTraits = new Dictionary<string, double> { ["conscientiousness"] = -1.0, ["impulsivity"] = 0.6, ["extroversion"] = 0.4 },
        ChronoSpreadHours = 2.5,
        ChronoDrawHours = 0.67,
        WakeAfterSunriseHours = 1,
        FallbackSunriseHour = 6,
        FallbackSunsetHour = 18,
        Stages =
        [
            new RhythmStage(LifeStage.Child, SleepHours: 10, ChronoScale: 0.3, ShiftHours: -0.5),
            new RhythmStage(LifeStage.Adult, SleepHours: 8, ChronoScale: 1, ShiftHours: 0),
            new RhythmStage(LifeStage.Elder, SleepHours: 8, ChronoScale: 0.6, ShiftHours: -1),
        ],
        SpouseShare = 0.4,
        PrepHours = 1,
        BedAfterSunsetHours = 4,
        MaxExtraSleepHours = 2,
        TiredBelow = 30,
        TiredPullHours = 2,
        SocialBeforeBedHours = 0, // a noite livre é de companhia até deitar (com 1 h e 2,5 h a ida de volta do turno comia a janela: 20% dos adultos com social 0)
        SocialHours = 4,
        SocialExtroversionHours = 1.5,
        RestDaySocialAfterWakeHours = 4,
        RestDayLaterHours = 1.5,
        DarkOutingFactor = 0.15,
        HomewardBeforeBedHours = 3,
        Shifts =
        [
            new RhythmShift(LocationTypeId: 1, ProfessionId: 1, FromSunrise: true, StartHour: 0.5, Hours: 8, FlexHours: 1.5, RestWeekdays: []),
            new RhythmShift(LocationTypeId: 2, ProfessionId: 2, FromSunrise: false, StartHour: 7, Hours: 8, FlexHours: 1, RestWeekdays: [6]),
        ],
        DayLabour = new RhythmShift(LocationTypeId: 0, ProfessionId: null, FromSunrise: false, StartHour: 8, Hours: 8, FlexHours: 1, RestWeekdays: [6]),
    };

    /// <summary>#594 (AD-403): a rua perto de casa dos mundos do menu (dado). A criança de 4 anos para cima brinca: corre entre pontos da rua a
    /// até 12 células (18 m) da porta, parando de 10 s a 1 min em cada um, volta para casa uma corrida em dez e fica lá de 10 a 40 min. O
    /// adulto à toa sai a cada 5–45 min (o vizinho, o recado: até 30 m, parando de 30 s a 3 min), metade das saídas é o tempo livre de sempre.
    /// O idoso dá a volta: até 15 m, parando de 1 a 5 min (a soleira, a conversa), em casa de 10 a 60 min, uma saída em três é o tempo livre de
    /// sempre. Todos entram uma hora antes da cama. Só no passo fino; o cenário de código não tem o bloco (as goldens não mudam).</summary>
    public static readonly IReadOnlyList<RhythmOutdoors> DefaultOutdoors =
    [
        new(LifeStage.Child, MinAgeYears: 4, RadiusCells: 12, PauseMinSeconds: 10, PauseMaxSeconds: 60, HomeMinMinutes: 10, HomeMaxMinutes: 40,
            HomeShare: 0.1, HomeBeforeBedHours: 1),
        new(LifeStage.Adult, MinAgeYears: 0, RadiusCells: 20, PauseMinSeconds: 30, PauseMaxSeconds: 180, HomeMinMinutes: 5, HomeMaxMinutes: 45,
            HomeShare: 0.5, HomeBeforeBedHours: 1, LeisureShare: 0.5),
        new(LifeStage.Elder, MinAgeYears: 0, RadiusCells: 10, PauseMinSeconds: 60, PauseMaxSeconds: 300, HomeMinMinutes: 10, HomeMaxMinutes: 60,
            HomeShare: 0.5, HomeBeforeBedHours: 1, LeisureShare: 0.33),
    ];

    /// <summary>#606: a luz nas duas pontas do dia, nos mundos do menu (dado; o cenário de código não tem o bloco e as goldens dele não mudam).</summary>
    public static readonly RhythmLight DefaultLight = new(
    [
        new(LifeStage.Child, BedAfterSunsetHours: 1.5, MinSleepHours: 8, EveningHomeFactor: 0.3),
        new(LifeStage.Adult, BedAfterSunsetHours: 2, MinSleepHours: 7, EveningHomeFactor: 0.5),
        new(LifeStage.Elder, BedAfterSunsetHours: 2, MinSleepHours: 7, EveningHomeFactor: 0.5),
    ], LongNightHours: 8);

    /// <summary>#149: o turno da roça dos mundos do menu acompanha a luz: dois terços do dia claro, de 6 a 11 h (o Estatuto de 1563 manda trabalhar do
    /// amanhecer à noite no inverno e das 5 h às 19 h no verão, com as pausas). Na média do ano são as 8 h de antes.</summary>
    public static readonly RhythmSeason DefaultFieldSeason = new(DaylightShare: 0.66, MinHours: 6, MaxHours: 11);

    /// <summary>#149: o calendário social dos mundos do menu (dado): o sétimo dia sem turno, a feira do dia 15, quatro festas do ano e os três costumes que
    /// reúnem gente. O cenário de código não tem o bloco (as goldens não mudam).</summary>
    public static readonly SocialCalendar DefaultSocialCalendar = new()
    {
        Days =
        [
            new("rest", "Dia de descanso") { Weekdays = [6], Works = false, FromHour = 10, ToHour = 20, Square = 40, Friend = 40, Builders = 12 },
            new("fair", "Feira do mês") { DaysOfMonth = [15], FromHour = 8, ToHour = 20, Market = 150, Square = 40 },
            new("spring", "Festa da primavera") { DaysOfMonth = [10], Month = 4, Works = false, FromHour = 10, ToHour = 22, Square = 500 },
            new("midsummer", "Festa do meio do verão") { DaysOfMonth = [24], Month = 6, Works = false, FromHour = 10, ToHour = 22, Square = 500 },
            new("harvest", "Festa da colheita") { DaysOfMonth = [29], Month = 9, Works = false, FromHour = 10, ToHour = 22, Square = 500 },
            new("midwinter", "Festa do meio do inverno") { DaysOfMonth = [25], Month = 12, Works = false, FromHour = 10, ToHour = 20, Square = 500 },
        ],
        Customs =
        [
            new(CustomKind.Wedding, AfterDays: 2, FromHour: 14, Hours: 5, CustomPlace.Square, MinAffection: 15, NeighborCells: 40, MaxGuests: 60),
            new(CustomKind.Funeral, AfterDays: 1, FromHour: 14, /* depois da jornada da manhã: 3 h de velório não custam o dia de quem foi */ Hours: 3, CustomPlace.Home, MinAffection: 15, NeighborCells: 25, MaxGuests: 30),
            new(CustomKind.Christening, AfterDays: 7, FromHour: 15, Hours: 3, CustomPlace.Home, MinAffection: 25, NeighborCells: 15, MaxGuests: 20),
        ],
    };

    /// <summary>#149: o ritmo com o ano dentro: a roça segue a luz do dia, e há folga, feira, festa e costume.</summary>
    public static LivingRhythmRules OfTheYear(LivingRhythmRules rhythm) => rhythm with
    {
        Shifts = [.. rhythm.Shifts.Select(s => s.FromSunrise ? s with { Season = DefaultFieldSeason } : s)],
        Calendar = DefaultSocialCalendar,
        IdleJoinHours = 2,
    };

    // Durações máximas das ações do cenário medieval. #282: a rotina não é mais uma tabela por hora (RoutineSlots): é o ritmo de cada
    // pessoa (DefaultLivingRhythm); fora do trabalho, da companhia e da cama, Idle (DefaultAction).
    public static readonly ActionCatalog DefaultActionCatalog = (ActionCatalog.Create(
        maxDurationHours: new Dictionary<ActionType, int>
        {
            [ActionType.Eat] = 2,
            [ActionType.Sleep] = 8,
            [ActionType.Work] = 8,
            [ActionType.Socialize] = 3,
            [ActionType.Travel] = 4,
            [ActionType.Idle] = 2,
            [ActionType.Buy] = 2,
            [ActionType.UsePower] = 1,
            [ActionType.Steal] = 1,
        },
        routineSlots: [],
        defaultAction: ActionType.Idle)
        .Value ?? throw new InvalidOperationException("action catalog default inválido — bug no cenário, não no gerador"))
        with
    { Rhythm = DefaultLivingRhythm };

    // Conteúdo real do cenário medieval: trigo (1) e água (2) são o alimento/água
    // que Eat consome; ferro (4) é o produto da ferraria. Fazenda e ferraria são
    // sua própria loja (um Workplace só, papel de produção+mercado decidido por
    // MarketLocationTypeIds, não uma classe Market separada) — profissão 1 (lavrador) trabalha
    // na fazenda, profissão 2 (ferreiro) na ferraria, mesmo par já usado pela rotina.
    // Sem recurso de célula exigido: DefaultCatalog (Geografia) não declara recurso
    // natural nenhum (ResourceIds vazio) — exigir um aqui travaria toda produção em silêncio.
    public static readonly EconomyRules DefaultEconomyRules = (EconomyRules.Create(
        enabled: true, foodResourceId: 1, waterResourceId: 2,
        capacityByResourceLocation: new Dictionary<(int ResourceId, int LocationTypeId), long>
        {
            [(1, 1)] = 1000, // trigo na fazenda
            [(2, 1)] = 1000, // água na fazenda (poço da propriedade)
            [(4, 2)] = 1000, // ferro na ferraria
        },
        spoilagePerDayByResource: new Dictionary<int, double> { [1] = 0.00045 }, // só trigo estraga: ~15%/ano (AD-135)
                                                                                 // Salário mensal precisa cobrir consumo diário (Eat gasta ~1 trigo + 1 água por vez,
                                                                                 // aproximadamente 1x/dia por necessidade) a preço de mercado — ~60/mês de custo a preço 1-2,
                                                                                 // wage bem acima disso dá folga real, não só sobrevivência no fio da navalha.
        wageByProfession: new Dictionary<int, long> { [1] = 90, [2] = 110 },
        priceFloor: new Dictionary<int, long> { [1] = 1, [2] = 1, [4] = 1 },
        priceCeiling: new Dictionary<int, long> { [1] = 20, [2] = 15, [4] = 80 },
        priceSensitivity: 0.2,
        demandBaselinePerNpc: new Dictionary<int, double> { [1] = 0.5, [2] = 0.3 },
        wageTaxRate: 0.05) // a cidade retém 5% do salário
        .Value ?? throw new InvalidOperationException("economy rules default inválida — bug no cenário, não no gerador"))
        with
    {
        SurplusDrawShare = 1.0,
        PresenceNeedsWork = true, // AD-144: o lucro acima de 12 folhas sai todo mês; AD-149: só lavra quem trabalha (E1)
        Venture = VentureRules.Default with { LocationTypeIds = [2], EquipmentResourceId = 4, EquipmentUnits = 40 }, // AD-152: o ferreiro abre a forja dele
        Credit = CreditRules.Default with { HiringPayrollMonths = 3 }, // AD-155: empréstimo em moeda que existe, capital de giro e falência; #903: contrata com caixa para três meses da folha
        Circulation = CirculationRules.Default, // #168: ferro das casas, minério, fazenda comum que fecha a conta e o cofre que gasta
        DayLabour = DayLabourRules.Default, // #172: trabalho por dia e volta ao trabalho
        Reactive = ReactiveRules.Default, // #170: salário, preço e quadro da oficina que reagem ao estado
        InitialCoin = new InitialCoinRules(), // #168: a mesma soma do começo, repartida entre casas, oficinas e cidade (ADR-0088)
        Tenure = TenureRules.Default, // #171: dono, venda, aluguel, herança e garantia de casa e terra (ADR-0086)
    };

    /// <summary>#202: na vila de código a água entre casas só chega com alguém que a leva. Os cenários JSON escolhem no bloco <c>Presence</c>.</summary>
    public static readonly LivingWorld.Domain.Population.Presence.PresenceRules DefaultPresenceRules = new() { Water = new LivingWorld.Domain.Population.Presence.WaterAidRules() };

    /// <summary>Invenção dos cenários (código e JSON), num lugar só. AD-157b: a carga pessoal (`PantryNeedsPresence`) ligada, com a
    /// refeição de rotina (docs/domain/household-provisioning.md).</summary>
    public static readonly LivingWorld.Domain.Invention.InventionRules DefaultInventionRules = LivingWorld.Domain.Invention.InventionRules.Default with { PantryNeedsPresence = true, PrototypeNeedsPresence = true };

    /// <summary>Tipos de local que são oficina de ofício (AD-144): a ferraria é do mestre ferreiro; a fazenda, terra comum,
    /// fica sem dono (o excedente vai à cidade). Ver <see cref="WorkplaceOwnership"/>.</summary>
    public static readonly IReadOnlyList<int> DefaultCraftLocationTypeIds = [2];

    /// <summary>O traçado padrão com o que é desta vila: a ferraria (tipo 2) incomoda quem mora perto (#195).</summary>
    public static readonly LivingWorld.Domain.Cities.CityLayoutRules DefaultCityLayout = LivingWorld.Domain.Cities.CityLayoutRules.Default with
    {
        Streets = LivingWorld.Domain.Cities.StreetRules.Default with
        {
            Places = LivingWorld.Domain.Cities.PlaceRules.Default with { NuisanceByLocationType = new Dictionary<int, double> { [2] = 1.0 } },
        },
    };

    /// <summary>Ferramenta do lavrador (AD-144): ~3 kg de ferro por pessoa (relha e sega repartidas, foice, enxada, pá), ~2 kg
    /// gastos por ano de uso (afiar, recalçar a relha, perder e quebrar); sem ferro, pau e pedra rendem ~60%. Estimativas
    /// sem fonte firme, na ordem de grandeza do consumo de ferro per capita da Europa medieval.</summary>
    public static readonly ToolUse DefaultFarmTool = new(ResourceId: 4, KitPerWorker: 3, WearPerWorkerYear: 2, UntooledOutput: 0.6);

    public static readonly EconomyCatalog DefaultEconomyCatalog = new(
        Recipes: new Dictionary<int, ProductionRecipe>
        {
            // Fazenda produz trigo e água (poço da propriedade) — sem isso, sede nunca teria
            // fonte nenhuma no cenário default e a vila se extinguiria por sede em qualquer
            // horizonte longo, violando o objetivo #1 (100 anos coerente).
            // MaxWorkersPerCycle acompanha MaxVacancies (SeedDefaultWorkplaces) — teto de vaga
            // menor que o teto de produção deixaria gente contratada sem contar pra produção
            // real, um gargalo artificial que a vila inteira sentiria (visto na prática: 100
            // NPCs, só 15 vagas, população inteira morrendo de fome com celeiro cheio e sem
            // vender nada).
            [1] = (ProductionRecipe.Create(
                inputs: new Dictionary<int, long>(), outputs: new Dictionary<int, long> { [1] = 10, [2] = 8 },
                requiresCellResource: null, maxWorkersPerCycle: 80)
                .Value ?? throw new InvalidOperationException("recipe fazenda inválida")) with
            { Tool = DefaultFarmTool },
            [2] = ProductionRecipe.Create(
                inputs: new Dictionary<int, long>(), outputs: new Dictionary<int, long> { [4] = 5 },
                requiresCellResource: null, maxWorkersPerCycle: 40)
                .Value ?? throw new InvalidOperationException("recipe ferraria inválida"),
        },
        MarketLocationTypeIds: [1, 2],
        LocationTypeByProfession: new Dictionary<int, int> { [1] = 1, [2] = 2 });

    public static readonly IReadOnlyList<ProcessRecipe> DefaultProcessRecipes =
    [
        ProcessRecipe.Create(ProcessKind.Plant, new Dictionary<int, long>(), 1, 1, null, 1).Value!,
    ];

    /// <summary>Espécies animais do cenário medieval default — lobo/coelho pra
    /// futura <c>FaunaLifecycleSystem</c>.</summary>
    public static readonly IReadOnlyList<AnimalSpeciesRules> DefaultAnimalSpeciesRules =
    [
        // AD-135: chances por dia; uma ninhada de lobo por ano (fim do inverno), coelho em ninhadas de ~30 dias na primavera e verão
        new("wolf", HungerDecayPerTick: 0.5, ReproduceEnergyThreshold: 60, ReproduceRadius: 3, ReproduceProbability: 0.05, PredatorOf: "rabbit", PredationProbability: 0.25, BreedStartMonth: 1, BreedEndMonth: 2, GestationDays: 300, LitterSize: 2, AnnualMortality: 0.25, HuntsOnlyWhenHungry: true, WandersWhenHungry: true),
        new("rabbit", HungerDecayPerTick: 0.35, ReproduceEnergyThreshold: 50, ReproduceRadius: 2, ReproduceProbability: 0.1, PredatorOf: null, PredationProbability: 0, Diet: AnimalSpeciesRules.FloraDiet, ForageRadius: 2, MealEnergy: 25, GrazeStageCost: 500, BreedStartMonth: 2, BreedEndMonth: 8, GestationDays: 30, LitterSize: 3, AnnualMortality: 0.6, WandersWhenHungry: true),
    ];

    /// <summary>#167: o clima padrão com o relento de geada pesando no contágio e a estação na morte.</summary>
    private static readonly LivingWorld.Domain.Climate.ClimateRules RoughWinters = LivingWorld.Domain.Climate.ClimateRules.Default with
    { Weather = LivingWorld.Domain.Climate.ClimateRules.Default.Weather! with { RoughSleepContagion = 3, SeasonDeathPerC = 0.0215, IndoorContagionPerC = 0.043 } };

    /// <summary>#167: as mesmas espécies quando o mundo tem <see cref="LivingWorld.Domain.Ecology.WildlifeRules"/>: a colônia de coelho cruza e pasta em volta
    /// das tocas, ninhadas do tamanho das de verdade, e o lobo caça no território, come menos vezes e não vive só de coelho.
    /// Sem a regra valem as de cima, byte a byte.</summary>
    public static readonly IReadOnlyList<AnimalSpeciesRules> WildAnimalSpeciesRules =
    [
        DefaultAnimalSpeciesRules[0] with { HungerDecayPerTick = 0.15, ReproduceRadius = 9, PredationProbability = 0.1, LitterSize = 4 },
        DefaultAnimalSpeciesRules[1] with { ReproduceRadius = 4, LitterSize = 5, ForageRadius = 4 },
    ];

    /// <summary>Espécies vegetais do cenário medieval default — trigo alinhado ao
    /// recurso alimentício <see cref="DefaultEconomyRules.FoodResourceId"/>.</summary>
    public static readonly IReadOnlyList<PlantSpeciesRules> DefaultPlantSpeciesRules =
    [
        // AD-135: pasto silvestre (perene, cresce devagar no frio): ~2 semanas de verão para amadurecer, brota ~5%/dia, não vai ao celeiro
        new("crop1", MinToleratedTemp: -5, MaxToleratedTemp: 35, MaturityStage: 720, CropResourceId: 1, YieldPerMaturePlant: 0, ReproduceRadius: 2, ReproduceProbability: 0.002),
    ];

    /// <summary>Delta sazonal por bioma (4 estações) — bioma 1 do default tem amplitude
    /// temperada, com variação ao longo do ano.</summary>
    public static readonly IReadOnlyList<BiomeSeasonTemperatureRules> DefaultBiomeSeasonTemperatureRules =
    [
        new(BiomeId: 1, SeasonDeltas: [-6f, 0f, 10f, 2f]),
    ];

    /// <summary>Receitas com tetos de trabalhadores altos para cenário de escala.</summary>
    public static EconomyCatalog ScaleEconomyCatalog(int workerCapMultiplier)
    {
        int mult = Math.Max(1, workerCapMultiplier);
        return new EconomyCatalog(
            Recipes: new Dictionary<int, ProductionRecipe>
            {
                [1] = (ProductionRecipe.Create(
                    inputs: new Dictionary<int, long>(), outputs: new Dictionary<int, long> { [1] = 10, [2] = 8 },
                    requiresCellResource: null, maxWorkersPerCycle: 80 * mult)
                    .Value ?? throw new InvalidOperationException("recipe fazenda inválida")) with
                { Tool = DefaultFarmTool },
                [2] = ProductionRecipe.Create(
                    inputs: new Dictionary<int, long>(), outputs: new Dictionary<int, long> { [4] = 5 },
                    requiresCellResource: null, maxWorkersPerCycle: 40 * mult)
                    .Value ?? throw new InvalidOperationException("recipe ferraria inválida"),
            },
            MarketLocationTypeIds: DefaultEconomyCatalog.MarketLocationTypeIds,
            LocationTypeByProfession: DefaultEconomyCatalog.LocationTypeByProfession);
    }

    /// <summary><paramref name="economyRules"/> permite ao harness de teste base/tratamento
    /// variar só um parâmetro (ex.: capacidade de um recurso) sem duplicar o resto
    /// da montagem do cenário — default é <see cref="DefaultEconomyRules"/>, ninguém fora de
    /// teste precisa informar.</summary>
    public static (WorldState World, WorldClock Clock) Create(
        ulong seed, int maxIterationsPerTick = 1000, int initialPopulation = DefaultInitialPopulation,
        EconomyRules? economyRules = null, FamilyRules? familyRules = null, PerfRules? perfRules = null,
        PopulationRules? populationRules = null, int workplaceVacancyMultiplier = 1,
        EconomyCatalog? economyCatalog = null, HistoryRules? historyRules = null,
        IReadOnlyList<AnimalSpeciesRules>? animalSpeciesRules = null,
        IReadOnlyList<PlantSpeciesRules>? plantSpeciesRules = null,
        LivingWorld.Domain.Health.DiseaseRules? diseaseRules = null,
        LivingWorld.Domain.Climate.ClimateRules? climateRules = null,
        LivingWorld.Domain.Crime.TheftRules? theftRules = null,
        LivingWorld.Domain.Cities.PavingRules? pavingRules = null,
        LivingWorld.Domain.Ontogeny.OntogenyRules? ontogenyRules = null,
        LivingWorld.Domain.Population.AppearanceRules? appearanceRules = null,
        LivingWorld.Domain.Objects.ObjectCatalog? objectCatalog = null,
        AgricultureRules? agricultureRules = null, NaturalWaterRules? naturalWaterRules = null,
        LivingWorld.Domain.Invention.InventionRules? inventionRules = null, NeedsRules? needsRules = null,
        LivingWorld.Domain.Crime.CrimeRules? crimeRules = null, LivingWorld.Domain.Extraordinary.ExtraordinaryScenarioData? extraordinary = null,
        LivingWorld.Domain.Ecology.WildlifeRules? wildlifeRules = null, // #167: nulo = ligada; WildlifeRules.Disabled = a fauna de antes
        LivingWorld.Domain.Cities.CityLayoutRules? cityLayout = null, // AD-173: nulo = DefaultCityLayout (ruas e lotes)
        CostWeights? costWeights = null, // AD-197o2: nulo = 1,5 m por célula; RegionalCostWeights = célula de ~250 m (mapa de região, sem planta)
        LivingWorld.Domain.Hearth.HearthRules? hearthRules = null, // #189: nulo = a casa aquecida ligada; HearthRules.Disabled = o mundo de antes
        LivingWorld.Domain.Population.Presence.PresenceRules? presenceRules = null, // #68: nulo = DefaultPresenceRules; PresenceRules sem mecânica = nenhuma exige encontro
        LivingWorld.Domain.Economy.DearthRules? dearthRules = null, // #191: nulo = DearthRules.Default; DearthRules sem parte nenhuma = sem o socorro
        LivingWorld.Domain.Cultures.CultureRules? cultureRules = null, // #115: nulo = sem o bloco de cultura (o mundo de antes)
        LivingWorld.Domain.Organizations.OrganizationRules? organizationRules = null, // #116: nulo = sem o bloco de organizações (o mundo de antes)
        ActionCatalog? actionCatalog = null) // #282: nulo = o ritmo pessoal de DefaultActionCatalog (testes trocam o dado do ritmo ou voltam à tabela)
    {
        var rules = economyRules ?? DefaultEconomyRules;
        var family = familyRules ?? DefaultFamilyRules;
        var perf = perfRules ?? DefaultPerfRules;
        var population = populationRules ?? DefaultPopulationRules;
        var catalog = economyCatalog ?? DefaultEconomyCatalog;
        var history = historyRules ?? HistoryRules.Disabled;
        var people = DefaultPopulationCatalog;
        var actions = actionCatalog ?? DefaultActionCatalog;
        var hearth = hearthRules ?? LivingWorld.Domain.Hearth.HearthRules.Default;
        if (LivingWorld.Simulation.Hearth.HearthSetup.Applies(hearth, rules)) // #189: o lenheiro, a lenha e o turno dele
        {
            rules = LivingWorld.Simulation.Hearth.HearthSetup.Extend(rules, hearth);
            catalog = LivingWorld.Simulation.Hearth.HearthSetup.Extend(catalog, hearth);
            people = LivingWorld.Simulation.Hearth.HearthSetup.Extend(people, hearth);
            actions = LivingWorld.Simulation.Hearth.HearthSetup.Extend(actions, hearth);
        }
        var world = new WorldState(
            DefaultCalendar, seed, InitialMap(seed, initialPopulation, costWeights), people, population,
            needsRules ?? DefaultNeedsRules, actions, DefaultLifeStageRules,
            economyRules: rules, economyCatalog: catalog, familyRules: family, perfRules: perf,
            historyRules: history, processRecipes: DefaultProcessRecipes,
            animalSpeciesRules: animalSpeciesRules ?? (wildlifeRules is { Enabled: false } ? DefaultAnimalSpeciesRules : WildAnimalSpeciesRules),
            plantSpeciesRules: plantSpeciesRules ?? DefaultPlantSpeciesRules,
            biomeSeasonTemperatureRules: DefaultBiomeSeasonTemperatureRules, diseaseRules: diseaseRules ?? LivingWorld.Domain.Health.DiseasePresets.PreIndustrial, climateRules: climateRules ?? RoughWinters, theftRules: theftRules ?? LivingWorld.Domain.Crime.TheftRules.Default, pavingRules: pavingRules,
            ontogenyRules: ontogenyRules ?? LivingWorld.Domain.Ontogeny.OntogenyDefaults.Human,
            appearanceRules: appearanceRules, objectCatalog: objectCatalog, agricultureRules: agricultureRules ?? AgricultureRules.Default with { Granary = new() },
            naturalWaterRules: naturalWaterRules ?? NaturalWaterRules.Default, extraordinary: extraordinary,
            cityRules: LivingWorld.Domain.Cities.CityRules.Disabled with { Layout = cityLayout ?? DefaultCityLayout });
        world.UseHearth(LivingWorld.Simulation.Hearth.HearthSetup.Applies(hearth, rules) ? hearth : null); // #189
        world.UseWildlife(wildlifeRules ?? LivingWorld.Domain.Ecology.WildlifeRules.Default); // #167
        world.UseInvention(inventionRules ?? DefaultInventionRules); // AD-141
        world.UseDearth(dearthRules ?? LivingWorld.Domain.Economy.DearthRules.Default); // #191: os cenários JSON escolhem no bloco Dearth
        world.UseCrime(crimeRules ?? LivingWorld.Domain.Crime.CrimeRules.Default); // AD-150
        world.UsePresence(presenceRules ?? DefaultPresenceRules);
        world.UseBrain(LivingWorld.Domain.Cognition.BrainRules.Default); // AD-160b: cérebro ligado no cenário de código
        world.UseCultures(cultureRules); // #115
        world.UseOrganizations(organizationRules); // #116
        var initialCity = new City(
            world.NextCityId(), DefaultVillageLocation, world.CurrentDate.TotalHours,
            foundedFromCityId: null, AggregatePopulationPool.Empty, name: Cities.CityNameGenerator.Generate(world, DefaultCulture)); // AD-178
        world.AddCity(initialCity);
        // A infraestrutura fundadora ocupa primeiro o núcleo urbano. Com residências físicas,
        // criar milhares de casas antes empurrava fazenda/mercado e forja para a periferia,
        // tornando o deslocamento longo demais para sustentar a produção da vila.
        SeedDefaultWorkplaces(world, initialCity, workplaceVacancyMultiplier);
        if (initialPopulation > 0)
        {
            PopulationSeeder.SeedInitial(
                world, initialPopulation, DefaultCulture, DefaultVillageLocation, initialCity.Id);
            SeedInitialEconomyBuffer(world);
            LivingWorld.Simulation.Economy.WorkplaceOwnership.AssignFoundingMasters(world, DefaultCraftLocationTypeIds);
            LivingWorld.Simulation.Hearth.HearthSetup.SeedStart(world); // #189
            if (initialPopulation == DefaultInitialPopulation)
                EcologyScenarioSeeder.SeedDefault(world);
        }

        LivingWorld.Simulation.Extraordinary.Culture.ExtraordinaryPrevalenceSeeder.Seed(world); // AD-156: no-op com poderes desligados
        LivingWorld.Simulation.Extraordinary.Realtime.PowerArtifacts.Opening(world);
        LivingWorld.Simulation.Cities.Streets.StreetGroundSystem.SeedHistory(world); // AD-179: a vila nasce com o chão que o uso fez
        world.OweOpeningPass(); // #290: o mundo que nasce aqui deve a passada da hora em que começa
        return (world, new WorldClock(DefaultSystems(extraordinary: extraordinary), maxIterationsPerTick));
    }

    /// <summary>As regras de família da vila sem uma das opcionais, pelo nome dela em <see cref="FamilyRules"/>: o controle de
    /// <c>tests/golden/rule-off-hashes.json</c>, que cobra que desligar a regra devolva o mundo de antes dela.</summary>
    public static FamilyRules FamilyRulesWithout(string rule) => rule switch
    {
        nameof(FamilyRules.Marriage) => DefaultFamilyRules with { Marriage = null, Kin = null, SmallChild = null }, // #173 e #201 vêm depois: sem as três, o mundo é o de antes da #192
        nameof(FamilyRules.Kin) => DefaultFamilyRules with { Kin = null },
        nameof(FamilyRules.SmallChild) => DefaultFamilyRules with { SmallChild = null },
        _ => throw new ArgumentException($"regra sem controle desligado: '{rule}'", nameof(rule)),
    };

    /// <summary>#166: a cena do golden em que nenhuma doença nova surge: o mundo é o de antes da doença dinâmica, byte a byte.</summary>
    public const string DiseaseEvolutionOff = "disease-evolution-off";

    /// <summary>#161: a cena do golden sem tristeza no cuidado, sem ciclo que falha e sem gêmeos idênticos: o mundo de antes, byte a byte.</summary>
    public const string ReproductionExtrasOff = "reproduction-extras-off";

    /// <summary>#151: a cena do golden sem gestação, resguardo e velhice na rotina: o mundo de antes, byte a byte.</summary>
    public const string HouseholdCareOff = "household-care-off";

    /// <summary>#192: a cena do golden com o costume de casar tarde declarado (<see cref="LateMarriageFamilyRules"/>), a das corridas de século.</summary>
    public const string LateMarriage = "late-marriage";

    /// <summary>#1428: a cena do golden sem o plano do dia (<see cref="LivingWorld.Domain.Cognition.PsycheRules.KeepsDayPlan"/>): o mundo de antes, byte a byte.</summary>
    public const string DayPlanOff = "day-plan-off";

    /// <summary><paramref name="scenario"/>: <c>default</c>, uma das cenas acima ou o nome de uma regra opcional de família desligada
    /// (<see cref="FamilyRulesWithout"/>).</summary>
    public static (string CanonicalHash, string VolatileHash) RunAndHash(ulong seed, long ticks, string scenario = "default")
    {
        bool before192 = scenario is DiseaseEvolutionOff or ReproductionExtrasOff or HouseholdCareOff; // o mundo de antes do casamento tardio
        bool today = scenario is "default" or LateMarriage or DayPlanOff;
        // cada cena desligada desliga também a regra que veio depois da dela: o hash gravado segue provando o mundo de antes dela
        var (world, clock) = Create(seed,
            diseaseRules: today ? null : LivingWorld.Domain.Health.DiseasePresets.PreIndustrial with
            {
                Evolution = scenario == DiseaseEvolutionOff ? null : LivingWorld.Domain.Health.DiseasePresets.PreIndustrial.Evolution! with { HouseholdFlightFear = null }, // #764
            },
            populationRules: scenario is ReproductionExtrasOff or DiseaseEvolutionOff ? DefaultPopulationRules with { Transitions = null } : null,
            familyRules: before192 ? DefaultFamilyRules with { Care = null, Marriage = null, Kin = null, SmallChild = null } : scenario switch { "default" or DayPlanOff => null, LateMarriage => LateMarriageFamilyRules, _ => FamilyRulesWithout(scenario) }, // recusa a cena desconhecida
            needsRules: scenario is "default" or LateMarriage ? null : DefaultNeedsRules with // #1428; fora das cenas de hoje, também sem o bloco SelfCare
            {
                Psyche = DefaultNeedsRules.Psyche with { KeepsDayPlan = null },
                SelfCare = today ? DefaultNeedsRules.SelfCare : null,
            },
            hearthRules: today ? null : LivingWorld.Domain.Hearth.HearthRules.Disabled, // #189
            climateRules: today ? null : LivingWorld.Domain.Climate.ClimateRules.Default, // #167, com as duas de baixo
            wildlifeRules: today ? null : LivingWorld.Domain.Ecology.WildlifeRules.Disabled,
            agricultureRules: today ? null : LivingWorld.Domain.Economy.AgricultureRules.Default,
            cityLayout: today ? null : DefaultCityLayout with { Streets = DefaultCityLayout.Streets with { OpenYards = true } }); // #674
        clock.Run(world, ticks);
        return (WorldSnapshot.CanonicalHash(today ? world : WithoutOpenYards(world)), WorldSnapshot.VolatileHash(world));
    }

    /// <summary>#674: o mesmo mundo sem a marca do quintal aberto, que só existe para o controle e entraria no hash do mundo de antes dela.</summary>
    internal static WorldState WithoutOpenYards(WorldState world)
    {
        var saved = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        saved["CityRules"]!["Layout"]!["Streets"]!.AsObject().Remove("OpenYards");
        return WorldSnapshot.Deserialize(saved.ToJsonString());
    }
}
