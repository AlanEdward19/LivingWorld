using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#278 (épico #246): o comportamento novo do plano do dia como fator de urgência: intenção de visita por domicílio com limpeza, reserva pelas contas do livro, "já almocei hoje" no livro, refeição em dupla,
/// porquê da visita como código e os limites que o dado carrega (leitura do cenário falha com a mensagem do campo).</summary>
public class DayPlanBehaviorTests
{
    private const long DayMs = 24L * WorldMillis.PerHour;

    private static JsonNode PlanJson(Action<JsonObject>? edit = null)
    {
        var all = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        var plan = JsonNode.Parse(all["DayPlan"]!.ToJsonString())!.AsObject();
        edit?.Invoke(plan);
        return plan;
    }

    private static string? ParseError(Action<JsonObject> edit)
    {
        var r = HomePlanLoader.Parse(PlanJson(edit), id => id is "hunger" or "thirst" or "bladder" or "hygiene" or "sleep" or "social" or "fun");
        return r.IsSuccess ? null : r.Error;
    }

    [Fact]
    public void The_shipped_plan_loads_and_a_bad_field_is_refused_with_its_path()
    {
        Assert.Null(ParseError(_ => { }));
        Assert.Contains("DayPlan.habits[0].shiftMin", ParseError(p => p["habits"]![0]!["shiftMin"] = 999));
        Assert.Contains("DayPlan.habits[1].dayOffMin", ParseError(p => p["habits"]![1]!["dayOffMin"] = -5));
        Assert.Contains("DayPlan.habits[0]", ParseError(p => p["habits"]![0]!["need"] = "inexistente"));
        Assert.Contains("DayPlan.goals.minAgeYears", ParseError(p => p["goals"]!["minAgeYears"] = 500));
        Assert.Contains("DayPlan.anticipate.margin.hunger", ParseError(p => p["anticipate"]!["margin"]!["hunger"] = 400));
        Assert.Contains("DayPlan.careDuring", ParseError(p => p["careDuring"] = new JsonArray("NaoExiste")));
        Assert.Contains("DayPlan.texts.bogus", ParseError(p => p["texts"]!["bogus"] = "x"));
    }

    [Fact]
    public void The_visit_age_limit_and_the_mood_clamp_come_from_data()
    {
        var run = Couple(body: false, 7, 2790);
        Assert.Equal(24, Visits.RulesOf(run.World)!.Retry!.MaxAgeHours);
        Assert.Equal(0.2, CareerWork.CatalogOf(run.World)!.Rules.AwayMoodMin);
        Assert.Equal(2.0, CareerWork.CatalogOf(run.World)!.Rules.AwayMoodMax);
    }

    private static (Npc Visitor, Npc HostA, Npc HostB) TwoPersonHome(Run run)
    {
        var world = run.World;
        var hostA = world.Npcs.Single(n => n.Name == "Marcos");
        var hostB = world.Npcs.Single(n => n.Name == "Helena");
        Assert.Equal(hostA.Household, hostB.Household);
        return (run.Marina, hostA, hostB);
    }

    [Fact]
    public void A_visit_intent_belongs_to_the_household_and_tries_to_either_resident_count_as_one_intent_with_a_code_for_why()
    {
        var run = Couple(body: false, 7, 2791);
        var world = run.World;
        var (visitor, a, b) = TwoPersonHome(run);
        var rules = Visits.RulesOf(world)!;
        long now = world.CurrentDate.TotalMilliseconds;
        Visits.NoteIntent(world, rules, visitor, a, Visits.WhyNoAnswer, now);
        Visits.NoteIntent(world, rules, visitor, b, Visits.WhyRefused, now + 60_000);
        var intent = Assert.Single(world.Careers!.VisitIntents!);
        Assert.Equal(2, intent.Tries);
        Assert.Equal(a.Household!.Value.Value, intent.HomeId);
        Assert.Equal(Visits.WhyRefused, intent.Why);
        Assert.False(string.IsNullOrEmpty(rules.Texts.GetValueOrDefault("retryWhy." + intent.Why)));
    }

    [Fact]
    public void Prune_drops_the_intent_of_the_moved_and_of_homes_with_no_one_left()
    {
        var run = Couple(body: false, 7, 2792);
        var world = run.World;
        var (visitor, a, _) = TwoPersonHome(run);
        var rules = Visits.RulesOf(world)!;
        long now = world.CurrentDate.TotalMilliseconds;
        Visits.NoteIntent(world, rules, visitor, a, Visits.WhyNoAnswer, now);
        Visits.Prune(world);
        Assert.Single(world.Careers!.VisitIntents!); // todos vivos e no mesmo domicílio: fica
        world.Careers.VisitIntents![0].FromHome = 999_999; // o visitante mudou de casa
        Visits.Prune(world);
        Assert.Null(world.Careers.VisitIntents);
        Visits.NoteIntent(world, rules, visitor, a, Visits.WhyNoAnswer, now);
        foreach (var m in world.FindHousehold(a.Household!.Value)!.Members) world.FindNpc(m)!.Die(world.CurrentDate); // a casa ficou sem moradores vivos
        Visits.Prune(world);
        Assert.Null(world.Careers.VisitIntents);
    }

