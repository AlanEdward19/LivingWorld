using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1456: a supervelocidade segurada desacelera o mundo, e o corpo na tela segue no ritmo de uma pessoa; só o campo aberto a mostra, e só soltar a tecla a desliga.</summary>
public class KeptSpeed1456Tests(ITestOutputHelper output)
{
    /// <summary>Um comando e o tempo de mundo que o ritmo do jogo daria a <paramref name="realMs"/> de tela.</summary>
    private static void Play(WorldState world, WorldClock clock, PlayerService service, int dx, int dy, bool run, int? pace, int realMs = 50, bool push = false)
    {
        service.Walk(world, "alan", dx, dy, run, 0, pace, push);
        Pass(world, clock, service, realMs);
    }

    private static void Pass(WorldState world, WorldClock clock, PlayerService service, int realMs)
    {
        int step = Math.Max(1, (int)Math.Round(realMs * HighSpeed.ScalePercent(world) / 100));
        while (!WorldMillis.IsValidTickDelta(step)) step--;
        service.SetTickDelta(world, "admin", step);
        clock.Tick(world, step);
    }

    private static double Seen(WorldState world, Npc npc) => HighSpeed.MpsOf(world, npc) * HighSpeed.ScalePercent(world) / 100;

    [Fact]
    public void Standing_still_it_slows_the_world_costs_breath_and_only_letting_go_of_the_key_ends_it()
    {
        var (a, start) = SeenInTime1441Tests.Arena(breath: true);
        Raise(a, new CellCoord(start.X + 4, start.Y - 8), 3, 3, 1);
        Assert.Equal(100, HighSpeed.ScalePercent(a.World));
        Assert.True(a.Service.Walk(a.World, "alan", 0, 0, true, pace: 40).IsSuccess);
        Assert.InRange(HighSpeed.ScalePercent(a.World), 0.5, 8); // dois toques, parado: já no primeiro instante, sem um passo
        for (int i = 0; i < 40; i++) Play(a.World, a.Clock, a.Service, 0, 0, true, 100);
        double still = HighSpeed.ScalePercent(a.World);
        output.WriteLine($"parado: {still:0.0}%, segura {HighSpeed.KeptMps(a.World, a.Hero):0} m/s, fôlego {PowerBreath.Share(a.World, a.Hero):0.000}");
        Assert.InRange(still, 0.5, 8);
        Assert.InRange(PowerBreath.Share(a.World, a.Hero)!.Value, 0.5, 0.9999);
        Play(a.World, a.Clock, a.Service, 0, 0, true, 30);
        Assert.Equal(still, HighSpeed.ScalePercent(a.World), 1); // a roda muda só a velocidade dele
        Play(a.World, a.Clock, a.Service, 0, 0, false, null);
        Assert.Equal(100, HighSpeed.ScalePercent(a.World));
        Assert.Null(a.Hero.Fine!.Hold);
    }

    /// <summary>Encostado numa cerca, num banco ou num poste, a tela manda «quero ir, mas estou seguro» com a tecla apertada: o mundo continua devagar.</summary>
    [Fact]
    public void Leaning_on_something_with_the_key_held_keeps_the_world_slow()
    {
        var (a, start) = SeenInTime1441Tests.Arena();
        Raise(a, new CellCoord(start.X + 4, start.Y - 8), 3, 3, 1);
        for (int i = 0; i < 10; i++) Play(a.World, a.Clock, a.Service, 0, 0, true, 100);
        double slow = HighSpeed.ScalePercent(a.World);
        Assert.InRange(slow, 0.5, 8);
        for (int i = 0; i < 40; i++)
        {
            Play(a.World, a.Clock, a.Service, 1000, 0, true, 100, push: true);
            Assert.InRange(HighSpeed.ScalePercent(a.World), slow * 0.7, slow * 1.4);
        }
        Play(a.World, a.Clock, a.Service, 1000, 0, false, null, push: true);
        Assert.Equal(100, HighSpeed.ScalePercent(a.World));
    }

