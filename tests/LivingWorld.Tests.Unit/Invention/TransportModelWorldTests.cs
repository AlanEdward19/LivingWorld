using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population.Skills;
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
        Assert.Equal(npc.Id.Value, built.Inventor);
        Assert.Equal(household, built.Household);
        var started = sink.Events.First(evt => evt.Kind == WorldEventKind.PrototypeStarted);
        var outcome = Assert.Single(sink.Events, evt => evt.Kind == WorldEventKind.PrototypeEnded);
        Assert.Equal(started.EventId, outcome.CauseEventId);
        Assert.Equal(outcome.EventId, built.EventId);
        Assert.True(built.ChoseAlternate);
        Assert.Equal(onFoot ? 1 : 0, world.InventionTally.ModelsKeptWalking);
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
    public void Opening_uses_the_inventors_strength_and_requires_real_material()
    {
        var source = new CargoMaterial(1, 3, 1_000_000, MaterialSource.Land, 1, 0);
        var rules = new CargoRules { Materials = [source] }.ApplyTo(ScenarioRunner.DefaultInventionRules) with { TransportModels = true };
        var (world, _) = ScenarioRunner.Create(3, inventionRules: rules);
        var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20);
        var home = world.FindHousehold(npc.Household!.Value)!;
        var wood = new ResourceType(3);
        home.Withdraw(wood, home.Stock.GetValueOrDefault(wood));
        foreach (var workplace in world.Workplaces) workplace.Withdraw(wood, workplace.Stock.GetValueOrDefault(wood));
        var sink = new Sink();
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        var deck = new DesignPart(PartShape.Box, 1000, 600, 40, 0, 1, 0, JointKind.Fixed, -1, 0, 0, 0);
        var mind = new InventionMind(npc.Id.Value, 500, 0, 1, 0, FailureMode.None, null, 0, NeedMl: 70_000);
        var ledger = world.Invention!;
        npc.SetMuscleMass(world.BodyRules.MuscleMassMean * 2);
        Assert.False(TransportModels.TryOpen(world, ctx, npc, mind, [deck], null, rules.Materials, compareOnFoot: true));
        Assert.Null(PrototypeBench.Of(world, npc));

        ledger.Store(home.Id.Value, 1, 20_000);
        var reference = PhysicsEvaluator.Haul([deck], rules);
        Assert.True(TransportModels.TryOpen(world, ctx, npc, mind, [deck], null, rules.Materials, compareOnFoot: true));
        var trial = PrototypeBench.Of(world, npc)!.TransportTrial!;
        Assert.True(trial.LeadingCapacity > reference.CapacityG, $"{trial.LeadingCapacity} vs {reference.CapacityG}");
        Assert.Equal(20_000 - trial.MaterialGrams, ledger.StoredGrams(home.Id.Value, 1));
        Assert.Null(ledger.TransportModels);
    }

    [Fact]
    public void A_cut_purchase_can_lead_to_a_model_through_the_real_invention_search()
    {
        var eager = new CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules) with
        {
            BaseAttemptChancePm = 1000,
            FrustrationThresholdMinutes = 30,
            VariantsPerAttempt = 24,
        };
        for (ulong seed = 1; seed <= 8; seed++)
        {
            PrototypeWork? Work(bool models)
            {
                var rules = eager with { TransportModels = models };
                var (world, _) = ScenarioRunner.Create(seed, inventionRules: rules);
                var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20);
                npc.GainSkill(new SkillType(rules.CraftSkillId), 100, 100);
                foreach (var material in rules.Materials)
                    world.Invention!.Store(npc.Household!.Value.Value, material.Id, 200_000);
                PersonalCarry.Frustrate(world, npc, 20_000, 80_000, liquid: false);
                var ctx = new TickContext(world, world.Rng, world.Scheduler);
                CarryInvention.Month(world, ctx, world.CurrentDate.TotalHours);
                return PrototypeBench.Of(world, npc);
            }

            var trial = Work(true)?.TransportTrial;
            if (trial is null) continue;
            var control = Work(false);
            Assert.NotNull(control);
            Assert.Null(control.TransportTrial);
            Assert.EndsWith(trial.Leading, control.Payload, StringComparison.Ordinal);
            return;
        }
        Assert.Fail("Nenhum dos oito inventores com material e frustração abriu uma maquete.");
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
