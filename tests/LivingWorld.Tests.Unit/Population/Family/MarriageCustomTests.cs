using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Population.Family;

/// <summary>Costume do casamento e serviço em casa alheia (#192): casar espera idade, casa, renda e enxoval; os pais completam com o
/// dote; o jovem serve em outra casa por contrato que não deixa casar; tudo é dado da cultura e, desligado, nada muda.</summary>
public class MarriageCustomTests
{
    private static readonly Personality Even = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static FamilyRules With(MarriageCustom custom) =>
        ScenarioRunner.DefaultFamilyRules with { Marriage = new MarriageCustomRules { Common = custom } };

    private static WorldState World(MarriageCustom? custom = null, bool off = false) =>
        ScenarioRunner.Create(7, familyRules: off ? ScenarioRunner.DefaultFamilyRules with { Marriage = null } : With(custom ?? new())).World;

    private static List<Household> Homes(WorldState world) => world.Households.Where(h => !h.IsEmpty).OrderBy(h => h.Id.Value).ToList();

    private static Npc Person(WorldState world, Sex sex, int age, Household home, long coins = 0, bool job = false,
        Personality? personality = null, NpcId? mother = null, NpcId? father = null, int culture = 1)
    {
        var npc = new Npc(
            world.NextNpcIdAndAdvance(), "npc", sex, world.CurrentDate.AddYears(-age), new CultureId(culture), home.Location,
            motherId: mother, fatherId: father, household: null, health: 100, personality: personality ?? Even,
            profession: new ProfessionType(1), currentLocation: home.Location, wallet: new Money(coins), city: home.City);
        world.AddNpc(npc);
        home.AddMember(npc.Id);
        npc.JoinHousehold(home.Id);
        if (job) npc.Hire(world.Workplaces[0].Id);
        return npc;
    }

    private static TickContext Ctx(WorldState world, Sink? sink = null) => new(world, world.Rng, world.Scheduler, sink ?? new Sink());