    /// <summary>Parado e encostado, sem espaço para tomar velocidade, forçar o corpo de viés contra a parede só o faz raspar nela: o que já raspou não conta como embalo de uma batida.</summary>
    [Theory]
    [InlineData(-310, -950)]
    [InlineData(310, -950)]
    [InlineData(0, -1000)]
    public void Forcing_the_body_against_what_he_already_leans_on_is_not_a_crash(int dx, int dy)
    {
        var (a, start) = SeenInTime1441Tests.Arena();
        Raise(a, new CellCoord(start.X - 5, start.Y - 3), 11, 3, 1); // a parede começa na célula logo ao norte dele
        for (int i = 0; i < 200; i++) Play(a.World, a.Clock, a.Service, 0, -1000, false, null); // chega andando e encosta
        for (int i = 0; i < 10; i++) Play(a.World, a.Clock, a.Service, 0, 0, true, 130);
        int health = a.Hero.Health;
        for (int i = 0; i < 20 && Math.Abs(a.Hero.Fine!.CellX - start.X) < 4; i++) Play(a.World, a.Clock, a.Service, dx, dy, true, 130);
        output.WriteLine($"vivo {a.Hero.IsAlive}, saúde {health} → {a.Hero.Health}, {a.Hero.Combat?.Thrown?.Cause}, em {a.Hero.Fine!.CellX - start.X}");
        Assert.True(a.Hero.IsAlive);
        Assert.Equal(health, a.Hero.Health);
        Assert.Null(a.Hero.Combat?.Thrown);
    }

    /// <summary>E quem vem de longe além do limite continua a bater.</summary>
    [Fact]
    public void Beyond_the_limit_a_wall_at_the_end_of_the_run_still_hurts()
    {
        var (a, start) = SeenInTime1441Tests.Arena();
        Raise(a, new CellCoord(start.X - 5, start.Y - 15), 11, 3, 1);
        int health = a.Hero.Health;
        for (int i = 0; i < 400 && a.Hero.IsAlive && a.Hero.Health == health; i++) Play(a.World, a.Clock, a.Service, -310, -950, true, 130);
        Assert.True(!a.Hero.IsAlive || a.Hero.Health < health);
    }

    /// <summary>Caiu, e a tecla foi solta sem o motor ouvir (caído, ele recusa o comando): de pé, o mundo está no ritmo de todos. Vale também para o jogo salvo no chão e aberto de novo.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void After_a_fall_the_world_is_back_to_normal_and_he_gets_up(bool saved)
    {
        var (a, start) = SeenInTime1441Tests.Arena();
        Raise(a, new CellCoord(start.X + 4, start.Y - 8), 3, 3, 1);
        for (int i = 0; i < 10; i++) Play(a.World, a.Clock, a.Service, 0, 0, true, 100);
        Impacts.Push(a.World, a.Ctx, a.Hero, 0, 1, Impacts.MassKg(a.World, a.Hero) * 9, "golpe", null, defended: false);
        Assert.Equal(ThrownHow.Throw, a.Hero.Combat!.Thrown!.How);
        Play(a.World, a.Clock, a.Service, 0, 0, true, 100);
        Assert.False(a.Service.Walk(a.World, "alan", 0, 0).IsSuccess);
        var (world, hero) = (a.World, a.Hero);
        if (saved)
        {
            world = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
            hero = world.FindNpc(a.Hero.Id)!;
        }
        for (int i = 0; i < 4000 && hero.Combat?.Thrown is not null; i++) a.Clock.Tick(world, 50);
        Assert.Null(hero.Combat?.Thrown);
        Assert.Equal(100, HighSpeed.ScalePercent(world));
        Assert.Null(hero.Fine!.Hold);
        Play(world, a.Clock, a.Service, 0, 0, true, 100);
        Assert.InRange(HighSpeed.ScalePercent(world), 0.5, 8); // a tecla ainda apertada volta a valer
    }

