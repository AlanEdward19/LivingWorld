using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073 e #63: o personagem próprio que sai do jogo no meio de um poder volta como saiu (o tempo de fora não passou para o corpo) e
/// nada fica preso: o salto pousa, a forma acaba no prazo dela, ninguém se carrega fora do mundo. Vale saindo e vale reabrindo o mundo gravado.</summary>
public class PowerAbsenceTests
{
    private const string Reserve = "\"Energy\": { \"Max\": 1000, \"Start\": 0.5, \"Regen\": [\"base:3600\"], \"ChargePerSecond\": 20, \"MasteryPerChargeSecond\": 1 }";

    private static readonly string All = string.Join(", ",
        Power("mola", "\"movement.leap:60:30\"", extra: "\"Cast\": { \"CooldownMs\": 9000 }"),
        Power("fio", "\"movement.tether:40:3:2\""),
        Power("asas", "\"movement.ascend:30:10:5\"", extra: Reserve + ", \"Forms\": [ { \"Id\": \"breve\", \"DurationMs\": 4000 } ]"));

    private static string Ring(string power) => "\"Origins\": { \"Artifacts\": [{ \"Id\": \"aro\", \"Parts\": [{ \"Shape\": \"Cylinder\", \"LengthMm\": 8, "
        + $"\"WidthMm\": 25, \"HeightMm\": 25, \"WallMm\": 3, \"Material\": 1 }}], \"Powers\": [\"{power}\"], \"LifeHours\": 5000 }}] }}";

