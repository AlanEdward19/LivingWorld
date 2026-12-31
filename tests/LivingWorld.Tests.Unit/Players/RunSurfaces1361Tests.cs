using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1361: por cima da água e parede acima só a velocidade segura o corpo; sem ela, ele afunda ou cai, com o preço de sempre.</summary>
public class RunSurfaces1361Tests
{
    private static PowerArena Arena(int mps)
    {
        var a = Of(3, Power("corredor", $"\"movement.sprint:{mps}\"", mode: "Passive"), "corredor",
            rules: r => r with { Impact = new BodyImpactRules(), Fast = new FastBodyRules { RampS = 0.3, HungerShare = 0.01, StopM = 3 } });
        PlayerControlTests.Place(a.World, a.Other, new(1, 1));
        a.Fast(Fine);
        return a;
    }

    private static bool Wet(PowerArena a, CellCoord cell) => a.World.Map.TryGetCell(cell, out var ground) && ground.HasWater;

    /// <summary>O rio corre de oeste a leste: de uma célula dele, para leste há mais água.</summary>
    private static (CellCoord River, int Way) Bank(PowerArena a) => (PowerLandingTests.River(a).River, 1);

    /// <summary>Vem nesta velocidade, já embalado, e segue o rumo por tantos passos.</summary>
    private static void Come(PowerArena a, CellCoord at, int way, double mps, int steps = 1, int into = 500)
    {
        PlayerControlTests.Place(a.World, a.Hero, at);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Hero.SetFine(new FinePose(at.X * FinePose.PerCell + into, at.Y * FinePose.PerCell + 500, way * 1000, 0, now) { Run = true, CmdMs = now, Cmps = (int)(mps * 100) });
        Go(a, way, steps);
    }

    private static void Go(PowerArena a, int way, int steps, bool run = true)
    {
        for (int i = 0; i < steps && !Impacts.Down(a.World, a.Hero); i++)
        {
            a.Service.Walk(a.World, "alan", way * 1000, 0, run);
            a.Clock.Tick(a.World, 10);
        }
    }

    private static string? Cause(PowerArena a) => a.Hero.Combat?.Thrown?.Cause;

    [Fact]
    public void Water_holds_an_adult_only_near_thirty_metres_per_second_and_a_heavier_one_needs_more()
    {
        var a = Arena(100);
        var people = a.World.Npcs.Where(n => n.IsAlive && n.Arms is null && n.AgeYears(a.World.CurrentDate) >= 18).OrderBy(n => n.Weight).ToList();
        Assert.All(people, n => Assert.InRange(PowerMobility.WaterMps(a.World, n), 24, 36));
        Assert.True(PowerMobility.WaterMps(a.World, people[^1]) > PowerMobility.WaterMps(a.World, people[0]));
    }

    [Fact]
    public void Fast_enough_he_runs_over_the_water_and_letting_go_of_the_run_he_sinks_and_wades_out()
    {
        var a = Arena(100);
        var (river, way) = Bank(a);
        Come(a, river, way, 80, steps: 3);
        Assert.False(Impacts.Down(a.World, a.Hero), Cause(a));
        Assert.True(Wet(a, PlayerGround.PoseOf(a.World, a.Hero)));
        Assert.True(HighSpeed.MpsOf(a.World, a.Hero) > 60, $"{HighSpeed.MpsOf(a.World, a.Hero)} m/s");
        a.Service.Walk(a.World, "alan", 0, 0);
        Assert.Equal("agua", Cause(a));
        a.Fast(20_000);
        Assert.False(Wet(a, PlayerGround.PoseOf(a.World, a.Hero)));
        Assert.True(a.Hero.IsAlive);
    }

    [Fact]
    public void Too_slow_for_the_water_he_does_not_run_over_it()
    {
        var a = Arena(20);
        var (river, way) = Bank(a);
        Come(a, river, way, 20, steps: 40);
        bool stopped = Impacts.Down(a.World, a.Hero);
        Assert.True(stopped || HighSpeed.MpsOf(a.World, a.Hero) <= a.World.Players.RunMaxMps + 0.01, $"{HighSpeed.MpsOf(a.World, a.Hero)} m/s");
    }

    private static (PowerArena A, CellCoord Street, long Building, double Height) Wall(int mps)
    {
        var a = Arena(mps);
        bool Open(CellCoord c) => !Wet(a, c) && PowerMobility.ObstacleM(a.World, c) <= 0 && PlayerGround.Walkable(a.World, c) && PlayerGround.PersonAt(a.World, a.Hero, c) is null;
        foreach (var building in a.World.Buildings)
        {
            if (building.Position is not { } at) continue;
            for (int y = at.Y; y < at.Y + 12; y++)
                for (int x = at.X - 8; x < at.X + 8; x++)
                {
                    var (street, wall) = (new CellCoord(x, y), new CellCoord(x + 1, y));
                    if (!Wet(a, wall) && PlayerGround.BuildingIdAt(a.World, wall) == building.Id.Value && Enumerable.Range(0, 5).All(i => Open(new CellCoord(x - i, y)))
                        && !PlayerGround.Step(a.World, a.Hero, street, wall).IsSuccess)
                        return (a, street, building.Id.Value, PowerMobility.HeightM(building)); // parede, e não porta
                }
        }
        throw new InvalidOperationException("nenhuma parede com chão aberto a oeste");
    }

    private static void Jump(PowerArena a) => a.Hero.Jump(a.World.CurrentDate.TotalMilliseconds + 500, 0, a.World.CurrentDate.TotalMilliseconds);