    /// <summary>A notícia de quem joga parou de chegar (a janela fechou, o jogo foi salvo na freada): o mundo não fica devagar por minutos de tela.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Without_news_from_the_player_the_world_goes_back_to_normal_in_a_few_seconds_of_screen(bool braking)
    {
        var (a, start) = SeenInTime1441Tests.Arena();
        Raise(a, new CellCoord(start.X + 8, start.Y - 7), 4, 4, 1);
        for (int i = 0; i < 20; i++) Play(a.World, a.Clock, a.Service, braking ? 1000 : 0, 0, true, 100);
        Play(a.World, a.Clock, a.Service, 0, 0, true, 100);
        Assert.Equal(braking, Impacts.Down(a.World, a.Hero));
        double screen = 0;
        for (; screen < 60 && HighSpeed.ScalePercent(a.World) < 100; screen += 0.05) Pass(a.World, a.Clock, a.Service, 50);
        output.WriteLine($"freando {braking}: {screen:0.0} s de tela até o mundo voltar");
        Assert.InRange(screen, 0.5, 8);
        Assert.Null(a.Hero.Fine!.Hold);
    }

    /// <summary>O dono: o mundo sempre no mais devagar que o velocista consegue, e a roda é só o quanto ele anda. Vale entre as casas e no campo.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_world_is_always_as_slow_as_he_can_make_it_and_the_wheel_is_only_his_own_speed(bool town)
    {
        var (a, start) = SeenInTime1441Tests.Arena();
        if (town) Raise(a, new CellCoord(start.X + 8, start.Y - 7), 4, 4, 1);
        double top = PowerMobility.SprintOf(a.World, a.Hero)!.Value.Mps, slowest = HighSpeed.ScaleAt(a.World, a.Hero, top), last = 0;
        foreach (int pace in new[] { 10, 30, 60, 100 })
        {
            Place(a.World, a.Hero, start);
            a.Hero.SetFine(new FinePose(start.X * 1000L + 500, start.Y * 1000L + 500, 0, 0, a.World.CurrentDate.TotalMilliseconds));
            for (int i = 0; i < 12; i++)
            {
                Play(a.World, a.Clock, a.Service, i < 2 ? 0 : 1000, 0, true, pace);
                Assert.Equal(slowest, HighSpeed.ScalePercent(a.World), 3);
            }
            double mps = HighSpeed.MpsOf(a.World, a.Hero), seen = Seen(a.World, a.Hero);
            output.WriteLine($"ritmo {pace}: {mps:0} m/s, mundo a {slowest:0.0}%, na tela {seen:0.0} m/s");
            Assert.InRange(seen, Math.Max(1.2, last * 1.3), 25);
            if (pace == 10) Assert.InRange(seen, 1.2, 4); // dá para virar na porta
            if (pace == 100) Assert.InRange(mps, top * 0.98, top * 1.01);
            last = seen;
        }
    }

    /// <summary>O esforço vale na hora, para mais e para menos.</summary>
    [Fact]
    public void A_click_of_the_wheel_counts_in_the_next_step()
    {
        var (a, start) = SeenInTime1441Tests.Arena();
        Raise(a, new CellCoord(start.X + 8, start.Y - 7), 4, 4, 1);
        for (int i = 0; i < 4; i++) Play(a.World, a.Clock, a.Service, 1000, 0, true, 100);
        double fast = HighSpeed.MpsOf(a.World, a.Hero);
        for (int i = 0; i < 2; i++) Play(a.World, a.Clock, a.Service, 1000, 0, true, 20);
        double slow = HighSpeed.MpsOf(a.World, a.Hero);
        Assert.InRange(slow, fast * 0.15, fast * 0.3);
        for (int i = 0; i < 2; i++) Play(a.World, a.Clock, a.Service, 1000, 0, true, 100);
        Assert.InRange(HighSpeed.MpsOf(a.World, a.Hero), fast * 0.98, fast * 1.02);
    }

