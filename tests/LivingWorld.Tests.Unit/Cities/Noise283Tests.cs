using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#283: o barulho que acorda ganha as fontes contínuas (a TV que segue tocando sorteia de novo quando o sono de quem dorme fica mais leve) e as de evento (campainha, despertador, conversa, porta, carro).
/// "Causar barulho deveria poder acordar, dependeria muito do barulho e de quão profundo tá o sono da pessoa." Tudo em dado (<c>DayPlan.rhythm.noise</c>), sorteio semeado, a mesma regra para o jogador e o NPC.
/// Cada teste diz o controle (o botão do dado que o desliga) com que ele falharia.</summary>
public class Noise283Tests
{
    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static Action<JsonObject> Noise_(Action<JsonObject> edit) => root =>
    {
        var all = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        var plan = JsonNode.Parse(all["DayPlan"]!.ToJsonString())!.AsObject();
        edit(plan["rhythm"]!["noise"]!.AsObject());
        root["DayPlan"] = plan;
    };

    /// <summary>Quem o barulho acordou (o livro marca o sono interrompido: só o barulho escreve isto).</summary>
    private static bool NoiseWoke(WorldState world, Npc npc) => world.Careers?.Rhythms?.FirstOrDefault(r => r.Npc == npc.Id.Value) is { InterruptedMs: > 0 };

    private static (int Floor, CellCoord Cell) Bed(WorldState world, Building home)
    {
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        return pieces.First(p => p.Spot is not null && world.ObjectCatalog!.Find(p.Id)!.Uses!.Any(u => u.Action == (int)ActionType.Sleep)).Spot!.Value switch { var s => (s.Floor, s.Cell) };
    }

    /// <summary>Deita <paramref name="npc"/> na cama agora, com o sono em <paramref name="level"/>.</summary>
    private static void LayDown(WorldState world, Npc npc, Building home, int level, long atMs)
    {
        var (floor, cell) = Bed(world, home);
        npc.SetCurrentActionAtMs(ActionType.Sleep, atMs);
        npc.SetSleep(level, atMs / WorldMillis.PerHour);
        Assert.True(InteriorEntry.TryEnter(world, npc, home.Id, new FloorLevel(floor), cell).IsSuccess);
    }

    private static void Run(Run run, long ms, int step = 60_000)
    {
        long until = run.World.CurrentDate.TotalMilliseconds + ms;
        while (run.World.CurrentDate.TotalMilliseconds < until) run.Clock.Tick(run.World, step);
    }

    // ---------------------------------------------------------------- a fonte contínua

    /// <summary>Marina liga a TV por 2,5 h quando Rafael acaba de deitar. A TV chega a ele em 50 dB (parede e distância zeradas no dado: o teste é sobre o fundo do sono, não a geometria).
    /// Verdadeiro se o barulho o acordou.</summary>
    private static bool TvWakes(ulong seed, int bands)
    {
        var run = Couple(body: false, startHour: 22, seed: seed, edit: Noise_(nz => { nz["wallDb"] = 0; nz["perMeterDb"] = 0; nz["uses"]!["watch"] = 50; nz["bands"] = bands; }));
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        long now = world.CurrentDate.TotalMilliseconds, until = now + 150 * 60_000L;
        LayDown(world, run.Rafael, home, 30, now);
        int tv = HomeFurniture.Of(home, world.ObjectCatalog!).ToList().FindIndex(p => p.Id == "tv");
        var target = ObjectUsage.Resolve(world, home.Id.Value, tv, "watch").Value!;
        Assert.True(InteriorEntry.TryEnter(world, run.Marina, home.Id, new FloorLevel(target.Floor), new CellCoord(target.Cell.X - home.Position!.Value.X, target.Cell.Y - home.Position!.Value.Y)).IsSuccess);
        run.Marina.SetCurrentActionAtMs(ActionType.Idle, now);
        run.Marina.SetBodyTask(new BodyTask(ObjectUsage.Action, now, until) { Use = "watch", Building = home.Id.Value, Piece = tv, Doing = true, LastMs = now });
        Noise.FromUse(world, Ctx(world), run.Marina, target, now);
        Assert.False(NoiseWoke(world, run.Rafael), "no sono fundo do começo a TV não acorda");
        Noise.Keep(world, Ctx(world), run.Marina, "watch", now, until);
        Run(run, 150 * 60_000L);
        return NoiseWoke(world, run.Rafael);
    }

