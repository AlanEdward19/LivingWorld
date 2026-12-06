using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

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
        // controle: sem o ritmo (`ChronoMin`/`AnchorMs` fixos no relógio) Marcos dormiria à noite como todos; aqui ele só dorme de dia porque o turno (compromisso) e o cansaço o mandam
        var run = Couple(body: false, startHour: 6, seed: 277);
        var world = run.World;
        var marcos = Named(world, "Marcos");
        int marcosDaySleep = 0, marinaDaySleep = 0, marinaNightSleep = 0, marcosAtWork = 0, samples = 0;
        Playtest16Tests.Measure(run, 6, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (now < 2 * DayMs(w)) return; // o primeiro turno ainda não ensinou o dia dele
            double hour = HourOf(w, now);
            samples++;
            if (hour is >= 9 and < 15) { if (marcos.CurrentAction == ActionType.Sleep) marcosDaySleep++; if (run.Marina.CurrentAction == ActionType.Sleep) marinaDaySleep++; }
            if (hour is >= 1 and < 4 && run.Marina.CurrentAction == ActionType.Sleep) marinaNightSleep++;
            if (hour is >= 22 or < 4 && CareerWork.IsAway(w, marcos)) marcosAtWork++;
        });
        Assert.True(samples > 0 && marcosDaySleep > 0, $"o vigia dorme de dia (amostras {marcosDaySleep})");
        Assert.Equal(0, marinaDaySleep); // a professora não dorme de dia
        Assert.True(marinaNightSleep > 0, "a professora dorme de madrugada");
        Assert.True(marcosAtWork > 0, "o vigia está no turno da noite");
        var breakfast = world.Careers!.HabitDoneOf(marcos.Id.Value, "breakfast");
        var marinaBreakfast = world.Careers.HabitDoneOf(run.Marina.Id.Value, "breakfast");
        Assert.True(breakfast is not null && marinaBreakfast is not null, "os dois tomaram o café da manhã dentro do tempo medido");
        Assert.True(HourOf(world, breakfast!.AtMs) >= 12, $"o café do vigia é à tarde/noite ({HourOf(world, breakfast.AtMs):F1} h)");
        Assert.True(HourOf(world, marinaBreakfast!.AtMs) < 10, $"o café da professora é de manhã ({HourOf(world, marinaBreakfast.AtMs):F1} h)");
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
}
