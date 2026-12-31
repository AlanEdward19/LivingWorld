using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Hearth;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1338: o frio de quem corre por poder é o que o corpo sente no resto do jogo: a casa sem lenha enrijece (#189), a aquecida não, e a roupa de inverno conta dentro e
/// fora.</summary>
public sealed class RunnerColdTests
{
    private static readonly FastBodyRules Stiff = new() { StiffBelowC = 60, StiffSpanC = 100 }; // qualquer sensação daqui conta: o teste não depende do dia

    /// <summary>Um dia depois (o tempo e a casa já passaram), de volta à rua.</summary>
    private static PowerArena Arena()
    {
        var a = Of(3, Power("corredor", "\"movement.sprint:24\"", mode: "Passive"), "corredor", player: false, rules: r => r with { Impact = new(), Fast = Stiff });
        var street = a.Hero.CurrentLocation;
        a.Clock.Run(a.World, 24);
        a.Hero.ExitBuilding();
        a.Hero.SetBodyTask(null);
        a.Hero.MoveTo(street, a.World.CurrentDate.TotalHours);
        a.Hero.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
        return a;
    }

    private static double Mps(PowerArena a) => PowerMobility.SprintOf(a.World, a.Hero)!.Value.Mps;

    private static void Dress(PowerArena a, int condition) => a.World.Hearth!.Dress(new WinterGarment { Npc = a.Hero.Id.Value, Condition = condition });

    /// <summary>Dentro de casa, que hoje tem este frio (centésimos de grau abaixo do conforto).</summary>
    private static HouseHearth GoHome(PowerArena a, Npc host, int chill)
    {
        var home = a.World.FindHousehold(host.Household!.Value)!;
        a.Hero.ExitBuilding();
        Kidnapping.Put(a.Hero, PlayerGround.DoorOf(a.World.FindBuilding(home.Dwelling!.Value)!)!.Value.Door, a.World.CurrentDate.TotalHours);
        Assert.Equal(home.Dwelling.Value.Value, PlayerGround.InsideBuilding(a.World, a.Hero));
        var house = a.World.Hearth!.House(home.Id.Value)!;
        house.ChillCenti = chill;
        return house;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // na casa dos outros, é o frio de lá
    public void The_house_without_firewood_stiffens_and_the_heated_one_does_not(bool own)
    {
        var a = Arena();
        a.World.Hearth!.RemoveGarments(_ => true);
        var house = GoHome(a, own ? a.Hero : a.Other, chill: 0);
        double whole = Mps(a);
        Assert.Equal(PowerMobility.WholeSprint(a.World, a.Hero)!.Value, whole, 6);
        Assert.NotEqual("cold", HighSpeed.HoldOf(a.World, a.Hero)?.Why);

        house.ChillCenti = 1_000;
        double cold = Mps(a), run = a.World.Players.RunMaxMps, feels = a.World.HearthRules!.ComfortC - 10;
        Assert.Equal(run + (whole - run) * (1 - (60 - feels) / 100), cold, 6);
        Assert.Equal("cold", HighSpeed.HoldOf(a.World, a.Hero)!.Value.Why);
        house.ChillCenti = 2_000;
        Assert.True(Mps(a) < cold, "mais frio, mais duro");

        double bare = Mps(a);
        Dress(a, 10_000);
        Assert.Equal((whole - run) * a.World.HearthRules.GarmentWarmthC * a.World.HearthRules.GarmentIndoorShare / 100, Mps(a) - bare, 6);
    }

    [Fact]
    public void Outside_the_winter_garment_holds_the_cold_as_much_as_it_is_worth_today()
    {
        var a = Arena();
        a.World.Hearth!.RemoveGarments(_ => true);
        Assert.Null(PlayerGround.InsideBuilding(a.World, a.Hero));
        double bare = Mps(a), whole = PowerMobility.WholeSprint(a.World, a.Hero)!.Value, warmth = a.World.HearthRules!.GarmentWarmthC;
        Assert.True(bare < whole);
        Dress(a, 5_000);
        double worn = Mps(a);
        Dress(a, 10_000);
        double full = Mps(a);
        Assert.Equal((whole - a.World.Players.RunMaxMps) * warmth / 100, full - bare, 6);
        Assert.Equal((full - bare) / 2, worn - bare, 6);
    }
}
