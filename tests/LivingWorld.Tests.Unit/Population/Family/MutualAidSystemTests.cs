using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Population.Family;

/// <summary>Ajuda mútua: a casa sem comida e sem dinheiro é socorrida por parente ou gente de afeto, na medida do
/// altruísmo, da proximidade e do que sobra da reserva de quem ajuda. O dinheiro só muda de carteira.</summary>
public class MutualAidSystemTests
{
    private static readonly WorldCalendar Calendar = new(24, 30, 12);
    private static readonly CellCoord Home = new(1, 1);

    private static readonly EconomyRules Rules = EconomyRules.Create(
        enabled: true, foodResourceId: 1, waterResourceId: 2,
        capacityByResourceLocation: new Dictionary<(int, int), long>(),
        spoilagePerDayByResource: new Dictionary<int, double>(),
        wageByProfession: new Dictionary<int, long>(),
        priceFloor: new Dictionary<int, long> { [1] = 1, [2] = 1 },
        priceCeiling: new Dictionary<int, long> { [1] = 5, [2] = 5 },
        priceSensitivity: 0,
        demandBaselinePerNpc: new Dictionary<int, double>()).Value!;

    private static Personality WithAltruism(int altruism) =>
        Personality.Create(50, 50, 50, 50, 50, 50, 50, altruism, 50, 50).Value!;

    private sealed class Scene
    {
        public required WorldState World { get; init; }
        public required Npc Helper { get; init; }
        public required Npc Recipient { get; init; }
        public required Household NeedyHouse { get; init; }
    }

    /// <summary>Casa necessitada: mãe adulta (recipient) e filho, sem comida e sem dinheiro. Ajudante: a avó,
    /// adulta, com casa própria e <paramref name="helperWallet"/> na carteira.</summary>
    private static Scene Build(int helperAltruism, long helperWallet, bool helperIsKin = true, double? affection = null,
        long foodForSale = 1000, int? neighbourHouses = null, ulong seed = 7, int? aidReach = null, bool rationedAlms = true)
    {
        var world = new WorldState(
            Calendar, seed, ScenarioRunner.DefaultMap(1), ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, economyRules: Rules,
            familyRules: aidReach is not null || !rationedAlms ? ScenarioRunner.DefaultFamilyRules with { Pressure = ScenarioRunner.DefaultFamilyRules.Pressure! with { AidMarketReachHours = aidReach ?? 4, RationedAlms = rationedAlms } } : neighbourHouses is { } nh ? ScenarioRunner.DefaultFamilyRules with { Pressure = ScenarioRunner.DefaultFamilyRules.Pressure! with { NeighbourAidHouses = nh } } : ScenarioRunner.DefaultFamilyRules,
            economyCatalog: new EconomyCatalog(new Dictionary<int, ProductionRecipe>(), [1], new Dictionary<int, int>()));
        // AD-166: o mercado da vila, ao lado da casa; a moeda só conta para a ajuda se ele tem comida à venda
        world.AddWorkplace(new Workplace(
            world.NextWorkplaceIdAndAdvance(), new LocationType(1), Home, 5, employees: [],
            stock: new Dictionary<ResourceType, long> { [new ResourceType(1)] = foodForSale, [new ResourceType(2)] = 1000 },
            treasury: Money.Zero, prices: new Dictionary<ResourceType, long> { [new ResourceType(1)] = 1, [new ResourceType(2)] = 1 }));

        Npc Make(string name, int ageYears, Personality personality, NpcId? mother = null, long wallet = 0)
        {
            var npc = new Npc(
                world.NextNpcIdAndAdvance(), name, Sex.Female, WorldDate.Epoch(Calendar).AddYears(-ageYears), new CultureId(1),
                Home, motherId: mother, fatherId: null, household: null, health: 100,
                personality: personality, profession: new ProfessionType(1), currentLocation: Home,
                wallet: new Money(wallet));
            world.AddNpc(npc);
            return npc;
        }

        var helper = Make("avó", 60, WithAltruism(helperAltruism), wallet: helperWallet);
        var mother = Make("mãe", 30, WithAltruism(50), mother: helperIsKin ? helper.Id : null);
        var child = Make("filho", 5, WithAltruism(50), mother: mother.Id);

        var needy = new Household(new HouseholdId(1), Home, mother.Id, [mother.Id, child.Id]);
        mother.JoinHousehold(needy.Id);
        child.JoinHousehold(needy.Id);
        world.AddHousehold(needy);
        var own = new Household(new HouseholdId(2), Home, helper.Id, [helper.Id]);
        helper.JoinHousehold(own.Id);
        world.AddHousehold(own);

        if (affection is { } value)
        {
            world.GetOrCreateRelationship(new RelationshipKey(helper.Id, mother.Id), 0)
                .CopyAxesFrom(Relationship.FromAxes(0, value, 0, 0, 0));
            world.GetOrCreateRelationship(new RelationshipKey(mother.Id, helper.Id), 0)
                .CopyAxesFrom(Relationship.FromAxes(0, value, 0, 0, 0));
        }

        return new Scene { World = world, Helper = helper, Recipient = mother, NeedyHouse = needy };
    }

