using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Credit;
using static LivingWorld.Tests.Unit.Crime.CrimeTestWorld;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#677: os bens de quem a justiça tira do mundo. Antes, quem não tinha casa nem herdeiro saía com a carteira inteira (perto
/// de metade da moeda da Cidade do menu, semente 7) e continuava dono da oficina, que ficava sem quem cobrisse a folha.</summary>
public class BanishmentEstateTests
{
    private const long Fortune = 5000;

    private static (WorldState World, City City) WithCity(long? bundle = null)
    {
        var world = New(crime: CrimeRules.Default with { Justice = new JusticeRules { BanishBundleCoin = bundle } });
        var city = new City(world.NextCityId(), Here, 0, null, AggregatePopulationPool.Empty);
        world.AddCity(city);
        return (world, city);
    }

    private static Npc Resident(WorldState world, City city, Personality personality, long wallet = 0, NpcId? father = null, int age = 30,
        Sex sex = Sex.Male, int profession = 1)
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), "Rui", sex, WorldDate.Epoch(Calendar).AddYears(-age), new CultureId(1), Here, null, father,
            household: null, health: 100, personality: personality, profession: new ProfessionType(profession), currentLocation: Here, city: city.Id);
        if (wallet > 0) npc.CreditWallet(new Money(wallet));
        world.AddNpc(npc);
        return npc;
    }

    private static Sink Banish(WorldState world, Npc npc)
    {
        var sink = new Sink();
        Justice.Banish(world, Ctx(world, sink), npc, new CrimeCase { Id = 7, Kind = CrimeKind.Homicide }, "sentenca");
        return sink;
    }

    [Fact]
    public void Banishing_someone_with_no_home_nor_heir_leaves_the_coin_in_the_city_treasury_but_the_bundle()
    {
        var (world, city) = WithCity();
        var killer = Resident(world, city, Criminal, Fortune);
        long coin = Coin(world), bundle = world.TheftRules.MaxCoinTaken;

        var sink = Banish(world, killer);

        Assert.False(killer.IsAlive);
        Assert.Equal((Fortune - bundle, bundle), (city.Treasury.Amount, killer.Wallet.Amount)); // antes: (0, 5000)
        Assert.Equal(coin, Coin(world));
        var evt = Assert.Single(sink.Of(WorldEventKind.Banished));
        Assert.Equal($"Rui foi banido da vila por homicidio; {Fortune - bundle} moedas confiscadas para o caixa da cidade",
            CrimeEventNarrator.Describe(world, evt));
    }

    [Theory]
    [InlineData(0, 100, 100)]
    [InlineData(100, 100, 0)]
    [InlineData(500, 100, 0)]
    public void The_bundle_is_a_scenario_rule_and_never_more_than_the_purse(long bundle, long wallet, long seized)
    {
        var (world, city) = WithCity(bundle);
        var thief = Resident(world, city, Criminal, wallet);

        Banish(world, thief);

        Assert.Equal((seized, wallet - seized), (city.Treasury.Amount, thief.Wallet.Amount));
    }

    [Fact]
    public void With_family_the_coin_stays_with_the_family_and_nothing_is_seized()
    {
        var (world, city) = WithCity();
        var father = Resident(world, city, Criminal, Fortune, age: 50);
        var son = Resident(world, city, Average, father: father.Id, age: 20);

        var sink = Banish(world, father);

        Assert.Equal((Fortune, 0L), (son.Wallet.Amount, city.Treasury.Amount));
        Assert.EndsWith("|sentenca", Assert.Single(sink.Of(WorldEventKind.Banished)).Payload);
    }

    [Fact]
    public void The_same_rule_binds_the_players_character()
    {
        var (world, city) = WithCity();
        var character = Resident(world, city, Average, Fortune);
        character.MarkPlayerCharacter("p1");

        Banish(world, character);

        Assert.Equal(Fortune - world.TheftRules.MaxCoinTaken, city.Treasury.Amount);
    }

    [Fact]
    public void The_workshop_of_the_banished_goes_to_the_son_or_to_the_best_journeyman_or_to_the_city()
    {
        var (world, city) = WithCity();
        LivingWorld.Domain.Economy.Workplace Forge(Npc owner)
        {
            var shop = Shop(world, 2, new CellCoord(4, 4), treasury: 300);
            shop.AssignOwner(owner.Id);
            return shop;
        }
        var father = Resident(world, city, Criminal, age: 50);
        var son = Resident(world, city, Average, father: father.Id, age: 20);
        var toSon = Forge(father);
        var master = Resident(world, city, Criminal);
        var journeyman = Resident(world, city, Average);
        var toJourneyman = Forge(master);
        toJourneyman.Hire(journeyman.Id);
        var loner = Resident(world, city, Criminal);
        var toCity = Forge(loner);
        long coin = Coin(world);

        Banish(world, father);
        Banish(world, master);
        Banish(world, loner);

        Assert.Equal(((NpcId?)son.Id, (NpcId?)journeyman.Id, (NpcId?)null), (toSon.Owner, toJourneyman.Owner, toCity.Owner)); // antes: os três banidos
        Assert.Equal(coin, Coin(world));
    }

    [Fact]
    public void Creditors_are_paid_before_the_city_seizes()
    {
        var (world, city) = WithCity(bundle: 0);
        Assert.True(world.CreditOn);
        var lender = Resident(world, city, Average);
        var debtor = Resident(world, city, Criminal, wallet: 100);
        world.CreditBook.Add(new Loan { Lender = lender.Id.Value, Borrower = debtor.Id.Value, Principal = 30, Balance = 30, Installment = 5 });

        Banish(world, debtor);

        Assert.Equal((30L, 70L), (lender.Wallet.Amount, city.Treasury.Amount));
        Assert.Empty(world.CreditBook.Loans);
    }

    [Fact]
    public void The_pantry_of_someone_who_lived_alone_goes_to_the_heir_or_to_the_city_and_nothing_is_lost()
    {
        var (world, city) = WithCity();
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var father = Resident(world, city, Criminal, age: 50);
        Home(world, new CellCoord(3, 3), father).Deposit(food, 12);
        var son = Resident(world, city, Average, father: father.Id, age: 20);
        var sons = Home(world, new CellCoord(5, 5), son);
        var loner = Resident(world, city, Criminal);
        Home(world, new CellCoord(7, 7), loner).Deposit(food, 9);

        var first = Banish(world, father);
        Assert.Equal((12L, 0L), (sons.Stock.GetValueOrDefault(food), city.Stock.GetValueOrDefault(food))); // antes: perdida

        var second = Banish(world, loner);
        Assert.Equal(9, city.Stock[food]);
        Assert.Empty(first.Of(WorldEventKind.ResourceLost).Concat(second.Of(WorldEventKind.ResourceLost)));
        Assert.DoesNotContain(world.Households, h => h.Id == father.Household || h.Id == loner.Household);
    }

    [Fact]
    public void The_pantry_stays_in_the_house_when_someone_else_lives_there()
    {
        var (world, city) = WithCity();
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var killer = Resident(world, city, Criminal);
        var mate = Resident(world, city, Average);
        var home = Home(world, Here, killer, mate);
        home.Deposit(food, 7);

        Banish(world, killer);

        Assert.Equal((7L, 0L), (home.Stock[food], city.Stock.GetValueOrDefault(food)));
    }

    [Fact]
    public void The_scenario_file_sets_the_bundle_and_leaves_every_other_crime_rule_at_its_default()
    {
        var rules = Load("""{"Justice":{"BanishBundleCoin":3}}""").Value!;
        Assert.Equal(CrimeRules.Default with { Justice = CrimeRules.Default.Justice with { BanishBundleCoin = 3 } }, rules);
        Assert.Equal(CrimeRules.Default, Load("{}").Value);
        Assert.Equal(0.5, Load("""{"Violence":{"QuarrelPerYear":0.5}}""").Value!.Violence.QuarrelPerYear);
        Assert.False(Load("""{"Kidnapping":{"Enabled":false}}""").Value!.KidnappingOn);
        Assert.Equal(JusticeAuthority.Lord, Load("""{"Justice":{"Authority":"Lord"}}""").Value!.Justice.Authority);
    }

    [Theory]
    [InlineData("""{"Justice":{"BanishBundleCoin":-1}}""", "Crime.Justice.BanishBundleCoin")]
    [InlineData("""{"Justice":{"BanishBundleCoin":"tudo"}}""", "Crime.Justice.BanishBundleCoin")]
    [InlineData("""{"Justice":{"Trouxa":3}}""", "Crime.Justice.Trouxa")]
    [InlineData("""{"Justice":{"ReportChance":2}}""", "Crime.Justice.ReportChance")]
    [InlineData("""{"Justice":{"CourtEveryDays":0}}""", "Crime.Justice.CourtEveryDays")]
    [InlineData("""{"Inheritance":{"SpouseShare":1.5}}""", "Crime.Inheritance.SpouseShare")]
    [InlineData("""{"Domestic":null}""", "Crime.Domestic")]
    [InlineData("""{"Justica":{}}""", "Crime.Justica")]
    public void A_wrong_crime_field_in_the_scenario_fails_naming_it(string crime, string field)
    {
        var result = Load(crime);
        Assert.False(result.IsSuccess);
        Assert.StartsWith(field + ":", result.Error);
    }

    private static Result<CrimeRules?> Load(string crime) =>
        LivingWorld.Simulation.Scenarios.WorldRulesScenarioLoader.LoadCrime($$"""{"Crime":{{crime}}}""");
}
