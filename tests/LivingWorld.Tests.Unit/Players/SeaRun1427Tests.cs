using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1427: o mar fundo barra quem anda, não quem vem depressa o bastante para a água o segurar; e ninguém bate nele como numa parede.</summary>
public sealed class SeaRun1427Tests(ITestOutputHelper output)
{
    private sealed record Coast(WorldState World, WorldClock Clock, PlayerService Service, Npc Hero)
    {
        public CellCoord Here => PlayerGround.PoseOf(World, Hero);
        public bool Deep => World.Map.Geology!.IsDeepSea(Here);
        public string? Cause => Hero.Combat?.Thrown?.Cause;

        /// <summary>Anda para o mar (norte) ou para a terra, em passos de 10 ms, até cair.</summary>
        public void Go(int steps, int way = -1000, bool run = true)
        {
            for (int i = 0; i < steps && !Impacts.Down(World, Hero); i++)
            {
                Service.Walk(World, "alan", 0, way, run);
                Clock.Tick(World, 10);
            }
        }

        public void Come(CellCoord at, double mps)
        {
            PlayerControlTests.Place(World, Hero, at);
            long now = World.CurrentDate.TotalMilliseconds;
            Hero.SetFine(new FinePose(at.X * FinePose.PerCell + 500, at.Y * FinePose.PerCell + 500, 0, -1000, now) { Run = true, CmdMs = now, Cmps = (int)(mps * 100) });
        }

        /// <summary>Espera o corpo voltar a obedecer; devolve quantos segundos levou.</summary>
        public double Rest(int seconds)
        {
            long from = World.CurrentDate.TotalMilliseconds;
            while (Impacts.Down(World, Hero) && World.CurrentDate.TotalMilliseconds - from < seconds * 1000L) Clock.Tick(World, 50);
            return (World.CurrentDate.TotalMilliseconds - from) / 1000.0;
        }
    }