    /// <summary>O personagem próprio com todos os poderes, já no jogo.</summary>
    private static PowerArena Own()
    {
        var a = Of(3, All, "mola", player: false);
        foreach (string power in new[] { "fio", "asas" })
            Assert.True(LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, power).IsSuccess);
        a.Hero.MarkPlayerCharacter("alan");
        Assert.True(a.Service.Incarnate(a.World, a.Hero.Id, "alan").IsSuccess);
        a.Fast(0);
        return a;
    }

    /// <summary>Sai do jogo (ou o mundo é gravado e reaberto, e a abertura solta o corpo), o mundo anda uma hora e a pessoa volta.</summary>
    private static PowerArena AwayAnHour(PowerArena a, bool reopen, Action<WorldState>? meanwhile = null)
    {
        if (reopen)
        {
            var world = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
            a = new PowerArena
            {
                World = world,
                Clock = a.Clock,
                Sink = a.Sink,
                Service = a.Service,
                Ctx = new TickContext(world, world.Rng, world.Scheduler, a.Sink),
                Hero = world.FindNpc(a.Hero.Id)!,
                Other = world.FindNpc(a.Other.Id)!,
            };
        }
        Assert.True((reopen ? a.Service.ReleaseDead(a.World, "alan") : a.Service.Logout(a.World, "alan")).IsSuccess);
        Assert.True(a.Hero.IsAway);
        a.Clock.Run(a.World, 60, 60_000);
        meanwhile?.Invoke(a.World);
        Assert.True(a.Service.Incarnate(a.World, a.Hero.Id, "alan").IsSuccess);
        a.Fast(0);
        return a;
    }

    private static void CanMove(PowerArena a)
    {
        Assert.Null(a.State.Runtime!.Air);
        Assert.Equal(0, PowerMobility.ObstacleM(a.World, a.Hero.CurrentLocation));
        Assert.True(a.Service.Walk(a.World, "alan", 1000, 0).IsSuccess);
        Assert.True(a.Service.Walk(a.World, "alan", 0, 0).IsSuccess);
        Assert.DoesNotContain("no ar", a.Service.Move(a.World, "alan", 1, 0).Error ?? "");
    }

    [Theory]
    [InlineData("mola", false)]
    [InlineData("mola", true)]
    [InlineData("fio", false)]
    [InlineData("fio", true)]
    public void Who_leaves_in_the_middle_of_a_leap_or_a_swing_lands_after_coming_back(string power, bool reopen)
    {
        var a = Own();
        var (_, before, after, _) = PowerMobilityTests.Crossing(a, margin: 4);
        Place(a.World, a.Hero, power == "mola" ? before : new CellCoord(before.X + 2, before.Y));
        var target = power == "mola" ? after : new CellCoord(before.X - 1, before.Y);
        Assert.True(a.Service.UsePower(a.World, "alan", power, null, target.X, target.Y).Value!.Applied);
        a.Fast(1000);
        double height = PowerMobility.HeightM(a.World, a.Hero);
        long left = a.State.Runtime!.Air!.EndMs - a.World.CurrentDate.TotalMilliseconds;
        Assert.True(height > 0 && left > 0);

        a = AwayAnHour(a, reopen);
        Assert.Equal(height, PowerMobility.HeightM(a.World, a.Hero), 6);
        Assert.Equal(left, a.State.Runtime!.Air!.EndMs - a.World.CurrentDate.TotalMilliseconds);
        if (power == "mola") Assert.InRange(PowerCasts.ReadyInMs(a.World, a.State, "power:mola"), 7900, 8000); // a recarga também esperou
        a.Fast((int)left + 200);
        Assert.Equal(target, a.Hero.CurrentLocation);
        CanMove(a);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_leaves_flying_comes_back_at_the_same_height_with_the_same_energy_and_lands_by_will(bool reopen)
    {
        var a = Own();
        Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, 12).IsSuccess);
        a.Fast(3000);
        double energy = a.Energy;
        a = AwayAnHour(a, reopen);
        Assert.Equal(12, PowerMobility.HeightM(a.World, a.Hero), 6);
        Assert.Equal(energy, a.Energy, 2);
        a.Fast(1000);
        Assert.Equal(energy - 4, a.Energy, 1); // gasta cinco, rende um: volta a contar
        Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, 0).IsSuccess);
        a.Fast(2000);
        CanMove(a);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_form_with_a_term_ends_after_what_was_left_of_it(bool reopen)
    {
        var a = Own();
        Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, 0.5).IsSuccess);
        Assert.True(PowerCommands.Form(a.World, a.Ctx, a.Hero, "breve").IsSuccess);
        a.Fast(1000);
        a = AwayAnHour(a, reopen);
        a.Fast(2900);
        Assert.Equal("breve", a.State.Runtime!.FormId);
        a.Fast(200);
        Assert.Null(a.State.Runtime!.FormId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nobody_charges_or_trains_out_of_the_world(bool reopen)
    {
        var a = Own();
        PowerEnergy.Add(a.World, a.Ctx, a.Hero, -400);
        Assert.True(PowerCommands.Charge(a.World, a.Ctx, a.Hero, on: true).IsSuccess);
        a.Fast(2000);
        double energy = a.Energy;
        int mastery = PowerEnergy.Settled(a.World, a.State).MasteryMilli;
        Assert.InRange(energy, 141, 143); // 100, mais 2 s a 21 por segundo

        a = AwayAnHour(a, reopen);
        Assert.Equal(energy, a.Energy, 2);
        Assert.Equal((mastery, (long?)null), (a.State.Runtime!.MasteryMilli, a.State.Runtime.ChargeFromMs));
        a.Fast(2000);
        Assert.Equal(energy + 2, a.Energy, 1);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Who_has_the_power_by_an_object_keeps_the_object_the_power_and_the_progress(bool alone, bool reopen)
    {
        var a = Of(3, All, "mola", player: false, block: Ring("asas"));
        var aro = Assert.Single(a.World.PowerOrigins!.Artifacts);
        a = new PowerArena { World = a.World, Clock = a.Clock, Sink = a.Sink, Service = a.Service, Ctx = a.Ctx, Hero = a.World.FindNpc(new NpcId(aro.BearerId))!, Other = a.Other };
        LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.RevokeAuthored(a.World, a.Ctx, a.Hero.Id, "mola"); // só o poder do objeto
        Assert.Equal(["asas"], a.State.PowerIds);
        var home = a.World.FindHousehold(a.Hero.Household!.Value)!;
        if (alone)
            foreach (var member in home.Members.Where(m => m != a.Hero.Id).ToList())
                LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(a.World, a.Ctx, a.World.FindNpc(member)!, LivingWorld.Domain.History.WorldEventKind.Death, "teste");
        else Assert.Contains(home.Members, m => m != a.Hero.Id && a.World.FindNpc(m)!.AgeYears(a.World.CurrentDate) >= 18); // haveria a quem passar
        a.Hero.MarkPlayerCharacter("alan");
        Assert.True(a.Service.Incarnate(a.World, a.Hero.Id, "alan").IsSuccess);
        a.Fast(0);
        PowerEnergy.Add(a.World, a.Ctx, a.Hero, -400);
        Assert.True(PowerCommands.Charge(a.World, a.Ctx, a.Hero, on: true).IsSuccess);
        a.Fast(3000);
        double energy = a.Energy;
        int mastery = PowerEnergy.Settled(a.World, a.State).MasteryMilli;
        long life = a.World.Invention!.Items.Single(i => i.Id == aro.ItemId).ExpiresTick - a.World.CurrentDate.TotalHours;
        Assert.True(mastery > 0);

        a = AwayAnHour(a, reopen, world => a.Clock.Run(world, 5));
        Assert.Equal(["asas"], a.State.PowerIds);
        Assert.Equal((mastery, a.Hero.Id.Value), (a.State.Runtime!.MasteryMilli, Assert.Single(a.World.PowerOrigins!.Artifacts).BearerId));
        Assert.Equal(energy, a.Energy, 2);
        Assert.DoesNotContain(a.World.Invention!.Leavings ?? [], l => l.ItemId == aro.ItemId);
        Assert.Equal(life, a.World.Invention.Items.Single(i => i.Id == aro.ItemId).ExpiresTick - a.World.CurrentDate.TotalHours);
        a.Clock.Run(a.World, 1); // de volta, o objeto segue com ele
        Assert.Equal((a.Hero.Id.Value, true), (Assert.Single(a.World.PowerOrigins!.Artifacts).BearerId, a.State.PowerIds.Contains("asas")));
    }

    [Fact]
    public void The_object_of_who_is_given_up_for_dead_goes_to_the_family_and_a_later_absence_is_a_new_one()
    {
        PowerArtifactState Aro(PowerArena a) => Assert.Single(a.World.PowerOrigins!.Artifacts);
        var a = Of(3, All, "fio", player: false, block: Ring("mola"));
        var own = a.World.FindNpc(new NpcId(Aro(a).BearerId))!;
        own.MarkPlayerCharacter("alan");
        own.LeaveWorld(a.World.CurrentDate.TotalMilliseconds, a.World.CurrentDate.TotalHours);
        PowerArtifacts.Hourly(a.World, a.Ctx, a.World.Extraordinary.Origins!);
        Assert.Equal(own.Id.Value, Aro(a).BearerId);
        own.MarkPresumedDead(a.World.CurrentDate.TotalHours);
        PowerArtifacts.Hourly(a.World, a.Ctx, a.World.Extraordinary.Origins!);
        Assert.NotEqual(own.Id.Value, Aro(a).BearerId);

        a.World.SetPowerOrigins(a.World.PowerOrigins! with { Artifacts = [Aro(a) with { BearerId = own.Id.Value }] }); // voltou, achou o objeto e saiu de novo
        own.ReturnToWorld(a.World.CurrentDate.TotalMilliseconds);
        own.LeaveWorld(a.World.CurrentDate.TotalMilliseconds, a.World.CurrentDate.TotalHours + 10);
        PowerArtifacts.Hourly(a.World, a.Ctx, a.World.Extraordinary.Origins!);
        Assert.Equal(own.Id.Value, Aro(a).BearerId);
    }

    [Theory]
    [InlineData("asas")]
    [InlineData("mola")]
    public void What_was_built_in_the_way_meanwhile_does_not_trap_who_comes_back(string power)
    {
        var a = Own();
        var start = a.Hero.CurrentLocation;
        var target = new CellCoord(start.X + 3, start.Y);
        var used = power == "asas" ? a.Service.UsePower(a.World, "alan", power, null, null, null, 2) : a.Service.UsePower(a.World, "alan", power, null, target.X, target.Y);
        Assert.True(used.Value!.Applied);
        a.Fast(1000);
        var blocked = power == "asas" ? start : target;
        a = AwayAnHour(a, reopen: false, world => world.AddExtraordinaryConstruct(Wall(world, blocked)));
        a.Fast(8000);
        Assert.NotEqual(blocked, a.Hero.CurrentLocation);
        CanMove(a);
    }

    private static ExtraordinaryConstruct Wall(WorldState world, CellCoord at) =>
        new(1, new NpcId(1), "muro", 1, at, [at], 100, 100, world.CurrentDate.TotalHours, long.MaxValue, "pedra");

    [Fact]
    public void The_dose_of_who_is_away_waits_too()
    {
        string sick = "\"Origins\": { \"Emitters\": [ { \"Id\": \"pedra\", \"Type\": \"brasa\", \"Source\": \"place:0:0\", \"RadiusM\": 1, \"DosePerHour\": 1 } ], "
            + "\"Exposures\": [ { \"Type\": \"brasa\", \"Threshold\": 1000, \"DecayPerDay\": 24, \"Powers\": [\"mola\"] } ] }";
        var a = Of(3, Power("mola"), "mola", player: false, block: sick);
        a.Hero.MarkPlayerCharacter("alan");
        Assert.True(a.Service.Incarnate(a.World, a.Hero.Id, "alan").IsSuccess);
        long tick = a.World.CurrentDate.TotalHours;
        a.World.SetPowerOrigins(new PowerOriginState([], [new PowerDose(a.Hero.Id.Value, "brasa", 50_000, tick)]));
        Assert.True(a.Service.Logout(a.World, "alan").IsSuccess);
        a.Clock.Run(a.World, 72); // o bastante para a dose passar em quem ficou
        Assert.True(a.Service.Incarnate(a.World, a.Hero.Id, "alan").IsSuccess);
        var dose = Assert.Single(a.World.PowerOrigins!.Doses, d => d.NpcId == a.Hero.Id.Value);
        Assert.Equal((50_000, tick + 72), (dose.Milli, dose.Tick));
    }
}
