using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1464: soltar a corrida nunca é pior do que continuar, a qualquer velocidade, distância e posição diante de uma casa; e, dentro do próprio limite, a parede não mata quem está inteiro.</summary>
public class LettingGo1464Tests(ITestOutputHelper output)
{
    private static readonly int[] Speeds = [10, 20, 40, 60, 100, 140, 181, 220, 260, 300];

    /// <summary>Vem para leste a partir deste ponto (milésimos de célula) e segue, ou solta já: o que o corpo perde de saúde.</summary>
    private static (double Hurt, bool Alive, ThrownBody? Thrown) Run(PowerArena a, long x, long y, int mps, bool letsGo, int steps, int pace = 100)
    {
        const int stepMs = 4;
        var world = a.World;
        Place(world, a.Hero, new CellCoord((int)(x / 1000), (int)(y / 1000)));
        a.Hero.SetHealth(100);
        a.Hero.SetHunger(100, world.CurrentDate.TotalHours);
        a.Hero.SetSleep(100, world.CurrentDate.TotalHours);
        Assert.True(a.Service.SetTickDelta(world, "admin", stepMs).IsSuccess);
        long now = world.CurrentDate.TotalMilliseconds;
        a.Hero.SetFine(new FinePose(x, y, 1000, 0, now) { Run = true, CmdMs = now, Cmps = mps * 100, Pace = pace == 100 ? null : pace });
        for (int i = 0; i < steps && a.Hero.IsAlive && a.Hero.Combat?.Thrown is null; i++)
        {
            a.Service.Walk(world, "alan", letsGo ? 0 : 1000, 0, !letsGo, 0, pace);
            a.Clock.Tick(world, stepMs);
        }
        var thrown = a.Hero.Combat?.Thrown;
        Impacts.CutShort(world, new TickContext(world, world.Rng, world.Scheduler, new PlayerAbsenceTests.AllEvents()), a.Hero); // o desfecho inteiro da queda, já
        return (100 - a.Hero.Health, a.Hero.IsAlive, thrown);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Letting_go_before_a_house_is_never_worse_than_running_on_and_neither_kills(bool quick)
    {
        var (a, start) = SeenInTime1441Tests.Arena(quick: quick);
        var wall = new CellCoord(start.X + 20, start.Y - 3);
        Raise(a, wall, 4, 4, 1); // ocupa y de start.Y-3 a start.Y: a quina de baixo fica em start.Y + 1
        long corner = (start.Y + 1) * 1000L;
        int runs = 0, touched = 0;
        double worst = 0;
        var wrong = new List<string>();
        foreach (int mps in Speeds)
            foreach (double meters in new[] { 0.6, 1, 2, 4, 8, 13 })
                foreach (int beside in new[] { -1500, -600, -100, 50, 200, 340 }) // de frente, pelo meio do corpo, e rente à fachada
                {
                    long x = wall.X * 1000L - (long)(meters / a.World.Players.CellM * 1000), y = corner + beside;
                    int steps = 2 + (int)((meters + 9) / mps / 0.004);
                    var on = Run(a, x, y, mps, false, steps);
                    if (PlayerCombat.Where(a.World, a.Hero) is var end && end.X > wall.X - 0.5 && end.X < wall.X + 0.01) touched++;
                    Assert.True(on.Alive, $"{mps} m/s, a {meters} m, {beside}: seguir matou ({on.Thrown})");
                    var off = Run(a, x, y, mps, true, steps);
                    runs++;
                    worst = Math.Max(worst, Math.Max(on.Hurt, off.Hurt));
                    if (!off.Alive || off.Hurt > on.Hurt + 0.5) wrong.Add($"{mps} m/s, a {meters} m, {beside}: soltar {off.Hurt:0}{(off.Alive ? "" : " e morre")}, seguir {on.Hurt:0}; choque {off.Thrown?.ShockCmps / 100.0:0.0} m/s");
                    if (!off.Alive) break;
                }
        output.WriteLine($"{runs} casos, o pior perde {worst:0} de saúde; {wrong.Count} errados");
        foreach (string line in wrong.Take(40)) output.WriteLine(line);
        Assert.Empty(wrong);
        Assert.True(touched > 50, $"{touched} chegaram à parede"); // #1456: e param nela, no ritmo em que se veem
    }

    /// <summary>Das ordens gravadas do dono: pulou contra uma casa, subiu no embalo, saiu do telhado e bateu na casa mais alta do outro lado da rua.</summary>
    [Theory]
    [InlineData(100)]
    [InlineData(181)]
    [InlineData(260)]
    public void Running_off_a_roof_into_the_taller_house_across_the_street_does_not_kill(int mps)
    {
        var (a, start) = SeenInTime1441Tests.Arena();
        Raise(a, new CellCoord(start.X + 14, start.Y - 3), 4, 7, 1);
        Raise(a, new CellCoord(start.X + 22, start.Y - 3), 4, 7, 4);
        Place(a.World, a.Hero, new CellCoord(start.X + 11, start.Y));
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Hero.SetFine(new FinePose((start.X + 11) * 1000L + 500, start.Y * 1000L + 500, 1000, 0, now) { Run = true, CmdMs = now, Cmps = mps * 100 });
        a.Hero.Jump(now + 500, 0, now);
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 4).IsSuccess);
        for (int i = 0; i < 1500 && a.Hero.IsAlive && a.Hero.Combat?.Thrown is null; i++)
        {
            a.Service.Walk(a.World, "alan", 1000, 0, true);
            a.Clock.Tick(a.World, 4);
        }
        var thrown = a.Hero.Combat?.Thrown;
        Assert.Equal((HighSpeed.Fell, true), (thrown?.Cause, thrown?.Building is not null));
        Impacts.CutShort(a.World, new TickContext(a.World, a.World.Rng, a.World.Scheduler, new PlayerAbsenceTests.AllEvents()), a.Hero);
        output.WriteLine($"{mps} m/s: choque {thrown!.ShockCmps / 100.0:0.0} m/s, perde {100 - a.Hero.Health}");
        Assert.True(a.Hero.IsAlive, $"{thrown}");
        Assert.True(thrown.ShockCmps / 100.0 >= mps / HighSpeed.Braces(a.World, a.Hero, mps, null) * 0.6, $"a {mps} m/s bate de verdade: {thrown.ShockCmps} cm/s"); // o teto do tombo não a deixa de graça
    }

    /// <summary>Quem sai de trás de uma casa em cima da hora: soltar também não fere mais do que atropelar, nem um nem outro.</summary>
    [Fact]
    public void Letting_go_before_someone_he_cannot_avoid_hurts_no_one_more()
    {
        foreach (int mps in new[] { 20, 60, 140, 250 })
        {
            (double Hero, double Other, bool Alive) Meet(bool letsGo)
            {
                var (a, start) = SeenInTime1441Tests.Arena();
                Raise(a, new CellCoord(start.X + 2, start.Y - 3), 4, 7, 1);
                Place(a.World, a.Other, new CellCoord(start.X + 9, start.Y));
                a.Other.SetHealth(100);
                double had = a.Other.Health;
                var hero = Run(a, (start.X + 7) * 1000L + 500, start.Y * 1000L + 500, mps, letsGo, 8);
                a.Fast(1500);
                return (hero.Hurt, had - a.Other.Health, hero.Alive && a.Other.IsAlive);
            }
            var (on, off) = (Meet(false), Meet(true));
            output.WriteLine($"{mps} m/s: seguir {on}, soltar {off}");
            Assert.True(off.Hero <= on.Hero + 1 && off.Other <= on.Other + 1, $"{mps} m/s: seguir {on}, soltar {off}");
            Assert.True(off.Alive);
        }
    }

    /// <summary>Pelas ruas de uma cidade de verdade, rente às fachadas e às quinas, a partir de qualquer ponto da célula, soltando antes, na quina ou depois dela.</summary>
    [Theory]
    [InlineData("grande-metropole", 1)]
    [InlineData("vila-pequena", 2)]
    public void Running_along_the_houses_and_letting_go_anywhere_kills_no_one(string period, ulong seed)
    {
        var data = PowerArena.Load(PowerArena.Power("corredor", SeenInTime1441Tests.Quick, mode: "Passive"));
        var (world, _) = MenuWorlds.Load(period, seed);
        world.UseExtraordinary(data);
        world.UsePlayers(world.Players with { Impact = new BodyImpactRules().ForNewWorld(), Fast = FastBodyRules.NewWorld });
        var sink = new PlayerAbsenceTests.AllEvents();
        var clock = new WorldClock(LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSystems(extraordinary: data), sink: sink);
        clock.Run(world, 10);
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        var service = new PlayerService(sink);
        var who = world.Npcs.Where(n => n.IsAlive).OrderBy(n => Math.Abs(n.AgeYears(world.CurrentDate) - 30)).ThenBy(n => n.Id.Value).First();
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, who.Id, "corredor").IsSuccess);
        Assert.True(service.Incarnate(world, who.Id, "alan", PossessionMode.Full).IsSuccess);
        Assert.True(service.SetTickDelta(world, "admin", 4).IsSuccess);
        int runs = 0, falls = 0, turn = 0, worst = 0;
        foreach (var house in world.Buildings.Where(b => b.Position is not null).OrderBy(b => b.Id.Value))
        {
            if (runs >= 400) break;
            var box = BuildingFootprintGenerator.Generate(house).Select(c => new CellCoord(house.Position!.Value.X + c.Cell.X, house.Position.Value.Y + c.Cell.Y)).ToList();
            int left = box.Min(c => c.X), right = box.Max(c => c.X) + 1, top = box.Min(c => c.Y), low = box.Max(c => c.Y) + 1;
            foreach (int beside in new[] { 60, 340, -240 }) // ao lado da linha da fachada, e pelo canto dela
                foreach (bool alongX in new[] { true, false })
                {
                    int mps = Speeds[turn % Speeds.Length], coast = 2 + turn % 5 * 2; // passos antes de soltar
                    turn++;
                    long x = alongX ? (left - 6) * 1000L + 137 * (turn % 7) : right * 1000L + beside, y = alongX ? low * 1000L + beside : (top - 6) * 1000L + 137 * (turn % 7);
                    var from = new CellCoord((int)(x / 1000), (int)(y / 1000));
                    if (!world.Map.TryGetCell(from, out var ground) || ground.HasWater || PlayerGround.At(world, from) is not null) continue;
                    Place(world, who, from);
                    who.SetHealth(100);
                    who.SetHunger(100, world.CurrentDate.TotalHours);
                    who.SetSleep(100, world.CurrentDate.TotalHours);
                    long now = world.CurrentDate.TotalMilliseconds;
                    who.SetFine(new FinePose(x, y, alongX ? 1000 : 0, alongX ? 0 : 1000, now) { Run = true, CmdMs = now, Cmps = mps * 100 });
                    for (int i = 0; i < coast && who.Combat?.Thrown is null && who.IsAlive; i++)
                    {
                        service.Walk(world, "alan", alongX ? 1000 : 0, alongX ? 0 : 1000, true);
                        clock.Tick(world, 4);
                    }
                    service.Walk(world, "alan", 0, 0);
                    var thrown = who.Combat?.Thrown;
                    Impacts.CutShort(world, ctx, who);
                    runs++;
                    if (thrown is { How: >= ThrownHow.Fall }) falls++;
                    worst = Math.Max(worst, 100 - (int)who.Health);
                    Assert.True(who.IsAlive, $"{mps} m/s, {beside} da casa {house.Id.Value}, {(alongX ? "leste" : "sul")}: {thrown}");
                }
        }
        output.WriteLine($"{period}: {runs} corridas, {falls} quedas, o pior perde {worst}");
        Assert.True(runs > 60, $"{runs}");
    }
}