    private static Coast Bay(int mps)
    {
        var root = JsonNode.Parse(File.ReadAllText(RepoFolder.Of("scenarios", "periods", "enseada.json")))!.AsObject();
        root["Extraordinary"] = JsonNode.Parse($$"""{ "Enabled": true, "Descriptors": [{{PowerArena.Power("corredor", $"\"movement.sprint:{mps}\"", mode: "Passive")}}] }""");
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        world.UsePlayers(PlayerControlTests.NoPace with { Impact = new BodyImpactRules(), Fast = new FastBodyRules { RampS = 0.3, HungerShare = 0.01, StopM = 3 } });
        var hero = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 18 and < 50);
        hero.SetHealth(100);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, new TickContext(world, world.Rng, world.Scheduler), hero.Id, "corredor").IsSuccess);
        var service = new PlayerService(new PlayerAbsenceTests.AllEvents());
        Assert.True(service.Incarnate(world, hero.Id, "alan", PossessionMode.Full).IsSuccess);
        Assert.True(service.SetTickDelta(world, "admin", 50).IsSuccess);
        return new(world, clock, service, hero);
    }

    /// <summary>Uma célula seca da praia com o mar fundo ao norte, e a primeira funda dali.</summary>
    private static (CellCoord Shore, CellCoord Brink) Beach(WorldState world)
    {
        var g = world.Map.Geology!;
        foreach (var c in world.Map.Cells.Select(c => c.Coord))
        {
            if (g.IsWater(c) || PlayerGround.At(world, c) is not null || !g.IsSea(new(c.X, c.Y - 1))) continue;
            int k = 1;
            while (k < 20 && g.IsSea(new(c.X, c.Y - k)) && !g.IsDeepSea(new(c.X, c.Y - k))) k++;
            if (k is > 2 and < 20 && Enumerable.Range(k, 25).All(i => g.IsDeepSea(new(c.X, c.Y - i)))) return (c, new(c.X, c.Y - k));
        }
        throw new InvalidOperationException("nenhuma praia com fundo ao norte");
    }

    private static bool OpensNorth(Coast a) => (PlayerGround.Mask(a.World, 0, null, a.Here, 0, a.Hero)[0] & 1 << 1) != 0;

    [Fact]
    public void Fast_enough_he_crosses_the_deep_and_letting_go_he_sinks_and_comes_out_on_the_shore()
    {
        var a = Bay(100);
        var (shore, brink) = Beach(a.World);
        Assert.Contains("água funda", PlayerGround.StepRefusal(a.World, a.Hero, new(brink.X, brink.Y + 1), brink)); // parado, o fundo o barra
        a.Come(shore, 80);
        a.Go(40);
        Assert.False(Impacts.Down(a.World, a.Hero), a.Cause);
        Assert.True(a.Deep, $"{a.Here}, a praia em {shore}");
        Assert.True(HighSpeed.MpsOf(a.World, a.Hero) > 60, $"{HighSpeed.MpsOf(a.World, a.Hero)} m/s");
        Assert.True(OpensNorth(a), "o cliente prevê o mesmo passo");
        int health = a.Hero.Health;
        a.Service.Walk(a.World, "alan", 0, 0);
        Assert.Equal("agua", a.Cause);
        double took = a.Rest(120);
        output.WriteLine($"saiu em {took:F0} s, saúde {health} -> {a.Hero.Health}");
        Assert.True(a.Hero.IsAlive);
        Assert.InRange(health - a.Hero.Health, 0, 15);
        Assert.False(a.World.Map.Geology!.IsWater(a.Here));
        a.Go(100, way: 1000, run: false);
        Assert.NotEqual("batida", a.Cause);
    }

    /// <summary>Ainda empurra para o largo, mas as pernas já não dão a velocidade que a água pede: fica nadando ali, dono do corpo, e volta para a terra quando quer.</summary>
    [Fact]
    public void Losing_speed_over_the_deep_he_swims_and_never_hits_the_sea()
    {
        var a = Bay(20);
        var (_, brink) = Beach(a.World);
        a.Come(new(brink.X, brink.Y - 6), 40);
        a.Go(300);
        Assert.Null(a.Cause);
        Assert.InRange(HighSpeed.MpsOf(a.World, a.Hero), 0, a.World.Players.RunMaxMps);
        Assert.InRange(a.Here.Y, brink.Y - 8, brink.Y); // sem a velocidade, o fundo volta a barrar
        long from = a.World.CurrentDate.TotalMilliseconds;
        while (a.World.Map.Geology!.IsWater(a.Here) && a.World.CurrentDate.TotalMilliseconds - from < 180_000) a.Go(1, way: 1000, run: false);
        output.WriteLine($"nadou para a terra em {(a.World.CurrentDate.TotalMilliseconds - from) / 1000} s");
        Assert.False(a.World.Map.Geology!.IsWater(a.Here), $"{a.Here}");
        Assert.Null(a.Cause);
        Assert.Equal(100, a.Hero.Health);
    }

    [Fact]
    public void Where_the_map_ends_over_the_deep_there_is_nothing_to_hit_and_he_swims_back()
    {
        var a = Bay(100);
        var g = a.World.Map.Geology!;
        var edge = a.World.Map.Cells.Select(c => c.Coord).First(c => c.Y == 4 && Enumerable.Range(0, 5).All(y => g.IsDeepSea(new(c.X, y))));
        a.Come(edge, 80);
        a.Go(60);
        Assert.Null(a.Cause);
        Assert.Equal(0, a.Here.Y);
        Assert.InRange(HighSpeed.MpsOf(a.World, a.Hero), 0, a.World.Players.RunMaxMps);
        int left = g.WayAshore(a.Here).Count;
        for (int i = 0; i < 1000 && a.Deep; i++)
        {
            var next = g.WayAshore(a.Here)[0];
            a.Service.Walk(a.World, "alan", (next.X - a.Here.X) * 1000, (next.Y - a.Here.Y) * 1000);
            a.Clock.Tick(a.World, 50);
        }
        Assert.True(g.WayAshore(a.Here).Count < left, $"parado a {left} células da beira");
        Assert.Equal(100, a.Hero.Health);
    }

    [Fact]
    public void Too_slow_for_the_water_he_never_reaches_the_deep_nor_hits_it()
    {
        var a = Bay(20);
        var (shore, _) = Beach(a.World);
        a.Come(shore, 20);
        for (int i = 0; i < 400; i++)
        {
            a.Go(1);
            Assert.NotEqual("batida", a.Cause);
            Assert.False(a.Deep);
        }
        Assert.False(OpensNorth(a) && a.World.Map.Geology!.IsDeepSea(new(a.Here.X, a.Here.Y - 1)));
        Assert.True(a.Hero.IsAlive);
    }

    /// <summary>No ponto do mar mais longe da terra: ou sai sozinho, ou volta a obedecer e consegue nadar para a beira.</summary>
    [Fact]
    public void Sinking_far_from_land_nobody_gets_stuck()
    {
        var a = Bay(100);
        var g = a.World.Map.Geology!;
        var far = a.World.Map.Cells.Select(c => c.Coord).Where(g.IsDeepSea).MaxBy(c => g.WayAshore(c).Count);
        a.Come(far, 80);
        a.Service.Walk(a.World, "alan", 0, 0);
        double took = a.Rest(400);
        output.WriteLine($"{g.WayAshore(far).Count} células da beira; obedece depois de {took:F0} s em {a.Here}, fundo {a.Deep}");
        Assert.True(a.Hero.IsAlive);
        Assert.False(Impacts.Down(a.World, a.Hero));
        if (!a.Deep) return;
        int left = g.WayAshore(a.Here).Count;
        for (int i = 0; i < 2000 && a.Deep; i++)
        {
            var next = g.WayAshore(a.Here)[0];
            a.Service.Walk(a.World, "alan", (next.X - a.Here.X) * 1000, (next.Y - a.Here.Y) * 1000);
            a.Clock.Tick(a.World, 50);
        }
        Assert.True(g.WayAshore(a.Here).Count < left, $"parado a {left} células da beira");
    }
}
