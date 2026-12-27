using LivingWorld.Domain.Cognition;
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

/// <summary>AD-136: a união que pode acabar — parentesco, luto, dote, desgaste, caso, separação e quem fica com quem.</summary>
public class UnionLifeTests
{
    private static readonly WorldCalendar Calendar = ScenarioRunner.DefaultCalendar;
    private static readonly Personality Mid = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static WorldState World(UnionRules? unions = null)
    {
        var family = ScenarioRunner.DefaultFamilyRules with { Unions = unions ?? UnionRules.Medieval };
        if (family.Kin is { } kin) family = family with { Kin = kin with { AffairPerYear = family.Unions.AffairPerYear } }; // #173: a taxa do bloco vale no lugar da das uniões, e aqui se mede a das uniões
        var world = new WorldState(
            Calendar, 7, ScenarioRunner.DefaultMap(7), ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, economyRules: ScenarioRunner.DefaultEconomyRules, familyRules: family);
        world.CurrentDate = WorldDate.Epoch(Calendar).AddYears(80);
        return world;
    }

    private static long _next = 1;

    private static Npc Person(WorldState world, Sex sex, int age, Npc? mother = null, Npc? father = null, Personality? p = null)
    {
        var id = new NpcId(_next++);
        var npc = new Npc(id, $"n{id.Value}", sex, world.CurrentDate.AddYears(-age), new CultureId(1), new CellCoord(0, 0),
            mother?.Id, father?.Id, household: null, health: 100, personality: p ?? Mid, profession: new ProfessionType(1),
            currentLocation: new CellCoord(0, 0));
        world.AddNpc(npc);
        return npc;
    }

    private static Household Home(WorldState world, params Npc[] members)
    {
        var home = new Household(world.NextHouseholdIdAndAdvance(), new CellCoord(0, 0), members[0].Id, members.Select(m => m.Id).ToList(),
            new Dictionary<ResourceType, long> { [new ResourceType(1)] = 120, [new ResourceType(2)] = 60 });
        world.AddHousehold(home);
        foreach (var m in members) m.JoinHousehold(home.Id);
        return home;
    }

    private static void Wed(Npc a, Npc b)
    {
        a.Marry(b.Id);
        b.Marry(a.Id);
        a.SetUnion(new UnionState(Unions: 1));
        b.SetUnion(new UnionState(Unions: 1));
    }

    private static TickContext Ctx(WorldState world, Sink? sink = null) => new(world, world.Rng, world.Scheduler, sink);

    [Fact]
    public void Relatedness_follows_the_genealogy_from_siblings_to_cousins()
    {
        var world = World();
        var gm = Person(world, Sex.Female, 70);
        var gf = Person(world, Sex.Male, 72);
        var auntMother = Person(world, Sex.Female, 45, gm, gf);
        var uncleFather = Person(world, Sex.Male, 47, gm, gf);
        var inLawA = Person(world, Sex.Male, 46);
        var inLawB = Person(world, Sex.Female, 44);
        var cousin1 = Person(world, Sex.Female, 20, auntMother, inLawA);
        var cousin2 = Person(world, Sex.Male, 21, inLawB, uncleFather);
        var sibling = Person(world, Sex.Male, 18, auntMother, inLawA);
        var halfSibling = Person(world, Sex.Male, 16, auntMother, Person(world, Sex.Male, 50));

        Assert.Equal(
            [0.5, 0.5, 0.25, 0.25, 0.125, 0.0],
            new[]
            {
                Kinship.Relatedness(world, cousin1, auntMother, 3), Kinship.Relatedness(world, cousin1, sibling, 3),
                Kinship.Relatedness(world, cousin1, halfSibling, 3), Kinship.Relatedness(world, cousin1, uncleFather, 3),
                Kinship.Relatedness(world, cousin1, cousin2, 3), Kinship.Relatedness(world, cousin1, inLawB, 3),
            });
    }

