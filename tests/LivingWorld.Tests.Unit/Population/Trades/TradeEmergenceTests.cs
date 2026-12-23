using LivingWorld.Domain.Economy;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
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
    internal static Setup Village(int smiths = 4, double smithing = 60, double farming = 50, EmergentTradeRules? rules = null, ulong seed = 5)
    {
        var (world, _) = ScenarioRunner.Create(seed, initialPopulation: 40);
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
        Assert.Equal(($"trade:{trade.ProfessionId}", smiths[0].Culture.Id), (name.Entity, name.Culture));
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
        Assert.Equal([1, 2], world.PopulationCatalog.ProfessionIds.Order());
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
