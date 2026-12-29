using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Venture;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Organizations;
using LivingWorld.Simulation.Periods;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Population.Trades;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Population.Trades;

/// <summary>#96: de que ofício nasce o novo, e quem o exerce continua a ser do ofício de que ele nasceu, na guilda, na guarda, no ensino e na oficina.</summary>
public class BornTradeIdentityTests
{
    private const int Farm = 1, Forge = 2, Potter = 9, Farming = 0, Smithing = 7, Pottery = 21;

    private static readonly EmergentTradeRules Rules = new() { MinMonths = 6, MinPractitioners = 3, RecognitionChancePm = 1000, ForgetAfterMonths = 3 };

    private static SkillsRules SkillsOf(WorldState world) => world.SkillsFor(ScenarioRunner.DefaultSkillsRules);
    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static void Set(Npc npc, int skill, double level) => npc.GainSkill(new SkillType(skill), level - npc.Skills.Get(new SkillType(skill)), 100);

    /// <summary>A forja da vila com dois ofícios: ferreiros e <paramref name="potters"/> oleiros, que ganham <paramref name="wage"/>.</summary>
    private static (WorldState World, List<Npc> Smiths, List<Npc> Potters) TwoTrades(int smiths, int potters, long wage, double smithFarming = 50)
    {
        var (world, _, people) = TradeEmergenceTests.Village(smiths + potters);
        world.UseTrades(new([new(Potter, Pottery, new ProfessionProfile([2, 0, 0, 0, 0, 0, 0, 0, 0, 0], 0))], [new(Pottery)]), Rules);
        world.OfferTrade(new EmergentTrade { ProfessionId = Potter, LocationTypeId = Forge, Wage = wage }, offered: true);
        foreach (var npc in people.Take(smiths)) Set(npc, Farming, smithFarming);
        foreach (var npc in people.Skip(smiths))
        {
            npc.SwitchProfession(new ProfessionType(Potter));
            Set(npc, Smithing, 0);
            Set(npc, Pottery, 60);
        }
        return (world, [.. people.Take(smiths)], [.. people.Skip(smiths)]);
    }

    /// <summary>A vila em que os quatro ferreiros já juntam a lavoura à forja.</summary>
    private static (WorldState World, List<Npc> Smiths, EmergentTrade Trade) Joined(EconomyRules? economy = null, TheftRules? theft = null)
    {
        var (world, _, people) = TradeEmergenceTests.Village(economy: economy, theft: theft);
        TradeEmergenceTests.Months(world, 6);
        var trade = Assert.Single(world.TradeBook!.Trades);
        Assert.All(people, s => Assert.Equal(trade.ProfessionId, s.Profession.Id));
        return (world, people, trade);
    }

    // ---- de quem ele nasce ----

    [Fact]
    public void The_trade_born_among_potters_at_the_forge_comes_from_pottery_and_pays_like_it()
    {
        var (world, _, potters) = TwoTrades(smiths: 0, potters: 4, wage: 5000);
        TradeEmergenceTests.Months(world, 6);

        var trade = Assert.Single(world.TradeBook!.Trades);
        Assert.Equal((Potter, "0+21"), (trade.FromProfessionId!.Value, string.Join('+', trade.Skills)));
        Assert.True(trade.Wage > 5000, $"{trade.Wage}");
        Assert.All(potters, p => Assert.Equal(trade.ProfessionId, p.Profession.Id));
        Assert.Equal(world.SkillsFor(ScenarioRunner.DefaultSkillsRules).Vocation.Profiles[Potter], SkillsOf(world).Vocation.Profiles[trade.ProfessionId]);

        // e o dia de trabalho ensina a olaria, não a forja
        var potter = potters[0];
        var shop = world.FindWorkplace(potter.Employer!.Value)!;
        long now = world.CurrentDate.TotalHours;
        potter.MoveTo(shop.Location, now);
        potter.SetCurrentAction(ActionType.Work, now);
        var (clay, iron) = (potter.Skills.Get(new(Pottery)), potter.Skills.Get(new(Smithing)));
        new SkillPracticeSystem(ScenarioRunner.DefaultSkillsRules).Tick(world, Ctx(world));
        Assert.True(potter.Skills.Get(new(Pottery)) > clay);
        Assert.Equal(iron, potter.Skills.Get(new(Smithing)));
    }