    /// <summary>O pulo é do relógio do corpo: com o mundo quase parado dura na tela o mesmo que no tempo de todos, e sobe o mesmo.</summary>
    [Fact]
    public void A_jump_lasts_the_same_for_him_with_the_world_slow()
    {
        var (a, _) = SeenInTime1441Tests.Arena();
        (int Air, double Real, double Rise) Jump(bool slow)
        {
            for (int i = 0; i < 3; i++) Play(a.World, a.Clock, a.Service, 0, 0, slow, slow ? 100 : null);
            double rise = PlayerJump.RiseM(a.World, a.Hero);
            long from = a.World.CurrentDate.TotalMilliseconds;
            int air = a.Service.Jump(a.World, "alan").Value;
            return (air, (a.Hero.JumpUntilMs - from) * 100 / HighSpeed.ScalePercent(a.World), rise);
        }
        var usual = Jump(false);
        while (a.World.CurrentDate.TotalMilliseconds <= a.Hero.JumpUntilMs) Play(a.World, a.Clock, a.Service, 0, 0, false, null);
        var slow = Jump(true);
        output.WriteLine($"normal {usual}, devagar {slow}");
        Assert.Equal(usual.Air, slow.Air);
        Assert.Equal(usual.Rise, slow.Rise, 3);
        Assert.InRange(slow.Real / usual.Real, 0.95, 1.05);
    }

    /// <summary>Voando, sobe no relógio de quem voa: com o mundo devagar leva os mesmos segundos de tela, e apagar o poder no meio não o joga para cima.</summary>
    [Fact]
    public void Flying_up_takes_the_same_for_him_with_the_world_slow()
    {
        double[] Climb(bool slow, bool lets = false)
        {
            var (a, _) = SeenInTime1441Tests.Arena();
            for (int i = 0; i < 3; i++) Play(a.World, a.Clock, a.Service, 0, 0, slow, slow ? 100 : null);
            PowerMobility.Begin(a.World, a.Ctx, a.Hero, PowerMobility.PlanAscent(a.World, a.Hero, "corredor", new PowerAscend(60, 10, 0), 30).Value);
            var heights = new double[30];
            for (int i = 0; i < 30; i++)
            {
                bool on = slow && !(lets && i > 10);
                Play(a.World, a.Clock, a.Service, 0, 0, on, on ? 100 : null);
                heights[i] = PowerMobility.HeightM(a.World, a.Hero);
                if (on) Assert.InRange(HighSpeed.ScalePercent(a.World), 0.5, 8); // voando, o mundo continua no mais devagar
            }
            return heights;
        }
        double[] usual = Climb(false), slowly = Climb(true), lets = Climb(true, lets: true);
        output.WriteLine($"1 s: normal {usual[19]:0.0} m, devagar {slowly[19]:0.0} m; 1,5 s: {usual[29]:0.0}, {slowly[29]:0.0}, soltando no meio {lets[29]:0.0}");
        Assert.InRange(slowly[19], usual[19] * 0.85, usual[19] * 1.2);
        Assert.InRange(slowly[29], usual[29] * 0.85, usual[29] * 1.2);
        for (int i = 1; i < 30; i++) Assert.InRange(lets[i] - lets[i - 1], 0, 1.3); // 10 m/s: meio metro a cada 50 ms de tela
    }

