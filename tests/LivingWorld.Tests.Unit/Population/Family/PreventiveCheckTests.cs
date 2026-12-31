using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Population.Family;

/// <summary>Freios preventivos da vila pré-industrial (AD-145): casar e o primeiro filho dependem de meios, a família de origem
/// manda comida antes da esmola, a esmola é racionada até a virada do mês, e quem não tem lugar vai embora.</summary>
public class PreventiveCheckTests
{
    private static readonly WorldCalendar Calendar = new(24, 30, 12);
    private static readonly CellCoord Home = new(1, 1);
    private static readonly ResourceType Food = new(1);

    private static readonly Personality Prudent = Personality.Create(50, 50, 100, 50, 50, 50, 50, 50, 0, 100).Value!;
    private static readonly Personality Reckless = Personality.Create(50, 50, 0, 50, 50, 50, 50, 50, 100, 0).Value!;
    private static readonly Personality Restless = Personality.Create(50, 50, 50, 50, 100, 100, 50, 100, 50, 0).Value!;

    private static EconomyRules Economy() => EconomyRules.Create(
        enabled: true, foodResourceId: 1, waterResourceId: 2,
        capacityByResourceLocation: new Dictionary<(int, int), long>(),
        spoilagePerDayByResource: new Dictionary<int, double>(), wageByProfession: new Dictionary<int, long>(),
        priceFloor: new Dictionary<int, long> { [1] = 1, [2] = 1 }, priceCeiling: new Dictionary<int, long> { [1] = 5, [2] = 5 },
        priceSensitivity: 0, demandBaselinePerNpc: new Dictionary<int, double>()).Value!;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    /// <summary>A configuração medida no AD-145, sem o costume do casamento (#192), que tem os próprios testes.</summary>
    private static readonly FamilyRules Measured = ScenarioRunner.DefaultFamilyRules with { Pressure = PopulationPressureRules.Measured, Marriage = null };

    private static WorldState World(FamilyRules? family = null, CityRules? cities = null,
        LivingWorld.Domain.Ontogeny.OntogenyRules? ontogeny = null, DiseaseRules? disease = null, ulong seed = 3)
    {
        var world = new WorldState(
            Calendar, seed, ScenarioRunner.DefaultMap(1), ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, economyRules: Economy(), economyCatalog: ScenarioRunner.DefaultEconomyCatalog,
            familyRules: family ?? Measured, cityRules: cities, ontogenyRules: ontogeny, diseaseRules: disease);
        world.CurrentDate = WorldDate.Epoch(Calendar).AddYears(40);
        return world;
    }

    private static Npc Person(WorldState world, Sex sex, int age, Personality personality, long wallet = 0, NpcId? mother = null)
    {
        var npc = new Npc(
            world.NextNpcIdAndAdvance(), "npc", sex, world.CurrentDate.AddYears(-age), new CultureId(1), Home,
            motherId: mother, fatherId: null, household: null, health: 100, personality: personality,
            profession: new ProfessionType(1), currentLocation: Home, wallet: new Money(wallet));
        world.AddNpc(npc);
        return npc;
    }

    private static Household House(WorldState world, params Npc[] members)
    {
        var house = new Household(world.NextHouseholdIdAndAdvance(), Home, members[0].Id, members.Select(m => m.Id).ToList());
        world.AddHousehold(house);
        foreach (var m in members) m.JoinHousehold(house.Id);
        return house;
    }

    private static TickContext Ctx(WorldState world, Sink sink) => new(world, world.Rng, world.Scheduler, sink);

    [Fact]
    public void A_prudent_couple_with_no_work_and_no_savings_puts_off_marrying()
    {
        var world = World();
        var him = Person(world, Sex.Male, 28, Prudent);
        var her = Person(world, Sex.Female, 24, Prudent);

        Assert.True(HouseholdMeans.MarriageReadiness(world, him, her) < 0.3);
        Assert.True(HouseholdMeans.MarriageReadiness(world, her, him) < 0.3);
    }

    [Fact]
    public void Work_and_savings_lift_the_brake_and_the_reckless_ignore_it()
    {
        var world = World();
        var him = Person(world, Sex.Male, 28, Prudent, wallet: 5000);
        var her = Person(world, Sex.Female, 24, Prudent);
        him.Hire(new WorkplaceId(1));
        var poorReckless = Person(world, Sex.Male, 28, Reckless);
        var otherPoor = Person(world, Sex.Female, 24, Prudent);

        Assert.Equal(1.0, HouseholdMeans.MarriageReadiness(world, her, him), 6);
        Assert.Equal(1.0, HouseholdMeans.MarriageReadiness(world, poorReckless, otherPoor), 6);
    }