    private static long Coins(WorldState world) => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount)
        + world.ActiveCities().Sum(c => c.Treasury.Amount);

    /// <summary>A vila abre como o costume a teria feito: em volta da idade usual metade já casou, antes dela quase ninguém e bem depois todos os que têm
    /// par. Antes todos abriam casados desde os 18 e a cidade do menu passava três anos sem um casamento e sem uma casa nova.</summary>
    [Fact]
    public void The_founders_married_at_the_age_of_the_custom()
    {
        var now = WorldDate.Epoch(new WorldCalendar(24, 30, 12)).AddYears(200);
        List<Npc> Founders(MarriageCustom? custom) => PopulationGenerator.GenerateInitial(new WorldRng(5), now, 4000, new CultureId(1), new CellCoord(5, 5),
            ScenarioRunner.DefaultPopulationRules.LifeTable, new PopulationCatalog(new HashSet<int>(), new HashSet<int>(), new HashSet<int>()), marriage: custom).Npcs.ToList();
        double Married(List<Npc> all, Sex sex, int from, int to)
        {
            var group = all.Where(n => n.Sex == sex && n.AgeYears(now) >= from && n.AgeYears(now) <= to).ToList();
            Assert.True(group.Count > 20);
            return group.Count(n => n.Spouse is not null) / (double)group.Count;
        }
        var custom = Founders(new MarriageCustom());
        Assert.InRange(Married(custom, Sex.Female, 18, 19), 0, 0.2);
        Assert.InRange(Married(custom, Sex.Female, 24, 26), 0.35, 0.65);
        Assert.InRange(Married(custom, Sex.Male, 26, 28), 0.35, 0.65);
        Assert.InRange(Married(custom, Sex.Female, 33, 59), 0.9, 1);
        var plain = Founders(null);
        Assert.InRange(Married(plain, Sex.Female, 18, 19), 0.9, 1);
        Assert.Equal(plain.Select(n => (n.Name, n.Sex, n.BirthDate, n.Personality)), custom.Select(n => (n.Name, n.Sex, n.BirthDate, n.Personality))); // são as mesmas pessoas
    }

    [Fact]
    public void The_young_want_to_marry_less_and_the_usual_age_is_a_datum_of_the_culture()
    {
        var early = new MarriageCustom { Culture = 2, UsualAgeWomen = 16 };
        var world = ScenarioRunner.Create(7, familyRules: ScenarioRunner.DefaultFamilyRules with
        {
            Marriage = new MarriageCustomRules { Cultures = [early] },
        }).World;
        var home = Homes(world)[0];
        double at17 = MarriageMeans.Willingness(world, Person(world, Sex.Female, 17, home));
        double at21 = MarriageMeans.Willingness(world, Person(world, Sex.Female, 21, home));
        double at25 = MarriageMeans.Willingness(world, Person(world, Sex.Female, 25, home));

        Assert.True(at17 < at21 && at21 < at25, $"{at17:F2} {at21:F2} {at25:F2}");
        Assert.Equal(1.0, at25, 6);
        Assert.Equal(1.0, MarriageMeans.Willingness(world, Person(world, Sex.Female, 17, home, culture: 2)), 6);
        Assert.Equal(1.0, MarriageMeans.Willingness(World(off: true), Person(world, Sex.Female, 17, home)), 6);
    }

    [Fact]
    public void Who_does_not_care_for_company_wants_marriage_less_at_any_age()
    {
        var world = World();
        var home = Homes(world)[0];
        var hermit = Personality.Create(0, 50, 50, 50, 50, 0, 50, 50, 50, 50).Value!;
        Assert.True((hermit.Extroversion + hermit.Agreeableness) < 100);
        Assert.True(MarriageMeans.Willingness(world, Person(world, Sex.Male, 40, home, personality: hermit)) < 0.7);
        Assert.Equal(1.0, MarriageMeans.Willingness(world, Person(world, Sex.Male, 40, home)), 6);
    }

    [Fact]
    public void A_couple_without_income_or_savings_for_a_home_waits_and_with_both_can_marry()
    {
        var world = World(new MarriageCustom { SetupMonths = 6 });
        var homes = Homes(world);
        var idle = Person(world, Sex.Male, 28, homes[0], coins: 100_000);
        var her = Person(world, Sex.Female, 26, homes[1]);
        var poor = Person(world, Sex.Male, 28, homes[0], coins: 10, job: true);
        var ready = Person(world, Sex.Male, 28, homes[0], coins: 5_000, job: true);

        Assert.False(MarriageMeans.CanSetUp(world, idle, her)); // moeda sem renda
        Assert.False(MarriageMeans.CanSetUp(world, poor, her)); // renda sem com que montar casa
        Assert.Equal(0.0, HouseholdMeans.MarriageReadiness(world, her, poor));
        Assert.True(MarriageMeans.CanSetUp(world, ready, her));
        Assert.True(HouseholdMeans.MarriageReadiness(world, her, ready) > 0);
    }

    [Fact]
    public void A_vacant_house_in_town_costs_less_than_building_one()
    {
        var world = World();
        var homes = Homes(world);
        var him = Person(world, Sex.Male, 28, homes[0], job: true);
        var her = Person(world, Sex.Female, 26, homes[1]);
        long building = MarriageMeans.Need(world, him, her, settled: false, null);

        var neighbour = homes[2];
        foreach (var id in neighbour.Members.ToList()) { neighbour.RemoveMember(id); homes[3].AddMember(id); world.FindNpc(id)!.JoinHousehold(homes[3].Id); }
        world.RemoveHousehold(neighbour.Id);

        Assert.True(MarriageMeans.Need(world, him, her, settled: false, null) < building);

        // #1338: a casa vazia que queima ou virou ruína não serve a ninguém
        world.UseFire(new LivingWorld.Domain.Fire.FireRules { Causes = [] });
        world.Fire!.SetDamage(neighbour.Dwelling!.Value.Value, 1000);
        Assert.Equal(building, MarriageMeans.Need(world, him, her, settled: false, null));
        world.Fire.SetDamage(neighbour.Dwelling.Value.Value, 0);
        Assert.NotNull(LivingWorld.Simulation.Fire.Fires.IgniteBuilding(world, Ctx(world), "cozinha", world.FindBuilding(neighbour.Dwelling.Value)!, 300));
        Assert.Equal(building, MarriageMeans.Need(world, him, her, settled: false, null));
    }

    [Fact]
    public void Parents_with_plenty_give_the_setup_of_the_house_and_no_coin_is_made()
    {
        var world = World(new MarriageCustom { DowryShare = 0.5 });
        var homes = Homes(world);
        var father = Person(world, Sex.Male, 55, homes[0], coins: 40_000);
        var him = Person(world, Sex.Male, 28, homes[0], coins: 100, job: true, father: father.Id);
        var her = Person(world, Sex.Female, 26, homes[1], coins: 100);
        Assert.True(MarriageMeans.CanSetUp(world, him, her));
        long before = Coins(world), need = MarriageMeans.Need(world, him, her, settled: false, null);
        var sink = new Sink();

        MarriageSystem.Marry(world, Ctx(world, sink), him, her);

        var dowry = Assert.Single(sink.Events, e => e.Kind == WorldEventKind.DowryPaid);
        Assert.Equal($"{father.Id.Value}|{him.Id.Value}|{her.Id.Value}|{need}", dowry.Payload);
        Assert.Equal(need + 200, him.Wallet.Amount + her.Wallet.Amount); // a poupança deles fica
        Assert.Equal(before, Coins(world));
    }

    [Fact]
    public void The_servant_moves_in_eats_there_is_bound_for_a_year_and_goes_home_with_the_wage()
    {
        var world = World();
        var homes = Homes(world);
        var youth = Person(world, Sex.Female, 17, homes[0]);
        var head = world.FindNpc(homes[1].Head)!;
        head.CreditWallet(new Money(50_000));
        var sink = new Sink();
        ServiceSystem.Begin(world, Ctx(world, sink), youth, homes[1], head);

        Assert.Equal(homes[1].Id, youth.Household);
        Assert.Contains(youth.Id, homes[1].Members);
        Assert.DoesNotContain(youth.Id, homes[0].Members);
        long before = Coins(world);
        world.CurrentDate = world.CurrentDate.AddYears(1);
        ServiceSystem.End(world, Ctx(world, sink), youth, "voltou");

        Assert.Null(youth.Service);
        Assert.Equal(homes[0].Id, youth.Household);
        Assert.True(youth.Wallet.Amount > 0, "a casa pagou a soldada do ano");
        Assert.Equal(before, Coins(world));
        Assert.Equal([WorldEventKind.ServiceBegan, WorldEventKind.ServiceEnded], sink.Events.Select(e => e.Kind));
    }

    /// <summary>A casa de número 0 existe: "sem casa" é -1.</summary>
    [Fact]
    public void Who_comes_from_no_house_is_not_registered_as_coming_from_house_zero()
    {
        var world = World();
        var homes = Homes(world);
        var youth = Person(world, Sex.Female, 17, homes[0]);
        homes[0].RemoveMember(youth.Id);
        youth.LeaveHousehold(world.CurrentDate);
        var sink = new Sink();
        ServiceSystem.Begin(world, Ctx(world, sink), youth, homes[1], world.FindNpc(homes[1].Head)!);
        Assert.Equal("-1", sink.Events.Single(e => e.Kind == WorldEventKind.ServiceBegan).Payload.Split('|')[3]);
        homes[1].RemoveMember(youth.Id);
        youth.LeaveHousehold(world.CurrentDate);
        ServiceSystem.Close(world, Ctx(world, sink), youth, "partiu");
        Assert.Equal("-1", sink.Events.Single(e => e.Kind == WorldEventKind.ServiceEnded).Payload.Split('|')[1]);
    }

    [Fact]
    public void The_purse_of_the_servant_is_not_the_purse_of_the_house()
    {
        var world = World();
        var homes = Homes(world);
        var youth = Person(world, Sex.Male, 18, homes[0], coins: 700);
        long before = LivingWorld.Simulation.Cities.Streets.PavingDecision.MeansOf(world, homes[1].Id.Value);
        ServiceSystem.Begin(world, Ctx(world), youth, homes[1], world.FindNpc(homes[1].Head)!);
        Assert.Equal(before, LivingWorld.Simulation.Cities.Streets.PavingDecision.MeansOf(world, homes[1].Id.Value));
    }

    [Fact]
    public void When_the_last_master_of_the_house_dies_the_servant_goes_home_and_the_children_are_cared_for()
    {
        var world = World();
        var homes = Homes(world);
        var youth = Person(world, Sex.Female, 18, homes[0]);
        var host = homes[1];
        ServiceSystem.Begin(world, Ctx(world), youth, host, world.FindNpc(host.Head)!);
        var baby = Person(world, Sex.Male, 2, host);
        foreach (var id in host.Members.ToList())
            if (world.FindNpc(id) is { IsAlive: true, Service: null } m && m.AgeYears(world.CurrentDate) > 14)
                LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, Ctx(world), m, WorldEventKind.Death);

        Assert.Null(youth.Service);
        Assert.Equal(homes[0].Id, youth.Household);
        Assert.NotNull(baby.Household);
        Assert.NotEqual(youth.Household, baby.Household == homes[0].Id ? null : baby.Household);
    }

    [Fact]
    public void Who_marries_leaves_service_from_the_parents_home_without_the_pantry_of_the_host()
    {
        var world = World();
        var homes = Homes(world);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var youth = Person(world, Sex.Female, 25, homes[0], coins: 3_000, job: true);
        var him = Person(world, Sex.Male, 27, homes[2], coins: 3_000, job: true);
        ServiceSystem.Begin(world, Ctx(world), youth, homes[1], world.FindNpc(homes[1].Head)!);
        long pantry = homes[1].Stock.GetValueOrDefault(food);

        MarriageSystem.Marry(world, Ctx(world), youth, him);

        Assert.Null(youth.Service);
        Assert.Equal(him.Household, youth.Household);
        Assert.Equal(pantry, homes[1].Stock.GetValueOrDefault(food));
    }

    [Fact]
    public void The_contract_forbids_courting_until_the_year_is_over()
    {
        var world = World();
        var homes = Homes(world);
        world.CurrentDate = world.CurrentDate.AddYears(1);
        var youth = Person(world, Sex.Female, 25, homes[0]);
        Assert.True(CourtshipSystem.MayCourt(youth, world, world.CurrentDate));
        ServiceSystem.Begin(world, Ctx(world), youth, homes[1], world.FindNpc(homes[1].Head)!);
        Assert.False(CourtshipSystem.MayCourt(youth, world, world.CurrentDate));
        Assert.True(CourtshipSystem.MayCourt(youth, world, world.CurrentDate.AddYears(1)));
    }

    /// <summary>A feira de contratar sobre a mesma vila, com jovens sem trabalho em casas cheias e casas com moeda.</summary>
    private static (WorldState World, Sink Sink) Fair(bool off, Action<WorldState>? before = null)
    {
        var world = World(off: off);
        var homes = Homes(world);
        foreach (var home in homes) world.FindNpc(home.Head)!.CreditWallet(new Money(50_000));
        for (int i = 0; i < 12; i++) Person(world, i % 2 == 0 ? Sex.Female : Sex.Male, 16 + i % 5, homes[i % 3]);
        world.CurrentDate = world.CurrentDate.AddYears(1);
        before?.Invoke(world);
        var sink = new Sink();
        new ServiceSystem().Tick(world, Ctx(world, sink));
        return (world, sink);
    }

    [Fact]
    public void Once_a_year_the_idle_young_of_full_houses_go_to_serve_where_hands_are_missing()
    {
        var (world, sink) = Fair(off: false);
        var began = sink.Events.Where(e => e.Kind == WorldEventKind.ServiceBegan).ToList();
        Assert.True(began.Count >= 3, $"{began.Count} foram servir");
        Assert.Equal(began.Count, world.Npcs.Count(n => n.Service is not null));
        Assert.All(world.Npcs.Where(n => n.Service is not null), n => Assert.NotEqual(n.Service!.Origin, n.Household!.Value.Value));
        Assert.Equal(WorldSnapshot.Serialize(world), WorldSnapshot.Serialize(Fair(off: false).World)); // determinístico
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.Serialize(world), WorldSnapshot.Serialize(reopened));
    }

    /// <summary>Onde há criado costuma haver mais de um (Laslett: perto de 2 por casa que tem): a casa de muita precisão toma quantos sustenta, até
    /// o limite do costume; a de pouca, um só, também no ano seguinte.</summary>
    [Fact]
    public void The_house_in_great_need_takes_several_servants_and_the_one_in_little_need_only_one()
    {
        var world = World(new MarriageCustom { Service = new ServiceCustom { Leaning = 1, MaxPerHouse = 3 } });
        int childMax = world.LifeStageRules.ChildMaxAge;
        int Kids(Household h) => h.Members.Count(id => world.FindNpc(id)!.AgeYears(world.CurrentDate) <= childMax);
        var plain = Homes(world).Where(h => h.Dwelling is not null && !world.Workplaces.Any(w => w.Owner == h.Head)
            && h.Members.All(id => world.FindNpc(id) is { } m && (id == h.Head || world.FindNpc(h.Head)!.Spouse == id || m.AgeYears(world.CurrentDate) <= childMax))).ToList();
        var little = plain.First(h => Kids(h) <= 1 && h.Members.All(id => world.LifeStageRules.LifeStageOf(world.FindNpc(id)!.AgeYears(world.CurrentDate) + 2) != LivingWorld.Domain.Population.Body.LifeStage.Elder));
        var great = plain.First(h => h.Id != little.Id);
        while (Kids(little) < 1) Person(world, Sex.Male, 4, little);
        while (Kids(great) < 3) Person(world, Sex.Male, 4, great);
        foreach (var home in new[] { little, great }) world.FindNpc(home.Head)!.CreditWallet(new Money(500_000));
        var full = Homes(world).First(h => h.Id != little.Id && h.Id != great.Id);
        for (int i = 0; i < 40; i++) Person(world, i % 2 == 0 ? Sex.Female : Sex.Male, 15 + i % 4, full);
        int Serving(Household h) => h.Members.Count(id => world.FindNpc(id) is { IsAlive: true, Service: not null });

        for (int year = 0; year < 2; year++)
        {
            world.CurrentDate = world.CurrentDate.AddYears(1);
            new ServiceSystem().Tick(world, Ctx(world));
            Assert.Equal((3, 1), (Serving(great), Serving(little)));
        }
    }

    private static void Jail(WorldState world, Npc npc) => LivingWorld.Simulation.Crime.CourtCustody.Put(
        world, npc, LivingWorld.Simulation.Crime.CustodyKind.Sentence, 0, npc.CurrentLocation, null, world.CurrentDate.TotalHours);

    /// <summary>Quem sai de casa procura a de um parente: a de quem serve é a do patrão, e não conta.</summary>
    [Fact]
    public void The_masters_house_is_not_a_kin_home()
    {
        var world = World();
        var homes = Homes(world);
        var mother = Person(world, Sex.Female, 50, homes[0]);
        var one = Person(world, Sex.Male, 20, homes[0], mother: mother.Id);
        var other = Person(world, Sex.Male, 22, homes[1], mother: mother.Id);
        Assert.Equal([homes[0].Id, homes[1].Id], UnionDissolution.KinHomes(world, one).Select(h => h.Id));
        long now = world.CurrentDate.TotalHours;
        other.SetService(new ServiceState(homes[0].Id.Value, now, now, now));
        Assert.Equal([homes[0].Id], UnionDissolution.KinHomes(world, one).Select(h => h.Id));
        mother.SetService(new ServiceState(0, now, now, now));
        Assert.Empty(UnionDissolution.KinHomes(world, one));
    }

    [Fact]
    public void Who_is_held_neither_goes_to_serve_nor_takes_a_servant()
    {
        var (free, began) = Fair(off: false);
        var sent = free.Npcs.First(n => n.Service is not null);
        var host = began.Events.First(e => e.Kind == WorldEventKind.ServiceBegan).Payload.Split('|');

        var (world, _) = Fair(off: false, before: w => Jail(w, w.FindNpc(sent.Id)!));
        Assert.Null(world.FindNpc(sent.Id)!.Service);

        (world, _) = Fair(off: false, before: w => Jail(w, w.FindNpc(new NpcId(long.Parse(host[1])))!));
        Assert.Contains(world.Npcs, n => n.Service is not null); // as outras casas tomaram os seus
        Assert.DoesNotContain(world.Npcs, n => n.Service is not null && n.Household!.Value.Value == long.Parse(host[2]));
    }

    /// <summary>#173: a criança acolhida só até o pai ou a mãe sair da prisão fica onde os seus a buscam.</summary>
    [Fact]
    public void Who_waits_for_a_parent_in_prison_does_not_go_to_serve()
    {
        var sent = Fair(off: false).World.Npcs.First(n => n.Service is not null);
        var (world, _) = Fair(off: false, before: w =>
        {
            var parent = w.Npcs.First(n => n.IsAlive && n.Id != sent.Id && n.Household != sent.Household);
            Jail(w, parent);
            w.Crime!.Court!.Wards = [new LivingWorld.Simulation.Crime.Ward { Child = sent.Id.Value, Held = parent.Id.Value, Home = w.FindNpc(sent.Id)!.Household!.Value.Value }];
        });
        Assert.Null(world.FindNpc(sent.Id)!.Service);
        Assert.Contains(world.Npcs, n => n.Service is not null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_months_a_servant_spends_held_earn_no_wage(bool held)
    {
        var world = World();
        var homes = Homes(world);
        var youth = Person(world, Sex.Male, 18, homes[0]);
        world.FindNpc(homes[1].Head)!.CreditWallet(new Money(50_000));
        ServiceSystem.Begin(world, Ctx(world), youth, homes[1], world.FindNpc(homes[1].Head)!);
        if (held) Jail(world, youth);
        for (int month = 0; month < 3; month++)
        {
            world.CurrentDate = world.CurrentDate.AddDays(world.Calendar.DaysPerMonth);
            new ServiceSystem().Tick(world, Ctx(world));
        }
        ServiceSystem.End(world, Ctx(world), youth, "voltou");
        Assert.Equal(!held, youth.Wallet.Amount > 0);
    }

    [Fact]
    public void A_culture_without_service_reopens_without_service()
    {
        var world = World(new MarriageCustom { Service = null });
        string json = WorldSnapshot.Serialize(world);
        var reopened = WorldSnapshot.Deserialize(json);

        Assert.Null(reopened.FamilyRules.Marriage!.Common.Service);
        Assert.Equal(json, WorldSnapshot.Serialize(reopened));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        Assert.Null(PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)).FamilyRules.Marriage!.Common.Service);
    }

    [Fact]
    public void The_character_of_a_player_is_not_sent_to_serve_even_while_nobody_drives_it()
    {
        var (world, _) = Fair(off: false);
        var sent = world.Npcs.First(n => n.Service is not null).Id;
        var (again, sink) = Fair(off: false, before: w => w.FindNpc(sent)!.MarkPlayerCharacter("jogador"));

        Assert.Null(again.FindNpc(sent)!.ControllerId);
        Assert.Null(again.FindNpc(sent)!.Service);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.ServiceBegan); // os outros foram
    }

    [Fact]
    public void Who_dies_serving_gets_the_wages_settled_and_serves_no_more()
    {
        var world = World();
        var homes = Homes(world);
        var youth = Person(world, Sex.Male, 18, homes[0]);
        world.FindNpc(homes[1].Head)!.CreditWallet(new Money(50_000));
        ServiceSystem.Begin(world, Ctx(world), youth, homes[1], world.FindNpc(homes[1].Head)!);
        var sink = new Sink();
        LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, Ctx(world, sink), youth, WorldEventKind.Death);

        Assert.Null(youth.Service);
        Assert.EndsWith("|morte", Assert.Single(sink.Events, e => e.Kind == WorldEventKind.ServiceEnded).Payload);
    }

    [Fact]
    public void Off_leaves_no_trace_in_the_world()
    {
        var (world, sink) = Fair(off: true);
        Assert.Empty(sink.Events);
        string json = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain("\"Marriage\":", json);
        Assert.DoesNotContain("\"Service\":", json);
    }

    [Theory]
    [InlineData("""{"Marriage": {"Common": {"UsualAgeWomen": 99}}}""", "Marriage.Common.UsualAgeWomen")]
    [InlineData("""{"Marriage": {"Common": {"Service": {"Leaning": 2}}}}""", "Marriage.Common.Service.Leaning")]
    [InlineData("""{"Marriage": {"Cultures": [{"Culture": 1}, {"Culture": 1}]}}""", "cultura 1 repetida")]
    [InlineData("""{"Marriage": {"Cultures": [{"Culture": 3, "DowryShare": -1}]}}""", "Marriage.Cultures[3].DowryShare")]
    [InlineData("""{"Marriage": {"Usual": 3}}""", "Marriage.Usual")]
    [InlineData("""{"Marriage": {"Common": {"Age": 3}}}""", "Age")]
    [InlineData("""{"Marriage": {"Enabled": "sim"}}""", "Marriage.Enabled")]
    [InlineData("""{"Marriage": 3}""", "Marriage")]
    public void A_bad_block_is_refused_naming_the_field(string json, string field)
    {
        var result = MarriageScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules);
        Assert.False(result.IsSuccess);
        Assert.Contains(field, result.Error!);
    }

    [Fact]
    public void The_scenario_declares_the_custom_of_each_culture_or_none()
    {
        Assert.Null(ScenarioRunner.DefaultFamilyRules.Marriage); // a vila de código também não
        var rules = ScenarioRunner.LateMarriageFamilyRules;
        Assert.NotNull(rules.Marriage);
        Assert.Null(MarriageScenarioBlock.Apply("{}", rules).Value!.Marriage); // costume é de cada época: ninguém o herda sem declarar
        Assert.Null(MarriageScenarioBlock.Apply("""{"Marriage": {"Enabled": false}}""", rules).Value!.Marriage);
        var custom = MarriageScenarioBlock.Apply(
            """{"Marriage": {"Common": {"UsualAgeWomen": 20}, "Cultures": [{"Culture": 2, "OwnHome": false, "Service": null}]}}""", rules).Value!.Marriage!;
        Assert.Equal(20, custom.Of(1).UsualAgeWomen);
        Assert.NotNull(custom.Of(1).Service);
        Assert.False(custom.Of(2).OwnHome);
        Assert.Null(custom.Of(2).Service);
    }
}