    [Fact]
    public void Jumping_into_the_wall_at_speed_ends_on_the_roof_and_without_the_jump_he_hits_it()
    {
        var (a, street, building, height) = Wall(60);
        Jump(a);
        Come(a, street, 1, 60, steps: 12);
        Assert.Null(Cause(a));
        a.Service.Walk(a.World, "alan", 0, 0);
        a.Fast(3000);
        Assert.True(PowerMobility.OnRoof(a.World, a.Hero));
        Assert.Equal(height, PowerMobility.HeightM(a.World, a.Hero), 1);
        Assert.Equal(building, PlayerGround.BuildingIdAt(a.World, a.Hero.CurrentLocation));

        var (b, same, _, _) = Wall(60);
        Come(b, same, 1, 60, steps: 12);
        Assert.Equal("batida", Cause(b));
    }

    /// <summary>Bateu de frente: a parede para o corpo e o atrito com ela come a subida; ele cai ao pé dela, em vez de escorregar parede acima por segundos.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(60)]
    [InlineData(260)]
    public void Whoever_hits_the_wall_drops_at_its_foot_and_does_not_slide_up_it(int mps)
    {
        var (a, street, building, _) = Wall(mps);
        Come(a, street, 1, mps, steps: 12);
        var thrown = a.Hero.Combat!.Thrown!;
        Assert.Equal(("batida", building), (thrown.Cause, thrown.Building));
        Assert.True(thrown.Harm > 0);
        Assert.InRange(thrown.Legs.Max(l => Math.Max(l.ApexCm, l.Cm)), 0, 100);
        Assert.InRange(thrown.LandMs - thrown.StartMs, 1, 1000);
    }

    /// <summary>O que o cliente lê a cada instante, da rua ao telhado: subindo pelo embalo o corpo não anda para lado nenhum, e ninguém lhe diz a velocidade do teto da corrida.</summary>
    [Fact]
    public void The_speed_told_while_he_climbs_never_jumps_and_he_does_not_slide_along_the_wall()
    {
        var (a, street, building, _) = Wall(260);
        Jump(a);
        PlayerControlTests.Place(a.World, a.Hero, street);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Hero.SetFine(new FinePose(street.X * FinePose.PerCell + 500, street.Y * FinePose.PerCell + 500, 1000, 0, now) { Run = true, CmdMs = now, Cmps = 6000 });
        double most = PlayerWalk.TriesMps(a.World, a.Hero);
        Assert.InRange(most, 55, 65);
        var seen = new List<(bool Up, double Mps, long X, long Y)>();
        for (int i = 0; i < 400 && !PowerMobility.OnRoof(a.World, a.Hero); i++)
        {
            var walked = a.Service.Walk(a.World, "alan", 990, 140, true);
            Assert.True(walked.IsSuccess, $"{i}: {walked.Error} {Cause(a)} {a.Hero.Fine} no ar {PowerMobility.Aloft(a.World, a.Hero)}");
            a.Clock.Tick(a.World, 5);
            if (!PowerMobility.OnRoof(a.World, a.Hero)) seen.Add((PowerMobility.Aloft(a.World, a.Hero), PlayerWalk.TriesMps(a.World, a.Hero), a.Hero.Fine!.X, a.Hero.Fine.Y));
        }
        Assert.Equal(building, PlayerGround.BuildingIdAt(a.World, a.Hero.CurrentLocation));
        var up = seen.Where(s => s.Up).ToList();
        Assert.True(up.Count > 3, $"{up.Count} leituras na parede");
        Assert.All(up, s => Assert.Equal((0.0, up[0].X, up[0].Y), (s.Mps, s.X, s.Y)));
        Assert.All(seen, s => Assert.InRange(s.Mps, 0, 1.5 * most));
        Assert.True(PlayerWalk.TriesMps(a.World, a.Hero) < 1.5 * most);
    }

    [Fact]
    public void Without_the_speed_for_the_whole_wall_he_falls_from_where_it_ended()
    {
        var (a, street, _, height) = Wall(60);
        Jump(a);
        Come(a, street, 1, 10, steps: 10, into: 950); // já ao pé da parede, ainda no começo da arrancada
        Assert.True(Cause(a) == "parede", $"{Cause(a)}: {a.Hero.Fine}, {HighSpeed.MpsOf(a.World, a.Hero)} m/s de {HighSpeed.CeilingOf(a.World, a.Hero)}");
        Assert.Contains("sobe a parede", a.Service.Walk(a.World, "alan", 0, 1000).Error);
        double top = a.Hero.Combat!.Thrown!.Legs.Max(l => l.ApexCm) / 100.0;
        Assert.InRange(top, 0.5, height);
        a.Fast(10_000);
        Assert.False(PowerMobility.Aloft(a.World, a.Hero));
        Assert.Null(PlayerGround.BuildingIdAt(a.World, a.Hero.CurrentLocation));
    }

    [Fact]
    public void From_the_roof_he_comes_down_falling_and_hanging_first_hurts_less()
    {
        int Hurt(bool runs)
        {
            var (a, street, _, _) = Wall(60);
            Jump(a);
            Come(a, street, 1, 60, steps: 12);
            a.Service.Walk(a.World, "alan", 0, 0);
            a.Fast(3000);
            Assert.True(PowerMobility.OnRoof(a.World, a.Hero));
            a.Hero.SetHealth(100);
            Go(a, -1, 400, runs);
            Assert.Equal("telhado", Cause(a));
            a.Fast(10_000);
            Assert.False(PowerMobility.Aloft(a.World, a.Hero));
            return a.Hero.Health;
        }
        int hung = Hurt(false), ran = Hurt(true);
        Assert.True(hung > ran, $"pendurado {hung}, correndo {ran}");
    }
}