    [Fact]
    public void Courtship_rejects_first_cousins_under_the_medieval_taboo_but_not_under_the_old_rule()
    {
        bool Rejected(UnionRules rules)
        {
            var world = World(rules);
            var gm = Person(world, Sex.Female, 70);
            var gf = Person(world, Sex.Male, 72);
            var m = Person(world, Sex.Female, 45, gm, gf);
            var f = Person(world, Sex.Male, 47, gm, gf);
            var a = Person(world, Sex.Female, 20, m, Person(world, Sex.Male, 46));
            var b = Person(world, Sex.Male, 22, Person(world, Sex.Female, 44), f);
            return CourtshipSystem.Reject(world, a, b, world.CurrentDate, world.PopulationRules, null) == CourtshipRejectionReason.Incesto;
        }

        Assert.Equal((true, false), (Rejected(UnionRules.Medieval), Rejected(UnionRules.Disabled)));
    }

    [Fact]
    public void Preference_is_individual_the_sick_want_the_healthy_more_than_the_reverse()
    {
        var world = World();
        var healthy = Person(world, Sex.Female, 22);
        var sick = Person(world, Sex.Male, 24);
        sick.SetHealth(20);
        var rules = world.FamilyRules;
        Assert.True(CourtshipSystem.Preference(sick, healthy, null, rules, world.PopulationRules, world.CurrentDate)
            > CourtshipSystem.Preference(healthy, sick, null, rules, world.PopulationRules, world.CurrentDate));
    }

    [Fact]
    public void Marriage_creates_no_food_the_couple_brings_what_each_one_had()
    {
        var world = World();
        var bride = Person(world, Sex.Female, 20);
        var groom = Person(world, Sex.Male, 23);
        var brideParent = Person(world, Sex.Female, 45);
        Home(world, bride, brideParent);
        Home(world, groom);
        long Total() => world.Households.Sum(h => h.Stock.Values.Sum());
        long before = Total();

        MarriageSystem.Marry(world, Ctx(world), bride, groom);

        Assert.Equal(before, Total());
    }

    [Fact]
    public void A_widow_waits_out_the_mourning_before_courting_again()
    {
        bool CourtsAfter(int months)
        {
            var world = World();
            var widow = Person(world, Sex.Female, 30);
            var late = Person(world, Sex.Male, 33);
            var suitor = Person(world, Sex.Male, 31);
            Home(world, widow);
            Home(world, suitor);
            Wed(widow, late);
            late.Die(world.CurrentDate);
            world.AliveNpcIndex.OnDied(late);
            world.CurrentDate = world.CurrentDate.AddHours((long)months * Calendar.HoursPerMonth);
            var sink = new Sink();
            new CourtshipSystem().Tick(world, Ctx(world, sink));
            return widow.CourtingWith is not null || sink.Events.Any(e => e.Kind == WorldEventKind.CourtshipRejected);
        }

        Assert.Equal((false, true), (CourtsAfter(2), CourtsAfter(UnionRules.Medieval.WidowMourningMonths + 1)));
    }

    [Fact]
    public void Separation_splits_the_children_by_age_and_sends_the_leaver_to_his_parents()
    {
        var world = World(UnionRules.Medieval with { OlderChildrenToFather = 1.0 });
        var grandma = Person(world, Sex.Female, 60);
        var husband = Person(world, Sex.Male, 35, grandma);
        var wife = Person(world, Sex.Female, 32);
        var toddler = Person(world, Sex.Female, 3, wife, husband);
        var boy = Person(world, Sex.Male, 10, wife, husband);
        var grandmaHome = Home(world, grandma);
        var home = Home(world, wife, husband, toddler, boy);
        Wed(husband, wife);
        var sink = new Sink();

        UnionDissolution.Separate(world, Ctx(world, sink), husband, wife, UnionEndMode.Separation);

        Assert.Equal(
            (grandmaHome.Id, grandmaHome.Id, home.Id, (NpcId?)null, (NpcId?)null, true),
            (husband.Household, boy.Household, toddler.Household, husband.Spouse, wife.Spouse,
                sink.Events.Any(e => e.Kind == WorldEventKind.UnionEnded)));
    }

