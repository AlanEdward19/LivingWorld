using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Multiverse;

/// <summary>#1174: quem zela pela história: o sorteio, o que ele nota, os degraus, os agentes e os acordos.</summary>
public class GuardianTests
{
    private static readonly CellCoord Alley = new(1, 1), Away = new(60, 60);
    private static readonly AlterationRules Trace = new() { Crossing = 0, FadePerDay = 0.002, DelayDays = 1, PreciseDays = 1 };
    private static readonly GuardianModel Plain = new()
    {
        Id = "teste",
        Names = ["Alguém"],
        Goals = [GuardianGoal.Order],
        Strictness = new(0.5, 0.5),
        Sense = new(1, 1),
        Agents = new(2, 2),
        Weaknesses = [GuardianWeakness.Veil],
        Says = "Pare.",
    };

    private static GuardianRules With(GuardianModel model) => new() { ObserveDays = 1, CatchChance = 1, TalkChance = 0, WeakTalkChance = 1, Models = [model] };

    private static WorldState World(ulong seed, GuardianRules? guardian, bool history = false)
    {
        var (world, clock) = ScenarioRunner.Create(seed, initialPopulation: 30, historyRules: history ? LivingWorld.Domain.History.HistoryRules.Default : null);
        world.UseMultiverse(new MultiverseRules { Alteration = Trace, Guardian = guardian });
        clock.Run(world, 48);
        return world;
    }

    /// <summary>Alguém de fora num beco, longe de todos. Quem o conduz é um jogador, para que ninguém responda por ele.</summary>
    private static (WorldState World, Npc Outsider) Visited(GuardianRules? rules, bool history = false)
    {
        var (home, there) = (World(9, null), World(77, rules, history));
        var body = Crossing.Arrive(there, Ctx(there), Crossing.Leave(home, Ctx(home), Adult(home), there.Seed));
        foreach (var npc in there.Npcs.Where(n => n is { IsAlive: true, IsAway: false })) Stand(there, npc, npc.Id == body.Id ? Alley : Away);
        Assert.True(body.Incarnate("jogador").IsSuccess);
        return (there, body);
    }

