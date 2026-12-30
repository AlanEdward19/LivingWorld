using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Cities;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using LivingWorld.Tests.Unit.Packs;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1361: correr como qualquer pessoa ou por poder, o fôlego que a corrida por poder gasta, e a regra de que mais rápido custa sempre mais.</summary>
public class RunBreath1361Tests
{
    private const string Breath = "\"Breath\": { \"Max\": 100, \"SpendPerSecond\": 20, \"StillPerSecond\": 10, \"WalkPerSecond\": 2 }";

    private static PowerArena Arena(string effects = "\"movement.sprint:100\"", string extra = Breath, Func<FastBodyRules, FastBodyRules>? rules = null, bool player = true)
    {
        var fast = new FastBodyRules { RampS = 0.3, WeakHunger = 40, FaintHunger = 4, WeakSleep = 30, HungerShare = 0.1, StopM = 3 };
        var a = Of(3, Power("corredor", effects, mode: "Passive", extra: extra), "corredor", player: player, rules: r => r with { Impact = new BodyImpactRules(), Fast = rules?.Invoke(fast) ?? fast });
        PlayerControlTests.Place(a.World, a.Other, new(1, 1)); // ninguém no meio da pista
        a.Fast(Fine);
        Fed(a);
        return a;
    }

    private static void Fed(PowerArena a, double hunger = 100, double sleep = 100)
    {
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Hero.SetBuiltinNeedAtMs("hunger", hunger, now);
        a.Hero.SetBuiltinNeedAtMs("sleep", sleep, now);
    }

    /// <summary>Segura o comando por <paramref name="ms"/>, com o corpo de volta ao começo da pista a cada pouco. Devolve a maior velocidade vista.</summary>
    private static double Hold(PowerArena a, int ms, bool run, int? pace, int dx = 1000)
    {
        var start = PlayerGround.PoseOf(a.World, a.Hero);
        double top = 0;
        for (int i = 0; i < ms / Fine; i++)
        {
            HighSpeedLimitsTests.Back(a.World, a.Hero, start);
            var done = a.Service.Walk(a.World, "alan", dx, 0, run, pace: pace);
            Assert.True(done.IsSuccess, done.Error);
            a.Clock.Tick(a.World, Fine);
            top = Math.Max(top, HighSpeed.MpsOf(a.World, a.Hero));
        }
        return top;
    }

    private static double Has(PowerArena a) => PowerBreath.Share(a.World, a.Hero)!.Value;

    [Fact]
    public void Holding_the_run_is_the_run_of_anyone_and_only_asking_for_more_is_the_power()
    {
        double run = NoSprint().World.Players.RunMaxMps;
        var common = Arena();
        Assert.InRange(Hold(common, 2000, true, 0), 1, run + 0.01);
        Assert.Equal(1, Has(common)); // a corrida comum não gasta o fôlego do poder
        var asked = Arena();
        Assert.InRange(Hold(asked, 2000, true, 100), 80, 101);
        var old = Arena(); // a tela antiga não diz o ritmo: tudo, como sempre
        Assert.Equal(Hold(Arena(), 2000, true, 100), Hold(old, 2000, true, null), 6);
        Assert.Null(old.Hero.Fine!.Pace);
        double half = Hold(Arena(), 2000, true, 50);
        Assert.InRange(half, run + (100 - run) * 0.4, run + (100 - run) * 0.52);
        Assert.False(common.Service.Walk(common.World, "alan", 1000, 0, true, pace: 101).IsSuccess);
    }

    private static PowerArena NoSprint() => Arena("\"attribute.strength:1\"", "");

    [Fact]
    public void Who_has_no_such_power_only_runs()
    {
        var a = NoSprint();
        Assert.InRange(Hold(a, 1500, true, 100), 1, a.World.Players.RunMaxMps + 0.01);
        Assert.Null(PowerBreath.Share(a.World, a.Hero));
    }

    [Fact]
    public void Letting_go_of_the_power_and_keeping_the_run_brakes_by_the_rule_of_the_ground()
    {
        var a = Arena();
        Hold(a, 1500, true, 100);
        Assert.True(HighSpeed.MpsOf(a.World, a.Hero) > 60);
        Assert.True(a.Service.Walk(a.World, "alan", 1000, 0, true, pace: 0).IsSuccess);
        Assert.NotNull(a.Hero.Combat?.Thrown); // desliza até parar, como quem solta
        a.Fast(4000);
        Assert.InRange(Hold(a, 1000, true, 0), 1, a.World.Players.RunMaxMps + 0.01);
    }

