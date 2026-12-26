using LivingWorld.Domain.Cities;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Pool;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Population.Family;

/// <summary>O criado mora na casa do patrão sem ser dela (#192): não a chefia, a bolsa dele não é a da casa, e a casa que o tem não
/// volta ao agregado da cidade com ele dentro.</summary>
public class ServantInTheHouseTests
{
    private static readonly Personality Even = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static WorldState World() => ScenarioRunner.Create(7, familyRules: ScenarioRunner.DefaultFamilyRules with
    {
        Marriage = new MarriageCustomRules { Common = new MarriageCustom() },
    }).World;

    private static TickContext Ctx(WorldState world, IWorldEventSink? sink = null) => new(world, world.Rng, world.Scheduler, sink ?? new Sink());

    private static Household NewHome(WorldState world, params Npc[] people)
    {
        var at = world.Households.First(h => !h.IsEmpty);
        var home = new Household(world.NextHouseholdIdAndAdvance(), at.Location, people[0].Id, people.Select(p => p.Id).ToList(), city: at.City);
        world.AddHousehold(home);
        foreach (var p in people) p.JoinHousehold(home.Id);
        return home;
    }

    private static Npc Person(WorldState world, Sex sex, int age, long coins = 0, NpcId? mother = null, NpcId? father = null)
    {
        var at = world.Households.First(h => !h.IsEmpty);
        var npc = new Npc(
            world.NextNpcIdAndAdvance(), "npc", sex, world.CurrentDate.AddYears(-age), new CultureId(1), at.Location,
            motherId: mother, fatherId: father, household: null, health: 100, personality: Even,
            profession: new ProfessionType(1), currentLocation: at.Location, wallet: new Money(coins), city: at.City);
        world.AddNpc(npc);
        return npc;
    }

    private static ServiceState Contract(WorldState world, Household origin) =>
        new(origin.Id.Value, world.CurrentDate.TotalHours, world.CurrentDate.TotalHours + 1, world.CurrentDate.TotalHours);

    [Fact]
    public void When_the_master_dies_the_widow_heads_the_house_even_if_the_servant_has_a_lower_id()
    {
        var world = World();
        var servant = Person(world, Sex.Male, 18);
        var parents = NewHome(world, Person(world, Sex.Female, 45), servant);
        var master = Person(world, Sex.Male, 40, coins: 5_000);
        var widow = Person(world, Sex.Female, 38);
        var host = NewHome(world, master, widow);
        ServiceSystem.Begin(world, Ctx(world), servant, host, master);
        Assert.True(servant.Id.Value < widow.Id.Value);

        NpcDeath.Apply(world, Ctx(world), master, WorldEventKind.Death);

        Assert.Equal(widow.Id, host.Head);
        Assert.Equal(host.Id, servant.Household); // a casa segue com dona: o contrato vale
        Assert.NotNull(servant.Service);
        Assert.NotEqual(parents.Id, servant.Household);
    }

    [Fact]
    public void Without_servants_the_head_passes_to_the_lowest_id_as_before()
    {
        var world = World();
        var son = Person(world, Sex.Male, 20);
        var mother = Person(world, Sex.Female, 45);
        var father = Person(world, Sex.Male, 47);
        var home = NewHome(world, father, mother, son);
        HouseholdHead.Leave(world, home, father);
        Assert.Equal(son.Id, home.Head);
    }

