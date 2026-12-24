using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;
using static LivingWorld.Tests.Unit.Cosmos.CosmosFixtures;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#1179: a viagem dentro de um mundo: quem chega cai, quem se perde não, e a ordem de quem administra muda a agenda do céu.</summary>
public sealed class VoyageOrderTests
{
    internal sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
        public int Count(WorldEventKind kind) => Events.Count(e => e.Kind == kind);
    }

    internal sealed record Run(WorldState World, WorldClock Clock, Log Log)
    {
        public long Now => World.CurrentDate.TotalMilliseconds;
        public void Hours(int n) { for (int i = 0; i < n; i++) Clock.Tick(World); }
        public void Until(long ms) { while (Now < ms) Clock.Tick(World); }
        public Result<Castaway> Give(VoyageOrderKind kind, Func<VoyageOrder, VoyageOrder>? more = null) =>
            VoyageOrders.Give(World, new TickContext(World, World.Rng, World.Scheduler, Log), (more ?? (o => o))(new VoyageOrder(Id, 0, 0, kind)));
        public string Id { get; init; } = "";
    }

    private static readonly CraftHazard Leak = new() { Id = "leak", Health = new(0.5, 0.5), DelayDays = new(2, 2) };

    /// <summary>O vizinho condenado de <see cref="StrangerTests"/>: a viagem leva dias. Devolve o mundo no meio dela.</summary>
    internal static (Run Run, Castaway Plain) Midway(CraftRules craft, double share = 0.5)
    {
        var plain = StrangerTests.Doomed();
        ulong seed = StrangerTests.SeedWithOne(plain);
        var who = Of(plain, seed).Events.Castaways(0, 40 * Day)[0];
        var run = Village(StrangerTests.Doomed(change: e => e with { Craft = craft }), seed) with { Id = who.Id };
        run.Until(who.Voyage.DepartMs + (long)((who.Voyage.ArriveMs - who.Voyage.DepartMs) * share));
        return (run, who);
    }

    private static Run Village(CosmosRules cosmos, ulong seed)
    {
        var log = new Log();
        var (world, _) = ScenarioRunner.Create(seed: seed, initialPopulation: 40, historyRules: HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4 });
        world.UseCosmos(cosmos);
        return new Run(world, new WorldClock(ScenarioRunner.DefaultSystems(), sink: log), log);
    }

    private static Run Reopened(Run run)
    {
        var log = new Log();
        return new Run(PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(run.World, out _)), new WorldClock(ScenarioRunner.DefaultSystems(), sink: log), log) { Id = run.Id };
    }

    /// <summary>Aceite: sem combustível não chega; reabastecida por ordem, chega. Salvar e abrir no meio dá a mesma chegada.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Without_fuel_nobody_falls_and_a_refuel_brings_them_even_after_saving()
    {
        var short_ = PassageTests.Calm with { FuelMargin = new(0.5, 0.5) };
        var (lost, _) = Midway(short_, 0.3);
        Assert.Equal(PassageEnd.Adrift, Assert.Single(VoyageOrders.Underway(lost.World)).Passage!.End);
        lost.Hours(24 * 40);
        Assert.Equal((0, 0), (lost.Log.Count(WorldEventKind.StrangerFell), lost.World.Sky!.Strangers?.Count ?? 0));

        var (run, plain) = Midway(short_, 0.3);
        Assert.Equal(0, VoyageOrders.Chance(run.World, VoyageOrders.Underway(run.World)[0]));
        var saved = run.Give(VoyageOrderKind.Refuel);
        Assert.True(saved.IsSuccess, saved.Error);
        Assert.Equal(1, VoyageOrders.Chance(run.World, saved.Value!));
        Assert.Equal($"voyage.Refuel|{plain.Id}", Assert.Single(run.Log.Events, e => e.Kind == WorldEventKind.AuthoringCommandApplied).Payload);
        var copy = Reopened(run);
        Assert.Equal(run.World.Sky!.Orders, copy.World.Sky!.Orders);
        foreach (var r in new[] { run, copy })
        {
            r.Until(plain.Voyage.ArriveMs - 3 * Day);
            Assert.Equal(0, r.Log.Count(WorldEventKind.StrangerFell));
            r.Until(plain.Voyage.ArriveMs + Day);
            Assert.Equal(1, r.Log.Count(WorldEventKind.StrangerFell));
        }
        Assert.Equal(WorldSnapshot.CanonicalHash(run.World), WorldSnapshot.CanonicalHash(copy.World));
        Assert.Equal(WorldSnapshot.CanonicalHash(run.World), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(run.World))));
    }

    /// <summary>Aceite: a nave em que nada dá errado e o mundo sem o bloco são o mesmo mundo até a última pessoa.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void A_calm_voyage_is_the_world_of_before()
    {
        var (calm, plain) = Midway(PassageTests.Calm);
        var before = Village(StrangerTests.Doomed(), StrangerTests.SeedWithOne(StrangerTests.Doomed()));
        foreach (var r in new[] { calm, before }) r.Until(plain.Voyage.ArriveMs + 5 * Day);
        string Life(WorldState w) => string.Join(';', w.Npcs.Select(n => $"{n.Id.Value},{n.CurrentLocation},{n.Weight},{n.Wallet.Amount},{n.Health}"));
        Assert.Equal(Life(before.World), Life(calm.World));
        Assert.Equal(before.World.Sky!.Falls!.Select(f => (f.X, f.Y, f.Npc)), calm.World.Sky!.Falls!.Select(f => (f.X, f.Y, f.Npc)));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_fault_on_the_last_day_delays_the_fall_once_and_who_comes_is_hurt()
    {
        var (run, plain) = Midway(PassageTests.Calm with { Hazards = [Leak] }, 0);
        run.Until(plain.Voyage.ArriveMs - 5 * 3_600_000); // o dia da queda já está no agendador
        Assert.NotNull(run.World.Sky!.Falls);
        Assert.True(run.Give(VoyageOrderKind.Fault, o => o with { Hazard = "leak" }).IsSuccess);
        run.Until(plain.Voyage.ArriveMs + Day);
        Assert.Equal(0, run.Log.Count(WorldEventKind.StrangerFell));
        run.Until(plain.Voyage.ArriveMs + 2 * Day + 3_600_000);
        Assert.Equal(1, run.Log.Count(WorldEventKind.StrangerFell));
        var child = run.World.FindNpc(new NpcId(Assert.Single(run.World.Sky!.Strangers!).Npc))!;
        Assert.InRange(child.Health, 40, 55);
        run.Hours(24 * 5);
        Assert.Equal(1, run.Log.Count(WorldEventKind.StrangerFell));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_diverted_craft_falls_where_it_was_told_or_far_from_everyone()
    {
        var (run, plain) = Midway(PassageTests.Calm);
        var cell = new CellCoord(3, 4);
        Assert.True(run.Give(VoyageOrderKind.Divert, o => o with { X = cell.X, Y = cell.Y }).IsSuccess);
        run.Until(plain.Voyage.ArriveMs + Day);
        var fall = Assert.Single(run.World.Sky!.Falls!);
        Assert.InRange(Math.Abs(fall.X - cell.X) + Math.Abs(fall.Y - cell.Y), 0, 6); // a célula livre mais perto

        var (away, _) = Midway(PassageTests.Calm);
        away.Until(plain.Voyage.ArriveMs - 5 * 3_600_000); // no último dia, e duas vezes: a queda marcada é uma só
        Assert.True(away.Give(VoyageOrderKind.Divert).IsSuccess);
        Assert.True(away.Give(VoyageOrderKind.Divert).IsSuccess);
        away.Until(plain.Voyage.ArriveMs + Day);
        Assert.Equal((0, 1), (away.Log.Count(WorldEventKind.StrangerFell), away.Log.Count(WorldEventKind.StrangerLost)));
        var lost = away.Log.Events.Single(e => e.Kind == WorldEventKind.StrangerLost);
        Assert.Equal($"{plain.Id}|far", lost.Payload);
        Assert.Equal(away.Log.Events.Single(e => e.Kind == WorldEventKind.DistantWorldEnded).EventId, lost.CauseEventId);
        Assert.Null(away.World.Sky!.Strangers);
    }

    [Fact]
    public void A_bad_order_is_refused_and_changes_nothing()
    {
        var (run, plain) = Midway(PassageTests.Calm with { Hazards = [Leak] });
        string before = WorldSnapshot.CanonicalHash(run.World);
        void Refused(string field, VoyageOrderKind kind, Func<VoyageOrder, VoyageOrder>? more = null)
        {
            var r = run.Give(kind, more);
            Assert.False(r.IsSuccess);
            Assert.StartsWith(field, r.Error);
        }
        Refused("voyage", VoyageOrderKind.Refuel, o => o with { Voyage = "nobody" });
        Refused("amount", VoyageOrderKind.Refuel, o => o with { Amount = -1 });
        Refused("hazard: um de leak", VoyageOrderKind.Fault);
        Refused("x, y", VoyageOrderKind.Divert, o => o with { X = 1 });
        Refused("x, y", VoyageOrderKind.Divert, o => o with { X = 100_000, Y = 0 });
        Refused("kind", (VoyageOrderKind)99);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(run.World));
        run.Until(plain.Voyage.ArriveMs + Day);
        Refused("voyage", VoyageOrderKind.Refuel); // já chegou

        var plainWorld = Village(StrangerTests.Doomed(), 1);
        Refused2(plainWorld);
        static void Refused2(Run r) => Assert.Contains("Craft", r.Give(VoyageOrderKind.Refuel).Error);
    }
}
