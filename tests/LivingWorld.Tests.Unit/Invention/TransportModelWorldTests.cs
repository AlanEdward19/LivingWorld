using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Invention;

public class TransportModelWorldTests
{
    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(7, false)]
    [InlineData(41, false)]
    [InlineData(7, true)]
    public void Completing_a_built_model_changes_the_prototype_and_replays_after_save(ulong seed, bool onFoot)
    {
        var source = new CargoMaterial(1, 3, 100, MaterialSource.Land, 100_000, 0);
        var rules = new CargoRules { Materials = [source] }.ApplyTo(ScenarioRunner.DefaultInventionRules) with { TransportModels = true };
        var (world, _) = ScenarioRunner.Create(seed, inventionRules: rules);
        var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20);
        long household = npc.Household!.Value.Value;
        var ledger = world.Invention!;
        var sink = new Sink();
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        var board = new DesignPart(PartShape.Box, 150, 150, 15, 0, 1, 0, JointKind.Fixed, -1, 0, 0, 0);
        var leading = new DesignPart(PartShape.Box, 900, 600, 40, 0, 1, 0, JointKind.Fixed, -1, 0, 0, 0);
        var alternate = leading with { LengthMm = 1000 };
        long grams = PhysicsEvaluator.Recipe([board], rules).Single().Grams;
        string first = Design.Encode([leading]);
        var trial = onFoot ? new TransportTrialWork(household, 90_000, 120, 1, grams, first, 100_000, 2_000, "", 30_000, 0)
            : new TransportTrialWork(household, 90_000, 120, 1, grams, first, 30_000, 240, Design.Encode([alternate]), 50_000, 480);
        ledger.PutCarryMind(new InventionMind(npc.Id.Value, 500, 0, 1, 0, FailureMode.None, null, 0, NeedMl: 70_000));
        ledger.Store(household, 1, 100_000);
        long hours = 2;
        Assert.True(InventionSystem.PrototypeMaterial(world, npc, [board], ref hours, out var got));
        PrototypeBench.Open(world, ctx, npc, $"M|{npc.Id.Value}", [board], 120, floats: false, got.Picked, trial);
        Assert.Equal(100_000 - trial.MaterialGrams, ledger.StoredGrams(household, 1));
        Assert.Null(ledger.TransportModels);
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

        void Work(WorldState target, Sink events)
        {
            var actor = target.FindNpc(npc.Id)!;
            var work = PrototypeBench.Of(target, actor)!;
            var at = new CellCoord(work.Steps[0].X, work.Steps[0].Y);
            long now = target.CurrentDate.TotalHours;
            actor.MoveTo(at, now);
            var context = new TickContext(target, target.Rng, target.Scheduler, events);
            PrototypeBench.Clock(target, context, actor, now - 3, now); // nenhuma sessão aberta
            Assert.Null(target.Invention!.TransportModels);
            work.SessionTick = now;
            PrototypeBench.Clock(target, context, actor, now, now + 6);
        }

        Work(world, sink);
        Work(copy, new Sink());
        var built = Assert.Single(ledger.TransportModels!);
        Assert.True(built.ChoseAlternate);
        Assert.Equal(onFoot ? (1, 3) : (3, 2), (built.LeadingTrips, built.AlternateTrips));
        var next = PrototypeBench.Of(world, npc);
        if (onFoot)
        {
            Assert.Null(next);
            Assert.Equal(built.ExpiresTick, ledger.CarryMinds[ledger.CarryMindIndex(npc.Id.Value)].BusyUntilTick);
        }
        else
        {
            Assert.EndsWith(trial.Alternate, next!.Payload, StringComparison.Ordinal);
            var outcome = Assert.Single(sink.Events, evt => evt.Kind == WorldEventKind.PrototypeEnded);
            var nextEvent = sink.Events.Last(evt => evt.Kind == WorldEventKind.PrototypeStarted);
            Assert.Equal(outcome.EventId, nextEvent.CauseEventId);
        }
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
        TransportModels.Expire(world, built.ExpiresTick);
        Assert.Null(ledger.TransportModels);
    }

    [Fact]
    public void An_abandoned_model_never_enters_the_collection()
    {
        var rules = new CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules) with { TransportModels = true };
        var (world, _) = ScenarioRunner.Create(19, inventionRules: rules);
        var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null);
        var ledger = world.Invention!;
        var sink = new Sink();
        var context = new TickContext(world, world.Rng, world.Scheduler, sink);
        var board = new DesignPart(PartShape.Box, 150, 150, 15, 0, 1, 0, JointKind.Fixed, -1, 0, 0, 0);
        string encoded = Design.Encode([board]);
        long household = npc.Household!.Value.Value;
        var trial = new TransportTrialWork(household, 90_000, 120, 1, 100, encoded, 45_000, 240, "", 20_000, 0);
        PrototypeBench.Open(world, context, npc, $"M|{npc.Id.Value}", [board], 120, floats: false, trial: trial);
        world.CurrentDate = world.CurrentDate.AddHours((world.StreetRules.SiteStaleMonths + 1L) * world.Calendar.HoursPerMonth);
        PrototypeBench.Daily(world, new TickContext(world, world.Rng, world.Scheduler, sink));

        Assert.Null(PrototypeBench.Of(world, npc));
        Assert.Null(ledger.TransportModels);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.PrototypeEnded && e.Payload.Contains("|largou|", StringComparison.Ordinal));
    }

    [Fact]
    public void The_option_is_omitted_from_default_saves_and_gates_model_work()
    {
        var rules = new CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules);
        var (world, _) = ScenarioRunner.Create(3, inventionRules: rules);
        var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null);
        var mind = new InventionMind(npc.Id.Value, 500, 0, 1, 0, FailureMode.None, null, 0, NeedMl: 70_000);
        Assert.False(TransportModels.Available(world, npc, mind, 100, world.CurrentDate.TotalHours));
        Assert.DoesNotContain("TransportModels", WorldSnapshot.Serialize(world), StringComparison.Ordinal);
    }
}