    [Fact]
    public void The_breath_falls_running_and_comes_back_by_itself_fast_still_slow_walking_and_not_at_all_running()
    {
        var a = Arena();
        Hold(a, 4000, true, 100);
        double spent = Has(a);
        Assert.InRange(spent, 0.2, 0.6);
        Assert.False(PowerCommands.Charge(a.World, a.Ctx, a.Hero, true).IsSuccess); // e não há o que carregar
        var walker = Arena();
        Hold(walker, 2500, true, 100);
        Assert.True(walker.Service.Walk(walker.World, "alan", 0, 0).IsSuccess);
        walker.Fast(2000); // o embalo acaba antes de andar
        double from = Has(walker);
        Hold(walker, 3000, false, null, 500);
        double walked = Has(walker) - from;
        Assert.True(a.Service.Walk(a.World, "alan", 0, 0).IsSuccess);
        a.Fast(2000);
        spent = Has(a);
        a.Fast(3000);
        double rested = Has(a) - spent;
        Assert.InRange(walked, 0.01, 0.08);
        Assert.True(rested > walked * 3, $"parado {rested}, andando {walked}");
        double before = Has(a);
        Hold(a, 500, true, 60);
        Assert.True(Has(a) < before);
    }

    [Theory]
    [InlineData(20, 100)]
    [InlineData(100, 15)]
    public void Hunger_and_sleep_make_the_breath_come_back_slower_and_go_faster(double hunger, double sleep)
    {
        double Back(double h, double s)
        {
            var a = Arena();
            Hold(a, 2500, true, 100);
            Assert.True(a.Service.Walk(a.World, "alan", 0, 0).IsSuccess);
            a.Fast(2000); // já parado
            Fed(a, h, s);
            double from = Has(a);
            a.Fast(1000);
            return Has(a) - from;
        }
        Assert.InRange(Back(hunger, sleep) / Back(100, 100), 0.4, 0.6);
        var weak = Arena();
        var breath = PowerBreath.Of(weak.World, weak.State)!;
        double whole = PowerBreath.SpendPerSecond(weak.World, weak.Hero, breath, 60);
        Fed(weak, hunger, sleep);
        Assert.True(PowerBreath.SpendPerSecond(weak.World, weak.Hero, breath, 60) > whole * 1.3);
    }

    [Fact]
    public void Out_of_breath_he_slows_down_to_the_run_of_anyone_without_a_fall()
    {
        var a = Arena();
        double top = Hold(a, 3000, true, 100), last = 0;
        Hold(a, 14_000, true, 100);
        last = HighSpeed.MpsOf(a.World, a.Hero);
        Assert.True(top > 80 && last < top * 0.4, $"{top} e {last}");
        Assert.Null(a.Hero.Combat?.Thrown);
        Assert.Equal("breath", HighSpeed.HoldOf(a.World, a.Hero)?.Why);
    }