    /// <summary>AD-165: quem sai leva o filho pequeno e uma parte da despensa; o pai que ficou com a casa manda, no mês, comida
    /// da despensa dele e moeda da carteira até cobrir o mês da casa do filho, sem criar nada e sem descer abaixo da própria
    /// reserva. Sem a regra (0, antes do AD-165) e no abandono, nada vai.</summary>
    [Theory]
    [InlineData(12, UnionEndMode.Separation, true)]
    [InlineData(0, UnionEndMode.Separation, false)]
    [InlineData(12, UnionEndMode.Abandonment, false)]
    public void After_a_separation_the_parent_without_the_small_child_supports_its_house(int untilAge, UnionEndMode mode, bool paid)
    {
        var world = World(UnionRules.Medieval with { SupportChildUntilAge = untilAge });
        var husband = Person(world, Sex.Male, 35);
        var wife = Person(world, Sex.Female, 32);
        var toddler = Person(world, Sex.Female, 3, wife, husband);
        var home = Home(world, husband, wife, toddler);
        home.Withdraw(new ResourceType(1), 120); // a casa do casal estava vazia: quem sai não leva nada
        home.Withdraw(new ResourceType(2), 60);
        Wed(husband, wife);
        var sink = new Sink();
        var ctx = Ctx(world, sink);
        // a mulher sai com a filha pequena (no abandono quem foge é ela, sozinha); o marido fica com a casa e colhe depois
        UnionDissolution.Separate(world, ctx, wife, husband, mode);
        home.Deposit(new ResourceType(1), 400);
        husband.CreditWallet(new Money(500));
        var carerHome = world.FindHousehold(wife.Household!.Value)!;
        long Food(Household h) => h.Stock.GetValueOrDefault(new ResourceType(1));
        long totalFood = Food(home) + Food(carerHome), totalCoin = husband.Wallet.Amount + wife.Wallet.Amount;
        long carerFood = Food(carerHome), carerCoin = wife.Wallet.Amount;

        bool sent = SeparationSupport.Pay(world, ctx, husband);

        Assert.Equal(paid, sent);
        Assert.Equal(paid, Food(carerHome) > carerFood || wife.Wallet.Amount > carerCoin);
        Assert.Equal(totalFood, Food(home) + Food(carerHome)); // nada é criado
        Assert.Equal(totalCoin, husband.Wallet.Amount + wife.Wallet.Amount);
        Assert.True(Food(home) >= world.FamilyRules.Unions.SupportReserveDays); // a reserva de quem manda fica
        Assert.Equal(paid, sink.Events.Any(e => e.Kind == WorldEventKind.SupportPaid));
        Assert.False(SeparationSupport.Pay(world, ctx, wife)); // quem cria o filho não deve sustento a si mesma
    }

    /// <summary>#165: a moeda do avô que mora com a criança dispensa o sustento; com ele preso, ela não compra o pão da casa e o pai paga.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_coin_of_a_prisoner_in_the_childs_home_does_not_spare_the_support(bool jailed)
    {
        var world = World(UnionRules.Medieval with { SupportChildUntilAge = 12 });
        var husband = Person(world, Sex.Male, 35);
        var wife = Person(world, Sex.Female, 32);
        var home = Home(world, husband, wife, Person(world, Sex.Female, 3, wife, husband));
        home.Withdraw(new ResourceType(1), 120); // quem sai não leva nada
        home.Withdraw(new ResourceType(2), 60);
        Wed(husband, wife);
        var ctx = Ctx(world, new Sink());
        UnionDissolution.Separate(world, ctx, wife, husband, UnionEndMode.Separation);
        home.Deposit(new ResourceType(1), 400);
        husband.CreditWallet(new Money(500));
        var grandfather = Person(world, Sex.Male, 62);
        grandfather.CreditWallet(new Money(50_000));
        var carerHome = world.FindHousehold(wife.Household!.Value)!;
        carerHome.AddMember(grandfather.Id);
        grandfather.JoinHousehold(carerHome.Id);
        if (world.Crime is null) world.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        if (jailed) LivingWorld.Simulation.Crime.CourtCustody.Put(world, grandfather, LivingWorld.Simulation.Crime.CustodyKind.Sentence, 0, grandfather.CurrentLocation, null, world.CurrentDate.TotalHours);

        Assert.Equal(jailed, SeparationSupport.Pay(world, ctx, husband));
    }

