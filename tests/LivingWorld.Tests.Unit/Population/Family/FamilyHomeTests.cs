using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Circulation;
using LivingWorld.Simulation.Economy.Tenure;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Population.Family;

/// <summary>Quem fica com a casa quando a família muda: a posse (#171) com o criado (#192), o pai que criou e o órfão (#173), e o casamento.</summary>
public sealed class FamilyHomeTests
{
    private const int Day = 24;

    private static readonly Personality Even = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    /// <summary>A vila padrão com o livro das posses já escrito (dois dias andados).</summary>
    private static WorldState Village(FamilyRules? family = null)
    {
        var (world, clock) = ScenarioRunner.Create(5, initialPopulation: 60, familyRules: family);
        clock.Run(world, 2 * Day);
        return world;
    }

    private static TickContext Ctx(WorldState world, Sink? sink = null) => new(world, world.Rng, world.Scheduler, sink ?? new Sink());

    private static Npc Person(WorldState world, Sex sex, int age, Household home, long coins = 0, NpcId? mother = null, NpcId? father = null)
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), "npc", sex, world.CurrentDate.AddYears(-age), new CultureId(1), home.Location,
            motherId: mother, fatherId: father, household: null, health: 100, personality: Even,
            profession: new ProfessionType(1), currentLocation: home.Location, wallet: new Money(coins), city: home.City);
        world.AddNpc(npc);
        home.AddMember(npc.Id);
        npc.JoinHousehold(home.Id);
        return npc;
    }

    private sealed record Owned(HomeTitle Title, Building House, Household Home);

    /// <summary>Casas em que mora uma família só, em ordem de id.</summary>
    private static List<Owned> Homes(WorldState world) => world.Titles!.Homes
        .Select(t => (Title: t, In: world.Households.Where(h => !h.IsEmpty && h.Dwelling?.Value == t.Building).ToList()))
        .Where(x => x.In.Count == 1)
        .Select(x => new Owned(x.Title, world.FindBuilding(new BuildingId(x.Title.Building))!, x.In[0])).ToList();

    /// <summary>Todos os moradores vão para <paramref name="to"/>: a casa fica vazia, e o dono é <paramref name="owner"/>.</summary>
    private static void Empty(WorldState world, Owned home, Household to, long owner)
    {
        foreach (var id in home.Home.Members.ToList())
        {
            home.Home.RemoveMember(id);
            to.AddMember(id);
            world.FindNpc(id)!.JoinHousehold(to.Id);
        }
        HouseholdCleanup.DissolveIfEmpty(world, Ctx(world), home.Home);
        home.Title.Owner = owner;
    }

    [Fact]
    public void A_servant_is_not_family_of_the_house_that_took_them_in()
    {
        var world = Village();
        var homes = Homes(world);
        var host = homes[0];
        var servant = Person(world, Sex.Male, 17, homes[1].Home);
        var vacant = homes[2];
        Empty(world, vacant, homes[3].Home, servant.Id.Value);
        var head = world.FindNpc(host.Home.Head)!;
        long income = HouseMarket.IncomeOf(world, host.Home);
        servant.Hire(world.Workplaces.First(w => !w.Closed).Id);

        ServiceSystem.Begin(world, Ctx(world), servant, host.Home, head);
        Assert.Contains(servant.Id, host.Home.Members);
        Assert.Equal("", Deeds.TieOf(world, servant.Id.Value, host.Home)); // a casa dele não passa a ser do patrão
        Assert.Equal(income, HouseMarket.IncomeOf(world, host.Home)); // o salário dele não paga o aluguel do patrão

        ServiceSystem.End(world, Ctx(world), servant, "idade");
        Assert.Equal("propria", Deeds.TieOf(world, servant.Id.Value, world.FindHousehold(servant.Household!.Value)!));
    }

    [Fact]
    public void The_child_who_serves_elsewhere_still_inherits_the_parents_house()
    {
        var world = Village();
        var homes = Homes(world);
        var (from, host, far) = (homes[0], homes[1], homes[2]);
        foreach (var id in from.Home.Members.ToList()) { from.Home.RemoveMember(id); homes[3].Home.AddMember(id); world.FindNpc(id)!.JoinHousehold(homes[3].Home.Id); }
        var father = Person(world, Sex.Male, 60, from.Home);
        from.Home.PassHeadTo(father.Id);
        Person(world, Sex.Male, 30, far.Home, father: father.Id); // o mais velho, que já tem casa
        var younger = Person(world, Sex.Male, 17, from.Home, father: father.Id);
        from.Title.Owner = father.Id.Value;
        ServiceSystem.Begin(world, Ctx(world), younger, host.Home, world.FindNpc(host.Home.Head)!);

        NpcDeath.Apply(world, Ctx(world), father, WorldEventKind.Death);
        Assert.Equal(younger.Id.Value, from.Title.Owner);
    }

    [Fact]
    public void The_orphan_who_goes_to_a_relative_keeps_the_house_which_can_be_let_but_not_sold()
    {
        var world = Village();
        var homes = Homes(world);
        var (theirs, kin) = (homes[0], homes[1]);
        var child = Person(world, Sex.Female, 8, homes[2].Home);
        Empty(world, theirs, homes[3].Home, HomeTitle.Commune);
        homes[2].Home.RemoveMember(child.Id);
        var alone = new Household(world.NextHouseholdIdAndAdvance(), theirs.House.Position!.Value, child.Id, [child.Id], city: homes[2].Home.City);
        world.AddHousehold(alone);
        child.JoinHousehold(alone.Id);
        world.MoveHousehold(alone, theirs.House.Id, theirs.House.Position!.Value);
        theirs.Title.Owner = child.Id.Value;

        OrphanCareSystem.Move(world, Ctx(world), child, world.FindNpc(kin.Home.Head)!, "parente", detach: true);
        Deeds.Daily(world, Ctx(world));
        Assert.Equal((child.Id.Value, -1L), (theirs.Title.Owner, theirs.Title.Occupant));

        var family = homes.Select(h => h.Home).First(h => !h.IsEmpty && h.Id != kin.Home.Id && Deeds.TieOf(world, child.Id.Value, h).Length == 0);
        world.FindNpc(family.Head)!.CreditWallet(new Money(1_000_000));
        var offer = HouseMarket.OfferFor(world, family, theirs.House, 1);
        Assert.Equal("aluguel", offer?.Kind);
        HouseMarket.Take(world, Ctx(world), family, theirs.House, offer!.Value);
        world.MoveHousehold(family, theirs.House.Id, theirs.House.Position!.Value);
        Deeds.Daily(world, Ctx(world));
        long purse = child.Wallet.Amount;
        HouseMarket.CollectRent(world, Ctx(world));
        Assert.Equal(purse + theirs.Title.Rent, child.Wallet.Amount);
        Assert.True(theirs.Title.Rent > 0);
        Assert.Equal(child.Id.Value, theirs.Title.Owner);
    }

    /// <summary>A vila que começa tem casas chefiadas por uma criança que mora com os pais: a casa é do adulto. Sem a regra, segue do chefe.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_house_of_a_family_belongs_to_a_grown_up_even_if_a_child_heads_it(bool kin)
    {
        var (world, clock) = ScenarioRunner.Create(4, initialPopulation: 40, familyRules: ScenarioRunner.DefaultFamilyRules with { Kin = kin ? KinRules.Default : null });
        clock.Run(world, 2 * Day);
        int children = world.Titles!.Homes.Count(t => t.Owner >= 0 && world.FindNpc(new NpcId(t.Owner))!.AgeYears(world.CurrentDate) <= world.LifeStageRules.ChildMaxAge);
        Assert.Equal(kin, children == 0);
    }

    [Fact]
    public void The_man_who_reared_a_child_is_family_for_the_house()
    {
        var world = Village();
        var homes = Homes(world);
        var stepfather = Person(world, Sex.Male, 40, homes[0].Home);
        var child = Person(world, Sex.Male, 25, homes[1].Home);
        Assert.False(Deeds.Kin(world, stepfather.Id.Value, child));
        child.SetSocialFather(new SocialFather(stepfather.Id.Value, 0, ByMarriage: true));
        Assert.True(Deeds.Kin(world, stepfather.Id.Value, child));
        Assert.True(Deeds.Kin(world, child.Id.Value, stepfather));
    }

    /// <summary>A viúva ou o herdeiro que é dono da casa casa e fica nela; quem morava com ele continua lá, e o casal não levanta outra.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_owns_the_house_marries_into_it_and_the_family_there_stays(bool owns)
    {
        var world = Village(ScenarioRunner.LateMarriageFamilyRules);
        var homes = Homes(world);
        var home = homes[0];
        var heir = Person(world, Sex.Male, 28, home.Home, coins: 500);
        var bride = Person(world, Sex.Female, 25, homes[1].Home, coins: 500);
        home.Title.Owner = owns ? heir.Id.Value : home.Home.Head.Value;
        var stay = home.Home.Members.Where(m => m != heir.Id).ToList();

        MarriageSystem.Marry(world, Ctx(world), heir, bride);
        var couple = world.FindHousehold(heir.Household!.Value)!;
        Assert.Equal(stay, home.Home.Members);
        Assert.Equal(home.House.Id, home.Home.Dwelling);
        Assert.Equal(!owns, world.Ground!.Lodgers.Contains(couple.Id.Value));
        var tenants = LivingWorld.Simulation.Cities.DwellingCapacity.TenantsByBuilding(world);
        var host = new Dictionary<BuildingId, long> { [couple.Dwelling!.Value] = couple.Dwelling == home.House.Id ? home.Home.Id.Value : homes[1].Home.Id.Value };
        Assert.Equal(!owns, BuildWorks.NeedsHouse(world, couple, tenants, host));
        if (!owns) return;
        Assert.Equal(home.House.Id, couple.Dwelling);
        Deeds.Daily(world, Ctx(world));
        Assert.Equal((heir.Id.Value, 0L), (home.Title.Owner, home.Title.Rent)); // a mãe não paga aluguel ao filho
    }

    /// <summary>Um mundo que não declara o costume não pede enxoval nem casa a ninguém.</summary>
    [Fact]
    public void Without_the_custom_a_couple_needs_nothing_to_set_up_a_home()
    {
        var world = Village();
        var homes = Homes(world);
        var him = Person(world, Sex.Male, 28, homes[0].Home);
        var her = Person(world, Sex.Female, 26, homes[1].Home);
        Assert.Equal(0, MarriageMeans.Need(world, him, her, settled: false, null));
        Assert.True(MarriageMeans.CanSetUp(world, him, her));
    }

    /// <summary>Uma casa vazia só poupa a obra ao casal se o dono lha daria: o preso não aluga, o parente deixa morar de graça.</summary>
    [Fact]
    public void An_empty_house_spares_the_couple_the_building_only_if_its_owner_would_let_them_in()
    {
        var world = Village(ScenarioRunner.LateMarriageFamilyRules);
        var homes = Homes(world);
        var him = Person(world, Sex.Male, 28, homes[0].Home);
        var her = Person(world, Sex.Female, 26, homes[1].Home);
        var owner = world.FindNpc(homes[2].Home.Head)!;
        var uncle = Person(world, Sex.Male, 50, homes[2].Home);
        foreach (var t in world.Titles!.Homes.Where(t => world.Households.All(h => h.Dwelling?.Value != t.Building)).ToList()) // só uma vazia
            homes[0].Home.MoveIn(new BuildingId(t.Building), homes[0].Home.Location);
        long building = MarriageMeans.Need(world, him, her, settled: false, null);
        Empty(world, homes[3], homes[4].Home, owner.Id.Value);

        him.Hire(world.Workplaces.First(w => !w.Closed && world.EconomyRules.WageByProfession.GetValueOrDefault(him.Profession.Id) > 0).Id);
        long letting = MarriageMeans.Need(world, him, her, settled: false, null);
        Assert.True(letting < building, $"{letting} {building}"); // o aluguel cabe no salário dele
        him.Fire();
        Assert.Equal(building, MarriageMeans.Need(world, him, her, settled: false, null)); // sem salário, não cabe

        homes[3].Title.Owner = uncle.Id.Value;
        him.SetSocialFather(new SocialFather(uncle.Id.Value, 0, ByMarriage: true));
        Assert.Equal(letting, MarriageMeans.Need(world, him, her, settled: false, null)); // é de parente
    }

    [Fact]
    public void The_city_shares_its_purse_with_the_family_of_the_house_not_with_the_servant()
    {
        var world = Village();
        var homes = Homes(world);
        var host = homes[0];
        var servant = Person(world, Sex.Male, 17, homes[1].Home);
        ServiceSystem.Begin(world, Ctx(world), servant, host.Home, world.FindNpc(host.Home.Head)!);
        Assert.Null(CityPurseSystem.KeeperOf(world, WithOnly(world, host.Home, servant)));
    }

    /// <summary>A casa em que da família só ficou uma criança, e o criado: ninguém da família recebe por ela.</summary>
    private static Household WithOnly(WorldState world, Household home, Npc servant)
    {
        var child = Person(world, Sex.Male, 5, home);
        home.PassHeadTo(child.Id);
        foreach (var id in home.Members.Where(m => m != child.Id && m != servant.Id).ToList()) home.RemoveMember(id);
        return home;
    }
}
