using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1361: até onde cada um corre e o que o derruba: o teto e o fôlego da pessoa, o chão, a curva e o mundo quase parado.</summary>
public class HighSpeedLimitsTests
{
    private static string Pace(int mps, string more = "") => Power("corredor", $"\"movement.sprint:{mps}\"{more}", mode: "Passive");

    private static readonly FastBodyRules Own = new() { WeakHunger = 40, FaintHunger = 4, StopM = 12, CeilingSpread = 0.2, CeilingGain = 0.5, Strain = 2 };

    private static PowerArena Arena(string power, FastBodyRules fast, bool player = true)
    {
        var a = Of(3, power, "corredor", player: player, rules: r => r with { Impact = new BodyImpactRules(), Fast = fast });
        var o = Clearing(a, 40, 9);
        var start = new CellCoord(o.X + 1, o.Y + 4);
        a.ClearOutdoors(start, 200);
        Place(a.World, a.Other, new CellCoord(1, 1));
        Place(a.World, a.Hero, start);
        a.Hero.SetHealth(100);
        a.Hero.SetBody(1.75, 70, 30);
        a.Fast(Fine);
        a.Hero.SetBuiltinNeedAtMs("hunger", 95, a.World.CurrentDate.TotalMilliseconds);
        return a;
    }

    /// <summary>A mesma aderência nos três terrenos do mapa: o corredor cruza de um para outro em poucos passos.</summary>
    private static FastBodyRules On(double grip) => new() { TurnM = 2, TerrainGrip = new Dictionary<int, double> { [1] = grip, [2] = grip, [3] = grip } };

