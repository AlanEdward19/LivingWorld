using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1452: o poder que age enquanto se segura e o que se carrega e sai ao soltar, só por dado.</summary>
public class PowerHolds1452Tests
{
    private const string Reserve = ", \"Energy\": { \"Max\": 1000, \"Start\": 1 }";

    private static string Cast(long windup, long duration, long cooldown, string more = "") =>
        $"\"Cast\": {{ \"EffectId\": \"risco\", \"WindupMs\": {windup}, \"DurationMs\": {duration}, \"CooldownMs\": {cooldown}{more} }}{Reserve}";

    private static readonly string Ray = Power("raio", "\"combat.beam:luz:40:10\"", costs: "\"energy.spend:12\"", extra: Cast(200, 1000, 1500));
    private static readonly string Big = Power("clarao", "\"combat.beam:luz:40:10\"", costs: "\"energy.spend:12\"", extra: Cast(1500, 500, 1000));

    private static PowerUseResult Hold(PowerArena a, string power, bool? held)
    {
        var used = a.Service.UsePower(a.World, "alan", power, a.Other.Id.Value, null, null, held: held);
        Assert.True(used.IsSuccess, used.Error);
        return used.Value!;
    }

    private static void HoldFor(PowerArena a, string power, int ms)
    {
        for (int i = 0; i < ms / 250; i++)
        {
            a.Fast(250);
            Hold(a, power, true);
        }
    }

    [Theory]
    [InlineData("combat.beam:luz:40:10", 250, 900, "hold")]
    [InlineData("combat.beam:luz:40:10", 1400, 900, "charge")]
    [InlineData("combat.burst:frio:5:14:12", 400, 1100, "hold")]
    [InlineData("combat.burst:frio:5:14:12", 500, 700, "tap")]
    [InlineData("combat.projectile:fogo:24:40:20", 300, 2000, "tap")]
    [InlineData("attribute.strength:1", 0, 5000, "tap")]
    public void The_manner_comes_from_the_kind_of_shot_and_its_times(string effect, long windup, long duration, string manner)
    {
        var data = Load(Power("p", $"\"{effect}\"", extra: Cast(windup, duration, 100)));
        Assert.Equal(manner, PowerHolds.MannerOf(data.Descriptors[0]));
    }

    [Fact]
    public void The_data_may_say_the_manner_and_a_wrong_one_is_refused_at_load()
    {
        Assert.Equal("tap", PowerHolds.MannerOf(Load(Power("p", "\"combat.beam:luz:40:10\"", extra: Cast(200, 900, 100, ", \"Manner\": \"tap\""))).Descriptors[0]));
        Assert.Contains("Manner", LoadError(Power("p", "\"combat.beam:luz:40:10\"", extra: Cast(200, 900, 100, ", \"Manner\": \"sempre\""))));
        Assert.Contains("Manner", LoadError(Power("p", "\"combat.beam:luz:40:10\"", extra: Cast(200, 0, 100, ", \"Manner\": \"hold\""))));
    }

    [Fact]
    public void Held_it_hurts_and_costs_by_the_time_and_stops_when_released()
    {
        var a = Of(3, Ray, "raio");
        a.Other.SetHealth(100);
        a.Fast(50);
        double full = a.Energy;
        Hold(a, "raio", true);
        a.Fast(200); // o preparo
        int once = 100 - a.Other.Health;
        Assert.True(once > 0);
        HoldFor(a, "raio", 3000);
        Assert.InRange(full - a.Energy, 34, 37); // 12 por segundo: o primeiro uso paga o primeiro
        int hurt = 100 - a.Other.Health;
        Assert.True(hurt > once, $"{hurt} > {once}");
        Assert.NotEmpty(a.State.Runtime!.Casts!);
        Hold(a, "raio", false);
        Assert.Null(a.State.Runtime!.Held);
        Assert.Null(a.State.Runtime!.Casts);
        Assert.Equal(1500, PowerCasts.ReadyInMs(a.World, a.State, "power:raio")); // a recarga corre de quando soltou
        double left = a.Energy;
        a.Fast(1000);
        Assert.Equal((hurt, left), (100 - a.Other.Health, a.Energy));
        // um raio que não parou é uma agressão só, que fica mais grave; a parede de trás, se ele a alcança, é outro crime, também um só
        var cases = a.World.Crime!.Cases;
        Assert.Equal(cases.Count, cases.Select(c => (c.Kind, c.Offender, c.Victim)).Distinct().Count());
        var crime = Assert.Single(cases, c => c.Kind == LivingWorld.Simulation.Crime.CrimeKind.Assault && c.Victim == a.Other.Id.Value);
        Assert.InRange(crime.Value, once + 1, hurt);
        Assert.All(crime.Knowers, k => Assert.Equal(crime.Value, k.Value));
    }

