using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#196: o protótipo só anda pelas horas de quem está na bancada, com o material colhido onde nasce; parada, volta e fim têm lugar
/// e quem passa vê a peça. Mundo de código inteiro (rotina, fome, sono e caminho de verdade).</summary>
public class PrototypeBenchTests
{
    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
        public IEnumerable<string[]> Of(WorldEventKind kind, Npc who) =>
            Events.Where(e => e.Kind == kind && e.Payload.StartsWith($"{who.Id.Value}|", StringComparison.Ordinal)).Select(e => e.Payload.Split('|'));
    }

    private static (WorldState World, WorldClock Clock, Sink Sink) World(ulong seed = 3, InventionRules? rules = null)
    {
        var (world, clock) = ScenarioRunner.Create(seed, inventionRules: rules);
        var sink = new Sink();
        return (world, new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink), sink);
    }

    private static TickContext Ctx(WorldState world, Sink? sink = null) => new(world, world.Rng, world.Scheduler, sink);

    /// <summary>Um adulto com casa e sem emprego (o tempo livre dele é o dia).</summary>
    private static Npc Idle(WorldState world) => world.Npcs.Where(n => n.IsAlive && n.Employer is null && n.Household is { } h
        && world.FindHousehold(h) is { IsHomeless: false } && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult)
        .OrderBy(n => n.Id.Value).First();

    private static List<DesignPart> Box(WorldState world) => [CarryInvention.NeedSized(world.InventionRules!.Material(1)!, 4000)!.Value];

    private static PrototypeWork OpenCarry(WorldState world, Npc npc, Sink sink, long minutes = 600)
    {
        var parts = Box(world);
        world.Invention!.PutCarryMind(new InventionMind(npc.Id.Value, 500, 0, 1, 0, FailureMode.None, null, 0, NeedMl: 4000));
        PrototypeBench.Open(world, Ctx(world, sink), npc, $"C|{npc.Id.Value}|0|0|0|0|{Design.Encode(parts)}", parts, minutes, floats: false);
        return PrototypeBench.Of(world, npc)!;
    }

    [Fact]
    public void The_piece_advances_only_in_the_hours_its_maker_spends_at_each_place_and_ends_with_an_event_there()
    {
        var (world, clock, sink) = World();
        var npc = Idle(world);
        var work = OpenCarry(world, npc, sink);
        var gather = work.Steps[0];
        var bench = work.Steps[^1];
        Assert.Equal(("colher", "montar"), (gather.Task, bench.Task));
        Assert.NotEqual((gather.X, gather.Y), (bench.X, bench.Y)); // a madeira se colhe fora de casa: há caminho

        long worked = 0;
        int hours = 0;
        for (; hours < 24 * 60 && PrototypeBench.Of(world, npc) is not null; hours++)
        {
            var step = work.Steps[0];
            var before = npc.CurrentLocation;
            bool working = npc.CurrentAction == ActionType.Work;
            clock.Run(world, 1);
            if (work.MinutesWorked == worked) continue;
            Assert.True(working && before == new CellCoord(step.X, step.Y), $"andou com a pessoa em {before} ({npc.CurrentAction}), etapa em {step.X},{step.Y}");
            worked = work.MinutesWorked;
        }

        Assert.Null(PrototypeBench.Of(world, npc));
        Assert.True(worked >= 600 / 2 && hours > worked / 60, $"{worked} min de trabalho em {hours} h de relógio");
        var start = Assert.Single(sink.Of(WorldEventKind.PrototypeStarted, npc));
        var end = Assert.Single(sink.Of(WorldEventKind.PrototypeEnded, npc));
        Assert.Equal((bench.X.ToString(), bench.Y.ToString()), (start[3], start[4]));
        Assert.Equal((bench.X.ToString(), bench.Y.ToString()), (end[3], end[4]));
        Assert.Contains(end[5], new[] { "funcionou", "falhou" });
        Assert.Contains(sink.Events, e => e.Kind is WorldEventKind.DesignPrototyped or WorldEventKind.PrototypeFailed); // a peça foi ao avaliador
        Assert.Equal(work.StartEventId, sink.Events.Single(e => e.Kind == WorldEventKind.PrototypeEnded && e.Payload.StartsWith($"{npc.Id.Value}|", StringComparison.Ordinal)).CauseEventId);
    }

    [Fact]
    public void Held_far_away_the_maker_makes_no_progress_and_the_piece_stalls_then_is_given_up()
    {
        var (world, clock, sink) = World();
        var npc = Idle(world);
        var work = OpenCarry(world, npc, sink);
        var steps = work.Steps.ToList();
        var far = world.Map.TryGetCell(new CellCoord(1, 1), out _) ? new CellCoord(1, 1) : throw new InvalidOperationException();
        Assert.DoesNotContain(steps, s => s.X == far.X && s.Y == far.Y);
        for (int h = 0; h < 24 * 9; h++)
        {
            npc.MoveTo(far, world.CurrentDate.TotalHours); // presa longe: cada hora volta ao mesmo lugar
            clock.Run(world, 1);
        }

        Assert.Equal(0, work.MinutesWorked);
        Assert.Equal(steps, work.Steps);
        Assert.Single(sink.Of(WorldEventKind.PrototypeStalled, npc));

        work.LastProgressTick -= (world.StreetRules.SiteStaleMonths + 1) * (long)world.Calendar.HoursPerMonth;
        PrototypeBench.Daily(world, Ctx(world, sink));
        Assert.Equal("largou", Assert.Single(sink.Of(WorldEventKind.PrototypeEnded, npc))[5]);
        Assert.Null(world.Invention!.Prototypes);
    }

    [Fact]
    public void Hunger_thirst_the_sickbed_the_night_and_bad_weather_keep_the_maker_from_the_bench()
    {
        var (world, clock, sink) = World();
        var npc = Idle(world);
        clock.Run(world, 24 + 10); // 10h do segundo dia (o tempo do primeiro já saiu)
        if (npc.Employer is not null) { world.FindWorkplace(npc.Employer.Value)!.Fire(npc.Id); npc.Fire(); } // a manhã pode tê-la empregado
        var work = OpenCarry(world, npc, sink);
        if (world.FindHousehold(npc.Household!.Value) is { } home)
            home.Deposit(new ResourceType(world.EconomyRules.WaterResourceId), 200); // a água da casa não chama ninguém
        long now = world.CurrentDate.TotalHours;
        void Needs(int hunger, int thirst) { npc.SetHunger(hunger, now); npc.SetThirst(thirst, now); }

        Needs(100, 100);
        Assert.Null(PrototypeBench.BlockedBy(world, npc, work));
        Assert.True(PrototypeBench.Now(world, npc));
        Needs(10, 100);
        Assert.Equal("fome", PrototypeBench.BlockedBy(world, npc, work));
        Needs(100, 10);
        Assert.Equal("sede", PrototypeBench.BlockedBy(world, npc, work));
        Needs(100, 100);
        // neve na região: a etapa ao relento (colher na mata) espera; a bancada debaixo de teto, não
        var regions = world.Weather!.Regions;
        foreach (var region in regions) (region.SnowMm, region.MeanCenti) = (500, -500);
        Assert.Equal("tempo", PrototypeBench.BlockedBy(world, npc, work));
        Assert.Null(PrototypeBench.DestinationOf(world, npc));
        work.Steps.RemoveRange(0, work.Steps.Count - 1);
        Assert.Null(PrototypeBench.BlockedBy(world, npc, work));
        Assert.Equal(new CellCoord(work.Steps[0].X, work.Steps[0].Y), PrototypeBench.DestinationOf(world, npc));
        world.CurrentDate = world.CurrentDate.AddHours(13); // 23h: nem à luz do fogo
        now = world.CurrentDate.TotalHours;
        Needs(100, 100);
        Assert.False(PrototypeBench.Now(world, npc));
        world.AddInfection(new Infection(npc.Id, 1, now + 100) { Symptomatic = true, Bedridden = true });
        Assert.Equal("doenca", PrototypeBench.BlockedBy(world, npc, work));
        Assert.False(PrototypeBench.Now(world, npc));
    }

    [Fact]
    public void Someone_of_another_house_with_the_same_problem_sees_the_piece_being_made_and_can_copy_it()
    {
        var (world, _, sink) = World();
        var npc = Idle(world);
        var work = OpenCarry(world, npc, sink);
        var neighbours = world.Npcs.Where(n => n.IsAlive && n.City == npc.City && n.Household != npc.Household).OrderBy(n => n.Id.Value).Take(2).ToList();
        var (withProblem, without) = (neighbours[0], neighbours[1]);
        world.Invention!.PutCarryMind(new InventionMind(withProblem.Id.Value, 100, 0, 0, 0, FailureMode.None, null, 0, NeedMl: 4000));
        var ctx = Ctx(world, sink);
        // a etapa que falta: uma hora na bancada, com os dois ao lado
        work.Steps.RemoveRange(0, work.Steps.Count - 1);
        work.Steps[0] = work.Steps[0] with { MinutesLeft = 1 };
        var bench = new CellCoord(work.Steps[0].X, work.Steps[0].Y);
        foreach (var who in new[] { npc, withProblem, without }) who.MoveTo(bench, world.CurrentDate.TotalHours);
        npc.GainSkill(new LivingWorld.Domain.Population.Skills.SkillType(world.InventionRules!.CraftSkillId), 100, 100); // mão certa: a peça sai como pensada
        long now = world.CurrentDate.TotalHours;
        work.SessionTick = now - 2;
        PrototypeBench.Clock(world, ctx, npc, now - 2, now);

        int made = Assert.Single(world.Invention.KnownBy(npc.Id.Value)).DesignId;
        Assert.Equal(made, world.Invention.CarryMinds[world.Invention.CarryMindIndex(withProblem.Id.Value)].SeenDesignId);
        Assert.True(world.Invention.CarryMindIndex(without.Id.Value) < 0); // quem não tem o problema passa sem reparar
        Assert.Equal(("funcionou", made.ToString()), (sink.Of(WorldEventKind.PrototypeEnded, npc).Single()[5], sink.Of(WorldEventKind.PrototypeEnded, npc).Single()[6]));
    }

    [Fact]
    public void A_shift_at_the_job_in_the_same_cell_is_not_time_at_the_bench()
    {
        var (world, _, sink) = World();
        var npc = Idle(world);
        var work = OpenCarry(world, npc, sink);
        long now = world.CurrentDate.TotalHours;
        npc.MoveTo(new CellCoord(work.Steps[0].X, work.Steps[0].Y), now);
        PrototypeBench.Clock(world, Ctx(world, sink), npc, now - 4, now); // trabalhou ali, mas a sessão não começou na bancada
        Assert.Equal(0, work.MinutesWorked);
    }

    [Fact]
    public void With_the_rule_off_the_deadline_runs_as_before_and_the_snapshot_has_no_trace()
    {
        var (world, clock, _) = World(rules: ScenarioRunner.DefaultInventionRules with { PrototypeNeedsPresence = false });
        clock.Run(world, 24 * 10);
        string json = WorldSnapshot.Serialize(world);
        Assert.False(PrototypeBench.On(world));
        Assert.DoesNotContain("PrototypeNeedsPresence", json);
        Assert.DoesNotContain("\"Prototypes\"", json);
    }

    [Fact]
    public void An_open_prototype_survives_the_snapshot_and_the_reopened_world_goes_on_the_same()
    {
        var (world, clock, sink) = World();
        var npc = Idle(world);
        OpenCarry(world, npc, sink);
        clock.Run(world, 24);
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.NotNull(PrototypeBench.Of(reopened, reopened.FindNpc(npc.Id)!));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        clock.Run(world, 24 * 5);
        new WorldClock(ScenarioRunner.DefaultSystems(), clock.MaxIterationsPerTick).Run(reopened, 24 * 5);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
    }
}