    private static List<WorldEvent> RunDays(Scene scene, int days)
    {
        var sink = new RecordingSink();
        var system = new MutualAidSystem();
        for (int day = 0; day < days; day++)
        {
            scene.World.CurrentDate = WorldDate.Epoch(Calendar).AddDays(day);
            system.Tick(scene.World, new TickContext(scene.World, scene.World.Rng, scene.World.Scheduler, sink));
        }
        return sink.Events;
    }

    /// <summary>#1226: quem não confia no povo da vizinha a socorre menos vezes que quem confia, com a mesma carteira e o mesmo afeto.</summary>
    [Fact]
    public void Who_distrusts_the_neighbours_people_helps_her_less_often()
    {
        int Helped(ulong seed, int opinion)
        {
            var scene = Build(helperAltruism: 30, helperWallet: 1_000_000, helperIsKin: false, affection: 50, seed: seed);
            scene.Recipient.AdoptCulture(new CultureId(2));
            scene.World.UseCultures(new LivingWorld.Domain.Cultures.CultureRules { Effects = [], Opinions = new() });
            scene.World.Cultures!.Opinions = [new(scene.Helper.Id.Value, 2, opinion)];
            int helped = 0;
            for (int day = 0; day < 90; day++)
            {
                var sink = new RecordingSink();
                scene.World.CurrentDate = WorldDate.Epoch(Calendar).AddDays(day);
                new MutualAidSystem().Tick(scene.World, new TickContext(scene.World, scene.World.Rng, scene.World.Scheduler, sink));
                helped += sink.Events.Count(e => e.Kind == WorldEventKind.AidGiven);
                scene.Recipient.TryDebitWallet(scene.Recipient.Wallet);
            }
            return helped;
        }

        var pairs = Enumerable.Range(1, 20).Select(s => (Distrust: Helped((ulong)s, -800), Neutral: Helped((ulong)s, 0), Trust: Helped((ulong)s, 800))).ToList();

        Assert.True(pairs.Count(p => p.Distrust < p.Neutral) >= 18, string.Join(" ", pairs));
    }

    [Fact]
    public void A_generous_relative_with_surplus_gives_money_to_the_needy_household_and_nothing_is_created()
    {
        var scene = Build(helperAltruism: 100, helperWallet: 1000);
        long before = scene.Helper.Wallet.Amount + scene.Recipient.Wallet.Amount;

        var events = RunDays(scene, days: 30);

        Assert.Contains(events, e => e.Kind == WorldEventKind.AidGiven);
        Assert.True(scene.Recipient.Wallet.Amount > 0);
        Assert.True(scene.Helper.Wallet.Amount < 1000);
        Assert.Equal(before, scene.Helper.Wallet.Amount + scene.Recipient.Wallet.Amount);   // só mudou de carteira
        Assert.All(events.Where(e => e.Kind == WorldEventKind.AidGiven),
            e => Assert.Equal(MutualAidSystem.SystemName, e.SourceSystem));
    }

    [Fact]
    public void Being_helped_raises_the_recipients_trust_respect_and_debt_toward_the_helper_only()
    {
        var scene = Build(helperAltruism: 100, helperWallet: 1000);

        RunDays(scene, days: 3);

        var toHelper = scene.World.Relationships[new RelationshipKey(scene.Recipient.Id, scene.Helper.Id)];
        Assert.True(toHelper.Debt > 0);
        Assert.True(toHelper.Trust > 0);
        Assert.True(toHelper.Respect > 0);
        Assert.False(scene.World.Relationships.ContainsKey(new RelationshipKey(scene.Helper.Id, scene.Recipient.Id)));
    }