    /// <summary>A casa sem nada recebe a mesma ajuda com o criado rico ou sem moeda.</summary>
    [Fact]
    public void The_house_with_nothing_gets_the_same_alms_whatever_the_servant_has()
    {
        static (List<string> Aid, long Family) Day(long servantCoins)
        {
            var world = World();
            foreach (var n in world.Npcs) n.TryDebitWallet(n.Wallet); // ninguém na vila tem com que ajudar: só a cidade
            foreach (var h in world.Households)
                foreach (var (resource, amount) in h.Stock.ToList()) h.Withdraw(resource, amount);
            foreach (var c in world.ActiveCities()) c.CreditTreasury(new Money(1_000_000));
            var servant = Person(world, Sex.Male, 18, servantCoins);
            var origin = NewHome(world, Person(world, Sex.Female, 45), servant);
            var master = Person(world, Sex.Male, 40);
            var host = NewHome(world, master, Person(world, Sex.Female, 38));
            ServiceSystem.Begin(world, Ctx(world), servant, host, master);
            var sink = new Sink();
            new MutualAidSystem().Tick(world, Ctx(world, sink));
            var family = host.Members.Where(m => m != servant.Id).Select(m => m.Value).ToHashSet();
            return (sink.Events.Where(e => e.Kind == WorldEventKind.AidGiven && family.Contains(long.Parse(e.Payload.Split('|')[1]))).Select(e => e.Payload).ToList(),
                world.Npcs.Where(n => family.Contains(n.Id.Value)).Sum(n => n.Wallet.Amount));
        }

        var poor = Day(0);
        var rich = Day(100_000);
        Assert.True(poor.Family > 0, "a cidade dá esmola à casa sem nada");
        Assert.Equal(poor.Family, rich.Family);
        Assert.Equal(poor.Aid, rich.Aid);
    }

    [Fact]
    public void The_orphan_goes_to_the_house_with_means_not_to_the_one_with_a_rich_servant()
    {
        var world = World();
        var servant = Person(world, Sex.Male, 18, coins: 100_000);
        var origin = NewHome(world, Person(world, Sex.Female, 45), servant);
        var poor = Person(world, Sex.Female, 40);
        var poorHome = NewHome(world, poor, Person(world, Sex.Male, 42));
        ServiceSystem.Begin(world, Ctx(world), servant, poorHome, poor);
        var able = Person(world, Sex.Female, 40, coins: 3_000);
        var ableHome = NewHome(world, able, Person(world, Sex.Male, 42), Person(world, Sex.Female, 17)); // tão cheia quanto a outra
        var orphan = Person(world, Sex.Male, 6);

        Assert.True(OrphanCareSystem.TryTakeIn(world, Ctx(world), orphan, [poor, servant, able], detach: false));
        Assert.Equal(ableHome.Id, orphan.Household);
    }

