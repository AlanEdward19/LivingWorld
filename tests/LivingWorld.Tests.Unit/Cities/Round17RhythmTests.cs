using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#281 (rodada 17, B): o ritmo pessoal vem do estado da pessoa (cronotipo, hábito aprendido, luz do motor, cônjuge, compromisso), não de uma janela do relógio. Cada teste diz o controle que o faria falhar
/// (o botão do dado ou do código que o desliga).</summary>
public class Round17RhythmTests
{
    private static long DayMs(WorldState world) => (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;

    private static Npc Named(WorldState world, string name) => world.Npcs.Single(n => n.Name == name);

    /// <summary>O bloco <c>DayPlan.rhythm</c> do catálogo com o ajuste de <paramref name="edit"/>.</summary>
    private static Action<JsonObject> RhythmData(Action<JsonObject> edit) => root =>
    {
        var all = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        var plan = JsonNode.Parse(all["DayPlan"]!.ToJsonString())!.AsObject();
        edit(plan["rhythm"]!.AsObject());
        root["DayPlan"] = plan;
    };

    private static double HourOf(WorldState world, long ms) => ms % DayMs(world) / (double)WorldMillis.PerHour;

    // ---------------------------------------------------------------- cronotipo

    [Fact]
    public void Neighbours_with_other_personalities_wake_at_other_hours_and_without_the_chronotype_they_wake_together()
    {
        // controle: `rhythm.chrono.spreadMin = 0` e `drawMin = 0` (sem cronotipo todos acordam no mesmo instante)
        var run = Couple(body: false, startHour: 5, seed: 281);
        var world = run.World;
        var r = Rhythm_(world);
        var wakes = new[] { "Marina", "Rafael", "Helena", "Marcos" }.Select(n => HourOf(world, Rhythm.ExpectedWakeMs(world, Named(world, n), r, 2))).ToList();
        Assert.True(wakes.Max() - wakes.Min() >= 0.75, $"acordares esperados: {string.Join(" ", wakes.Select(w => w.ToString("F2")))}");

        var flat = Couple(body: false, startHour: 5, seed: 281, edit: RhythmData(rh => { rh["chrono"]!["spreadMin"] = 0; rh["chrono"]!["drawMin"] = 0; }));
        var fr = Rhythm_(flat.World);
        var same = new[] { "Marina", "Rafael", "Helena", "Marcos" }.Select(n => Rhythm.ExpectedWakeMs(flat.World, Named(flat.World, n), fr, 2)).Distinct().Count();
        Assert.Equal(1, same);
    }

    private static LivingWorld.Domain.Objects.PlanRhythm Rhythm_(WorldState world) => Rhythm.Rules(world)!;

    // ---------------------------------------------------------------- o vigia da noite

    [Fact]
    public void The_night_watchman_sleeps_by_day_and_has_breakfast_in_the_evening_while_the_teacher_sleeps_at_night()
    {
        // controle (mesma personalidade, mesmo mundo): Marcos com o emprego de escritório do dia, em vez do plantão da noite, dorme à noite; só o turno (compromisso) e o cansaço o fazem dormir de dia
        (int DaySleep, int NightSleep, int Work, int MarinaDay, int MarinaNight, double? BreakfastHour, double? MarinaBreakfastHour) Live(bool watchman)
        {
            var run = Couple(body: false, startHour: 6, seed: 277, edit: watchman ? null : root =>
            {
                foreach (var start in root["CareerStart"]!.AsArray()) if (start!["Member"]!.GetValue<string>() == "Marcos") start["Career"] = "escritorio";
            });
            var world = run.World;
            var marcos = Named(world, "Marcos");
            int daySleep = 0, nightSleep = 0, marinaDay = 0, marinaNight = 0, work = 0;
            Playtest16Tests.Measure(run, 6, w =>
            {
                long now = w.CurrentDate.TotalMilliseconds;
                if (now < 2 * DayMs(w)) return; // o primeiro turno ainda não ensinou o dia dele
                double hour = HourOf(w, now);
                if (hour is >= 9 and < 15) { if (marcos.CurrentAction == ActionType.Sleep) daySleep++; if (run.Marina.CurrentAction == ActionType.Sleep) marinaDay++; }
                if (hour is >= 1 and < 4) { if (marcos.CurrentAction == ActionType.Sleep) nightSleep++; if (run.Marina.CurrentAction == ActionType.Sleep) marinaNight++; }
                if (hour is >= 22 or < 4 && CareerWork.IsAway(w, marcos)) work++;
            });
            var b = world.Careers!.HabitDoneOf(marcos.Id.Value, "breakfast");
            var mb = world.Careers.HabitDoneOf(run.Marina.Id.Value, "breakfast");
            return (daySleep, nightSleep, work, marinaDay, marinaNight, b is null ? null : HourOf(world, b.AtMs), mb is null ? null : HourOf(world, mb.AtMs));
        }

        var night = Live(true);
        var day = Live(false);
        Assert.True(night.DaySleep > 0 && day.DaySleep == 0, $"o vigia dorme de dia (amostras {night.DaySleep}); com o emprego do dia, não ({day.DaySleep})");
        Assert.True(day.NightSleep > 0, "com o emprego do dia ele dorme de madrugada");
        Assert.True(night.Work > 0 && day.Work == 0, "só o vigia está no turno da noite");
        Assert.Equal(0, night.MarinaDay); // a professora não dorme de dia
        Assert.True(night.MarinaNight > 0, "a professora dorme de madrugada");
        Assert.True(night.BreakfastHour is >= 12, $"o café do vigia é à tarde/noite ({night.BreakfastHour:F1} h)");
        Assert.True(night.MarinaBreakfastHour is < 10, $"o café da professora é de manhã ({night.MarinaBreakfastHour:F1} h)");
    }

    // ---------------------------------------------------------------- cama: cônjuge, tempo de pé

    [Fact]
    public void A_sleeping_spouse_and_the_hours_on_ones_feet_push_the_person_to_bed_and_the_data_knobs_turn_them_off()
    {
        // controles: `bed.spousePts = 0` e `bed.awakePts = 0`
        double Line(Action<JsonObject>? edit, bool mateAsleep, double awakeHours)
        {
            var run = Couple(body: false, startHour: 6, seed: 281, edit: edit is null ? null : RhythmData(edit));
            var world = run.World;
            var r = Rhythm.Rules(world)!;
            long at = world.CurrentDate.TotalMilliseconds + (long)(awakeHours * WorldMillis.PerHour);
            run.Rafael.SetCurrentActionAtMs(mateAsleep ? ActionType.Sleep : ActionType.Idle, at);
            return Rhythm.BedLine(world, run.Marina, at, r, 97);
        }

        Assert.True(Line(null, true, 8) > Line(null, false, 8) + 4, "o cônjuge dormindo pesa na linha");
        Assert.Equal(Line(rh => rh["bed"]!["spousePts"] = 0, false, 8), Line(rh => rh["bed"]!["spousePts"] = 0, true, 8)); // sem o botão, dormindo ou não é o mesmo
        Assert.True(Line(null, false, 17.8) > Line(rh => rh["bed"]!["awakePts"] = 0, false, 17.8) + 10, "quem está de pé há muito tempo tem mais sono");
        Assert.Equal(Line(rh => rh["bed"]!["awakePts"] = 0, false, 17.8), Line(rh => rh["bed"]!["awakePts"] = 0, false, 17.8)); // (determinístico)
        Assert.Equal(Line(rh => rh["bed"]!["awakePts"] = 0, false, 8), Line(rh => { rh["bed"]!["awakePts"] = 0; rh["bed"]!["awakeFromMin"] = 60; }, false, 8));
    }

    // ---------------------------------------------------------------- uma ida ao banheiro de madrugada não é o acordar do dia

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    [Fact]
    public void A_night_trip_to_the_bathroom_does_not_move_the_wake_the_anchor_or_the_learned_bedtime()
    {
        // controle: `minSleepHours = 0` e `tripReturnMin = 0` (qualquer levantar vale como o acordar do dia): a madrugada vira o começo do dia dela
        (long Woke, double Shift, double Bed, long Anchor, bool Asleep) Trip(Action<JsonObject>? edit)
        {
            var run = Couple(body: false, startHour: 6, seed: 281, edit: edit is null ? null : RhythmData(edit));
            var world = run.World;
            var marina = run.Marina;
            var ctx = Ctx(world);
            long day = DayMs(world), t0 = world.CurrentDate.TotalMilliseconds;
            long bed = t0 + 16 * (long)WorldMillis.PerHour, trip = bed + 5 * (long)WorldMillis.PerHour; // deitou às 22:00 e levanta às 03:00
            marina.SetCurrentActionAtMs(ActionType.Sleep, bed);
            Rhythm.Sync(world, ctx, marina, bed);
            var pr = world.Careers!.RhythmOf(marina.Id.Value)!;
            long woke0 = pr.WokeMs;
            double shift0 = pr.WakeShiftMin, bed0 = pr.BedMin;
            marina.SetCurrentActionAtMs(ActionType.Idle, trip);
            Rhythm.Sync(world, ctx, marina, trip + 60_000);
            Rhythm.Sync(world, ctx, marina, trip + 30 * 60_000L);
            marina.SetCurrentActionAtMs(ActionType.Sleep, trip + 40 * 60_000L); // voltou à cama
            Rhythm.Sync(world, ctx, marina, trip + 41 * 60_000L);
            long anchor = Rhythm.AnchorMs(world, marina, trip + 41 * 60_000L);
            _ = day;
            return (pr.WokeMs - woke0, pr.WakeShiftMin - shift0, pr.BedMin - bed0, anchor - (trip + 41 * 60_000L), pr.Asleep);
        }

        var shipped = Trip(null);
        Assert.True(shipped.Asleep && shipped.Woke == 0 && shipped.Shift == 0 && shipped.Bed == 0, "a ida ao banheiro não ensina nada");
        var control = Trip(rh => { rh["minSleepHours"] = 0; rh["tripReturnMin"] = 0; });
        Assert.True(control.Woke != 0 && control.Shift != 0, "sem os botões a madrugada vira o acordar do dia e ensina o desvio");
        Assert.True(shipped.Anchor > 60 * 60_000L, "o dia dela ainda começa na hora esperada da manhã, não às 03:00");
    }

    [Fact]
    public void The_spouse_who_gets_up_wakes_only_a_rested_sleeper_whose_own_wake_is_close()
    {
        // controles: `spouse.withinMin = 1440` e `spouse.lightAbove = 0` (acorda qualquer um, como antes)
        bool Wakes(Action<JsonObject>? edit, double mateSleep, int minutesBeforeMateWake)
        {
            var run = Couple(body: false, startHour: 6, seed: 281, edit: edit is null ? null : RhythmData(edit));
            var world = run.World;
            var r = Rhythm.Rules(world)!;
            long target = Rhythm.WakeTargetMs(world, run.Rafael, world.CurrentDate.TotalMilliseconds + 20 * (long)WorldMillis.PerHour), now = target - minutesBeforeMateWake * 60_000L;
            run.Rafael.SetCurrentActionAtMs(ActionType.Sleep, now - 3_600_000L);
            run.Rafael.SetSleep((int)mateSleep, now / WorldMillis.PerHour);
            Rhythm.WakeMate(world, Ctx(world), run.Marina, now, r);
            return run.Rafael.CurrentAction != ActionType.Sleep;
        }

        Assert.True(Wakes(null, 95, 60)); // descansado e a hora dele chega em uma hora
        Assert.False(Wakes(null, 60, 60)); // ainda precisa de sono
        Assert.False(Wakes(null, 95, 300)); // o acordar dele é só daqui a cinco horas
        Assert.True(Wakes(rh => { rh["spouse"]!["lightAbove"] = 0; rh["spouse"]!["withinMin"] = 1440; }, 60, 300)); // sem os botões acorda todo mundo
    }

    // ---------------------------------------------------------------- hábito aprendido

    [Fact]
    public void A_meal_taken_late_moves_the_habit_only_from_the_next_wake_and_survives_save_and_load()
    {
        // controle: `rhythm.learnShare = 0` (nada se aprende)
        (Run Run, MealShift? Entry) Eat(Action<JsonObject>? edit)
        {
            var run = Couple(body: false, startHour: 6, seed: 277, edit: edit is null ? null : RhythmData(edit));
            var world = run.World;
            var plan = HomePlan.Of(world)!;
            var lunch = plan.Habits.Single(h => h.Id == "lunch");
            var window = HomePlan.Window(world, run.Marina, plan, lunch, world.CurrentDate.TotalMilliseconds + 5 * (long)WorldMillis.PerHour);
            HomePlan.NoteServed(world, run.Marina, "hunger", window.From + 150 * 60_000L); // almoçou 150 min depois da abertura da janela
            return (run, world.Careers!.RhythmOf(run.Marina.Id.Value)?.Meals?.Find(m => m.Habit == "lunch"));
        }

        var (run, entry) = Eat(null);
        Assert.NotNull(entry);
        Assert.True(entry!.Pending > 20 && entry.Min == 0, $"aprendeu {entry.Pending:F0} min, vale desde o próximo acordar (hoje {entry.Min:F0})");
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(run.World));
        var again = reopened.Careers!.RhythmOf(run.Marina.Id.Value)!.Meals!.Single(m => m.Habit == "lunch");
        Assert.Equal((entry.Min, entry.Pending), (again.Min, again.Pending));
        Assert.Equal(WorldSnapshot.CanonicalHash(run.World), WorldSnapshot.CanonicalHash(reopened));

        var (_, none) = Eat(rh => rh["learnShare"] = 0);
        Assert.True(none is null || none.Pending == 0, "sem aprender, o hábito não se move");
    }