    /// <summary>Ferreiros que sabem olaria e oleiros que sabem forja praticam a mesma junção: ela é de quem é mais gente, e no empate do de menor id.</summary>
    [Theory]
    [InlineData(2, 3, Potter)]
    [InlineData(3, 2, Forge)]
    [InlineData(2, 2, Forge)]
    public void When_two_trades_join_the_same_skills_the_majority_gives_the_origin(int smiths, int potters, int origin)
    {
        var (world, forgers, clayers) = TwoTrades(smiths, potters, wage: 150, smithFarming: 0);
        foreach (var npc in forgers) Set(npc, Pottery, 50);
        foreach (var npc in clayers) { Set(npc, Farming, 0); Set(npc, Smithing, 50); }
        TradeEmergenceTests.Months(world, 6);
        var trade = Assert.Single(world.TradeBook!.Trades);
        Assert.Equal(("7+21", origin), (string.Join('+', trade.Skills), trade.FromProfessionId!.Value));
    }

    [Fact]
    public void Nobody_leaves_a_better_paid_trade_for_the_born_one()
    {
        var (world, smiths, potters) = TwoTrades(smiths: 4, potters: 1, wage: 5000, smithFarming: 0);
        foreach (var npc in smiths) Set(npc, Pottery, 50);
        Set(potters[0], Farming, 0);
        Set(potters[0], Smithing, 50);
        TradeEmergenceTests.Months(world, 12);
        var trade = Assert.Single(world.TradeBook!.Trades);
        Assert.True(trade.Wage < 1000);
        Assert.All(smiths, s => Assert.Equal(trade.ProfessionId, s.Profession.Id));
        Assert.Equal(Potter, potters[0].Profession.Id);
    }

    // ---- quem o exerce ainda é do ofício ----

    [Fact]
    public void The_question_is_one_and_knows_the_trade_and_what_was_born_of_it()
    {
        var (world, smiths, trade) = Joined();
        Assert.True(TradeWork.Practises(world, smiths[0], Forge));
        Assert.True(TradeWork.Practises(world, smiths[0], trade.ProfessionId));
        Assert.False(TradeWork.Practises(world, smiths[0], Farm));
        smiths[1].SwitchProfession(new ProfessionType(Forge));
        Assert.True(TradeWork.Practises(world, smiths[1], Forge));
        Assert.False(TradeWork.Practises(world, smiths[1], trade.ProfessionId));
    }

    [Fact]
    public void The_guild_keeps_who_joined_another_skill_to_its_trade_and_takes_them_in()
    {
        var (world, _, smiths) = TradeEmergenceTests.Village(6);
        var type = MedievalOrganizationsGuild();
        world.UseOrganizations(new() { Types = [type with { Professions = [Forge], FoundingMembers = 4, MinMembers = 3, Succession = LivingWorld.Domain.Organizations.SuccessionRules.Skilled }] });
        var guild = OrganizationMechanic.Found(world, Ctx(world), type.Id, smiths[0].City, [.. smiths.Take(5)]).Value!;
        TradeEmergenceTests.Months(world, 6);
        var trade = Assert.Single(world.TradeBook!.Trades);
        Assert.All(smiths, s => Assert.Equal(trade.ProfessionId, s.Profession.Id));

        new OrganizationSystem().Tick(world, Ctx(world));
        Assert.True(guild.IsActive);
        Assert.Subset(guild.Members.Select(m => m.Npc).ToHashSet(), smiths.Take(5).Select(s => s.Id.Value).ToHashSet());
        Assert.True(guild.Has(smiths[5].Id.Value) || OrganizationMechanic.Admit(world, Ctx(world), guild.Id, smiths[5]).IsSuccess);
        Assert.Single(world.Organizations!.All); // e não fundam outra ao lado

        // uma guilda fundada por eles é a do ofício de origem
        var second = OrganizationMechanic.Found(world, Ctx(world), type.Id, smiths[0].City, smiths).Value!;
        Assert.Equal(Forge, second.Profession);

        // e a sucessão pela mestria lê a habilidade nascida
        Set(smiths[3], trade.SkillId, 99);
        var heir = OrganizationMechanic.Successor(world, world.OrganizationRules!.Find(type.Id)!, second)!;
        Assert.Equal(smiths[3].Id, heir.Id);
    }