    [Fact]
    public void A_selfish_relative_never_helps_however_rich()
    {
        var scene = Build(helperAltruism: 0, helperWallet: 100_000);

        var events = RunDays(scene, days: 60);

        Assert.DoesNotContain(events, e => e.Kind == WorldEventKind.AidGiven);
        Assert.Equal(0, scene.Recipient.Wallet.Amount);
    }

    [Fact]
    public void Someone_who_cannot_spare_beyond_their_own_reserve_gives_nothing()
    {
        // Reserva = 14 dias × 1 pessoa × (comida + água) = 28; abaixo disso não há o que dar.
        var scene = Build(helperAltruism: 100, helperWallet: 20);

        var events = RunDays(scene, days: 60);

        Assert.DoesNotContain(events, e => e.Kind == WorldEventKind.AidGiven);
        Assert.Equal(20, scene.Helper.Wallet.Amount);
    }

    [Fact]
    public void A_household_that_has_money_or_food_is_not_helped()
    {
        var scene = Build(helperAltruism: 100, helperWallet: 5000);
        scene.Recipient.CreditWallet(new Money(20));   // 4 dias de compra = 16: a casa se vira, mesmo faltando para uma semana (28)

        Assert.DoesNotContain(RunDays(scene, days: 30), e => e.Kind == WorldEventKind.AidGiven);

        var fed = Build(helperAltruism: 100, helperWallet: 5000);
        fed.NeedyHouse.Deposit(new ResourceType(1), 100);
        fed.NeedyHouse.Deposit(new ResourceType(2), 100);
        Assert.DoesNotContain(RunDays(fed, days: 30), e => e.Kind == WorldEventKind.AidGiven);
    }

    [Fact]
    public void A_non_relative_helps_only_with_enough_affection()
    {
        var distant = Build(helperAltruism: 100, helperWallet: 5000, helperIsKin: false, affection: 20);
        Assert.DoesNotContain(RunDays(distant, days: 60), e => e.Kind == WorldEventKind.AidGiven);

        var friend = Build(helperAltruism: 100, helperWallet: 5000, helperIsKin: false, affection: 90);
        Assert.Contains(RunDays(friend, days: 60), e => e.Kind == WorldEventKind.AidGiven);
    }

    /// <summary>AD-166 (08c item 148): na quebra a banca não tem comida; a moeda da casa não compra nada e não a tira da ajuda. Quem
    /// socorre manda comida da despensa acima da reserva dela (2 dias por morador), e a comida só muda de casa.</summary>
    [Fact]
    public void With_no_food_for_sale_a_household_with_money_is_helped_with_food_from_the_helpers_pantry()
    {
        var food = new ResourceType(1);
        var famine = Build(helperAltruism: 100, helperWallet: 5000, foodForSale: 0);
        famine.Recipient.CreditWallet(new Money(500));   // muito acima dos 4 dias de compra: com comida à venda, nada de ajuda
        var helperHome = famine.World.FindHousehold(famine.Helper.Household!.Value)!;
        helperHome.Deposit(food, 20);
        long before = helperHome.Stock.GetValueOrDefault(food) + famine.NeedyHouse.Stock.GetValueOrDefault(food);

        var events = RunDays(famine, days: 5);

        Assert.Contains(events, e => e.Kind == WorldEventKind.AidGiven && e.Payload.EndsWith("|food", StringComparison.Ordinal));
        Assert.True(famine.NeedyHouse.Stock.GetValueOrDefault(food) > 0);
        Assert.True(helperHome.Stock.GetValueOrDefault(food) >= 2, "quem socorre guarda a própria reserva");
        Assert.Equal(before, helperHome.Stock.GetValueOrDefault(food) + famine.NeedyHouse.Stock.GetValueOrDefault(food));
        Assert.Equal(5000, famine.Helper.Wallet.Amount);   // sem comida à venda, moeda dada não compra nada

        var market = Build(helperAltruism: 100, helperWallet: 5000);
        market.Recipient.CreditWallet(new Money(500));
        market.World.FindHousehold(market.Helper.Household!.Value)!.Deposit(food, 20);
        Assert.DoesNotContain(RunDays(market, days: 5), e => e.Kind == WorldEventKind.AidGiven);
    }