    [Fact]
    public void A_tv_that_keeps_playing_draws_again_when_the_sleep_gets_lighter_and_a_single_draw_at_the_start_never_wakes()
    {
        // controle: `noise.bands = 0` (um sorteio só, no começo: com o sono fundo, ninguém acorda em 2,5 h de TV)
        var seeds = Enumerable.Range(1, 16).Select(i => (ulong)(283 + i)).ToList();
        int continuous = seeds.Count(s => TvWakes(s, 3)), once = seeds.Count(s => TvWakes(s, 0));
        Assert.Equal(0, once);
        Assert.True(continuous >= 4, $"a TV que segue tocando acordou {continuous} de {seeds.Count}");
        Assert.True(continuous < seeds.Count, "a TV não acorda todo mundo: depende do sono de cada um (sensibilidade semeada, cansaço)");
    }

    [Fact]
    public void The_continuous_source_is_one_event_per_band_change_not_one_per_tick()
    {
        // custo: 2,5 h de TV com uma pessoa dormindo agenda no máximo um sorteio por faixa (3 faixas em 3 h), nunca um por tick
        var run = Couple(body: false, startHour: 22, seed: 283);
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        long now = world.CurrentDate.TotalMilliseconds, until = now + 150 * 60_000L;
        LayDown(world, run.Rafael, home, 30, now);
        int tv = HomeFurniture.Of(home, world.ObjectCatalog!).ToList().FindIndex(p => p.Id == "tv");
        run.Marina.SetBodyTask(new BodyTask(ObjectUsage.Action, now, until) { Use = "watch", Building = home.Id.Value, Piece = tv, Doing = true, LastMs = now });
        Noise.Keep(world, Ctx(world), run.Marina, "watch", now, until);
        var pending = world.Scheduler.Snapshot().Where(e => e.Payload?.Contains("|n|") == true).ToList();
        Assert.Single(pending);
        Assert.Equal(now + WorldMillis.PerHour, pending[0].TargetMs); // a primeira troca de faixa de quem dorme (3 h de sono fundo em 3 faixas)
        run.Marina.SetBodyTask(null); // a TV desligou: o próximo sorteio sai sem efeito e não agenda outro
        Run(run, 70 * 60_000L);
        Assert.DoesNotContain(world.Scheduler.Snapshot(), e => e.Payload?.Contains("|n|") == true);
    }

    [Theory]
    [InlineData("watch", true)]
    [InlineData("snack", false)]
    public void Starting_a_continuous_use_with_someone_asleep_schedules_the_next_draw_and_a_short_one_does_not(string use, bool continuous)
    {
        // o gancho do uso real (ObjectUsage): a TV de duas horas (contínua no dado) agenda o sorteio da troca de faixa; o lanche (não contínuo) não. Controle: sem `continuous`, nada agendado
        foreach (bool data in new[] { true, false })
        {
            var run = Couple(body: false, startHour: 22, seed: 283, edit: data ? null : Noise_(nz => nz.Remove("continuous")));
            var world = run.World;
            var home = HomeLife.HomeOf(world, run.Rafael)!;
            LayDown(world, run.Rafael, home, 30, world.CurrentDate.TotalMilliseconds);
            var pieces = HomeFurniture.Of(home, world.ObjectCatalog!).ToList();
            int piece = pieces.FindIndex(p => world.ObjectCatalog!.Find(p.Id)!.Uses!.Any(u => u.Id == use));
            Assert.True(ObjectUsage.Begin(world, Ctx(world), run.Marina, home.Id.Value, piece, use, plannedMs: 120 * 60_000L).IsSuccess);
            for (int i = 0; i < 600 && run.Marina.BodyTask is not { Doing: true }; i++) run.Clock.Tick(world, 500);
            Assert.True(run.Marina.BodyTask is { Doing: true }, "o uso começou");
            Assert.Equal(data && continuous, world.Scheduler.Snapshot().Any(e => e.Payload?.Contains("|n|") == true));
        }
    }

    // ---------------------------------------------------------------- as fontes de evento

    /// <summary>Rafael dorme leve (5 h de sono, descansado) na cama; <paramref name="act"/> faz o evento. Verdadeiro se o barulho o acordou.</summary>
    private static bool EventWakes(Action<JsonObject> edit, Action<Run, Building> act, bool body = false)
    {
        var run = Couple(body: body, startHour: 6, seed: 283, edit: Noise_(edit));
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        LayDown(world, run.Rafael, home, 90, world.CurrentDate.TotalMilliseconds - 5 * WorldMillis.PerHour);
        act(run, home);
        return NoiseWoke(world, run.Rafael);
    }

    private static Action<JsonObject> Loud(string ev) => nz => nz["events"]![ev]!["db"] = 120;

    private static Action<JsonObject> Without(string ev) => nz => nz["events"]!.AsObject().Remove(ev);

    [Fact]
    public void The_doorbell_rings_inside_and_wakes_who_sleeps_and_without_it_in_the_data_nobody_wakes()
    {
        static void Ring(Run run, Building home) => Noise.AtDoor(run.World, Ctx(run.World), home, run.World.Npcs.Single(n => n.Name == "Dona Lúcia").Id.Value, Noise.EventDoorbell, run.World.CurrentDate.TotalMilliseconds);
        Assert.True(EventWakes(Loud("doorbell"), Ring));
        Assert.False(EventWakes(Without("doorbell"), Ring)); // controle: sem `events.doorbell`
    }