    /// <summary>O irmão crescido leva o órfão para onde mora, menos quando mora na casa em que serve.</summary>
    [Fact]
    public void The_orphan_of_a_family_does_not_follow_the_brother_into_his_masters_house()
    {
        var world = World();
        var father = Person(world, Sex.Male, 47);
        var mother = Person(world, Sex.Female, 45);
        var brother = Person(world, Sex.Male, 20, mother: mother.Id, father: father.Id);
        var baby = Person(world, Sex.Female, 4, mother: mother.Id, father: father.Id);
        NewHome(world, father, mother, baby);
        var host = NewHome(world, Person(world, Sex.Male, 40), brother);
        HouseholdId? Goes() => HouseholdRedistribution.LeastBurdenedRelativeHousehold(world, baby, world.LifeStageRules, world.CurrentDate);

        Assert.Equal(host.Id, Goes());
        brother.SetService(Contract(world, host));
        Assert.Null(Goes());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_house_cannot_call_the_repairman_on_the_servants_wages(bool serves)
    {
        var run = Repair427Tests.Home(fail: 0, edit: Repair427Tests.Tomas);
        var world = run.World;
        var home = world.FindHousehold(run.Marina.Household!.Value)!;
        var broken = Repair427Tests.Break(world, run.Marina, "sink");
        foreach (var id in home.Members) world.FindNpc(id)!.TryDebitWallet(world.FindNpc(id)!.Wallet);
        var third = Person(world, Sex.Male, 18, coins: 100_000);
        home.AddMember(third.Id);
        third.JoinHousehold(home.Id);
        if (serves) third.SetService(Contract(world, home));

        HomeRepair.Hourly(world, Ctx(world), world.CurrentDate.TotalMilliseconds);

        Assert.Equal(serves, broken.By is null); // o mesmo dinheiro na carteira de um filho chama o técnico
        Assert.Equal(serves ? 0 : 100_000, HomePlan.HouseMoney(world, run.Marina));
    }

    [Fact]
    public void A_house_of_the_pool_is_not_given_back_while_someone_serves_in_it_nor_is_the_servant()
    {
        var world = World();
        var ids = world.ReserveNpcIdBlock(100);
        var at = world.Households.First(h => !h.IsEmpty);
        var city = new City(world.NextCityId(), at.Location, 0, null, new AggregatePopulationPool(100, 7_000, 8_000), poolNpcIds: ids);
        world.AddCity(city);
        world.UsePoolLife(new PoolLifeRules { Families = new PoolFamilyRules { SizeWeights = [1] } });
        // duas casas de uma pessoa só, vindas do agregado: ninguém tem parente fora
        List<Npc> single = [];
        while (single.Count < 2)
        {
            var came = MaterializationSystem.MaterializeOne(world, Ctx(world), city.Id, city.PoolNpcIds[0]).Value!;
            if (world.FindHousehold(came.Household!.Value)!.Members.Count == 1) single.Add(came);
        }
        var (master, servant) = (single[0], single[1]);
        var host = world.FindHousehold(master.Household!.Value)!;
        ServiceSystem.Begin(world, Ctx(world), servant, host, master);

        Assert.Contains("serve", MaterializationSystem.Dematerialize(world, master.Id).Error);
        Assert.Contains("serve", MaterializationSystem.Dematerialize(world, servant.Id).Error);
        PoolFamilies.ReturnIdle(world, [master, servant], world.CurrentDate.TotalHours + 1_000_000, 1);
        Assert.NotNull(world.FindNpc(servant.Id));
        Assert.NotNull(world.FindNpc(master.Id));

        ServiceSystem.End(world, Ctx(world), servant, "voltou");
        Assert.True(MaterializationSystem.Dematerialize(world, master.Id).IsSuccess);
        Assert.True(MaterializationSystem.Dematerialize(world, servant.Id).IsSuccess);
    }

    public enum Gone { Died, Banished, Emigrated, Vanished }

    /// <summary>O patrão mora só com o criado e deixa o mundo: a moeda e a despensa vão ao filho dele, que mora noutra casa, e o criado sai só com a soldada.</summary>
    [Theory]
    [InlineData(Gone.Died, true)]
    [InlineData(Gone.Died, false)]
    [InlineData(Gone.Banished, true)]
    [InlineData(Gone.Emigrated, true)]
    [InlineData(Gone.Vanished, true)]
    public void What_the_master_leaves_never_goes_to_the_servant(Gone how, bool servantHasHome)
    {
        var world = World();
        var food = new LivingWorld.Domain.Geography.ResourceType(world.EconomyRules.FoodResourceId);
        var master = Person(world, Sex.Male, 60, coins: 9_000);
        var son = Person(world, Sex.Male, 30, father: master.Id);
        var sonHome = NewHome(world, son);
        var parents = NewHome(world, Person(world, Sex.Female, 45));
        var servant = Person(world, Sex.Female, 18);
        var home = NewHome(world, master, servant);
        home.Deposit(food, 40);
        servant.SetService(Contract(world, servantHasHome ? parents : home) with { Origin = servantHasHome ? parents.Id.Value : 999_999 });
        long city = world.FindCity(master.City)!.Stock.GetValueOrDefault(food);

        if (how == Gone.Died) NpcDeath.Apply(world, Ctx(world), master, WorldEventKind.Death);
        else if (how == Gone.Banished)
            LivingWorld.Simulation.Crime.Justice.Banish(world, Ctx(world), master, new LivingWorld.Simulation.Crime.CrimeCase { Id = 1, Offender = master.Id.Value, City = master.City.Value }, "sentenca");
        else if (how == Gone.Emigrated) LivingWorld.Simulation.Cities.Migration.EmigrationSystem.LeaveWorld(world, Ctx(world), master);
        else LivingWorld.Simulation.Players.Disappearance.Apply(world, Ctx(world), master);

        Assert.Null(servant.Service);
        Assert.Equal(0, servant.Wallet.Amount);
        Assert.NotEqual(home.Id, servant.Household);
        Assert.Equal(0, world.FindHousehold(servant.Household!.Value)!.Stock.GetValueOrDefault(food));
        Assert.Null(world.FindHousehold(home.Id));
        if (how == Gone.Vanished) Assert.Equal(city + 40, world.FindCity(master.City)!.Stock.GetValueOrDefault(food)); // pode voltar: a moeda segue com ele
        else Assert.Equal((9_000, 40), (son.Wallet.Amount, sonHome.Stock.GetValueOrDefault(food)));
    }

    /// <summary>O filho herda servindo noutra casa: a despensa do pai não vai para a do patrão dele.</summary>
    [Fact]
    public void The_pantry_an_heir_in_service_inherits_does_not_feed_his_master()
    {
        var world = World();
        var food = new LivingWorld.Domain.Geography.ResourceType(world.EconomyRules.FoodResourceId);
        var father = Person(world, Sex.Male, 60);
        var home = NewHome(world, father);
        home.Deposit(food, 40);
        var son = Person(world, Sex.Male, 18, father: father.Id);
        var host = NewHome(world, Person(world, Sex.Male, 50), son);
        son.SetService(Contract(world, home));
        long city = world.FindCity(father.City)!.Stock.GetValueOrDefault(food);

        NpcDeath.Apply(world, Ctx(world), father, WorldEventKind.Death);

        Assert.Equal(0, host.Stock.GetValueOrDefault(food));
        Assert.Equal(city + 40, world.FindCity(father.City)!.Stock.GetValueOrDefault(food));
    }

    /// <summary>O personagem que serve e fica fora do jogo não ganha a soldada dos meses fora; quem ficou ganha.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_months_out_of_the_game_earn_no_wage(bool away)
    {
        var world = World();
        var master = Person(world, Sex.Male, 50, coins: 50_000);
        var servant = Person(world, Sex.Male, 20);
        var parents = NewHome(world, Person(world, Sex.Female, 45));
        NewHome(world, master, servant);
        servant.SetService(Contract(world, parents));
        if (away) LivingWorld.Simulation.Players.PlayerAway.Leave(world, Ctx(world), servant);
        world.CurrentDate = world.CurrentDate.AddDays(6 * world.Calendar.DaysPerMonth);
        if (away) LivingWorld.Simulation.Players.PlayerAway.Return(world, Ctx(world), servant);
        ServiceSystem.End(world, Ctx(world), servant, "voltou");
        Assert.Equal(!away, servant.Wallet.Amount > 0);
    }

    /// <summary>De culturas que toleram noivados diferentes, o par espera o mesmo, seja quem for o primeiro.</summary>
    [Fact]
    public void How_long_a_betrothal_may_wait_does_not_depend_on_who_comes_first()
    {
        bool Waits(int culture, int other)
        {
            var world = ScenarioRunner.Create(7, familyRules: ScenarioRunner.DefaultFamilyRules with
            {
                Marriage = new MarriageCustomRules { Common = new() { BetrothalMonths = 24 }, Cultures = [new() { Culture = 2, BetrothalMonths = 0 }] },
            }).World;
            var sink = new Sink();
            var pair = new[] { culture, other }.Select((c, i) =>
            {
                var at = world.Households.First(h => !h.IsEmpty);
                var npc = new Npc(world.NextNpcIdAndAdvance(), "npc", i == 0 ? Sex.Female : Sex.Male, world.CurrentDate.AddYears(-28), new CultureId(c), at.Location,
                    null, null, household: null, health: 100, personality: Even, profession: new ProfessionType(1), currentLocation: at.Location, city: at.City);
                world.AddNpc(npc);
                NewHome(world, npc, Person(world, Sex.Male, 60));
                npc.Hire(world.Workplaces[0].Id);
                return npc;
            }).ToArray();
            pair[0].StartCourtship(pair[1].Id);
            pair[1].StartCourtship(pair[0].Id);
            Assert.True(Holdings.HasLivelihood(world, pair[0], pair[1]));
            Assert.False(MarriageMeans.CanSetUp(world, pair[0], pair[1]));
            new CourtshipSystem().HandleEvent(world, Ctx(world, sink), new ScheduledEvent(1, world.CurrentDate.TotalHours, CourtshipSystem.SystemName, $"{pair[0].Id.Value}|{pair[1].Id.Value}"));
            return pair[0].CourtingWith == pair[1].Id;
        }

        Assert.True(Waits(1, 1));
        Assert.False(Waits(2, 2));
        Assert.Equal(Waits(1, 2), Waits(2, 1));
    }
}
