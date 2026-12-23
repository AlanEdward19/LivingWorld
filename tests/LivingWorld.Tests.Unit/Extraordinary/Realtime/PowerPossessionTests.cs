using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Extraordinary.Systems;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073 e #708: o poder é do corpo. Quem possui usa os do corpo que conduz, com a energia dele, e não leva os do corpo de antes.</summary>
public sealed class PowerPossessionTests
{
    private static string Two => Power("brasa", costs: "\"energy.spend:10\"", extra: "\"Energy\": { \"Max\": 50, \"Start\": 1 }") + ","
        + Power("gelo", costs: "\"energy.spend:5\"", extra: "\"Energy\": { \"Max\": 80, \"Start\": 1 }");

    private static string[] Held(PowerArena a) => a.Service.Powers(a.World, "alan")!.Powers.Select(p => p.Id).ToArray();

    [Theory]
    [InlineData(PossessionMode.Common)]
    [InlineData(PossessionMode.Full)]
    public void Whoever_possesses_uses_the_powers_of_the_body_and_brings_none_from_the_one_before(PossessionMode mode)
    {
        var a = Of(3, Two, "brasa", player: false);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, "gelo").IsSuccess);
        Assert.True(a.Service.Incarnate(a.World, a.Hero.Id, "alan", mode).IsSuccess);
        Assert.Equal(["brasa"], Held(a));
        Assert.True(a.Service.UsePower(a.World, "alan", "brasa", null, null, null).IsSuccess);
        Assert.Equal(40, a.Energy, 3);

        Assert.True(a.Service.Switch(a.World, a.Other.Id, "alan").IsSuccess);
        Assert.Equal(["gelo"], Held(a)); // o do corpo possuído fica, o do corpo de antes não vem
        Assert.False(a.Service.UsePower(a.World, "alan", "brasa", null, null, null).IsSuccess);
        Assert.True(a.Service.UsePower(a.World, "alan", "gelo", null, null, null).IsSuccess);
        Assert.Equal(["gelo"], a.World.CarrierOf(a.Other.Id)!.PowerIds);
        Assert.Equal(75, LivingWorld.Simulation.Extraordinary.Realtime.PowerEnergy.NowMilli(a.World, a.World.CarrierOf(a.Other.Id)!) / 1000.0, 3);
        Assert.Equal(["brasa"], a.State.PowerIds); // e quem ficou para trás segue com o seu, e com a energia que tinha
        Assert.Equal(40, a.Energy, 3);
    }

    [Fact]
    public void A_body_without_powers_gives_none_to_whoever_possesses_it()
    {
        var a = Of(3, Two, "brasa");
        Assert.True(a.Service.Switch(a.World, a.Other.Id, "alan").IsSuccess);
        Assert.Empty(Held(a));
        Assert.Null(a.World.CarrierOf(a.Other.Id));
        Assert.False(a.Service.UsePower(a.World, "alan", "brasa", null, null, null).IsSuccess);
    }
}
