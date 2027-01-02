using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Founding;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Ecology;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Economy.Trade;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Geography;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.History.Books;
using LivingWorld.Simulation.History.Distortion;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Narrative;
using LivingWorld.Simulation.Periods;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Archive;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Scenarios;

// Parte de ScenarioRunner — a lista de sistemas e a ordem do relógio. Os padrões estáticos ficam em ScenarioRunner.cs (ordem de inicialização).
public static partial class ScenarioRunner
{
    /// <summary>Ordem: decaimento de necessidade roda antes da decisão de
    /// ação no mesmo tick — senão <see cref="BehaviorDecisionSystem"/> decidiria com o dado de
    /// necessidade do tick anterior. Ambos entram depois de Mortalidade/Natalidade (NPC recém
    /// nascido/morto neste tick já participa da conta certa: morto não decide, nascido decai a
    /// partir do próprio nascimento). Os 4 sistemas de economia entram depois de
    /// <see cref="BehaviorDecisionSystem"/>, nessa ordem — quem contratou hoje já pode produzir
    /// no mesmo dia (Employment antes de Production); preço reage ao estoque já atualizado
    /// (Production antes de MarketPricing); salário é o último evento do mês sobre o Treasury
    /// que a produção/venda alimentou o mês inteiro. <see
    /// cref="SkillPracticeSystem"/> e <see cref="SkillTeachingSystem"/> entram entre Employment e
    /// Production — quem contratou hoje já pratica hoje, e a produção do mesmo dia já lê a
    /// habilidade atualizada (mesmo raciocínio de Employment-antes-de-Production).
    /// <see cref="RelationshipSystem"/> entra depois de <see cref="EmploymentSystem"/> (convivência
    /// em workplace/household alimenta relações antes da prática de habilidade); <see
    /// cref="CourtshipSystem"/> entra antes de <see cref="NatalitySystem"/> (casal formado no
    /// cortejo é quem a natalidade consome via <c>Npc.Spouse</c>).</summary>
    public static IReadOnlyList<ISimulationSystem> DefaultSystems(
        ConversationSessionStore? conversationSessions = null,
        ChronicleGenerationSystem? chronicles = null,
        ExtraordinaryScenarioData? extraordinary = null)
    {
        var systems = new List<ISimulationSystem>
        {
        new PeriodEvolutionSystem(),
        new ClimateYearSystem(),
        new LivingWorld.Simulation.Cosmos.CosmosSystem(), // #688: agenda o que vem do céu (sem o bloco Cosmos, sai na primeira linha)
        new LivingWorld.Simulation.Multiverse.Incursions.IncursionSystem(), // #691: o outro universo que se aproxima (sem o bloco Multiverse, sai na primeira linha)
        new ShelterSystem(), // #831: quem perdeu a casa de dia se abriga antes da noite (a geada é cobrada pelo WeatherSystem)
        new WeatherSystem(), // AD-180: o tempo do dia antes de quem o lê
        new LivingWorld.Simulation.Hearth.HearthSystem(), // #189: lenha, roupa de inverno e luz de cada casa, com o tempo do dia
        new LivingWorld.Simulation.Emergencies.EmergencySystem(), // #1369
        new LivingWorld.Simulation.Press.PressSystem(), // #1566: sem o bloco Press, sai na primeira linha
        new LivingWorld.Simulation.Railways.RailSystem(), // #1505: sem o bloco Railways, sai na primeira linha
        new LivingWorld.Simulation.Fire.FireSystem(), // #210: as causas do dia leem o tempo já sorteado
        new NaturalWaterSystem(), // antes da natalidade: a despensa de água já cheia no dia
        new MortalitySystem(),
        new OutbreakSystem(),
        new LivingWorld.Simulation.Cities.Streets.PavingTechniqueSystem(),
        new LivingWorld.Simulation.Invention.InventionSystem(),
        new LivingWorld.Simulation.History.Towns.TownHistorySystem(), // #827: a fome do ano, contada uma vez
        new FactToReportConversionScheduler(),
        new BookRediscoverySystem(),
        new ColdArchiveSystem(),
        new ServiceSystem(), // #192: a feira de contratar vem antes do namoro do ano
        new CourtshipSystem(),
        new UnionSystem(),
        new NatalitySystem(),
        new LivingWorld.Simulation.Ontogeny.MilestoneProgressSystem(),
        new OrphanCareSystem(),
        new HouseholdCareSystem(), // #151: quem cobre a gestante e quem cuida do velho
        new NeedsDecaySystem(),
        new PhysiologySystem(),
        new LivingWorld.Simulation.Population.Body.GrowthSystem(),
        new GaleSystem(), // #317: o vendaval acorda quem está na rua antes da decisão da hora
        new BehaviorDecisionSystem(DefaultSkillsRules),
        new TradeLedgerSystem(),
        new BuildingOccupancySystem(),
        new ResourceProcessSystem(),
        new EmploymentSystem(),
        new LivingWorld.Simulation.Economy.Labor.Daily.DayLabourSystem(DefaultSkillsRules), // #172: por dia, a busca fora e o tempo parado
        new RelationshipSystem(),
        new MutualAidSystem(),
        new SkillPracticeSystem(DefaultSkillsRules),
        new SkillTeachingSystem(DefaultSkillsRules, DefaultLifeStageRules),
        new WorkHardeningSystem(),
        new LivingWorld.Simulation.Population.Trades.TradeEmergenceSystem(DefaultSkillsRules), // #96: o ofício que nasce da prática (só com o bloco EmergentTrades)
        new LivingWorld.Simulation.Population.Lineages.LineageSystem(), // #61: povo isolado que vira linhagem própria (só com o bloco Lineages)
        new LivingWorld.Simulation.Naming.EmergentNamingSystem(), // #61: cada cultura dá nome ao que nasceu no mundo (só com o bloco EmergentNames)
        new InputSupplySystem(),
        new ProductionSystem(DefaultSkillsRules),
        new FaunaLifecycleSystem(),
        new LivingWorld.Simulation.Wildlife.HuntingSystem(), // #167: a carne na panela e a caça do dia, com a fauna do dia
        new FloraLifecycleSystem(),
        new TemperatureSeasonSystem(),
        new CropSystem(DefaultSkillsRules),
        new MarketPricingSystem(),
        new ShopManagementSystem(DefaultSkillsRules), // #170: demissão por encomenda em queda e o salário do mês, antes do giro
        new LivingWorld.Simulation.Economy.Credit.WorkingCapitalSystem(DefaultSkillsRules), // AD-155: giro antes da folha
        new WagePaymentSystem(),
        new LivingWorld.Simulation.Economy.Circulation.HomeWaresSystem(), // #168: a casa repõe a faca, a panela e a ferramenta de quintal
        new LivingWorld.Simulation.Careers.CareerSystem(), // #263: o turno, o salário do empregador e as contas da casa (só com o bloco Careers e gente no livro)
        new LivingWorld.Simulation.Economy.Credit.CreditSystem(), // AD-155: parcela, calote e falência antes do lucro
        new OwnerDrawSystem(),
        new LivingWorld.Simulation.Economy.Circulation.CityPurseSystem(), // #168: obra, imposto e partilha do cofre da cidade
        new LivingWorld.Simulation.Economy.Venture.VentureSystem(DefaultSkillsRules), // AD-152: quem abre o próprio negócio
        new LivingWorld.Simulation.Cities.Streets.StreetGroundSystem(), // AD-176: pisoteio, superfície e decisão de calçar
        new LivingWorld.Simulation.Cities.Streets.PavingWorksSystem(), // AD-176: a obra de calçamento
        new LivingWorld.Simulation.Cities.Works.BuildWorksSystem(), // AD-184: casa e oficina são obra
        new LivingWorld.Simulation.Cities.Wells.WellSystem(), // #194: poço e chafariz: água, desgaste, conserto e a decisão da próxima obra
        new LivingWorld.Simulation.Cities.Works.WorkHaulSystem(), // AD-195: quem traz o material anda de verdade
        new LivingWorld.Simulation.Cities.Houses.OpenHouseSystem(), // #186: a casa que atende gente de fora
        new LivingWorld.Simulation.Cities.Crafts.BuildingCraftSystem(), // #218: a casa muda com o que se inventa
        new LodgingSystem(),
        new CityGrowthSystem(),
        new ConstructionDemandSystem(),
        new ConstructionSystem(),
        new LivingWorld.Simulation.Economy.Tenure.TenureSystem(), // #171: dono de casa e terra, aluguel, venda e renda
        new MigrationSystem(),
        new EmigrationSystem(), // AD-145: quem não tem lugar vai embora
        new LivingWorld.Simulation.Crime.CrimeSystem(), // AD-150: furto planejado, briga, boato, denúncia e corte
        new RelocationArrivalSystem(),
        new MaterializationSystem(),
        new LivingWorld.Simulation.Cities.Background.BackgroundEconomySystem(), // #257: o que os moradores de fundo gastam no comércio
        new SettlementFoundingSystem(),
        new SpatialSettlementFoundingSystem(),
        new LivingWorld.Simulation.Cultures.IdeologySystem(), // #61: lê o ano que a cultura vai virar logo a seguir (só com CultureValues.Ideologies)
        new LivingWorld.Simulation.Cultures.CultureSystem(), // #115: a virada do ano da cultura, com cidades e casas do ano já no lugar
        new LivingWorld.Simulation.Organizations.OrganizationSystem(), // #116: o mês das organizações, com laços, casas e cidades do mês já no lugar
        new PlayerSearchSystem(),
        new LivingWorld.Simulation.Cognition.DeathNews(), // #144: só por evento agendado
        new LivingWorld.Simulation.Multiverse.PassageSystem(), // #1166: a travessia em etapas (só eventos agendados)
        new PossessionSystem(), // AD-197f: a disputa de vontade da posse comum (só eventos agendados)
        new BurialSystem(), // #1461: a ida ao velório, o velório e o enterro (só eventos agendados)
        new LyingBodySystem(), // #1188: o corpo de quem morreu, até alguém o levar (só eventos agendados)
        new ImpactSystem(), // #1191: o corpo que um impacto moveu para, é acudido e se levanta (só eventos agendados)
        new LifeOfferSystem(), // #955: as propostas da vida a quem um jogador conduz (sem jogador, não há livro e nada roda)
        new LivingWorld.Simulation.Favors.FavorSystem(), // #1444: os pedidos entre moradores, uma vez por dia
        new PlayerWalkSystem(), // #248: o corpo conduzido anda a cada tick fino pelo rumo mantido (só eventos agendados)
        new BodyTaskSystem(), // #243: cortar madeira rende unidade a unidade, no instante em que sai (só eventos agendados)
        chronicles ?? new ChronicleGenerationSystem(),
        conversationSessions ?? new ConversationSessionStore(),
        };
        if (extraordinary?.Enabled == true) systems.AddRange(PowerSystems());
        return systems;
    }

    /// <summary>Os sistemas que só existem onde há poderes, na ordem do relógio.</summary>
    internal static IReadOnlyList<ISimulationSystem> PowerSystems() =>
    [
        new ExtraordinaryStateSystem(),
        new ExtraordinaryPowerStageSystem(),
        new ExtraordinaryPassiveTickSystem(),
        new LivingWorld.Simulation.Extraordinary.Realtime.PowerRealtimeSystem(), // ADR-0073: energia, formas e combate de poder
        new LivingWorld.Simulation.Extraordinary.Afterlife.AfterlifeSystem(), // #217: só eventos agendados
        new LivingWorld.Simulation.Extraordinary.Study.StudySystem(), // #1371: aulas, poções e segredo
        new DimensionPortalSystem(),
        new FaunaDominateSystem(),
        new FloraGrowthSystem(),
    ];
}