    private static void Master(PowerArena a, int milli) =>
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { MasteryMilli = milli } });

    private static void Walk(PowerArena a, int dx, int dy) => a.Service.Walk(a.World, "alan", dx, dy, run: true);

    [Fact]
    public void Two_people_with_the_same_power_have_different_ceilings_and_practice_raises_them()
    {
        var a = Arena(Pace(100), Own);
        Assert.True(LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, "corredor").IsSuccess);
        double mine = HighSpeed.CeilingOf(a.World, a.Hero)!.Value, theirs = HighSpeed.CeilingOf(a.World, a.Other)!.Value;
        Assert.InRange(mine, 80, 120);
        Assert.InRange(theirs, 80, 120);
        Assert.True(Math.Abs(mine - theirs) > 0.5, $"{mine} e {theirs}");
        Assert.Equal(mine, HighSpeed.CeilingOf(a.World, a.Hero)!.Value); // é da pessoa, não do instante
        Master(a, 100_000);
        Assert.Equal(mine * 1.5, HighSpeed.CeilingOf(a.World, a.Hero)!.Value, 6);
        var plain = Arena(Pace(100), new FastBodyRules());
        Assert.Equal(100, HighSpeed.CeilingOf(plain.World, plain.Hero)!.Value, 6); // sem o dado, a velocidade é a do poder
    }

    [Fact]
    public void Whoever_masters_the_power_holds_the_own_ceiling_longer_and_near_it_the_run_costs_much_more()
    {
        double Left(int mastery, double strain = 2, string more = "")
        {
            var a = Arena(Pace(100, more), Own with { Strain = strain });
            Master(a, mastery);
            Walk(a, 1000, 0);
            return HighSpeed.LeftSeconds(a.World, a.Hero)!.Value;
        }
        double PerMeter(double strain, double share)
        {
            var a = Arena(Pace(100), Own with { Strain = strain });
            return HighSpeed.HungerPerMeter(a.World, a.Hero, HighSpeed.CeilingOf(a.World, a.Hero)!.Value * share);
        }
        Assert.Equal(3, PerMeter(2, 1) / PerMeter(0, 1), 6); // Strain inteiro no próprio teto
        Assert.Equal(1.03125, PerMeter(2, 0.5) / PerMeter(0, 0.5), 6); // e quase nada na metade dele
        Assert.InRange(Left(100_000) / Left(0), 1.9, 2.5); // alcança mais e, no próprio teto, ainda aguenta claramente mais
        Assert.InRange(Left(0, strain: 0) / Left(0), 1.02, 1.12); // com a fome ele logo cai do teto: quase todo o tempo é do fim, devagar
        var run = Arena(Pace(100), Own);
        Walk(run, 1000, 0);
        double near = HighSpeed.MpsOf(run.World, run.Hero) / HighSpeed.CeilingOf(run.World, run.Hero)!.Value; // o terreno tira um pouco: ele corre logo abaixo do teto
        Assert.InRange(near, 0.8, 1);
        var far = Arena(Power("corredor", "\"movement.sprint:20\"", mode: "Passive",
            extra: "\"Forms\": [{ \"Id\": \"solta\", \"EffectId\": \"x\", \"Effects\": [\"movement.sprint:100\"] }]"), Own);
        Walk(far, 1000, 0);
        double cruise = HighSpeed.LeftSeconds(far.World, far.Hero)!.Value;
        var top = Arena(Pace(20), Own);
        Walk(top, 1000, 0);
        Assert.InRange(cruise / HighSpeed.LeftSeconds(top.World, top.Hero)!.Value, 1.15, 1.5); // a mesma velocidade, longe do teto de quem pode mais
    }

    [Fact]
    public void The_npc_has_the_same_ceiling_as_when_played()
    {
        long Trip(int mastery)
        {
            var a = Arena(Pace(40), Own, player: false);
            Master(a, mastery);
            var at = PlayerGround.PoseOf(a.World, a.Hero);
            return PowerMobility.TripMs(a.World, a.Hero, at, new CellCoord(at.X + 36, at.Y));
        }
        var played = Arena(Pace(40), Own);
        var alone = Arena(Pace(40), Own, player: false);
        Assert.Equal(HighSpeed.CeilingOf(played.World, played.Hero), HighSpeed.CeilingOf(alone.World, alone.Hero));
        Assert.True(Trip(0) > Trip(100_000), $"{Trip(0)} e {Trip(100_000)}");
    }

    [Fact]
    public void Only_who_is_fast_enough_sees_the_world_stand_still_and_the_body_pays_for_it()
    {
        const string steps = ", \"time.scale:12:70\", \"time.scale:24:46\", \"time.scale:1100:1.2\"";
        var strong = Arena(Pace(1500, steps), Own);
        var weak = Arena(Pace(20, steps), Own);
        Walk(strong, 1000, 0);
        Walk(weak, 1000, 0);
        Assert.Equal(1.2, HighSpeed.ScalePercent(strong.World), 3);
        Assert.InRange(HighSpeed.ScalePercent(weak.World), 20, 60);
        double most = HighSpeed.LeftSeconds(strong.World, strong.Hero)!.Value;
        Assert.True(most < HighSpeed.LeftSeconds(weak.World, weak.Hero)!.Value / 50);
        double before = strong.Hero.HungerNeed.ValueAtMs(strong.World.CurrentDate.TotalMilliseconds);
        for (int i = 0; i < 5 && strong.Hero.HungerNeed.ValueAtMs(strong.World.CurrentDate.TotalMilliseconds) >= before - 1; i++) { strong.Clock.Tick(strong.World, 5); Walk(strong, 1000, 0); }
        Assert.False(LivingWorld.Simulation.Objects.Fainting.Down(strong.Hero));
        Assert.True(strong.Hero.HungerNeed.ValueAtMs(strong.World.CurrentDate.TotalMilliseconds) < before - 1);
        double at = PlayerCombat.Where(strong.World, strong.Hero).X;
        strong.Service.Walk(strong.World, "alan", 0, 0);
        strong.Fast(3000);
        Assert.InRange((PlayerCombat.Where(strong.World, strong.Hero).X - at) * strong.World.Players.CellM, 1, 13); // para em StopM, não num quilômetro
        Assert.Equal(100, HighSpeed.ScalePercent(strong.World), 3); // parou, o mundo volta
    }

    private static void Aim(PowerArena a, double degrees) => Walk(a, (int)Math.Round(1000 * Math.Cos(degrees * Math.PI / 180)), (int)Math.Round(1000 * Math.Sin(degrees * Math.PI / 180)));

    /// <summary>Corre para leste e vira tantos graus em tantos comandos, um a cada <paramref name="stepMs"/> ms de mundo.</summary>
    private static (PowerArena Arena, bool Fell, double Lost, double Toward) Curve(int mps, double grip, double degrees, int commands, int stepMs = 5)
    {
        var a = Arena(Pace(mps), On(grip));
        Assert.True(a.Service.SetTickDelta(a.World, "admin", stepMs).IsSuccess);
        Aim(a, 0);
        for (int i = 0; i < 3; i++) a.Clock.Tick(a.World, stepMs);
        double before = HighSpeed.MpsOf(a.World, a.Hero), least = before;
        for (int i = 1; i <= commands; i++)
        {
            Aim(a, degrees * i / commands);
            if (a.Hero.Combat?.Thrown is { } thrown) return (a, thrown.Cause == HighSpeed.Slipped, 0, degrees * (i - 1) / commands * Math.PI / 180);
            a.Clock.Tick(a.World, stepMs);
            least = Math.Min(least, HighSpeed.MpsOf(a.World, a.Hero));
        }
        return (a, false, 1 - least / before, 0);
    }

    [Theory]
    [InlineData(5, 1.0, 90, 1, false)] // no passo de uma pessoa ninguém cai por virar
    [InlineData(24, 1.0, 45, 1, false)] // a diagonal do teclado
    [InlineData(24, 1.0, 90, 1, false)]
    [InlineData(24, 1.0, 180, 12, false)] // a volta aberta
    [InlineData(260, 1.0, 180, 3, true)] // meia-volta em três toques
    [InlineData(24, 0.3, 90, 3, true)] // a mesma curva que o chão firme segura
    [InlineData(24, 1.0, 90, 3, false)]
    public void The_ground_holds_so_much_of_a_curve_and_only_who_insists_falls(int mps, double grip, int degrees, int commands, bool falls)
    {
        var (a, fell, _, toward) = Curve(mps, grip, degrees, commands, stepMs: mps > 100 ? 1 : 5);
        Assert.Equal(falls, fell);
        if (!falls) return;
        var from = PlayerCombat.Where(a.World, a.Hero);
        a.Fast(3000);
        var to = PlayerCombat.Where(a.World, a.Hero);
        Assert.True((to.X - from.X) * Math.Cos(toward) + (to.Y - from.Y) * Math.Sin(toward) > 0.5, "cai para onde ia");
        Assert.True(a.Hero.Health < 100);
    }

    [Fact]
    public void Before_the_fall_he_skids_and_slows_and_no_degree_is_a_cliff()
    {
        Assert.Equal(0, Curve(24, 1, 45, 1).Lost, 2);
        var warned = Curve(260, 1, 140, 1, stepMs: 1);
        Assert.False(warned.Fell);
        Assert.True(HighSpeed.SkidOf(warned.Arena.World, warned.Arena.Hero) > 0.5);
        Assert.InRange(warned.Lost, 0.4, 0.7);
        for (int degrees = 60; degrees < 145; degrees++)
            Assert.InRange(Curve(24, 1, degrees + 1, 1).Lost - Curve(24, 1, degrees, 1).Lost, -0.01, 0.03);
        for (int i = 0; i < 40; i++) { Aim(warned.Arena, 140); warned.Arena.Clock.Tick(warned.Arena.World, 1); }
        Assert.False(Impacts.Down(warned.Arena.World, warned.Arena.Hero)); // aliviou: o chão deu conta
        Assert.Equal(0, HighSpeed.SkidOf(warned.Arena.World, warned.Arena.Hero));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)] // o forte que não cai no choque é quem ficava empurrando
    public void Pushing_a_wall_is_not_running_the_world_and_the_hunger_know_it(int strength)
    {
        var a = Arena(Pace(24, $", \"time.scale:8:50\", \"time.scale:20:10\", \"attribute.strength:{strength}\", \"attribute.reaction-speed:6\""), Own);
        var start = PlayerGround.PoseOf(a.World, a.Hero);
        Raise(a, new CellCoord(start.X + 6, start.Y - 3), 4, 7, 1);
        Walk(a, 1000, 0);
        a.Fast(Fine);
        Assert.InRange(HighSpeed.ScalePercent(a.World), 5, 40);
        for (int i = 0; i < 100; i++) { Walk(a, 1000, 0); a.Fast(Fine); }
        a.Hero.SetHealth(100);
        for (int i = 0; i < 100; i++) { Walk(a, 1000, 0); a.Fast(Fine); }
        Assert.False(Impacts.Down(a.World, a.Hero));
        Assert.True(PlayerCombat.Where(a.World, a.Hero).X < start.X + 6);
        Assert.Equal(100, a.Hero.Health); // encostado, não bate de novo a cada passo
        Assert.InRange(HighSpeed.MpsOf(a.World, a.Hero), 0, a.World.Players.RunMaxMps);
        Assert.Equal(100, HighSpeed.ScalePercent(a.World), 3);
        double Hunger() => a.Hero.HungerNeed.ValueAtMs(a.World.CurrentDate.TotalMilliseconds);
        double before = Hunger();
        for (int i = 0; i < 40; i++) { Walk(a, 1000, 0); a.Fast(Fine); }
        Assert.InRange(before - Hunger(), 0, 0.01);
    }

    [Fact]
    public void Scraping_a_wall_counts_only_the_axis_that_moves()
    {
        var a = Arena(Pace(16), Own);
        var start = PlayerGround.PoseOf(a.World, a.Hero);
        Raise(a, new CellCoord(start.X, start.Y + 1), 30, 3, 1);
        for (int i = 0; i < 12; i++) { Walk(a, 766, 643); a.Fast(Fine); }
        double x = PlayerCombat.Where(a.World, a.Hero).X, pace = PlayerWalk.PaceNow(a.World, a.Hero, a.Hero.Fine!);
        Assert.InRange(HighSpeed.MpsOf(a.World, a.Hero) / pace, 0.7, 0.8);
        Walk(a, 766, 643);
        a.Fast(Fine);
        Assert.InRange((PlayerCombat.Where(a.World, a.Hero).X - x) * a.World.Players.CellM / (HighSpeed.MpsOf(a.World, a.Hero) * Fine / 1000), 0.9, 1.1);
    }

    private const string Form = "\"Forms\": [{ \"Id\": \"solta\", \"EffectId\": \"x\", \"Effects\": [\"movement.sprint:200\"] }]";

    private static PowerArena Loose(FastBodyRules? rules = null)
    {
        var a = Arena(Power("corredor", "\"movement.sprint:20\"", mode: "Passive", extra: Form), rules ?? Own);
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { FormId = "solta", LearnedForms = ["solta"], EnergyMilli = 1_000_000, EnergyAtMs = a.World.CurrentDate.TotalMilliseconds } });
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 5).IsSuccess);
        Walk(a, 1000, 0);
        for (int i = 0; i < 2; i++) a.Clock.Tick(a.World, 5);
        Assert.True(a.Hero.Fine!.Cmps > 0);
        Assert.True(HighSpeed.MpsOf(a.World, a.Hero) > 100, $"{HighSpeed.MpsOf(a.World, a.Hero)}");
        return a;
    }

    [Fact]
    public void Losing_the_form_brakes_with_distance_and_fainting_at_full_speed_is_a_fall()
    {
        var ended = Loose();
        double x = PlayerCombat.Where(ended.World, ended.Hero).X;
        ended.World.UpsertExtraordinaryCarrier(ended.State with { Runtime = ended.State.Runtime! with { FormId = null } });
        Walk(ended, 1000, 0);
        Assert.Equal(HighSpeed.Brake, ended.Hero.Combat!.Thrown!.Cause);
        ended.Fast(3000);
        Assert.InRange((PlayerCombat.Where(ended.World, ended.Hero).X - x) * ended.World.Players.CellM, 4, 14);
        Assert.Equal(100, ended.Hero.Health);

        double Harm(int mps)
        {
            var a = Arena(Pace(mps), Own);
            Assert.True(a.Service.SetTickDelta(a.World, "admin", 5).IsSuccess);
            Walk(a, 1000, 0);
            for (int i = 0; i < 2; i++) a.Clock.Tick(a.World, 5);
            Assert.True(a.Hero.Fine!.Cmps > 0);
            double at = PlayerCombat.Where(a.World, a.Hero).X;
            a.Hero.SetBuiltinNeedAtMs("hunger", 0, a.World.CurrentDate.TotalMilliseconds);
            Fainting.Starved(a.World, a.Ctx, a.Hero);
            Assert.True(Fainting.Down(a.Hero) || !a.Hero.IsAlive);
            Assert.Equal(HighSpeed.Slipped, a.Hero.Combat!.Thrown!.Cause);
            a.Fast(3000);
            Assert.True(PlayerCombat.Where(a.World, a.Hero).X > at + 1, "o embalo o leva");
            return 100 - a.Hero.Health;
        }
        double slow = Harm(10), quick = Harm(30);
        Assert.True(quick > slow && quick > 0, $"{slow} e {quick}");
    }

    [Fact]
    public void Who_is_exhausted_runs_less_pays_more_and_is_told_why()
    {
        var tired = Own with { WeakSleep = 30, SleepShare = 0.25 };
        (double Mps, double Left, HighSpeed.Hold? Hold) Of(double sleep, FastBodyRules rules)
        {
            var a = Arena(Pace(24), rules);
            a.Hero.SetBuiltinNeedAtMs("sleep", sleep, a.World.CurrentDate.TotalMilliseconds);
            Walk(a, 1000, 0);
            return (HighSpeed.MpsOf(a.World, a.Hero), HighSpeed.LeftSeconds(a.World, a.Hero) ?? 0, HighSpeed.HoldOf(a.World, a.Hero));
        }
        var (rested, worn) = (Of(90, tired), Of(15, tired));
        Assert.Null(rested.Hold);
        Assert.Equal("tired", worn.Hold?.Why);
        Assert.InRange(worn.Mps, rested.Mps * 0.4, rested.Mps * 0.75);
        var without = Of(15, Own); // sem o dado, só o passo de sempre sente o sono
        Assert.Null(without.Hold);
        Assert.True(worn.Mps < without.Mps * 0.75, $"{worn} {without}");
        double fresh = rested.Left * rested.Mps, near = worn.Left * worn.Mps, free = without.Left * without.Mps; // mais devagar dura mais tempo; o cansaço corta até onde ele chega
        Assert.True(near < fresh * 0.95 && near < free * 0.75, $"{near} m exausto, {fresh} m descansado, {free} m exausto sem o dado");
        double Slept(FastBodyRules rules)
        {
            var a = Arena(Pace(24), rules);
            long now = a.World.CurrentDate.TotalMilliseconds;
            a.Hero.SetBuiltinNeedAtMs("sleep", 90, now);
            HighSpeed.Exert(a.World, a.Ctx, a.Hero, 24, 2000);
            return 90 - a.Hero.SleepNeed.ValueAtMs(now);
        }
        Assert.Equal(0, Slept(Own), 6);
        Assert.True(Slept(tired) > 0.1);
    }

    [Fact]
    public void The_npc_weighs_hunger_distance_and_risk_before_running()
    {
        double Plan(double hunger, double meters)
        {
            var a = Arena(Pace(200), Own with { PaceCost = 1900 }, player: false);
            a.Hero.SetBuiltinNeedAtMs("hunger", hunger, a.World.CurrentDate.TotalMilliseconds);
            return HighSpeed.PlanMps(a.World, a.Hero, PowerMobility.SprintOf(a.World, a.Hero)?.Mps ?? 0, meters);
        }
        double near = Plan(95, 30), far = Plan(95, 300), hopeless = Plan(95, 400_000);
        Assert.True(near > far && far > hopeless, $"{near} {far} {hopeless}");
        Assert.True(far > Plan(45, 300), "com fome ele escolhe menos");
        Assert.Equal(0, hopeless); // vai como qualquer pessoa
    }

    [Fact]
    public void An_npc_that_faints_on_the_way_falls_by_the_same_rule()
    {
        var a = Arena(Pace(20), Own, player: false);
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Hero.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Travel, now);
        a.Hero.SetTravelLeg(new CellCoord(at.X + 30, at.Y), now + 2500);
        Assert.InRange(HighSpeed.MpsOf(a.World, a.Hero), 15, 20);
        HighSpeed.OnTrip(a.World, a.Ctx, a.Hero, now + 1, "cai"); // outra ida: não vale mais
        Assert.False(Impacts.Down(a.World, a.Hero));
        HighSpeed.OnTrip(a.World, a.Ctx, a.Hero, now, "cai");
        Assert.True(Impacts.Down(a.World, a.Hero) || !a.Hero.IsAlive);
        Assert.Equal(HighSpeed.Slipped, a.Hero.Combat!.Thrown!.Cause);
        Assert.True(a.Hero.Health < 100);
    }

    /// <summary>#1361: na partida a viagem ainda não tem perna gravada: onde o corpo está sai da duração, e a duração não pode perguntar onde o corpo está. Sem isso a conta não
    /// acaba e o processo cai.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Leaving_on_a_run_asks_nothing_of_where_the_body_is(bool cold, bool ground)
    {
        var a = Arena(Pace(60), Own with { StiffBelowC = cold ? 200 : null, StiffSpanC = cold ? 400 : 0, TurnM = ground ? 2 : 0 }, player: false);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Hero.SetBuiltinNeedAtMs("hunger", 20, now);
        Assert.True(a.World.FineTime);
        bool leaves = false;
        foreach (var why in new[] { LivingWorld.Domain.Behavior.ActionType.Sleep, LivingWorld.Domain.Behavior.ActionType.Eat, LivingWorld.Domain.Behavior.ActionType.Work })
        {
            a.Hero.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Travel, now);
            a.Hero.SetTravelPurpose(why);
            Assert.Null(a.Hero.TravelLegTo);
            var to = BehaviorDecisionSystem.TravelDestinationFor(a.World, a.Hero, MarketIndex.BuildForTick(a.World));
            leaves |= to is not null && to != a.Hero.CurrentLocation;
            Assert.Equal(a.Hero.CurrentLocation, PlayerGround.PoseOf(a.World, a.Hero));
        }
        Assert.True(leaves, "nenhum motivo o tira do lugar: a duração não foi medida");
    }

    /// <summary>#1361: salvar e reabrir no meio da corrida: o corpo está no mesmo lugar, chega na mesma hora e faz o mesmo caminho até lá.</summary>
    [Fact]
    public void Saving_and_reopening_in_the_middle_of_the_run_keeps_the_place_and_the_arrival()
    {
        var a = Arena(Pace(20), Own with { StiffBelowC = 200, StiffSpanC = 400, TurnM = 2 }, player: false);
        var from = PlayerGround.PoseOf(a.World, a.Hero);
        var to = new CellCoord(from.X + 30, from.Y);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Hero.SetBuiltinNeedAtMs("hunger", 60, now);
        a.Hero.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Travel, now);
        a.Hero.SetTravelLeg(to, now + PowerMobility.TripMs(a.World, a.Hero, from, to));
        a.Fast(1000);
        Assert.Equal(LivingWorld.Domain.Behavior.ActionType.Travel, a.Hero.CurrentAction);
        Assert.NotEqual(from, PlayerGround.PoseOf(a.World, a.Hero));
        Assert.NotEqual(to, PlayerGround.PoseOf(a.World, a.Hero));

        var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        again.TickDeltaMs = a.World.TickDeltaMs; // o passo é de quem roda o mundo, não do save
        var hero = again.FindNpc(a.Hero.Id)!;
        (CellCoord, double, long, long?) Seen(WorldState world, Npc npc) => (PlayerGround.PoseOf(world, npc), HighSpeed.MpsOf(world, npc), npc.TravelLegEndMs,
            BehaviorDecisionSystem.TravelArrivalMs(world, npc, MarketIndex.BuildForTick(world)));
        Assert.Equal(Seen(a.World, a.Hero), Seen(again, hero));
        for (int i = 0; i < 80; i++)
        {
            a.Clock.Tick(a.World, Fine);
            a.Clock.Tick(again, Fine);
            Assert.Equal((a.Hero.CurrentAction, PlayerGround.PoseOf(a.World, a.Hero)), (hero.CurrentAction, PlayerGround.PoseOf(again, hero)));
        }
    }

    /// <summary>#1361: a ida dura o que a saída decidiu: fome, energia ou poder que faltem no caminho não mudam a chegada (o corpo mudaria de lugar).</summary>
    [Fact]
    public void What_happens_on_the_way_does_not_change_how_long_the_trip_takes()
    {
        var a = Arena(Pace(60), Own, player: false);
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        var to = new CellCoord(at.X + 30, at.Y);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Hero.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Travel, now);
        long takes = PowerMobility.TripMs(a.World, a.Hero, at, to);
        a.Hero.SetTravelLeg(to, now + takes);
        a.Hero.SetBuiltinNeedAtMs("hunger", 6, now);
        Assert.Equal(takes, PowerMobility.TripMs(a.World, a.Hero, at, to));
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { WeakenedBy = "algo" } });
        Assert.Null(PowerMobility.SprintOf(a.World, a.Hero));
        Assert.Equal(takes, PowerMobility.TripMs(a.World, a.Hero, at, to));
    }

    [Fact]
    public void Poor_ground_makes_the_stop_longer_and_the_npc_more_careful()
    {
        (double Stop, long Trip) Of(double grip)
        {
            var a = Arena(Pace(20), On(grip));
            var at = PlayerGround.PoseOf(a.World, a.Hero);
            long trip = PowerMobility.TripMs(a.World, a.Hero, at, new CellCoord(at.X + 30, at.Y));
            for (int i = 0; i < 3; i++) { Walk(a, 1000, 0); a.Fast(Fine); }
            double x = PlayerCombat.Where(a.World, a.Hero).X;
            a.Service.Walk(a.World, "alan", 0, 0);
            a.Fast(4000);
            return (PlayerCombat.Where(a.World, a.Hero).X - x, trip);
        }
        var (firm, loose) = (Of(1), Of(0.4));
        Assert.InRange(loose.Stop / firm.Stop, 2, 3);
        Assert.True(loose.Trip > firm.Trip, $"{loose.Trip} e {firm.Trip}");
    }

    [Fact]
    public void The_edge_refuses_what_makes_no_sense()
    {
        static string? Of(FastBodyRules rules) => rules.Validate(impact: true);
        Assert.StartsWith("Players.Fast.TurnM", Of(new() { TurnM = -1 }));
        Assert.StartsWith("Players.Fast.FallDeg", Of(new() { SkidDeg = 90, FallDeg = 80 }));
        Assert.StartsWith("Players.Fast.SkidLoss", Of(new() { SkidLoss = 1 }));
        Assert.StartsWith("Players.Fast.ScrapeShare", Of(new() { ScrapeShare = 2 }));
        Assert.StartsWith("Players.Fast.DayGrip", Of(new() { DayGrip = new() { Mud = 0 } }));
        Assert.StartsWith("Players.Fast.WeakSleep", Of(new() { WeakSleep = 101 }));
        Assert.StartsWith("Players.Fast.StrainPower", Of(new() { StrainPower = 0 }));
        Assert.StartsWith("Players.Fast.PaceCost", Of(new() { PaceCost = -1 }));
        Assert.StartsWith("Players.Fast.StopM", Of(new() { StopM = -1 }));
        Assert.StartsWith("Players.Fast.TerrainGrip", Of(new() { TerrainGrip = new Dictionary<int, double> { [1] = 0 } }));
        Assert.StartsWith("Players.Fast.StiffSpanC", Of(new() { StiffBelowC = 5 }));
        Assert.StartsWith("Players.Fast.StiffBelowC", Of(new() { StiffBelowC = 500, StiffSpanC = 10 }));
        Assert.StartsWith("Players.Fast.CeilingSpread", Of(new() { CeilingSpread = 1 }));
        Assert.StartsWith("Players.Fast.CeilingGain", Of(new() { CeilingGain = -1 }));
        Assert.StartsWith("Players.Fast.Strain", Of(new() { Strain = double.NaN }));
        Assert.Null(Of(Own));
    }

    /// <summary>Quem é rápido por outro poder (o passo inteiro, não a corrida) não perde a corrida a cada passo.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Whoever_is_fast_by_another_power_is_not_held_by_the_brake(bool run)
    {
        var a = Arena(Power("corredor", "\"movement.speed-multiplier:10\"", mode: "Passive"), Own);
        double from = PlayerCombat.Where(a.World, a.Hero).X;
        for (int i = 0; i < 30; i++)
        {
            a.Service.Walk(a.World, "alan", 1000, 0, run);
            a.Fast(Fine);
            Assert.Null(a.Hero.Combat?.Thrown);
        }
        Assert.InRange((PlayerCombat.Where(a.World, a.Hero).X - from) * a.World.Players.CellM, 9, 25);
    }

    [Fact]
    public void Taking_off_forgets_the_speed_of_the_ground()
    {
        var a = Arena(Pace(24), Own);
        Walk(a, 1000, 0);
        a.Fast(200);
        Assert.True(a.Hero.Fine!.Cmps > 0);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { Air = new PowerAir("asas", PowerAir.Flight, now, now, 500, 500) { ClimbMps = 10 } } });
        Walk(a, 1000, 0);
        a.Clock.Tick(a.World, Fine);
        Assert.NotNull(PowerMobility.AirOf(a.World, a.Hero));
        Assert.Null(a.Hero.Fine!.Cmps);
        Assert.Equal(0, a.Hero.Fine.Lean);
    }

    /// <summary>Anda depressa por um poder e corre muito mais por outro: soltar a tecla de correr ainda é uma freada.</summary>
    [Fact]
    public void Letting_go_of_a_much_faster_run_still_slides_to_a_stop()
    {
        var a = Arena(Power("corredor", "\"movement.sprint:260\", \"movement.speed-multiplier:5\"", mode: "Passive"), Own);
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 1).IsSuccess);
        for (int i = 0; i < 4; i++)
        {
            Walk(a, 1000, 0);
            a.Clock.Tick(a.World, 1);
        }
        Assert.True(HighSpeed.MpsOf(a.World, a.Hero) > 150);
        a.Service.Walk(a.World, "alan", 1000, 0, run: false);
        Assert.Equal("freada", a.Hero.Combat?.Thrown?.Cause);
    }

    /// <summary>Entrou no gelo já derrapando e vira para o outro lado: é o que salva, não o que derruba.</summary>
    [Fact]
    public void Steering_back_on_ice_does_not_knock_the_runner_down()
    {
        PowerArena OnIce(double then)
        {
            var a = Arena(Pace(260), On(1));
            Assert.True(a.Service.SetTickDelta(a.World, "admin", 1).IsSuccess);
            Aim(a, 0);
            for (int i = 0; i < 3; i++) a.Clock.Tick(a.World, 1);
            Aim(a, 90);
            Assert.Null(a.Hero.Combat?.Thrown);
            a.World.UsePlayers(a.World.Players with { Fast = On(0.3) });
            Aim(a, then);
            return a;
        }
        Assert.Null(OnIce(80).Hero.Combat?.Thrown);
        Assert.NotNull(OnIce(100).Hero.Combat?.Thrown);
    }

    /// <summary>A curva tem lado: virar de volta desfaz o que o embalo ainda não fez, e só quem insiste no mesmo lado cai.</summary>
    [Fact]
    public void Zigzagging_is_not_one_long_curve()
    {
        var a = Arena(Pace(260), On(1));
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 1).IsSuccess);
        Aim(a, 0);
        for (int i = 0; i < 3; i++) a.Clock.Tick(a.World, 1);
        for (int i = 0; i < 8; i++)
        {
            Aim(a, i % 2 == 0 ? 50 : -39); // 89 graus para cada lado
            Assert.Null(a.Hero.Combat?.Thrown);
        }
        var same = Curve(260, 1, 178, 2, stepMs: 1);
        Assert.True(same.Fell);
    }

    /// <summary>Uma faixa sem prédio até a borda leste do mapa; o corredor a <paramref name="cells"/> células dela.</summary>
    private static PowerArena ToTheEdge(int mps, int cells, FastBodyRules? rules = null)
    {
        var a = Arena(Pace(mps), rules ?? Own);
        int far = a.World.Map.Width - 1;
        int row = Enumerable.Range(2, a.World.Map.Height - 4).First(y => Enumerable.Range(0, cells + 1).All(i =>
            Enumerable.Range(-1, 3).All(d => PlayerGround.BuildingIdAt(a.World, new CellCoord(far - i, y + d)) is null
                && a.World.Map.TryGetCell(new CellCoord(far - i, y + d), out var ground) && !ground.HasWater)));
        var start = new CellCoord(far - cells, row);
        a.ClearOutdoors(start, 400);
        Place(a.World, a.Hero, start);
        a.Hero.SetHealth(100);
        a.Hero.SetFine(null);
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 5).IsSuccess);
        return a;
    }

    /// <summary>#1361: soltou a tecla perto do fim do mapa: a freada o leva até a borda e acaba ali, sem batida.</summary>
    [Fact]
    public void Braking_past_the_end_of_the_map_does_not_wound()
    {
        var a = ToTheEdge(100, 12);
        for (int i = 0; i < 400 && PlayerCombat.Where(a.World, a.Hero).X < a.World.Map.Width - 5; i++) { Walk(a, 1000, 0); a.Clock.Tick(a.World, 5); }
        a.Service.Walk(a.World, "alan", 0, 0);
        Assert.Equal("freada", a.Hero.Combat?.Thrown?.Cause);
        a.Fast(3000);
        Assert.True(PlayerCombat.Where(a.World, a.Hero).X > a.World.Map.Width - 2, $"{PlayerCombat.Where(a.World, a.Hero).X}");
        Assert.Equal(100, a.Hero.Health);
        Assert.False(Impacts.Down(a.World, a.Hero));
    }

    /// <summary>#1361: o fim do mapa não é parede: quem chega nele correndo para, inteiro, e pode voltar.</summary>
    [Theory]
    [InlineData(30, 1000, 0)]
    [InlineData(47, 1000, 0)]
    [InlineData(100, 1000, 0)]
    [InlineData(100, 990, 140)]
    public void The_end_of_the_map_stops_the_runner_without_a_blow(int mps, int dx, int dy)
    {
        var a = ToTheEdge(mps, 12);
        for (int i = 0; i < 400; i++) { Walk(a, dx, dy); a.Clock.Tick(a.World, 5); }
        Assert.True(PlayerCombat.Where(a.World, a.Hero).X > a.World.Map.Width - 1, $"{PlayerCombat.Where(a.World, a.Hero).X}");
        Assert.Equal(100, a.Hero.Health);
        Assert.False(Impacts.Down(a.World, a.Hero));
        Walk(a, -1000, 0);
        for (int i = 0; i < 40; i++) { Walk(a, -1000, 0); a.Clock.Tick(a.World, 5); }
        Assert.True(PlayerCombat.Where(a.World, a.Hero).X < a.World.Map.Width - 1.5);
    }

    /// <summary>#1361: nem quem chega freando ou caído bate na borda.</summary>
    [Fact]
    public void Who_slides_into_the_end_of_the_map_is_not_hurt_by_it()
    {
        var braking = ToTheEdge(100, 3);
        HighSpeed.Stop(braking.World, braking.Ctx, braking.Hero, 1, 0, 100);
        braking.Fast(3000);
        Assert.Equal(100, braking.Hero.Health);
        double Fallen(int cells)
        {
            var a = ToTheEdge(47, cells);
            HighSpeed.Slip(a.World, a.Ctx, a.Hero, 1, 0, 47);
            a.Fast(9000);
            return 100 - a.Hero.Health;
        }
        Assert.Equal(Fallen(30), Fallen(2)); // o que feriu foi a queda, igual longe ou perto da borda
    }

    /// <summary>#1361: bater correndo não é cair: quem perdeu o corpo lê do que foi.</summary>
    [Fact]
    public void Who_dies_against_a_wall_died_of_the_crash()
    {
        var a = ToTheEdge(260, 30);
        a.Hero.SetHealth(5);
        HighSpeed.Hit(a.World, a.Ctx, a.Hero, 1, 0, 260);
        a.Fast(9000);
        Assert.False(a.Hero.IsAlive);
        Assert.Equal(("batida", "morreu de uma batida"), BodyPeril.CauseOf(a.World, a.Hero));
    }

    /// <summary>#1361: perder a força em plena corrida derruba e fere conforme a velocidade; em chão aberto, sem nada em que bater, 47 m/s não matam quem está inteiro.</summary>
    [Fact]
    public void Falling_in_the_open_hurts_by_the_speed_and_a_death_has_its_cause()
    {
        double Lost(int mps, int health = 100)
        {
            var a = ToTheEdge(mps, 30);
            a.Hero.SetHealth(health);
            HighSpeed.Slip(a.World, a.Ctx, a.Hero, 1, 0, mps);
            Assert.Equal(HighSpeed.Slipped, a.Hero.Combat!.Thrown!.Cause);
            a.Fast(9000);
            if (!a.Hero.IsAlive) Assert.Equal(("queda", "morreu de uma queda"), BodyPeril.CauseOf(a.World, a.Hero));
            return a.Hero.IsAlive ? health - a.Hero.Health : double.PositiveInfinity;
        }
        double[] lost = [Lost(30), Lost(47), Lost(100), Lost(260)];
        Assert.InRange(lost[0], 8, 25);
        Assert.InRange(lost[1], 25, 45);
        Assert.InRange(lost[2], 40, 65);
        Assert.InRange(lost[3], 66, 99);
        Assert.Equal(double.PositiveInfinity, Lost(47, 30)); // já ferido, pode morrer
    }

    /// <summary>#1361: quem corre nunca se vê mais devagar por ir mais depressa: a velocidade na tela (a dele vezes a escala do mundo) sobe sem parar, do passo de qualquer
    /// pessoa ao dobro do teto, também com o dado mal feito de quem cria um poder.</summary>
    [Theory]
    [InlineData("time.scale:12:70", "time.scale:24:46", "time.scale:240:7")]
    [InlineData("time.scale:12:50", "time.scale:24:20", "time.scale:240:2")] // em cada degrau ele se veria mais devagar
    [InlineData("time.scale:20:1", "time.scale:30:90", "time.scale:40:1")] // o mundo quase para e volta a andar
    [InlineData("time.scale:1:1", "time.scale:2:99", "time.scale:9:1")] // antes de correr
    [InlineData("time.scale:100:1")]
    [InlineData("time.scale:8:1", "time.scale:8.5:1", "time.scale:9:1", "time.scale:300:1")]
    [InlineData("time.scale:240:7", "time.scale:12:70", "time.scale:12:3", "time.scale:24:46")] // fora de ordem e repetido
    public void Going_faster_never_looks_slower(params string[] steps)
    {
        var a = Arena(Pace(260, ", " + string.Join(", ", steps.Select(s => $"\"{s}\""))), Own);
        double run = a.World.Players.RunMaxMps, seen = 0, share = 100;
        for (double mps = 0; mps <= 520; mps += 0.25)
        {
            double scale = HighSpeed.ScaleAt(a.World, a.Hero, mps);
            Assert.InRange(scale, 0.5, 100);
            Assert.True(mps * scale / 100 >= seen - 1e-9, $"a {mps} m/s ele se vê a {mps * scale / 100:0.00} m/s; antes, a {seen:0.00}");
            if (mps <= run) Assert.Equal(100, scale);
            else Assert.True(share / scale < 1.4, $"o mundo dá um salto a {mps} m/s: de {share} a {scale}%");
            (seen, share) = (mps * scale / 100, scale);
        }
        Assert.True(seen > run * 1.02);
    }

    /// <summary>De volta à célula <paramref name="to"/> no meio da corrida: a pista acaba, a velocidade e o rumo do corpo não.</summary>
    internal static void Back(LivingWorld.Simulation.Core.WorldState world, Npc npc, CellCoord to)
    {
        var pose = npc.Fine;
        Place(world, npc, to);
        if (pose is not null) npc.SetFine(pose with { X = to.X * FinePose.PerCell + 500, Y = to.Y * FinePose.PerCell + 500 });
    }

    private static readonly FastBodyRules Eager = Own with { RampS = 0.15, SkidDeg = 0 };

    /// <summary>#1361: a arrancada é uma curva: a cada instante ele vai mais depressa que no anterior, sem salto e sem pausa, na velocidade que for o relógio; o corpo treinado
    /// chega antes.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(10)]
    public void The_start_of_the_run_is_a_curve_without_a_stop(int stepMs)
    {
        (double Ms, double Top) Starts(int mastery)
        {
            var a = Arena(Pace(100, ", \"time.scale:12:70\", \"time.scale:24:46\", \"time.scale:240:7\""), Eager);
            Master(a, mastery);
            Assert.True(a.Service.SetTickDelta(a.World, "admin", stepMs).IsSuccess);
            double top = PlayerWalk.LegsNow(a.World, a.Hero, PlayerWalk.FineOf(a.World, a.Hero, a.World.CurrentDate.TotalMilliseconds) with { HeadingX = 1000, Run = true }), last = a.World.Players.RunMaxMps, seen = last;
            Walk(a, 1000, 0);
            for (int i = 1; i < 2000; i++)
            {
                a.Clock.Tick(a.World, stepMs);
                a.Hero.SetBuiltinNeedAtMs("hunger", 100, a.World.CurrentDate.TotalMilliseconds); // o teto não baixa no meio: aqui só a arrancada
                double mps = HighSpeed.MpsOf(a.World, a.Hero), shown = mps * HighSpeed.ScaleAt(a.World, a.Hero, mps) / 100;
                Assert.True(mps >= last * 0.999 && shown >= seen * 0.999, // o chão de cada célula muda o passo num fio de cabelo
                     $"passo {i}: de {last} a {mps} m/s, na tela de {seen} a {shown}");
                Assert.True(mps <= last * (1 + stepMs / 60.0) + 0.02, $"salto de {last} a {mps} m/s em {stepMs} ms");
                (last, seen) = (mps, shown);
                if (mps >= top * 0.99) return (i * stepMs, top);
                Walk(a, 1000, 0);
            }
            throw new InvalidOperationException("nunca chegou ao teto");
        }
        var (ms, top) = Starts(0);
        Assert.InRange(ms, 0.8 * 150 * Math.Log(top / 7.3), 1.25 * 150 * Math.Log(top / 7.3));
        var (masterMs, masterTop) = Starts(100_000);
        Assert.True(masterTop > top * 1.4 && masterMs < ms, $"{ms} ms até {top}; treinado, {masterMs} até {masterTop}");
    }

    /// <summary>#1361: a mesma arrancada para o NPC: a ida dele dura o tempo de ganhar velocidade.</summary>
    [Fact]
    public void Who_travels_alone_also_takes_time_to_gain_speed()
    {
        long Trip(double ramp, int cells)
        {
            var a = Arena(Pace(100), Own with { RampS = ramp }, player: false);
            var at = PlayerGround.PoseOf(a.World, a.Hero);
            return PowerMobility.TripMs(a.World, a.Hero, at, new CellCoord(at.X + cells, at.Y));
        }
        Assert.InRange(Trip(3, 36) - Trip(0, 36), 1000, 6000);
        Assert.True(Trip(3, 36) > Trip(3, 12));
        Assert.True(Trip(3, 36) < 36 * 1500 / 7.3); // ainda antes de quem só corre
    }

    /// <summary>#1361: duas corridas no corpo: a que gasta energia vale enquanto ela dura; acabou, ele perde velocidade aos poucos até a outra e fica nela, sem freada, sem
    /// tombo e sem tentar de novo a cada gota de energia que volta.</summary>
    [Fact]
    public void Out_of_energy_he_eases_down_to_the_run_that_is_free()
    {
        const string Tired = "{\"Id\": \"corredor\", \"Source\": \"x\", \"Effects\": [\"movement.sprint:28\", \"movement.sprint:100:50\"], \"Mode\": \"Passive\", \"Reliability\": \"Guaranteed\", "
            + "\"Energy\": {\"Max\": 60, \"Regen\": [\"base:400\"]}}";
        var a = Arena(Tired, Eager with { CeilingSpread = 0, CeilingGain = 0, Strain = 0 });
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 5).IsSuccess);
        var start = PlayerGround.PoseOf(a.World, a.Hero);
        double top = 0, last = 0;
        bool falling = false;
        for (int i = 0; i < 700; i++)
        {
            if (i % 40 == 0) Back(a.World, a.Hero, start); // a pista acaba logo: volta ao começo, com o corpo como está
            Walk(a, 1000, 0);
            a.Clock.Tick(a.World, 5);
            Assert.Null(a.Hero.Combat?.Thrown);
            double mps = HighSpeed.MpsOf(a.World, a.Hero);
            if (mps < top * 0.95) falling = true;
            if (falling) Assert.True(mps <= last * 1.001, $"passo {i}: voltou a acelerar, de {last} a {mps} m/s, com {PowerEnergy.NowMilli(a.World, a.State)} de energia");
            (top, last) = (Math.Max(top, mps), mps);
        }
        Assert.InRange(top, 95, 100.1);
        Assert.InRange(last, 27, 28.1);
        Assert.Equal("energy", HighSpeed.HoldOf(a.World, a.Hero)?.Why); // e a tela diz por quê
    }

    private static void Fly(PowerArena a, bool flying)
    {
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { Air = flying ? new PowerAir("corredor", PowerAir.Flight, now, now, 5000, 5000) : null } });
    }

    /// <summary>#1361: quem voa segurando a corrida ganha velocidade na mesma curva do chão, a energia de saída é pedida uma vez só e, quando ela acaba, ele desce aos poucos até o voo que
    /// ainda paga. Com a energia voltando depressa (ao sol) ele pode tentar de novo, mas nunca salta de uma velocidade para outra.</summary>
    [Theory]
    [InlineData(400)]
    [InlineData(40_000)]
    public void Flying_at_a_run_gains_and_loses_speed_without_a_jump(int regen)
    {
        string power = "{\"Id\": \"corredor\", \"Source\": \"x\", \"Effects\": [\"movement.sprint:28\", \"movement.sprint:100:50\", \"time.scale:12:70\", \"time.scale:240:7\"], "
            + $"\"Mode\": \"Passive\", \"Reliability\": \"Guaranteed\", \"Energy\": {{\"Max\": 60, \"Regen\": [\"base:{regen}\"]}}}}";
        var a = Arena(power, Eager with { CeilingSpread = 0, CeilingGain = 0, Strain = 0 });
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 5).IsSuccess);
        Fly(a, true);
        var start = PlayerGround.PoseOf(a.World, a.Hero);
        double top = 0, last = 0, seen = 0, low = double.MaxValue;
        for (int i = 0; i < 900; i++)
        {
            if (i % 40 == 0) Back(a.World, a.Hero, start);
            Walk(a, 1000, 0);
            a.Clock.Tick(a.World, 5);
            Assert.NotNull(PowerMobility.AirOf(a.World, a.Hero));
            double mps = HighSpeed.MpsOf(a.World, a.Hero), shown = mps * HighSpeed.ScaleAt(a.World, a.Hero, mps) / 100;
            if (last > 0) Assert.True(mps <= last * 1.06 + 0.02 && mps >= last / 1.06 - 0.02 && shown >= seen / 1.06 - 0.02, $"passo {i}: de {last} a {mps} m/s, na tela de {seen} a {shown}");
            (top, last, seen) = (Math.Max(top, mps), mps, shown);
            if (top > 95) low = Math.Min(low, mps);
        }
        Assert.InRange(top, 95, 100.1);
        if (regen > 1000) return;
        Assert.InRange(low, 27, 28.1);
        Assert.InRange(last, 27, 28.1);
    }

    /// <summary>#1361: decolar e pousar correndo não muda a velocidade, e soltar a corrida no ar é uma descida, não um corte.</summary>
    [Fact]
    public void Taking_off_and_landing_keep_the_speed_and_letting_go_in_the_air_eases_it()
    {
        var a = Arena(Pace(100), Eager with { CeilingSpread = 0, CeilingGain = 0, Strain = 0 });
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 5).IsSuccess);
        var start = PlayerGround.PoseOf(a.World, a.Hero);
        double Step(int i, bool run)
        {
            if (i % 40 == 0) Back(a.World, a.Hero, start);
            Assert.True(a.Service.Walk(a.World, "alan", 1000, 0, run).IsSuccess);
            a.Clock.Tick(a.World, 5);
            Assert.Null(a.Hero.Combat?.Thrown);
            return HighSpeed.MpsOf(a.World, a.Hero);
        }
        double last = a.World.Players.RunMaxMps;
        for (int i = 0; i < 240; i++)
        {
            if (i is 40 or 160) Fly(a, true); // decola no meio da arrancada, e de novo já no teto
            if (i is 110) Fly(a, false);
            double mps = Step(i, true);
            Assert.True(mps >= last * 0.98 && mps <= last * 1.06, $"passo {i}: de {last} a {mps} m/s");
            last = mps;
        }
        Assert.InRange(last, 99, 100.1);
        for (int i = 240; i < 480; i++)
        {
            double mps = Step(i, false);
            Assert.True(mps <= last * 1.001 && mps >= last / 1.06, $"passo {i}: de {last} a {mps} m/s");
            last = mps;
        }
        Assert.InRange(last, 0.5, a.World.Players.RunMaxMps); // o voo de quem não corre
    }

    /// <summary>#1361: a derrapagem tira da velocidade a que a arrancada chegou, uma vez só: não depende do tamanho do passo nem se soma a si mesma.</summary>
    [Fact]
    public void The_skid_is_taken_once_from_the_speed_the_start_reached()
    {
        double After(int stepMs)
        {
            var a = Arena(Pace(60), Eager with { CeilingSpread = 0, CeilingGain = 0, Strain = 0, TurnM = 1000 });
            Assert.True(a.Service.SetTickDelta(a.World, "admin", stepMs).IsSuccess);
            Walk(a, 1000, 0);
            a.Hero.SetFine(a.Hero.Fine! with { Cmps = 6000, Lean = 600 }); // no teto, com uma curva por segurar
            for (int ms = 0; ms < 200; ms += stepMs)
            {
                a.Clock.Tick(a.World, stepMs);
                a.Hero.SetFine(a.Hero.Fine! with { Lean = 600 }); // a mesma curva o tempo todo: aqui só a velocidade
            }
            Assert.InRange(a.Hero.Fine!.Cmps!.Value, 5700, 6001);
            return HighSpeed.MpsOf(a.World, a.Hero);
        }
        double fine = After(2), coarse = After(20);
        Assert.True(fine < 57, $"{fine}"); // derrapa
        Assert.InRange(fine, coarse * 0.98, coarse * 1.02);
    }

    /// <summary>#1361: num passo de 1 ms uma arrancada lenta também sai do lugar.</summary>
    [Fact]
    public void A_slow_start_still_moves_with_the_shortest_step()
    {
        var a = Arena(Pace(60), Own with { RampS = 10 });
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 1).IsSuccess);
        for (int i = 0; i < 200; i++)
        {
            Walk(a, 1000, 0);
            a.Clock.Tick(a.World, 1);
        }
        Assert.True(HighSpeed.MpsOf(a.World, a.Hero) > a.World.Players.RunMaxMps + 1, $"{HighSpeed.MpsOf(a.World, a.Hero)}");
        Assert.NotNull(new FastBodyRules { RampS = 11 }.Validate(true));
    }

    /// <summary>#1361: a ida só sai pela corrida que a energia paga até o fim, com a arrancada na conta.</summary>
    [Fact]
    public void The_energy_of_the_trip_counts_the_start()
    {
        const int cells = 36;
        var a = Arena("{\"Id\": \"corredor\", \"Source\": \"x\", \"Effects\": [\"movement.sprint:100:50\"], \"Mode\": \"Passive\", \"Reliability\": \"Guaranteed\", \"Energy\": {\"Max\": 200, \"Regen\": [\"base:1\"]}}",
            Own with { RampS = 1, CeilingSpread = 0, CeilingGain = 0, Strain = 0 }, player: false);
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        long Trip(int energyMilli)
        {
            a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { EnergyMilli = energyMilli, EnergyAtMs = a.World.CurrentDate.TotalMilliseconds } });
            return PowerMobility.TripMs(a.World, a.Hero, at, new CellCoord(at.X + cells, at.Y));
        }
        long fast = Trip(200_000);
        Assert.True(fast * 50 > 40_000, $"{fast}"); // sem a arrancada, a conta daria 27 de energia
        Assert.Equal(fast, Trip((int)fast * 50 + 100));
        Assert.True(Trip((int)fast * 50 - 100) > fast);
    }
}
