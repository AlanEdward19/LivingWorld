using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1441: quem corre por poder arranca em linha reta, em chão livre, sem cair, em qualquer idade, rumo e chão: a sobra de um milésimo de célula no fim do trecho
/// contava como parede, e a mesma arrancada caía sempre no segundo passo.</summary>
public class StraightStart1441Tests(ITestOutputHelper output)
{
    private static readonly int[] Paces = [50, 45, 40, 36, 30, 25, 20];

    private static bool Free(PowerArena a, CellCoord cell) =>
        a.World.Map.TryGetCell(cell, out var ground) && !ground.HasWater && PlayerGround.At(a.World, cell) is null;

    /// <summary>A célula em volta da qual não há prédio nem água em <paramref name="radius"/> células.</summary>
    private static CellCoord Clearing(PowerArena a, int radius)
    {
        for (int y = radius; y < a.World.Map.Height - radius; y++)
            for (int x = radius; x < a.World.Map.Width - radius; x++)
            {
                bool free = true;
                for (int dy = -radius; dy <= radius && free; dy++)
                    for (int dx = -radius; dx <= radius && free; dx++) free = Free(a, new(x + dx, y + dy));
                if (free) return new(x, y);
            }
        throw new InvalidOperationException("sem clareira neste mapa");
    }

    /// <summary>Quantas arrancadas de meio segundo acabam em queda, pela pessoa de idade mais perto de <paramref name="age"/>.</summary>
    private (int Runs, int Falls, double Age, double Best) Start(ulong seed, int age, double grip)
    {
        var a = Of(seed, Power("corredor", "\"movement.sprint:260\"", mode: "Passive"), "corredor", player: false,
            rules: r => r with { Impact = new BodyImpactRules().ForNewWorld(), Fast = FastBodyRules.NewWorld });
        if (grip < 1)
            a.World.UsePlayers(a.World.Players with { Fast = FastBodyRules.NewWorld with { TerrainGrip = a.World.Map.Cells.Select(c => c.Terrain.Id).Distinct().ToDictionary(id => id, _ => grip) } });
        var now = a.World.CurrentDate;
        var who = a.World.Npcs.Where(n => n.IsAlive).OrderBy(n => Math.Abs(n.AgeYears(now) - age)).ThenBy(n => n.Id.Value).First();
        if (who.Id != a.Hero.Id) Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, who.Id, "corredor").IsSuccess);
        Assert.True(a.Service.Incarnate(a.World, who.Id, "alan", PossessionMode.Full).IsSuccess);
        a.Fast(50);
        var from = Clearing(a, 9);
        a.ClearOutdoors(from, 40, who);
        int runs = 0, falls = 0;
        double best = 0;
        for (int way = 0; way < 24; way++)
        {
            double turns = (way * 15 + 2.29) / 360;
            int dx = (int)Math.Round(1000 * Math.Cos(turns * Math.Tau)), dy = (int)Math.Round(1000 * Math.Sin(turns * Math.Tau));
            foreach (int pace in Paces)
            {
                who.SetHealth(100);
                who.SetSleep(100, a.World.CurrentDate.TotalHours);
                who.SetHunger(100, a.World.CurrentDate.TotalHours);
                PlayerControlTests.Place(a.World, who, from);
                who.SetFine(new FinePose(from.X * FinePose.PerCell + 500, from.Y * FinePose.PerCell + 500, 0, 0, a.World.CurrentDate.TotalMilliseconds));
                runs++;
                for (int ms = 0; ms < 350 && who.Combat?.Thrown is null; ms += pace)
                {
                    Assert.True(a.Service.Walk(a.World, "alan", dx, dy, true).IsSuccess);
                    a.Clock.Tick(a.World, ms == 0 ? 50 : pace);
                    best = Math.Max(best, HighSpeed.MpsOf(a.World, who));
                }
                if (who.Combat?.Thrown is { How: >= ThrownHow.Fall }) falls++;
                if (who.Combat?.Thrown is not null) Impacts.CutShort(a.World, a.Ctx, who);
            }
        }
        return (runs, falls, who.AgeYears(now), best);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(12)]
    [InlineData(25)]
    [InlineData(70)]
    public void Starting_to_run_straight_on_open_ground_never_knocks_anyone_down(int age)
    {
        int fell = 0;
        foreach (double grip in new[] { 1, 0.45 })
        {
            int runs = 0, falls = 0;
            var ages = new List<double>();
            double best = 0;
            foreach (ulong seed in new ulong[] { 1, 2, 3 })
            {
                var (some, down, has, top) = Start(seed, age, grip);
                (runs, falls, best) = (runs + some, falls + down, Math.Max(best, top));
                ages.Add(has);
            }
            output.WriteLine($"idade {age} (medida {string.Join(", ", ages.Select(v => v.ToString("0")))}), aderência {grip}: {falls} quedas em {runs} arrancadas ({100.0 * falls / runs:0.0}%), até {best:0} m/s");
            Assert.True(best > 15, $"não chegou a correr: {best:0.0} m/s");
            fell += falls;
        }
        Assert.Equal(0, fell);
    }

    [Fact]
    public void Keeping_the_same_diagonal_heading_is_not_a_curve()
    {
        var a = Of(1, Power("corredor", "\"movement.sprint:260\"", mode: "Passive"), "corredor",
            rules: r => r with { Impact = new BodyImpactRules().ForNewWorld(), Fast = FastBodyRules.NewWorld });
        a.Fast(50);
        PlayerControlTests.Place(a.World, a.Hero, Clearing(a, 9));
        for (int i = 0; i < 4; i++)
        {
            Assert.True(a.Service.Walk(a.World, "alan", -999, -40, true).IsSuccess);
            Assert.Equal(0, a.Hero.Fine!.Lean);
            a.Clock.Tick(a.World, 20);
        }
    }
}
