using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Shared.Baselines;
using LivingWorld.Tests.Shared.Snapshot;
using LivingWorld.Tests.Unit.Population;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>#145: memória e crença por tipo, lugar de perigo e crença por fusão. Cada comportamento tem o par na mesma semente.</summary>
public class KnowledgeTests
{
    private const long Day = 24;
    private static readonly Personality Mid = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;
    private static readonly CellCoord Spot = new(9, 9);

    private static WorldState World(KnowledgeRules? rules = null, int? capacity = null)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        needs = needs with { Psyche = needs.Psyche with { Knowledge = rules, MemoryCapacity = capacity ?? needs.Psyche.MemoryCapacity } };
        var world = new WorldState(
            ScenarioRunner.DefaultCalendar, 7, ScenarioRunner.DefaultMap(7), ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, needs, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, economyRules: ScenarioRunner.DefaultEconomyRules, familyRules: ScenarioRunner.DefaultFamilyRules);
        world.CurrentDate = WorldDate.Epoch(ScenarioRunner.DefaultCalendar).AddYears(80);
        return world;
    }

    private static Npc Person(WorldState world, long id = 1)
    {
        var npc = new Npc(new NpcId(id), $"n{id}", Sex.Female, world.CurrentDate.AddYears(-30), new CultureId(1), new CellCoord(0, 0),
            null, null, household: null, health: 100, personality: Mid, profession: new ProfessionType(1), currentLocation: new CellCoord(0, 0));
        world.AddNpc(npc);
        return npc;
    }

    // ---------------- lugar de perigo ----------------

    [Fact]
    public void Violence_somewhere_makes_that_place_dangerous_near_it_and_less_as_the_memory_fades()
    {
        var world = World();
        var npc = Person(world);
        long now = world.CurrentDate.TotalHours;
        PsycheMechanic.Experience(world, npc, LifeEventKind.Violence, 5, now, place: Spot);

        double here = KnowledgeMechanic.DangerAt(world, npc, Spot, now);
        double beside = KnowledgeMechanic.DangerAt(world, npc, new CellCoord(Spot.X + 1, Spot.Y), now);
        Assert.True(here > 0.5, $"{here}");
        Assert.InRange(beside, 0.01, here - 0.01);
        Assert.Equal(0, KnowledgeMechanic.DangerAt(world, npc, new CellCoord(Spot.X + 10, Spot.Y), now));
        Assert.InRange(KnowledgeMechanic.DangerAt(world, npc, Spot, now + 60 * Day), 0.1, here * 0.5);
        Assert.InRange(KnowledgeMechanic.PlaceAppeal(world, npc, Spot, now), 0.05, 0.6);
    }

    [Fact]
    public void Joy_and_the_rule_off_leave_no_place_in_the_memory()
    {
        var world = World();
        var npc = Person(world);
        PsycheMechanic.Experience(world, npc, LifeEventKind.Married, 5, world.CurrentDate.TotalHours, place: Spot);
        Assert.All(npc.Psyche!.Memories, m => Assert.Null(m.Place));

        var off = World(KnowledgeRules.Disabled);
        var other = Person(off);
        PsycheMechanic.Experience(off, other, LifeEventKind.Violence, 5, off.CurrentDate.TotalHours, place: Spot);
        Assert.All(other.Psyche!.Memories, m => Assert.Null(m.Place));
        Assert.Equal(1, KnowledgeMechanic.PlaceAppeal(off, other, Spot, off.CurrentDate.TotalHours));
    }

    /// <summary>Par na mesma semente: os adultos que lembram de violência no largo passam menos horas nele que os mesmos adultos sem a
    /// lembrança. As duas vilas só diferem nas lembranças.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void People_who_remember_danger_in_the_square_go_there_less_than_their_controls()
    {
        var pairs = ParallelSeeds.Map(1, 20, seed => (Fear: HoursInSquare(seed, remember: true), Control: HoursInSquare(seed, remember: false)));
        int less = pairs.Count(p => p.Fear < p.Control);
        Assert.True(less >= 18, $"{less}/20: " + string.Join(" ", pairs.Select(p => $"{p.Fear}<{p.Control}")));
    }

    private static int HoursInSquare(ulong seed, bool remember)
    {
        var (world, clock) = ScenarioRunner.Create(seed);
        clock.Run(world, 2 * Day);
        var square = world.Cities[0].Location;
        var adults = world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) is >= 18 and < 60).Select(n => n.Id).ToList();
        if (remember)
            foreach (var id in adults) // só a lembrança, sem a emoção do dia (o medo e o luto já mudam a rotina por outro caminho)
                PsycheMechanic.Remember(world, world.FindNpc(id)!, LifeEventKind.Violence, 0, world.CurrentDate.TotalHours, 90, square);
        int hours = 0;
        for (int h = 0; h < 30 * Day; h++)
        {
            clock.Run(world, 1);
            foreach (var id in adults)
                if (world.FindNpc(id) is { IsAlive: true } npc && npc.CurrentLocation == square && npc.CurrentAction is ActionType.Socialize or ActionType.Idle)
                    hours++;
        }
        return hours;
    }

    // ---------------- crença de escassez ----------------

    /// <summary>Par na mesma semente, sobre o mesmo estado da vila: as mesmas pessoas, na mesma hora, com e sem o relato tipado de fome da
    /// cidade. Com ele escolhem comprar mais vezes e nunca trocam a compra por outra coisa (a direção da regra de texto, +40 em Comprar).
    /// O total comprado pela vila em 30 dias não muda com a crença (medido): a despensa e a renda o limitam, não a vontade.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void A_typed_scarcity_belief_makes_people_choose_to_buy_more()
    {
        var pairs = ParallelSeeds.Map(1, 20, BuyingChoices);
        int more = pairs.Count(p => p.Belief > p.Control);
        Assert.True(more >= 18, $"{more}/20: " + string.Join(" ", pairs.Select(p => $"{p.Belief}>{p.Control}")));
        Assert.All(pairs, p => Assert.Equal(0, p.Lost));
    }

    private static (int Belief, int Control, int Lost) BuyingChoices(ulong seed)
    {
        var (world, clock) = ScenarioRunner.Create(seed);
        clock.Run(world, 200 * Day);
        IReadOnlyList<Knowledge> scarcity = [new Knowledge(KnowledgeKind.Scarcity, Importance: 90)];
        int belief = 0, control = 0, lost = 0;
        for (int h = 0; h < 20 * Day; h += 3)
        {
            clock.Run(world, 3);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.AgeYears(world.CurrentDate) < 18) continue;
                var ctx = DecisionContextBuilder.Build(world, npc, world.CurrentDate.TotalHours);
                bool Buys(DecisionContext c) => BehaviorDecisionSystem.SelectByUtility(c, world.NeedsRules, world.EconomyRules, null).Action == ActionType.Buy;
                bool with = Buys(ctx with { RelevantBeliefs = scarcity }), without = Buys(ctx with { RelevantBeliefs = [] });
                if (with) belief++;
                if (without) control++;
                if (without && !with) lost++;
            }
        }
        return (belief, control, lost);
    }

    // ---------------- fusão em crença ----------------

    [Fact]
    public void A_full_memory_fuses_weak_repeated_wrongs_by_one_person_into_a_belief_about_them()
    {
        var world = World(capacity: 4);
        var npc = Person(world);
        long now = world.CurrentDate.TotalHours;
        npc.SetPsyche(PsycheState.Empty with
        {
            Memories =
            [
                new(LifeEventKind.Robbed, 7, now - 900 * Day, 30, now - 900 * Day),
                new(LifeEventKind.Betrayed, 7, now - 800 * Day, 35, now - 800 * Day),
                new(LifeEventKind.Married, 3, now - 700 * Day, 80, now - 700 * Day),
                new(LifeEventKind.ChildBorn, 4, now - 600 * Day, 60, now - 600 * Day),
            ],
        });

        PsycheMechanic.Remember(world, npc, LifeEventKind.Hired, 0, now, 25);

        var belief = Assert.Single(npc.Psyche!.Beliefs!);
        Assert.Equal((KnowledgeKind.Betrayal, 7L, 2), (belief.Kind, belief.Person, belief.Evidence));
        Assert.DoesNotContain(npc.Psyche.Memories, m => m.Other == 7);
        Assert.Contains(npc.Psyche.Memories, m => m.Kind == LifeEventKind.Hired);
        Assert.Contains(npc.Psyche.Memories, m => m.Kind == LifeEventKind.Married);
        Assert.True(PsycheMechanic.GrudgeAgainst(world, npc, 7, now) > 0.1);
        Assert.Equal(0, PsycheMechanic.GrudgeAgainst(world, npc, 8, now));
        Assert.True(PsycheMechanic.Wariness(world, npc, now) > 0.1);
    }

    [Fact]
    public void Repeated_hunger_in_the_same_season_becomes_a_seasonal_scarcity_belief_that_weighs_more_in_it()
    {
        var world = World(capacity: 2);
        var npc = Person(world);
        long year = world.Calendar.HoursPerYear;
        long now = world.CurrentDate.TotalHours / year * year + 10 * Day; // começo do ano: primeiro quarto
        npc.SetPsyche(PsycheState.Empty with
        {
            Memories = [new(LifeEventKind.Famine, 0, now - 4 * year, 30, now - 3 * year), new(LifeEventKind.Married, 3, now - year, 80, now - year)],
        });

        PsycheMechanic.Remember(world, npc, LifeEventKind.Hired, 0, now, 25);

        var belief = Assert.Single(npc.Psyche!.Beliefs!);
        Assert.Equal((KnowledgeKind.Scarcity, 0, Knowledge.Nobody), (belief.Kind, belief.Season, belief.Person));
        double inSeason = PsycheMechanic.HoardFactor(world, npc, now), offSeason = PsycheMechanic.HoardFactor(world, npc, now + year / 2);
        Assert.True(inSeason > offSeason && offSeason > 1, $"{inSeason} {offSeason}");
    }

    [Fact]
    public void Without_repetition_or_with_the_rule_off_a_full_memory_behaves_as_before()
    {
        foreach (var (rules, second) in new[] { (KnowledgeRules.Default, LifeEventKind.Fired), (KnowledgeRules.Disabled, LifeEventKind.Betrayed) })
        {
            var world = World(rules, capacity: 2);
            var npc = Person(world);
            long now = world.CurrentDate.TotalHours;
            npc.SetPsyche(PsycheState.Empty with
            {
                Memories = [new(LifeEventKind.Robbed, 7, now - 900 * Day, 20, now - 900 * Day), new(second, 7, now - 800 * Day, 35, now - 800 * Day)],
            });
            PsycheMechanic.Remember(world, npc, LifeEventKind.Hired, 0, now, 60);
            Assert.Null(npc.Psyche!.Beliefs);
            Assert.Equal(new[] { LifeEventKind.Hired, second }.Order(), npc.Psyche.Memories.Select(m => m.Kind).Order());
        }
    }

    [Fact]
    public void Beliefs_stay_within_their_capacity_and_survive_a_snapshot()
    {
        var world = World(KnowledgeRules.Default with { BeliefCapacity = 2 }, capacity: 2);
        var npc = Person(world);
        long now = world.CurrentDate.TotalHours;
        for (long who = 10; who < 16; who++)
        {
            npc.SetPsyche(npc.Psyche is { } p
                ? p with { Memories = Pair(who) }
                : PsycheState.Empty with { Memories = Pair(who) });
            PsycheMechanic.Remember(world, npc, LifeEventKind.Hired, 0, now, 25);
        }
        Assert.Equal(2, npc.Psyche!.Beliefs!.Count);

        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(npc.Psyche.Beliefs, restored.FindNpc(npc.Id)!.Psyche!.Beliefs);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(restored));

        EpisodicMemory[] Pair(long who) =>
        [
            new(LifeEventKind.Robbed, who, now - 900 * Day, (int)(20 + who), now - 900 * Day, Spot),
            new(LifeEventKind.Betrayed, who, now - 800 * Day, 35, now - 800 * Day),
        ];
    }

    // ---------------- tipo vem do motor ----------------

    [Fact]
    public void A_warning_in_conversation_is_danger_only_when_the_speaker_knows_one_and_keeps_its_place()
    {
        var world = World();
        var knows = Person(world, 1);
        var ignorant = Person(world, 2);
        long now = world.CurrentDate.TotalHours;
        PsycheMechanic.Experience(world, knows, LifeEventKind.Violence, 5, now, place: Spot);
        var turn = new ValidatedLlmTurn("Cuidado, há perigo e fome lá no moinho!", "neutral", "warn", [], []);

        new ConversationEffectsApplier().Apply(world, knows, now, turn);
        new ConversationEffectsApplier().Apply(world, ignorant, now, turn);
        new ConversationEffectsApplier().Apply(world, knows, now, turn with { Intent = "answer" });

        Assert.Equal([KnowledgeKind.Danger, null, null], world.VolatileMemories.Select(m => m.Kind));
        Assert.Equal((Spot, new NpcId(5)), (world.VolatileMemories[0].Location, world.VolatileMemories[0].Subject!.Value));
        Assert.Empty(DecisionContextBuilder.Build(world, ignorant, now).RelevantMemories); // as palavras do texto não decidem
    }

    [Fact]
    public void The_type_of_a_fact_crosses_every_distortion_hop()
    {
        var fact = new Fact(new FactId(1), 5, WorldEventKind.Starvation, [new NpcId(1), new NpcId(2)], null, 0.9, "1|causa");
        var payload = LivingWorld.Simulation.History.Distortion.DistortionEngine.FromFact(fact);
        foreach (var op in Enum.GetValues<LivingWorld.Domain.History.Distortion.DistortionOperator>())
            Assert.Equal(KnowledgeKind.Scarcity,
                LivingWorld.Simulation.History.Distortion.DistortionEngine.Apply(op, payload with { MoralSeed = "" }, World().Rng.StreamFor("t", (long)op)).Kind);
    }

    [Fact]
    public void Recall_uses_the_owner_index_and_the_type_and_ignores_untyped_text()
    {
        var world = World();
        var npc = Person(world, 1);
        var other = Person(world, 2);
        void Add(Npc owner, string text, int importance, KnowledgeKind kind) => world.AddNpcMemory(owner.Id, MemoryCategory.Semantic, text,
            importance, world.CurrentDate.TotalHours, [], Spot, 50, kind);
        Add(npc, "perigo, traição, fome", 100, KnowledgeKind.None);
        Add(npc, "x", 30, KnowledgeKind.Betrayal);
        Add(npc, "x", 30, KnowledgeKind.Scarcity);
        Add(other, "x", 90, KnowledgeKind.Danger);

        var hungry = KnowledgeMechanic.Recall(world, npc.Id, new NeedsSnapshot(10, 90, 90, 90), 5, LlmRules.Default);
        var lonely = KnowledgeMechanic.Recall(world, npc.Id, new NeedsSnapshot(90, 90, 90, 10), 1, LlmRules.Default);
        Assert.Equal([KnowledgeKind.Scarcity, KnowledgeKind.Betrayal], hungry.Select(k => k.Kind));
        Assert.Equal([KnowledgeKind.Betrayal], lonely.Select(k => k.Kind));
    }

    [Fact]
    public void Compaction_keeps_type_person_and_place()
    {
        var world = World();
        var npc = Person(world);
        void Add(KnowledgeKind kind, long who, CellCoord where) => world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, "t", 10, 0, [], where, 50, kind, new NpcId(who));
        Add(KnowledgeKind.Danger, 5, Spot);
        Add(KnowledgeKind.Danger, 5, Spot);
        Add(KnowledgeKind.Danger, 5, new CellCoord(1, 1));
        Add(KnowledgeKind.Betrayal, 5, Spot);
        MemoryCompactionJob.Compact(world);
        Assert.Equal(3, world.VolatileMemories.Count);
        Assert.Equal(2, world.VolatileMemories.Count(m => m.Kind == KnowledgeKind.Danger));
        Assert.Equal(3, world.TypedMemoriesOf(npc.Id).Count);
    }

    /// <summary>Um mundo de verdade gravado pela main ee496666, antes do tipo: sandbox com uma briga (quem apanhou e quem acudiu), um sumiço
    /// e um reencontro, todos memória canônica. Abre com o hash com que foi gravado, no JSON e no posicional.</summary>
    [Fact]
    public void A_world_saved_before_the_type_opens_with_the_hash_it_was_saved_with()
    {
        string dir = Path.Combine(LivingWorld.Tests.Unit.Cities.SandboxFixtures.RepoRoot(), "tests", "fixtures", "mente");
        using var text = new StreamReader(new System.IO.Compression.GZipStream(
            File.OpenRead(Path.Combine(dir, "mundo-antes-do-tipo.json.gz")), System.IO.Compression.CompressionMode.Decompress));
        string saved = text.ReadToEnd();
        var json = WorldSnapshot.Deserialize(saved);
        var positional = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(File.ReadAllBytes(Path.Combine(dir, "mundo-antes-do-tipo.bin")));

        foreach (var world in new[] { json, positional })
        {
            Assert.Equal("2beb3951800acb3e1343039ddad902fa25e44515b5a058ec7b1ac85d2c83bae9", OldSaves.HashBeforeConversion(world));
            Assert.Equal(5, world.CanonicalMemories.Count);
            Assert.All(world.CanonicalMemories, m => Assert.Null(m.Kind));
        }
    }

    /// <summary>Os campos novos tirados do que foi gravado: o mundo é o de quem nunca os teve, no JSON e no posicional.</summary>
    [Fact]
    public void Without_the_new_fields_a_saved_world_is_the_one_that_never_had_them()
    {
        WorldState Lived(bool typed)
        {
            var world = World(typed ? KnowledgeRules.Default : null);
            var npc = Person(world);
            world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, "apanhou", 70, 1, [npc.Id], Spot, 50,
                typed ? KnowledgeKind.Danger : KnowledgeKind.None, typed ? new NpcId(5) : null);
            npc.SetPsyche(PsycheState.Empty with
            {
                Memories = [new(LifeEventKind.Violence, 5, 1, 70, 1, typed ? Spot : null, typed ? 1 : null)],
                Beliefs = typed ? [new PersonalBelief(KnowledgeKind.Betrayal, 5, null, -1, 40, 2, 1)] : null,
            });
            return world;
        }
        string hash = WorldSnapshot.CanonicalHash(Lived(typed: false));
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(Lived(typed: true)))!;
        Assert.NotEqual(hash, WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved.ToJsonString())));

        var memory = saved["CanonicalMemories"]![0]!.AsObject();
        Assert.True(memory.Remove("Kind") & memory.Remove("Subject"));
        var psyche = saved["Npcs"]![0]!["Psyche"]!.AsObject();
        Assert.True(psyche.Remove("Beliefs") & psyche["Memories"]![0]!.AsObject().Remove("Place") & psyche["Memories"]![0]!.AsObject().Remove("MarkedTick"));
        Assert.True(saved["NeedsRules"]!["Psyche"]!.AsObject().Remove("Knowledge"));

        var opened = WorldSnapshot.Deserialize(saved.ToJsonString());
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(opened));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(
            LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(opened, out _))));
    }

    /// <summary>O NPC fala de perigo, fome e traição sem conhecer nenhum: o motor guarda sem tipo. Salvar e reabrir não muda isso, e o mundo
    /// reaberto vive como o que não fechou.</summary>
    [Fact]
    public void Words_never_become_a_type_when_the_world_is_saved_and_opened()
    {
        WorldState Lived(Func<WorldState, WorldState> reopen)
        {
            var (world, clock) = ScenarioRunner.Create(7);
            clock.Run(world, 2 * Day);
            var adults = world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) >= 18).ToList();
            foreach (var npc in adults)
                foreach (string text in new[] { "há perigo no moinho", "foi traído na colheita", "a fome voltou" })
                    new ConversationEffectsApplier().Apply(world, npc, world.CurrentDate.TotalHours, new ValidatedLlmTurn(text, "neutral", "warn", [], []));
            world = reopen(world);
            Assert.Equal(3 * adults.Count, world.VolatileMemories.Count);
            Assert.All(world.VolatileMemories, m => Assert.Null(m.Kind));
            var (_, resumed) = ScenarioRunner.Create(7);
            resumed.Run(world, 10 * Day);
            return world;
        }

        string kept = WorldSnapshot.CanonicalHash(Lived(world => world));
        Assert.Equal(kept, WorldSnapshot.CanonicalHash(Lived(world => WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)))));
        Assert.Equal(kept, WorldSnapshot.CanonicalHash(Lived(world => LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(
            LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _)))));
    }

    // ---------------- depois da briga ----------------

    /// <summary>Uma agressão sem repetição: a pessoa evita o largo por semanas, volta a passar ali em meses e a lembrança fica por anos.</summary>
    [Fact]
    public void After_one_assault_the_place_is_avoided_for_months_and_not_for_years()
    {
        var world = World();
        var npc = Person(world);
        long now = world.CurrentDate.TotalHours;
        PsycheMechanic.Remember(world, npc, LifeEventKind.Violence, 5, now, 75, Spot);
        world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, "x", 70, now, [], Spot, 50, KnowledgeKind.Danger, new NpcId(5));

        int refuses = Enumerable.Range(0, 3000).First(d => !KnowledgeMechanic.Shuns(world, npc, Spot, now + d * Day));
        int over = Enumerable.Range(0, 3000).First(d => KnowledgeMechanic.PlaceAppeal(world, npc, Spot, now + d * Day) > 0.9);

        Assert.InRange(refuses, 30, 120);
        Assert.InRange(over, refuses, 240);
        Assert.True(PsycheMechanic.StrengthOf(world.NeedsRules.Psyche, npc.Psyche!.Memories[0], now + 720 * Day, 24) > 30);
    }

    [Fact]
    public void A_repeated_assault_keeps_the_place_avoided_longer_than_a_single_one()
    {
        int Days(int times)
        {
            var world = World();
            var npc = Person(world);
            long now = world.CurrentDate.TotalHours;
            for (int i = 0; i < times; i++) PsycheMechanic.Remember(world, npc, LifeEventKind.Violence, 5, now + i * Day, 75, Spot);
            return Enumerable.Range(0, 5000).First(d => !KnowledgeMechanic.Shuns(world, npc, Spot, now + (times + d) * Day));
        }
        Assert.True(Days(3) > 2 * Days(1), $"{Days(3)} {Days(1)}");
    }

    /// <summary>Rever o agressor por outro motivo reaviva a lembrança, não o medo do lugar: um susto só continua um susto só.</summary>
    [Fact]
    public void Meeting_the_same_person_for_another_reason_does_not_prolong_the_fear_of_the_place()
    {
        int Days(bool meets)
        {
            var world = World();
            var npc = Person(world);
            long now = world.CurrentDate.TotalHours;
            PsycheMechanic.Remember(world, npc, LifeEventKind.Violence, 5, now, 60, Spot);
            if (meets)
                for (int day = 30; day <= 60; day += 10) PsycheMechanic.Remember(world, npc, LifeEventKind.AidReceived, 5, now + day * Day, 60);
            var memory = npc.Psyche!.Memories[0];
            Assert.Equal((meets, (long?)null), (memory.RehearsedTick > memory.Tick, memory.MarkedTick));
            return Enumerable.Range(0, 5000).First(d => KnowledgeMechanic.PlaceAppeal(world, npc, Spot, now + d * Day) > 0.9);
        }
        Assert.InRange(Days(meets: true), Days(meets: false), Days(meets: false) * 3 / 2);
    }

    [Theory]
    [InlineData(-0.1), InlineData(1.1), InlineData(double.NaN)]
    public void Thresholds_outside_zero_to_one_are_refused(double value)
    {
        Assert.Contains("FleeFrom", (KnowledgeRules.Default with { FleeFrom = value }).Validate());
        Assert.Contains("DangerRefuses", (KnowledgeRules.Default with { DangerRefuses = value }).Validate());
        Assert.Null(KnowledgeRules.Default.Validate());
    }

    [Fact]
    public void The_urge_to_leave_after_a_threat_or_betrayal_fades_in_days()
    {
        foreach (var kind in new[] { KnowledgeKind.Danger, KnowledgeKind.Betrayal })
        {
            var world = World();
            var npc = Person(world);
            long now = world.CurrentDate.TotalHours;
            world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, "x", 70, now, [], Spot, 50, kind, new NpcId(5));
            var rules = world.NeedsRules.Psyche.KnowledgeOrDefault;
            double Alarm(int days) => KnowledgeMechanic.AlarmOf(rules,
                Assert.Single(DecisionContextBuilder.Build(world, npc, now + days * Day).RelevantMemories), now + days * Day);
            ActionType Chosen(int days, bool remembers)
            {
                var ctx = DecisionContextBuilder.Build(world, npc, now + days * Day);
                return BehaviorDecisionSystem.SelectByUtility(remembers ? ctx : ctx with { RelevantMemories = [] }, world.NeedsRules, world.EconomyRules, null).Action;
            }

            Assert.True(Alarm(0) > Alarm(2) && Alarm(2) > 0, $"{Alarm(0)} {Alarm(2)}");
            Assert.Equal(ActionType.Travel, Chosen(0, remembers: true));
            Assert.NotEqual(ActionType.Travel, Chosen(0, remembers: false));
            foreach (int days in new[] { 7, 2000 })
            {
                Assert.Equal(0, Alarm(days));
                Assert.Equal(Chosen(days, remembers: false), Chosen(days, remembers: true));
            }
        }
    }

    /// <summary>Par na mesma semente: todos os adultos com a lembrança canônica de uma agressão (a de <c>PlayerCombat</c>) contra os mesmos sem
    /// ela. Passada a primeira semana, comem, dormem e viajam como os outros.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void After_the_first_week_who_was_assaulted_eats_and_sleeps_like_the_others()
    {
        var pairs = ParallelSeeds.Map(1, 20, seed => (Hurt: Routine(seed, hurt: true), Control: Routine(seed, hurt: false)));
        string all = string.Join(" ", pairs.Select(p => $"{p.Hurt}/{p.Control}"));
        Assert.True(pairs.Count(p => Same(p.Hurt.Eat, p.Control.Eat) && Same(p.Hurt.Sleep, p.Control.Sleep) && Same(p.Hurt.Travel, p.Control.Travel)) >= 18, all);
        static bool Same(int a, int b) => Math.Abs(a - b) <= Math.Max(10, b / 10);
    }

    private static (int Eat, int Sleep, int Travel) Routine(ulong seed, bool hurt)
    {
        var (world, clock) = ScenarioRunner.Create(seed);
        clock.Run(world, 2 * Day);
        var adults = world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) is >= 18 and < 60).Select(n => n.Id).ToList();
        if (hurt)
            foreach (var id in adults)
                world.AddNpcMemory(id, MemoryCategory.Episodic, "x", 70, world.CurrentDate.TotalHours, [], new CellCoord(-50, -50), 50, KnowledgeKind.Danger);
        clock.Run(world, 7 * Day);
        int eat = 0, sleep = 0, travel = 0;
        for (int h = 0; h < 30 * Day; h++)
        {
            clock.Run(world, 1);
            foreach (var id in adults)
                if (world.FindNpc(id) is { IsAlive: true } npc)
                    _ = npc.CurrentAction switch { ActionType.Eat => eat++, ActionType.Sleep => sleep++, ActionType.Travel => travel++, _ => 0 };
        }
        return (eat, sleep, travel);
    }

    // ---------------- mundo ----------------

    /// <summary>Sem lembrança nenhuma guardada, a regra ligada e a desligada dão o mesmo mundo; com lembranças, a regra muda o mundo.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void With_empty_memories_the_rule_changes_nothing_and_with_memories_it_does()
    {
        string Hash(KnowledgeRules rules, int capacity)
        {
            var needs = ScenarioRunner.DefaultNeedsRules;
            var (world, clock) = ScenarioRunner.Create(3, needsRules: needs with { Psyche = needs.Psyche with { Knowledge = rules, MemoryCapacity = capacity } });
            clock.Run(world, 3 * world.Calendar.HoursPerYear);
            var node = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
            node.Remove("NeedsRules"); // os braços diferem nela por construção
            return node.ToJsonString();
        }
        Assert.Equal(Hash(KnowledgeRules.Disabled, 0), Hash(KnowledgeRules.Default, 0));
        Assert.NotEqual(Hash(KnowledgeRules.Disabled, 12), Hash(KnowledgeRules.Default, 12));
    }

    /// <summary>Mundo sem jogador, 10 anos, 20 sementes: os adultos lembram, dentro do teto, e a distribuição é a gravada.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    [Trait("Baseline", "World")] // #583: conferido em todo PR (scripts/world-baselines.sh)
    public void Adults_of_a_world_without_players_remember_within_the_budget()
    {
        var actual = Measured();
        Assert.All(actual.Values, m =>
        {
            Assert.True(m.MeanPerAdult > 0);
            Assert.InRange(m.Most, 1, ScenarioRunner.DefaultNeedsRules.Psyche.MemoryCapacity);
            Assert.InRange(m.MostBeliefs, 0, KnowledgeRules.Default.BeliefCapacity);
        });
        BaselineFixture.AssertMatches(BaselinesDir, "episodic-memory", actual);
    }

    /// <summary>Regrava só com <c>LW_RECORD_VILLAGE_DECADE=1</c> (<c>scripts/refresh-world-hashes.sh</c>).</summary>
    [Fact, Trait("Category", "Scenario")]
    public void Record_village_decade_memories_when_explicitly_requested()
    {
        if (Environment.GetEnvironmentVariable("LW_RECORD_VILLAGE_DECADE") == "1") BaselineFixture.Record(BaselinesDir, "episodic-memory", Measured());
    }

    private static Dictionary<int, DefaultVillageDecade.Memories> Measured() =>
        DefaultVillageDecade.Runs.ToDictionary(r => (int)r.Seed, r => r.Remembered);

    private static readonly string BaselinesDir = Path.Combine(RepoRoot(), "tests", "baselines");

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("raiz do repositório não encontrada");
    }
}
