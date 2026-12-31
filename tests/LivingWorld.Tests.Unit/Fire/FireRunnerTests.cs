using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#1338: quem corre por poder também corre assim do fogo e para ele (como à visita e à loja, #1397), paga por isso e para ao chegar; os outros vão no
/// passo de sempre, na mesma conta.</summary>
public sealed class FireRunnerTests
{
    private static readonly FastBodyRules Legs = new() { RampS = 0.5, WeakHunger = 40, FaintHunger = 4, HungerShare = 0.1 };

    /// <summary>Dentro da própria casa, que pega fogo, e uma célula da rua a umas dezenas de metros da porta.</summary>
    private static (PowerArena A, ActiveFire Fire, CellCoord At, CellCoord To, IReadOnlyList<CellCoord> Way) Scene(bool runner, FastBodyRules? legs = null)
    {
        var a = Of(3, Power("corredor", runner ? "\"movement.sprint:24\"" : "\"attribute.strength:1\"", mode: "Passive"), "corredor", player: false, rules: r => r with { Impact = new(), Fast = legs ?? Legs });
        a.World.UseFire(FireWorlds.Quiet);
        var house = a.World.FindBuilding(a.World.FindHousehold(a.Hero.Household!.Value)!.Dwelling!.Value)!;
        var door = PlayerGround.DoorOf(house)!.Value;
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Hero.SetBuiltinNeedAtMs("hunger", 95, now);
        a.Hero.SetBuiltinNeedAtMs("sleep", 95, now);
        a.Hero.SetBodyTask(null);
        a.Hero.SetArms(null); // tinha a filha no colo
        a.Hero.ExitBuilding();
        Kidnapping.Put(a.Hero, door.Door, a.World.CurrentDate.TotalHours);
        a.Hero.SetCurrentActionAtMs(ActionType.Idle, now);
        var fire = Fires.IgniteBuilding(a.World, a.Ctx, "cozinha", house, 100)!;
        var to = Around(door.Doorstep, 20).First(c => a.World.Map.TryGetCell(c, out _) && PlayerGround.BuildingIdAt(a.World, c) is null
            && FireExit.Path(a.World, a.Hero, door.Door, c) is { Count: >= 20 } path && !path.Any(cell => PowerMobility.Wet(a.World, cell)));
        return (a, fire, door.Door, to, FireExit.Path(a.World, a.Hero, door.Door, to));
    }

    private static IEnumerable<CellCoord> Around(CellCoord at, int far)
    {
        for (int d = -far; d <= far; d += 4)
        {
            yield return new CellCoord(at.X + d, at.Y + far);
            yield return new CellCoord(at.X + d, at.Y - far);
            yield return new CellCoord(at.X + far, at.Y + d);
            yield return new CellCoord(at.X - far, at.Y + d);
        }
    }

    private static long OnFootMs(PowerArena a, IReadOnlyList<CellCoord> way, double mps) => (long)(Escape.Steps(a.World, way) * WorldScale.CellMeters / mps * 1000);

    private static long Run(PowerArena a, ActiveFire fire, CellCoord at, CellCoord to, string use = FireCrew.Flee)
    {
        long now = a.Ctx.CurrentMs;
        return FireCrew.Send(a.World, a.Ctx, a.World.FireRules!, fire, a.Hero, use, at, to, now, 0) - now - 1;
    }

    [Theory]
    [InlineData(FireCrew.Flee)]
    [InlineData(FireCrew.Fight)]
    public void The_runner_leaves_the_fire_at_the_speed_of_the_power_pays_for_it_and_stops_on_arrival(string use)
    {
        var (a, fire, at, to, way) = Scene(runner: true);
        double hunger = a.Hero.HungerNeed.ValueAtMs(a.Ctx.CurrentMs);
        long takes = Run(a, fire, at, to, use);
        Assert.True(takes * 3 < OnFootMs(a, way, a.World.FireRules!.RunMps), $"{takes} ms para {way.Count} células");
        Assert.True(HighSpeed.MpsOf(a.World, a.Hero) > a.World.Players.RunMaxMps);
        Assert.True(a.Hero.HungerNeed.ValueAtMs(a.Ctx.CurrentMs) < hunger, "a corrida não custou nada");

        FireCrew.Land(a.World, a.Ctx, a.Hero.Id.Value, fire.Id, a.Ctx.CurrentMs + takes);
        Assert.Equal(to, a.Hero.CurrentLocation);
        Assert.True(Fires.Holds(a.Hero));
        Assert.Equal(0, HighSpeed.MpsOf(a.World, a.Hero)); // parado lá fora, não está mais correndo
    }

    [Fact]
    public void Everyone_else_and_the_runner_who_cannot_run_go_at_the_usual_pace()
    {
        var plain = Scene(runner: false);
        Assert.Equal(OnFootMs(plain.A, plain.Way, plain.A.World.FireRules!.RunMps), Run(plain.A, plain.Fire, plain.At, plain.To));
        Assert.Null(plain.A.Hero.BodyTask!.Cmps);

        var hungry = Scene(runner: true);
        hungry.A.Hero.SetBuiltinNeedAtMs("hunger", 1, hungry.A.Ctx.CurrentMs);
        Assert.Equal(OnFootMs(hungry.A, hungry.Way, hungry.A.World.FireRules!.RunMps), Run(hungry.A, hungry.Fire, hungry.At, hungry.To));

        var loaded = Scene(runner: true);
        loaded.A.Hero.SetArms(new ArmsLoad([loaded.A.Other.Id.Value], 60_000));
        Assert.Equal(OnFootMs(loaded.A, loaded.Way, loaded.A.World.FireRules!.CarryMps), Run(loaded.A, loaded.Fire, loaded.At, loaded.To));
    }

    [Fact]
    public void Who_goes_to_set_a_fire_runs_too_and_gets_there()
    {
        var (a, fire, at, to, way) = Scene(runner: true);
        FireCrew.Sneak(a.World, a.Ctx, a.World.FireRules!, a.Hero, fire.Target, to, "torch|teste");
        Assert.True((a.Hero.TravelLegEndMs - a.Ctx.CurrentMs) * 3 < OnFootMs(a, way, a.World.FireRules!.RunMps));
        Assert.True(HighSpeed.MpsOf(a.World, a.Hero) > a.World.Players.RunMaxMps);
        Assert.True(FireCrew.Arrived(a.World, a.Ctx, a.Hero, fire.Target));
        Assert.Equal(to, a.Hero.CurrentLocation);
        Assert.Null(a.Hero.BodyTask);
    }
}
