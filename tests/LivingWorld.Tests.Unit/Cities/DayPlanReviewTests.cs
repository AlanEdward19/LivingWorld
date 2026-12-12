using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#278 (rodada 14): o que a revisão achou, um teste por achado. Cada um falha sem a correção que ele guarda (conferido desfazendo-a): a despertar do depósito com todos fora, o hash dos prédios no abandono do pedido,
/// uma compra por domicílio por dia, a janela que sai do dia, o móvel velho em uso, o que não cabe, o presente na entrega, a marca no livro de hábitos e o porquê da visita.</summary>
public class DayPlanReviewTests
{
    private const long Hour = WorldMillis.PerHour;
    private const long DayMs = 24L * Hour;

    /// <summary>O plano do catálogo com o ajuste de <paramref name="edit"/>, posto no cenário.</summary>
    private static Action<JsonObject> Plan(Action<JsonObject> edit) => root =>
    {
        var all = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        var plan = JsonNode.Parse(all["DayPlan"]!.ToJsonString())!.AsObject();
        edit(plan);
        root["DayPlan"] = plan;
    };

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static Building HouseOf(Run run) => run.World.FindBuilding(run.World.FindHousehold(run.Marina.Household!.Value)!.Dwelling!.Value)!;

    /// <summary>Pede e entrega a cama melhor, marcada como pedido do plano de <paramref name="buyer"/>; devolve o pedido (no depósito).</summary>
    private static Parcel PlanOrder(Run run, Npc buyer, string buy = "bed-deluxe")
    {
        var (world, house) = (run.World, HouseOf(run));
        buyer.CreditWallet(new Money(900));
        var ctx = Ctx(world);
        Assert.True(HomeCommands.Apply(world, ctx, buyer, house.Id.Value, $"buy:{buy}").IsSuccess);
        var order = house.Edit!.Parcels.Last();
        Assert.True(HomeCommands.Apply(world, ctx, buyer, house.Id.Value, $"deliver:{order.Seq}").IsSuccess);
        int at = house.Edit.Parcels.FindIndex(p => p.Seq == order.Seq);
        house.Edit.Parcels[at] = house.Edit.Parcels[at] with { Buyer = buyer.Id.Value, Where = "depot" }; // o entregador já chegou
        house.Edit.Touch();
        world.TouchBuildings();
        return house.Edit.Parcels[at];
    }

    // --- P1-a: o depósito com todos fora não acorda a cada minuto ---

    [Fact]
    public void A_depot_order_with_everyone_out_wakes_at_the_return_and_at_home_after_the_place_minutes()
    {
        var run = Couple(body: false, startHour: 3, seed: 2781);
        var (world, marina) = (run.World, run.Marina);
        var order = PlanOrder(run, marina);
        Assert.Equal("depot", order.Where);
        long now = world.CurrentDate.TotalMilliseconds;
        var goals = HomePlan.Of(world)!.Goals!;
        Assert.True(CriticalNeeds.AtHomeNow(world, marina));
        Assert.Equal(now + goals.PlaceMin * 60_000L, HomePlan.NextGoalsMs(world, marina, now)); // em casa: logo

        var job = world.Careers!.JobOf(marina.Id.Value)!;
        job.ReturnMs = now + 5 * Hour; // fora, no turno
        Assert.Equal(job.ReturnMs, HomePlan.NextGoalsMs(world, marina, now)); // antes: +1 min, a cada minuto, por horas
    }

    // --- P1-b: a marca do comprador entra no hash dos prédios mesmo no abandono ---

