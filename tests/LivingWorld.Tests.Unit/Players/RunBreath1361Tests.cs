using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Multiverse;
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

    /// <summary>Atravessou para outra data: o fôlego chega como saiu, igual à energia (o tempo entre os dois calendários não descansa ninguém), e volta com a pessoa parada.</summary>
    [Theory]
    [InlineData(-60)]
    [InlineData(60)]
    public void The_breath_crosses_to_another_date_as_it_left_and_comes_back_standing_still(int minutes)
    {
        const string Reserve = Breath + ", \"Energy\": { \"Max\": 1000, \"Start\": 0.5, \"Regen\": [\"base:3600\"] }";
        var (a, b) = (Arena(extra: Reserve, player: false), Arena(extra: Reserve, player: false));
        (minutes < 0 ? a : b).Clock.Run((minutes < 0 ? a : b).World, Math.Abs(minutes), 60_000);
        a.World.UseMultiverse(new());
        b.World.UseMultiverse(new());
        long now = a.World.CurrentDate.TotalMilliseconds;
        Assert.Equal(minutes, (int)Math.Round((b.World.CurrentDate.TotalMilliseconds - now) / 60_000.0));
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = PowerEnergy.Settled(a.World, a.State) with { EnergyMilli = 300_000, BreathMilli = 40_000, BreathAtMs = now } });
        a.Hero.SetBuiltinNeedAtMs("hunger", 100, now);
        a.Hero.SetBuiltinNeedAtMs("sleep", 100, now);

        var there = Crossing.Arrive(b.World, b.Ctx, Crossing.Leave(a.World, a.Ctx, a.Hero, b.World.Seed));
        Assert.Equal(0.4, PowerBreath.Share(b.World, there)!.Value, 3);
        Assert.Equal(300, PowerEnergy.NowMilli(b.World, b.World.CarrierOf(there.Id)!) / 1000.0, 0);
        b.Fast(1000); // parado
        Assert.Equal(0.5, PowerBreath.Share(b.World, there)!.Value, 2);
        Assert.Equal(301, PowerEnergy.NowMilli(b.World, b.World.CarrierOf(there.Id)!) / 1000.0, 0);
    }

    /// <summary>Saiu do jogo cansada: volta como saiu, a mesma regra da energia.</summary>
    [Fact]
    public void Who_left_the_game_out_of_breath_comes_back_as_she_left()
    {
        var a = Arena(player: false);
        a.Hero.MarkPlayerCharacter("alan");
        Assert.True(a.Service.Incarnate(a.World, a.Hero.Id, "alan").IsSuccess);
        a.Fast(0);
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { BreathMilli = 40_000, BreathAtMs = a.World.CurrentDate.TotalMilliseconds } });
        Assert.True(a.Service.Logout(a.World, "alan").IsSuccess);
        a.Clock.Run(a.World, 60, 60_000);
        Assert.True(a.Service.Incarnate(a.World, a.Hero.Id, "alan").IsSuccess);
        Assert.Equal(0.4, Has(a), 3);
    }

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
        Assert.False(common.Service.Walk(common.World, "alan", 1000, 0, true, pace: 131).IsSuccess);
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

    /// <summary>A corrida leve custa o que a conta diz também passo a passo: antes cada passo curto se arredondava, e abaixo de um décimo do teto a energia saía de graça.</summary>
    [Theory]
    [InlineData("\"movement.sprint:9:1\"", "\"Energy\": { \"Max\": 100, \"Start\": 1 }")]
    [InlineData("\"movement.sprint:9\"", "\"Breath\": { \"Max\": 100, \"SpendPerSecond\": 1, \"StillPerSecond\": 1, \"WalkPerSecond\": 1 }")]
    public void Twenty_short_steps_cost_what_one_long_step_costs(string effect, string reserve)
    {
        double Spent(int steps)
        {
            var a = Arena(effect, reserve, player: false);
            a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { BreathMilli = 100_000, BreathAtMs = a.World.CurrentDate.TotalMilliseconds } });
            double mps = a.World.Players.RunMaxMps + 0.07 * (9 - a.World.Players.RunMaxMps), energy = a.Energy, breath = PowerBreath.Share(a.World, a.Hero) ?? 0;
            for (int i = 0; i < steps; i++)
            {
                a.Clock.Tick(a.World, 2000 / steps);
                PowerMobility.PaySprint(a.World, a.Ctx, a.Hero, 2000 / steps, mps);
            }
            return energy - a.Energy + 100 * (breath - (PowerBreath.Share(a.World, a.Hero) ?? 0));
        }
        Assert.True(Spent(1) > 0.005);
        Assert.Equal(Spent(1), Spent(40), 0.0021);
    }

    /// <summary>O mesmo trajeto cobra o mesmo no passo do motor, no passo de 100 ms de um NPC e no de quem joga com a tela aos trancos.</summary>
    [Fact]
    public void The_same_way_costs_the_same_at_any_step()
    {
        double PerMetre(int step)
        {
            var a = Arena("\"movement.sprint:30\"");
            var start = PlayerGround.PoseOf(a.World, a.Hero);
            Hold(a, 2000, true, 100); // já no teto
            double breath = Has(a), hunger = a.Hero.HungerNeed.ValueAtMs(a.World.CurrentDate.TotalMilliseconds), metres = 0;
            for (int ms = 0; ms < 2000; ms += step)
            {
                HighSpeedLimitsTests.Back(a.World, a.Hero, start);
                Assert.True(a.Service.Walk(a.World, "alan", 1000, 0, true, pace: 100).IsSuccess);
                long from = a.Hero.Fine!.X;
                a.Clock.Tick(a.World, step);
                metres += (a.Hero.Fine!.X - from) * a.World.Players.CellM / FinePose.PerCell;
            }
            Assert.InRange(metres, 55, 61);
            Assert.True(a.Hero.HungerNeed.ValueAtMs(a.World.CurrentDate.TotalMilliseconds) < hunger);
            return (breath - Has(a)) / metres;
        }
        double fine = PerMetre(20);
        foreach (int step in (int[])[50, 100, 200, 250]) Assert.Equal(1, PerMetre(step) / fine, 0.02);
    }

    /// <summary>Preso contra a parede ele não sai do lugar, e não paga corrida.</summary>
    [Fact]
    public void Pushing_a_wall_spends_no_breath()
    {
        var a = Arena("\"movement.sprint:30\"");
        PlayerControlTests.Place(a.World, a.Hero, new(a.World.Map.Width - 1, PlayerGround.PoseOf(a.World, a.Hero).Y)); // a beira do mapa barra os dois eixos de quem vai reto
        a.Fast(Fine);
        for (int i = 0; i < 40; i++)
        {
            Assert.True(a.Service.Walk(a.World, "alan", 1000, 0, true, pace: 100).IsSuccess);
            a.Clock.Tick(a.World, Fine);
        }
        Assert.InRange(Has(a), 0.98, 1); // o meio passo até a beira, e mais nada
    }

    /// <summary>Com fôlego e energia, correr à custa da energia não gasta o fôlego, e também não o devolve.</summary>
    [Fact]
    public void Running_on_energy_gives_no_breath_back()
    {
        var a = Arena("\"movement.sprint:30\", \"movement.sprint:100:1\"", Breath + ", \"Energy\": { \"Max\": 1000, \"Start\": 1 }");
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { BreathMilli = 50_000, BreathAtMs = a.World.CurrentDate.TotalMilliseconds } });
        double energy = a.Energy;
        PowerMobility.PaySprint(a.World, a.Ctx, a.Hero, 1, 90);
        for (int i = 0; i < 20; i++)
        {
            a.Clock.Tick(a.World, Fine);
            PowerMobility.PaySprint(a.World, a.Ctx, a.Hero, Fine, 90);
        }
        Assert.True(a.Energy < energy);
        Assert.InRange(Has(a), 0.499, 0.501);
    }

    /// <summary>O que um segundo a esta velocidade tira: energia (por cem), fôlego e fome (em partes do todo).</summary>
    private static (double Energy, double Breath, double Hunger) Cost(WorldState world, LivingWorld.Simulation.Scheduling.TickContext ctx, Npc hero, double mps)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var before = world.CarrierOf(hero.Id)!;
        hero.SetBuiltinNeedAtMs("hunger", 100, now);
        hero.SetBuiltinNeedAtMs("sleep", 100, now);
        double energy = PowerEnergy.NowMilli(world, before), breath = PowerBreath.Share(world, hero) ?? 0;
        PowerMobility.PaySprint(world, ctx, hero, 1000, mps); // um segundo inteiro: a reserva se guarda em milésimos, e um décimo dele media o arredondamento, não a corrida
        double spent = energy <= 0 ? 0 : (energy - PowerEnergy.NowMilli(world, world.CarrierOf(hero.Id)!)) / 100_000, gone = breath - (PowerBreath.Share(world, hero) ?? 0);
        world.UpsertExtraordinaryCarrier(before);
        return (spent, gone, HighSpeed.HungerPerMeter(world, hero, mps) * mps / 100);
    }
}
