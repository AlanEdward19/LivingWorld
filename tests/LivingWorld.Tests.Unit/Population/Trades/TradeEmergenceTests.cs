using LivingWorld.Domain.Economy;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Population.Trades;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Population.Trades;

/// <summary>#96: um ofício nasce da prática repetida que paga, e só dela. Cada braço de controle tira uma causa e nada nasce.</summary>
public class TradeEmergenceTests
{
    private const int Farm = 1, Forge = 2, Farming = 0, Smithing = 7;

    private static readonly EmergentTradeRules Rules = new() { MinMonths = 6, MinPractitioners = 3, RecognitionChancePm = 1000, ForgetAfterMonths = 3 };

    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent worldEvent) => Events.Add(worldEvent);
    }

    internal sealed record Setup(WorldState World, Workplace Shop, List<Npc> Smiths);

    /// <summary>Uma vila com <paramref name="smiths"/> ferreiros na forja, todos com a mesma habilidade no ofício e na lavoura.</summary>
    internal static Setup Village(int smiths = 4, double smithing = 60, double farming = 50, EmergentTradeRules? rules = null, ulong seed = 5,
        EconomyRules? economy = null, LivingWorld.Domain.Crime.TheftRules? theft = null)
    {
        var (world, _) = ScenarioRunner.Create(seed, initialPopulation: 40, economyRules: economy, theftRules: theft);
        world.UseTrades(null, rules ?? Rules);
        var shop = world.Workplaces.First(w => w.LocationType.Id == Forge);
        var people = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 20 and < 60).OrderBy(n => n.Id.Value).Take(smiths).ToList();
        foreach (var npc in world.Npcs) SetSkill(npc, Farming, npc.Profession.Id == Farm ? 40 : 0, Smithing, npc.Profession.Id == Forge ? 40 : 0);
        foreach (var npc in people)
        {
            npc.SwitchProfession(new ProfessionType(Forge));
            shop.Hire(npc.Id);
            npc.Hire(shop.Id);
            SetSkill(npc, Farming, farming, Smithing, smithing);
        }
        return new(world, shop, people);
    }

    private static void SetSkill(Npc npc, int a, double levelA, int b, double levelB)
    {
        npc.GainSkill(new SkillType(a), levelA - npc.Skills.Get(new SkillType(a)), 100);
        npc.GainSkill(new SkillType(b), levelB - npc.Skills.Get(new SkillType(b)), 100);
    }

    internal static List<WorldEvent> Months(WorldState world, int months)
    {
        var log = new Log();
        var system = new TradeEmergenceSystem(ScenarioRunner.DefaultSkillsRules);
        for (int i = 0; i < months; i++)
        {
            world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerMonth);
            system.Tick(world, new TickContext(world, world.Rng, world.Scheduler, log));
        }

        return log.Events;
    }

    [Fact]
    public void A_joined_practice_repeated_by_enough_people_becomes_a_trade_with_its_own_skill_place_and_wage()
    {
        var (world, _, smiths) = Village();
        long baseWage = world.EconomyRules.WageByProfession[Forge];
        Months(world, 5);
        Assert.Empty(world.TradeBook!.Trades); // cinco meses ainda não são ofício
        var events = Months(world, 1);

        var trade = Assert.Single(world.TradeBook.Trades);
        Assert.Equal((Forge, Forge, "0+7"), (trade.LocationTypeId!.Value, trade.FromProfessionId!.Value, string.Join('+', trade.Skills)));
        Assert.Contains(trade.ProfessionId, world.PopulationCatalog.ProfessionIds);
        Assert.Equal(Forge, world.EconomyCatalog.LocationTypeByProfession[trade.ProfessionId]);
        Assert.InRange(world.EconomyRules.WageByProfession[trade.ProfessionId], baseWage + 1, baseWage * 2);
        Assert.All(smiths, s => Assert.Equal(trade.ProfessionId, s.Profession.Id));
        Assert.All(smiths, s => Assert.Equal(60 + 0.35 * 50 * 0.4, s.Skills.Get(new SkillType(trade.SkillId)), 6)); // junta, não soma: rende mais do que só a forja
        Assert.Contains(events, e => e.Kind == WorldEventKind.TradeEmerged);
        Assert.Equal(new SkillType(trade.SkillId), world.SkillsFor(ScenarioRunner.DefaultSkillsRules).SkillByProfession[trade.ProfessionId]);
        var name = Assert.Single(world.Denominations!.Items);
        Assert.Equal(($"trade:{trade.ProfessionId}", smiths[0].Culture.Id, trade.FoundedTick), (name.Entity, name.Culture, name.Tick)); // já nasce com nome
    }

    [Theory]
    [InlineData(4, 60, 10)] // não domina a segunda habilidade
    [InlineData(4, 10, 50)] // não domina nem o próprio ofício
    [InlineData(2, 60, 50)] // gente de menos
    public void Without_its_cause_no_trade_is_born(int smiths, double smithing, double farming)
    {
        var (world, _, _) = Village(smiths, smithing, farming);
        Months(world, 24);
        Assert.Empty(world.TradeBook?.Trades ?? []);
        Assert.Equal([1, 2, 3], world.PopulationCatalog.ProfessionIds.Order());
    }

    [Fact]
    public void Unpaid_work_is_not_a_trade()
    {
        var (world, shop, _) = Village();
        shop.SetPayrollFailed(true);
        Months(world, 24);
        Assert.Empty(world.TradeBook?.Trades ?? []);
    }

    [Fact]
    public void Without_the_block_nothing_is_counted_and_nothing_is_written()
    {
        var (world, _, smiths) = Village();
        world.UseTrades(null, null);
        string before = WorldSnapshot.CanonicalHash(world);
        var date = world.CurrentDate;
        TradeWork.Note(world, smiths[0], TradeActivity.SiteWork, 100);
        Months(world, 24);
        world.CurrentDate = date;
        Assert.Equal((null, null, null, null), (world.Trades, world.EmergentTradeRules, world.TradeBook, world.Denominations));
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));
        Assert.Equal(1.0, TradeWork.Output(world, smiths[0], TradeActivity.SiteWork));
        Assert.Same(ScenarioRunner.DefaultSkillsRules, world.SkillsFor(ScenarioRunner.DefaultSkillsRules));
        string json = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain("TradeBook", json, StringComparison.Ordinal);
        Assert.DoesNotContain("EmergentTradeRules", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Ids_come_from_the_seed_of_the_world()
    {
        (int, int) Born(ulong seed)
        {
            var world = Village(seed: seed).World;
            Months(world, 6);
            var t = world.TradeBook!.Trades.Single();
            return (t.ProfessionId, t.SkillId);
        }

        Assert.Equal(Born(5), Born(5));
        Assert.NotEqual(Born(5), Born(6));
    }

    [Fact]
    public void A_trade_born_in_one_world_does_not_leak_into_the_shared_catalog_of_the_scenario()
    {
        Months(Village().World, 6);
        Assert.Equal([1, 2], ScenarioRunner.DefaultPopulationCatalog.ProfessionIds.Order());
        Assert.Equal([1, 2], ScenarioRunner.DefaultEconomyRules.WageByProfession.Keys.Order());
    }

    [Fact]
    public void Site_work_without_a_job_becomes_a_trade_that_makes_the_hours_yield_more()
    {
        var (world, _, _) = Village(smiths: 0);
        var crew = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 20 and < 60).Take(3).ToList();
        foreach (var npc in crew) npc.Fire();
        for (int month = 0; month < 6; month++)
        {
            Assert.Equal(1.0, TradeWork.Output(world, crew[0], TradeActivity.SiteWork));
            foreach (var npc in crew) TradeWork.Note(world, npc, TradeActivity.SiteWork, 80);
            Months(world, 1);
        }

        var trade = Assert.Single(world.TradeBook!.Trades);
        Assert.Equal((TradeActivity.SiteWork, null), (trade.Activity, trade.LocationTypeId));
        Assert.All(crew, c => Assert.Equal(trade.ProfessionId, c.Profession.Id));
        for (int day = 0; day < 1000; day++) TradeWork.Note(world, crew[0], TradeActivity.SiteWork, 8);
        Assert.True(crew[0].Skills.Get(new SkillType(trade.SkillId)) > 5);
        Assert.True(TradeWork.Output(world, crew[0], TradeActivity.SiteWork) > 1.02);
        Assert.Equal(1.0, TradeWork.Output(world, crew[0], TradeActivity.Fishing));
    }

    /// <summary>Três pessoas sem emprego que vivem da obra até ela virar ofício.</summary>
    private static (WorldState World, List<Npc> Crew, EmergentTrade Trade) Builders()
    {
        var (world, _, _) = Village(smiths: 0);
        var crew = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 20 and < 60).Take(3).ToList();
        foreach (var npc in crew)
        {
            if (npc.Employer is { } id) world.FindWorkplace(id)!.Fire(npc.Id);
            npc.Fire();
            npc.SwitchProfession(new ProfessionType(Farm));
        }
        for (int month = 0; month < 6; month++) BuildFor(world, crew);
        return (world, crew, world.TradeBook!.Trades.Single());
    }

    private static void BuildFor(WorldState world, IEnumerable<Npc> crew)
    {
        foreach (var npc in crew) TradeWork.Note(world, npc, TradeActivity.SiteWork, 80);
        Months(world, 1);
    }

    /// <summary>Quem largou a obra guarda os meses que viveu dela, não o trabalho: não vira construtor depois de parar nem de se aposentar (#760).</summary>
    [Fact]
    public void Only_who_still_lives_from_the_work_takes_the_trade_and_never_who_retired()
    {
        var (world, _, _) = Village(smiths: 0);
        world.UseTrades(null, Rules with { RecognitionChancePm = 0 }); // anos de obra antes de a cidade a tratar por ofício
        var people = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 20 and < 60).Take(6).ToList();
        foreach (var npc in people)
        {
            if (npc.Employer is { } id) world.FindWorkplace(id)!.Fire(npc.Id);
            npc.Fire();
        }
        for (int month = 0; month < 12; month++) BuildFor(world, people);
        var (still, stopped, retired) = (people.Take(4).ToList(), people[4], people[5]);
        int before = stopped.Profession.Id, trade = retired.Profession.Id;
        world.HouseholdCareBook.EnsureElder(retired.Id.Value, world.CurrentDate.TotalHours); // no próprio mês em que ainda trabalhou

        world.UseTrades(null, Rules);
        BuildFor(world, [.. still, retired]);

        var building = world.TradeBook!.Trades.Single();
        Assert.All(still, n => Assert.Equal(building.ProfessionId, n.Profession.Id));
        Assert.Equal((before, trade), (stopped.Profession.Id, retired.Profession.Id));
        BuildFor(world, [.. still, stopped]); // quem volta à obra é do ofício outra vez
        Assert.Equal((building.ProfessionId, trade), (stopped.Profession.Id, retired.Profession.Id));
    }

    /// <summary>#694: o cargo do livro de carreiras é trabalho como o vínculo de um local; quem o tem faz obra por fora e não troca de ofício.</summary>
    [Fact]
    public void Who_holds_a_post_of_the_career_book_keeps_the_trade_he_has()
    {
        var (world, _, _) = Village(smiths: 0);
        var crew = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 20 and < 60).Take(4).ToList();
        foreach (var npc in crew)
        {
            if (npc.Employer is { } id) world.FindWorkplace(id)!.Fire(npc.Id);
            npc.Fire();
        }
        var guard = crew[3];
        int before = guard.Profession.Id;
        world.CareersLedger().AddJob(new LivingWorld.Simulation.Careers.CareerJob { Npc = guard.Id.Value, Career = "vigia" });

        for (int month = 0; month < 6; month++) BuildFor(world, crew);

        var building = world.TradeBook!.Trades.Single();
        Assert.All(crew.Take(3), n => Assert.Equal(building.ProfessionId, n.Profession.Id));
        Assert.Equal(before, guard.Profession.Id);
    }

    /// <summary>#165: quem está preso guarda o emprego, e o mês na cadeia não é prática.</summary>
    [Fact]
    public void A_month_held_with_the_job_kept_does_not_count_as_practice()
    {
        var (world, _, smiths) = Village(smiths: 5);
        world.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        Months(world, 4);
        world.Crime!.Captives = [new LivingWorld.Simulation.Crime.Captivity { Victim = smiths[0].Id.Value, Offender = smiths[1].Id.Value }];
        Months(world, 1);

        int MonthsOf(Npc npc) => world.TradeBook!.Practices.Single(p => p.Npc == npc.Id.Value).Months;
        Assert.NotNull(smiths[0].Employer);
        Assert.Equal((3, 5), (MonthsOf(smiths[0]), MonthsOf(smiths[1])));
    }

    [Fact]
    public void A_builder_still_finds_the_job_of_the_trade_he_had_and_goes_back_to_it()
    {
        var (world, crew, trade) = Builders();
        var npc = crew[0];
        Assert.Equal((trade.ProfessionId, Farm), (npc.Profession.Id, TradeWork.PlacedTradeOf(world, npc).Id));

        new EmploymentSystem().Tick(world, new TickContext(world, world.Rng, world.Scheduler));

        Assert.Equal(Farm, world.FindWorkplace(npc.Employer!.Value)!.LocationType.Id);
        Assert.Equal(Farm, npc.Profession.Id); // na folha pelo salário do lugar
        Assert.Equal(trade.ProfessionId, npc.PreviousProfession!.Value.Id);
    }

    /// <summary>#141: a cidade com vaga na fazenda tem trabalho para o pedreiro que era lavrador, como tinha antes de ele virar pedreiro.</summary>
    [Fact]
    public void A_builder_counts_as_who_can_take_the_job_of_the_trade_he_had_when_a_house_weighs_a_city()
    {
        var (world, crew, trade) = Builders();
        var home = world.FindHousehold(crew[0].Household!.Value)!;
        double Work() => new LivingWorld.Simulation.Cities.Migration.MigrationOutlook(world).EmploymentLevel(home.City, home);
        Assert.All(crew, c => Assert.Equal((trade.ProfessionId, true), (c.Profession.Id, c.Employer is null)));
        double builders = Work();
        foreach (var npc in crew) npc.SwitchProfession(new ProfessionType(Farm));

        Assert.True(builders > 0);
        Assert.Equal(Work(), builders);
    }

    [Fact]
    public void The_hour_of_who_has_the_trade_of_the_site_pays_what_it_yields_more()
    {
        var (world, crew, trade) = Builders();
        var npc = crew[0];
        SetSkill(npc, trade.SkillId, 100, Farming, 0);
        double craft = TradeWork.Output(world, npc, TradeActivity.SiteWork);
        Assert.Equal(1.5, craft, 6);
        var site = new LivingWorld.Simulation.Cities.Streets.WorkSite(null, world.Cities[0], new LivingWorld.Domain.Cities.Buildings.ConstructionProject(world.Cities[0].Id, 1, new Dictionary<LivingWorld.Domain.Geography.ResourceType, long>(), 500));
        long plain = LivingWorld.Simulation.Cities.Streets.SiteWork.DueFor(world, site, 80);
        Assert.Equal((long)Math.Round(plain * 1.5, MidpointRounding.AwayFromZero), LivingWorld.Simulation.Cities.Streets.SiteWork.DueFor(world, site, 80, craft));
        Assert.Equal(plain, LivingWorld.Simulation.Cities.Streets.SiteWork.DueFor(world, site, 80, 1.0));
    }

    [Fact]
    public void Who_lives_from_two_works_without_a_place_keeps_the_one_already_his()
    {
        var (world, crew, builders) = Builders();
        for (int month = 0; month < 7; month++)
        {
            foreach (var npc in crew) TradeWork.Note(world, npc, TradeActivity.Fishing, 60);
            BuildFor(world, crew);
        }
        Assert.Equal(2, world.TradeBook!.Trades.Count);
        Assert.All(crew, c => Assert.Equal(builders.ProfessionId, c.Profession.Id));
        for (int month = 0; month < 2; month++) // a obra acabou: agora são pescadores, e a fazenda continua sendo o emprego deles
        {
            foreach (var npc in crew) TradeWork.Note(world, npc, TradeActivity.Fishing, 60);
            Months(world, 1);
        }
        Assert.All(crew, c => Assert.Equal(TradeActivity.Fishing, world.TradeBook.Find(c.Profession.Id)?.Activity));
        Assert.All(crew, c => Assert.Equal(Farm, TradeWork.PlacedTradeOf(world, c).Id));
    }

    [Fact]
    public void A_forgotten_trade_leaves_the_place_and_the_wage_table_and_comes_back_with_both()
    {
        var (world, shop, smiths) = Village();
        var plain = Village(rules: Rules with { MinPractitioners = 999 }); // o mesmo mundo, onde ele nunca nasce
        Months(world, 6);
        var trade = world.TradeBook!.Trades.Single();
        long wage = world.EconomyRules.WageByProfession[trade.ProfessionId];
        Assert.Equal(wage, trade.Wage);
        foreach (var npc in smiths)
        {
            npc.SwitchProfession(new ProfessionType(Forge));
            npc.GainSkill(new SkillType(trade.SkillId), -100, 100);
            npc.GainSkill(new SkillType(Farming), -100, 100);
        }
        Months(world, 20);
        Assert.True(trade.Forgotten);
        Assert.False(world.EconomyCatalog.LocationTypeByProfession.ContainsKey(trade.ProfessionId));
        Assert.False(world.EconomyRules.WageByProfession.ContainsKey(trade.ProfessionId));
        Months(plain.World, 26);
        Assert.Equal(Payroll.WorkingReserve(plain.World, plain.Shop), Payroll.WorkingReserve(world, shop)); // a oficina não guarda mais pelo salário dele

        foreach (var npc in smiths) SetSkill(npc, Farming, 50, Smithing, 60);
        Months(world, 7);
        Assert.False(trade.Forgotten);
        Assert.Equal((Forge, wage), (world.EconomyCatalog.LocationTypeByProfession[trade.ProfessionId], world.EconomyRules.WageByProfession[trade.ProfessionId]));
    }

    [Fact]
    public void The_limit_counts_only_living_trades()
    {
        var (world, shop, smiths) = Village(rules: Rules with { MaxTrades = 1 });
        Months(world, 6);
        var first = world.TradeBook!.Trades.Single();
        void Build(int months)
        {
            for (int month = 0; month < months; month++) BuildFor(world, smiths);
        }
        Build(8);
        Assert.Single(world.TradeBook.Trades); // cheio
        foreach (var npc in smiths)
        {
            shop.Fire(npc.Id); // perdem o emprego e o que sabiam: ninguém mais o exerce
            npc.Fire();
            npc.SwitchProfession(new ProfessionType(Forge));
            npc.GainSkill(new SkillType(first.SkillId), -100, 100);
            npc.GainSkill(new SkillType(Farming), -100, 100);
        }
        Build(20);
        Assert.True(first.Forgotten);
        Assert.Equal((2, 1), (world.TradeBook.Trades.Count, world.TradeBook.Living));
    }

    [Fact]
    public void Practising_the_joined_trade_keeps_raising_the_skill_the_place_uses()
    {
        var (world, shop, smiths) = Village();
        Months(world, 6);
        var npc = smiths[0];
        npc.MoveTo(shop.Location, world.CurrentDate.TotalHours);
        npc.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Work, world.CurrentDate.TotalHours);
        double smithing = npc.Skills.Get(new SkillType(Smithing)), farming = npc.Skills.Get(new SkillType(Farming));
        double made = LivingWorld.Simulation.Invention.InventionSystem.Skill(npc, world.InventionRules! with { CraftSkillId = Smithing });
        var practice = new SkillPracticeSystem(ScenarioRunner.DefaultSkillsRules);
        for (int day = 0; day < 200; day++) practice.Tick(world, new TickContext(world, world.Rng, world.Scheduler));
        Assert.True(npc.Skills.Get(new SkillType(Smithing)) > smithing + 0.5);
        Assert.Equal(farming, npc.Skills.Get(new SkillType(Farming))); // a outra não se treina na forja
        Assert.True(LivingWorld.Simulation.Invention.InventionSystem.Skill(npc, world.InventionRules! with { CraftSkillId = Smithing }) > made); // a peça segue melhorando
    }

    /// <summary>Um mundo de verdade gravado pela main antes deste bloco existir, no formato posicional: abre igual e sem ofício próprio.</summary>
    [Fact]
    public void A_positional_world_saved_before_the_block_opens_with_the_hash_it_was_saved_with()
    {
        string file = Path.Combine(LivingWorld.Tests.Unit.Cities.SandboxFixtures.RepoRoot(), "tests", "fixtures", "mente", "mundo-antes-do-tipo.bin");
        var world = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(File.ReadAllBytes(file));
        Assert.Equal((null, null, null, null, null), (world.Trades, world.EmergentTradeRules, world.TradeBook, world.Denominations, world.NameLabels));
        Assert.Equal("2beb3951800acb3e1343039ddad902fa25e44515b5a058ec7b1ac85d2c83bae9", LivingWorld.Tests.Shared.Snapshot.OldSaves.HashBeforeConversion(world)); // #175: refeito como estava
    }

    [Fact]
    public void A_stopped_practice_fades_and_the_dead_leave_the_book()
    {
        var (world, shop, smiths) = Village();
        Months(world, 3);
        Assert.Equal(4, world.TradeBook!.Practices.Count);
        foreach (var npc in smiths) { shop.Fire(npc.Id); npc.Fire(); }
        Months(world, 2);
        Assert.All(world.TradeBook.Practices, p => Assert.Equal(1, p.Months));
        Months(world, 1);
        Assert.Empty(world.TradeBook.Practices);
    }

    [Fact]
    public void A_trade_nobody_carries_is_forgotten_and_returns_with_the_same_id_when_the_practice_returns()
    {
        var (world, _, smiths) = Village();
        Months(world, 6);
        var trade = world.TradeBook!.Trades.Single();
        foreach (var npc in smiths)
        {
            npc.SwitchProfession(new ProfessionType(Forge));
            npc.GainSkill(new SkillType(trade.SkillId), -100, 100);
            npc.GainSkill(new SkillType(Farming), -100, 100);
        }
        var events = Months(world, 20);
        Assert.True(trade.Forgotten);
        Assert.DoesNotContain(trade.ProfessionId, world.PopulationCatalog.ProfessionIds);
        Assert.Contains(events, e => e.Kind == WorldEventKind.TradeForgotten);

        foreach (var npc in smiths) SetSkill(npc, Farming, 50, Smithing, 60);
        Months(world, 7);
        Assert.Same(trade, Assert.Single(world.TradeBook.Trades));
        Assert.False(trade.Forgotten);
        Assert.Contains(trade.ProfessionId, world.PopulationCatalog.ProfessionIds);
    }

    [Fact]
    public void Only_where_someone_carries_it_can_a_youth_choose_it()
    {
        var (world, _, smiths) = Village();
        Months(world, 6);
        var trade = world.TradeBook!.Trades.Single();
        Assert.True(TradeEmergenceSystem.KnownIn(world, smiths[0].City, trade.ProfessionId));
        Assert.False(TradeEmergenceSystem.KnownIn(world, new CityId(Guid.Empty), trade.ProfessionId));
        Assert.True(TradeEmergenceSystem.KnownIn(world, new CityId(Guid.Empty), Farm));

        // o jovem que adora o ofício novo o escolhe na cidade dele e não o escolhe onde ninguém o exerce
        int Chosen(bool known)
        {
            foreach (var npc in smiths) npc.SwitchProfession(new ProfessionType(known ? trade.ProfessionId : Forge));
            TradeEmergenceSystem.NameAndCount(world, new TickContext(world, world.Rng, world.Scheduler), world.TradeBook); // a conta da virada do mês
            var youth = new Npc(new NpcId(9000 + (known ? 1 : 0)), "j", Sex.Male, world.CurrentDate.AddYears(-13), smiths[0].Culture, smiths[0].CurrentLocation,
                null, null, null, 100, smiths[0].Personality, ProfessionType.None, smiths[0].CurrentLocation, city: smiths[0].City);
            world.AddNpc(youth);
            youth.SetVocation(new(new Dictionary<int, double> { [Farm] = -50, [Forge] = -50, [trade.ProfessionId] = 50 }));
            VocationMechanic.Choose(world, new TickContext(world, world.Rng, world.Scheduler), youth, world.SkillsFor(ScenarioRunner.DefaultSkillsRules), world.LifeStageRules);
            return youth.Profession.Id;
        }

        Assert.NotEqual(trade.ProfessionId, Chosen(known: false));
        Assert.Equal(trade.ProfessionId, Chosen(known: true));
    }

    [Fact]
    public void Practising_the_joined_skill_keeps_its_parts()
    {
        var world = Village().World;
        Months(world, 6);
        var trade = world.TradeBook!.Trades.Single();
        var rules = world.SkillsFor(ScenarioRunner.DefaultSkillsRules);
        var joined = new SkillType(trade.SkillId);
        Assert.Equal((true, true, true, false), (rules.Keeps(joined, joined), rules.Keeps(joined, new(Farming)), rules.Keeps(joined, new(Smithing)), rules.Keeps(null, joined)));
        Assert.False(rules.Keeps(new SkillType(Farming), new(Smithing)));
    }

    [Fact]
    public void The_book_survives_the_snapshot_and_only_the_text_of_the_name_is_outside_the_hash()
    {
        var world = Village().World;
        Months(world, 6);
        string canonical = WorldSnapshot.CanonicalHash(world), volatileHash = WorldSnapshot.VolatileHash(world);

        var name = world.Denominations!.Items.Single();
        world.LabelName(name.LabelKey, new NameLabel("Relhador", "teste"));
        Assert.Equal(canonical, WorldSnapshot.CanonicalHash(world)); // o texto não é fato do mundo
        Assert.NotEqual(volatileHash, WorldSnapshot.VolatileHash(world));

        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(canonical, WorldSnapshot.CanonicalHash(back));
        Assert.Equal("Relhador", back.NameLabels![name.LabelKey].Text);
        Assert.Equal(world.TradeBook!.Trades.Single().ProfessionId, back.TradeBook!.Trades.Single().ProfessionId);

        back.DenominationsToWrite().Items[0] = name with { Token = name.Token ^ 1 };
        Assert.NotEqual(canonical, WorldSnapshot.CanonicalHash(back)); // o fato de ter nome, sim
    }
}