    [Fact]
    public void Without_the_rule_means_do_not_matter()
    {
        var world = World(ScenarioRunner.DefaultFamilyRules with { Pressure = null, Marriage = null }); // desligado (o cenário de código liga desde o AD-148)
        var him = Person(world, Sex.Male, 28, Prudent);
        var her = Person(world, Sex.Female, 24, Prudent);

        Assert.Equal(1.0, HouseholdMeans.MarriageReadiness(world, him, her));
        Assert.Equal(1.0, HouseholdMeans.FirstBirthReadiness(world, her, him, House(world, her, him)));
    }

    [Fact]
    public void A_jobless_couple_with_an_empty_pantry_puts_off_only_the_first_child()
    {
        var world = World();
        var him = Person(world, Sex.Male, 28, Prudent);
        var her = Person(world, Sex.Female, 24, Prudent);
        var home = House(world, her, him);

        Assert.True(HouseholdMeans.FirstBirthReadiness(world, her, him, home) < 0.6);

        her.SetReproduction(new LivingWorld.Domain.Population.Body.ReproductiveState(Parity: 1));
        Assert.Equal(1.0, HouseholdMeans.FirstBirthReadiness(world, her, him, home));
    }

    [Fact]
    public void A_working_couple_does_not_put_off_the_first_child()
    {
        var world = World();
        var him = Person(world, Sex.Male, 28, Prudent);
        var her = Person(world, Sex.Female, 24, Prudent);
        him.Hire(new WorkplaceId(1));

        Assert.Equal(1.0, HouseholdMeans.FirstBirthReadiness(world, her, him, House(world, her, him)));
    }

