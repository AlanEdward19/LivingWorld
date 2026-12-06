using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Snapshot;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#278 (épico #246), P0 da revisão da #277: o plano do dia não pode ter estado oculto. Mesma seed dá o mesmo hash, seed diferente dá hash diferente, salvar e carregar às 12h30 dá o mesmo mundo que seguiu
/// rodando, e o que alimenta decisão (humor, janelas, compromisso, intenção de visita) ou é canônico ou é conta pura de chave completa.</summary>
public class DayPlanDeterminismTests
{
    private const int StepMs = 60_000;

    private static string Hash(WorldState world) => WorldSnapshot.CanonicalHash(world);

    private static void Advance(Run run, long untilMs)
    {
        while (run.World.CurrentDate.TotalMilliseconds < untilMs) run.Clock.Tick(run.World, StepMs);
    }

    private static string HashAfter(ulong seed, int startHour, int hours)
    {
        var run = Couple(body: false, startHour, seed);
        Advance(run, run.World.CurrentDate.TotalMilliseconds + hours * (long)WorldMillis.PerHour);
        return Hash(run.World);
    }

    [Fact]
    public void The_same_seed_gives_the_same_hash_and_another_seed_gives_another_with_the_plan_on()
    {
        Assert.NotNull(HomePlan.Of(Couple(body: false, 6, 2781).World));
        string a = HashAfter(2781, 6, 30), b = HashAfter(2781, 6, 30), c = HashAfter(2782, 6, 30);
        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }

    [Fact]
    public void Saving_and_loading_at_half_past_noon_gives_the_same_world_as_the_continuous_run_with_the_plan_on()
    {
        var continuous = Couple(body: false, 6, 2783);
        long noon = 12 * (long)WorldMillis.PerHour + 30 * 60_000L;
        Advance(continuous, noon);
        Assert.Equal(noon, continuous.World.CurrentDate.TotalMilliseconds % (24L * WorldMillis.PerHour));
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(continuous.World));
        Assert.Equal(Hash(continuous.World), Hash(reopened));
        var clock = new WorldClock(continuous.Clock.Systems, continuous.Clock.MaxIterationsPerTick);
        long until = continuous.World.CurrentDate.TotalMilliseconds + 14 * (long)WorldMillis.PerHour; // o turno, o jantar, a ceia e a cama
        Advance(continuous, until);
        while (reopened.CurrentDate.TotalMilliseconds < until) clock.Tick(reopened, StepMs);
        Assert.Equal(Hash(continuous.World), Hash(reopened));
    }

    [Fact]
    public void The_hour_mood_the_shift_uses_is_read_now_and_not_remembered_from_the_first_call_of_the_hour()
    {
        var run = Couple(body: false, startHour: 6, seed: 2784);
        var (world, npc) = (run.World, run.Rafael);
        long now = world.CurrentDate.TotalMilliseconds;
        var job = world.Careers!.JobOf(npc.Id.Value)!;
        var level = CareerWork.CatalogOf(world)!.Find(job.Career)!.Levels[job.Level];
        double Gain(double needs, long at)
        {
            foreach (var id in new[] { "hygiene", "bladder", "hunger", "thirst", "sleep", "social" }) HomeLife.Add(world, npc, id, needs - HomeLife.Value(world, npc, id, at)!.Value, at);
            HomeLife.Add(world, npc, "fun", 30 - HomeLife.Value(world, npc, "fun", at)!.Value, at);
            job.ArriveMs = now;
            job.WorkEndMs = now + level.Hours * (long)WorldMillis.PerHour;
            job.AwayAppliedMs = 0;
            CareerWork.ApplyAway(world, npc, job, level, now + WorldMillis.PerHour, at);
            return HomeLife.Value(world, npc, "fun", at)!.Value - 30;
        }

        double good = Gain(95, now), bad = Gain(15, now + 30 * 60_000L); // a mesma hora cheia, outro humor
        Assert.True(good > bad + 0.5, $"de bom humor {good:F1}, de mau humor {bad:F1}: o humor de agora vale, não o da primeira chamada da hora");
    }

    [Fact]
    public void A_habit_window_follows_the_personality_after_it_changes_and_the_job_after_it_changes_employer()
    {
        var run = Couple(body: false, startHour: 6, seed: 2785);
        var (world, rafael) = (run.World, run.Rafael);
        var plan = HomePlan.Of(world)!;
        var dinner = plan.Habits.Single(h => h.Id == "dinner");
        var before = HomePlan.Window(world, rafael, plan, dinner, 1);
        var p = rafael.Personality;
        rafael.ImprintPersonality(p with { Extroversion = p.Extroversion >= 50 ? 0 : 100 }); // a infância acaba e o ambiente muda a pessoa (ConcludeRearing/ImprintPersonality)
        var after = HomePlan.Window(world, rafael, plan, dinner, 1);
        Assert.NotEqual(before, after);
        Assert.Equal(HomePlan.Window(world, rafael, plan, dinner, 1), after);
    }

    [Fact]
    public void The_next_commitment_is_computed_from_the_job_as_it_is_even_when_the_employer_changes_inside_the_hour()
    {
        var run = Couple(body: false, startHour: 3, seed: 2786);
        var (world, rafael) = (run.World, run.Rafael);
        long now = world.CurrentDate.TotalMilliseconds;
        var job = world.Careers!.JobOf(rafael.Id.Value)!;
        var catalog = CareerWork.CatalogOf(world)!;
        Assert.Equal(CareerWork.NextShift(world, catalog, job, now), HomePlan.NextCommitment(world, rafael, now));
        long other = world.Workplaces.Select(w => w.Id.Value).First(id => id != job.Employer);
        job.Employer = other;
        Assert.Equal(CareerWork.NextShift(world, catalog, job, now), HomePlan.NextCommitment(world, rafael, now));
    }

    [Fact]
    public void Clearing_old_visit_memories_marks_the_ledger_changed_so_the_cached_hash_is_not_stale()
    {
        var run = Couple(body: false, startHour: 6, seed: 2787);
        var (world, marina) = (run.World, run.Marina);
        var rules = Visits.RulesOf(world)!;
        long now = world.CurrentDate.TotalMilliseconds + 100L * WorldMillis.PerHour;
        world.CareersLedger().VisitIntents = [new VisitIntent { Visitor = marina.Id.Value, Host = run.Rafael.Id.Value, HomeId = run.Rafael.Household!.Value.Value, FromHome = marina.Household!.Value.Value, FirstMs = 0, LastMs = 0, Tries = 3, Why = "x", GaveUpMs = 1 }];
        world.CareersChanged();
        string cached = Hash(world);
        Visits.RetryDue(world, marina, rules.Retry!, now, 10);
        Assert.Null(world.Careers!.VisitIntents);
        Assert.Equal(Hash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world))), Hash(world)); // o hash em cache relê o livro
        Assert.NotEqual(cached, Hash(world));
    }

    [Fact]
    public void A_ledger_that_only_holds_visit_intents_survives_save_and_load()
    {
        var run = Couple(body: false, startHour: 6, seed: 2788);
        var world = run.World;
        world.RestoreCareers(new CareerLedger { VisitIntents = [new VisitIntent { Visitor = 1, Host = 2, Tries = 1, Why = "ninguém atendeu" }] });
        var loaded = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Single(loaded.Careers!.VisitIntents!);
        Assert.Equal(Hash(world), Hash(loaded));
    }
}
