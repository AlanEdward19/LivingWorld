using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#273 (épico #246): a rodada 9 do sandbox. Necessidade crítica interrompe a ação longa, "Continuar" devolve o corpo, humor e habilidade legíveis, dinheiro com destino, avisos agrupados.</summary>
public class Round9Tests
{
    private const int Fine = 250;

    internal static (WorldState World, WorldClock Clock, PlayerService Service, Npc Marina, Npc Rafael) Playing(int startHour = 12, ulong seed = 273, Action<JsonObject>? edit = null)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        root["StartHour"] = startHour;
        edit?.Invoke(root);
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        var (world, clock) = result.Value;
        world.UsePlayers(null);
        var service = new PlayerService(new AllEvents());
        Assert.True(service.SetTickDelta(world, "alan", Fine).IsSuccess);
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        Assert.True(service.Incarnate(world, marina.Id, "alan", PossessionMode.Full).IsSuccess);
        return (world, clock, service, marina, rafael);
    }

    internal static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static void SetNeed(WorldState world, Npc npc, string id, double value) =>
        HomeLife.Add(world, npc, id, value - HomeLife.Value(world, npc, id, Now(world))!.Value, Now(world));

    private static double Need(WorldState world, Npc npc, string id) => HomeLife.Value(world, npc, id, Now(world))!.Value;

    private static (long Building, int Piece) PieceOf(WorldState world, Npc npc, string id)
    {
        var house = world.FindBuilding(world.FindHousehold(npc.Household!.Value)!.Dwelling!.Value)!;
        var pieces = HomeFurniture.Of(house, world.ObjectCatalog!);
        return (house.Id.Value, Enumerable.Range(0, pieces.Count).First(i => pieces[i].Id == id));
    }

    // --- 1. a crítica interrompe a ação longa ---

    [Fact]
    public void The_partner_eating_for_hours_gives_way_to_a_critical_bladder_and_uses_the_toilet()
    {
        var (world, clock, _, _, rafael) = Playing();
        SetNeed(world, rafael, "bladder", 30);
        rafael.SetHunger(30, world.CurrentDate.TotalHours);
        double min = 100;
        bool toilet = false;
        long stop = Now(world) + 6 * WorldMillis.PerHour;
        while (Now(world) < stop)
        {
            clock.Tick(world, Fine);
            min = Math.Min(min, Need(world, rafael, "bladder"));
            if (rafael.BodyTask is { Use: "toilet" }) toilet = true;
        }

        Assert.True(toilet, "foi ao vaso no meio da refeição longa");
        Assert.True(min > 6, $"a bexiga não chegou perto de 0 ({min:F0}; antes caía a 2)");
        Assert.Contains(world.Careers!.Notices, n => n.Npc == rafael.Id.Value && n.Kind == CriticalNeeds.AutoKind && n.Text.Contains("interrompeu"));
    }

    [Fact]
    public void Without_the_interrupt_data_the_partner_keeps_eating_as_before()
    {
        var (world, clock, _, _, rafael) = Playing(edit: root =>
        {
            root["NeedCritical"] = new JsonObject
            {
                ["below"] = new JsonObject { ["bladder"] = 14, ["hygiene"] = 14, ["fun"] = 10, ["hunger"] = 18, ["thirst"] = 18, ["sleep"] = 12, ["social"] = 8 },
                ["freeWillDefault"] = true,
            };
        });
        SetNeed(world, rafael, "bladder", 30);
        rafael.SetHunger(30, world.CurrentDate.TotalHours);
        double min = 100;
        long stop = Now(world) + 6 * WorldMillis.PerHour;
        while (Now(world) < stop) { clock.Tick(world, Fine); min = Math.Min(min, Need(world, rafael, "bladder")); }

        Assert.True(min < 6, $"sem o dado a refeição segue ({min:F0})"); // prova que o teste acima depende do dado
    }

    [Fact]
    public void The_free_will_body_in_a_long_use_is_interrupted_by_a_critical_need_and_the_use_comes_back_after()
    {
        var (world, clock, _, marina, _) = Playing();
        var tv = PieceOf(world, marina, "tv");
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        SetNeed(world, marina, "bladder", 13);
        Assert.True(ObjectUsage.Begin(world, ctx, marina, tv.Building, tv.Piece, "watch").IsSuccess);
        bool toilet = false, watchedAgain = false;
        long stop = Now(world) + 2 * WorldMillis.PerHour;
        while (Now(world) < stop)
        {
            clock.Tick(world, Fine);
            if (marina.BodyTask is { Use: "toilet" }) toilet = true;
            else if (toilet && marina.BodyTask is { Use: "watch" }) watchedAgain = true;
        }

        Assert.True(toilet, "interrompeu a TV e foi ao vaso");
        Assert.True(watchedAgain, "retomou a TV depois (resume)");
        Assert.True(Need(world, marina, "bladder") > 60);
    }

    [Fact]
    public void A_player_order_is_not_interrupted_when_free_will_is_off()
    {
        var (world, clock, _, marina, _) = Playing();
        CriticalNeeds.SetFreeWill(world, marina, false);
        var tv = PieceOf(world, marina, "tv");
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        SetNeed(world, marina, "bladder", 13);
        Assert.True(ObjectUsage.Begin(world, ctx, marina, tv.Building, tv.Piece, "watch").IsSuccess);
        bool toilet = false;
        long stop = Now(world) + 20 * 60_000;
        while (Now(world) < stop) { clock.Tick(world, Fine); if (marina.BodyTask is { Use: "toilet" }) toilet = true; }

        Assert.False(toilet);
    }

    [Fact]
    public void Woken_in_the_night_by_the_bladder_the_free_will_body_goes_back_to_sleep()
    {
        var (world, clock, _, marina, _) = Playing(startHour: 23);
        SetNeed(world, marina, "sleep", 45);
        SetNeed(world, marina, "bladder", 70);
        long until = Now(world) + 3 * WorldMillis.PerHour;
        while (Now(world) < until && marina.CurrentAction != ActionType.Sleep) clock.Tick(world, Fine);
        Assert.Equal(ActionType.Sleep, marina.CurrentAction);
        SetNeed(world, marina, "bladder", 11); // abaixo do crítico, com o sono ainda acima do dele
        bool toilet = false, backToSleep = false;
        long stop = Now(world) + 2 * WorldMillis.PerHour;
        while (Now(world) < stop)
        {
            clock.Tick(world, Fine);
            if (marina.BodyTask is { Use: "toilet" }) toilet = true;
            if (toilet && marina.CurrentAction == ActionType.Sleep) backToSleep = true;
        }

        Assert.True(toilet);
        Assert.True(backToSleep, "voltou a dormir depois do vaso");
    }

    [Fact]
    public void Releasing_a_sleeping_body_leaves_it_asleep_and_the_engine_wakes_it_now()
    {
        var (world, clock, service, marina, _) = Playing(startHour: 23);
        SetNeed(world, marina, "sleep", 40);
        long until = Now(world) + 3 * WorldMillis.PerHour;
        while (Now(world) < until && marina.CurrentAction != ActionType.Sleep) clock.Tick(world, Fine);
        Assert.Equal(ActionType.Sleep, marina.CurrentAction);

        Assert.True(service.ReleaseDead(world, "alan").IsSuccess);

        Assert.Null(marina.ControllerId);
        Assert.Equal(ActionType.Sleep, marina.CurrentAction); // antes: Idle, e ficava horas sem decidir (sono 14 a 17)
    }

    // --- 3. humor, habilidades e móvel que não cabe ---

    [Fact]
    public void The_mood_says_its_main_cause_from_the_engine_a_moment_or_the_lowest_need()
    {
        var (world, _, _, marina, _) = Playing();
        SetNeed(world, marina, "bladder", 3);

        var mood = MoodMechanic.ViewOf(world, marina, Now(world))!;

        Assert.False(string.IsNullOrEmpty(mood.Reason), "o humor tem causa");
        Assert.True(mood.Reason == "Bexiga baixa (3%)" || mood.Moments.Any(m => m.Name == mood.Reason), $"causa vinda do motor: {mood.Reason}");
        SetNeed(world, marina, "bladder", 90); // tudo bem: sem momento nem necessidade baixa, o motor não inventa causa
        foreach (var id in new[] { "hunger", "thirst", "sleep", "social", "hygiene", "fun" }) SetNeed(world, marina, id, 90);
        var calm = MoodMechanic.ViewOf(world, marina, Now(world))!;
        Assert.True(calm.Reason is null || calm.Moments.Any(m => m.Name == calm.Reason), $"sem necessidade baixa só um momento explica: {calm.Reason}");
    }

    [Fact]
    public void Skill_names_come_from_the_scenario_data_not_a_generic_craft_word()
    {
        var (world, _, _, _, _) = Playing();
        var careers = world.ObjectCatalog!.Careers!;

        Assert.Equal("Administração", careers.SkillNameOf(1));
        Assert.Equal("Didática", careers.SkillNameOf(2));
        Assert.Null(careers.SkillNameOf(99));
    }

    [Fact]
    public void A_piece_that_does_not_fit_says_which_piece_takes_the_room_and_what_to_do()
    {
        var (world, _, _, marina, _) = Playing();
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var catalog = world.ObjectCatalog!;

        string why = LivingWorld.Simulation.Objects.HomeFit.WhyNot(house, catalog, catalog.Home!, "bathtub");

        Assert.Contains("banheiro", why);
        Assert.Contains("Venda ou mova", why); // diz o que fazer, e qual peça ocupa o cômodo
        Assert.Contains("amplie a casa", why);
    }
}
