using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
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

    /// <summary>Neste rumo, a partir do centro, a célula de onde sai o maior trecho em que o passo aceita ir sem água, e quantas células ele tem.</summary>
    private static (CellCoord From, int Free) Edge(WorldState world, Npc npc, CellCoord center, int dx, int dy)
    {
        int sx = Math.Sign(dx), sy = Math.Sign(dy), most = 0;
        var best = center;
        for (int side = -12; side <= 12; side += 3)
            for (int i = 0; i < 200; i++)
            {
                var from = new CellCoord(center.X + sx * i - sy * side, center.Y + sy * i + sx * side);
                int free = 0;
                for (var at = from; free < Far; free++)
                {
                    var next = new CellCoord(at.X + sx, at.Y + sy);
                    if (!world.Map.TryGetCell(next, out var ground) || ground.HasWater || PlayerGround.At(world, next) is not null || PlayerGround.StepRefusal(world, npc, at, next) is not null) break;
                    at = next;
                }
                if (free > most && PlayerGround.At(world, from) is null) (best, most) = (from, free);
                i += free; // o resto deste trecho é menor
            }
        return (best, most >= 12 ? most : 0);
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
                    int far = Math.Clamp(Math.Max(Math.Abs(who.CurrentLocation.X - from.X), Math.Abs(who.CurrentLocation.Y - from.Y)), 8, free); // volta de onde parou, pela mesma linha
                    var there = new CellCoord(from.X + Math.Sign(dx) * far, from.Y + Math.Sign(dy) * far);
                    PlayerControlTests.Place(world, who, there);
                    Leg(-dx, -dy, pace, age, there, far);
                }
            }
            if (who.IsAlive) Assert.True(service.Logout(world, "alan").IsSuccess);

            void Leg(int dx, int dy, int pace, int age, CellCoord from, int free)
            {
                if (!who.IsAlive) return;
                if (who.Combat?.Thrown is not null) { Impacts.CutShort(world, ctx, who); PlayerControlTests.Place(world, who, from); }
                if (!who.IsAlive) return;
                who.SetHealth(100);
                who.SetHunger(100, world.CurrentDate.TotalHours);
                who.SetSleep(100, world.CurrentDate.TotalHours);
                who.SetFine(new FinePose(from.X * FinePose.PerCell + 500, from.Y * FinePose.PerCell + 500, 0, 0, world.CurrentDate.TotalMilliseconds));
                runs++;
                for (int i = 0; i < 400 && who.IsAlive && who.Combat?.Thrown is null; i++)
                {
                    if (Math.Max(Math.Abs(who.CurrentLocation.X - from.X), Math.Abs(who.CurrentLocation.Y - from.Y)) >= free - 6) break;
                    int step = Math.Max(1, (int)Math.Round(50 * HighSpeed.ScalePercent(world) / 100));
                    while (!WorldMillis.IsValidTickDelta(step)) step--;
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
                    lost.Add($"{age} anos, ritmo {pace}, de {from} para ({dx},{dy}): {(who.IsAlive ? "bateu" : "MORREU")} em {who.CurrentLocation}, choque {who.Combat?.Thrown?.ShockCmps / 100.0:0.0} m/s, causa {who.Combat?.Thrown?.Cause}, por {who.Combat?.Thrown?.By}, dano {who.Combat?.Thrown?.Harm}, prédio {who.Combat?.Thrown?.Building}, perto {string.Join(" ", world.Npcs.Where(o => o.IsAlive && o.Id != who.Id && PlayerCombat.MetersBetween(world, o, who) < 3).Select(o => $"{o.Id.Value} a {PlayerCombat.MetersBetween(world, o, who):0.0} m"))}, fina ({who.Fine?.X},{who.Fine?.Y}), de ({who.Combat?.Thrown?.FromX},{who.Combat?.Thrown?.FromY}) a {who.Combat?.Thrown?.Cmps / 100.0:0.0} m/s, livre {free}, adiante {string.Join("|", Enumerable.Range(0, 4).Select(k => (A: new CellCoord(who.CurrentLocation.X + Math.Sign(dx) * k, who.CurrentLocation.Y + Math.Sign(dy) * k), B: new CellCoord(who.CurrentLocation.X + Math.Sign(dx) * (k + 1), who.CurrentLocation.Y + Math.Sign(dy) * (k + 1)))).Select(c => PlayerGround.StepRefusal(world, who, c.A, c.B) ?? "ok"))}, noite {LivingWorld.Simulation.Extraordinary.Realtime.PowerSun.IsNight(world, world.CurrentDate.TotalMilliseconds)}, atropelou {string.Join(" ", world.Npcs.Where(o => o.Combat?.Thrown is { } u && u.By == who.Id.Value).Select(o => $"{o.Id.Value} {o.CurrentAction} {o.AgeYears(world.CurrentDate)} de ({o.Combat!.Thrown!.FromX},{o.Combat.Thrown.FromY})"))}");
            }
        }
        output.WriteLine($"{period} {seed}: {runs} saídas e voltas, {falls} quedas, {crashes} batidas em nada, até {best:0} m/s");
        foreach (string line in lost) output.WriteLine(line);
        Assert.True(runs >= 32, $"só {runs} trechos livres");
        Assert.True(best > 60, $"{best:0} m/s");
        Assert.Empty(lost);
    }
}
