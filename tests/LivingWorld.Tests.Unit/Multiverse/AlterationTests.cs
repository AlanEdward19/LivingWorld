using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Multiverse;

/// <summary>#1173: alterar a história deixa rastro; quem o percebe, quando e com que precisão.</summary>
public class AlterationTests
{
    private const string Thread = "fio";
    private static readonly CellCoord Alley = new(1, 1), Away = new(60, 60);
    private static readonly AlterationRules Rules = new() { Crossing = 0, Perceivers = [new() { Power = Thread }] };

    private static WorldState World(ulong seed, AlterationRules? rules)
    {
        var (world, clock) = ScenarioRunner.Create(seed, initialPopulation: 30, extraordinary: new ExtraordinaryScenarioData(true,
            [new PowerDescriptor(Thread, "test", ["attribute.strength:1"], "Passive", [], "Guaranteed", [], [], [], [])]));
        world.UseMultiverse(new MultiverseRules { Alteration = rules });
        clock.Run(world, 48);
        return world;
    }

    /// <summary>Uma vila em que alguém de fora acaba de chegar, sozinho no beco.</summary>
    private static (WorldState World, Npc Outsider) Visited(AlterationRules? rules)
    {
        var (home, there) = (World(9, null), World(77, rules));
        var who = Adult(home);
        var capsule = Crossing.Leave(home, Ctx(home), who, there.Seed);
        var body = Crossing.Arrive(there, Ctx(there), capsule);
        foreach (var npc in there.Npcs.Where(n => n is { IsAlive: true, IsAway: false })) Stand(there, npc, npc.Id == body.Id ? Alley : Away);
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
    private static Npc Child(WorldState world) => world.Npcs.Where(n => n.IsAlive).OrderBy(n => n.AgeYears(world.CurrentDate)).First();

    private static void Rescue(WorldState world, Npc child, Npc by) => Ctx(world).LogEvent(WorldEventKind.ChildFound, $"{child.Id.Value}|{by.Id.Value}|1|1|3", "test");

    private static void Kill(WorldState world, Npc by, Npc victim) => Ctx(world).LogEvent(WorldEventKind.Assault, $"{by.Id.Value}|{victim.Id.Value}|vinganca|100|morto|0|-1", "test");

    [Fact]
    public void Same_rescue_leaves_more_trace_when_people_saw_it()
    {
        double Signal(int witnesses)
        {
            var (world, outsider) = Visited(Rules);
            for (int i = 0; i < witnesses; i++) Stand(world, Adult(world, i), Alley);
            Rescue(world, Child(world), outsider);
            return Alterations.SignalOf(world);
        }
        double alone = Signal(0), one = Signal(1), four = Signal(4);
        Assert.True(alone > 0 && one > alone && four > one, $"{alone} {one} {four}");
    }

    [Fact]
    public void First_person_of_the_world_counts_like_any_other()
    {
        var (world, outsider) = Visited(Rules);
        Ctx(world).LogEvent(WorldEventKind.Assault, $"{outsider.Id.Value}|0|vinganca|100|morto|0|-1", "test");
        Assert.True(Alterations.SignalOf(world) > 0);
    }

    [Fact]
    public void Small_change_stays_unnoticed_and_the_death_of_someone_remembered_does_not()
    {
        var (world, outsider) = Visited(Rules);
        var victim = Adult(world);
        Ctx(world).LogEvent(WorldEventKind.Hired, $"{outsider.Id.Value}|1", "test"); // rotina
        Assert.Equal(0, Alterations.SignalOf(world));
        Rescue(world, Child(world), outsider);
        Days(world, 60);
        Assert.Null(Alterations.ReadingOf(world));

        for (int i = 0; i < 9; i++) world.AddFact(new Fact(world.NextFactIdAndAdvance(), world.CurrentDate.TotalHours, WorldEventKind.OfficeTaken, [victim.Id], null, 0.9, ""));
        Kill(world, outsider, victim);
        Assert.Null(Alterations.ReadingOf(world)); // ainda não chegou
        Days(world, Rules.DelayDays);
        var vague = Alterations.ReadingOf(world)!;
        Assert.Equal((victim.City, (CellCoord?)null, (NpcId?)null), (vague.City!.Value, vague.Place, vague.Who));
        Days(world, Rules.PreciseDays);
        var exact = Alterations.ReadingOf(world)!;
        Assert.Equal((Alley, outsider.Id), (exact.Place!.Value, exact.Who!.Value));
        Days(world, 1000);
        Assert.Equal(0, Alterations.SignalOf(world)); // o tempo apaga
    }

    [Fact]
    public void Who_has_the_power_notices_and_talks_about_it_and_who_has_not_does_not()
    {
        var (world, outsider) = Visited(Rules with { Threshold = 0.2 });
        var (senses, plain) = (Adult(world, 0), Adult(world, 1));
        world.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(senses.Id, [Thread], true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1));
        Kill(world, outsider, Adult(world, 2));
        Days(world, Rules.DelayDays);
        bool Speaks(Npc npc) => LlmContextAssembler.Assemble(world, npc, new ConversationSession(1, npc.Id, world.CurrentDate.TotalHours, world.CurrentDate.TotalHours, true), "O que você sentiu? A história mudou?", [], [])
            .RelevantMemories!.Any(m => m.Event.Contains("a história mudou", StringComparison.Ordinal));
        Assert.True(Speaks(senses));
        Assert.False(Speaks(plain));
        Assert.DoesNotContain(world.CanonicalMemories, m => m.OwnerId == senses.Id && m.Participants.Contains(outsider.Id));
        Days(world, Rules.PreciseDays);
        Assert.Contains(world.CanonicalMemories, m => m.OwnerId == senses.Id && m.Participants.Contains(outsider.Id)); // agora sabe quem
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world))));
    }

    [Fact]
    public void Line_without_travelers_has_no_signal_and_no_new_field()
    {
        var world = World(77, Rules);
        Kill(world, Adult(world), Adult(world, 1));
        Assert.Equal(0, Alterations.SignalOf(world));
        Assert.Null(world.Multiverse!.Alteration);
        Assert.DoesNotContain("\"Traces\"", WorldSnapshot.Serialize(world), StringComparison.Ordinal);
    }

    [Fact]
    public void Deed_done_through_someone_else_leaves_no_trace()
    {
        var (world, _) = Visited(Rules);
        Kill(world, Adult(world), Adult(world, 1));
        Assert.Equal(0, Alterations.SignalOf(world));
    }

    [Theory]
    [InlineData("""{ "Threshold": 0 }""", "Multiverse.Alteration.Threshold")]
    [InlineData("""{ "Life": -1 }""", "Multiverse.Alteration.Life")]
    [InlineData("""{ "Perceivers": [{ "Power": "x", "Strength": 0 }] }""", "Multiverse.Alteration.Perceivers[0].Strength")]
    [InlineData("""{ "Enabled": "não" }""", "Multiverse.Alteration.Enabled")]
    public void Wrong_rule_is_refused_naming_the_field(string alteration, string field) =>
        Assert.StartsWith(field, MultiverseScenarioBlock.Read($$"""{ "Multiverse": { "Alteration": {{alteration}} } }""").Error!, StringComparison.Ordinal);
}
