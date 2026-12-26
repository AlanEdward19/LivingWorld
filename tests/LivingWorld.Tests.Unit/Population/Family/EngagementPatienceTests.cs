using LivingWorld.AI;
using LivingWorld.Api.Narrative;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Population.Family;

/// <summary>#1186: cada noivo espera o seu tempo por quem um jogador conduz, avisa antes de desistir e diz por quê.</summary>
public class EngagementPatienceTests
{
    private static readonly WorldCalendar Calendar = ScenarioRunner.DefaultCalendar;
    private const int Year = 365;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);

        /// <summary>Os degraus de uma pessoa, na ordem, com o tick de cada um.</summary>
        public List<(EngagementStage Stage, long Tick, string[] Fields)> Steps(Npc who) =>
            Events.Where(e => e.Kind == WorldEventKind.EngagementStrained).Select(e => (e.Tick, F: e.Payload.Split('|')))
                .Where(e => e.F[0] == $"{who.Id.Value}").Select(e => (Enum.Parse<EngagementStage>(e.F[2]), e.Tick, e.F)).ToList();
    }

    private static Personality Traits(int loyalty = 50, int impulsivity = 50, int stability = 50, int ambition = 50) =>
        Personality.Create(50, 50, 50, stability, 50, ambition, loyalty, 50, impulsivity, 50).Value!;

    private static WorldState World(EngagementRules? rules = null, int? months = null)
    {
        var family = ScenarioRunner.DefaultFamilyRules with { Engagement = rules };
        family = family with { Unions = family.Unions with { EngagementWaitMonthsValue = months } };
        var world = new WorldState(
            Calendar, 7, ScenarioRunner.DefaultMap(7), ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, economyRules: ScenarioRunner.DefaultEconomyRules, familyRules: family,
            historyRules: HistoryRules.Default);
        world.CurrentDate = WorldDate.Epoch(Calendar).AddYears(80);
        return world;
    }

    private static Npc Person(WorldState world, Sex sex, int age, Personality? p = null, Npc? mother = null, int culture = 1)
    {
        var id = world.NextNpcIdAndAdvance();
        var npc = new Npc(id, $"n{id.Value}", sex, world.CurrentDate.AddYears(-age), new CultureId(culture), new CellCoord(0, 0),
            mother?.Id, null, household: null, health: 100, personality: p ?? Traits(), profession: new ProfessionType(1), currentLocation: new CellCoord(0, 0));
        world.AddNpc(npc);
        return npc;
    }

    private static Household Home(WorldState world, params Npc[] members)
    {
        var home = new Household(world.NextHouseholdIdAndAdvance(), new CellCoord(0, 0), members[0].Id, members.Select(m => m.Id).ToList(),
            new Dictionary<ResourceType, long> { [new ResourceType(1)] = 5000, [new ResourceType(2)] = 5000 });
        world.AddHousehold(home);
        foreach (var m in members) m.JoinHousehold(home.Id);
        return home;
    }

    private static void Feel(WorldState world, Npc from, Npc to, double affection) =>
        world.GetOrCreateRelationship(new RelationshipKey(from.Id, to.Id), 0).CopyAxesFrom(Relationship.FromAxes(60, affection, 60, 0, 0));

    /// <summary>Uma noiva com casa à espera de um noivo que um jogador conduz, com o casamento marcado para amanhã.</summary>
    private static (Npc Bride, Npc Groom) Betrothed(WorldState world, Personality? p = null, double affection = 50, int age = 20, int culture = 1, string player = "alan")
    {
        var bride = Person(world, Sex.Female, age, p, culture: culture);
        var groom = Person(world, Sex.Male, 23);
        Home(world, bride);
        Home(world, groom);
        Feel(world, bride, groom, affection);
        Assert.True(groom.Incarnate(player).IsSuccess);
        Promise(world, bride, groom);
        return (bride, groom);
    }

    private static void Promise(WorldState world, Npc bride, Npc groom)
    {
        bride.StartCourtship(groom.Id);
        groom.StartCourtship(bride.Id);
        new TickContext(world, world.Rng, world.Scheduler, null).ScheduleEvent(world.CurrentDate.TotalHours + 24, CourtshipSystem.SystemName, $"{bride.Id.Value}|{groom.Id.Value}");
    }

    private static Sink Run(WorldState world, int days)
    {
        var sink = new Sink();
        new WorldClock([new CourtshipSystem()], sink: sink).Run(world, (long)days * Calendar.HoursPerDay);
        return sink;
    }

    private static double Patience(WorldState world, Npc self, Npc other, double hurt = 0) =>
        EngagementPatience.DaysOf(world, world.FamilyRules.Engagement ?? EngagementRules.Default, self, other, hurt, out _);

    /// <summary>Aceite 1: em 200 noivados a espera vai de semanas a anos, e quem é leal e ama espera mais que quem é impulsivo e ama pouco.</summary>
    [Fact]
    public void Two_hundred_engagements_wait_from_weeks_to_years_and_the_loyal_who_love_wait_longer()
    {
        var world = World();
        var rng = new WorldRng(1186);
        int Trait() => (int)(rng.NextDouble() * 101);
        var brides = new List<(Npc Who, double Affection)>();
        for (int i = 0; i < 200; i++)
        {
            double affection = 20 + rng.NextDouble() * 80;
            brides.Add((Betrothed(world, Traits(Trait(), Trait(), Trait(), Trait()), affection, 18 + (int)(rng.NextDouble() * 20), player: $"p{i}").Bride, affection));
        }

        Run(world, 11 * Year);

        Assert.All(brides, b => Assert.Equal(EngagementStage.GaveUp, b.Who.Engagement?.Stage));
        var waits = brides.Select(b => b.Who.Engagement!.WaitedDays).Order().ToList();
        Assert.InRange(waits[0], 14, 60);
        Assert.True(waits[^1] > 2 * Year, $"o mais paciente esperou {waits[^1]} dias");
        Assert.InRange(waits[100], 60, Year); // o do meio, perto do centro declarado (6 meses)
        double Mean(Func<Personality, double, bool> who)
        {
            var group = brides.Where(b => who(b.Who.Personality, b.Affection)).ToList();
            Assert.True(group.Count >= 10, $"{group.Count} pessoas");
            return group.Average(b => b.Who.Engagement!.WaitedDays);
        }
        double loyal = Mean((p, love) => p.Loyalty >= 60 && love >= 65), hasty = Mean((p, love) => p.Impulsivity >= 60 && love <= 50);
        Assert.True(loyal > 3 * hasty, $"leais que amam {loyal:0}, impulsivos que amam pouco {hasty:0}");
    }

    /// <summary>Aceite 2: a mesma pessoa, com o mesmo afeto, espera menos depois de ter sido magoada, na conta e na vida.</summary>
    [Fact]
    public void The_same_person_waits_less_after_being_hurt()
    {
        int Waited(EngagementState? past)
        {
            var world = World();
            var (bride, groom) = Betrothed(world, Traits(loyalty: 70), 70);
            bride.SetEngagement(past);
            Assert.True(Patience(world, bride, groom, hurt: 60) < Patience(world, bride, groom, hurt: 10));
            Run(world, 5 * Year);
            Assert.Equal(EngagementStage.GaveUp, bride.Engagement!.Stage);
            return bride.Engagement.WaitedDays;
        }
        int first = Waited(null), again = Waited(new EngagementState(999, 200, Hurt: 90, EngagementStage.GaveUp));
        Assert.True(again < first, $"nunca magoada {first}, já magoada {again}");
    }

    /// <summary>Quem espera pergunta, cobra, se magoa e dá o ultimato antes de desistir, um degrau por vez, e o jogador vê cada um chegar.</summary>
    [Fact]
    public void The_one_who_waits_asks_presses_is_hurt_and_gives_an_ultimatum_before_giving_up()
    {
        var world = World();
        var (bride, groom) = Betrothed(world);
        double loved = world.Relationships[new RelationshipKey(bride.Id, groom.Id)].Affection;
        var sink = new Sink();
        var clock = new WorldClock([new CourtshipSystem()], sink: sink);
        var seen = new List<string>();
        for (int day = 0; day < Year; day++)
        {
            clock.Run(world, Calendar.HoursPerDay);
            if (EngagementText.NoticeOf(world, groom) is { } notice && !seen.Contains(notice.Stage))
            {
                seen.Add(notice.Stage);
                Assert.Equal(bride.Id.Value, notice.NpcId);
                Assert.Contains(bride.Name, notice.Text, StringComparison.Ordinal);
            }
        }

        var steps = sink.Steps(bride);
        Assert.Equal([EngagementStage.Asked, EngagementStage.Pressed, EngagementStage.Hurt, EngagementStage.Ultimatum, EngagementStage.GaveUp], steps.Select(s => s.Stage));
        Assert.True(steps.Zip(steps.Skip(1)).All(p => p.Second.Tick > p.First.Tick));
        Assert.True(steps[4].Tick - steps[3].Tick >= 14 * Calendar.HoursPerDay);
        Assert.Equal(["Asked", "Pressed", "Hurt", "Ultimatum", "WasLeft"], seen);
        Assert.True(world.Relationships[new RelationshipKey(bride.Id, groom.Id)].Affection < loved); // magoar-se custou afeto
        Assert.Equal((null, null), (bride.CourtingWith, groom.CourtingWith));
        Assert.Null(EngagementText.NoticeOf(world, groom)); // semanas depois já não é notícia
        Assert.DoesNotContain(world.Scheduler.Snapshot(), e => e.SystemName == CourtshipSystem.SystemName);
    }

    /// <summary>Aceite 3: o motivo de desistir está no que a pessoa diz a quem a deixou esperando, no que diz a outro, e no registro do mundo.</summary>
    [Theory]
    [InlineData(10, 50, EngagementMotive.PoucoAfeto)]
    [InlineData(50, 100, EngagementMotive.Temperamento)]
    public async Task The_reason_for_giving_up_is_in_the_conversation_and_in_the_record(double affection, int impulsivity, EngagementMotive motive)
    {
        var world = World();
        var (bride, groom) = Betrothed(world, Traits(impulsivity: impulsivity, ambition: 50), affection);
        var sink = Run(world, 2 * Year);
        string why = EngagementText.Reason(motive);

        Assert.Equal(motive, bride.Engagement!.Motive);
        var session = new ConversationSession(1, bride.Id, 0, 0, true);
        async Task<string> Talk()
        {
            var context = LlmContextAssembler.Assemble(world, bride, session, "Bom dia", ["greet"], []);
            Assert.Contains(why, context.State!.Betrothal!, StringComparison.Ordinal); // é isto que vai a quem fala por ela, com ou sem LLM
            return (await new RuleBasedLlmProvider().GetResponseAsync(context)).Dialogue;
        }
        string toHim = await Talk();
        Assert.Contains(why, toHim, StringComparison.Ordinal);
        Assert.Contains("por você", toHim, StringComparison.Ordinal);
        groom.ReleaseController();
        Assert.True(Person(world, Sex.Male, 40).Incarnate("bia").IsSuccess);
        Assert.Contains(groom.Name, await Talk(), StringComparison.Ordinal);

        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.CourtshipRejected && e.Payload == $"SemResposta|{bride.Id.Value}|{groom.Id.Value}|{motive}");
        var fact = Assert.Single(world.Facts, f => f.Kind == WorldEventKind.EngagementStrained && f.Payload.Contains("GaveUp", StringComparison.Ordinal));
        Assert.Equal([bride.Id, groom.Id], fact.Participants);
        Assert.Contains(why, FactText.Of(world, fact), StringComparison.Ordinal);
    }

    /// <summary>O que alonga e o que encurta a espera, um de cada vez.</summary>
    [Fact]
    public void Each_circumstance_moves_the_wait_the_way_the_issue_says()
    {
        double Days(Personality? p = null, double affection = 50, int age = 20, Action<WorldState, Npc, Npc>? lives = null, EngagementRules? rules = null)
        {
            var world = World(rules);
            var (bride, groom) = Betrothed(world, p, affection, age);
            lives?.Invoke(world, bride, groom);
            return Patience(world, bride, groom);
        }
        double middle = Days();
        Assert.Equal(6.0 * Calendar.DaysPerMonth, middle, 6); // o centro é o que o cenário declara
        Assert.True(Days(Traits(loyalty: 80)) > middle);
        Assert.True(Days(affection: 80) > middle);
        Assert.True(Days(Traits(stability: 80)) > middle);
        Assert.True(Days(Traits(impulsivity: 80)) < middle);
        Assert.True(Days(Traits(ambition: 80)) < middle);
        Assert.True(Days(age: 35) < middle);
        Assert.True(Days(lives: (w, bride, _) => bride.BecomePregnant(w.CurrentDate.AddDays(200))) < middle);
        Assert.True(Days(lives: (w, _, groom) => groom.BecomePregnant(w.CurrentDate.AddDays(200))) > middle);
        Assert.True(Days(lives: (w, bride, _) => LivingWorld.Simulation.Cognition.PsycheMechanic.Experience(w, bride, LifeEventKind.ParentDied, 0, w.CurrentDate.TotalHours)) > middle);
        Assert.True(Days(lives: (w, bride, _) => w.FindHousehold(bride.Household!.Value)!.Withdraw(new ResourceType(1), 5000)) < middle);
        Assert.True(Days(rules: new() { Common = new() { Sacred = 1 } }) > 2 * middle);
        Assert.True(Days(rules: new() { Common = new() { Sacred = 0 } }) < middle / 2);
        Assert.Equal(middle, Days(rules: new() { Cultures = [new() { Culture = 2, Sacred = 1 }] })); // o costume é de cada cultura

        var family = World();
        var mother = Person(family, Sex.Female, 45);
        var daughter = Person(family, Sex.Female, 20, mother: mother);
        var him = Person(family, Sex.Male, 23);
        Feel(family, daughter, him, 50);
        Home(family, daughter, mother);
        Assert.True(Patience(family, daughter, him) < middle);
    }

    /// <summary>A decisão é do momento: o afeto que volta desfaz o ultimato e a pessoa segue esperando.</summary>
    [Fact]
    public void Love_that_returns_takes_back_the_ultimatum()
    {
        int GivesUp(bool returns)
        {
            var world = World();
            var (bride, groom) = Betrothed(world);
            var sink = new Sink();
            var clock = new WorldClock([new CourtshipSystem()], sink: sink);
            while (bride.Engagement?.Stage != EngagementStage.Ultimatum) clock.Run(world, Calendar.HoursPerDay);
            if (returns)
            {
                Feel(world, bride, groom, 100);
                clock.Run(world, 8 * Calendar.HoursPerDay);
                Assert.True(bride.Engagement!.Stage < EngagementStage.Ultimatum);
            }
            while (bride.Engagement!.Stage != EngagementStage.GaveUp) clock.Run(world, Calendar.HoursPerDay);
            return bride.Engagement.WaitedDays;
        }
        int still = GivesUp(false), loved = GivesUp(true);
        Assert.True(loved > still * 1.5, $"{still} e {loved}");
    }

    /// <summary>Solto o corpo a tempo, casam, e a espera some da vida dela.</summary>
    [Fact]
    public void A_released_groom_marries_even_after_the_ultimatum()
    {
        var world = World();
        var (bride, groom) = Betrothed(world);
        var clock = new WorldClock([new CourtshipSystem()]);
        while (bride.Engagement?.Stage != EngagementStage.Ultimatum) clock.Run(world, Calendar.HoursPerDay);
        groom.ReleaseController();
        clock.Run(world, 8 * Calendar.HoursPerDay);
        Assert.Equal((NpcId?)groom.Id, bride.Spouse);
        Assert.Null(bride.Engagement);
    }

    /// <summary>Romper custa a estima da família de quem foi deixado, na medida em que a promessa é sagrada.</summary>
    [Fact]
    public void Breaking_a_sacred_promise_costs_the_esteem_of_the_family_left_behind()
    {
        double Esteem(double sacred)
        {
            var world = World(new() { Common = new() { Sacred = sacred } });
            var (bride, groom) = Betrothed(world);
            var brother = Person(world, Sex.Male, 30);
            world.FindHousehold(groom.Household!.Value)!.AddMember(brother.Id);
            brother.JoinHousehold(groom.Household!.Value);
            Feel(world, brother, bride, 40);
            Run(world, 11 * Year);
            Assert.Equal(EngagementStage.GaveUp, bride.Engagement!.Stage);
            var left = world.Relationships[new RelationshipKey(brother.Id, bride.Id)];
            Assert.Equal(left.Trust, left.Respect);
            return left.Trust;
        }
        Assert.Equal([60, 40, 20], new[] { 0, 0.5, 1 }.Select(Esteem));
    }

    /// <summary>Desligada, a regra é a da #955: a norma, mais em quem é leal e menos em quem é impulsivo, e ninguém reclama.</summary>
    [Fact]
    public void With_the_rule_off_only_loyalty_and_impulse_count_and_nobody_complains()
    {
        var world = World(new() { Enabled = false }, months: 3);
        var hasty = Betrothed(world, Traits(impulsivity: 100), 0, player: "a").Bride;
        var loyal = Betrothed(world, Traits(loyalty: 100), 100, player: "b").Bride;
        Assert.Equal((2, 4), (CourtshipSystem.PatienceMonths(world, hasty), CourtshipSystem.PatienceMonths(world, loyal)));
        var sink = Run(world, 50);
        Assert.NotNull(hasty.CourtingWith);
        Run(world, 40);
        Assert.Null(hasty.CourtingWith);
        Assert.NotNull(loyal.CourtingWith);
        Run(world, 40);
        Assert.Null(loyal.CourtingWith);
        Assert.Null(hasty.Engagement);
        Assert.DoesNotContain(sink.Events, e => e.Kind == WorldEventKind.EngagementStrained);
    }

    // ---------------------------------------------------------------- a proposta de casamento (#955)

    private static LifeOfferView? Asked(WorldState world, Npc groom) =>
        LifeOffers.For(world, groom).SingleOrDefault(o => o.Kind == LifeOfferActs.Marriage);

    private static long Until(WorldState world, Npc groom) => world.LifeOffers!.Open.Single(o => o.To == groom.Id.Value && o.Kind == LifeOfferActs.Marriage).UntilTick;

    private static TickContext Ctx(WorldState world, Sink sink) => new(world, world.Rng, world.Scheduler, sink);

    /// <summary>Uma regra de espera só: o pedido na tela vale enquanto ela tem paciência, o prazo anda com o que ela sente, e cai quando ela desiste.</summary>
    [Fact]
    public void The_proposal_stands_exactly_while_the_patience_lasts()
    {
        var world = World();
        var (bride, groom) = Betrothed(world);
        var sink = new Sink();
        var clock = new WorldClock([new CourtshipSystem(), new LifeOfferSystem()], sink: sink);
        clock.Run(world, 2 * Calendar.HoursPerDay);
        long cold = Until(world, groom);
        Feel(world, bride, groom, 100);
        clock.Run(world, 7L * Calendar.HoursPerDay);
        Assert.True(Until(world, groom) > cold + 30L * Calendar.HoursPerDay, "o amor voltou e o prazo na tela não andou");
        Feel(world, bride, groom, 0);
        for (int day = 0; day < 3 * Year && bride.CourtingWith is not null; day++)
        {
            Assert.NotNull(Asked(world, groom)); // nunca some antes de ela desistir
            clock.Run(world, Calendar.HoursPerDay);
        }
        Assert.Equal((EngagementStage.GaveUp, EngagementStage.WasLeft), (bride.Engagement!.Stage, groom.Engagement!.Stage));
        Assert.Null(Asked(world, groom));
        Assert.Single(sink.Events, e => e.Kind == WorldEventKind.LifeProposalAnswered && e.Payload.EndsWith("sem-resposta", StringComparison.Ordinal));
        string end = Assert.Single(sink.Events, e => e.Kind == WorldEventKind.CourtshipRejected).Payload;
        Assert.Equal(bride.Engagement.Motive.ToString(), end.Split('|')[3]); // quem desistiu foi ela, com o motivo dela, e uma vez só
    }

    [Fact]
    public void The_no_of_the_player_hurts_the_one_who_waited_and_costs_him_the_esteem_of_her_family()
    {
        var world = World();
        var (bride, groom) = Betrothed(world);
        var sister = Person(world, Sex.Female, 30);
        world.FindHousehold(bride.Household!.Value)!.AddMember(sister.Id);
        sister.JoinHousehold(bride.Household.Value);
        Feel(world, sister, groom, 50);
        var sink = new Sink();
        new WorldClock([new CourtshipSystem()], sink: sink).Run(world, 40L * Calendar.HoursPerDay);
        int waited = bride.Engagement!.WaitedDays;
        double trust = world.Relationships[new RelationshipKey(sister.Id, groom.Id)].Trust;

        Assert.True(LifeOffers.Answer(world, Ctx(world, sink), groom, Asked(world, groom)!.Id, LifeOffers.DeclineVerb).IsSuccess);

        Assert.Equal((null, null), (bride.CourtingWith, groom.CourtingWith));
        Assert.Equal((EngagementStage.WasLeft, groom.Id.Value, waited), (bride.Engagement!.Stage, bride.Engagement.With, bride.Engagement.WaitedDays));
        Assert.True(waited > 0 && bride.Engagement.Hurt > 0);
        Assert.True(world.Relationships[new RelationshipKey(sister.Id, groom.Id)].Trust < trust);
        Assert.Equal("O nosso noivado acabou. Foi você quem desistiu.", EngagementText.Said(world, bride, groom.Id.Value));
    }

    [Fact]
    public void Two_players_who_never_answer_lose_the_engagement_at_the_first_deadline()
    {
        var world = World();
        var (bride, groom) = Betrothed(world);
        Assert.True(bride.Incarnate("bia").IsSuccess);
        var clock = new WorldClock([new CourtshipSystem(), new LifeOfferSystem()]);
        clock.Run(world, 2 * Calendar.HoursPerDay);
        long until = Until(world, groom);
        clock.Run(world, 30L * Calendar.HoursPerDay);
        Assert.Equal(until, Until(world, groom)); // ninguém livre espera: o prazo do pedido não anda
        clock.Run(world, until - world.CurrentDate.TotalHours + 48);
        Assert.Equal((null, null), (bride.CourtingWith, groom.CourtingWith));
    }

    /// <summary>Aceite 4: sem jogador a regra não existe: a vila anda igual com ela no padrão, no extremo ou desligada, e nada dela é gravado.</summary>
    [Fact]
    public void A_village_without_a_player_is_the_same_world_whatever_the_rule_says()
    {
        string Years(EngagementRules? rules)
        {
            var (world, clock) = ScenarioRunner.Create(42);
            world.FamilyRules = world.FamilyRules with { Engagement = rules };
            clock.Run(world, 2L * Year * Calendar.HoursPerDay);
            Assert.All(world.Npcs, n => Assert.Null(n.Engagement));
            world.FamilyRules = world.FamilyRules with { Engagement = null };
            Assert.DoesNotContain("\"Engagement\":", WorldSnapshot.Serialize(world), StringComparison.Ordinal);
            return WorldSnapshot.CanonicalHash(world);
        }
        string today = Years(null);
        Assert.Equal(today, Years(new() { MinMonths = 0.1, MaxMonths = 0.1, HurtBlow = 100 }));
        Assert.Equal(today, Years(new() { Enabled = false }));
    }

    /// <summary>O mundo gravado antes da regra abre igual, e os meses que o evento já contava valem; o de agora volta igual nas duas formas.</summary>
    [Fact]
    public void An_old_world_opens_the_same_and_keeps_the_months_already_waited()
    {
        var world = World();
        var (bride, groom) = Betrothed(world);
        string json = WorldSnapshot.Serialize(world), hash = WorldSnapshot.CanonicalHash(world);
        Assert.DoesNotContain("\"Engagement\":", json, StringComparison.Ordinal);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(json)));

        // o formato do evento de antes trazia os meses esperados no terceiro campo
        var old = WorldSnapshot.Deserialize(json.Replace($"\"{bride.Id.Value}|{groom.Id.Value}\"", $"\"{bride.Id.Value}|{groom.Id.Value}|2\"", StringComparison.Ordinal));
        Run(old, 3);
        Assert.Equal(2 * Calendar.DaysPerMonth, old.FindNpc(bride.Id)!.Engagement!.WaitedDays);

        Run(world, 100);
        Assert.NotNull(bride.Engagement);
        hash = WorldSnapshot.CanonicalHash(world);
        foreach (var back in new[] { WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)) })
        {
            Assert.Equal(bride.Engagement, back.FindNpc(bride.Id)!.Engagement);
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(back));
        }
    }

    [Theory]
    [InlineData("""{"Engagement": 3}""", "Engagement")]
    [InlineData("""{"Engagement": {"WaitMonths": -1}}""", "Engagement.WaitMonths")]
    [InlineData("""{"Engagement": {"WaitMonths": 1.5}}""", "Engagement.WaitMonths")]
    [InlineData("""{"Engagement": {"LoyaltyWeight": -1}}""", "Engagement.LoyaltyWeight")]
    [InlineData("""{"Engagement": {"MinMonths": 0}}""", "Engagement.MinMonths")]
    [InlineData("""{"Engagement": {"MaxMonths": 0.1}}""", "Engagement.MaxMonths")]
    [InlineData("""{"Engagement": {"PressAt": 0.1}}""", "Engagement.PressAt")]
    [InlineData("""{"Engagement": {"UltimatumAt": 1.5}}""", "Engagement.UltimatumAt")]
    [InlineData("""{"Engagement": {"ReviewDays": 0}}""", "Engagement.ReviewDays")]
    [InlineData("""{"Engagement": {"Common": {"Sacred": 2}}}""", "Engagement.Common.Sacred")]
    [InlineData("""{"Engagement": {"Cultures": [{"Culture": 2, "BreakCost": 101}]}}""", "Engagement.Cultures[2].BreakCost")]
    [InlineData("""{"Engagement": {"Cultures": [{"Culture": 2}, {"Culture": 2}]}}""", "Engagement.Cultures")]
    [InlineData("""{"Engagement": {"Patience": 1}}""", "Patience")]
    public void Invalid_data_is_refused_and_the_error_names_the_field(string json, string field)
    {
        var result = EngagementScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules);
        Assert.False(result.IsSuccess);
        Assert.Contains(field, result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_scenario_declares_the_centre_and_the_custom_of_each_culture()
    {
        var rules = ScenarioRunner.DefaultFamilyRules;
        Assert.Same(rules, EngagementScenarioBlock.Apply("{}", rules).Value);
        var declared = EngagementScenarioBlock.Apply("""{"Engagement": {"WaitMonths": 12, "Cultures": [{"Culture": 2, "Sacred": 1}]}}""", rules).Value!;
        Assert.Equal(12, declared.Unions.EngagementWaitMonths);
        Assert.Equal((0.5, 1.0), (declared.Engagement!.Of(1).Sacred, declared.Engagement.Of(2).Sacred));
    }
}