    /// <summary>Voando com a supervelocidade acesa, a roda muda a velocidade dele igual a correndo, e nunca a lentidão do mundo; parado no ar, a pose já diz a do próximo passo.</summary>
    [Theory]
    [InlineData("", 260)]
    [InlineData("\"movement.ascend:60:10:0:400\", ", 400)]
    public void In_the_air_the_wheel_sets_his_speed_and_not_the_worlds(string wings, double top)
    {
        (double Mps, double Scale, double Hover, double? Ceiling) Fly(int pace, bool aloft)
        {
            var a = PowerArena.Of(3, PowerArena.Power("corredor", wings + SeenInTime1441Tests.Quick, mode: wings.Length > 0 ? "Conditional" : "Passive"), "corredor", rules: r => r with { Impact = new BodyImpactRules().ForNewWorld(), Fast = FastBodyRules.NewWorld });
            var start = PlayerGround.PoseOf(a.World, a.Hero);
            a.ClearOutdoors(start, 200);
            a.Fast(50);
            a.Hero.SetHealth(100);
            if (aloft)
            {
                PowerMobility.Begin(a.World, a.Ctx, a.Hero, PowerMobility.PlanAscent(a.World, a.Hero, "corredor", new PowerAscend(60, 10, 0), 30).Value);
                for (int i = 0; i < 80; i++) a.Clock.Tick(a.World, 50);
            }
            for (int i = 0; i < 3; i++) Play(a.World, a.Clock, a.Service, 0, 0, true, pace);
            double hover = PlayerWalk.TriesMps(a.World, a.Hero);
            int way = start.X * 2 < a.World.Map.Width ? 1000 : -1000;
            Play(a.World, a.Clock, a.Service, way, 0, true, pace);
            var from = PlayerCombat.Where(a.World, a.Hero);
            long began = a.World.CurrentDate.TotalMilliseconds;
            for (int i = 0; i < 6; i++) Play(a.World, a.Clock, a.Service, way, 0, true, pace);
            double mps = Math.Abs(PlayerCombat.Where(a.World, a.Hero).X - from.X) * a.World.Players.CellM * 1000 / (a.World.CurrentDate.TotalMilliseconds - began);
            Assert.Equal(aloft, PowerMobility.HeightM(a.World, a.Hero) > 29);
            return (mps, HighSpeed.ScalePercent(a.World), hover, HighSpeed.CeilingOf(a.World, a.Hero));
        }
        var (slow, full, ground) = (Fly(40, true), Fly(100, true), Fly(40, false));
        output.WriteLine($"voando a 40%: {slow.Mps:0} m/s, a 100%: {full.Mps:0} m/s, correndo a 40%: {ground.Mps:0} m/s; mundo {slow.Scale:0.0}% e {full.Scale:0.0}%; pairando diz {slow.Hover:0} e {full.Hover:0}; teto {full.Ceiling:0}");
        double reach = full.Ceiling!.Value / top, run = 7;
        Assert.InRange(full.Mps, top * reach * 0.93, top * reach * 1.05);
        Assert.InRange(slow.Mps, run + (full.Mps - run) * 0.35, run + (full.Mps - run) * 0.45);
        Assert.Equal(full.Scale, slow.Scale, 1);
        Assert.InRange(slow.Scale, 0.5, 8);
        Assert.InRange(slow.Hover, slow.Mps * 0.9, slow.Mps * 1.1);
        if (top == 260) Assert.InRange(slow.Mps, ground.Mps * 0.93, ground.Mps * 1.07);
    }