    [Fact]
    public void A_tap_is_one_whole_use_and_the_silent_hold_ends_by_itself()
    {
        var a = Of(3, Ray, "raio");
        a.Fast(50);
        double full = a.Energy;
        Hold(a, "raio", true);
        a.Fast(100);
        Hold(a, "raio", false); // solto ainda no preparo: sai como sempre
        a.Fast(200);
        Assert.True(a.Other.Health < 100);
        Assert.Equal(12, full - a.Energy, 1);
        Assert.False(a.Service.UsePower(a.World, "alan", "raio", a.Other.Id.Value, null, null, held: true).IsSuccess); // em recarga, e diz
        a.Fast(1500);
        Hold(a, "raio", true);
        HoldFor(a, "raio", 2000);
        a.Fast((int)PowerHolds.KeepMs + 100);
        Assert.False(PowerHolds.Live(a.World, a.Hero.Id, "raio"));
        Assert.DoesNotContain(a.State.Runtime!.Casts ?? [], c => c.StartMs + c.DurationMs > a.World.CurrentDate.TotalMilliseconds);
    }

    [Fact]
    public void Without_energy_the_held_power_stops_and_says_why()
    {
        var a = Of(3, Power("raio", "\"combat.beam:luz:40:1\"", costs: "\"energy.spend:12\"", extra: Cast(0, 1000, 1500).Replace("\"Max\": 1000", "\"Max\": 20")), "raio");
        a.Fast(50);
        Hold(a, "raio", true);
        PowerUseResult last = new("raio", true, null, 0);
        for (int i = 0; i < 20 && last.Applied; i++)
        {
            a.Fast(250);
            last = Hold(a, "raio", true);
        }
        Assert.False(last.Applied);
        Assert.False(string.IsNullOrEmpty(last.Reason));
        Assert.Null(a.State.Runtime!.Held);
    }

    [Fact]
    public void Charged_it_leaves_when_released_with_the_windup_already_done()
    {
        var a = Of(3, Big, "clarao");
        a.Fast(50);
        double full = a.Energy;
        Hold(a, "clarao", true);
        HoldFor(a, "clarao", 1500);
        Assert.Equal((100, full), (a.Other.Health, a.Energy)); // carregar não fere nem cobra
        Hold(a, "clarao", false);
        a.Fast(50);
        Assert.True(a.Other.Health < 100);
        a.Fast(1000);
        a.Other.SetHealth(100);
        Hold(a, "clarao", true);
        a.Fast(500);
        Hold(a, "clarao", false); // solto antes: falta o resto do preparo
        a.Fast(900);
        Assert.Equal(100, a.Other.Health);
        a.Fast(150);
        Assert.True(a.Other.Health < 100);
    }