    private static LivingWorld.Domain.Organizations.OrganizationType MedievalOrganizationsGuild() =>
        LivingWorld.Domain.Organizations.MedievalOrganizations.Types.First(t => t.SameProfession);

    [Fact]
    public void A_guard_who_joined_another_skill_still_guards()
    {
        var (world, smiths, _) = Joined(theft: TheftRules.Default with { GuardProfessionId = Forge, GuardEffect = 0.25 });
        int all = world.AliveNpcIndex.Alive.Count(n => n.City == smiths[0].City && (n.Profession.Id == Forge || smiths.Contains(n)));
        Assert.Equal(all, Theft.GuardsIn(world, smiths[0].City));
        Assert.True(all >= 4);
    }

    [Fact]
    public void The_player_who_joined_another_skill_may_still_open_the_workshop_and_keeps_the_trade()
    {
        var economy = ScenarioRunner.DefaultEconomyRules;
        var (world, smiths, trade) = Joined(economy with { Venture = (economy.Venture ?? new()) with { LocationTypeIds = [Forge], MinSkill = 10 } });
        var me = Drive(smiths[0]);
        string verb = $"venture:{Forge}";
        Assert.Contains(LifeRequests.ForSelf(world, me), u => u.Id == verb);
        me.SwitchProfession(new ProfessionType(Farm));
        Assert.DoesNotContain(LifeRequests.ForSelf(world, me), u => u.Id == verb);

        me.SwitchProfession(new ProfessionType(trade.ProfessionId));
        me.CreditWallet(new Money(10_000_000));
        var shop = world.FindWorkplace(me.Employer!.Value)!;
        shop.Fire(me.Id);
        me.Fire();
        var forge = VentureTrade.Of(world, SkillsOf(world), Forge)!;
        var plan = new VenturePlan(0.5, 1000, 100, shop.Prices);
        Assert.NotNull(VentureFounding.TryReopen(world, Ctx(world), world.EconomyRules.Venture!, forge, plan, me, shop));
        Assert.Equal(shop.Id, me.Employer);
        Assert.Equal(trade.ProfessionId, me.Profession.Id); // o ferreiro-lavrador abre a forja e segue ferreiro-lavrador
    }

    [Fact]
    public void A_piece_kept_for_a_trade_serves_who_joined_another_skill_to_it()
    {
        var (world, smiths, _) = Joined();
        var anvil = new LivingWorld.Domain.Objects.ObjectDescriptor("anvil", "tool", [], 0, [], Interactions: [new((int)ActionType.Work, Profession: Forge)]);
        Assert.True(ObjectUse.Allows(world, anvil, ActionType.Work, smiths[0]));
        smiths[0].SwitchProfession(new ProfessionType(Farm));
        Assert.False(ObjectUse.Allows(world, anvil, ActionType.Work, smiths[0]));
    }

    /// <summary>O mestre que juntou a lavoura à forja continua a ensinar a forja ao ferreiro da mesma oficina, e o aprendiz não ganha a habilidade nova por isso.</summary>
    [Fact]
    public void The_master_of_the_born_trade_teaches_the_one_it_came_from()
    {
        var (world, smiths, trade) = Joined();
        var pupil = smiths[3];
        pupil.SwitchProfession(new ProfessionType(Forge));
        Set(pupil, Smithing, 20);
        Set(pupil, trade.SkillId, 0);
        new SkillTeachingSystem(ScenarioRunner.DefaultSkillsRules, ScenarioRunner.DefaultLifeStageRules).Tick(world, Ctx(world));
        Assert.Contains(pupil.Mentor, smiths.Take(3).Select(s => (NpcId?)s.Id));
        Assert.True(pupil.Skills.Get(new(Smithing)) > 20);
        Assert.Equal(0, pupil.Skills.Get(new(trade.SkillId)), 6);
    }