    /// <summary>A visita de verdade (<see cref="Visits"/>): Dona Lúcia toca a campainha da casa do casal; Rafael, acordado, atende; Marina dorme no quarto. Só a campainha faz barulho no dado (os usos e a conversa calados).</summary>
    private static bool VisitorRingWakes(bool doorbell)
    {
        var root = SandboxFixtures.WithoutTradesman(SandboxFixtures.Parse()); // #431: o elenco medido (o Paulo renumera as ids e a agenda de cada um)
        root["Seed"] = 272UL;
        Noise_(nz => { nz["uses"] = new JsonObject(); nz["social"] = new JsonObject(); nz.Remove("continuous"); nz["events"]!["doorbell"]!["db"] = 120; if (!doorbell) nz["events"]!.AsObject().Remove("doorbell"); })(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        while (world.CurrentDate.TotalMilliseconds / WorldMillis.PerHour % 24 != 11) clock.Tick(world, 1000);
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        world.Careers!.RemoveJob(rafael.Id.Value);
        foreach (var n in new[] { rafael, lucia })
        {
            var h = world.FindHousehold(n.Household!.Value)!;
            n.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            if (n.CurrentLocation != h.Location) n.MoveTo(h.Location, 0);
        }

        var home = HomeLife.HomeOf(world, marina)!;
        LayDown(world, marina, home, 40, world.CurrentDate.TotalMilliseconds - 5 * WorldMillis.PerHour);
        for (int i = 0; i < 21_600 && Visits.Of(world, lucia.Id.Value) is null; i++) // #410 (AD-328): até 3 h: a visita decidida às 11 espera o almoço da Dona Lúcia (um uso da casa) e sai depois de comer (#297)
        {
            lucia.SetSocial(45, world.CurrentDate.TotalHours);
            clock.Tick(world, 500);
            Visits.TryDecide(world, Ctx(world), lucia);
        }

        Assert.Equal(home.Id.Value, Visits.Of(world, lucia.Id.Value)?.Building);
        LayDown(world, marina, home, 40, world.CurrentDate.TotalMilliseconds - 5 * WorldMillis.PerHour); // a visita sai quando quer: com o carro (#296) ela veio às 12h45, e Marina, descansada, já tinha levantado sozinha
        long until = world.CurrentDate.TotalMilliseconds + 5 * 60_000L;
        while (Visits.Of(world, lucia.Id.Value) is { Stage: "walk" } && world.CurrentDate.TotalMilliseconds < until) clock.Tick(world, 500);
        Assert.NotEqual("walk", Visits.Of(world, lucia.Id.Value)?.Stage);
        return NoiseWoke(world, marina);
    }

    [Fact]
    public void The_doorbell_of_a_real_visit_wakes_who_sleeps_in_the_house()
    {
        Assert.True(VisitorRingWakes(doorbell: true));
        Assert.False(VisitorRingWakes(doorbell: false)); // controle: sem `events.doorbell`
    }

    [Fact]
    public void The_alarm_of_one_wakes_the_other_in_the_same_bed_for_the_player_body_and_the_npc_alike()
    {
        static void Alarm(Run run, Building home)
        {
            var world = run.World;
            LayDown(world, run.Marina, home, 90, world.CurrentDate.TotalMilliseconds - 6 * WorldMillis.PerHour);
            var job = world.Careers!.JobOf(run.Marina.Id.Value)!;
            var def = CareerWork.CatalogOf(world)!.Find(job.Career)!;
            CareerWork.Alarm(world, Ctx(world), run.Marina, def.Levels[job.Level], world.CurrentDate.TotalMilliseconds);
            Assert.NotEqual(ActionType.Sleep, run.Marina.CurrentAction);
        }

        Assert.True(EventWakes(Loud("alarm"), Alarm));
        Assert.True(EventWakes(Loud("alarm"), Alarm, body: true), "o despertador do corpo do jogador acorda o NPC pela mesma regra");
        Assert.False(EventWakes(Without("alarm"), Alarm)); // controle: sem `events.alarm`
    }

    [Fact]
    public void The_front_door_of_who_leaves_for_the_shift_can_wake_who_sleeps_and_without_it_nobody_wakes()
    {
        static void Leave(Run run, Building home)
        {
            run.World.Careers!.JobOf(run.Rafael.Id.Value); // Rafael dorme; quem sai é Marina, empregada no fixture
            Assert.True(CareerWork.Depart(run.World, Ctx(run.World), run.Marina, run.World.CurrentDate.TotalMilliseconds).IsSuccess);
        }

        Assert.True(EventWakes(Loud("door"), Leave));
        Assert.False(EventWakes(Without("door"), Leave)); // controle: sem `events.door`
    }

    [Fact]
    public void A_conversation_beside_the_bed_wakes_who_sleeps_and_an_interaction_without_volume_does_not()
    {
        static void Talk(Run run, Building home)
        {
            var world = run.World;
            var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
            var (floor, bed) = Bed(world, home);
            Assert.True(InteriorEntry.TryEnter(world, run.Marina, home.Id, new FloorLevel(floor), bed with { X = bed.X + 1 }).IsSuccess || InteriorEntry.TryEnter(world, run.Marina, home.Id, new FloorLevel(floor), bed with { Y = bed.Y + 1 }).IsSuccess);
            Assert.True(InteriorEntry.TryEnter(world, lucia, home.Id, new FloorLevel(floor), bed with { X = bed.X - 1 }).IsSuccess || InteriorEntry.TryEnter(world, lucia, home.Id, new FloorLevel(floor), bed with { Y = bed.Y - 1 }).IsSuccess);
            run.Marina.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            lucia.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            Assert.True(SocialInteractions.Start(world, Ctx(world), run.Marina, lucia, "argue").IsSuccess);
            for (int i = 0; i < 240 && !(run.Marina.BodyTask is { Doing: true }); i++) run.Clock.Tick(world, 500);
            Assert.True(run.Marina.BodyTask is { Doing: true }, "a discussão começou");
        }

        Assert.True(EventWakes(nz => nz["social"]!["argue"] = 120, Talk));
        Assert.False(EventWakes(nz => nz["social"]!.AsObject().Remove("argue"), Talk)); // controle: a interação sem volume em `social`
    }

    [Fact]
    public void A_noise_outside_the_house_crosses_the_outer_wall_and_the_same_noise_on_the_same_cell_without_it_wakes()
    {
        // o carro na frente da casa: a parede de fora conta uma parede (wallDb) a mais. Controle: o mesmo volume na mesma célula sem a parede de fora acorda
        var probe = Couple(body: false, startHour: 6, seed: 283);
        var home = HomeLife.HomeOf(probe.World, probe.Rafael)!;
        var step = LivingWorld.Simulation.Players.PlayerGround.DoorOf(home)!.Value.Doorstep;
        var (floor, bed) = Bed(probe.World, home);
        var origin = home.Position!.Value;
        var local = new CellCoord(step.X - origin.X, step.Y - origin.Y);
        int walls = Noise.Walls(BuildingRooms.Of(home, probe.World.ObjectCatalog!), 0, local, floor, bed);
        double loud = 40 + 5 + 20 * walls; // o limiar (40, sem o fundo do sono nem o cansaço) mais 5 dB depois das paredes de dentro
        Action<JsonObject> same = nz => { nz["perMeterDb"] = 0; nz["wallDb"] = 20; nz["rangeDb"] = 1; nz["sensitivityDb"] = 0; nz["deepDb"] = 0; nz["tiredDb"] = 0; nz["thresholdDb"] = 40; nz["events"]!["car"]!["db"] = loud; };

        void Car(Run run, Building house) => Noise.Outside(run.World, Ctx(run.World), house, step, run.Marina.Id.Value, Noise.EventCar, run.World.CurrentDate.TotalMilliseconds);
        void Bare(Run run, Building house) =>
            Noise.Emit(run.World, Ctx(run.World), house, 0, local.X, local.Y, loud, run.Marina.Id.Value, run.World.CurrentDate.TotalMilliseconds, Rhythm.Rules(run.World)!.Noise);
        Assert.True(EventWakes(same, Bare), $"sem a parede de fora o barulho acorda ({walls} paredes de dentro, {loud} dB)");
        Assert.False(EventWakes(same, Car), "do lado de fora a parede de fora tira 20 dB e não passa do limiar");
    }

    // ---------------------------------------------------------------- o dado

    [Fact]
    public void A_bad_noise_block_names_the_field()
    {
        foreach (var (edit, field) in new (Action<JsonObject>, string)[]
                 {
                     (nz => nz["events"]!["siren"] = new JsonObject { ["db"] = 90, ["name"] = "Sirene" }, "noise.events.siren"),
                     (nz => nz["events"]!["door"] = new JsonObject { ["db"] = 300, ["name"] = "Porta" }, "noise.events.door"),
                     (nz => nz["continuous"] = new JsonArray(5), "noise.continuous"),
                     (nz => nz["bands"] = 1.5, "noise.bands"),
                     (nz => nz["social"]!["chat"] = -3, "noise.social.chat"),
                 })
        {
            var root = SandboxFixtures.Parse();
            Noise_(edit)(root);
            var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
            Assert.False(loaded.IsSuccess);
            Assert.Contains(field, loaded.Error);
        }
    }
}