    [Fact]
    public void After_a_separation_the_person_courts_again_only_when_the_norm_allows()
    {
        bool CourtsAYearLater(int waitYears)
        {
            var world = World(UnionRules.Medieval with { RemarryYearsAfterSeparation = waitYears });
            var husband = Person(world, Sex.Male, 35);
            var wife = Person(world, Sex.Female, 32);
            Home(world, wife, husband);
            Wed(husband, wife);
            UnionDissolution.Separate(world, Ctx(world), husband, wife, UnionEndMode.Separation);
            var suitor = Person(world, Sex.Male, 30);
            Home(world, suitor);
            world.CurrentDate = world.CurrentDate.AddYears(1);
            var sink = new Sink();
            new CourtshipSystem().Tick(world, Ctx(world, sink));
            return wife.CourtingWith is not null
                || sink.Events.Any(e => e.Kind == WorldEventKind.CourtshipRejected && e.Payload.EndsWith($"|{wife.Id.Value}"));
        }

        Assert.Equal((false, true), (CourtsAYearLater(5), CourtsAYearLater(0)));
    }

    [Fact]
    public void A_wife_with_an_affair_conceives_from_the_lover_in_the_paternity_share()
    {
        var world = World(UnionRules.Medieval with { AffairPaternityShare = 1.0 });
        var wife = Person(world, Sex.Female, 28);
        var husband = Person(world, Sex.Male, 30);
        var lover = Person(world, Sex.Male, 29);
        Wed(wife, husband);
        Assert.Same(husband, UnionSystem.BiologicalFather(world, Ctx(world), wife, husband));
        wife.SetUnion(wife.Union! with { AffairWith = lover.Id.Value });
        lover.SetUnion(new UnionState(AffairWith: wife.Id.Value));
        Assert.Same(lover, UnionSystem.BiologicalFather(world, Ctx(world), wife, husband));
    }

    [Fact]
    public void Discovered_affair_is_a_betrayal_the_betrayed_trusts_less_and_resents_more()
    {
        var world = World(UnionRules.Medieval with { DiscoveryPerMonth = 1.0, AdulterySeparation = 0, ViolenceChance = 0 });
        var wife = Person(world, Sex.Female, 28);
        var husband = Person(world, Sex.Male, 30);
        var lover = Person(world, Sex.Female, 27);
        Home(world, wife, husband);
        Home(world, lover);
        Wed(wife, husband);
        husband.SetUnion(husband.Union! with { AffairWith = lover.Id.Value });
        lover.SetUnion(new UnionState(AffairWith: husband.Id.Value));
        var trust = world.GetOrCreateRelationship(new RelationshipKey(wife.Id, husband.Id), 0);
        trust.CopyAxesFrom(Relationship.FromAxes(60, 60, 60, 0, 0));
        var sink = new Sink();

        new UnionSystem().Tick(world, Ctx(world, sink));

        Assert.Equal((true, true, true, (long?)null),
            (trust.Trust < 60, wife.Union!.Grievance >= UnionRules.Medieval.BetrayalGrievance * 0.5,
                sink.Events.Any(e => e.Kind == WorldEventKind.AffairDiscovered && e.Payload.EndsWith("|perdao")),
                husband.Union!.AffairWith));
    }

    [Fact]
    public void Penury_wears_the_couple_down_and_cools_their_affection()
    {
        double AffectionAfter(bool poor)
        {
            var world = World();
            var a = Person(world, Sex.Female, 28);
            var b = Person(world, Sex.Male, 30);
            var home = Home(world, a, b);
            if (poor) home.Withdraw(new ResourceType(1), 120);
            Wed(a, b);
            var rel = world.GetOrCreateRelationship(new RelationshipKey(a.Id, b.Id), 0);
            rel.CopyAxesFrom(Relationship.FromAxes(70, 70, 50, 0, 0));
            var system = new UnionSystem();
            for (int m = 0; m < 24; m++)
            {
                world.CurrentDate = world.CurrentDate.AddHours(Calendar.HoursPerMonth);
                system.Tick(world, Ctx(world));
            }
            return rel.Affection;
        }

        Assert.True(AffectionAfter(poor: true) < AffectionAfter(poor: false));
    }