    /// <summary>AD-166: a amiga de afeto (não parente) também manda comida da despensa, não só a família de origem.</summary>
    [Fact]
    public void A_friend_with_food_beyond_her_reserve_sends_food_too()
    {
        var food = new ResourceType(1);
        var scene = Build(helperAltruism: 100, helperWallet: 0, helperIsKin: false, affection: 90, foodForSale: 0);
        scene.World.FindHousehold(scene.Helper.Household!.Value)!.Deposit(food, 20);

        Assert.Contains(RunDays(scene, days: 10), e => e.Kind == WorldEventKind.AidGiven && e.Payload.EndsWith("|food", StringComparison.Ordinal));
    }

    /// <summary>AD-190 (teste da AD-191): sem parente nem afeto, a casa vizinha com comida acima da reserva decide pelo altruísmo
    /// mandar comida (<c>|food|vizinho</c>); sem a regra (0 casas), ninguém de fora manda nada. Só muda de casa.</summary>
    [Fact]
    public void A_neighbour_without_ties_sends_food_beyond_her_reserve_and_without_the_rule_nobody_does()
    {
        var food = new ResourceType(1);
        var scene = Build(helperAltruism: 100, helperWallet: 0, helperIsKin: false, foodForSale: 0, neighbourHouses: 6);
        var helperHome = scene.World.FindHousehold(scene.Helper.Household!.Value)!;
        helperHome.Deposit(food, 20);
        long before = helperHome.Stock.GetValueOrDefault(food) + scene.NeedyHouse.Stock.GetValueOrDefault(food);
        var events = RunDays(scene, days: 10);
        Assert.Contains(events, e => e.Kind == WorldEventKind.AidGiven && e.Payload.Contains("|food|vizinho", StringComparison.Ordinal));
        Assert.Equal(before, helperHome.Stock.GetValueOrDefault(food) + scene.NeedyHouse.Stock.GetValueOrDefault(food));

        var off = Build(helperAltruism: 100, helperWallet: 0, helperIsKin: false, foodForSale: 0, neighbourHouses: 0);
        off.World.FindHousehold(off.Helper.Household!.Value)!.Deposit(food, 20);
        Assert.DoesNotContain(RunDays(off, days: 10), e => e.Kind == WorldEventKind.AidGiven);
    }

    private const long DayOfFood = 4; // mãe e filho, comida e água

