using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073: voo com altura, salto, amarra em prédio alto e corrida longa, no passo fino do jogador e na viagem do NPC.</summary>
public class PowerMobilityTests
{
    private const string Reserve = "\"Energy\": { \"Max\": 100, \"Start\": 1 }";
    private static readonly string Wings = Power("asas", "\"movement.flight:4\", \"movement.ascend:30:10:5\"", extra: Reserve);
    private static readonly string Spring = Power("mola", "\"movement.leap:60:30\"");
    private static readonly string Thread = Power("fio", "\"movement.tether:40:3:15\"");

    /// <summary>Um prédio da vila com chão aberto dos dois lados na mesma linha: a célula antes, a depois e a altura dele.</summary>
    internal static (Building Building, CellCoord Before, CellCoord After, double Height) Crossing(PowerArena a, int margin = 1, bool unlit = false)
    {
        bool Open(CellCoord c) => PowerMobility.ObstacleM(a.World, c) <= 0 && PlayerGround.Walkable(a.World, c);
        foreach (var building in a.World.Buildings)
        {
            if (building.Position is null || PlayerGround.DoorOf(building) is not { } door) continue;
            var before = door.Door;
            while (PlayerGround.BuildingIdAt(a.World, before) == building.Id.Value) before = new CellCoord(before.X - 1, before.Y);
            var after = door.Door;
            while (PlayerGround.BuildingIdAt(a.World, after) == building.Id.Value) after = new CellCoord(after.X + 1, after.Y);
            before = new CellCoord(before.X - margin, before.Y);
            after = new CellCoord(after.X + margin - 1, after.Y);
            if (!Enumerable.Range(0, margin + 1).All(i => Open(new CellCoord(before.X + i, before.Y)))
                || !Enumerable.Range(0, margin).All(i => Open(new CellCoord(after.X - i, after.Y)))) continue;
            if (unlit && a.World.Buildings.Any(b => b.Position is not null && PlayerGround.DoorOf(b) is { } lamp && Math.Max(Math.Abs(lamp.Doorstep.X - before.X), Math.Abs(lamp.Doorstep.Y - before.Y)) <= 3)) continue; // #1504: a porta tem poste
            return (building, before, after, PowerMobility.HeightM(building));
        }
        throw new InvalidOperationException("nenhum prédio com chão aberto dos dois lados");
    }