    // ---------------------------------------------------------------- estado canônico

    [Fact]
    public void The_rhythm_ledger_is_deterministic_and_reopens_to_the_same_world_after_days_of_living()
    {
        string Lived(ulong seed)
        {
            var run = Couple(body: false, startHour: 6, seed: seed);
            Playtest16Tests.Measure(run, 3);
            return WorldSnapshot.CanonicalHash(run.World);
        }

        Assert.Equal(Lived(281), Lived(281)); // mesma semente, mesmo mundo
        Assert.NotEqual(Lived(281), Lived(282));
        var live = Couple(body: false, startHour: 6, seed: 281);
        Playtest16Tests.Measure(live, 3);
        Assert.NotEmpty(live.World.Careers!.Rhythms!); // o livro do ritmo existe (e entra no hash) quando há ritmo
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(live.World));
        Assert.Equal(WorldSnapshot.CanonicalHash(live.World), WorldSnapshot.CanonicalHash(reopened));
        Assert.Equal(live.World.Careers.Rhythms!.Select(r => (r.Npc, r.Asleep, r.WokeMs, r.SleptMs, r.BedMin)), reopened.Careers!.Rhythms!.Select(r => (r.Npc, r.Asleep, r.WokeMs, r.SleptMs, r.BedMin)));
    }

    // ---------------------------------------------------------------- o loader recusa as janelas globais de antes

    [Theory]
    [InlineData("habits", 0, "from")]
    [InlineData("pastimes", -1, "from")]
    [InlineData("goals", -1, "checkHour")]
    public void The_old_global_clock_windows_are_refused_by_the_loader_naming_the_field(string where, int index, string key)
    {
        var run = Couple(body: false, startHour: 6, seed: 281, edit: null);
        string text = File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json"));
        var plan = JsonNode.Parse(JsonNode.Parse(text)!["DayPlan"]!.ToJsonString())!.AsObject();
        var target = index >= 0 ? plan[where]!.AsArray()[index]!.AsObject() : plan[where]!.AsObject();
        target[key] = 8;
        var root = SandboxFixtures.Parse();
        root["DayPlan"] = plan;
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(result.IsSuccess);
        Assert.Contains(key, result.Error);
        _ = run;
    }
    // ---------------------------------------------------------------- a curva de partida segue o acordar de cada um

    [Fact]
    public void The_start_curve_is_read_from_each_persons_own_wake_not_from_the_world_clock()
    {
        // controle: sem `rhythm` (ou com o acordar aprendido igual) a mesma hora do relógio dá a mesma hora na curva; quem acorda duas horas mais tarde está duas horas atrás dela
        var run = Couple(body: false, startHour: 13, seed: 275);
        var (world, marina) = (run.World, run.Marina);
        long at = 13L * WorldMillis.PerHour;
        double early = HomeLife.CurveHour(world, marina, at);
        world.CareersLedger().RhythmFor(marina.Id.Value).WakeShiftMin = 120;
        double late = HomeLife.CurveHour(world, marina, at);
        Assert.Equal(2.0, early - late, 2); // acordou duas horas depois: a mesma hora do relógio é duas horas mais cedo no dia dela
        Assert.InRange(early, 12, 15);
    }
    [Theory]
    [InlineData("untilHour")]
    [InlineData("applyOpenHour")]
    [InlineData("applyCloseHour")]
    public void The_catalogs_refuse_the_clock_window_fields_that_left_by_name(string key)
    {
        // controle: sem o campo antigo o mesmo catálogo carrega (o outro teste do arquivo carrega o mundo inteiro)
        string dir = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog");
        var root = SandboxFixtures.Parse();
        if (key == "untilHour")
        {
            var social = JsonNode.Parse(JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "social.json")))!["Social"]!.ToJsonString())!.AsObject();
            social["rules"]!["visits"]!["retry"]!.AsObject()[key] = 20;
            root["Social"] = social;
        }
        else
        {
            var careers = JsonNode.Parse(JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "careers.json")))!["Careers"]!.ToJsonString())!.AsObject();
            careers["careers"]!.AsArray()[0]!.AsObject()[key] = 8;
            root["Careers"] = careers;
        }

        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(result.IsSuccess);
        Assert.Contains(key, result.Error);
    }
    [Fact]
    public void The_rhythm_book_of_someone_who_died_is_dropped_at_midnight_and_the_living_keep_theirs()
    {
        // controle: sem a poda (o RemoveAll de CareerSystem) o registro do morto ficaria no livro para sempre
        var run = Couple(body: false, startHour: 5, seed: 281);
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        var ledger = world.CareersLedger();
        ledger.RhythmFor(marina.Id.Value);
        ledger.RhythmFor(rafael.Id.Value);
        marina.Die(world.CurrentDate);
        Live(run, 2);
        Assert.Null(world.Careers!.RhythmOf(marina.Id.Value));
        Assert.NotNull(world.Careers!.RhythmOf(rafael.Id.Value));
    }
}