    /// <summary>#1426: a esmola de um dia. A casa fica num povoado com <paramref name="ownPurse"/> no cofre; cada cidade vizinha, a 2, 4, 6... células, tem mercado e o cofre de <paramref name="towns"/>.
    /// <paramref name="reach"/> = horas de caminho até onde se vai às compras; <paramref name="poorNear"/> = a cidade mais próxima tem uma casa pobre igual. Devolve quanto cada cofre deu e quanto a casa recebeu.</summary>
    private static (long Own, long[] Towns, long Got, long PoorNear) Alms(long ownPurse, long[] towns, int? reach = null, bool rationed = true, bool poorNear = false)
    {
        var scene = Build(helperAltruism: 0, helperWallet: 1000, aidReach: reach, rationedAlms: rationed); // a avó tem o que comer e não ajuda: só a esmola chega
        var world = scene.World;
        City Found(int x, long purse)
        {
            var city = new City(world.NextCityId(), new CellCoord(Home.X + x, Home.Y), 0, null, AggregatePopulationPool.Empty);
            world.AddCity(city);
            city.CreditTreasury(new Money(purse));
            return city;
        }

        var hamlet = Found(0, ownPurse);
        foreach (var npc in world.Npcs) npc.JoinCity(hamlet.Id);
        foreach (var house in world.Households) house.JoinCity(hamlet.Id);
        var cities = towns.Select((purse, i) => Found(2 * (i + 1), purse)).ToList();
        foreach (var town in cities)
            world.AddWorkplace(new Workplace(world.NextWorkplaceIdAndAdvance(), new LocationType(1), town.Location, 5, employees: [],
                stock: new Dictionary<ResourceType, long> { [new ResourceType(1)] = 1000 }, treasury: Money.Zero,
                prices: new Dictionary<ResourceType, long> { [new ResourceType(1)] = 1 }, city: town.Id));
        Npc? poor = null;
        if (poorNear)
        {
            poor = new Npc(world.NextNpcIdAndAdvance(), "pobre", Sex.Female, WorldDate.Epoch(Calendar).AddYears(-30), new CultureId(1), cities[0].Location, motherId: null, fatherId: null, household: null, health: 100,
                personality: WithAltruism(0), profession: new ProfessionType(1), currentLocation: cities[0].Location, wallet: Money.Zero);
            world.AddNpc(poor);
            poor.JoinCity(cities[0].Id);
            var home = new Household(new HouseholdId(3), cities[0].Location, poor.Id, [poor.Id]);
            poor.JoinHousehold(home.Id);
            home.JoinCity(cities[0].Id);
            world.AddHousehold(home);
        }

        long Coins() => world.Npcs.Sum(n => n.Wallet.Amount) + world.Cities.Sum(c => c.Treasury.Amount);
        long before = Coins();
        RunDays(scene, days: 1);
        Assert.Equal(before, Coins()); // só mudou de mão
        return (ownPurse - hamlet.Treasury.Amount, cities.Select((c, i) => towns[i] - c.Treasury.Amount).ToArray(), scene.Recipient.Wallet.Amount, poor?.Wallet.Amount ?? 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_hamlet_with_a_few_coins_gives_what_it_can_and_the_town_next_to_it_completes_the_day(bool rationed)
    {
        var rich = Alms(1_000_000, [1_000_000], rationed: rationed);
        Assert.True(rich.Own == 7 * DayOfFood && rich.Towns is [0], $"{rich}"); // quem pode dar sozinho não chama a vizinha

        var poor = Alms(rationed ? 20 : 1, [1_000_000], rationed: rationed);
        Assert.Equal((1, DayOfFood - 1, DayOfFood), (poor.Own, poor.Towns[0], poor.Got));
    }

    /// <summary>O povoado que deu quase um dia e o que deu um dia exato deixam a casa no mesmo lugar.</summary>
    [Fact]
    public void Who_got_almost_a_day_and_who_got_a_whole_day_end_up_with_the_same()
    {
        var almost = Alms(3, [1_000_000], rationed: false);
        var whole = Alms(DayOfFood, [1_000_000], rationed: false);

        Assert.Equal((3, 1, DayOfFood), (almost.Own, almost.Towns[0], almost.Got));
        Assert.Equal((DayOfFood, 0, DayOfFood), (whole.Own, whole.Towns[0], whole.Got));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_town_almost_out_of_coins_does_not_stand_before_the_rich_one_beyond_it(bool rationed)
    {
        var aid = Alms(0, [2, 1_000_000], rationed: rationed);
        Assert.Equal((0, 0, DayOfFood), (aid.Own, aid.Towns[0], aid.Towns[1]));

        var nobody = Alms(0, rationed ? [20, 60] : [1, 3], rationed: rationed); // nenhuma cobre o dia: a de maior cota dá o que tem
        Assert.True(nobody.Towns[0] == 0 && nobody.Towns[1] > 0 && nobody.Got == nobody.Towns[1] && nobody.Got < DayOfFood, $"{nobody}");
    }

    /// <summary>A cota do dia da vizinha é uma só: os pobres dela primeiro, e a casa de fora com o que sobrar.</summary>
    [Fact]
    public void The_neighbour_gives_its_own_poor_first_and_never_two_quotas_in_a_day()
    {
        var aid = Alms(0, [60], poorNear: true); // cota de 2 a 3 moedas, menos que a semana do pobre dela

        Assert.True(aid.PoorNear is > 0 and <= 3, $"{aid}");
        Assert.Equal((0, aid.PoorNear), (aid.Got, aid.Towns[0]));
    }

    /// <summary>Sem vizinha ao alcance ou com ela sem caixa, a casa fica com a migalha. O alcance vale também para o povoado sem moeda nenhuma.</summary>
    [Theory]
    [InlineData(20, 0, null, 1)]
    [InlineData(20, 1_000_000, 0, 1)]
    [InlineData(0, 1_000_000, 0, 0)]
    [InlineData(0, 1_000_000, null, DayOfFood)]
    public void Without_a_town_in_reach_or_with_its_purse_empty_the_house_goes_hungry_with_the_crumbs(long own, long town, int? reach, long got) =>
        Assert.Equal(got, Alms(own, [town], reach).Got);

    private sealed class RecordingSink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }
}
