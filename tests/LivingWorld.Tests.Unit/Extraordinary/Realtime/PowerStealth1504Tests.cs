using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1504: o que quem não tem poder faz com o equipamento: planar do telhado, sumir na sombra e soltar fumaça. Tudo por dado.</summary>
public class PowerStealth1504Tests
{
    private static PowerUseResult Use(PowerArena a, string power, CellCoord? cell = null, double? z = null)
    {
        var done = PowerCommands.Use(a.World, a.Ctx, a.Hero, power, null, cell, z);
        Assert.True(done.IsSuccess, done.Error);
        return done.Value!;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void From_a_roof_the_cape_carries_the_body_as_far_as_the_height_gives(bool player)
    {
        var a = Of(3, Power("capa", "\"movement.glide:3:10\""), "capa", player: player);
        var (_, before, _, _) = PowerMobilityTests.Crossing(a, margin: 4);
        Place(a.World, a.Hero, before);
        var ground = PowerCommands.Use(a.World, a.Ctx, a.Hero, "capa", null, new CellCoord(before.X + 2, before.Y), null);
        Assert.False(ground is { IsSuccess: true, Value.Applied: true }); // do chão a capa não leva ninguém

        var beside = OnARoof(a);
        var opened = Use(a, "capa", before);
        Assert.True(opened.Applied, opened.Reason);
        double roof = PowerMobility.HeightM(a.World, a.Hero), last = double.MaxValue;
        for (int i = 0; i < 5; i++)
        {
            a.Fast(Fine);
            double now = PowerMobility.HeightM(a.World, a.Hero);
            Assert.True(now <= roof + PowerMobility.GlidePushM); // só o impulso das pernas acima do telhado
            Assert.True(now <= last || now >= roof); // e daí para baixo só desce
            last = now;
        }
        a.Fast(4000);
        Assert.Null(PowerMobility.AirOf(a.World, a.Hero));
        Assert.Equal(before, a.Hero.CurrentLocation);
    }

    /// <summary>Mirar além do que a altura dá não é recusa: o corpo vai na mesma direção, até onde ela leva.</summary>
    [Fact]
    public void Aiming_too_far_glides_as_far_as_the_height_gives()
    {
        var a = Of(3, Power("capa", "\"movement.glide:1:10\""), "capa"); // um por um: a rua em frente já fica além do que a altura dá
        var far = new CellCoord(0, OnARoof(a).Y); // para o lado da rua, até o fim do mapa
        var (x, y) = PlayerCombat.Where(a.World, a.Hero);
        double reach = PowerMobility.HeightM(a.World, a.Hero);
        Assert.True(Math.Abs(far.X + 0.5 - x) * a.World.Players.CellM > reach);
        var done = Use(a, "capa", far);
        Assert.True(done.Applied, done.Reason);
        a.Fast(20_000);
        Assert.Null(PowerMobility.AirOf(a.World, a.Hero));
        var (toX, toY) = PlayerCombat.Where(a.World, a.Hero);
        Assert.InRange(Math.Sqrt((toX - x) * (toX - x) + (toY - y) * (toY - y)) * a.World.Players.CellM, a.World.Players.CellM, reach);
        Assert.True((toX - x) * (far.X + 0.5 - x) + (toY - y) * (far.Y + 0.5 - y) > 0);
    }

    /// <summary>Sobe pela parede, com outro poder, até ficar de pé no telhado; devolve a célula do chão de onde subiu.</summary>
    internal static CellCoord OnARoof(PowerArena a)
    {
        var (building, before, _, height) = PowerMobilityTests.Crossing(a, margin: 4);
        var beside = Enumerable.Range(3, 2).Select(d => new CellCoord(before.X + d, before.Y)).First(c => PlayerGround.BuildingIdAt(a.World, new CellCoord(c.X + 1, c.Y)) == building.Id.Value);
        Place(a.World, a.Hero, beside);
        var climb = PowerMobility.PlanClimb(a.World, a.Hero, "subida", new(2, 0), new CellCoord(beside.X + 1, beside.Y), null);
        Assert.True(climb.IsSuccess, climb.Error);
        PowerMobility.Begin(a.World, a.Ctx, a.Hero, climb.Value);
        a.Fast((int)Math.Ceiling(height / 2 * 1000 / Fine) * Fine + 2 * Fine);
        Assert.True(PowerMobility.OnRoof(a.World, a.Hero));
        return beside;
    }

    private static PowerArena Night(string powers, string power, bool dark)
    {
        var a = Of(5, powers, power, apart: 3, climate: Domain.Climate.ClimateRules.Default with { Weather = Domain.Climate.WeatherRules.Default });
        a.World.UseWeather(new WeatherLedger { Day = 0, DaylightMinutes = dark ? 0 : 24 * 60 });
        Assert.Equal(dark, HomeTending.IsDark(a.World));
        return a;
    }

    [Fact]
    public void In_the_dark_he_vanishes_until_he_strikes_and_in_the_light_he_cannot()
    {
        string powers = Power("sombra", "\"stealth.shadow:30\"");
        var day = Night(powers, "sombra", dark: false);
        Assert.False(PowerCommands.Use(day.World, day.Ctx, day.Hero, "sombra", null, null) is { IsSuccess: true, Value.Applied: true });

        var a = Night(powers, "sombra", dark: true);
        Assert.True(PowerWitness.InView(a.World, a.Other, a.Hero));
        Assert.True(Use(a, "sombra").Applied);
        Assert.False(PowerWitness.InView(a.World, a.Other, a.Hero));
        PowerCombat.NoteAttack(a.World, a.Hero, a.Other, a.World.CurrentDate.TotalMilliseconds);
        Assert.True(PowerWitness.InView(a.World, a.Other, a.Hero));

        Assert.True(Use(a, "sombra").Applied);
        SpellActs.Light(a.World, a.Hero, 60_000); // quem leva luz não some
        Assert.True(PowerWitness.InView(a.World, a.Other, a.Hero));
    }

    [Fact]
    public void From_roof_to_roof_he_only_goes_down()
    {
        var a = Of(3, Power("capa", "\"movement.glide:3:10\", \"movement.climb:2\""), "capa");
        OnARoof(a);
        double high = PowerMobility.HeightM(a.World, a.Hero);
        int level = 0, lower = 0;
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        for (int dx = -12; dx <= 12; dx++)
            for (int dy = -12; dy <= 12; dy++)
            {
                var plan = PowerMobility.PlanGlide(a.World, a.Hero, "capa", new(3, 10), new CellCoord(at.X + dx, at.Y + dy));
                if (!plan.IsSuccess) { level++; continue; }
                lower++;
                Assert.True(plan.Value!.Air.ToCm <= plan.Value.Air.FromCm - 300, $"{dx},{dy}");
            }
        Assert.True(high >= 3 && level > 0 && lower > 0, $"{high} {level} {lower}");
    }

    [Fact]
    public void The_smoke_stays_where_it_fell_and_does_not_shorten_the_shadow()
    {
        var a = Night(Power("sombra", "\"stealth.shadow:30\", \"stealth.smoke:3:2\""), "sombra", dark: true);
        Assert.True(Use(a, "sombra").Applied);
        a.Fast(2500); // a fumaça acabou, a sombra não
        Assert.False(PowerWitness.InView(a.World, a.Other, a.Hero));

        var b = Night(Power("fumaca", "\"stealth.smoke:3:5\""), "fumaca", dark: false);
        var start = PlayerGround.PoseOf(b.World, b.Hero);
        Assert.True(Use(b, "fumaca").Applied);
        Assert.False(PowerWitness.InView(b.World, b.Other, b.Hero));
        Place(b.World, b.Hero, new CellCoord(start.X, start.Y + 4)); // saiu da nuvem
        Assert.True(PowerWitness.InView(b.World, b.Other, b.Hero));
        Place(b.World, b.Hero, start); // voltou para dentro
        Assert.False(PowerWitness.InView(b.World, b.Other, b.Hero));
    }

    [Fact]
    public void Under_the_lamp_of_a_door_there_is_no_shadow()
    {
        var a = Night(Power("sombra", "\"stealth.shadow:30\""), "sombra", dark: true);
        var door = a.World.Buildings.Where(b => b.UnderWork is null).Select(PlayerGround.DoorOf).First(d => d is not null)!.Value.Doorstep;
        Place(a.World, a.Hero, door);
        Assert.False(PowerCommands.Use(a.World, a.Ctx, a.Hero, "sombra", null, null) is { IsSuccess: true, Value.Applied: true });
    }

    [Fact]
    public void Who_strikes_from_inside_the_smoke_is_seen_for_a_moment()
    {
        var a = Night(Power("fumaca", "\"stealth.smoke:6:8\""), "fumaca", dark: false);
        Assert.True(Use(a, "fumaca").Applied);
        PowerCombat.NoteAttack(a.World, a.Hero, a.Other, a.World.CurrentDate.TotalMilliseconds);
        Assert.True(PowerWitness.InView(a.World, a.Other, a.Hero));
        a.Fast(3200);
        Assert.False(PowerWitness.InView(a.World, a.Other, a.Hero));
    }

    [Fact]
    public void The_smoke_covers_everyone_in_it_and_clears()
    {
        var a = Night(Power("fumaca", "\"stealth.smoke:6:2\""), "fumaca", dark: false);
        Assert.True(Use(a, "fumaca").Applied);
        Assert.False(PowerWitness.InView(a.World, a.Other, a.Hero));
        Assert.False(PowerWitness.InView(a.World, a.Hero, a.Other));
        a.Fast(2500);
        Assert.True(PowerWitness.InView(a.World, a.Other, a.Hero));
    }

    /// <summary>A fumaça some quem a solta: o efeito abre no corpo dele, mesmo com a mira longe, e dura o que o poder diz, não o gesto.</summary>
    [Fact]
    public void The_smoke_opens_on_who_drops_it_wherever_the_aim_points()
    {
        var a = Night(Power("fumaca", "\"stealth.smoke:6:10\"", extra: "\"Cast\": { \"WindupMs\": 0, \"DurationMs\": 300, \"CooldownMs\": 1000, \"EffectId\": \"fumaca-abre\" }"), "fumaca", dark: false);
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "fumaca", null, new CellCoord(at.X + 3, at.Y)).Value!.Applied);
        var cast = Assert.Single(a.World.CarrierOf(a.Hero.Id)!.Runtime!.Casts!);
        Assert.Null(cast.TargetX);
        Assert.Null(cast.TargetY);
        a.Fast(8000);
        Assert.False(PowerWitness.InView(a.World, a.Other, a.Hero));
    }
}