    [Fact]
    public void Giving_up_an_order_that_does_not_fit_keeps_the_buildings_hash_fresh_and_says_so()
    {
        var run = Couple(body: false, startHour: 3, seed: 2782);
        var (world, marina) = (run.World, run.Marina);
        var house = HouseOf(run);
        PlanOrder(run, marina);
        int at = house.Edit!.Parcels.FindIndex(p => p.Buyer is not null);
        house.Edit.Parcels[at] = house.Edit.Parcels[at] with { Id = "peca-sem-lugar" }; // uma peça que não tem onde ficar: o plano desiste dela
        house.Edit.Touch();
        world.TouchBuildings();
        string warm = WorldSnapshot.CanonicalHash(world); // o hash esquentou com a marca posta
        Assert.True(GoalsAt(world, Ctx(world), marina, world.CurrentDate.TotalMilliseconds));
        Assert.DoesNotContain(house.Edit!.Parcels, p => p.Buyer is not null); // desistiu: a marca saiu
        Assert.NotEqual(warm, WorldSnapshot.CanonicalHash(world)); // a marca saiu do depósito: o hash tem de mudar
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)))); // antes: o hash velho (a marca no cache)
        Assert.Equal(1, HomeFurniture.Of(house, world.ObjectCatalog!).Count(p => p.Spot is not null && p.Id == "bed")); // a cama velha fica
        Assert.Contains(world.Careers!.Notices, n => n.Kind == HomePlan.NoticeKind && n.Text.Contains("peca-sem-lugar"));
    }

    /// <summary>#280: a marca do comprador é parte do hash dos prédios: uma cópia do mundo com a marca tirada À MÃO tem de dar outro hash (sem aviso nem desistência no meio). Assim a desistência, que só limpa a marca, não pode deixar o hash velho.</summary>
    [Fact]
    public void The_buyer_mark_is_part_of_the_buildings_hash_so_clearing_it_by_hand_changes_the_hash()
    {
        var run = Couple(body: false, startHour: 3, seed: 2782);
        var (world, marina) = (run.World, run.Marina);
        PlanOrder(run, marina);
        string marked = WorldSnapshot.CanonicalHash(world);
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(marked, WorldSnapshot.CanonicalHash(copy)); // a cópia é fiel (com a marca)
        var home = copy.FindBuilding(copy.FindHousehold(copy.FindNpc(marina.Id)!.Household!.Value)!.Dwelling!.Value)!;
        int at = home.Edit!.Parcels.FindIndex(p => p.Buyer is not null);
        Assert.True(at >= 0);
        home.Edit.Parcels[at] = home.Edit.Parcels[at] with { Buyer = null }; // a marca tirada à mão, sem passar pelo plano
        home.Edit.Touch();
        copy.TouchBuildings();
        Assert.NotEqual(marked, WorldSnapshot.CanonicalHash(copy));
    }

    [Fact]
    public void An_old_bed_in_use_is_not_sold_and_the_next_look_is_the_retry_minutes_not_the_next_minute()
    {
        var run = Couple(body: false, startHour: 3, seed: 2783);
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        var house = HouseOf(run);
        PlanOrder(run, marina);
        var catalog = world.ObjectCatalog!;
        int bed = HomeFurniture.Of(house, catalog).ToList().FindIndex(p => p.Spot is not null && p.Id == "bed");
        Assert.True(bed >= 0);
        long at0 = world.CurrentDate.TotalMilliseconds;
        rafael.SetBodyTask(new BodyTask(ObjectUsage.Action, at0, at0 + 8 * Hour) { Use = "sleep", Building = house.Id.Value, Piece = bed, LastMs = at0 }); // dorme nela
        Assert.True(HomeCommands.Busy(world, house, bed));
        long now = world.CurrentDate.TotalMilliseconds;
        Assert.False(GoalsAt(world, Ctx(world), marina, now));
        Assert.Equal(1, HomeFurniture.Of(house, catalog).Count(p => p.Spot is not null && p.Id == "bed")); // em uso: não vendeu
        Assert.Contains(house.Edit!.Parcels, p => p.Buyer == marina.Id.Value); // a peça espera no depósito
        Assert.Equal(now + HomePlan.Of(world)!.Goals!.PlaceRetryMin * 60_000L, HomePlan.NextGoalsMs(world, marina, now));
    }

    // --- uma compra por domicílio por dia, longe de casa e abaixo da idade nada ---

    private static Action<JsonObject> EagerGifts => Plan(p =>
    {
        var goals = p["goals"]!.AsObject();
        goals["reserve"] = 0;
        goals["maxPending"] = 5;
        goals["traitScale"] = 0;
        var items = new JsonArray();
        foreach (var id in new[] { "gift-plant", "gift-painting" })
        {
            var item = JsonNode.Parse(goals["items"]!.AsArray().Single(i => i!["id"]!.GetValue<string>() == id)!.ToJsonString())!.AsObject();
            item["chance"] = 100;
            item["traits"] = new JsonObject();
            items.Add(item);
        }

        goals["items"] = items;
    });

    /// <summary>#281: o olhar das compras é de quem está de pé e sem sono pedindo cama; estes testes saltam o relógio (a noite, o dia seguinte) sem viver as horas, então a pessoa chega descansada ao instante olhado.</summary>
    private static bool GoalsAt(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        npc.SetSleep(90, nowMs / Hour);
        return HomePlan.Goals(world, ctx, npc, nowMs);
    }

    /// <summary>#281: rever os desejos só vale depois de <c>rhythm.reviewAfterAwakeMin</c> acordada (estado, não hora). Controle: <c>reviewAfterAwakeMin = 840</c> adia a olhada.</summary>
    [Fact]
    public void Goals_are_reviewed_only_after_enough_time_awake_and_only_when_the_data_says_so()
    {
        bool Reviews(int? reviewAfterMin, double awakeHours)
        {
            var run = Couple(body: false, startHour: 3, seed: 2786, edit: root => { EagerGifts(root); if (reviewAfterMin is { } m) root["DayPlan"]!["rhythm"]!["reviewAfterAwakeMin"] = m; });
            var (world, marina) = (run.World, run.Marina);
            marina.CreditWallet(new Money(5000));
            long wake = Rhythm.AnchorMs(world, marina, world.CurrentDate.TotalMilliseconds + 20 * Hour);
            return GoalsAt(world, Ctx(world), marina, wake + (long)(awakeHours * Hour));
        }

        Assert.True(Reviews(null, 11));
        Assert.False(Reviews(840, 11)); // o botão do dado: exigir 14 h de pé adia a olhada
        Assert.True(Reviews(840, 15));
    }

    private static long Evening(WorldState world, long dayOffset = 0) => world.CurrentDate.TotalMilliseconds / DayMs * DayMs + dayOffset * DayMs + 19 * Hour + 5 * 60_000L;

    [Fact]
    public void The_household_buys_once_a_day_between_the_two_spouses_and_again_after_the_wish_gap()
    {
        var run = Couple(body: false, startHour: 3, seed: 2784, edit: EagerGifts);
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        marina.CreditWallet(new Money(5000));
        rafael.CreditWallet(new Money(5000));
        var ctx = Ctx(world);
        Assert.True(GoalsAt(world, ctx, marina, Evening(world)));
        int ordered = HouseOf(run).Edit!.Parcels.Count;
        Assert.False(GoalsAt(world, ctx, rafael, Evening(world))); // o cônjuge não compra outra na segunda olhada
        Assert.Equal(ordered, HouseOf(run).Edit!.Parcels.Count);
        Assert.Contains(world.Careers!.GoalsBought!, g => g.Household == marina.Household!.Value.Value && g.Day == Evening(world) / DayMs);
        Assert.False(GoalsAt(world, ctx, rafael, Evening(world, 1))); // #289 (AD-321): o presente sem falta sentida não volta no dia seguinte (goals.wishGapDays)
        Assert.True(GoalsAt(world, ctx, rafael, Evening(world, 7))); // passado o intervalo do dado, sim
    }

    [Fact]
    public void Nobody_buys_away_from_home_or_below_the_age_in_the_data()
    {
        var run = Couple(body: false, startHour: 3, seed: 2785, edit: EagerGifts);
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        marina.CreditWallet(new Money(5000));
        rafael.CreditWallet(new Money(5000));
        world.Careers!.JobOf(marina.Id.Value)!.ReturnMs = world.CurrentDate.TotalMilliseconds + 5 * Hour;
        Assert.False(GoalsAt(world, Ctx(world), marina, Evening(world))); // no trabalho
        Assert.Empty(HouseOf(run).Edit?.Parcels ?? []);
        Assert.DoesNotContain(world.Careers.GoalsBought ?? [], g => g.Household == marina.Household!.Value.Value);

        var young = Couple(body: false, startHour: 3, seed: 2786, edit: root => { EagerGifts(root); root["DayPlan"]!["goals"]!["minAgeYears"] = 100; });
        young.Marina.CreditWallet(new Money(5000));
        Assert.False(GoalsAt(young.World, Ctx(young.World), young.Marina, Evening(young.World)));
    }

    [Fact]
    public void The_gift_is_felt_on_delivery_into_place_not_on_the_purchase()
    {
        var run = Couple(body: false, startHour: 3, seed: 2787, edit: EagerGifts);
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        marina.CreditWallet(new Money(5000));
        bool Felt() => world.Relationships.TryGetValue(new RelationshipKey(marina.Id, rafael.Id), out var rel) && rel.LastSocial == "compliment";
        Assert.False(Felt());
        long now = Evening(world);
        Assert.True(GoalsAt(world, Ctx(world), marina, now)); // comprou (e pediu a entrega)
        Assert.True(HouseOf(run).Edit!.Parcels.Any(p => p.Buyer is not null), "o pedido existe e é do plano");
        Assert.False(Felt(), "comprar não é entregar: o presente só vale quando a peça entra no lugar");
        long stop = world.CurrentDate.TotalMilliseconds + 60 * Hour;
        while (world.CurrentDate.TotalMilliseconds < stop && HouseOf(run).Edit!.Added.Count == 0) run.Host.Cycle(run.Service);
        Assert.True(HouseOf(run).Edit!.Added.Count > 0);
        Assert.True(Felt());
    }

    // --- a janela do hábito nunca sai do dia ---

    [Fact]
    public void A_habit_window_that_does_not_follow_the_wake_is_refused_by_the_loader_and_the_shipped_ones_stay_in_order_inside_one_waking_day()
    {
        var all = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        string? Error(Action<JsonObject> edit)
        {
            var plan = JsonNode.Parse(all["DayPlan"]!.ToJsonString())!.AsObject();
            edit(plan);
            var r = HomePlanLoader.Parse(plan, id => id is "hunger" or "thirst" or "bladder" or "hygiene" or "sleep" or "social" or "fun");
            return r.IsSuccess ? null : r.Error;
        }

        Assert.Null(Error(_ => { }));
        Assert.Contains("afterWakeMin", Error(p => p["habits"]![0]!["afterWakeMin"] = 5000.0)); // a janela é depois do acordar, não uma hora do relógio (#281)
        Assert.Contains("afterWakeMin", Error(p => { p["habits"]![0]!.AsObject().Remove("afterWakeMin"); p["habits"]![0]!["from"] = 6.5; p["habits"]![0]!["to"] = 9.5; })); // o relógio antigo não vale mais
        Assert.Contains("rhythm", Error(p => p.Remove("rhythm"))); // sem o ritmo da pessoa não há de onde vir o acordar

        var run = Couple(body: false, startHour: 5, seed: 277);
        var plan = HomePlan.Of(run.World)!;
        foreach (var npc in new[] { run.Marina, run.Rafael })
            for (long day = 0; day < 14; day++)
            {
                long noon = day * DayMs + 12 * Hour;
                var windows = plan.Habits.Select(h => HomePlan.Window(run.World, npc, plan, h, noon)).ToList();
                for (int i = 0; i < windows.Count; i++)
                {
                    Assert.True(windows[i].To - windows[i].From == (long)(plan.Habits[i].SpanMin * 60_000), $"{npc.Name} {plan.Habits[i].Id} dia {day}: a duração é a do dado");
                    if (i > 0) Assert.True(windows[i].From > windows[i - 1].From, $"{npc.Name} dia {day}: as refeições vêm em ordem");
                }

                Assert.True(windows[^1].To - windows[0].From <= 18 * Hour, $"{npc.Name} dia {day}: o dia de vigília cabe em 18 h");
            }
    }

    // --- o livro de hábitos ---

    [Fact]
    public void The_habit_book_forgets_the_dead_and_the_habits_the_plan_no_longer_has_and_is_found_by_index()
    {
        var run = Couple(body: false, startHour: 7, seed: 2788);
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        var book = world.CareersLedger();
        book.MarkHabitDone(marina.Id.Value, "lunch", 3, 3 * DayMs + 12 * Hour);
        book.MarkHabitDone(rafael.Id.Value, "lunch", 3, 3 * DayMs + 12 * Hour);
        book.MarkHabitDone(rafael.Id.Value, "habito-que-sumiu", 3, 3 * DayMs);
        Assert.Equal(3, book.HabitDoneOf(rafael.Id.Value, "lunch")!.Day);
        Assert.Null(book.HabitDoneOf(rafael.Id.Value, "breakfast"));
        rafael.Die(world.CurrentDate);
        HomePlan.Prune(world);
        Assert.NotNull(book.HabitDoneOf(marina.Id.Value, "lunch"));
        Assert.Null(book.HabitDoneOf(rafael.Id.Value, "lunch")); // morreu
        book.MarkHabitDone(marina.Id.Value, "habito-que-sumiu", 3, 3 * DayMs);
        HomePlan.Prune(world);
        Assert.Null(book.HabitDoneOf(marina.Id.Value, "habito-que-sumiu")); // o plano não o tem mais
    }

    [Fact]
    public void Eating_at_the_world_path_and_on_a_shift_break_marks_the_habit_where_the_need_is_served()
    {
        var run = Couple(body: false, startHour: 7, seed: 2789);
        var (world, marina) = (run.World, run.Marina);
        var plan = HomePlan.Of(world)!;
        var lunch = plan.Habits.Single(h => h.Id == "lunch");
        var (from, to) = HomePlan.Window(world, marina, plan, lunch, world.CurrentDate.TotalMilliseconds);
        long day = HomePlan.WindowDay(world, (from, to));
        long now = (from + to) / 2;
        Assert.Null(world.Careers?.HabitDoneOf(marina.Id.Value, "lunch"));
        HomePlan.NoteServed(world, marina, "hunger", now); // o ponto único: quem serve a necessidade (comer, pausa do turno, ordem do jogador, caminho do mundo) chama isto
        Assert.Equal(day, world.Careers!.HabitDoneOf(marina.Id.Value, "lunch")!.Day);
        HomePlan.NoteServed(world, marina, "hunger", now + 10 * 60_000L);
        Assert.Equal(now, world.Careers.HabitDoneOf(marina.Id.Value, "lunch")!.AtMs); // só a primeira vez do dia conta
    }

    // --- o porquê da visita guarda o motivo, não só "recusou" ---

    [Fact]
    public void The_why_of_a_visit_that_gave_up_is_the_specific_code_text_and_the_unknown_falls_back_to_refused()
    {
        var run = Couple(body: false, startHour: 7, seed: 2790);
        var rules = Visits.RulesOf(run.World)!;
        Assert.Equal("ninguém atendeu a porta", Visits.WhyText(rules, "noAnswer"));
        Assert.Equal("não estava recebendo", Visits.WhyText(rules, "refused"));
        Assert.Equal("não estava recebendo", Visits.WhyText(rules, "codigo-que-nao-existe"));
        var term = rules.Welcome.Terms.First(t => t.Reason is not null);
        Assert.Equal(term.Reason, Visits.WhyText(rules, term.Of)); // o motivo do termo da aceitação que mais pesou
    }

    // --- canônico: salvar no meio do dia e carregar dá o mesmo mundo ---

    [Fact]
    public void Saving_at_half_past_noon_with_a_habit_a_depot_order_and_a_visit_intent_and_loading_gives_the_same_world_after_fourteen_hours()
    {
        var run = Couple(body: false, startHour: 12, seed: 2791);
        var (world, clock, marina, rafael) = (run.World, run.Clock, run.Marina, run.Rafael);
        world.UsePlayers(null);
        long now = world.CurrentDate.TotalMilliseconds;
        var job = world.Careers!.JobOf(marina.Id.Value)!;
        var def = CareerWork.CatalogOf(world)!.Find(job.Career)!;
        _ = CareerWork.CommuteMsOf(world, marina, def, job.Employer); // a memória do deslocamento guardada com a personalidade de antes
        marina.ImprintPersonality(marina.Personality with { Conscientiousness = 5 }); // a personalidade muda depois: nada de memória fora do livro decide o resultado
        HomePlan.NoteServed(world, rafael, "hunger", now);
        PlanOrder(run, marina);
        (world.CareersLedger().VisitIntents ??= []).Add(new VisitIntent { Visitor = rafael.Id.Value, Host = marina.Id.Value, HomeId = marina.Household!.Value.Value, FromHome = rafael.Household!.Value.Value, FirstMs = now, LastMs = now, Tries = 1, Why = "refused" });
        world.CareersChanged();
        for (int i = 0; i < 6; i++) clock.Tick(world, 300_000);
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        copy.UsePlayers(null);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
        Assert.NotNull(copy.Careers!.HabitDoneOf(rafael.Id.Value, "lunch"));
        Assert.Contains(copy.Careers.VisitIntents!, v => v.Why == "refused");
        long stop = world.CurrentDate.TotalMilliseconds + 14 * Hour;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            clock.Tick(world, 300_000);
            clock.Tick(copy, 300_000);
        }

        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
    }
}