    private static void Stand(WorldState world, Npc npc, CellCoord at)
    {
        if (npc.Interior is not null) npc.ExitBuilding();
        npc.SetCurrentAction(ActionType.Idle, world.CurrentDate.TotalHours);
        npc.MoveTo(at, world.CurrentDate.TotalHours);
    }

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);
    private static void Days(WorldState world, int days) => new WorldClock([new PassageSystem()]).Run(world, 24 * days);
    private static Npc Adult(WorldState world, int index = 0) =>
        world.Npcs.Where(n => n is { IsAlive: true, IsAway: false } && n.AgeYears(world.CurrentDate) is > 20 and < 45 && world.Multiverse!.LinkOf(n.Id) is null).ElementAt(index);

    /// <summary>Um golpe que matou, contado sem matar ninguém de fato: o rastro é o do acontecimento.</summary>
    private static void Kill(WorldState world, Npc by, int victim = 0) =>
        Ctx(world).LogEvent(WorldEventKind.Assault, $"{by.Id.Value}|{Adult(world, victim).Id.Value}|vinganca|100|morto|0|-1", "test");

    private static void Loud(WorldState world, Npc by)
    {
        for (int i = 0; i < 3; i++) Kill(world, by, i);
    }

    private static GuardianCase? Open(WorldState world) => world.Multiverse!.Guardian?.Open;

    /// <summary>Vive dia a dia até o caso chegar a <paramref name="step"/> ou se fechar; devolve os degraus por que passou.</summary>
    private static List<GuardianStep> Until(WorldState world, GuardianStep step, int most = 120, Action? daily = null)
    {
        var steps = new List<GuardianStep>();
        for (int day = 0; day < most; day++)
        {
            Days(world, 1);
            if (Open(world) is not { } open)
            {
                if (steps.Count > 0) break;
                continue;
            }
            if (steps.Count == 0 || steps[^1] != open.Step) steps.Add(open.Step);
            if (open.Step >= step) break;
            daily?.Invoke();
        }
        return steps;
    }

    [Fact]
    public void Same_game_has_the_same_guardian_and_twenty_games_have_three_forms()
    {
        var drawn = Enumerable.Range(1, 20).Select(seed => Guardians.Draw(GuardianRules.Default, (ulong)seed)).ToList();
        Assert.True(drawn.Select(g => g.Form).Distinct().Count() >= 3);
        for (int i = 0; i < drawn.Count; i++)
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(drawn[i]), System.Text.Json.JsonSerializer.Serialize(Guardians.Draw(GuardianRules.Default, (ulong)(i + 1))));
        var (one, other) = (World(5, GuardianRules.Default), World(6, GuardianRules.Default));
        Guardians.Adopt(other, Guardians.Of(one)!);
        Assert.Equal(Guardians.Of(one)!.Name, Guardians.Of(other)!.Name);
    }

    [Fact]
    public void Small_change_brings_nobody()
    {
        var (world, outsider) = Visited(With(Plain));
        Kill(world, outsider); // abaixo do limiar: ninguém viu
        Assert.InRange(Alterations.SignalOf(world), 0.01, Trace.Threshold - 0.01);
        Days(world, 60);
        Assert.Null(world.Multiverse!.Guardian);
    }

    [Fact]
    public void Careful_visitor_is_warned_and_left_alone()
    {
        var (world, outsider) = Visited(With(Plain));
        Loud(world, outsider);
        Assert.Equal([GuardianStep.Observe, GuardianStep.Warn], Until(world, GuardianStep.Warn));
        var agents = Open(world)!.Agents;
        Assert.NotEmpty(agents);
        Assert.All(agents, a => Assert.True(world.FindNpc(a) is { IsAlive: true, IsAway: false }));
        Assert.Contains(world.CanonicalMemories, m => m.OwnerId == outsider.Id && m.Content.Contains("Pare.", StringComparison.Ordinal));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world))));
        Days(world, 60);
        Assert.Null(Open(world));
        Assert.False(outsider.IsAway);
        Assert.Empty(world.Multiverse!.Requests);
        Assert.All(agents, a => Assert.True(world.FindNpc(a)!.IsAway)); // foram embora
    }

    [Fact]
    public void Huge_change_is_only_warned_when_the_person_stops()
    {
        var (world, outsider) = Visited(With(Plain));
        for (int i = 0; i < 12; i++) Kill(world, outsider, i % 3);
        Assert.Equal([GuardianStep.Observe, GuardianStep.Warn], Until(world, GuardianStep.Warn));
        Assert.Equal(3, Alterations.ReadingOf(world, Guardians.Of(world)!.Sense)!.Size);
        long before = outsider.Wallet.Amount;
        Assert.Equal([GuardianStep.Warn], Until(world, GuardianStep.Follow, 60)); // o caso esfriou sem subir
        Assert.Null(Open(world));
        Assert.Equal((before, false, 0), (outsider.Wallet.Amount, outsider.IsAway, world.Multiverse!.Requests.Count));
    }

    [Fact]
    public void Who_is_hurt_after_the_warning_did_nothing_new()
    {
        var (world, outsider) = Visited(With(Plain), history: true);
        Loud(world, outsider);
        Until(world, GuardianStep.Warn);
        double before = Alterations.SignalOf(world);
        long me = outsider.Id.Value, other = Adult(world).Id.Value;
        foreach (var (kind, payload) in new[]
        {
            (WorldEventKind.Assault, $"{other}|{me}|vinganca|30|ferido|0|-1"),
            (WorldEventKind.DomesticViolence, $"{other}|{me}|conjuge|raiva|30|ferido|0|-1"),
            (WorldEventKind.Kidnapped, $"{other}|{me}|resgate|1|50|0|-1"),
            (WorldEventKind.KidnappingEnded, $"{me}|{other}|solto|3|0|-1"),
            (WorldEventKind.Banished, $"{me}|1|furto|expulso"),
            (WorldEventKind.CombatEncounterStarted, $"7|{other}|{me}"),
            (WorldEventKind.RunnerSeen, $"-1|{me}|1|1|20|correu"),
        })
        {
            Ctx(world).LogEvent(kind, payload, "test");
            Assert.True(before == Alterations.SignalOf(world), $"{kind}: a vítima não mexeu em nada");
        }
        Assert.Equal([GuardianStep.Warn], Until(world, GuardianStep.Follow, 10));
        foreach (var (kind, payload) in new[] { (WorldEventKind.CombatEncounterStarted, $"8|{me}|{other}"), (WorldEventKind.Marriage, $"{other}|{me}") })
        {
            double was = Alterations.SignalOf(world);
            Ctx(world).LogEvent(kind, payload, "test");
            Assert.True(Alterations.SignalOf(world) > was, $"{kind}: quem fez mexeu");
        }
        Ctx(world).LogEvent(WorldEventKind.Kidnapped, $"{me}|{other}|resgate|1|50|0|-1", "test");
        Assert.Contains(GuardianStep.Follow, Until(world, GuardianStep.Follow, 5)); // quem faz, sim
    }

    [Fact]
    public void Who_never_speaks_gives_a_sign_first_and_the_second_case_warns_too()
    {
        var (world, outsider) = Visited(With(Plain with { Never = [GuardianStep.Warn, GuardianStep.Follow, GuardianStep.Charge], Says = "Alguém olha." }));
        Loud(world, outsider);
        Until(world, GuardianStep.Warn);
        Assert.Equal((GuardianStep.Warn, true, false), (Open(world)!.Step, Open(world)!.Met, Open(world)!.Asks));
        Assert.Contains(world.CanonicalMemories, m => m.OwnerId == outsider.Id && m.Content.Contains("Alguém olha.", StringComparison.Ordinal));
        Assert.Empty(Guardians.AnswersOf(world, outsider));

        var (known, again) = Visited(With(Plain));
        Loud(known, again);
        Until(known, GuardianStep.Warn);
        known.TouchMultiverse().Guarded(known.Multiverse!.Guardian! with { Files = [new GuardianFile(again.Id, 2)] }); // já deu trabalho antes
        Assert.Equal([GuardianStep.Warn, GuardianStep.Intercept], Until(known, GuardianStep.Intercept, daily: () => Kill(known, again)));
        known.TouchMultiverse().Guarded(known.Multiverse!.Guardian! with { Open = Open(known)! with { Step = GuardianStep.Observe, Met = false, Asks = false, WaitMs = 0 } }); // outro caso, com a mesma pessoa
        Assert.Contains(GuardianStep.Warn, Until(known, GuardianStep.Warn, 5));
    }

    [Fact]
    public void Careless_visitor_climbs_every_step_and_is_sent_home()
    {
        var (world, outsider) = Visited(With(Plain));
        Loud(world, outsider);
        var steps = Until(world, GuardianStep.Capture, daily: () => Kill(world, outsider));
        Assert.Equal([GuardianStep.Observe, GuardianStep.Warn, GuardianStep.Follow, GuardianStep.Intercept, GuardianStep.Charge, GuardianStep.Capture], steps);
        var request = Assert.Single(world.Multiverse!.Requests);
        Assert.Equal((outsider.Id, world.Multiverse.LinkOf(outsider.Id)!.HomeSeed), (request.Npc, request.ToSeed!.Value));
    }

    [Fact]
    public void Agent_does_nothing_to_whom_it_cannot_see_and_loses_the_trail()
    {
        var (world, outsider) = Visited(With(Plain));
        Loud(world, outsider);
        Stand(world, outsider, Away); // saiu de onde mexeu
        Assert.Equal([GuardianStep.Observe], Until(world, GuardianStep.Warn, 100)); // abriu o caso, e nunca chegou a avisar
        Assert.Null(Open(world));
        Assert.DoesNotContain(world.CanonicalMemories, m => m.Content.Contains("Pare.", StringComparison.Ordinal));
    }

    [Fact]
    public void Hidden_signature_fools_who_reads_it()
    {
        var (world, outsider) = Visited(With(Plain));
        world.TouchMultiverse().Signed(new PersonSignature(outsider.Id, [], 0, 0, 0, Hidden: 0.9));
        Loud(world, outsider);
        Assert.Equal([GuardianStep.Observe], Until(world, GuardianStep.Warn, 100)); // abriu o caso, e nunca chegou a avisar
    }

    [Fact]
    public void Who_talks_well_convinces_an_agent_weak_to_words()
    {
        var (world, outsider) = Visited(With(Plain with { Weaknesses = [GuardianWeakness.Talk] }) with { WeakTalkChance = 1 });
        outsider.RewritePersonality(outsider.Personality with { Extroversion = 100, Agreeableness = 100 });
        Loud(world, outsider);
        Assert.DoesNotContain(GuardianStep.Follow, Until(world, GuardianStep.Follow, 60, () => Kill(world, outsider)));
        Assert.Equal(GuardianStep.Warn, Open(world)!.Step);
    }

    [Fact]
    public void Deal_kept_ends_the_case_and_deal_broken_climbs()
    {
        (WorldState, Npc) Warned()
        {
            var (world, outsider) = Visited(With(Plain));
            Loud(world, outsider);
            Until(world, GuardianStep.Warn);
            Assert.NotNull(Guardians.Answer(world, Ctx(world), Adult(world), GuardianAnswer.Mend)); // não é com ele
            Assert.Null(Guardians.Answer(world, Ctx(world), outsider, GuardianAnswer.Mend));
            return (world, outsider);
        }
        var (kept, _) = Warned();
        double before = Alterations.SignalOf(kept);
        Days(kept, 32);
        Assert.Null(Open(kept));
        Assert.True(Alterations.SignalOf(kept) < before - 0.4);

        var (broken, who) = Warned();
        Kill(broken, who);
        Days(broken, 1);
        Assert.True(Open(broken) is { Deal: null, Step: > GuardianStep.Warn });
    }

    [Fact]
    public void Person_nobody_plays_answers_by_personality()
    {
        GuardianAnswer? Answered(int meek)
        {
            var (world, outsider) = Visited(With(Plain));
            outsider.ReleaseController();
            outsider.RewritePersonality(outsider.Personality with { Impulsivity = 100 - meek, Ambition = 100 - meek, Agreeableness = meek, Conscientiousness = meek, Loyalty = meek, RiskAversion = 0 });
            Loud(world, outsider);
            Until(world, GuardianStep.Warn);
            Assert.Equal(GuardianStep.Warn, Open(world)!.Step);
            return Open(world)!.Deal;
        }
        Assert.Equal(GuardianAnswer.Mend, Answered(100));
        Assert.Null(Answered(0));
    }

    [Fact]
    public void Refusal_counts_once_and_who_was_not_met_has_nothing_to_answer()
    {
        var (world, outsider) = Visited(With(Plain));
        Loud(world, outsider);
        Until(world, GuardianStep.Warn);
        Assert.Null(Guardians.Answer(world, Ctx(world), outsider, GuardianAnswer.Refuse));
        Assert.NotNull(Guardians.Answer(world, Ctx(world), outsider, GuardianAnswer.Refuse));

        world.TouchMultiverse().Guarded(world.Multiverse!.Guardian! with { Open = Open(world)! with { Step = GuardianStep.Follow, Met = false, Asks = false } }); // seguido por engano, sem que ninguém falasse com ele
        Assert.Empty(Guardians.AnswersOf(world, outsider));
    }

    [Fact]
    public void Who_came_home_in_a_new_body_is_no_outsider()
    {
        var (world, outsider) = Visited(With(Plain));
        world.TouchMultiverse().Arrived(world.Multiverse!.LinkOf(outsider.Id)! with { HomeSeed = world.Seed });
        Loud(world, outsider);
        Assert.Equal(0, Alterations.SignalOf(world));

        var line = Branched(world);
        Loud(line, line.FindNpc(outsider.Id)!);
        Assert.Equal(0, Alterations.SignalOf(line)); // na linha que se separou ele também é de casa
    }

    [Fact]
    public void Trail_of_who_already_left_closes_the_case_and_no_stranger_pays_for_it()
    {
        var (world, culprit) = Visited(With(Plain));
        var home = World(10, null);
        var stranger = Crossing.Arrive(world, Ctx(world), Crossing.Leave(home, Ctx(home), Adult(home), world.Seed));
        Loud(world, culprit);
        Until(world, GuardianStep.Observe);
        long now = world.CurrentDate.TotalMilliseconds;
        world.TouchMultiverse().Guarded(world.Multiverse!.Guardian! with { Open = Open(world)! with { Suspect = stranger.Id, Step = GuardianStep.Follow, StepMs = now, Agents = [] } });
        Crossing.Leave(world, Ctx(world), culprit, 9);
        Days(world, 5);
        Assert.Null(Open(world));
        Assert.DoesNotContain(world.Multiverse!.Guardian!.Files ?? [], f => f.Npc == stranger.Id);
    }

    private static WorldState Branched(WorldState world)
    {
        var tree = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
        WorldFork.Rewrite(tree, new BranchId(1), "teste");
        return WorldSnapshot.Deserialize(tree.ToJsonString());
    }

    [Fact]
    public void Branched_line_keeps_the_trace_and_the_open_case()
    {
        var (world, outsider) = Visited(With(Plain));
        Loud(world, outsider);
        Until(world, GuardianStep.Warn);
        var line = Branched(world);
        Assert.Equal((Alterations.SignalOf(world), Open(world)!.Suspect, Guardians.Of(world)!.Name), (Alterations.SignalOf(line), Open(line)!.Suspect, Guardians.Of(line)!.Name));
        Days(line, 2);
        Assert.NotNull(Open(line)); // a paciência dele não acabou só porque a linha se dividiu
    }

    [Fact]
    public void Who_cleanses_leaves_no_trace_and_no_memory_of_the_visitor()
    {
        var (world, outsider) = Visited(With(Plain with { Goals = [GuardianGoal.Cleanse], Never = [GuardianStep.Warn, GuardianStep.Follow, GuardianStep.Charge] }));
        var friend = Adult(world);
        world.AddNpcMemory(friend.Id, LivingWorld.Domain.Llm.MemoryCategory.Episodic, "conheci alguém", 90, 0, [outsider.Id], Alley, 50);
        Loud(world, outsider);
        Assert.Equal(GuardianStep.Capture, Until(world, GuardianStep.Capture, daily: () => Kill(world, outsider))[^1]);
        Crossing.Settle(world, Crossing.Leave(world, Ctx(world), outsider, world.Multiverse!.LinkOf(outsider.Id)!.HomeSeed).CrossingId); // o hospedeiro o levou
        Days(world, 1);
        Assert.Null(Open(world));
        Assert.Equal(0, Alterations.SignalOf(world));
        Assert.DoesNotContain(world.CanonicalMemories, m => m.OwnerId == friend.Id && m.Participants.Contains(outsider.Id));
    }

    [Fact]
    public void Without_the_block_or_without_visitors_nothing_is_written()
    {
        var (world, outsider) = Visited(null);
        Loud(world, outsider);
        Days(world, 60);
        Assert.Null(world.Multiverse!.Guardian);
        var quiet = World(77, GuardianRules.Default);
        Kill(quiet, Adult(quiet), 1);
        Days(quiet, 60);
        Assert.Null(quiet.Multiverse!.Guardian);
    }

    [Theory]
    [InlineData("""{ "CatchChance": 2 }""", "Multiverse.Guardian.CatchChance")]
    [InlineData("""{ "Models": [] }""", "Multiverse.Guardian.Models")]
    [InlineData("""{ "Models": [{ "Id": "a", "Names": ["x"], "Sense": { "Min": 2, "Max": 1 } }] }""", "Multiverse.Guardian.Models[0].Sense.Max")]
    [InlineData("""{ "Models": [{ "Id": "a", "Names": [] }] }""", "Multiverse.Guardian.Models[0].Names")]
    [InlineData("""{ "Enabled": 3 }""", "Multiverse.Guardian.Enabled")]
    public void Wrong_rule_is_refused_naming_the_field(string guardian, string field) =>
        Assert.StartsWith(field, MultiverseScenarioBlock.Read($$"""{ "Multiverse": { "Guardian": {{guardian}} } }""").Error!, StringComparison.Ordinal);
}