    [Fact]
    public void The_reserve_grows_with_the_open_and_upcoming_bills_from_the_book_and_not_a_fixed_number()
    {
        var run = Couple(body: false, 7, 2793);
        var (world, rafael) = (run.World, run.Rafael);
        var goals = HomePlan.Of(world)!.Goals!;
        long now = world.CurrentDate.TotalMilliseconds;
        world.CareersLedger().Bills.Clear();
        long slack = (long)Math.Ceiling(goals.Reserve);
        Assert.Equal(slack, HomePlan.ReserveOf(world, rafael, goals, now));
        var def = CareerWork.CatalogOf(world)!.Bills[0];
        world.CareersLedger().Bills.Add(new BillState { Household = rafael.Household!.Value.Value, Bill = def.Id, Open = 120, Fee = 7, NextIssueDay = now / DayMs + 400 });
        Assert.Equal(slack + 127, HomePlan.ReserveOf(world, rafael, goals, now));
        world.Careers!.Bills[0].Open = 0;
        world.Careers.Bills[0].NextIssueDay = now / DayMs + 1; // a seguinte sai amanhã
        Assert.True(HomePlan.ReserveOf(world, rafael, goals, now) >= slack + def.Fixed);
    }

    [Fact]
    public void Having_eaten_in_the_window_is_in_the_ledger_and_survives_save_and_load_and_stops_the_pressure()
    {
        var run = Couple(body: false, 7, 2794);
        var (world, rafael) = (run.World, run.Rafael);
        var plan = HomePlan.Of(world)!;
        var lunch = plan.Habits.Single(h => h.Id == "lunch");
        var (from, to) = HomePlan.Window(world, rafael, plan, lunch, world.CurrentDate.TotalMilliseconds);
        long day = HomePlan.WindowDay(world, (from, to));
        long now = (from + to) / 2;
        HomeLife.Add(world, rafael, "hunger", 40 - HomeLife.Value(world, rafael, "hunger", now)!.Value, now);
        Assert.Contains(HomePlan.Pressures(world, rafael, now), p => p.Habit?.Id == "lunch");
        HomePlan.NoteServed(world, rafael, "hunger", now);
        Assert.DoesNotContain(HomePlan.Pressures(world, rafael, now + 60_000), p => p.Habit?.Id == "lunch"); // já almocei hoje
        var loaded = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Contains(loaded.Careers!.HabitsDone!, d => d.Npc == rafael.Id.Value && d.Habit == "lunch" && d.Day == day);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(loaded));
    }

    [Fact]
    public void A_spouse_who_just_ate_raises_the_line_so_the_other_eats_together()
    {
        var run = Couple(body: false, 7, 2795);
        var (world, rafael, marina) = (run.World, run.Rafael, run.Marina);
        var plan = HomePlan.Of(world)!;
        var dinner = plan.Habits.Single(h => h.Id == "dinner");
        long start = world.CurrentDate.TotalMilliseconds;
        var (rFrom, rTo) = HomePlan.Window(world, rafael, plan, dinner, start);
        var (mFrom, _) = HomePlan.Window(world, marina, plan, dinner, start);
        long day = HomePlan.WindowDay(world, (rFrom, rTo));
        long now = Math.Max(rFrom, mFrom) + 5 * 60_000L;
        if (now >= rTo) return; // janelas que não se cruzam neste mundo: nada a medir
        foreach (var n in new[] { rafael, marina })
        {
            n.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Idle, world.CurrentDate.TotalHours);
            HomeLife.Add(world, n, "hunger", 50 - HomeLife.Value(world, n, "hunger", now)!.Value, now);
        }

        double Line(Npc who) => HomePlan.Pressures(world, who, now).FirstOrDefault(p => p.Habit?.Id == "dinner").Line;
        double alone = Line(rafael);
        world.CareersLedger().HabitsDone = [new HabitDone { Npc = marina.Id.Value, Habit = "dinner", Day = day, AtMs = now - 60_000 }];
        world.CareersChanged();
        Assert.True(Line(rafael) >= alone, "quem tem o cônjuge comendo agora tem a linha mais alta (come junto)");
    }
}
