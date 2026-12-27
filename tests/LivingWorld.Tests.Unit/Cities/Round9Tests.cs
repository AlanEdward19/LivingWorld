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
        world.ClearOpeningPass(); // #290: estes testes montam o estado depois de criar o mundo e medem o que vem depois; a passada de abertura (testada em Round18Tests) decidiria por cima do que montam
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
    }

    [Fact]
    public void Without_the_interrupt_data_the_partner_keeps_eating_as_before()
    {
        var (world, clock, _, _, rafael) = Playing(edit: root =>
        {
            SandboxFixtures.WithoutFaith(root); // #305: sem o plano do dia não há onde pôr a reza
            root["NeedCritical"] = new JsonObject
            {
                ["below"] = new JsonObject { ["hygiene"] = 14, ["fun"] = 10, ["hunger"] = 18, ["thirst"] = 18, ["sleep"] = 12, ["social"] = 8 }, // #275: o parceiro se cuida pelo mesmo caminho do corpo livre: sem a bexiga no dado crítico (nem o interrupt) a refeição segue
                ["freeWillDefault"] = true,
            };
            SandboxFixtures.WithoutMaking304(root); // #304: a peça nova se compra pela vontade (DayPlan.goals), que sai aqui
            root["DayPlan"] = new JsonObject { ["habits"] = new JsonArray() }; // #278: o teste é do caminho de antes do plano do dia: o DayPlan (dado separado do crítico) solta o cuidado na rotina de trabalho (careDuring) e antecipa a bexiga; sem plano, o parceiro segue como antes. O crítico em si (ceia, retryMin) não depende dele
        });
        SetNeed(world, rafael, "bladder", 30);
        rafael.SetHunger(30, world.CurrentDate.TotalHours);
        double min = 100;
        long stop = Now(world) + 6 * WorldMillis.PerHour;
        while (Now(world) < stop) { clock.Tick(world, Fine); min = Math.Min(min, Need(world, rafael, "bladder")); }

        Assert.True(min < 12, $"sem o dado a refeição segue ({min:F0})"); // #275: abaixo da metade do limite de urgência (12,5) o parceiro já se cuida pelo caminho antigo (TryCare); o teste de cima fixa o nível em 12 // prova que o teste acima depende do dado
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
        Assert.Contains(world.Careers!.Notices, n => n.Npc == marina.Id.Value && n.Kind == CriticalNeeds.AutoKind && n.Text.Contains("interrompeu")); // o aviso é do corpo do jogador
        Assert.True(watchedAgain, "retomou a TV depois (resume)");
        Assert.True(Need(world, marina, "bladder") > 60);
    }

    /// <summary>A bexiga cruza o nível de interromper (<c>interrupt.below</c>, 12) em <paramref name="minutes"/> minutos de mundo, pela queda da própria pessoa.</summary>
    private static void BladderCrossesIn(WorldState world, Npc npc, double minutes) =>
        SetNeed(world, npc, "bladder", 12 + npc.ExtraNeeds!["bladder"].DecayRatePerHour * minutes / 60.0);

    [Fact]
    public void Cooking_gives_way_to_a_critical_bladder_and_the_cooking_comes_back_after()
    {
        // #273 (8º teste): "cozinhar 2 a 3 h sem parar com a bexiga caindo a 0": o fogão não atende a bexiga, então ela interrompe o preparo, o corpo vai ao vaso e volta a cozinhar (resume)
        var (world, clock, _, marina, _) = Playing();
        var stove = PieceOf(world, marina, "stove");
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        BladderCrossesIn(world, marina, 3);
        var cooking = ObjectUsage.Begin(world, ctx, marina, stove.Building, stove.Piece, "cook");
        Assert.True(cooking.IsSuccess, cooking.Error);
        bool toilet = false, cookedAgain = false;
        long stop = Now(world) + WorldMillis.PerHour;
        while (Now(world) < stop)
        {
            clock.Tick(world, Fine);
            if (marina.BodyTask is { Use: "toilet" }) toilet = true;
            else if (toilet && marina.BodyTask is { Use: "cook" }) cookedAgain = true;
        }

        Assert.True(toilet, "interrompeu o preparo e foi ao vaso");
        Assert.Contains(world.Careers!.Notices, n => n.Npc == marina.Id.Value && n.Kind == CriticalNeeds.AutoKind && n.Text.Contains("interrompeu"));
        Assert.True(cookedAgain, "voltou ao fogão depois (resume)");
    }

    [Fact]
    public void A_social_interaction_gives_way_to_a_critical_bladder()
    {
        // #273: a interação do catálogo em curso (a tarefa "social" do corpo) também cede: o corpo larga o outro e vai ao vaso
        var (world, clock, _, marina, rafael) = Playing();
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        var begun = SocialInteractions.Start(world, ctx, rafael, marina, "chat"); // quem o jogador conduz aceita
        Assert.True(begun.IsSuccess && begun.Value!.Accepted, begun.Error ?? begun.Value?.Note);
        while (marina.BodyTask is { Action: SocialInteractions.Action, Doing: false }) clock.Tick(world, Fine);
        Assert.True(marina.BodyTask is { Action: SocialInteractions.Action }, "a conversa começou");
        BladderCrossesIn(world, marina, 0.1);
        bool toilet = false;
        long stop = Now(world) + 30 * 60_000;
        while (Now(world) < stop && !toilet)
        {
            clock.Tick(world, Fine);
            toilet = marina.BodyTask is { Use: "toilet" };
        }

        Assert.True(toilet, "largou a conversa e foi ao vaso");
        string label = CriticalNeeds.RulesOf(world)!.Interrupt!.Labels!["Socialize"];
        Assert.Contains(world.Careers!.Notices, n => n.Npc == marina.Id.Value && n.Kind == CriticalNeeds.AutoKind && n.Text.Contains($"interrompeu {label}"));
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
        SetNeed(world, marina, "bladder", 90); // tudo bem: sem momento nem necessidade abaixo da linha, a causa é a mais baixa de todas (#274: o humor nunca fica sem causa)
        foreach (var id in new[] { "hunger", "thirst", "sleep", "social", "hygiene", "fun" }) SetNeed(world, marina, id, 90);
        var calm = MoodMechanic.ViewOf(world, marina, Now(world))!;
        Assert.True(calm.Moments.Any(m => m.Name == calm.Reason) || calm.Reason!.Contains("mais baixa"), $"um momento ou a necessidade mais baixa explica: {calm.Reason}");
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

    // --- 4. dinheiro com destino: versões melhores com efeito real ---

    private static double SleepRateOfTheNight(string? buy)
    {
        var (world, clock, service, marina, _) = Playing(startHour: 20, seed: 2734);
        if (buy is not null) Round8Tests.WithPiece(world, clock, service, marina, buy);
        service.Interrupt(world, "alan");
        long stop = Now(world) + 30 * WorldMillis.PerHour;
        while (Now(world) < stop && marina.CurrentAction != ActionType.Sleep)
        {
            foreach (var id in new[] { "sleep", "bladder", "hygiene", "hunger", "thirst" }) SetNeed(world, marina, id, id == "sleep" ? 35 : 90);
            clock.Tick(world, 60_000);
        }

        Assert.Equal(ActionType.Sleep, marina.CurrentAction);
        return -marina.SleepNeed.DecayRatePerHour;
    }

    [Fact]
    public void A_better_bed_from_the_store_makes_the_night_recover_more_sleep_per_hour()
    {
        double plain = SleepRateOfTheNight(null);
        double deluxe = SleepRateOfTheNight("bed-deluxe");

        Assert.True(plain > 0);
        Assert.Equal(plain * 1.4, deluxe, 3); // o efeito sleep:0.4 do descritor, em dado
    }

    /// <summary>#358 (AD-303): o fogão cozinha para quantos comem (<c>Spoilage.items[].perEater</c>, até o que rende). O fogão melhor rende mais refeição com a mesma comida para a casa que come três
    /// porções (montado: <c>perEater</c> 1,5 no casal); o casal do dado come duas e os dois fogões fazem duas, o profissional com uma crua só (antes fazia a terceira, que envelhecia na geladeira):
    /// nos dois braços ele rende mais refeição por comida crua que o simples.</summary>
    [Theory]
    [InlineData(1.5, 2, 3, 2)]
    [InlineData(0, 2, 2, 1)]
    public void A_better_stove_from_the_store_cooks_more_meal_from_the_same_food_and_the_cook_prefers_it(double perEater, int plainMade, int betterMade, long betterRaw)
    {
        var (world, clock, service, marina, _) = Playing(startHour: 8, edit: perEater <= 0 ? null : root =>
        {
            var spoilage = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Spoilage"]!.DeepClone();
            spoilage["items"]!.AsArray().Single(i => (int)i!["resource"]! == 3)!["perEater"] = perEater;
            root["Spoilage"] = spoilage;
        });
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var household = world.FindHousehold(marina.Household!.Value)!;
        var meal = new LivingWorld.Domain.Geography.ResourceType(3);
        var food = new LivingWorld.Domain.Geography.ResourceType(1);
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        service.Interrupt(world, "alan");
        CriticalNeeds.SetFreeWill(world, marina, false); // com o livre-arbítrio ela come a refeição assim que acaba de cozinhar (#279: o uso que termina acorda o corpo) e a conta da panela se perde
        (int Made, long Raw) Cook(int piece, string use)
        {
            household.Deposit(food, 10);
            long before = household.Stock.GetValueOrDefault(meal), raw = household.Stock.GetValueOrDefault(food);
            Assert.True(ObjectUsage.Begin(world, ctx, marina, house.Id.Value, piece, use).IsSuccess);
            for (int i = 0; i < 3600 && ObjectUsage.Active(marina); i++) clock.Tick(world, 1000);
            return ((int)(household.Stock.GetValueOrDefault(meal) - before), raw - household.Stock.GetValueOrDefault(food));
        }

        var pieces = HomeFurniture.Of(house, world.ObjectCatalog!);
        int plainStove = Enumerable.Range(0, pieces.Count).First(i => pieces[i].Id == "stove");
        var plain = Cook(plainStove, "cook");
        var (_, _, pro) = Round8Tests.WithPiece(world, clock, service, marina, "stove-pro");
        var better = Cook(pro, "cook");

        Assert.Equal((plainMade, 2L), plain);
        Assert.Equal((betterMade, betterRaw), better);
        Assert.True((double)better.Made / better.Raw > (double)plain.Made / plain.Raw, $"o profissional rende {better} e o simples {plain}");
    }

    [Fact]
    public void The_better_pieces_cost_more_than_the_basics_and_are_in_the_scenario_data()
    {
        var (world, _, _, _, _) = Playing();
        var home = world.ObjectCatalog!.Home!;

        Assert.True(home.Item("bed-deluxe")!.Price > home.Item("bed")!.Price);
        Assert.True(home.Item("stove-pro")!.Price > home.Item("stove")!.Price);
    }

    // --- 5. conta atrasada corta o serviço (o 8º teste jogou 6 dias sem ver o corte: o jogador pagava) ---

    [Fact]
    public void A_bill_nobody_pays_gets_a_fee_and_then_the_service_is_cut_in_the_sandbox_scenario()
    {
        var (world, clock, _, marina, _) = Playing(startHour: 7, edit: root => SandboxFixtures.WithoutMealsOut349(root)["NeedCritical"] = new JsonObject // #349: na agenda em que o Rafael só lembra da conta no dia 9 (com a comida de fora ele a paga no dia 4, em dia)
        {
            ["below"] = new JsonObject { ["bladder"] = 14, ["hygiene"] = 14, ["hunger"] = 18, ["thirst"] = 18, ["sleep"] = 12 },
            ["freeWillDefault"] = true, // sem `payBills` (#274, #275): com ele o corpo livre e o parceiro pagam a conta vencida; aqui ninguém paga
        });
        CriticalNeeds.SetFreeWill(world, marina, false);
        long stop = Now(world) + 10 * 24 * WorldMillis.PerHour;
        while (Now(world) < stop && !world.Careers!.Notices.Any(n => n.Kind == "bill-cut")) clock.Tick(world, 5 * 60_000);

        Assert.Contains(world.Careers!.Notices, n => n.Kind == "bill-cut"); // o aviso da multa já saiu do livro (40 avisos); o corte é o que fica
        Assert.Contains(world.Careers.Bills, b => b.Cut && b.Fee > 0); // multa cobrada e serviço cortado
        Assert.NotNull(marina);
    }
}
