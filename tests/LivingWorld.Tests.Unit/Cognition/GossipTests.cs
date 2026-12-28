using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Baselines;
using LivingWorld.Tests.Shared.Snapshot;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>#144: o assunto da conversa, a testemunha imperfeita da história e a notícia da morte.</summary>
public class GossipTests
{
    private const long Day = 24;
    private static readonly Personality Mid = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;
    private static readonly CellCoord Square = new(5, 5), Far = new(40, 40);

    private static WorldState World(GossipRules? gossip = null, bool history = true, ulong seed = 7)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        var world = new WorldState(
            ScenarioRunner.DefaultCalendar, seed, ScenarioRunner.DefaultMap(seed), ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, needs with { Psyche = needs.Psyche with { Gossip = gossip } }, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, economyRules: ScenarioRunner.DefaultEconomyRules, familyRules: ScenarioRunner.DefaultFamilyRules,
            historyRules: history ? HistoryRules.Default : HistoryRules.Disabled);
        world.CurrentDate = WorldDate.Epoch(ScenarioRunner.DefaultCalendar).AddYears(80);
        return world;
    }

    private static Npc Person(WorldState world, long id, CellCoord at, Personality? personality = null)
    {
        var npc = new Npc(new NpcId(id), $"n{id}", Sex.Female, world.CurrentDate.AddYears(-30), new CultureId(1), at,
            null, null, household: null, health: 100, personality: personality ?? Mid, profession: new ProfessionType(1), currentLocation: at);
        npc.SetCurrentAction(ActionType.Idle, world.CurrentDate.TotalHours);
        world.AddNpc(npc);
        return npc;
    }

    private static TickContext Ctx(WorldState world, IWorldEventSink? sink = null) => new(world, world.Rng, world.Scheduler, sink);

    private static void Home(WorldState world, params Npc[] members)
    {
        var home = new Household(new HouseholdId(1), Square, members[0].Id, [.. members.Select(m => m.Id)]);
        world.AddHousehold(home);
        foreach (var member in members) member.JoinHousehold(home.Id);
    }

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent e) => Events.Add(e);
    }

    // ---------------- o assunto ----------------

    /// <summary>A sabe porque viveu; B, que conversa com A, passa a saber, com a distorção de uma passagem; C, que não conversa com
    /// ninguém, continua sem saber, mesmo na mesma cidade.</summary>
    [Fact]
    public void A_report_known_only_to_A_reaches_B_by_talking_and_never_C()
    {
        var world = World(GossipRules.Default with { TellBase = 1, MaxWitnesses = 0 });
        var a = Person(world, 1, Square);
        var b = Person(world, 2, Square);
        var c = Person(world, 3, Square);
        var ctx = Ctx(world);
        ctx.LogEvent(WorldEventKind.SexualAssault, "1|x");
        long fact = world.Facts.Single().Id.Value;
        Assert.Equal((0, -1L), (a.Psyche!.Heard!.Single().Hops, a.Psyche.Heard!.Single().From));
        Assert.Null(b.Psyche?.Heard);

        Gossip.Converse(world, a, b, world.CurrentDate.TotalHours, ctx);

        var heard = Assert.Single(b.Psyche!.Heard!);
        Assert.Equal((fact, 1, 1L, KnowledgeKind.Danger), (heard.Fact, heard.Hops, heard.From, heard.Kind));
        Assert.Null(c.Psyche?.Heard);
        Assert.Contains(DecisionContextBuilder.Build(world, b, ctx.CurrentTick).RelevantBeliefs, k => k.Kind == KnowledgeKind.Danger);
        Assert.Empty(DecisionContextBuilder.Build(world, c, ctx.CurrentTick).RelevantBeliefs);
        Assert.True(KnowledgeMechanic.DangerAt(world, b, Square, ctx.CurrentTick) > 0.2);
        Assert.Equal(0, KnowledgeMechanic.DangerAt(world, c, Square, ctx.CurrentTick));
        Assert.Contains(HeardFactText.Of(world, b), line => line.StartsWith("ouviu de n1:", StringComparison.Ordinal));
        Assert.Empty(HeardFactText.Of(world, c));
    }

    [Fact]
    public void One_conversation_carries_at_most_one_report_and_never_back_to_who_told_or_is_in_it()
    {
        var world = World(GossipRules.Default with { TellBase = 1 });
        var a = Person(world, 1, Square);
        var b = Person(world, 2, Square);
        long now = world.CurrentDate.TotalHours;
        for (int i = 0; i < 4; i++)
            Gossip.Learn(world, a, new HeardFact(100 + i, WorldEventKind.Marriage, KnowledgeKind.None, i == 3 ? 2 : 9, -1, now, 60 + i, 0, -1, now), GossipRules.Default);

        for (int talk = 1; talk <= 5; talk++)
        {
            Gossip.Converse(world, a, b, now + talk, Ctx(world));
            Assert.Equal(Math.Min(3, talk), b.Psyche!.Heard!.Count);
        }
        Assert.DoesNotContain(b.Psyche!.Heard!, h => h.Fact == 103); // é sobre ela mesma
        Assert.Equal(4, a.Psyche!.Heard!.Count);
    }

    /// <summary>A distorção é a da tradição oral: em muitas passagens, a fração que sai mudada fica perto da taxa do meio, e com a taxa em
    /// zero nenhuma muda.</summary>
    [Fact]
    public void Retelling_distorts_at_the_rate_of_oral_tradition()
    {
        double Changed(double rate)
        {
            var medium = HistoryRules.Default.MediumFidelityByType.ToDictionary(p => p.Key, p => p.Value);
            medium[Domain.History.Distortion.TransmissionMediumType.OralTradition] = medium[Domain.History.Distortion.TransmissionMediumType.OralTradition] with { DistortionRatePerHop = rate };
            var history = HistoryRules.Default with { MediumFidelityByType = medium };
            int changed = 0;
            for (long i = 0; i < 600; i++)
            {
                var world = World();
                var said = new Domain.History.Distortion.DistortedPayload([new NpcId(1), new NpcId(2)], 0.5, 1000, "", "", 0, KnowledgeKind.Danger);
                var heard = Simulation.History.Distortion.DistortionEngine.Retell(said, Domain.History.Distortion.TransmissionMediumType.OralTradition, history, world.Rng.OneShot($"t{i}"), world);
                if (heard.DistanceFromFact > 0) changed++;
            }
            return changed / 600.0;
        }
        Assert.Equal(0, Changed(0));
        double rate = HistoryRules.Default.MediumFidelityByType[Domain.History.Distortion.TransmissionMediumType.OralTradition].DistortionRatePerHop;
        Assert.InRange(Changed(rate), rate - 0.06, rate + 0.06);
    }

    [Fact]
    public void Old_uninteresting_news_is_forgotten_and_the_head_keeps_its_capacity()
    {
        var world = World();
        var a = Person(world, 1, Square);
        long now = world.CurrentDate.TotalHours;
        for (int i = 0; i < 12; i++) Gossip.Learn(world, a, Told(i, now, 40 + i), GossipRules.Default);
        Assert.Equal(GossipRules.Default.Capacity, a.Psyche!.Heard!.Count);
        Assert.Equal(46, a.Psyche.Heard!.Min(h => h.Magnitude));
        Gossip.Learn(world, a, Told(99, now + 400 * Day, 50), GossipRules.Default);
        Assert.Equal(99, Assert.Single(a.Psyche.Heard!).Fact);

        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(a.Psyche.Heard, restored.FindNpc(a.Id)!.Psyche!.Heard);

        static HeardFact Told(long id, long at, int magnitude) => new(id, WorldEventKind.Marriage, KnowledgeKind.None, 5, 6, at, magnitude, 1, 7, at);
    }

    // ---------------- a testemunha ----------------

    /// <summary>Pares da mesma semente: a mesma testemunha lembra do mesmo fato 30 dias e 3 anos depois. O erro médio cresce, e com a regra
    /// desligada a lembrança não muda.</summary>
    [Fact]
    public void The_error_of_a_witness_grows_with_time()
    {
        int grows = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var world = World(seed: seed);
            var witnesses = Enumerable.Range(1, 40).Select(i => Person(world, i, Square)).ToList();
            var subject = Person(world, 99, Square);
            long then = world.CurrentDate.TotalHours;
            double Error(long after) => witnesses.Average(w =>
            {
                var saw = new HeardFact(1, WorldEventKind.Homicide, KnowledgeKind.Danger, subject.Id.Value, -1, then, 60, 0, -1, then);
                var said = Testimony.RecallOf(world, w, saw, then + after);
                return Math.Abs(said.When - then) / (double)Day + Math.Abs(said.Magnitude - 60) + (said.Who == 99 ? 0 : 50);
            });
            double soon = Error(30 * Day), year = Error(360 * Day), late = Error(3 * 360 * Day);
            if (soon < year && year < late) grows++;

            var off = World(GossipRules.Default with { WitnessError = false }, seed: seed);
            var w0 = Person(off, 1, Square);
            var fact = new HeardFact(1, WorldEventKind.Homicide, KnowledgeKind.Danger, 99, -1, then, 60, 0, -1, then);
            Assert.Equal(fact, Testimony.RecallOf(off, w0, fact, then + 9000 * Day));
        }
        Assert.True(grows >= 18, $"{grows}/20");
    }

    [Fact]
    public void A_stranger_forgets_faster_than_kin_and_only_a_stranger_mistakes_the_person()
    {
        var world = World();
        var rules = GossipRules.Default;
        Assert.True(Testimony.LostPrecision(rules, 360 * Day, 1, 24) > Testimony.LostPrecision(rules, 360 * Day, 0, 24));
        var known = Person(world, 500, Square);
        int strangers = 0;
        for (long i = 1; i <= 200; i++)
        {
            var w = Person(world, i, Square);
            world.GetOrCreateRelationship(new RelationshipKey(w.Id, known.Id), 0); // alguém com quem confundir
            var own = new HeardFact(i, WorldEventKind.Homicide, KnowledgeKind.Danger, i, -1, 0, 60, 0, -1, world.CurrentDate.TotalHours);
            long later = world.CurrentDate.TotalHours + 2000 * Day;
            Assert.Equal(i, Testimony.RecallOf(world, w, own, later).Who); // de si mesmo ninguém se engana
            if (Testimony.RecallOf(world, w, own with { Who = 999 }, later).Who == 500) strangers++;
        }
        Assert.InRange(strangers, 40, 140);
    }

    [Fact]
    public void The_living_witness_of_history_recalls_with_error_only_when_the_rule_is_on()
    {
        foreach (bool on in new[] { true, false })
        {
            var world = World(GossipRules.Default with { WitnessError = on });
            var a = Person(world, 1, Square);
            long then = world.CurrentDate.TotalHours;
            var fact = new Fact(new FactId(1), then, WorldEventKind.Marriage, [a.Id], null, 0.7, "1|2");
            Assert.Equal(then, LivingMemoryWindow.Recall(fact, world).Tick);
            world.CurrentDate = world.CurrentDate.AddYears(10);
            var recall = LivingMemoryWindow.Recall(fact, world);
            Assert.Equal(on, recall.Tick != then);
            Assert.Equal(a.Id, recall.Participants[0]);
        }
    }

    // ---------------- a notícia da morte ----------------

    private sealed record Death(long? HouseKnewAfter, long? FriendKnewAfter, WorldState World, Npc Spouse);

    /// <summary>Uma pessoa morre em <paramref name="where"/>; em casa está o cônjuge. Avança hora a hora só a notícia e diz quando ele soube.</summary>
    private static Death Die(CellCoord where, bool witness = false, bool witnessKnowsFamily = false, GossipRules? rules = null, ulong seed = 7)
    {
        var world = World(rules, history: false, seed: seed);
        var dead = Person(world, 1, where);
        var spouse = Person(world, 2, Square);
        var friend = Person(world, 3, new CellCoord(30, 5));
        Home(world, dead, spouse);
        dead.Marry(spouse.Id);
        spouse.Marry(dead.Id);
        long now = world.CurrentDate.TotalHours;
        for (int i = 0; i < 60; i++) world.GetOrCreateRelationship(new RelationshipKey(friend.Id, dead.Id), now).ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
        for (int i = 0; i < 60; i++) world.GetOrCreateRelationship(new RelationshipKey(dead.Id, friend.Id), now).ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
        if (witness)
        {
            var saw = Person(world, 4, where);
            if (witnessKnowsFamily) world.GetOrCreateRelationship(new RelationshipKey(saw.Id, spouse.Id), now);
        }
        var system = new DeathNews();
        Simulation.Population.Lifecycle.NpcDeath.Apply(world, Ctx(world), dead, WorldEventKind.Accident);
        long? house = Knows(spouse) ? 0 : null, other = Knows(friend) ? 0 : null;
        for (int h = 1; h <= 8 * Day && (house is null || other is null); h++)
        {
            world.CurrentDate = world.CurrentDate.AddHours(1);
            foreach (var evt in world.Scheduler.Snapshot().Where(e => e.SystemName == DeathNews.SystemName && e.TargetMs / WorldMillis.PerHour == world.CurrentDate.TotalHours).ToList())
                system.HandleEvent(world, Ctx(world), evt);
            if (house is null && Knows(spouse)) house = h;
            if (other is null && Knows(friend)) other = h;
        }
        return new Death(house, other, world, spouse);

        static bool Knows(Npc npc) => npc.Psyche?.Memories.Any(m => m.Kind is LifeEventKind.SpouseDied or LifeEventKind.FriendDied) == true;
    }

    [Fact]
    public void A_death_away_from_home_without_a_witness_is_known_later_than_one_at_home()
    {
        var atHome = Die(Square);
        var away = Die(Far);
        Assert.Equal(0, atHome.HouseKnewAfter);
        Assert.True(away.HouseKnewAfter >= GossipRules.Default.SearchAfterHours, $"{away.HouseKnewAfter}");
        Assert.InRange(away.FriendKnewAfter!.Value, away.HouseKnewAfter!.Value, 7 * Day);
        Assert.Null(away.World.DeathNews); // todos já sabem: nada fica guardado
    }

    [Fact]
    public void A_witness_who_knows_the_family_brings_the_news_sooner_than_none_and_than_a_stranger()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            long none = Die(Far, seed: seed).HouseKnewAfter!.Value;
            long stranger = Die(Far, witness: true, seed: seed).HouseKnewAfter!.Value;
            long known = Die(Far, witness: true, witnessKnowsFamily: true, seed: seed).HouseKnewAfter!.Value;
            Assert.True(known > 0 && known < none && known < stranger, $"seed {seed}: {known} {stranger} {none}");
        }
    }

    [Fact]
    public void With_the_rule_off_everyone_mourns_at_once()
    {
        var off = Die(Far, rules: GossipRules.Disabled);
        Assert.Equal((0L, 0L), (off.HouseKnewAfter, off.FriendKnewAfter));
        Assert.Null(off.World.DeathNews);
    }

    /// <summary>Enquanto não sabe, a casa não está de luto, mas dá falta e se preocupa.</summary>
    [Fact]
    public void Until_the_news_arrives_the_house_worries_and_does_not_grieve()
    {
        var world = World(history: false);
        var dead = Person(world, 1, Far);
        var spouse = Person(world, 2, Square);
        Home(world, dead, spouse);
        dead.Marry(spouse.Id);
        spouse.Marry(dead.Id);
        Simulation.Population.Lifecycle.NpcDeath.Apply(world, Ctx(world), dead, WorldEventKind.Accident);
        Assert.Contains(world.DeathNews!.Of(dead.Id.Value)!.Waiting, w => w.Id == spouse.Id.Value);
        world = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)); // a espera atravessa o snapshot
        spouse = world.FindNpc(spouse.Id)!;
        Assert.Contains(world.DeathNews!.Of(dead.Id.Value)!.Waiting, w => w.Id == spouse.Id.Value);

        world.CurrentDate = world.CurrentDate.AddHours(GossipRules.Default.SearchAfterHours / 2);
        new DeathNews().HandleEvent(world, Ctx(world), new ScheduledEvent(1, world.CurrentDate.TotalMilliseconds, DeathNews.SystemName, $"{dead.Id.Value}|falta"));

        var affect = PsycheMechanic.AffectOf(world, spouse, world.CurrentDate.TotalHours);
        Assert.True(affect.Fear > 0.1 && affect.Grief == 0, $"{affect}");
    }

    [Fact]
    public void The_news_travels_through_a_stranger_who_talks_to_the_family()
    {
        var world = World(history: false);
        var sink = new Sink();
        var ctx = Ctx(world, sink);
        var dead = Person(world, 1, Far);
        var child = Person(world, 2, Square);
        child.RecordParents(dead.Id, null);
        var witness = Person(world, 3, Far);
        var gossip = Person(world, 4, Square);
        Simulation.Population.Lifecycle.NpcDeath.Apply(world, ctx, dead, WorldEventKind.Accident);

        Gossip.Converse(world, gossip, child, ctx.CurrentTick, ctx); // ainda ninguém contou nada
        Assert.Null(child.Psyche);
        Gossip.Converse(world, witness, gossip, ctx.CurrentTick, ctx);
        Gossip.Converse(world, gossip, child, ctx.CurrentTick, ctx);

        Assert.Equal(LifeEventKind.ParentDied, Assert.Single(child.Psyche!.Memories).Kind);
        Assert.Equal("2|1|conversa|4|0", Assert.Single(sink.Events, e => e.Kind == WorldEventKind.DeathNewsHeard).Payload);
    }

    /// <summary>O filho espera a notícia e ouve a morte como assunto de conversa, de alguém fora da lista de quem espalha a notícia: o luto
    /// começa ali, uma vez só.</summary>
    [Fact]
    public void Who_waits_for_the_news_and_hears_of_the_death_as_gossip_starts_to_grieve()
    {
        var world = World();
        var ctx = Ctx(world);
        var dead = Person(world, 1, Far);
        var child = Person(world, 2, Square);
        child.RecordParents(dead.Id, null);
        var teller = Person(world, 3, Square);
        Simulation.Population.Lifecycle.NpcDeath.Apply(world, ctx, dead, WorldEventKind.Accident);
        Assert.Contains(world.DeathNews!.Of(dead.Id.Value)!.Waiting, w => w.Id == child.Id.Value);
        teller.SetPsyche(PsycheState.Empty with
        {
            Heard = [new HeardFact(99, WorldEventKind.Accident, KnowledgeKind.None, dead.Id.Value, Knowledge.Nobody, ctx.CurrentTick, 90, 0, Knowledge.Nobody, ctx.CurrentTick)],
        });

        for (int i = 0; i < 400 && child.Psyche?.Heard is null; i++)
        {
            world.CurrentDate = world.CurrentDate.AddHours(1);
            Gossip.Converse(world, teller, child, world.CurrentDate.TotalHours, Ctx(world));
        }

        Assert.Equal(dead.Id.Value, Assert.Single(child.Psyche!.Heard!).Who);
        Assert.Equal(LifeEventKind.ParentDied, Assert.Single(child.Psyche.Memories).Kind);
        Assert.True(world.DeathNews?.Of(dead.Id.Value)?.Waiting.All(w => w.Id != child.Id.Value) ?? true);
    }

    /// <summary>A cria de um bicho com o número de uma pessoa não vira notícia sobre ela.</summary>
    [Fact]
    public void The_birth_of_an_animal_is_not_news_about_the_person_with_the_same_number()
    {
        foreach (var (source, known) in new[] { (Simulation.Ecology.FaunaLifecycleSystem.SystemName, false), (Simulation.Ecology.FloraLifecycleSystem.SystemName, false), ("NatalitySystem", true) })
        {
            var world = World();
            var mother = Person(world, 1, Square);
            Person(world, 2, Square);
            Person(world, 3, Square);
            Ctx(world).LogEvent(WorldEventKind.Birth, "1|2|3", sourceSystem: source);
            Assert.Equal(known, world.Facts.Count > 0); // #898: a cria não tem pessoa nenhuma, e pesa pouco para o registro
            Assert.Equal(known, mother.Psyche?.Heard is { Count: 1 });
        }
    }

    // ---------------- com quem ----------------

    /// <summary>Numa vila de verdade, a decisão de conversar guarda com quem foi, e a inspeção aponta a mesma pessoa, não o cônjuge por
    /// falta de dado. Sem alvo na conversa (como antes), o rastro não inventa ninguém.</summary>
    [Fact]
    public void The_trace_and_the_inspection_say_who_the_talk_was_with()
    {
        var (talked, targets, strangers) = Watch(withoutPartner: false);
        Assert.True(talked > 0 && targets > 0 && strangers > 0, $"rastros {talked}, alvos {targets}, fora do casal {strangers}");
        Assert.Equal(0, Watch(withoutPartner: true).Talked);

        static (int Talked, int Targets, int NotSpouse) Watch(bool withoutPartner)
        {
            var needs = ScenarioRunner.DefaultNeedsRules;
            var (world, clock) = ScenarioRunner.Create(3, initialPopulation: 60,
                needsRules: needs with { Psyche = needs.Psyche with { Gossip = GossipRules.Default with { TalkWithoutPartner = withoutPartner } } });
            world.ObservationRegistry.SetScope("test", LivingWorld.Simulation.Observation.SpaceScope.World()); // só quem é observado tem rastro
            int targets = 0, notSpouse = 0;
            for (int hour = 0; hour < 24 * 6; hour++)
            {
                clock.Run(world, 1);
                foreach (var npc in world.Npcs)
                {
                    if (npc is not { IsAlive: true, CurrentAction: ActionType.Socialize, LastTalk: { } talk } || talk.Tick < npc.ActionStartedAtTick) continue;
                    var target = LivingWorld.Simulation.Cities.Queries.NpcInspectionQuery.Inspect(world, npc.Id).Value!.ActionTarget;
                    Assert.Equal(("npc", talk.With.Value.ToString()), (target!.Kind, target.Id));
                    targets++;
                    if (npc.Spouse != talk.With) notSpouse++;
                }
            }
            int talked = world.Npcs.Sum(n => world.CognitionLog.RecentEntries(n.Id, int.MaxValue)
                .Count(e => e.With is { } with && e.Trace.Winner == ActionType.Socialize && with != n.Id));
            return (talked, targets, notSpouse);
        }
    }

    // ---------------- regra desligada ----------------

    private static string BaselinesDir => Path.Combine(LivingWorld.Tests.Unit.Cities.SandboxFixtures.RepoRoot(), "tests", "baselines");

    /// <summary>90 dias da vila padrão com história e a conversa desligada. O bloco sai da regra antes do hash: na vila de antes ele não existia. O lugar
    /// da oficina (#195), o poço (#194), a casa que abre a porta (#186), a técnica do prédio (#218), a visita a outra cidade (#204), a cozinha da carestia (#191) e a corte (#165) também vieram depois, e ficam desligados.</summary>
    private static Dictionary<int, string> WithoutGossip() => new[] { 1, 2, 3 }.ToDictionary(seed => seed, seed =>
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        var (world, clock) = ScenarioRunner.Create((ulong)seed, historyRules: HistoryRules.Default with { Towns = null }, // a história das cidades (#827) veio depois
            crimeRules: CrimeRules.Default with { Court = null },
            economyRules: ScenarioRunner.DefaultEconomyRules with { Circulation = null, InitialCoin = null, DayLabour = null, Reactive = null, Tenure = null, Credit = LivingWorld.Domain.Economy.CreditRules.Default }, // #170: nem o salário e o preço que reagem; #168: nem o destino da moeda; #172: nem o trabalho por dia; #903: a oficina de antes contratava sem olhar o caixa
            needsRules: needs with
            {
                Psyche = needs.Psyche with { Gossip = GossipRules.Disabled },
                DyingInSight = LivingWorld.Domain.Behavior.DyingInSightRules.Legacy, // #1214: na vila de antes todos fugiam do doente
                Provisioning = needs.Provisioning with { DependentHungerSendsShopper = false }, // #1215: e só a fome da criança mandava comprar
            },
            diseaseRules: LivingWorld.Domain.Health.DiseasePresets.PreIndustrial with { Evolution = null }, // #166: a vila de antes também não tinha doença que muda
            populationRules: ScenarioRunner.DefaultPopulationRules with { Transitions = null }, // #161: nem a tristeza no cuidado, nem o ciclo que falha, nem os gêmeos do mesmo óvulo
            familyRules: ScenarioRunner.DefaultFamilyRules with { Care = null, Marriage = null, Kin = null, SmallChild = null }, // #151, #192, #173 e #201: nem o cuidado de gestante e idoso, nem o casamento tardio, nem a criação fora de casa, nem a criança no colo
            cityLayout: ScenarioRunner.DefaultCityLayout with { Streets = ScenarioRunner.DefaultCityLayout.Streets with { Places = null, Wells = null, OpenHouses = null, Crafts = null, CityVisits = null } },
            dearthRules: new LivingWorld.Domain.Economy.DearthRules());
        clock.Run(world, 90 * Day);
        world.NeedsRules = world.NeedsRules with
        {
            Psyche = world.NeedsRules.Psyche with { Gossip = null },
            DyingInSight = null,
            Provisioning = world.NeedsRules.Provisioning with { DependentHungerSendsShopper = null },
        };
        // #175: a vila de antes levava no estado as regras da tecnologia por cidade, desligadas
        return OldSaves.HashWithOldTechnology(world, System.Text.Json.Nodes.JsonNode.Parse("""
            {"Enabled":false,"AxisNames":["pace","load","reach"],"AxisMax":7,"NoveltyThreshold":3,"PressureTravelTicks":4,"MinAffectedHouseholds":3,"MinSkill":20,"PrototypeResourceId":4,"PrototypeResourceCost":20,"PrototypeTicks":720,"PaceBonusPctPerPoint":8,"SpreadAffinity":10,"AxisCount":3}
            """)!);
    });

    /// <summary>Desligada, a vila é a de antes da #144: os hashes gravados saíram do código da <c>main</c> que ainda não tinha a conversa, com a mesma
    /// semente, 90 dias e história, e não deste.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void With_the_rule_off_the_world_has_the_hash_it_had_before_the_rule() =>
        BaselineFixture.AssertMatches(BaselinesDir, "world-without-gossip", WithoutGossip());

    /// <summary>Regrava só com <c>LW_RECORD_WITHOUT_GOSSIP=1</c>, à mão e fora de <c>scripts/refresh-world-hashes.sh</c>: regravado junto com os outros, o teste
    /// de cima se compararia com ele mesmo. Quem mudar o mundo confere antes que a mudança também vale com a conversa desligada.</summary>
    [Fact]
    public void Record_world_without_gossip_when_explicitly_requested()
    {
        if (Environment.GetEnvironmentVariable("LW_RECORD_WITHOUT_GOSSIP") == "1") BaselineFixture.Record(BaselinesDir, "world-without-gossip", WithoutGossip());
    }

    // ---------------- mundo salvo antes ----------------

    [Fact]
    public void A_world_saved_without_what_people_heard_opens_with_the_same_hash() =>
        SavedWorld.OpensWithout((world, npc) =>
        {
            world.NeedsRules = world.NeedsRules with { Psyche = world.NeedsRules.Psyche with { Gossip = GossipRules.Default } };
            npc.SetPsyche(npc.Psyche! with { Heard = [new HeardFact(1, WorldEventKind.Homicide, KnowledgeKind.Danger, 3, 4, 1, 80, 1, 2, 1, Far)] });
            world.DeathNewsBook().Entries.Add(new UnheardDeath { Dead = 9 });
        }, "DeathNews", "NeedsRules.Psyche.Gossip", "Npcs.0.Psyche.Heard");
}