    [Fact]
    public void Couples_who_stopped_loving_each_other_separate_only_while_unions_can_end()
    {
        int Separations(UnionRules rules)
        {
            var world = World(rules with { SeparationPerYear = 6 });
            var sink = new Sink();
            for (int i = 0; i < 20; i++)
            {
                var a = Person(world, Sex.Female, 28);
                var b = Person(world, Sex.Male, 30);
                Home(world, a, b);
                Wed(a, b);
                world.GetOrCreateRelationship(new RelationshipKey(a.Id, b.Id), 0);
                world.GetOrCreateRelationship(new RelationshipKey(b.Id, a.Id), 0);
            }
            var system = new UnionSystem();
            for (int m = 0; m < 12; m++)
            {
                world.CurrentDate = world.CurrentDate.AddHours(Calendar.HoursPerMonth);
                system.Tick(world, Ctx(world, sink));
            }
            return sink.Events.Count(e => e.Kind == WorldEventKind.UnionEnded);
        }

        Assert.Equal((true, 0), (Separations(UnionRules.Medieval) > 0, Separations(UnionRules.Disabled with { SeparationPerYear = 6 })));
    }

    /// <summary>#923: quem é conduzido não corteja nem é cortejado pelo motor.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void A_conducted_single_neither_courts_nor_is_courted(int conducted)
    {
        var world = World();
        var pair = new[] { Person(world, Sex.Female, 25), Person(world, Sex.Male, 27) };
        foreach (var p in pair) Home(world, p);
        if (conducted >= 0) Assert.True(pair[conducted].Incarnate("alan").IsSuccess);
        var sink = new Sink();

        new CourtshipSystem().Tick(world, Ctx(world, sink));

        bool courted = pair[0].CourtingWith is not null || sink.Events.Any(e => e.Kind is WorldEventKind.CourtshipStarted or WorldEventKind.CourtshipRejected);
        Assert.Equal(conducted < 0, courted);
    }

    /// <summary>#923: o jogador assumiu quem já namorava: o casamento marcado espera, e acontece quando o corpo é solto.</summary>
    [Fact]
    public void The_wedding_of_a_conducted_person_waits_until_the_player_lets_go()
    {
        var world = World();
        var bride = Person(world, Sex.Female, 20);
        var groom = Person(world, Sex.Male, 23);
        Home(world, bride);
        Home(world, groom);
        bride.StartCourtship(groom.Id);
        groom.StartCourtship(bride.Id);
        Assert.True(groom.Incarnate("alan").IsSuccess);
        var ctx = Ctx(world);
        var due = ctx.ScheduleEvent(ctx.CurrentTick, CourtshipSystem.SystemName, $"{bride.Id.Value}|{groom.Id.Value}");

        new CourtshipSystem().HandleEvent(world, ctx, due);

        Assert.Equal(((NpcId?)null, (NpcId?)groom.Id), (bride.Spouse, bride.CourtingWith));
        var again = Assert.Single(world.Scheduler.Snapshot(), e => e.Id != due.Id && e.Payload!.StartsWith(due.Payload!, StringComparison.Ordinal));
        groom.ReleaseController();
        new CourtshipSystem().HandleEvent(world, ctx, again);
        Assert.Equal(((NpcId?)groom.Id, (NpcId?)bride.Id), (bride.Spouse, groom.Spouse));
    }

    /// <summary>#923: deixar o casamento é de quem conduz; o cônjuge que o motor decide ainda pode deixá-lo.</summary>
    [Fact]
    public void A_conducted_spouse_does_not_leave_but_can_be_left()
    {
        int Separations(params int[] conducted)
        {
            var world = World(UnionRules.Medieval with { SeparationPerYear = 6, AffairPerYear = 0 });
            var sink = new Sink();
            for (int i = 0; i < 20; i++)
            {
                var pair = new[] { Person(world, Sex.Female, 28), Person(world, Sex.Male, 30) };
                Home(world, pair);
                Wed(pair[0], pair[1]);
                foreach (int c in conducted) Assert.True(pair[c].Incarnate($"j{i}-{c}").IsSuccess);
            }
            for (int m = 0; m < 12; m++)
            {
                world.CurrentDate = world.CurrentDate.AddHours(Calendar.HoursPerMonth);
                new UnionSystem().Tick(world, Ctx(world, sink));
            }
            return sink.Events.Count(e => e.Kind == WorldEventKind.UnionEnded);
        }

        Assert.Equal((true, true, 0), (Separations() > 0, Separations(0) > 0, Separations(0, 1)));
    }