    /// <summary>Quando a época funde ou divide o ofício de origem, o nascido passa a ser do que ficou; quem o exerce segue nele.</summary>
    [Theory]
    [InlineData(PeriodTransformationKind.Merge, 5)]
    [InlineData(PeriodTransformationKind.Split, 5)]
    public void The_born_trade_follows_the_one_it_came_from_when_the_period_changes_it(PeriodTransformationKind kind, int target)
    {
        var (world, smiths, trade) = Joined();
        world.UsePeriodRules([kind == PeriodTransformationKind.Merge
            ? new(kind, [Forge], [target], null) : new(kind, [Forge], [6, target], null)]);
        new PeriodEvolutionSystem().Tick(world, Ctx(world));
        Assert.DoesNotContain(Forge, world.PopulationCatalog.ProfessionIds);
        Assert.Equal(target, trade.FromProfessionId);
        Assert.All(smiths, s => Assert.Equal(trade.ProfessionId, s.Profession.Id));
        Assert.True(TradeWork.Practises(world, smiths[0], target));
    }

    // ---- o jogador escolhe, e o preso espera ----

    private static Npc Drive(Npc npc)
    {
        npc.MarkPlayerCharacter("alan");
        Assert.True(npc.Incarnate("alan").IsSuccess);
        return npc;
    }

    [Fact]
    public void The_players_trade_changes_only_when_the_player_says_yes()
    {
        var (world, _, smiths) = TradeEmergenceTests.Village(5);
        var (yes, no) = (Drive(smiths[0]), Drive(smiths[1]));
        TradeEmergenceTests.Months(world, 6);
        var trade = Assert.Single(world.TradeBook!.Trades);
        Assert.All(smiths.Skip(2), s => Assert.Equal(trade.ProfessionId, s.Profession.Id));
        Assert.All(new[] { yes, no }, s => Assert.Equal((Forge, 0.0), (s.Profession.Id, s.Skills.Get(new(trade.SkillId)))));

        LifeOffer Open(Npc npc) => Assert.Single(world.LifeOffers!.Open, o => o.To == npc.Id.Value && o.Kind == LifeOfferActs.NewTrade);
        Assert.Equal(world.EconomyRules.WageByProfession[trade.ProfessionId], Open(yes).Amount);
        var said = LifeOffers.Answer(world, Ctx(world), yes, Open(yes).Id, LifeOffers.AcceptVerb);
        Assert.True(said.IsSuccess, said.Error);
        Assert.Equal((trade.ProfessionId, Forge), (yes.Profession.Id, yes.PreviousProfession!.Value.Id));
        Assert.True(yes.Skills.Get(new(trade.SkillId)) > 60);

        Assert.True(LifeOffers.Answer(world, Ctx(world), no, Open(no).Id, LifeOffers.DeclineVerb).IsSuccess);
        Assert.Equal(Forge, no.Profession.Id);
        world.CurrentDate = world.CurrentDate.AddHours(-world.Calendar.HoursPerMonth + 1); // dentro dos dias de silêncio
        TradeEmergenceTests.Months(world, 1);
        Assert.DoesNotContain(world.LifeOffers!.Open, o => o.To == no.Id.Value && o.Kind == LifeOfferActs.NewTrade);
        Assert.Equal(Forge, no.Profession.Id);
    }

    [Fact]
    public void The_yes_of_who_no_longer_lives_from_it_or_is_held_changes_nothing()
    {
        var (world, shop, smiths) = TradeEmergenceTests.Village(5);
        world.UseCrime(CrimeRules.Default);
        var (gone, held) = (Drive(smiths[0]), Drive(smiths[1]));
        TradeEmergenceTests.Months(world, 6);
        LifeOffer Open(Npc npc) => world.LifeOffers!.Open.Single(o => o.To == npc.Id.Value && o.Kind == LifeOfferActs.NewTrade);
        shop.Fire(gone.Id);
        gone.Fire();
        world.Crime!.Captives = [new Captivity { Victim = held.Id.Value, Offender = smiths[2].Id.Value }];
        foreach (var npc in new[] { gone, held })
        {
            Assert.False(LifeOffers.Answer(world, Ctx(world), npc, Open(npc).Id, LifeOffers.AcceptVerb).IsSuccess);
            Assert.Equal(Forge, npc.Profession.Id);
        }
        Assert.NotNull(Open(held)); // segue de pé para quando sair
    }

