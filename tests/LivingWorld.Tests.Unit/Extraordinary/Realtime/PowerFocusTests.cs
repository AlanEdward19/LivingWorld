using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1369: a ponta do voo, que passa do som, e a câmera lenta que o jogador liga quando quer.</summary>
public class PowerFocusTests
{
    private const string Reserve = "\"Energy\": { \"Max\": 100, \"Start\": 1 }";
    private static readonly string Slow = Power("calma", "\"time.focus:12:10\"", mode: "Passive", extra: Reserve);

    private static PowerArena Scene(string power, string id) => Of(3, power, id,
        rules: r => r with { Impact = new BodyImpactRules(), Fast = new FastBodyRules() });

    [Theory]
    [InlineData("movement.ascend:200:60:0.1:400", 400)]
    [InlineData("movement.ascend:200:60:0.1", 90)]
    public void In_the_air_asking_for_everything_reaches_the_top_of_the_flight(string ascend, double top)
    {
        var a = Scene(Power("asas", $"\"movement.flight:4\", \"{ascend}\", \"movement.sprint:90\"", extra: Reserve), "asas");
        Assert.Equal(90, PowerMobility.SprintOf(a.World, a.Hero)!.Value.Mps); // no chão, a corrida de sempre
        Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, 120).Value!.Applied);
        a.Fast(1000);
        Assert.Equal(top, PowerMobility.SprintOf(a.World, a.Hero)!.Value.Mps);
    }

    [Fact]
    public void Slow_motion_holds_the_world_while_it_is_on_and_costs_energy()
    {
        var a = Scene(Slow, "calma");
        Assert.Equal(100, HighSpeed.ScalePercent(a.World));
        Assert.True(a.Service.Focus(a.World, "alan", true).IsSuccess);
        Assert.Equal(12, HighSpeed.ScalePercent(a.World));
        Assert.True(a.Service.Powers(a.World, "alan")!.Focus);
        double had = a.Energy;
        a.Fast(2000);
        Assert.Equal(had - 20, a.Energy, 0);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World))));
        Assert.True(a.Service.Focus(a.World, "alan", false).IsSuccess);
        Assert.Equal(100, HighSpeed.ScalePercent(a.World));
        Assert.False(a.Service.Powers(a.World, "alan")!.Focus);

        Assert.True(a.Service.Focus(a.World, "alan", true).IsSuccess);
        a.Fast(12_000);
        Assert.Equal(100, HighSpeed.ScalePercent(a.World)); // acabou a energia, acabou a câmera lenta
    }

    [Fact]
    public void Only_who_has_the_power_and_plays_alone_slows_the_world()
    {
        var without = Scene(Power("forte"), "forte");
        Assert.StartsWith(PlayerCommands.NotFound, without.Service.Focus(without.World, "alan", true).Error);
        Assert.Null(without.Service.Powers(without.World, "alan")!.Focus);

        var a = Scene(Slow, "calma");
        Assert.True(a.Service.Focus(a.World, "alan", true).IsSuccess);
        Assert.True(a.Service.Incarnate(a.World, a.Other.Id, "bia", PossessionMode.Full).IsSuccess);
        Assert.Equal(100, HighSpeed.ScalePercent(a.World));
        Assert.True(a.Service.Focus(a.World, "alan", false).IsSuccess);
        Assert.StartsWith(PlayerCommands.Conflict, a.Service.Focus(a.World, "alan", true).Error);
    }

    [Theory]
    [InlineData("time.focus:0")]
    [InlineData("time.focus:100")]
    [InlineData("time.focus:x")]
    [InlineData("movement.ascend:30:10:1:2:3")]
    public void A_wrong_token_is_refused_when_the_scenario_loads(string token) =>
        Assert.Contains(token, LoadError(Power("torto", $"\"{token}\"", mode: "Passive")));
}
