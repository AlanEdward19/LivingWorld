using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1441: sair da cidade correndo por poder, e voltar, em chão livre: ninguém morre nem bate no que não existe, criança ou adulto, no ritmo que for.</summary>
public class LeavingTown1441Tests(ITestOutputHelper output)
{
    private const int Far = 60; // células para fora
    private static readonly (int Dx, int Dy)[] Ways = [(1000, 0), (707, 707), (0, 1000), (-707, 707), (-1000, 0), (-707, -707), (0, -1000), (707, -707)];

    /// <summary>A última célula livre da cidade neste rumo e quantas, dali em diante, o passo aceita sem água.</summary>
    private static (CellCoord From, int Free) Edge(WorldState world, Npc npc, CellCoord center, int dx, int dy)
    {
        int sx = Math.Sign(dx), sy = Math.Sign(dy);
        var town = world.Buildings.Where(b => b.Position is not null).SelectMany(b => LivingWorld.Domain.Cities.Buildings.BuildingFootprintGenerator.Generate(b)
            .Select(c => new CellCoord(c.Cell.X + b.Position!.Value.X, c.Cell.Y + b.Position!.Value.Y))).ToHashSet();
        int last = 0;
        for (int i = 0; i < 400; i++)
            for (int side = -3; side <= 3; side++)
                if (town.Contains(new(center.X + sx * i - sy * side, center.Y + sy * i + sx * side))) last = i;
        for (int i = last + 1; i < last + 20; i++)
        {
            var from = new CellCoord(center.X + sx * i, center.Y + sy * i);
            int free = 0;
            for (var at = from; free < Far; free++)
            {
                var next = new CellCoord(at.X + sx, at.Y + sy);
                if (!world.Map.TryGetCell(next, out var ground) || ground.HasWater || PlayerGround.StepRefusal(world, npc, at, next) is not null) break;
                at = next;
            }
            if (free >= 12) return (from, free);
        }
        return (center, 0);
    }

    [Theory]
    [InlineData("grande-metropole", 1)]
    [InlineData("grande-metropole", 7)]
    [InlineData("cidade-media", 4242)]
    [InlineData("vila-pequena", 2)]
    [InlineData("vila-pequena", 5)]
    public void Running_out_of_town_and_back_over_open_ground_kills_no_one(string period, ulong seed)
    {
        var data = PowerArena.Load(PowerArena.Power("corredor", SeenInTime1441Tests.Quick, mode: "Passive"));
        var (world, _) = MenuWorlds.Load(period, seed);
        world.UseExtraordinary(data);
        world.UsePlayers(world.Players with { Impact = new BodyImpactRules().ForNewWorld(), Fast = FastBodyRules.NewWorld });
        var sink = new AllEvents();
        var clock = new WorldClock(LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSystems(extraordinary: data), sink: sink);
        clock.Run(world, 10);
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        var service = new PlayerService(sink);
        var center = world.ActiveCities().First().Location;
        int runs = 0, crashes = 0, falls = 0;
        double best = 0;
        var lost = new List<string>();
        foreach (int age in new[] { 7, 30 })
        {
            var who = world.Npcs.Where(n => n.IsAlive).OrderBy(n => Math.Abs(n.AgeYears(world.CurrentDate) - age)).ThenBy(n => n.Id.Value).First();
            Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, who.Id, "corredor").IsSuccess);
            Assert.True(service.Incarnate(world, who.Id, "alan", PossessionMode.Full).IsSuccess);
            foreach (var (dx, dy) in Ways)
            {
                var (from, free) = Edge(world, who, center, dx, dy);
                if (free == 0) continue;
                foreach (int pace in new[] { 10, 50, 100, 130 })
                {
                    PlayerControlTests.Place(world, who, from);
                    Leg(dx, dy, pace, age, from, free);
                    Leg(-dx, -dy, pace, age, who.CurrentLocation, free);
                }
            }
            if (who.IsAlive) Assert.True(service.Logout(world, "alan").IsSuccess);

            void Leg(int dx, int dy, int pace, int age, CellCoord from, int free)
            {
                if (!who.IsAlive) return;
                if (who.Combat?.Thrown is not null) Impacts.CutShort(world, ctx, who);
                who.SetHealth(100);
                who.SetHunger(100, world.CurrentDate.TotalHours);
                who.SetSleep(100, world.CurrentDate.TotalHours);
                who.SetFine(new FinePose(from.X * FinePose.PerCell + 500, from.Y * FinePose.PerCell + 500, 0, 0, world.CurrentDate.TotalMilliseconds));
                runs++;
                for (int i = 0; i < 400 && who.IsAlive && who.Combat?.Thrown is null; i++)
                {
                    if (Math.Max(Math.Abs(who.CurrentLocation.X - from.X), Math.Abs(who.CurrentLocation.Y - from.Y)) >= free - 6) break;
                    int step = Math.Max(1, (int)Math.Round(50 * HighSpeed.ScalePercent(world) / 100));
                    service.SetTickDelta(world, "admin", step);
                    service.Walk(world, "alan", dx, dy, true, 0, pace);
                    clock.Tick(world, step);
                    best = Math.Max(best, HighSpeed.MpsOf(world, who));
                }
                service.Walk(world, "alan", 0, 0);
                for (int i = 0; i < 40; i++) clock.Tick(world, world.TickDeltaMs);
                if (who.Combat?.Thrown is { How: >= ThrownHow.Fall } t)
                {
                    falls++;
                    if (t.Cause == HighSpeed.Crash && t.By is null) crashes++;
                }
                if (!who.IsAlive || who.Combat?.Thrown is { Cause: HighSpeed.Crash })
                    lost.Add($"{age} anos, ritmo {pace}, de {from} para ({dx},{dy}): {(who.IsAlive ? "bateu" : "MORREU")} em {who.CurrentLocation}, choque {who.Combat?.Thrown?.ShockCmps / 100.0:0.0} m/s, dano {who.Combat?.Thrown?.Harm}, prédio {who.Combat?.Thrown?.Building}");
            }
        }
        output.WriteLine($"{period} {seed}: {runs} saídas e voltas, {falls} quedas, {crashes} batidas em nada, até {best:0} m/s");
        foreach (string line in lost) output.WriteLine(line);
        Assert.True(runs >= 32, $"só {runs} trechos livres");
        Assert.True(best > 60, $"{best:0} m/s");
        Assert.Empty(lost);
    }
}