    [Fact]
    public void Who_is_held_takes_the_trade_up_only_when_free()
    {
        var (world, _, _) = TradeEmergenceTests.Village(smiths: 0);
        world.UseCrime(CrimeRules.Default);
        var crew = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 20 and < 60).Take(5).ToList();
        foreach (var npc in crew)
        {
            if (npc.Employer is { } id) world.FindWorkplace(id)!.Fire(npc.Id);
            npc.Fire();
            npc.SwitchProfession(new ProfessionType(Farm));
        }
        void Fish()
        {
            foreach (var npc in crew) TradeWork.Note(world, npc, TradeActivity.Fishing, 80);
            TradeEmergenceTests.Months(world, 1);
        }
        world.Crime!.Captives = [new Captivity { Victim = crew[0].Id.Value, Offender = crew[1].Id.Value }];
        for (int i = 0; i < 6; i++) Fish();
        var trade = Assert.Single(world.TradeBook!.Trades);
        Assert.All(crew.Skip(1), n => Assert.Equal(trade.ProfessionId, n.Profession.Id));
        Assert.Equal(Farm, crew[0].Profession.Id);
        world.Crime.Captives = [];
        Fish();
        Assert.Equal(trade.ProfessionId, crew[0].Profession.Id);
    }

    // ---- a conta do mês ----

    [Fact]
    public void Who_practises_it_is_counted_once_a_month_and_the_count_goes_with_the_saved_world()
    {
        var (world, smiths, trade) = Joined();
        var holders = Assert.Single(world.TradeBook!.Holders);
        Assert.Equal((smiths[0].City, trade.ProfessionId, 4), (holders.City, holders.ProfessionId, holders.Count));
        foreach (var npc in smiths) npc.SwitchProfession(new ProfessionType(Farm));
        Assert.True(TradeEmergenceSystem.KnownIn(world, smiths[0].City, trade.ProfessionId)); // até a virada do mês vale a última conta
        Assert.True(TradeEmergenceSystem.KnownIn(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)), smiths[0].City, trade.ProfessionId)); // e reabrir não a refaz
        TradeEmergenceTests.Months(world, 1);
        Assert.Empty(world.TradeBook.Holders);
        Assert.False(TradeEmergenceSystem.KnownIn(world, smiths[0].City, trade.ProfessionId));
    }

    // ---- quem procura, mede, olha e larga ----

    /// <summary>Quem busca ferreiros na administração ou no criador de personagem acha também o ferreiro-lavrador; quem busca o nascido acha só ele.</summary>
    [Fact]
    public void Searching_for_a_trade_finds_who_practises_one_born_of_it()
    {
        var (world, smiths, trade) = Joined();
        smiths[3].SwitchProfession(new ProfessionType(Forge));
        HashSet<long> Admin(int id) => [.. LivingWorld.Simulation.Hosting.AdminSearch.Npcs(world, "profession", $"{id}").Value!.Select(h => h.Id)];
        Assert.Superset(smiths.Select(s => s.Id.Value).ToHashSet(), Admin(Forge));
        Assert.Equal(smiths.Take(3).Select(s => s.Id.Value).ToHashSet(), Admin(trade.ProfessionId));

        var city = world.FindCity(smiths[0].City)!;
        city.AbsorbPool(new LivingWorld.Domain.Cities.AggregatePopulationPool(60, 60 * 300, 60 * 70), world.ReserveNpcIdBlock(60));
        List<int> Pool(int id) => [.. CharacterCreation.Candidates(world, city.Id, 0, new CharacterFilter(ProfessionId: id), 12).Value!.Candidates.Select(c => c.ProfessionId)];
        Assert.Contains(trade.ProfessionId, Pool(Forge));
        Assert.All(Pool(trade.ProfessionId), id => Assert.Equal(trade.ProfessionId, id));
    }

    /// <summary>A medida da família: o filho de ferreiro que virou ferreiro-lavrador seguiu o pai, e a parte que seguiria por acaso conta do mesmo jeito.</summary>
    [Fact]
    public void The_child_in_a_trade_born_of_the_fathers_counts_as_following()
    {
        (long Followed, double ByChance) Grown(Func<EmergentTrade, int> chosen)
        {
            var (world, smiths, trade) = Joined();
            var father = smiths[0];
            father.SwitchProfession(new ProfessionType(Forge));
            var child = new Npc(world.NextNpcIdAndAdvance(), "Filho", Sex.Male, world.CurrentDate.AddYears(-12), father.Culture, father.CurrentLocation, null, father.Id,
                father.Household, 100, father.Personality, ProfessionType.None, father.CurrentLocation, city: father.City);
            world.AddNpc(child);
            world.FindHousehold(father.Household!.Value)!.AddMember(child.Id);
            var tally = new LivingWorld.Simulation.Observation.FamilyLifeTally(world);
            tally.SampleMonth();
            child.SwitchProfession(new ProfessionType(chosen(trade)));
            world.CurrentDate = world.CurrentDate.AddYears(13);
            tally.SampleMonth();
            return (tally.Followed, tally.FollowByChance);
        }
        var (same, born, other) = (Grown(_ => Forge), Grown(t => t.ProfessionId), Grown(_ => Farm));
        Assert.Equal(other.Followed + 1, born.Followed);
        Assert.Equal(same.Followed, born.Followed);
        Assert.Equal(same.ByChance, born.ByChance, 9);
    }

    /// <summary>Ver o ferreiro-lavrador trabalhar ensina o mesmo que ele ensinaria como mestre: a forja a quem não é do ofício, a nova a quem já a exerce.</summary>
    [Fact]
    public void Watching_the_master_teaches_the_same_skill_as_being_taught_by_him()
    {
        (double Smithing, double Joined) Learn(bool mentor, bool ofTheTrade)
        {
            var (world, smiths, trade) = Joined();
            var (master, pupil) = (smiths[0], smiths[1]);
            long now = world.CurrentDate.TotalHours;
            foreach (var npc in world.Npcs.Where(n => n.IsAlive)) npc.SetCurrentAction(ActionType.Idle, now);
            master.SetCurrentAction(ActionType.Work, now);
            pupil.MoveTo(master.CurrentLocation, now);
            if (!ofTheTrade) pupil.SwitchProfession(new ProfessionType(Farm));
            world.FindWorkplace(pupil.Employer!.Value)!.Fire(pupil.Id);
            pupil.Fire();
            Set(pupil, Smithing, 10);
            Set(pupil, trade.SkillId, 10);
            if (mentor) pupil.AssignMentor(master.Id); else pupil.ClearMentor();
            new SkillTeachingSystem(ScenarioRunner.DefaultSkillsRules, ScenarioRunner.DefaultLifeStageRules).Tick(world, Ctx(world));
            return (pupil.Skills.Get(new(Smithing)) - 10, pupil.Skills.Get(new(trade.SkillId)) - 10);
        }
        foreach (bool mentor in new[] { true, false })
        {
            var (outsider, insider) = (Learn(mentor, ofTheTrade: false), Learn(mentor, ofTheTrade: true));
            Assert.True(outsider.Smithing > 0 && outsider.Joined <= 0, $"mestre {mentor}: {outsider}");
            Assert.True(insider.Joined > 0 && insider.Smithing <= 0, $"mestre {mentor}: {insider}");
        }
    }

    /// <summary>O jogador recusou e largou o corpo: a vida só volta a decidir por ele depois dos dias de silêncio da recusa.</summary>
    [Fact]
    public void The_body_the_player_left_keeps_the_refusal_for_the_quiet_days()
    {
        var (world, _, smiths) = TradeEmergenceTests.Village(5);
        var me = Drive(smiths[0]);
        TradeEmergenceTests.Months(world, 6);
        var trade = Assert.Single(world.TradeBook!.Trades);
        var offer = world.LifeOffers!.Open.Single(o => o.To == me.Id.Value && o.Kind == LifeOfferActs.NewTrade);
        Assert.True(LifeOffers.Answer(world, Ctx(world), me, offer.Id, LifeOffers.DeclineVerb).IsSuccess);
        long until = world.CurrentDate.TotalHours + (long)LifeOffers.RulesOf(world).QuietDays * world.Calendar.HoursPerDay;
        me.ReleaseController();
        Assert.Null(me.ControllerId);
        while (true)
        {
            TradeEmergenceTests.Months(world, 1);
            if (world.CurrentDate.TotalHours >= until) break;
            Assert.Equal(Forge, me.Profession.Id);
        }
        TradeEmergenceTests.Months(world, 1);
        Assert.Equal(trade.ProfessionId, me.Profession.Id);
    }
}