    /// <summary>Desligar o voo: cai dali, por gravidade, e o chão fere pela altura; religado no meio, para no ar; quem resiste a impacto cai de pé e inteiro.</summary>
    [Theory]
    [InlineData("", 20, true)]
    [InlineData(", \"combat.resist:impact:100\"", 20, false)]
    [InlineData("", 0.5, false)]
    public void Turning_the_flight_off_drops_him_from_there_and_on_again_catches_him(string more, double height, bool hurts)
    {
        foreach (bool again in new[] { false, true })
        {
            var a = PowerArena.Of(3, PowerArena.Power("asas", $"\"movement.ascend:60:10:0\"{more}"), "asas", rules: r => r with { Impact = new BodyImpactRules().ForNewWorld(), Fast = FastBodyRules.NewWorld });
            a.ClearOutdoors(PlayerGround.PoseOf(a.World, a.Hero), 60);
            a.Fast(50);
            a.Hero.SetHealth(100);
            Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, height).IsSuccess);
            for (int i = 0; i < 60; i++) a.Clock.Tick(a.World, 50);
            Assert.Equal(height, PowerMobility.HeightM(a.World, a.Hero), 1);
            Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, aloft: true, cancel: true).IsSuccess);
            var fall = new List<double>();
            for (int i = 0; i < 80; i++)
            {
                fall.Add(PowerMobility.HeightM(a.World, a.Hero));
                if (again && i == 5) Assert.True(a.Service.UsePower(a.World, "alan", "asas", null, null, null, 2.5).IsSuccess);
                a.Clock.Tick(a.World, 50);
            }
            output.WriteLine($"{height} m{more}{(again ? ", religa" : "")}: {string.Join(" ", fall.Where((_, i) => i % 5 == 0).Select(h => $"{h:0.0}"))}; saúde {a.Hero.Health}");
            if (again && height > 2)
            {
                Assert.InRange(fall[^1], height - 1, height);
                Assert.Equal(100, a.Hero.Health);
                continue;
            }
            if (again) continue;
            Assert.InRange(fall[10], Math.Max(0, height - 9.81 * 0.25 / 2 - 0.5), Math.Max(0, height - 9.81 * 0.25 / 2 + 0.5)); // gravidade, sem tranco para cima
            Assert.Equal(0, fall[^1], 1);
            Assert.Equal(hurts, a.Hero.Health < 100 || !a.Hero.IsAlive);
        }
    }

    /// <summary>A parada depende de quanto ele domina o poder, do esforço e do chão, e nunca parece um salto.</summary>
    [Fact]
    public void How_far_he_slides_depends_on_mastery_effort_and_ground()
    {
        double Slide(int mastery, int pace, bool ice)
        {
            var (a, start) = SeenInTime1441Tests.Arena();
            var carrier = a.World.CarrierOf(a.Hero.Id)!;
            PowerEnergy.Commit(a.World, a.Hero, carrier with { Runtime = PowerEnergy.Settled(a.World, carrier) with { MasteryMilli = mastery } });
            if (ice) a.World.SetGroundMarks([new(1, ElementMark.Ice, start.X * 1000L + 500, start.Y * 1000L + 500, 9000, long.MaxValue)]);
            for (int i = 0; i < 4; i++) Play(a.World, a.Clock, a.Service, 1000, 0, true, pace);
            double said = HighSpeed.StopMeters(a.World, a.Hero)!.Value;
            Play(a.World, a.Clock, a.Service, 0, 0, true, pace); // a ordem de parar chega, e dali ele freia
            var brake = a.Hero.Combat!.Thrown!;
            double x = (double)brake.FromX / FinePose.PerCell, y = (double)brake.FromY / FinePose.PerCell;
            for (int i = 0; i < 60; i++) Play(a.World, a.Clock, a.Service, 0, 0, true, pace);
            var at = PlayerCombat.Where(a.World, a.Hero);
            double slid = (at.X - x) * a.World.Players.CellM;
            output.WriteLine($"domínio {mastery / 1000}, esforço {pace}, {(ice ? "escorregadio" : "seco")}: {slid:0.00} m (disse {said:0.00})");
            Assert.InRange(slid, said - 0.2, said + 0.2); // um tique de folga entre o aviso e a ordem
            Assert.Equal(y, at.Y, 2);
            return slid;
        }
        double green = Slide(0, 100, false), half = Slide(0, 50, false), master = Slide(100_000, 100, false);
        Assert.InRange(master, 0.1, 2);
        Assert.InRange(half, 0.1, 2);
        Assert.True(green > half * 1.5 && green > master * 1.5);
        Assert.InRange(green, 2, 4);
        Assert.InRange(Slide(0, 100, true), green * 1.3, 6.3);
    }

    [Fact]
    public void Letting_go_of_the_step_only_brakes_and_the_next_step_is_as_fast()
    {
        var (a, start) = SeenInTime1441Tests.Arena();
        Raise(a, new CellCoord(start.X + 8, start.Y - 7), 4, 4, 1);
        for (int i = 0; i < 30; i++) Play(a.World, a.Clock, a.Service, 1000, 0, true, 100);
        double mps = HighSpeed.MpsOf(a.World, a.Hero), slow = HighSpeed.ScalePercent(a.World), x = PlayerCombat.Where(a.World, a.Hero).X;
        for (int i = 0; i < 60; i++)
        {
            Play(a.World, a.Clock, a.Service, 0, 0, true, 100);
            Assert.InRange(HighSpeed.ScalePercent(a.World), slow * 0.7, slow * 1.4);
        }
        double slid = (PlayerCombat.Where(a.World, a.Hero).X - x) * a.World.Players.CellM;
        output.WriteLine($"{mps:0} m/s, freou em {slid:0.0} m, mundo a {slow:0.0}%");
        Assert.InRange(slid, 1, 6);
        Play(a.World, a.Clock, a.Service, 1000, 0, true, 100);
        Play(a.World, a.Clock, a.Service, 1000, 0, true, 100);
        Assert.InRange(HighSpeed.MpsOf(a.World, a.Hero), mps * 0.9, mps * 1.1);
        Assert.Equal(100, a.Hero.Health);
    }

    [Fact]
    public void Braking_is_short_on_the_screen_and_is_not_called_a_fall()
    {
        var (a, start) = SeenInTime1441Tests.Arena();
        Raise(a, new CellCoord(start.X + 8, start.Y - 7), 4, 4, 1);
        for (int i = 0; i < 30; i++) Play(a.World, a.Clock, a.Service, 1000, 0, true, 100);
        Play(a.World, a.Clock, a.Service, 0, 0, true, 100);
        string? said = a.Service.Walk(a.World, "alan", 1000, 0, true, 0, 100).Error;
        int realMs = 50;
        for (; Impacts.Down(a.World, a.Hero) && realMs < 5000; realMs += 50) Play(a.World, a.Clock, a.Service, 1000, 0, true, 100);
        output.WriteLine($"parou em {realMs} ms de tela: {said}");
        Assert.Contains("freando", said);
        Assert.DoesNotContain("levantar", said);
        Assert.InRange(realMs, 100, 1800); // o corpo não atende enquanto freia
    }

    [Fact]
    public void A_house_ahead_does_not_slow_him_down_nor_hurry_the_world()
    {
        var (a, start) = SeenInTime1441Tests.Arena();
        Raise(a, new CellCoord(start.X + 36, start.Y - 3), 3, 7, 1);
        var seen = new List<double>();
        for (int i = 0; i < 400 && PlayerCombat.Where(a.World, a.Hero).X < start.X + 33; i++)
        {
            Play(a.World, a.Clock, a.Service, 1000, 0, true, 100);
            seen.Add(Seen(a.World, a.Hero));
        }
        output.WriteLine(string.Join(" ", seen.Where((_, i) => i % 5 == 0).Select(v => $"{v:0.0}")));
        Assert.True(seen.Max() > a.World.Players.RunMaxMps * 1.3, $"{seen.Max():0.0}");
        Assert.True(seen.Skip(3).Min() > seen.Max() * 0.9, $"{seen.Skip(3).Min():0.0}");
        for (int i = 0; i < 100; i++) Play(a.World, a.Clock, a.Service, 1000, 0, true, 100);
        Assert.True(a.Hero.Combat?.Thrown is null && a.Hero.Health == 100, $"encostou e parou: {a.Hero.Combat?.Thrown}");
    }

    [Fact]
    public void Who_forces_the_body_and_lives_gets_a_little_faster()
    {
        var (a, _) = SeenInTime1441Tests.Arena();
        int before = a.World.CarrierOf(a.Hero.Id)?.Runtime?.MasteryMilli ?? 0;
        double top = PowerMobility.SprintOf(a.World, a.Hero)!.Value.Mps;
        HighSpeed.Overexert(a.World, a.Ctx, a.Hero, top * 1.3, 5000);
        Assert.True(a.Hero.IsAlive && a.Hero.Health < 100);
        int after = a.World.CarrierOf(a.Hero.Id)!.Runtime!.MasteryMilli;
        output.WriteLine($"perdeu {100 - a.Hero.Health} de saúde, domínio {before} -> {after}");
        Assert.InRange(after - before, 1, 5000);
    }

    /// <summary>Correndo pelas ruas com curvas de quem joga: quantas quedas por minuto de tela, com a corrida de antes e com a segurada.</summary>
    [Theory]
    [InlineData("grande-metropole", 1)]
    [InlineData("grande-metropole", 5)]
    [InlineData("grande-metropole", 9)]
    [InlineData("vila-pequena", 2)]
    [InlineData("vila-pequena", 5)]
    [InlineData("vila-pequena", 9)]
    public void Turning_through_the_streets_he_no_longer_falls_for_nothing(string period, ulong seed)
    {
        (int Firm, int Slippery, double Meters, bool Alive) Run(int? pace)
        {
            var data = PowerArena.Load(PowerArena.Power("corredor", SeenInTime1441Tests.Quick, mode: "Passive"));
            var (world, _) = MenuWorlds.Load(period, seed);
            world.UseExtraordinary(data);
            world.UsePlayers(world.Players with { Impact = new BodyImpactRules().ForNewWorld(), Fast = FastBodyRules.NewWorld });
            var sink = new PlayerAbsenceTests.AllEvents();
            var clock = new WorldClock(LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSystems(extraordinary: data), sink: sink);
            clock.Run(world, 10);
            var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
            var service = new PlayerService(sink);
            var who = world.Npcs.Where(n => n.IsAlive).OrderBy(n => Math.Abs(n.AgeYears(world.CurrentDate) - 30)).ThenBy(n => n.Id.Value).First();
            Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, who.Id, "corredor").IsSuccess);
            Assert.True(service.Incarnate(world, who.Id, "alan", PossessionMode.Full).IsSuccess);
            var center = world.ActiveCities().First().Location;
            var from = Enumerable.Range(0, 400).Select(i => new CellCoord(center.X + i % 20 - 10, center.Y + i / 20 - 10)).First(c => PlayerGround.At(world, c) is null && world.Map.TryGetCell(c, out var g) && !g.HasWater);
            Place(world, who, from);
            int firm = 0, slippery = 0, brakes = 0, stuck = 0;
            double meters = 0;
            (int X, int Y)[] ways = [(1000, 0), (707, 707), (0, 1000), (-707, 707), (-1000, 0), (-707, -707), (0, -1000), (707, -707)];
            for (int i = 0; i < 1200 && who.IsAlive; i++) // um minuto de tela
            {
                var way = ways[i / 12 * 3 % 8];
                who.SetHunger(100, world.CurrentDate.TotalHours);
                who.SetSleep(100, world.CurrentDate.TotalHours);
                var before = PlayerCombat.Where(world, who);
                Play(world, clock, service, way.X, way.Y, true, pace);
                if (who.Combat?.Thrown is { How: ThrownHow.Step }) brakes++;
                else if (PlayerGround.Barrier(world, who) is not null) stuck++;
                var after = PlayerCombat.Where(world, who);
                meters += Math.Sqrt((after.X - before.X) * (after.X - before.X) + (after.Y - before.Y) * (after.Y - before.Y)) * world.Players.CellM;
                if (who.Combat?.Thrown is not { How: >= ThrownHow.Fall }) continue;
                if (HighSpeed.Grip(world, who) < 0.4) slippery++; else firm++; // no gelo e na neve funda vale a velocidade de verdade: ele cai
                if (pace is not null) output.WriteLine($"  caiu: {who.Combat!.Thrown}, saúde {who.Health}, aderência {HighSpeed.Grip(world, who):0.00}");
                Impacts.CutShort(world, ctx, who);
                who.SetHealth(100);
            }
            output.WriteLine($"  ritmo {pace}: {meters:0} m, {firm} quedas em chão firme, {slippery} no gelo ou na neve funda, freando {brakes / 20.0:0.0} s, barrado {stuck / 20.0:0.0} s, {world.Buildings.Count} prédios");
            if (!who.IsAlive) output.WriteLine($"  morreu: {string.Join(", ", sink.Events.TakeLast(6))} {who.Fine}");
            return (firm, slippery, meters, who.IsAlive);
        }
        var (old, kept) = (Run(null), Run(100));
        output.WriteLine($"{period} {seed}: antes {old}; agora {kept}");
        Assert.True(kept.Alive && kept.Firm <= 1 && kept.Meters > 60, $"{kept}");
        Assert.True(old.Firm + old.Slippery > 0 && old.Firm >= kept.Firm, $"antes {old}, agora {kept}");
    }
}