    /// <summary>#923: ter um caso, começando ou aceitando, é de quem conduz.</summary>
    [Theory]
    [InlineData("ninguém", true)]
    [InlineData("quem trai", false)]
    [InlineData("o amante", false)]
    public void A_conducted_person_neither_starts_nor_accepts_an_affair(string conducted, bool starts)
    {
        var fickle = Mid with { Impulsivity = 100, Loyalty = 0 };
        var world = World(UnionRules.Medieval with { AffairPerYear = 1_000, SeparationPerYear = 0 });
        var wife = Person(world, Sex.Female, 28);
        var husband = Person(world, Sex.Male, 30, p: fickle);
        var lover = Person(world, Sex.Female, 27, p: fickle);
        Home(world, wife, husband);
        Home(world, lover);
        Wed(wife, husband);
        foreach (var (from, to) in new[] { (husband, lover), (lover, husband) })
            world.GetOrCreateRelationship(new RelationshipKey(from.Id, to.Id), 0).CopyAxesFrom(Relationship.FromAxes(90, 90, 50, 0, 0));
        if (conducted == "quem trai") Assert.True(husband.Incarnate("alan").IsSuccess);
        if (conducted == "o amante") Assert.True(lover.Incarnate("alan").IsSuccess);

        new UnionSystem().Tick(world, Ctx(world));

        Assert.Equal(starts ? lover.Id.Value : (long?)null, husband.Union!.AffairWith);
    }

    /// <summary>#923: o traído conduzido sente a mágoa, mas bater e separar-se são dele.</summary>
    [Theory]
    [InlineData(false, "|violencia_separacao")]
    [InlineData(true, "|perdao")]
    public void A_conducted_betrayed_spouse_neither_strikes_nor_separates_on_their_own(bool conducted, string outcome)
    {
        var world = World(UnionRules.Medieval with { DiscoveryPerMonth = 1.0, AdulterySeparation = 100, ViolenceChance = 1_000, SeparationPerYear = 0 });
        var wife = Person(world, Sex.Female, 28);
        var husband = Person(world, Sex.Male, 30);
        var lover = Person(world, Sex.Female, 27);
        Home(world, wife, husband);
        Home(world, lover);
        Wed(wife, husband);
        husband.SetUnion(husband.Union! with { AffairWith = lover.Id.Value });
        lover.SetUnion(new UnionState(AffairWith: husband.Id.Value));
        if (conducted) Assert.True(wife.Incarnate("alan").IsSuccess);
        var sink = new Sink();

        new UnionSystem().Tick(world, Ctx(world, sink));

        Assert.EndsWith(outcome, Assert.Single(sink.Events, e => e.Kind == WorldEventKind.AffairDiscovered).Payload);
        Assert.Equal((conducted, conducted, conducted), (wife.Spouse == husband.Id, husband.Health == 100, wife.Union!.Grievance > 0)); // a separação zera a mágoa: só quem continua casada a guarda
    }

    /// <summary>#923: meses conduzido não empilham casamentos vencidos: há sempre um só marcado, à frente, e solto o corpo ele acontece dentro de um mês.</summary>
    [Fact]
    public void After_months_conducted_one_wedding_is_pending_and_it_happens_within_a_month_of_letting_go()
    {
        var world = World();
        var bride = Person(world, Sex.Female, 20);
        var groom = Person(world, Sex.Male, 23);
        Home(world, bride);
        Home(world, groom);
        bride.StartCourtship(groom.Id);
        groom.StartCourtship(bride.Id);
        world.GetOrCreateRelationship(new RelationshipKey(bride.Id, groom.Id), 0).CopyAxesFrom(Relationship.FromAxes(80, 80, 50, 0, 0)); // #1186: ama, e por isso espera
        Assert.True(groom.Incarnate("alan").IsSuccess);
        var ctx = Ctx(world);
        ctx.ScheduleEvent(ctx.CurrentTick + 240, CourtshipSystem.SystemName, $"{bride.Id.Value}|{groom.Id.Value}");
        var clock = new WorldClock([new CourtshipSystem()]);

        clock.Run(world, 5 * Calendar.HoursPerMonth);

        Assert.Null(bride.Spouse);
        var pending = Assert.Single(world.Scheduler.Snapshot(), e => e.SystemName == CourtshipSystem.SystemName);
        Assert.InRange(pending.TargetTick, world.CurrentDate.TotalHours, world.CurrentDate.TotalHours + Calendar.HoursPerMonth);
        groom.ReleaseController();
        Assert.Null(bride.Spouse); // soltar não casa ninguém na hora
        clock.Run(world, Calendar.HoursPerMonth);
        Assert.Equal((NpcId?)groom.Id, bride.Spouse);
        Assert.DoesNotContain(world.Scheduler.Snapshot(), e => e.SystemName == CourtshipSystem.SystemName);
    }