    [Fact]
    public void An_old_grandmother_with_a_full_pantry_sends_food_to_her_hungry_grandchildren_before_any_alms()
    {
        var world = World();
        var granny = Person(world, Sex.Female, 70, Restless); // idosa: sem a chave do AD-145 não ajuda
        var mother = Person(world, Sex.Female, 30, Prudent, mother: granny.Id);
        var child = Person(world, Sex.Male, 5, Prudent, mother: mother.Id);
        House(world, mother, child);
        var grannyHome = House(world, granny);
        grannyHome.Deposit(Food, 300);
        var sink = new Sink();

        for (int day = 0; day < 10; day++)
        {
            world.CurrentDate = WorldDate.Epoch(Calendar).AddYears(40).AddDays(day);
            new MutualAidSystem().Tick(world, Ctx(world, sink));
        }

        var needy = world.FindHousehold(mother.Household!.Value)!;
        Assert.True(needy.Stock.GetValueOrDefault(Food) > 0);
        Assert.Equal(300, needy.Stock.GetValueOrDefault(Food) + grannyHome.Stock.GetValueOrDefault(Food)); // só mudou de casa
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.AidGiven && e.Payload.EndsWith("|food", StringComparison.Ordinal));
    }

    /// <summary>AD-182 (08c item 149): o adolescente que ficou só e regrediu na doença abaixo do marco de comprar tem moeda e a
    /// banca ao lado; a moeda dele não alimenta, então a avó manda comida. Devolve a comida que chegou em 10 dias.</summary>
    private static long FoodSentToLoneTeenWhoCannotBuy(bool seesWhoCanBuy)
    {
        var world = World(Measured with { Pressure = PopulationPressureRules.Measured with { AidSeesWhoCanBuy = seesWhoCanBuy, PurseToShopper = seesWhoCanBuy } }, // AD-191: o braço de antes também sem a bolsa a quem compra
            ontogeny: LivingWorld.Domain.Ontogeny.OntogenyDefaults.Human);
        var shop = new Workplace(world.NextWorkplaceIdAndAdvance(), new LocationType(1), Home, 5, employees: [],
            stock: new Dictionary<ResourceType, long> { [Food] = 500 }, treasury: Money.Zero,
            prices: new Dictionary<ResourceType, long> { [Food] = 1 });
        world.AddWorkplace(shop);
        var granny = Person(world, Sex.Female, 70, Restless);
        var mother = Person(world, Sex.Female, 45, Restless, mother: granny.Id);
        var teen = Person(world, Sex.Male, 15, Prudent, wallet: 1000, mother: mother.Id);
        teen.SetDevelopment(LivingWorld.Domain.Ontogeny.DevelopmentState.Newborn with
        {
            GrossMotor = 1,
            FineMotor = 1,
            Language = 1,
            SelfCare = 1,
            SocialCognition = 1,
            Abstraction = 0.6,
        });
        var lone = House(world, teen);
        var grannyHome = House(world, granny, mother);
        grannyHome.Deposit(Food, 300);
        var sink = new Sink();
        for (int day = 0; day < 10; day++)
        {
            world.CurrentDate = WorldDate.Epoch(Calendar).AddYears(40).AddDays(day);
            new MutualAidSystem().Tick(world, Ctx(world, sink));
        }
        return lone.Stock.GetValueOrDefault(Food);
    }

    [Fact]
    public void A_lone_teen_who_cannot_buy_gets_food_from_kin_despite_his_coins()
    {
        Assert.True(FoodSentToLoneTeenWhoCannotBuy(seesWhoCanBuy: true) > 0);
    }

    [Fact]
    public void Before_ad182_the_coins_of_a_teen_who_cannot_buy_kept_kin_food_away()
    {
        Assert.Equal(0, FoodSentToLoneTeenWhoCannotBuy(seesWhoCanBuy: false));
    }

    /// <summary>AD-191 (seed 22, pessoa 47): o neto de 15 anos chefia a casa, ganha e não tem o marco de comprar; o avô sabe comprar e
    /// não tem moeda. Com a regra, a moeda do neto vai ao avô (a bolsa da casa a quem compra); antes ia ao chefe (o próprio neto) e a
    /// ajuda via "moeda na casa": o avô morria de fome com a banca ao lado. Devolve a carteira do avô depois de um dia.</summary>
    private static long GrandpaPurseAfterADay(bool purseToShopper)
    {
        var world = World(Measured with { Pressure = PopulationPressureRules.Measured with { PurseToShopper = purseToShopper } },
            ontogeny: LivingWorld.Domain.Ontogeny.OntogenyDefaults.Human);
        world.AddWorkplace(new Workplace(world.NextWorkplaceIdAndAdvance(), new LocationType(1), Home, 5, employees: [],
            stock: new Dictionary<ResourceType, long> { [Food] = 500 }, treasury: Money.Zero,
            prices: new Dictionary<ResourceType, long> { [Food] = 1 }));
        var teen = Person(world, Sex.Male, 15, Prudent, wallet: 300);
        teen.SetDevelopment(LivingWorld.Domain.Ontogeny.DevelopmentState.Newborn with
        {
            GrossMotor = 1,
            FineMotor = 1,
            Language = 1,
            SelfCare = 1,
            SocialCognition = 1,
            Abstraction = 0.6,
        });
        var grandpa = Person(world, Sex.Male, 74, Prudent);
        House(world, teen, grandpa); // o neto é o chefe
        new MutualAidSystem().Tick(world, Ctx(world, new Sink()));
        Assert.Equal(300, teen.Wallet.Amount + grandpa.Wallet.Amount); // a moeda só muda de mão
        return grandpa.Wallet.Amount;
    }

    [Fact]
    public void The_coins_of_a_teen_who_cannot_buy_go_to_the_grandfather_who_shops()
    {
        Assert.True(GrandpaPurseAfterADay(purseToShopper: true) > 0);
        Assert.Equal(0, GrandpaPurseAfterADay(purseToShopper: false));
    }

    [Fact]
    public void Alms_are_rationed_over_the_days_left_until_the_treasury_refills()
    {
        var world = World();
        var city = new City(world.NextCityId(), Home, 0, foundedFromCityId: null, AggregatePopulationPool.Empty);
        city.CreditTreasury(new Money(300));
        world.AddCity(city);
        for (int i = 0; i < 10; i++)
        {
            var adult = Person(world, Sex.Female, 30, Prudent);
            adult.JoinCity(city.Id);
            var house = new Household(world.NextHouseholdIdAndAdvance(), Home, adult.Id, [adult.Id], city: city.Id);
            world.AddHousehold(house);
            adult.JoinHousehold(house.Id);
        }

        world.CurrentDate = WorldDate.Epoch(Calendar).AddYears(40); // dia 0: faltam 30 dias para o tesouro encher de novo
        new MutualAidSystem().Tick(world, Ctx(world, new Sink()));

        Assert.True(300 - city.Treasury.Amount <= 10, $"deu {300 - city.Treasury.Amount} no primeiro dia");
        Assert.True(city.Treasury.Amount < 300);
    }

    private static (WorldState World, Npc Youth, Npc Mother, Workplace Farm) EmigrationScene(int openSlots, FamilyRules? family = null, WorldState? world = null, ulong seed = 3)
    {
        world ??= World(family, seed: seed);
        var mother = Person(world, Sex.Female, 45, Prudent, wallet: 100);
        var youth = Person(world, Sex.Male, 20, Restless, wallet: 37, mother: mother.Id);
        House(world, mother, youth);
        var farm = new Workplace(
            world.NextWorkplaceIdAndAdvance(), new LocationType(1), Home, 1 + openSlots, employees: [mother.Id],
            stock: new Dictionary<ResourceType, long>(), treasury: new Money(1000), prices: new Dictionary<ResourceType, long>());
        world.AddWorkplace(farm);
        mother.Hire(farm.Id);
        return (world, youth, mother, farm);
    }

    private static List<WorldEvent> RunMonths(WorldState world, int months)
    {
        var sink = new Sink();
        var system = new EmigrationSystem();
        for (int m = 0; m < months; m++)
        {
            world.CurrentDate = WorldDate.Epoch(Calendar).AddYears(40).AddHours(m * Calendar.HoursPerMonth);
            system.Tick(world, Ctx(world, sink));
        }
        return sink.Events;
    }

    [Fact]
    public void A_young_single_adult_without_work_or_any_vacancy_leaves_the_world_and_leaves_the_savings_at_home()
    {
        var (world, youth, mother, _) = EmigrationScene(openSlots: 0);
        long money = youth.Wallet.Amount + mother.Wallet.Amount;

        var events = RunMonths(world, 120);

        var gone = Assert.Single(events, e => e.Kind == WorldEventKind.Emigrated);
        Assert.Equal($"{youth.Id.Value}|fora|{youth.City.Value}", gone.Payload);
        Assert.True(youth.Emigrated);
        Assert.False(youth.IsAlive);
        Assert.DoesNotContain(youth.Id, world.FindHousehold(mother.Household!.Value)!.Members);
        Assert.Equal(money, mother.Wallet.Amount);
        Assert.DoesNotContain(youth, world.AliveNpcIndex.Alive);
    }

    [Fact]
    public void With_a_paid_vacancy_in_town_nobody_leaves()
    {
        var (world, youth, _, _) = EmigrationScene(openSlots: 1);

        Assert.DoesNotContain(RunMonths(world, 120), e => e.Kind == WorldEventKind.Emigrated);
        Assert.True(youth.IsAlive);
    }

    /// <summary>#96: quem vive da obra não tem lugar de trabalho na tabela, mas tem do que viver; e procura vaga pelo ofício que tinha antes.</summary>
    [Theory]
    [InlineData(0, true, false)] // sem vaga, vive da obra: fica
    [InlineData(0, false, true)] // sem vaga e sem obra: parte
    [InlineData(1, false, false)] // sem obra, mas há vaga no ofício de antes: fica
    public void A_builder_stays_while_the_site_feeds_him_or_his_old_trade_would_hire_him(int openSlots, bool works, bool leaves)
    {
        var (world, youth, _, _) = EmigrationScene(openSlots);
        var trade = new LivingWorld.Domain.Population.Trades.EmergentTrade { ProfessionId = 1_000_001, SkillId = 1_000_002, Activity = LivingWorld.Domain.Population.Trades.TradeActivity.SiteWork };
        var book = new LivingWorld.Domain.Population.Trades.TradeBook { Trades = [trade] };
        world.RestoreTrades(null, new(), book, null, null);
        youth.ChangeTrade(new ProfessionType(trade.ProfessionId), 0);
        var practice = book.Practice(youth.Id.Value, LivingWorld.Domain.Population.Trades.EmergentTrade.ActivityKey(trade.Activity));
        (practice.Months, practice.Idle) = (60, works ? 0 : 1);

        Assert.Equal(leaves, RunMonths(world, 120).Any(e => e.Kind == WorldEventKind.Emigrated));
    }

    /// <summary>#166: a doença que a cidade viu matar faz partir quem tem vaga na terra; a que não mata ninguém ali, não.</summary>
    [Theory]
    [InlineData(9, true, true)]
    [InlineData(0, true, false)]
    [InlineData(9, false, false)] // matou noutra cidade: aqui ninguém viu
    public void Fear_of_a_deadly_disease_drives_away_the_one_a_vacancy_would_hold(int deathsSeen, bool here, bool leaves)
    {
        var quiet = new DiseaseEvolutionRules { MutationPerCase = 0, SpilloverPerAnimalYear = 0 };
        var world = World(disease: new DiseaseRules(true, [new DiseaseProfile(1, 0, 0, 10, 10)], int.MaxValue, 0) { Evolution = quiet });
        var youth = EmigrationScene(openSlots: 1, world: world).Youth;
        world.AddStrain(new DiseaseStrain(2, new DiseaseProfile(2, 0, 0, 10, 10), DiseaseOrigin.Mutation, 1, 1, 0, default)
        {
            Cases = 10,
            Deaths = deathsSeen,
            Recognized = true,
            Seen = [new(here ? youth.City : new CityId(new Guid(9, 9, 9, new byte[8])), 10, deathsSeen, [])],
        });
        for (int i = 0; i < 2; i++)
        {
            var sick = Person(world, Sex.Female, 50, Prudent);
            world.AddInfection(new Infection(sick.Id, 2, long.MaxValue) { Symptomatic = true, Bedridden = true });
        }

        bool gone = RunMonths(world, 120).Any(e => e.Kind == WorldEventKind.Emigrated && e.Payload.StartsWith($"{youth.Id.Value}|", StringComparison.Ordinal));
        Assert.Equal(leaves, gone);
    }

    /// <summary>AD-149: a vaga que segura é a que o contrataria. Antes qualquer vaga aberta da cidade segurava — a forja de 40
    /// vagas (outro ofício, contrata só pela encomenda) segurava todo lavrador sem trabalho, e a emigração nunca disparava.</summary>
    [Fact]
    public void An_open_slot_in_another_trade_does_not_hold_a_young_farmer_without_work()
    {
        var (world, youth, _, _) = EmigrationScene(openSlots: 0);
        world.AddWorkplace(new Workplace(
            world.NextWorkplaceIdAndAdvance(), new LocationType(2), Home, 40, employees: [],
            stock: new Dictionary<ResourceType, long>(), treasury: new Money(1000), prices: new Dictionary<ResourceType, long>()));

        Assert.Contains(RunMonths(world, 120), e => e.Kind == WorldEventKind.Emigrated && e.Payload.StartsWith($"{youth.Id.Value}|", StringComparison.Ordinal));
    }

    /// <summary>AD-162 (08b item 42c): a ida para outra cidade existia (<c>EmigrationSystem.MoveTo</c>) mas só sair do mundo e ficar
    /// tinham teste.</summary>
    [Fact]
    public void Without_a_vacancy_at_home_a_young_adult_travels_to_the_other_city_where_a_workshop_of_his_trade_would_hire_him()
    {
        var cities = CityRules.Create(
            enabled: true, foodShortageThreshold: 100, housingShortageThreshold: 100, securityShortageThreshold: 100,
            emigrationRatePerDeficitUnit: 0, migrationEmploymentWeight: 1, migrationFoodWeight: 1,
            migrationSecurityWeight: 1, migrationFamilyTiesWeight: 1, foundingConcentrationThreshold: 1,
            foundingResourceThreshold: 1, foundingRouteThreshold: 1, foundingDefensibilityThreshold: 1,
            foundingLeadershipThreshold: 1, organizationTicks: 10, materializationIdleTicksBeforeEligible: 5).Value!;
        var world = World(cities: cities);
        var home = new City(world.NextCityId(), Home, 0, foundedFromCityId: null, AggregatePopulationPool.Empty);
        var other = new City(world.NextCityId(), new CellCoord(8, 8), 0, foundedFromCityId: null, AggregatePopulationPool.Empty);
        world.AddCity(home);
        world.AddCity(other);
        var mother = Person(world, Sex.Female, 45, Prudent, wallet: 100);
        var youth = Person(world, Sex.Male, 20, Restless, wallet: 37, mother: mother.Id);
        mother.JoinCity(home.Id);
        youth.JoinCity(home.Id);
        var house = House(world, mother, youth);
        house.JoinCity(home.Id);
        var full = new Workplace(world.NextWorkplaceIdAndAdvance(), new LocationType(1), Home, 1, employees: [mother.Id],
            stock: new Dictionary<ResourceType, long>(), treasury: new Money(1000), prices: new Dictionary<ResourceType, long>(), city: home.Id);
        world.AddWorkplace(full);
        mother.Hire(full.Id);
        world.AddWorkplace(new Workplace(world.NextWorkplaceIdAndAdvance(), new LocationType(1), new CellCoord(8, 8), 3, employees: [],
            stock: new Dictionary<ResourceType, long>(), treasury: new Money(1000), prices: new Dictionary<ResourceType, long>(), city: other.Id));

        // só o sistema da emigração roda aqui: a chegada (RelocationArrivalSystem) não conclui a viagem, então vale a primeira partida
        var gone = RunMonths(world, 120).First(e => e.Kind == WorldEventKind.Emigrated);

        var newHome = world.FindHousehold(youth.Household!.Value)!;
        Assert.Equal($"{youth.Id.Value}|{other.Id.Value}|{home.Id.Value}", gone.Payload);
        Assert.True(youth.IsAlive && !youth.Emigrated);
        Assert.Equal((other.Id, 1, 37L), (newHome.PendingRelocationCity!.Value, newHome.Members.Count, youth.Wallet.Amount));
        Assert.DoesNotContain(youth.Id, house.Members);
    }

    [Fact]
    public void A_married_adult_does_not_leave_alone()
    {
        var (world, youth, _, _) = EmigrationScene(openSlots: 0);
        var wife = Person(world, Sex.Female, 20, Prudent);
        youth.Marry(wife.Id);
        wife.Marry(youth.Id);

        Assert.DoesNotContain(RunMonths(world, 120), e => e.Kind == WorldEventKind.Emigrated);
    }

    [Fact]
    public void Turning_emigration_off_changes_the_world()
    {
        var (on, _, _, _) = EmigrationScene(openSlots: 0);
        RunMonths(on, 120);
        var (off, _, _, _) = EmigrationScene(
            openSlots: 0, Measured with { Pressure = PopulationPressureRules.Measured with { Emigration = EmigrationRules.Disabled } });
        RunMonths(off, 120);

        Assert.NotEqual(WorldSnapshot.CanonicalHash(on), WorldSnapshot.CanonicalHash(off));
    }

    /// <summary>#923: a mesma pessoa, nas mesmas condições: sem jogador ela vai embora; conduzida, em nenhuma semente, porque ir embora é de quem conduz.</summary>
    [Fact]
    public void Who_is_conducted_by_a_player_never_emigrates_on_their_own()
    {
        int Leaves(bool conducted) => Enumerable.Range(1, 10).Count(seed =>
        {
            var (world, youth, _, _) = EmigrationScene(openSlots: 0, seed: (ulong)seed);
            if (conducted) Assert.True(youth.Incarnate("alan").IsSuccess);
            return RunMonths(world, 120).Any(e => e.Kind == WorldEventKind.Emigrated && e.Payload.StartsWith($"{youth.Id.Value}|", StringComparison.Ordinal));
        });

        Assert.Equal(0, Leaves(conducted: true));
        Assert.True(Leaves(conducted: false) >= 5);
    }

    /// <summary>#923: solto depois de cinco anos, o corpo volta ao sorteio do mês sem dívida: ninguém parte por atraso no dia da volta, e a vida segue como a dos outros.</summary>
    [Fact]
    public void Letting_go_after_years_does_not_make_the_postponed_departure_fire_at_once()
    {
        const int conductedMonths = 60;
        var left = new List<int>();
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var (world, youth, _, _) = EmigrationScene(openSlots: 0, seed: seed);
            Assert.True(youth.Incarnate("alan").IsSuccess);
            for (int m = 0; m < 2 * conductedMonths && youth.IsAlive; m++)
            {
                if (m == conductedMonths) youth.ReleaseController();
                world.CurrentDate = WorldDate.Epoch(Calendar).AddYears(40).AddHours(m * Calendar.HoursPerMonth);
                new EmigrationSystem().Tick(world, Ctx(world, new Sink()));
                if (!youth.IsAlive) left.Add(m);
            }
        }

        Assert.NotEmpty(left);
        Assert.All(left, m => Assert.True(m >= conductedMonths));
        Assert.InRange(left.Count(m => m == conductedMonths), 0, 4); // a chance de um mês qualquer, não a dos cinco anos acumulados
    }
}
