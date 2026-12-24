using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Snapshot;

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

    /// <summary>#151: antes a regra do cuidado proibia o aposentado de "trabalhar", e o velho hábil escolhido para a peça nunca chegava à
    /// bancada: 24 de 30 vilas não inventavam nada em 5 anos (sem a regra, todas em até dois).</summary>
    [Fact]
    public void The_retired_finish_the_piece_and_the_dependent_old_do_not_start_one()
    {
        var (world, clock, sink) = World();
        var npc = Idle(world);
        clock.Run(world, 24 + 10);
        if (npc.Employer is not null) { world.FindWorkplace(npc.Employer.Value)!.Fire(npc.Id); npc.Fire(); }
        long now = world.CurrentDate.TotalHours;
        var elder = world.HouseholdCareBook.EnsureElder(npc.Id.Value, now);
        elder.Dependent = false;
        Assert.True(HouseholdCare.KeepsFromWork(world, npc, now)); // sem peça: não há trabalho para ele

        var work = OpenCarry(world, npc, sink);
        work.Steps.RemoveRange(0, work.Steps.Count - 1); // só a montagem, debaixo de teto
        world.FindHousehold(npc.Household!.Value)!.Deposit(new ResourceType(world.EconomyRules.WaterResourceId), 200);
        npc.SetHunger(100, now);
        npc.SetThirst(100, now);
        Assert.NotNull(PrototypeBench.DestinationOf(world, npc));
        Assert.False(HouseholdCare.KeepsFromWork(world, npc, now));

        elder.Dependent = true;
        Assert.True(PrototypeBench.TooFrail(world, npc));
        Assert.Equal("doenca", PrototypeBench.BlockedBy(world, npc, work));
        Assert.True(HouseholdCare.KeepsFromWork(world, npc, now));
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

    /// <summary>Deixa só a montagem, com a pessoa na bancada, a mão certa e uma hora de trabalho por fazer; faz essa hora.</summary>
    private static void LastHour(WorldState world, Npc npc, PrototypeWork work, Sink sink)
    {
        npc.GainSkill(new LivingWorld.Domain.Population.Skills.SkillType(world.InventionRules!.CraftSkillId), 100, 100);
        work.Steps.RemoveRange(0, work.Steps.Count - 1);
        work.Steps[0] = work.Steps[0] with { MinutesLeft = 1 };
        long now = world.CurrentDate.TotalHours;
        npc.MoveTo(new CellCoord(work.Steps[0].X, work.Steps[0].Y), now);
        work.SessionTick = now - 2;
        PrototypeBench.Clock(world, Ctx(world, sink), npc, now - 2, now);
    }

    [Fact]
    public void A_piece_that_works_counts_as_working_even_if_its_maker_already_knew_the_design()
    {
        var (world, clock, sink) = World();
        var npc = Idle(world);
        LastHour(world, npc, OpenCarry(world, npc, sink), sink);
        int first = Assert.Single(world.Invention!.KnownBy(npc.Id.Value)).DesignId;
        clock.Run(world, 1);
        LastHour(world, npc, OpenCarry(world, npc, sink), sink);

        Assert.Equal(first, Assert.Single(world.Invention.KnownBy(npc.Id.Value)).DesignId); // a mesma peça outra vez
        Assert.Equal([("funcionou", first.ToString()), ("funcionou", first.ToString())],
            sink.Of(WorldEventKind.PrototypeEnded, npc).Select(e => (e[5], e[6])));
    }

    [Fact]
    public void Who_moves_house_takes_the_piece_to_the_new_bench_and_who_stays_keeps_it_where_it_is()
    {
        var (world, _, sink) = World();
        var npc = Idle(world);
        var work = OpenCarry(world, npc, sink);
        var steps = work.Steps.ToList();
        PrototypeBench.Daily(world, Ctx(world, sink));
        Assert.Equal(steps, work.Steps); // na mesma casa, nada muda

        var old = world.FindHousehold(npc.Household!.Value)!;
        var other = world.Households.Where(h => h.Id != old.Id && !h.IsHomeless && !h.IsEmpty && h.Location != old.Location).OrderBy(h => h.Id.Value).First();
        npc.JoinHousehold(other.Id);
        PrototypeBench.Daily(world, Ctx(world, sink));

        Assert.Equal(steps[..^1], work.Steps[..^1]); // o material segue onde nasce
        Assert.Equal(steps[^1] with { X = other.Location.X, Y = other.Location.Y }, work.Steps[^1]); // o trabalho feito não se perde
        LastHour(world, npc, work, sink);
        var end = Assert.Single(sink.Of(WorldEventKind.PrototypeEnded, npc));
        Assert.Equal(("funcionou", other.Location.X.ToString(), other.Location.Y.ToString()), (end[5], end[3], end[4]));
    }

    [Fact]
    public void A_raft_half_built_at_the_shore_stays_there_when_its_maker_moves_house()
    {
        var (world, _, sink) = World();
        var npc = Idle(world);
        var parts = Box(world);
        PrototypeBench.Open(world, Ctx(world, sink), npc, $"P|{npc.Id.Value}|0|0|0|0|{Design.Encode(parts)}", parts, 600, floats: true);
        var work = PrototypeBench.Of(world, npc)!;
        var bench = work.Steps[^1] with { X = work.Steps[^1].X + 1, Indoors = false }; // a margem, ao relento e fora de casa
        work.Steps[^1] = bench;
        npc.JoinHousehold(world.Households.Where(h => h.Id != npc.Household && !h.IsHomeless && !h.IsEmpty).OrderBy(h => h.Id.Value).First().Id);
        PrototypeBench.Daily(world, Ctx(world, sink));
        Assert.Equal(bench, work.Steps[^1]);
    }

    [Theory]
    [InlineData(12, false)]
    [InlineData(null, true)] // sem valor, 21h
    public void The_hour_the_indoor_bench_closes_is_data_and_only_a_changed_one_is_saved(int? end, bool openAtOnePm)
    {
        var (world, clock, sink) = World(rules: ScenarioRunner.DefaultInventionRules with { BenchIndoorEndHourOverride = end });
        var npc = Idle(world);
        clock.Run(world, 24 + 13); // 13h do segundo dia
        if (npc.Employer is not null) { world.FindWorkplace(npc.Employer.Value)!.Fire(npc.Id); npc.Fire(); }
        var work = OpenCarry(world, npc, sink);
        work.Steps.RemoveRange(0, work.Steps.Count - 1);
        world.FindHousehold(npc.Household!.Value)!.Deposit(new ResourceType(world.EconomyRules.WaterResourceId), 200);
        npc.SetHunger(100, world.CurrentDate.TotalHours);
        npc.SetThirst(100, world.CurrentDate.TotalHours);

        Assert.Null(PrototypeBench.BlockedBy(world, npc, work));
        Assert.Equal(openAtOnePm, PrototypeBench.Now(world, npc));
        Assert.Equal(end is not null, WorldSnapshot.Serialize(world).Contains("BenchIndoorEndHour", StringComparison.Ordinal));
    }

    /// <summary>Um mundo gravado pela <c>main</c> de antes da #196 (vila de 24 pessoas, dia 60, com um protótipo correndo pelo prazo): reabre com
    /// o mesmo hash, segue na regra em que nasceu e o prazo aberto chega ao fim.</summary>
    [Fact]
    public void A_world_saved_before_the_bench_reopens_with_the_same_hash_and_its_deadline_still_runs()
    {
        var world = OldSaves.Open(OldSaves.Village);
        Assert.Equal(OldSaves.VillageHash, OldSaves.HashBeforeConversion(world));
        Assert.False(PrototypeBench.On(world));
        var sink = new Sink();
        new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink).Run(world, 24 * 3);
        Assert.Contains(sink.Events, e => e.Kind is WorldEventKind.DesignPrototyped or WorldEventKind.PrototypeFailed);
        Assert.DoesNotContain(sink.Events, e => e.Kind == WorldEventKind.PrototypeStarted);
        Assert.Equal(0, world.InventionTally.BenchHours);
    }

    /// <summary>Com o material físico (#176) o protótipo gasta uma vez só: o que veio da natureza se colhe no lugar, nas horas que a colheita
    /// pede; o que a casa já tinha não tem o que colher.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Physical_material_is_spent_once_and_only_what_nature_gave_has_to_be_gathered(bool atHome)
    {
        var source = new CargoMaterial(1, 3, 100, MaterialSource.Land, 100_000, 0);
        var (world, _, sink) = World(rules: new CargoRules { Materials = [source] }.ApplyTo(ScenarioRunner.DefaultInventionRules));
        var npc = Idle(world);
        var home = world.FindHousehold(npc.Household!.Value)!;
        var wood = new ResourceType(3);
        foreach (var w in world.Workplaces) w.Withdraw(wood, w.Stock.GetValueOrDefault(wood));
        home.Withdraw(wood, home.Stock.GetValueOrDefault(wood));
        var parts = Box(world);
        long need = PhysicsEvaluator.Recipe(parts, world.InventionRules!).Single(r => r.MaterialId == 1).Grams;
        if (atHome) world.Invention!.Store(home.Id.Value, 1, need);
        long nature = RawMaterials.Left(world, home.City, source);

        long hours = 10;
        Assert.True(InventionSystem.PrototypeMaterial(world, npc, parts, ref hours, out var got));
        PrototypeBench.Open(world, Ctx(world, sink), npc, $"C|{npc.Id.Value}|0|0|0|0|{Design.Encode(parts)}", parts, 600, floats: false, got.Picked);

        var steps = PrototypeBench.Of(world, npc)!.Steps;
        long picked = nature - RawMaterials.Left(world, home.City, source), left = world.Invention!.StoredGrams(home.Id.Value, 1);
        Assert.Equal(need, picked + (atHome ? need : 0) - left); // entrou menos o que sobrou guardado = a receita, uma vez
        if (atHome) { Assert.Equal(0, picked); Assert.Equal(["montar"], steps.Select(s => s.Task)); return; }
        Assert.Equal(["colher", "montar"], steps.Select(s => s.Task));
        Assert.True(got.Minutes > 0 && steps[0].MinutesLeft >= got.Minutes, $"colher {steps[0].MinutesLeft} min, a colheita pediu {got.Minutes}");
    }
}
