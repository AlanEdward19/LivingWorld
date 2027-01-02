using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1361: o feixe segue a inclinação da mira: para o céu passa por cima de quem está no chão, em nível acerta, e a parede segura.</summary>
public class PowerBeamPitch1361Tests
{
    private static readonly string Ray = Power("raio", "\"combat.beam:luz:40:20\"", extra: "\"Cast\": { \"EffectId\": \"risco\", \"WindupMs\": 250, \"DurationMs\": 300 }");

    private static PowerArena Fired(double? pitch)
    {
        var a = Of(3, Ray, "raio", apart: 2);
        a.Fast(0);
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        var used = a.Service.UsePower(a.World, "alan", "raio", null, at.X + 6, at.Y, pitch: pitch);
        Assert.True(used.IsSuccess, used.Error);
        Assert.True(used.Value!.Applied, used.Value.Reason);
        a.Fast(600); // o preparo passa pelo evento marcado
        return a;
    }

    [Fact]
    public void A_level_beam_hits_who_stands_in_the_line() => Assert.True(Fired(0).Other.Health < 100);

    [Theory]
    [InlineData(35)]
    [InlineData(89)]
    public void A_beam_at_the_sky_hits_nobody_on_the_ground(double pitch) => Assert.Equal(100, Fired(pitch).Other.Health);

    [Fact]
    public void The_shown_hit_climbs_with_the_aim_and_a_wall_still_holds_it()
    {
        var a = Of(3, Ray, "raio");
        var (_, before, after, _) = PowerMobilityTests.Crossing(a);
        Place(a.World, a.Hero, before);
        Place(a.World, a.Other, after);
        a.Fast(0);
        Assert.True(a.Service.UsePower(a.World, "alan", "raio", null, after.X, after.Y, pitch: 3).Value!.Applied);
        var strike = Assert.Single(a.State.Runtime!.Casts!).Strike!;
        Assert.InRange(strike.X, before.X * 1000L + 1000, before.X * 1000L + 2000); // a parede começa duas células adiante
        Assert.True(strike.H > 1200, $"altura {strike.H}"); // subindo do peito
        a.Fast(600);
        Assert.Equal(100, a.Other.Health);
    }
}
