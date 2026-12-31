using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1019: quem vem do ar ou do telhado pousa em chão seco de onde se sai a pé, igual para jogador e NPC; nunca na água nem num vão fechado
/// entre paredes, se há outro lugar.</summary>
public class PowerLandingTests
{
    private static readonly string Powers = string.Join(", ", Power("asas", "\"movement.flight:4\", \"movement.ascend:30:10\""),
        Power("garra", "\"movement.climb:2\""), Power("mola", "\"movement.leap:60:12\""), Power("dom"));

    private static PowerArena World(bool player, params string[] also)
    {
        var a = Of(3, Powers, "asas", player: player);
        foreach (string power in also) Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, power).IsSuccess);
        return a;
    }

    private static bool Water(PowerArena a, CellCoord cell) => a.World.Map.TryGetCell(cell, out var ground) && ground.HasWater;

    /// <summary>O rio que corta o mapa de oeste a leste: uma célula dele com seis de chão aberto ao sul, e a primeira seca (a margem).</summary>
    internal static (CellCoord River, CellCoord Shore) River(PowerArena a)
    {
        bool Open(CellCoord c, bool water) => a.World.Map.TryGetCell(c, out _) && Water(a, c) == water && PowerMobility.ObstacleM(a.World, c) <= 0;
        var river = a.World.Map.Cells.Select(c => c.Coord).First(c => c.X > 50 && Enumerable.Range(-4, 9).All(i => Open(new CellCoord(c.X + i, c.Y), true))
            && Enumerable.Range(1, 6).All(i => Open(new CellCoord(c.X, c.Y + i), false)));
        return (river, new CellCoord(river.X, river.Y + 1));
    }

    /// <summary>Um vão de 3×3 fechado por quatro casas coladas, e a casa do lado oeste. Devolve o meio dele.</summary>
    private static (CellCoord Middle, LivingWorld.Domain.Cities.Buildings.Building West) Pocket(PowerArena a, int floors = 1)
    {
        var o = Clearing(a, 19, 19);
        o = new CellCoord(o.X + 8, o.Y + 8);
        Raise(a, new CellCoord(o.X - 3, o.Y - 3), 9, 3, floors);
        Raise(a, new CellCoord(o.X - 3, o.Y + 3), 9, 3, floors);
        Raise(a, new CellCoord(o.X + 3, o.Y), 3, 3, floors);
        var west = Raise(a, new CellCoord(o.X - 3, o.Y), 3, 3, floors);
        var middle = new CellCoord(o.X + 1, o.Y + 1);
        Assert.Equal(9, Walked(a, middle, 200).Count(c => PlayerGround.BuildingIdAt(a.World, c) is null)); // dali só se entra nas casas, que têm uma porta só
        return (middle, west);
    }

    /// <summary>As células aonde se chega a pé daqui, pelo passo do corpo, até <paramref name="limit"/>.</summary>
    private static HashSet<CellCoord> Walked(PowerArena a, CellCoord from, int limit)
    {
        var seen = new HashSet<CellCoord> { from };
        var open = new Queue<CellCoord>([from]);
        while (seen.Count < limit && open.TryDequeue(out var cell))
            for (int i = 0; i < 9; i++)
                if (new CellCoord(cell.X - 1 + i % 3, cell.Y - 1 + i / 3) is var next && !seen.Contains(next)
                    && PlayerGround.TerrainRefusal(a.World, 0, null, cell, next, c => PlayerGround.At(a.World, c)) is null)
                {
                    seen.Add(next);
                    open.Enqueue(next);
                }
        return seen;
    }

    private static void Hover(PowerArena a, CellCoord cell, double meters)
    {
        Place(a.World, a.Hero, cell);
        long now = a.World.CurrentDate.TotalMilliseconds;
        int cm = (int)Math.Round(meters * 100);
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { Air = new PowerAir("asas", PowerAir.Flight, now, now, cm, cm) { ClimbMps = 10 } } });
    }

    /// <summary>Espera pousar; onde o arco diz que vai pousar é onde pousa.</summary>
    private static void OnSafeGround(PowerArena a)
    {
        var said = PowerMobility.AirOf(a.World, a.Hero) is { Kind: PowerAir.Leap, ToCm: 0 } air ? new CellCoord((int)(air.ToX / 1000), (int)(air.ToY / 1000)) : (CellCoord?)null;
        for (int i = 0; i < 400 && PowerMobility.AirOf(a.World, a.Hero) is not null; i++) a.Fast(Fine);
        Assert.Null(PowerMobility.AirOf(a.World, a.Hero));
        var at = a.Hero.CurrentLocation;
        if (said is not null) Assert.Equal(said, at);
        Assert.False(Water(a, at), $"{at} é água");
        Assert.Equal(0, PowerMobility.ObstacleM(a.World, at));
        Assert.True(Walked(a, at, 500).Count >= 500, $"{at} não tem saída");
    }

    private static string? Why(PowerArena a, string power, CellCoord? cell = null, double? z = null)
    {
        var done = PowerCommands.Use(a.World, a.Ctx, a.Hero, power, null, cell, z);
        return done.IsSuccess ? done.Value!.Applied ? null : done.Value.Reason : done.Error;
    }

    // --- pouso forçado ---

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_loses_the_flight_over_the_river_falls_in_an_arc_to_the_nearest_shore(bool player)
    {
        var a = World(player, "dom");
        var (river, shore) = River(a);
        Hover(a, river, 8);
        ExtraordinaryStateSystem.Lose(a.World, a.Ctx, a.Hero, "asas", "teste");
        Assert.Equal(PowerAir.Leap, PowerMobility.AirOf(a.World, a.Hero)!.Kind);
        Assert.Equal(8, PowerMobility.HeightM(a.World, a.Hero), 1); // de onde estava
        OnSafeGround(a);
        Assert.Equal(shore, a.Hero.CurrentLocation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_loses_the_flight_over_a_closed_gap_falls_outside_it(bool player)
    {
        var a = World(player, "dom");
        Hover(a, Pocket(a).Middle, 10);
        ExtraordinaryStateSystem.Lose(a.World, a.Ctx, a.Hero, "asas", "teste");
        OnSafeGround(a);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Who_is_put_down_at_once_goes_to_safe_ground(bool player, bool water)
    {
        var a = World(player);
        Hover(a, water ? River(a).River : Pocket(a).Middle, 6);
        PowerMobility.Land(a.World, a.Ctx, a.Hero);
        Assert.Null(PowerMobility.AirOf(a.World, a.Hero));
        OnSafeGround(a);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_loses_the_grip_on_a_roof_beside_a_closed_gap_falls_on_the_street_side(bool player)
    {
        var a = World(player, "garra", "dom");
        var (middle, west) = Pocket(a);
        OnTheRoofOf(a, west, PowerMobility.HeightM(west), new CellCoord(middle.X - 2, middle.Y)); // encostado no vão
        ExtraordinaryStateSystem.Lose(a.World, a.Ctx, a.Hero, "garra", "teste");
        OnSafeGround(a);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_loses_the_grip_on_a_wall_over_the_water_falls_on_the_shore(bool player)
    {
        var a = World(player, "garra", "dom");
        var (river, _) = River(a);
        var house = Raise(a, new CellCoord(river.X + 1, river.Y - 1), 3, 3, 2);
        Place(a.World, a.Hero, river);
        Assert.Null(Why(a, "garra", z: 4));
        a.Fast(2500);
        Assert.Equal((4.0, house.Id.Value), (Math.Round(PowerMobility.HeightM(a.World, a.Hero), 1), PowerMobility.AirOf(a.World, a.Hero)!.AnchorBuilding));
        ExtraordinaryStateSystem.Lose(a.World, a.Ctx, a.Hero, "garra", "teste");
        OnSafeGround(a);
    }

    [Fact]
    public void Who_comes_back_to_a_cell_walled_in_meanwhile_is_put_on_the_street()
    {
        var a = World(player: false);
        a.World.UseMultiverse(new MultiverseRules());
        var o = Clearing(a, 19, 19);
        Place(a.World, a.Hero, new CellCoord(o.X + 9, o.Y + 9));
        var capsule = Crossing.Leave(a.World, a.Ctx, a.Hero, 9);
        Assert.Equal(Pocket(a).Middle, a.Hero.CurrentLocation);
        var back = Crossing.Arrive(a.World, a.Ctx, capsule);
        Assert.True(Walked(a, back.CurrentLocation, 500).Count >= 500);
    }

    [Fact]
    public void With_no_safe_ground_in_reach_the_open_ground_below_still_serves()
    {
        var a = World(player: false, "dom");
        var (middle, west) = Pocket(a);
        west.Edit = new LivingWorld.Domain.Cities.Buildings.HomeEdit // a casa toma o mapa inteiro: só sobra o vão
        {
            Cells = [.. a.World.Map.Cells.Select(c => c.Coord).Where(c => (Math.Abs(c.X - middle.X) > 1 || Math.Abs(c.Y - middle.Y) > 1) && PlayerGround.BuildingIdAt(a.World, c) is null)
                .Select(c => new CellCoord(c.X - west.Position!.Value.X, c.Y - west.Position.Value.Y))],
        };
        west.Edit.Touch();
        LivingWorld.Domain.Cities.Buildings.Building.TouchLayoutVersion();
        Hover(a, middle, 6);
        PowerMobility.ForceDown(a.World, a.Ctx, a.Hero);
        a.Fast(3000);
        Assert.Null(PowerMobility.AirOf(a.World, a.Hero));
        Assert.Equal(middle, a.Hero.CurrentLocation);
    }

    // --- pouso por vontade ---

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_leap_into_the_river_lands_on_the_shore_before_it(bool player)
    {
        var a = World(player, "mola");
        var (river, shore) = River(a);
        Place(a.World, a.Hero, new CellCoord(shore.X, shore.Y + 5));
        Assert.Null(Why(a, "mola", river));
        OnSafeGround(a);
        Assert.Equal(shore, a.Hero.CurrentLocation);
    }

    [Fact]
    public void A_leap_that_could_only_end_in_water_is_refused_and_who_is_already_in_it_can_leap()
    {
        var a = World(player: false, "mola");
        var (river, shore) = River(a);
        Place(a.World, a.Hero, shore);
        Assert.Contains("água ou vão", Why(a, "mola", river));
        Assert.Null(PowerMobility.AirOf(a.World, a.Hero));
        Place(a.World, a.Hero, river);
        Assert.Null(Why(a, "mola", new CellCoord(river.X - 3, river.Y)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_leap_into_a_closed_gap_does_not_end_there(bool player)
    {
        var a = World(player, "mola");
        var (middle, _) = Pocket(a);
        Place(a.World, a.Hero, new CellCoord(middle.X - 8, middle.Y));
        Assert.Null(Why(a, "mola", middle));
        OnSafeGround(a);
    }

    [Theory]
    [InlineData(true, "água")]
    [InlineData(false, "vão")]
    public void Who_flies_over_water_or_a_closed_gap_is_told_why_the_body_does_not_come_down(bool water, string why)
    {
        var a = World(player: false);
        Hover(a, water ? River(a).River : Pocket(a).Middle, 6);
        string said = Why(a, "asas", z: 0)!;
        Assert.StartsWith(PlayerCommands.Conflict, said);
        Assert.Contains(why, said);
        Assert.Equal(6, PowerMobility.HeightM(a.World, a.Hero), 1);
        Assert.Null(Why(a, "asas", z: 3)); // mais baixo, pode
    }

    [Fact]
    public void Who_is_coming_down_beside_the_river_does_not_drift_over_it()
    {
        var a = World(player: true);
        var (_, shore) = River(a);
        Hover(a, shore, 20);
        Assert.Null(Why(a, "asas", z: 0));
        for (int i = 0; i < 200 && PowerMobility.AirOf(a.World, a.Hero) is not null; i++)
        {
            a.Service.Walk(a.World, "alan", 0, -1000);
            a.Fast(Fine);
            if (PowerMobility.AirOf(a.World, a.Hero) is not null) Assert.False(Water(a, a.Hero.CurrentLocation));
        }
        Assert.Null(PowerMobility.AirOf(a.World, a.Hero));
    }

    [Fact]
    public void Who_climbs_down_is_sent_to_the_edge_that_leads_to_the_street()
    {
        var a = World(player: false, "garra");
        var (middle, west) = Pocket(a);
        var inner = new CellCoord(middle.X - 2, middle.Y);
        OnTheRoofOf(a, west, PowerMobility.HeightM(west), inner);
        string said = Why(a, "garra", new CellCoord(inner.X + 1, inner.Y), 0)!;
        Assert.StartsWith(PlayerCommands.Conflict, said);
        Assert.Contains("vão", said);
        OnTheRoofOf(a, west, PowerMobility.HeightM(west), new CellCoord(inner.X - 2, inner.Y));
        Assert.Null(Why(a, "garra", z: 0));
        OnSafeGround(a);
    }

    // --- #1063: ninguém fica preso num vão entre casas ---

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nobody_teleports_into_a_closed_gap(bool player)
    {
        var a = World(player);
        var middle = Pocket(a).Middle;
        Assert.Contains("vão fechado", LivingWorld.Simulation.Extraordinary.Mechanics.TeleportMechanic.DestinationError(a.World, middle)!);
        var open = new CellCoord(middle.X, middle.Y - 7);
        Assert.Null(LivingWorld.Simulation.Extraordinary.Mechanics.TeleportMechanic.DestinationError(a.World, open));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_stands_in_a_closed_gap_and_loses_what_took_them_there_gets_out(bool player)
    {
        var a = World(player, "dom");
        Place(a.World, a.Hero, Pocket(a).Middle);
        ExtraordinaryStateSystem.Lose(a.World, a.Ctx, a.Hero, "asas", "teste");
        OnSafeGround(a);
    }

    [Fact]
    public void Who_can_still_fly_out_of_the_gap_stays_where_they_are()
    {
        var a = World(player: true, "dom");
        var middle = Pocket(a).Middle;
        Place(a.World, a.Hero, middle);
        ExtraordinaryStateSystem.Lose(a.World, a.Ctx, a.Hero, "dom", "teste");
        Assert.Equal(middle, a.Hero.CurrentLocation);
    }
}
