using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Snapshot;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#825: grudar e subir na parede por fora, ficar de pé no telhado e pousar nele, com poder descrito só por dado, igual para jogador e NPC.</summary>
public class PowerClimbTests
{
    private const string Reserve = "\"Energy\": { \"Max\": 100, \"Start\": 1 }";
    private static readonly string Grip = Power("garra", "\"movement.climb:2\"");
    private static readonly string Wings = Power("asas", "\"movement.flight:4\", \"movement.ascend:30:10\"");
    private static readonly string Spring = Power("mola", "\"movement.leap:60:30\"");

    private static (PowerArena A, Building Building, CellCoord Before, CellCoord After, double Height) Wall(string powers, bool player = true, string power = "garra", string? also = null)
    {
        var a = Of(3, powers, power, player: player);
        if (also is not null) Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, also).IsSuccess);
        var (building, before, after, height) = PowerMobilityTests.Crossing(a, margin: 4);
        Place(a.World, a.Hero, new CellCoord(before.X + 3, before.Y) is var beside && PlayerGround.BuildingIdAt(a.World, new CellCoord(beside.X + 1, beside.Y)) == building.Id.Value
            ? beside : new CellCoord(before.X + 4, before.Y));
        return (a, building, a.Hero.CurrentLocation, after, height);
    }

    private static PowerUseResult Use(PowerArena a, string power = "garra", CellCoord? cell = null, double? z = null)
    {
        var done = PowerCommands.Use(a.World, a.Ctx, a.Hero, power, null, cell, z);
        Assert.True(done.IsSuccess, done.Error);
        return done.Value!;
    }

    private static double Height(PowerArena a) => PowerMobility.HeightM(a.World, a.Hero);

    private static long? Under(PowerArena a) => PlayerGround.BuildingIdAt(a.World, a.Hero.CurrentLocation);

    /// <summary>Com um poder de dois metros por segundo, o corpo já passou a beira.</summary>
    private static void ToTheRoof(PowerArena a, double height)
    {
        Assert.True(Use(a).Applied);
        a.Fast((int)Math.Ceiling(height / 2 * 1000 / Fine) * Fine + 2 * Fine);
        Assert.True(PowerMobility.OnRoof(a.World, a.Hero));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_body_climbs_outside_the_wall_and_ends_standing_on_the_roof(bool player)
    {
        var (a, building, street, _, height) = Wall(Grip, player);
        Assert.True(Use(a).Applied);
        a.Fast(1000);
        Assert.Equal(2, Height(a), 1); // 2 m/s
        Assert.Equal(street, a.Hero.CurrentLocation); // por fora da parede
        Assert.Null(PlayerGround.InsideBuilding(a.World, a.Hero));
        var hold = PowerMobility.HoldOf(a.World, a.Hero)!.Value;
        Assert.Equal(building.Id.Value, PlayerGround.BuildingIdAt(a.World, new CellCoord((int)Math.Floor(hold.X + 0.01), street.Y)));

        a.Fast((int)(height / 2 * 1000));
        Assert.Equal(height, Height(a), 1);
        Assert.Equal(building.Id.Value, Under(a));
        Assert.True(PowerMobility.OnRoof(a.World, a.Hero));
        Assert.Null(PlayerGround.InsideBuilding(a.World, a.Hero)); // em cima, não dentro
        Assert.Null(PowerMobility.HoldOf(a.World, a.Hero));
        a.Fast(5000);
        Assert.Equal(height, Height(a), 1); // fica lá
    }

    [Fact]
    public void On_the_wall_it_stays_at_the_height_asked_moves_along_it_and_goes_up_and_down()
    {
        var (a, building, street, _, height) = Wall(Grip);
        Use(a, z: 1.5);
        a.Fast(3000);
        Assert.Equal(1.5, Height(a), 2);
        for (int i = 0; i < 20; i++) // para longe da parede não vai: está grudado
        {
            Assert.True(a.Service.Walk(a.World, "alan", -1000, 0).IsSuccess);
            a.Fast(Fine);
        }
        Assert.Equal(street, a.Hero.CurrentLocation);
        double gap = PowerMobility.HoldOf(a.World, a.Hero)!.Value.X - PlayerCombat.Where(a.World, a.Hero).X;
        Assert.InRange(gap, 0.3, 0.5);
        for (int i = 0; i < 20; i++) // contra a parede também não: não entra na casa
        {
            a.Service.Walk(a.World, "alan", 1000, 0);
            a.Fast(Fine);
        }
        Assert.Equal(street, a.Hero.CurrentLocation);
        a.Service.Walk(a.World, "alan", 0, 0);

        Use(a, z: 0.5);
        a.Fast(1000);
        Assert.Equal(0.5, Height(a), 2);
        Use(a, z: height + 10); // do alto para cima é o telhado
        a.Fast((int)(height / 2 * 1000) + 100);
        Assert.Equal(building.Id.Value, Under(a));
        Assert.StartsWith(PlayerCommands.Conflict, PowerCommands.Use(a.World, a.Ctx, a.Hero, "garra", null, null, height).Error);
    }

    [Fact]
    public void On_the_roof_it_walks_up_to_the_edge_and_climbs_down_to_the_street()
    {
        var (a, building, street, _, height) = Wall(Grip);
        ToTheRoof(a, height);
        double last = -1;
        for (int i = 0; i < 600 && PlayerCombat.Where(a.World, a.Hero).X > last; i++) // até a parede do outro lado, seja qual for a largura
        {
            last = PlayerCombat.Where(a.World, a.Hero).X;
            a.Service.Walk(a.World, "alan", 1000, 0);
            a.Fast(Fine);
            Assert.Equal(building.Id.Value, Under(a)); // para na beira, não cai
            Assert.Equal(height, Height(a), 1);
        }
        Assert.NotEqual(building.Id.Value, PlayerGround.BuildingIdAt(a.World, new CellCoord(a.Hero.CurrentLocation.X + 1, street.Y))); // chegou à beira
        a.Service.Walk(a.World, "alan", 0, 0);
        Assert.StartsWith(PlayerCommands.Conflict, a.Service.Jump(a.World, "alan").Error);
        Use(a); // sem altura, desce
        Assert.Null(Under(a));
        a.Fast((int)(height / 2 * 1000) + 200);
        Assert.Null(a.State.Runtime!.Air);
        Assert.Equal(0, Height(a));
        Assert.Null(Under(a));
    }

    [Fact]
    public void Without_a_wall_beside_or_inside_a_house_it_does_not_leave_the_ground()
    {
        var a = Of(3, Grip, "garra");
        var (_, before, _, _) = PowerMobilityTests.Crossing(a, margin: 4);
        Place(a.World, a.Hero, before);
        Assert.False(Use(a).Applied);
        Assert.Null(a.State.Runtime?.Air);
    }

    [Fact]
    public void Holding_the_wall_spends_energy_and_the_empty_one_slides_down_but_the_roof_is_free()
    {
        string tired = Power("garra", "\"movement.climb:2:10\"", extra: "\"Energy\": { \"Max\": 20, \"Start\": 1 }");
        var (a, _, street, _, height) = Wall(tired);
        Use(a, z: 1);
        a.Fast(1900);
        Assert.Equal(1, Height(a), 1);
        a.Fast(700); // dois segundos grudado: acabou, e escorrega
        Assert.Null(a.State.Runtime!.Air);
        Assert.Equal(street, a.Hero.CurrentLocation);

        var (b, _, _, _, top) = Wall(tired.Replace("\"Max\": 20", "\"Max\": 100"));
        ToTheRoof(b, top);
        double left = b.Energy;
        b.Fast(3000);
        Assert.Equal(left, b.Energy, 1);
    }

    [Fact]
    public void Who_climbs_lands_on_a_roof_from_a_flight_and_from_a_leap_and_leaves_from_it()
    {
        var (a, building, street, _, height) = Wall($"{Grip}, {Wings}", also: "asas");
        Use(a, "asas", z: height + 5);
        a.Fast(3000);
        while (Under(a) != building.Id.Value)
        {
            Assert.True(a.Service.Walk(a.World, "alan", 1000, 0).IsSuccess);
            a.Fast(Fine);
        }
        a.Service.Walk(a.World, "alan", 0, 0);
        Use(a, "asas", z: 0); // embaixo é telhado: pousa nele
        a.Fast(2000);
        Assert.True(PowerMobility.OnRoof(a.World, a.Hero));
        Assert.Equal(height, Height(a), 1);
        Use(a, "asas", z: height + 6); // e dali levanta voo
        a.Fast(2000);
        Assert.Equal((PowerAir.Flight, height + 6), (a.State.Runtime!.Air!.Kind, Math.Round(Height(a), 1)));

        var (b, roof, from, _, tall) = Wall($"{Grip}, {Spring}", also: "mola");
        var onto = new CellCoord(from.X + 1, from.Y);
        Place(b.World, b.Hero, new CellCoord(from.X - 3, from.Y));
        Assert.True(Use(b, "mola", onto).Applied);
        b.Fast(6000);
        Assert.Equal(onto, b.Hero.CurrentLocation);
        Assert.Equal((true, tall), (PowerMobility.OnRoof(b.World, b.Hero), Math.Round(Height(b), 1)));
        Assert.True(Use(b, "mola", new CellCoord(from.X - 3, from.Y)).Applied); // e salta de volta à rua
        b.Fast(6000);
        Assert.Null(b.State.Runtime!.Air);
        Assert.Equal(new CellCoord(from.X - 3, from.Y), b.Hero.CurrentLocation);
        _ = (street, roof);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(true, 40)] // já longe da beira
    public void Who_loses_the_power_on_the_roof_falls_to_the_street_and_never_into_the_house(bool another, int steps)
    {
        var (a, _, _, _, height) = Wall($"{Grip}, {Spring}", also: another ? "mola" : null);
        ToTheRoof(a, height);
        for (int i = 0; i < steps; i++)
        {
            a.Service.Walk(a.World, "alan", 1000, 0);
            a.Fast(Fine);
        }
        a.Service.Walk(a.World, "alan", 0, 0);
        ExtraordinaryStateSystem.Lose(a.World, a.Ctx, a.Hero, "garra", "teste");
        Assert.Equal(another, PowerMobility.HeightM(a.World, a.Hero) > 0); // quem ainda porta algo cai com o tempo
        double top = 0;
        for (int i = 0; i < 200; i++)
        {
            top = Math.Max(top, Height(a));
            a.Fast(Fine);
        }
        Assert.True(top <= height + 0.01, $"{top} de {height}"); // quem cai não sobe antes
        Assert.Equal(0, Height(a));
        Assert.Null(Under(a));
    }

    [Fact]
    public void An_npc_attacked_beside_a_wall_escapes_to_the_roof_and_comes_down_when_the_hour_turns()
    {
        var (a, building, _, _, height) = Wall(Grip, player: false);
        a.Fast(Fine);
        Assert.True(PowerConduct.Escape(a.World, a.Ctx, a.Hero, a.Other));
        a.Fast((int)(height / 2 * 1000) + 200);
        Assert.Equal(building.Id.Value, Under(a));
        Assert.True(PlayerCombat.MetersBetween(a.World, a.Hero, a.Other) > a.World.Players.StrikeReachM);
        long hour = a.World.CurrentDate.TotalHours;
        while (a.World.CurrentDate.TotalHours == hour)
        {
            Assert.True(PowerMobility.OnRoof(a.World, a.Hero));
            a.Clock.Tick(a.World, 1000);
        }
        for (int i = 0; i < 30; i++) a.Clock.Tick(a.World, 1000);
        Assert.Null(PowerMobility.AirOf(a.World, a.Hero));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_is_weakened_on_the_roof_by_what_never_leaves_comes_down_when_the_hour_turns(bool player)
    {
        string frail = Power("garra", "\"movement.climb:2\"", extra: "\"IntrinsicVulnerabilities\": [\"brasa\"]");
        var a = Of(3, frail, "garra", player: player, block: "\"Origins\": { \"Emitters\": [{ \"Id\": \"cratera\", \"Type\": \"brasa\", \"Source\": \"near:town:1\", \"RadiusM\": 500 }] }");
        var (building, _, _, height) = PowerMobilityTests.Crossing(a);
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { WeakenedBy = null } });
        OnTheRoofOf(a, building, height);
        PowerEmissions.RefreshAll(a.World, a.Ctx, a.World.Extraordinary.Origins!);
        Assert.Equal("brasa", a.State.Runtime!.WeakenedBy);
        Assert.True(PowerMobility.OnRoof(a.World, a.Hero)); // na hora fica de pé

        long hour = a.World.CurrentDate.TotalHours;
        while (a.World.CurrentDate.TotalHours == hour) a.Clock.Tick(a.World, 1000);
        for (int i = 0; i < 30; i++) a.Clock.Tick(a.World, 1000);
        Assert.Equal("brasa", a.State.Runtime!.WeakenedBy);
        Assert.Equal(0, Height(a));
        Assert.Null(PowerMobility.AirOf(a.World, a.Hero));
    }

    /// <summary>Uma planta em L de um andar, colada em vizinhos de três: a reta até a rua mais perto passaria por dentro do vizinho do vão.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // sem rua ao norte: só dobrando a esquina do L
    public void Who_falls_from_an_l_shaped_roof_among_taller_neighbours_never_goes_through_them(bool closed)
    {
        var a = Of(3, $"{Grip}, {Spring}", "garra");
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "mola").IsSuccess); // quem ainda porta algo cai com o tempo
        var o = Clearing(a, 20, 22);
        o = new CellCoord(o.X + 7, o.Y + 6);
        var mine = Raise(a, o, 3, 9, 1, from x in Enumerable.Range(3, 7) from y in Enumerable.Range(6, 3) select new CellCoord(x, y));
        Raise(a, new CellCoord(o.X + 3, o.Y), 3, 6, 3);
        Raise(a, new CellCoord(o.X - 6, o.Y), 6, 9, 3);
        Raise(a, new CellCoord(o.X - 5, o.Y + 9), 15, 5, 3);
        if (closed) Raise(a, new CellCoord(o.X - 6, o.Y - 5), 12, 5, 3);
        var start = new CellCoord(o.X + 1, o.Y + 5);
        Assert.Equal(mine.Id.Value, PlayerGround.BuildingIdAt(a.World, start));
        OnTheRoofOf(a, mine, PowerMobility.HeightM(mine), start);

        ExtraordinaryStateSystem.Lose(a.World, a.Ctx, a.Hero, "garra", "teste");
        for (int i = 0; i < 400 && (Height(a) > 0 || i == 0); i++)
        {
            var (x, y) = PlayerCombat.Where(a.World, a.Hero); // o ponto do arco: a célula do corpo só muda no pouso
            var below = PlayerGround.BuildingIdAt(a.World, new CellCoord((int)Math.Floor(x), (int)Math.Floor(y)));
            Assert.True(below is null || below == mine.Id.Value, $"passo {i}: por dentro do prédio {below}");
            a.Fast(Fine);
        }
        Assert.Equal(0, Height(a));
        Assert.Null(Under(a));
    }

    /// <summary>De pé no telhado, sem a subida.</summary>
    internal static void OnTheRoofOf(PowerArena a, Building building, double height, CellCoord? at = null)
    {
        var cell = at ?? PlayerGround.DoorOf(building)!.Value.Door;
        Place(a.World, a.Hero, cell);
        long now = a.World.CurrentDate.TotalMilliseconds;
        int cm = (int)Math.Round(height * 100);
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { Air = new PowerAir("garra", PowerAir.Climb, now, now, cm, cm) { ClimbMps = 2, AnchorBuilding = building.Id.Value } } });
        Assert.True(PowerMobility.OnRoof(a.World, a.Hero));
    }

    internal static CellCoord Clearing(PowerArena a, int width, int depth) =>
        (from y in Enumerable.Range(1, a.World.Map.Height - depth - 1) from x in Enumerable.Range(1, a.World.Map.Width - width - 1) select new CellCoord(x, y))
        .First(c => Enumerable.Range(0, width * depth).All(i => PlayerGround.BuildingIdAt(a.World, new CellCoord(c.X + i % width, c.Y + i / width)) is null));

    internal static Building Raise(PowerArena a, CellCoord at, int width, int depth, int floors, IEnumerable<CellCoord>? more = null)
    {
        var building = new Building(a.World.NextBuildingIdAndAdvance(), a.World.Cities[0].Id, 1, 0, position: at, orientation: 0, shape: new BuildingShape(width, depth, floors));
        if (more is not null) building.Edit = new HomeEdit { Cells = [.. more] };
        a.World.AddBuilding(building);
        return building;
    }

    [Fact]
    public void The_climb_survives_the_snapshot_in_both_formats()
    {
        var (a, _, _, _, height) = Wall(Grip);
        void Same()
        {
            Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World))));
            var reopened = PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _));
            Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(reopened));
            Assert.Equal(a.State.Runtime!.Air, reopened.CarrierOf(a.Hero.Id)!.Runtime!.Air);
        }

        Assert.True(Use(a).Applied);
        a.Fast(1000); // na parede, a caminho do telhado
        Assert.NotEqual(0, a.State.Runtime!.Air!.ToX);
        Same();
        a.Fast((int)(height / 2 * 1000));
        Assert.True(PowerMobility.OnRoof(a.World, a.Hero));
        Same();
    }

    [Theory]
    [InlineData("\"movement.climb\"", "Active", "Effects")]
    [InlineData("\"movement.climb:0\"", "Active", "Effects")]
    [InlineData("\"movement.climb:2\"", "Passive", "Mode")]
    public void Bad_data_is_refused_at_load(string effect, string mode, string field) =>
        Assert.Contains(field, LoadError(Power("x", effect, mode: mode)));
}
