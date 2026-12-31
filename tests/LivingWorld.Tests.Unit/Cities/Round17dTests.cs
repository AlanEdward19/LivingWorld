using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#281 (17d): o que é só desempenho (memória de janelas, olhada dos desejos) não pode mudar o mundo: salvar no meio do dia, carregar e seguir dá o mesmo mundo que o que nunca parou.</summary>
public class Round17dTests
{
    private static (LivingWorld.Simulation.Core.WorldState World, WorldClock Clock) Load(ulong seed, int startHour = 7)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        root["StartHour"] = startHour;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        world.UsePlayers(null);
        return (world, clock);
    }

    private static void RunTo(WorldState world, WorldClock clock, long untilMs)
    {
        while (world.CurrentDate.TotalMilliseconds < untilMs) clock.Tick(world, 300_000);
    }

    [Theory]
    [InlineData(275UL, 3, 14)]
    [InlineData(281UL, 2, 4)] // no meio da madrugada: o dia ainda sem acordar visto
    [InlineData(277UL, 4, 11)]
    [InlineData(279UL, 5, 20)]
    [InlineData(275UL, 2, 6)]
    public void A_world_saved_mid_day_and_reloaded_runs_to_the_same_world_as_the_one_that_never_stopped(ulong seed, int saveDay, int saveHour)
    {
        var (live, liveClock) = Load(seed);
        long start = live.CurrentDate.TotalMilliseconds;
        long day = live.Calendar.HoursPerDay * (long)WorldMillis.PerHour;
        long saveAt = start - start % day + saveDay * day + saveHour * (long)WorldMillis.PerHour;
        RunTo(live, liveClock, saveAt);
        var reloaded = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(live));
        reloaded.UsePlayers(null);
        var reloadedClock = new WorldClock(ScenarioRunner.DefaultSystems());

        long until = saveAt + 3 * day;
        RunTo(live, liveClock, until);
        RunTo(reloaded, reloadedClock, until);

        Assert.Equal(WorldSnapshot.CanonicalHash(live), WorldSnapshot.CanonicalHash(reloaded));
    }

    [Theory]
    [InlineData(275UL, 0, 3, 5)]
    [InlineData(281UL, 0, 4, 5)]
    [InlineData(277UL, 0, 3, 11)]
    public void The_windows_of_the_day_do_not_depend_on_which_moment_the_day_was_first_looked_at(ulong seed, int day, int firstLook, int laterLook)
    {
        var (live, liveClock) = Load(seed, firstLook);
        long start = live.CurrentDate.TotalMilliseconds;
        long dayMs = live.Calendar.HoursPerDay * (long)WorldMillis.PerHour;
        long first = start - start % dayMs + day * dayMs + firstLook * (long)WorldMillis.PerHour, later = start - start % dayMs + day * dayMs + laterLook * (long)WorldMillis.PerHour;
        RunTo(live, liveClock, first);
        var reloaded = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(live));
        reloaded.UsePlayers(null);
        var plan = HomePlan.Of(live)!;
        var all = new List<(long From, long To)>();
        var afterLoad = new List<(long From, long To)>();
        foreach (var npc in live.Npcs.Where(n => n.ExtraNeeds is not null && n.IsAlive).OrderBy(n => n.Id.Value))
        {
            var other = reloaded.Npcs.Single(n => n.Id == npc.Id);
            foreach (var habit in plan.Habits)
            {
                HomePlan.Window(live, npc, plan, habit, first); // a primeira olhada do dia: o mundo que não parou já olhou
                all.Add(HomePlan.Window(live, npc, plan, habit, later));
                afterLoad.Add(HomePlan.Window(reloaded, other, HomePlan.Of(reloaded)!, habit, later)); // o carregado olha o dia pela primeira vez só agora
            }
        }

        Assert.NotEmpty(all);
        Assert.Equal(all, afterLoad);
    }

    [Fact]
    public void The_building_index_follows_who_is_inside_and_a_noise_only_reaches_the_sleepers_of_that_building()
    {
        var run = Playtest13Tests.Couple(body: false, startHour: 23, seed: 281);
        var (world, rafael) = (run.World, run.Rafael);
        var home = HomeLife.HomeOf(world, rafael)!;
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        int bed = Enumerable.Range(0, pieces.Count).First(k => pieces[k].Spot is not null && world.ObjectCatalog!.Find(pieces[k].Id)!.Uses!.Any(u => u.Action == (int)ActionType.Sleep));
        var spot = pieces[bed].Spot!.Value;
        long now = world.CurrentDate.TotalMilliseconds;
        rafael.SetCurrentActionAtMs(ActionType.Sleep, now - WorldMillis.PerHour);
        LivingWorld.Simulation.Cities.InteriorEntry.TryEnter(world, rafael, home.Id, new FloorLevel(spot.Floor), spot.Cell);
        Assert.Contains(rafael, world.AliveNpcIndex.InsideOf(home.Id.Value)!);

        // o índice é derivado: o mundo carregado o reconstrói igual
        var reloaded = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        reloaded.UsePlayers(null);
        Assert.Contains(reloaded.Npcs.Single(n => n.Id == rafael.Id), reloaded.AliveNpcIndex.InsideOf(home.Id.Value)!);

        // um barulho em outro prédio (o dele não é o desse) não o alcança, por mais alto que seja
        var other = world.Buildings.First(b => b.Id != home.Id && b.Position is not null);
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler);
        Noise.Emit(world, ctx, other, 0, 0, 0, 140, run.Marina.Id.Value, now, Rhythm.Rules(world)!.Noise);
        Assert.Equal(ActionType.Sleep, rafael.CurrentAction);
        Noise.Emit(world, ctx, home, spot.Floor, spot.Cell.X, spot.Cell.Y, 140, run.Marina.Id.Value, now, Rhythm.Rules(world)!.Noise);
        Assert.NotEqual(ActionType.Sleep, rafael.CurrentAction);

        // quem sai do prédio sai do índice
        rafael.ExitBuilding();
        Assert.DoesNotContain(rafael, world.AliveNpcIndex.InsideOf(home.Id.Value) ?? []);
    }

    [Fact]
    public void The_inside_index_costs_nothing_until_asked_and_then_is_exact_through_entry_exit_death_and_reload()
    {
        var run = Playtest13Tests.Couple(body: false, startHour: 23, seed: 290, edit: r => SandboxFixtures.WithoutFaith(r)); // #305: num mundo com poder o motor dele também ouve quem entra e sai
        var (world, rafael, marina) = (run.World, run.Rafael, run.Marina);
        var home = HomeLife.HomeOf(world, rafael)!;
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        var spot = pieces.First(p => p.Spot is not null).Spot!.Value;
        Assert.False(world.AliveNpcIndex.TrackingInside);
        Assert.Null(rafael.InteriorObserver);

        // quem entrou ANTES da primeira pergunta aparece nela (varredura do estado)
        LivingWorld.Simulation.Cities.InteriorEntry.TryEnter(world, rafael, home.Id, new FloorLevel(spot.Floor), spot.Cell);
        Assert.False(world.AliveNpcIndex.TrackingInside);
        Assert.Contains(rafael, world.AliveNpcIndex.InsideOf(home.Id.Value)!);
        Assert.True(world.AliveNpcIndex.TrackingInside);

        // e depois dela o aviso do NPC mantém: entrada, saída e morte
        LivingWorld.Simulation.Cities.InteriorEntry.TryEnter(world, marina, home.Id, new FloorLevel(spot.Floor), spot.Cell);
        Assert.Equal(new[] { rafael.Id.Value, marina.Id.Value }.Order(), world.AliveNpcIndex.InsideOf(home.Id.Value)!.Select(n => n.Id.Value));
        rafael.ExitBuilding();
        Assert.DoesNotContain(rafael, world.AliveNpcIndex.InsideOf(home.Id.Value)!);
        world.AliveNpcIndex.OnDied(marina);
        Assert.Null(world.AliveNpcIndex.InsideOf(home.Id.Value));
        Assert.Null(marina.InteriorObserver);

        // carregar refaz o índice desligado e a primeira pergunta o liga igual ao estado
        var reloaded = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.False(reloaded.AliveNpcIndex.TrackingInside);
        var inside = reloaded.Npcs.Where(n => n.IsAlive && n.Interior is not null).Select(n => n.Id.Value).Order().ToList();
        Assert.Equal(inside, reloaded.Buildings.SelectMany(b => reloaded.AliveNpcIndex.InsideOf(b.Id.Value) ?? []).Select(n => n.Id.Value).Order());
    }

    private static Action<JsonObject> Plan(Action<JsonObject> edit) => root =>
    {
        var all = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        var plan = JsonNode.Parse(all["DayPlan"]!.ToJsonString())!.AsObject();
        edit(plan);
        root["DayPlan"] = plan;
    };

    /// <summary>Rafael dorme com o sono em <paramref name="level"/>; um barulho de 140 dB começa na cama dele (acorda com certeza). Devolve se acordou e se voltou a dormir dentro de `wake.backToBedMin` mais meia hora.</summary>
    private static (bool Woke, bool BackInBed, int WindowMin) Disturbed(int startHour, int level, Action<JsonObject>? plan = null)
    {
        var run = Playtest13Tests.Couple(body: false, startHour: startHour, seed: 281, edit: plan is null ? null : Plan(plan));
        var (world, rafael) = (run.World, run.Rafael);
        var home = HomeLife.HomeOf(world, rafael)!;
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        int bed = Enumerable.Range(0, pieces.Count).First(k => pieces[k].Spot is not null && world.ObjectCatalog!.Find(pieces[k].Id)!.Uses!.Any(u => u.Action == (int)ActionType.Sleep));
        for (int i = 0; i < 3; i++) run.Host.Cycle(run.Service);
        long now = world.CurrentDate.TotalMilliseconds;
        rafael.SetCurrentActionAtMs(ActionType.Sleep, now);
        rafael.SetSleep(level, now / WorldMillis.PerHour);
        foreach (var (id, need) in rafael.ExtraNeeds!.ToList()) rafael.SetExtraNeed(id, new LazyNeed(100, now, need.DecayRatePerHour)); // nada mais o chama (vaso, banho, TV): só o cansaço decide
        var spot = pieces[bed].Spot!.Value;
        LivingWorld.Simulation.Cities.InteriorEntry.TryEnter(world, rafael, home.Id, new FloorLevel(spot.Floor), spot.Cell);
        rafael.SetCurrentActionAtMs(ActionType.Sleep, now - WorldMillis.PerHour); // deitou há uma hora
        var tctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler);
        Noise.Emit(world, tctx, home, spot.Floor, spot.Cell.X, spot.Cell.Y, 140, run.Marina.Id.Value, now, Rhythm.Rules(world)!.Noise, "o teste");
        bool woke = rafael.CurrentAction != ActionType.Sleep;
        int window = HomePlan.Of(world)!.Wake!.BackToBedMin + 30;
        bool back = false;
        long until = now + window * 60_000L;
        while (world.CurrentDate.TotalMilliseconds < until && !back)
        {
            run.Host.Cycle(run.Service);
            back = rafael.CurrentAction == ActionType.Sleep;
        }

        return (woke, back, window);
    }

    [Theory]
    [InlineData(13)] // de dia (a luz do motor): nada de doze no escuro, só o cansaço
    [InlineData(23)] // de noite
    public void Someone_the_noise_wakes_while_still_tired_lies_back_down_day_or_night_and_someone_rested_does_not(int startHour)
    {
        var tired = Disturbed(startHour, 60);
        Assert.True(tired.Woke, "o barulho acordou");
        Assert.True(tired.BackInBed, $"quem acordou cansado (sono 60, abaixo de reBedBelow) volta à cama em até {tired.WindowMin} min");
        // controle: com `wake.backToBedMin = 0` o dado não tem o caminho e, de dia, ninguém o deita (o sono de 60 não passa da linha da cama)
        if (startHour == 13) Assert.False(Disturbed(startHour, 60, plan => plan["wake"]!["backToBedMin"] = 0).BackInBed, "sem o caminho ele fica de pé");
        // quem acordou descansado (sono acima de reBedBelow) se levanta (de dia; à noite a hora de deitar do próprio ritmo o põe na cama de qualquer jeito)
        if (startHour == 13) Assert.False(Disturbed(startHour, 97).BackInBed, "quem já descansou não volta à cama por causa do barulho");
    }
}