    [Fact]
    public void The_log_replays_the_held_power_and_the_diary_tells_one_use()
    {
        var a = Of(3, Ray, "raio", player: false);
        string start = WorldSnapshot.Serialize(a.World);
        Assert.True(a.Service.Incarnate(a.World, a.Hero.Id, "alan", LivingWorld.Domain.Population.PossessionMode.Full).IsSuccess);
        a.Fast(50);
        Hold(a, "raio", true);
        HoldFor(a, "raio", 2000);
        Hold(a, "raio", false);
        a.Fast(500);
        var replayed = PlayerReplay.Run(start, a.Service.Log.Records, new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: a.World.Extraordinary)),
            new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents(), a.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(replayed));
        Assert.Single(PlayerDiary.Of(a.World, a.Hero, "alan", a.Service.Log, 0), e => e.Kind == nameof(PlayerCommandKind.UsePower));
    }

    [Fact]
    public void Giving_up_a_charge_shoots_nothing_costs_nothing_and_is_replayed()
    {
        var a = Of(3, Big, "clarao", player: false);
        string start = WorldSnapshot.Serialize(a.World);
        Assert.True(a.Service.Incarnate(a.World, a.Hero.Id, "alan", LivingWorld.Domain.Population.PossessionMode.Full).IsSuccess);
        a.Fast(50);
        double full = a.Energy;
        Hold(a, "clarao", true);
        HoldFor(a, "clarao", 2000);
        Assert.True(a.Service.UsePower(a.World, "alan", "clarao", null, null, null, cancel: true).IsSuccess);
        Assert.Null(a.State.Runtime?.Held);
        a.Fast(3000);
        Assert.Equal((100, full), (a.Other.Health, a.Energy));
        Assert.Equal(0, PowerCasts.ReadyInMs(a.World, a.State, "power:clarao"));
        Assert.DoesNotContain(PlayerDiary.Of(a.World, a.Hero, "alan", a.Service.Log, 0), e => e.Kind == nameof(PlayerCommandKind.UsePower));
        var replayed = PlayerReplay.Run(start, a.Service.Log.Records, new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: a.World.Extraordinary)),
            new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents(), a.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(replayed));
        Hold(a, "clarao", true); // e pode carregar de novo na hora
        Assert.NotNull(a.State.Runtime!.Held);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(300)]
    public void With_the_time_faster_the_held_ray_never_goes_out_between_two_notices(int pace)
    {
        var a = Of(3, Ray.Replace("\"Max\": 1000", "\"Max\": 1000000").Replace(":40:10", ":40:1"), "raio");
        a.Fast(50);
        var spot = a.Other.CurrentLocation;
        for (int i = 0; i < 8; i++)
        {
            LivingWorld.Tests.Unit.Players.PlayerControlTests.Place(a.World, a.Other, spot); // a 300x passam minutos: ela não sai da mira andando
            var used = a.Service.UsePower(a.World, "alan", "raio", a.Other.Id.Value, null, null, held: true, pace: pace);
            Assert.True(used.IsSuccess && used.Value!.Applied, used.Error ?? used.Value?.Reason);
            for (int step = 0; step < 5; step++) // um quarto de segundo de quem joga
            {
                a.Fast(pace * 50);
                a.Other.SetHealth(100);
                Assert.Contains(a.State.Runtime!.Casts ?? [], c => c.StartMs + c.DurationMs > a.World.CurrentDate.TotalMilliseconds);
            }
        }
        Assert.Single(a.World.Crime!.Cases, c => c.Kind == LivingWorld.Simulation.Crime.CrimeKind.Assault && c.Victim == a.Other.Id.Value);
        a.Fast(pace * (int)PowerHolds.KeepMs + 100); // calou-se: o prazo é o mesmo no relógio dele
        Assert.DoesNotContain(a.State.Runtime!.Casts ?? [], c => c.StartMs + c.DurationMs > a.World.CurrentDate.TotalMilliseconds);
    }

    [Fact]
    public void The_shot_of_a_moment_ago_is_another_assault()
    {
        var a = Of(3, Ray, "raio");
        a.Fast(50);
        Hold(a, "raio", true);
        a.Fast(100);
        Hold(a, "raio", false);
        a.Fast(3000);
        a.Other.SetHealth(100);
        int first = Assert.Single(a.World.Crime!.Cases, c => c.Kind == LivingWorld.Simulation.Crime.CrimeKind.Assault).Value is var harm ? (int)harm : 0;
        Hold(a, "raio", true);
        HoldFor(a, "raio", 2000);
        var cases = a.World.Crime!.Cases.Where(c => c.Kind == LivingWorld.Simulation.Crime.CrimeKind.Assault && c.Victim == a.Other.Id.Value).ToList();
        Assert.Equal(2, cases.Count);
        Assert.Equal(first, (int)cases[0].Value); // o de antes não cresce com o de agora
    }
}