    /// <summary>#923: o noivo de quem um jogador conduz não fica preso para sempre: passados os meses do dado depois da data, desiste, triste, e volta a poder namorar.
    /// Com os dois conduzidos ninguém desiste por eles.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_fiance_of_a_conducted_person_waits_some_months_and_then_gives_up_in_sorrow(bool both)
    {
        var world = World(UnionRules.Medieval with { EngagementWaitMonthsValue = 3 });
        var bride = Person(world, Sex.Female, 20);
        var groom = Person(world, Sex.Male, 23);
        Home(world, bride);
        Home(world, groom);
        bride.StartCourtship(groom.Id);
        groom.StartCourtship(bride.Id);
        Assert.True(groom.Incarnate("alan").IsSuccess);
        world.GetOrCreateRelationship(new RelationshipKey(bride.Id, groom.Id), 0).CopyAxesFrom(Relationship.FromAxes(50, 50, 50, 0, 0)); // #1186: gosta o bastante para a espera ficar no centro da faixa
        if (both) Assert.True(bride.Incarnate("bia").IsSuccess);
        var ctx = Ctx(world);
        ctx.ScheduleEvent(ctx.CurrentTick + 24, CourtshipSystem.SystemName, $"{bride.Id.Value}|{groom.Id.Value}");
        var sink = new Sink();
        var clock = new WorldClock([new CourtshipSystem()], sink: sink);

        clock.Run(world, 2 * Calendar.HoursPerMonth);
        Assert.Equal((NpcId?)groom.Id, bride.CourtingWith); // ainda espera

        clock.Run(world, 2 * Calendar.HoursPerMonth);

        Assert.Equal(both ? ((NpcId?)groom.Id, (NpcId?)bride.Id) : (null, null), (bride.CourtingWith, groom.CourtingWith));
        Assert.Equal(both ? 0 : 1, sink.Events.Count(e => e.Kind == WorldEventKind.CourtshipRejected && e.Payload == $"SemResposta|{bride.Id.Value}|{groom.Id.Value}|{bride.Engagement?.Motive}"));
        Assert.Equal(!both, bride.Psyche?.Memories.Any(m => m.Kind == LifeEventKind.Separated && m.Other == groom.Id.Value) == true);
    }

    /// <summary>#923: a espera só existe com alguém conduzido. Dois noivos livres casam na data, com qualquer prazo no dado, e nenhum casamento fica remarcado.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(99)]
    public void Two_free_fiances_marry_on_the_date_whatever_the_waiting_months_say(int? months)
    {
        var world = World(UnionRules.Medieval with { EngagementWaitMonthsValue = months });
        var bride = Person(world, Sex.Female, 20);
        var groom = Person(world, Sex.Male, 23);
        Home(world, bride);
        Home(world, groom);
        bride.StartCourtship(groom.Id);
        groom.StartCourtship(bride.Id);
        var ctx = Ctx(world);
        ctx.ScheduleEvent(ctx.CurrentTick + 24, CourtshipSystem.SystemName, $"{bride.Id.Value}|{groom.Id.Value}");

        new WorldClock([new CourtshipSystem()]).Run(world, 48);

        Assert.Equal((NpcId?)groom.Id, bride.Spouse);
        Assert.DoesNotContain(world.Scheduler.Snapshot(), e => e.SystemName == CourtshipSystem.SystemName);
    }