    [Fact]
    public void Flight_climbs_crosses_over_a_building_that_stops_who_walks_and_lands_on_open_ground()
    {
        var a = Of(3, Wings, "asas");
        var (building, before, after, height) = Crossing(a);
        Place(a.World, a.Hero, before);
        Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, height + 5).Value!.Applied);
        a.Fast(500);
        Assert.InRange(PowerMobility.HeightM(a.World, a.Hero), 4.5, 5.1); // 10 m/s
        a.Fast(3000);
        Assert.Equal(height + 5, PowerMobility.HeightM(a.World, a.Hero), 1);

        bool over = false;
        for (int i = 0; i < 200 && a.Hero.CurrentLocation.X < after.X; i++)
        {
            Assert.True(a.Service.Walk(a.World, "alan", 1000, 0).IsSuccess);
            a.Fast(50);
            if (PlayerGround.BuildingIdAt(a.World, a.Hero.CurrentLocation) != building.Id.Value) continue;
            over = true;
            Assert.Null(PlayerGround.InsideBuilding(a.World, a.Hero)); // passa por cima, não entra
            Assert.StartsWith(PlayerCommands.Conflict, a.Service.UsePower(a.World, "alan", "asas", null, null, null, 0).Error); // não pousa no telhado
        }
        Assert.True(over);
        Assert.True(a.Hero.CurrentLocation.X >= after.X);
        a.Service.Walk(a.World, "alan", 0, 0);
        Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, 0).IsSuccess);
        a.Fast(3000);
        Assert.Null(a.State.Runtime!.Air);
        Assert.Equal(0, PowerMobility.HeightM(a.World, a.Hero));
    }

    /// <summary>#1308: a altura que o jogador vê chega atrasada. Soltar a tecla no ar para na altura de agora; soltá-la ao pousar não decola de novo.</summary>
    [Fact]
    public void Letting_go_of_the_key_stays_at_the_height_of_now_and_never_takes_off_again()
    {
        var a = Of(3, Wings, "asas");
        Assert.StartsWith(PlayerCommands.Conflict, a.Service.UsePower(a.World, "alan", "asas", null, null, null, 10, aloft: true).Error);
        Assert.Null(a.State.Runtime?.Air);
        Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, 20).Value!.Applied);
        a.Fast(500);
        Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, aloft: true).IsSuccess);
        double stopped = PowerMobility.HeightM(a.World, a.Hero);
        a.Fast(1000);
        Assert.Equal(stopped, PowerMobility.HeightM(a.World, a.Hero), 1);
        Assert.InRange(stopped, 4.5, 5.1);
        Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, 0, aloft: true).IsSuccess);
        a.Fast(2000);
        Assert.StartsWith(PlayerCommands.Conflict, a.Service.UsePower(a.World, "alan", "asas", null, null, null, aloft: true).Error);
        Assert.Null(a.State.Runtime!.Air);
        Assert.Equal(0, PowerMobility.HeightM(a.World, a.Hero));
    }

    [Fact]
    public void A_low_flight_is_stopped_by_the_building_it_does_not_clear()
    {
        var a = Of(3, Wings, "asas");
        var (building, before, _, height) = Crossing(a);
        Place(a.World, a.Hero, before);
        Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, height - 1).IsSuccess);
        for (int i = 0; i < 60; i++)
        {
            a.Service.Walk(a.World, "alan", 1000, 0);
            a.Fast(50);
            Assert.NotEqual(building.Id.Value, PlayerGround.BuildingIdAt(a.World, a.Hero.CurrentLocation));
        }
    }

    [Fact]
    public void A_flight_without_energy_comes_down_by_itself()
    {
        var a = Of(3, Wings.Replace("\"Max\": 100", "\"Max\": 10"), "asas");
        Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, 10).IsSuccess);
        a.Fast(1900);
        Assert.Equal(10, PowerMobility.HeightM(a.World, a.Hero), 1); // cinco por segundo: dois segundos de voo
        a.Fast(1500);
        Assert.Null(a.State.Runtime!.Air);
        Assert.Equal(0, a.Energy, 1);
    }

    [Fact]
    public void Who_is_in_the_air_is_out_of_reach_and_does_not_use_the_ground()
    {
        var a = Of(3, Wings, "asas", apart: 1);
        Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, 10).IsSuccess);
        a.Fast(1500);
        Assert.Contains("fora do alcance", a.Service.Strike(a.World, "alan", a.Other.Id).Error);
        Assert.StartsWith(PlayerCommands.Conflict, a.Service.Move(a.World, "alan", 1, 0).Error);
        Assert.StartsWith(PlayerCommands.Conflict, a.Service.Jump(a.World, "alan").Error);
    }

    [Fact]
    public void A_leap_goes_over_a_lower_building_and_lands_on_the_cell_or_short_of_a_higher_one()
    {
        var a = Of(3, Spring, "mola");
        var (_, before, target, _) = Crossing(a, margin: 4);
        Place(a.World, a.Hero, before);
        Assert.True(a.Service.UsePower(a.World, "alan", "mola", null, target.X, target.Y).Value!.Applied);
        Assert.StartsWith(PlayerCommands.Conflict, a.Service.Walk(a.World, "alan", 1000, 0).Error);
        long end = a.State.Runtime!.Air!.EndMs;
        a.Fast((int)(end - a.World.CurrentDate.TotalMilliseconds) / 2 / 50 * 50);
        Assert.InRange(PowerMobility.HeightM(a.World, a.Hero), 28, 30);
        a.Fast(3000);
        Assert.Null(a.State.Runtime!.Air);
        Assert.Equal(target, a.Hero.CurrentLocation);

        // o arco baixo não vence o prédio: pousa na última célula aberta antes dele
        var low = Of(3, Spring.Replace(":60:30", ":60:1"), "mola");
        Place(low.World, low.Hero, before);
        Assert.True(low.Service.UsePower(low.World, "alan", "mola", null, target.X, target.Y).Value!.Applied);
        low.Fast(2000);
        Assert.Equal(new CellCoord(before.X + 4, before.Y), low.Hero.CurrentLocation);
    }

    [Fact]
    public void The_thread_needs_a_tall_building_in_reach()
    {
        var a = Of(3, Thread, "fio");
        var (building, before, _, height) = Crossing(a);
        Place(a.World, a.Hero, before);
        var target = new CellCoord(before.X - 3, before.Y);
        Assert.True(a.Service.UsePower(a.World, "alan", "fio", null, target.X, target.Y).Value!.Applied);
        var air = a.State.Runtime!.Air!;
        Assert.Equal(PowerAir.Tether, air.Kind);
        Assert.NotNull(air.AnchorBuilding);
        Assert.Equal(300, air.EndMs - air.StartMs); // três células de 1,5 m a 15 m/s
        a.Fast(500);
        Assert.Equal(target, a.Hero.CurrentLocation);

        var none = Of(3, Thread.Replace(":40:3:15", ":40:90:15"), "fio");
        Place(none.World, none.Hero, before);
        Assert.Contains("nenhum prédio de ao menos 90 m", none.Service.UsePower(none.World, "alan", "fio", null, target.X, target.Y).Value!.Reason);
        Assert.Null(none.State.Runtime?.Air);
    }

    [Fact]
    public void The_sprint_runs_at_the_declared_speed_while_there_is_energy()
    {
        var a = Of(3, Power("corredor", "\"movement.sprint:12:10\"", mode: "Passive", extra: "\"Energy\": { \"Max\": 10, \"Start\": 1 }"), "corredor", apart: 12);
        var from = a.Hero.CurrentLocation;
        double walk = PlayerWalk.SpeedMps(a.World, a.Hero, from, new CellCoord(from.X + 1, from.Y));
        double run = PlayerWalk.SpeedMps(a.World, a.Hero, from, new CellCoord(from.X + 1, from.Y), running: true);
        Assert.True(run > 3 * walk, $"{run} contra {walk}");
        for (int i = 0; i < 22; i++) { Assert.True(a.Service.Walk(a.World, "alan", i % 2 == 0 ? 1000 : -1000, 0, run: true).IsSuccess); a.Fast(50); }
        Assert.Equal(0, a.Energy, 1);
        Assert.True(PlayerWalk.SpeedMps(a.World, a.Hero, from, new CellCoord(from.X + 1, from.Y), running: true) < run / 2);
    }

    [Theory]
    [InlineData("movement.leap:10")]
    [InlineData("movement.ascend:0:1")]
    [InlineData("movement.tether:10:3")]
    [InlineData("movement.sprint:abc")]
    public void Bad_movement_is_refused_at_load(string token) =>
        Assert.Contains(token, LoadError(Power("x", $"\"{token}\"")), StringComparison.Ordinal);

    [Fact]
    public void A_launch_in_a_power_that_acts_alone_is_refused_at_load() =>
        Assert.StartsWith("Extraordinary.Descriptors[x].Mode", LoadError(Power("x", "\"movement.leap:10:3\"", mode: "Passive")));

    [Fact]
    public void Player_and_npc_leap_to_the_same_place()
    {
        var player = Of(7, Spring, "mola", apart: 5);
        var npc = Of(7, Spring, "mola", apart: 5, player: false);
        var target = new CellCoord(player.Hero.CurrentLocation.X + 4, player.Hero.CurrentLocation.Y);
        Assert.True(player.Service.UsePower(player.World, "alan", "mola", null, target.X, target.Y).Value!.Applied);
        Assert.True(PowerCommands.Use(npc.World, npc.Ctx, npc.Hero, "mola", null, target).Value!.Applied);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(player.State.Runtime), System.Text.Json.JsonSerializer.Serialize(npc.State.Runtime));
    }
}