    /// <summary>Quem vive sozinho corre por poder só quando a ida vale, e chega com fôlego; sem fôlego, vai como qualquer pessoa.</summary>
    [Fact]
    public void Who_travels_alone_spends_only_the_breath_he_has()
    {
        var a = Arena(player: false);
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        long Trip() => PowerMobility.TripMs(a.World, a.Hero, at, new(at.X + 20, at.Y));
        long fresh = Trip();
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { BreathMilli = 0, BreathAtMs = a.World.CurrentDate.TotalMilliseconds } });
        Assert.True(fresh * 2 < Trip(), $"{fresh} e {Trip()}");
    }

    /// <summary>O mundo salvo antes desta regra traz no dado a forma que corria o mesmo por menos: nela a corrida custa o que custa sem ela.</summary>
    [Fact]
    public void In_one_body_the_same_speed_never_costs_less_in_another_form()
    {
        const string Old = "\"Energy\": {\"Max\": 100, \"Regen\": [\"base:1\"]}, \"Forms\": [{ \"Id\": \"parado\", \"EffectId\": \"x\", \"Effects\": [\"movement.sprint:100:18\"] }]";
        var a = Arena("\"movement.sprint:28\", \"movement.sprint:100:50\"", Old);
        double Spent()
        {
            a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { EnergyMilli = 100_000, EnergyAtMs = a.World.CurrentDate.TotalMilliseconds } });
            PowerMobility.PaySprint(a.World, a.Ctx, a.Hero, 500, 90);
            return 100 - a.Energy;
        }
        double plain = Spent();
        Assert.True(plain > 10);
        Assert.True(PowerCommands.Form(a.World, a.Ctx, a.Hero, "parado").IsSuccess);
        Assert.Equal(plain, Spent(), 3);
    }

    /// <summary>O pacote perdeu a forma que alguém vestia ao salvar: o mundo abre, a corrida é a do corpo, e a hora seguinte tira a forma.</summary>
    [Fact]
    public void A_worn_form_the_pack_no_longer_has_only_ends()
    {
        var a = Arena();
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { FormId = "mundo-parado", FormSinceMs = 1 } });
        var json = System.Text.Json.JsonSerializer.Serialize(a.State);
        a.World.UpsertExtraordinaryCarrier(System.Text.Json.JsonSerializer.Deserialize<LivingWorld.Domain.Extraordinary.ExtraordinaryCarrierState>(json)!);
        Assert.InRange(PowerMobility.SprintOf(a.World, a.Hero)!.Value.Mps, 99, 101);
        PowersView.Of(a.World, a.Ctx, a.Hero);
        PowerForms.CheckLoss(a.World, a.Ctx, a.Hero);
        Assert.Null(a.State.Runtime!.FormId);
        Assert.InRange(PowerMobility.SprintOf(a.World, a.Hero)!.Value.Mps, 99, 101);
    }

    public static TheoryData<string> Runners()
    {
        var data = new TheoryData<string>();
        foreach (string dir in Directory.GetDirectories(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "packs")).Order(StringComparer.Ordinal))
            if (File.ReadAllText(Path.Combine(dir, "pack.json")).Contains("\"movement.sprint:", StringComparison.Ordinal)) data.Add(Path.GetFileName(dir));
        return data;
    }

    /// <summary>Em todo pacote, em todo corpo e em toda forma: nenhuma velocidade maior custa menos que uma menor, por segundo ou por metro, em energia, fôlego ou fome; e nenhuma
    /// forma corre o mesmo por menos que outra do mesmo poder.</summary>
    [Theory]
    [MemberData(nameof(Runners))]
    public void In_every_pack_faster_always_costs_more(string id)
    {
        var pack = HeroPacksTests.Read(id);
        var (world, clock) = PackFixtures.World(PackFixtures.Village, pack);
        clock.Run(world, 5);
        if (pack.Blocks["Players"]?["Fast"] is JsonNode own) world.UsePlayers(world.Players with { Impact = new(), Fast = System.Text.Json.JsonSerializer.Deserialize<FastBodyRules>(own.ToJsonString()) });
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new PlayerAbsenceTests.AllEvents());
        var hero = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18);
        int swept = 0;
        foreach (var power in world.Extraordinary.Descriptors.Where(p => p.Effects.Concat((p.Forms ?? []).SelectMany(f => f.Effects)).Any(e => SprintMechanic.Sprint.TryParse(e, out _))))
        {
            Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, hero.Id, power.Id).IsSuccess);
            var each = new List<(double Mps, double Second, string Where)>();
            foreach (string? form in (power.Forms ?? []).Select(f => (string?)f.Id).Prepend(null))
            {
                long now = world.CurrentDate.TotalMilliseconds;
                world.UpsertExtraordinaryCarrier(world.CarrierOf(hero.Id)! with { Runtime = new() { FormId = form, FormSinceMs = now, EnergyMilli = 100_000_000, EnergyAtMs = now, BreathMilli = null } });
                if (PowerMobility.WholeSprint(world, hero) is not { } top) continue;
                double run = world.Players.RunMaxMps, second = 0, metre = 0;
                for (int i = 1; i <= 40; i++)
                {
                    double mps = run + (top - run) * i / 40;
                    var (energy, breath, hunger) = Cost(world, ctx, hero, mps);
                    double all = energy + breath + hunger;
                    Assert.True(all > second && all / mps > metre, $"{power.Id}/{form}: a {mps:0.0} m/s custa {all} por segundo e {all / mps} por metro; mais devagar, {second} e {metre}");
                    (second, metre) = (all, all / mps);
                    swept++;
                }
                each.Add((top, second, $"{power.Id}/{form}"));
            }
            foreach (var fast in each)
                foreach (var slow in each)
                    if (fast.Mps >= slow.Mps - 1e-6) Assert.True(fast.Second >= slow.Second * 0.999, $"{fast.Where} corre {fast.Mps} por {fast.Second}; {slow.Where}, {slow.Mps} por {slow.Second}");
        }
        Assert.True(swept > 0);
    }

    /// <summary>O que um segundo a esta velocidade tira: energia (por cem), fôlego e fome (em partes do todo).</summary>
    private static (double Energy, double Breath, double Hunger) Cost(WorldState world, LivingWorld.Simulation.Scheduling.TickContext ctx, Npc hero, double mps)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var before = world.CarrierOf(hero.Id)!;
        hero.SetBuiltinNeedAtMs("hunger", 100, now);
        hero.SetBuiltinNeedAtMs("sleep", 100, now);
        double energy = PowerEnergy.NowMilli(world, before), breath = PowerBreath.Share(world, hero) ?? 0;
        PowerMobility.PaySprint(world, ctx, hero, 100, mps);
        double spent = energy <= 0 ? 0 : (energy - PowerEnergy.NowMilli(world, world.CarrierOf(hero.Id)!)) / 100_000, gone = breath - (PowerBreath.Share(world, hero) ?? 0);
        world.UpsertExtraordinaryCarrier(before);
        return (spent * 10, gone * 10, HighSpeed.HungerPerMeter(world, hero, mps) * mps / 100);
    }
}