    /// <summary>#923: sem o prazo no dado nada é gravado (o mundo salvo antes reabre com o hash que tinha); com ele, volta igual nas duas formas de gravar.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(3)]
    public void The_waiting_months_are_only_saved_when_the_data_declares_them(int? months)
    {
        var world = World(UnionRules.Medieval with { EngagementWaitMonthsValue = months });
        string json = WorldSnapshot.Serialize(world), hash = WorldSnapshot.CanonicalHash(world);

        Assert.Equal(months is not null, json.Contains("EngagementWaitMonths", StringComparison.OrdinalIgnoreCase));
        foreach (var reopened in new[] { WorldSnapshot.Deserialize(json), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)) })
        {
            Assert.Equal(months, reopened.FamilyRules.Unions.EngagementWaitMonthsValue);
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(reopened));
        }
    }

    /// <summary>#923: com os dois conduzidos ninguém está esperando: os meses do noivo só contam a partir de quando um dos dois é solto.</summary>
    [Fact]
    public void The_months_when_both_fiances_are_conducted_do_not_count_as_waiting()
    {
        var world = World(UnionRules.Medieval with { EngagementWaitMonthsValue = 3 });
        var bride = Person(world, Sex.Female, 20);
        var groom = Person(world, Sex.Male, 23);
        Home(world, bride);
        Home(world, groom);
        bride.StartCourtship(groom.Id);
        groom.StartCourtship(bride.Id);
        world.GetOrCreateRelationship(new RelationshipKey(bride.Id, groom.Id), 0).CopyAxesFrom(Relationship.FromAxes(50, 50, 50, 0, 0));
        Assert.True(groom.Incarnate("alan").IsSuccess);
        Assert.True(bride.Incarnate("bia").IsSuccess);
        var ctx = Ctx(world);
        ctx.ScheduleEvent(ctx.CurrentTick + 24, CourtshipSystem.SystemName, $"{bride.Id.Value}|{groom.Id.Value}");
        var clock = new WorldClock([new CourtshipSystem()]);

        clock.Run(world, 5 * Calendar.HoursPerMonth);
        bride.ReleaseController();
        clock.Run(world, 2 * Calendar.HoursPerMonth);
        Assert.Equal((NpcId?)groom.Id, bride.CourtingWith); // sete meses depois da data, mas só dois de espera

        clock.Run(world, 2 * Calendar.HoursPerMonth);
        Assert.Null(bride.CourtingWith);
    }

    /// <summary>#923: o encontro casual não escolhe quem é conduzido, e o amante conduzido não vira pai sozinho.</summary>
    [Fact]
    public void A_conducted_man_is_neither_the_casual_partner_nor_the_father_by_affair()
    {
        var world = World(UnionRules.Medieval with { AffairPaternityShare = 1.0 });
        var woman = Person(world, Sex.Female, 25);
        var favourite = Person(world, Sex.Male, 27);
        var second = Person(world, Sex.Male, 28);
        foreach (var (man, affection) in new[] { (favourite, 95), (second, 85) })
            foreach (var (from, to) in new[] { (woman, man), (man, woman) })
                world.GetOrCreateRelationship(new RelationshipKey(from.Id, to.Id), 0).CopyAxesFrom(Relationship.FromAxes(affection, affection, 50, 0, 0));
        Npc? Casual() => LivingWorld.Simulation.Population.Lifecycle.NatalitySystem.NonMaritalPartner(world, woman, IntimacyRules.Medieval, world.CurrentDate.TotalHours, out _);
        Assert.Same(favourite, Casual());
        woman.SetUnion(new UnionState(Unions: 1, AffairWith: favourite.Id.Value));
        favourite.SetUnion(new UnionState(AffairWith: woman.Id.Value));
        Assert.Same(favourite, UnionSystem.BiologicalFather(world, Ctx(world), woman, second));

        Assert.True(favourite.Incarnate("alan").IsSuccess);

        Assert.Same(second, UnionSystem.BiologicalFather(world, Ctx(world), woman, second));
        woman.SetUnion(null);
        favourite.SetUnion(null);
        Assert.Same(second, Casual());
        Assert.True(woman.Incarnate("bia").IsSuccess);
        Assert.Null(Casual());
    }
}
