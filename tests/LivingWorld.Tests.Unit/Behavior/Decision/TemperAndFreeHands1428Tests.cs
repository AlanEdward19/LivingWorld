using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior.Decision;

/// <summary>#1428: o temperamento segura ou larga o plano do dia, e o tempo à toa em casa tem o que fazer, com efeito no mundo.</summary>
public class TemperAndFreeHands1428Tests
{
    private static WorldState World(bool plan = true)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        return ScenarioRunner.Create(1, initialPopulation: 0, needsRules: needs with { Psyche = needs.Psyche with { KeepsDayPlan = plan ? true : null } }).World;
    }

    /// <summary>Uma casa com um adulto e, se pedida, uma criança de cinco anos.</summary>
    private static (Npc Adult, Npc? Child) Home(WorldState world, long id, int discipline = 50, int impulse = 50, bool child = false, int social = 100)
    {
        var city = world.ActiveCities().First();
        var at = new CellCoord(city.Location.X + 6, city.Location.Y);
        long now = world.CurrentDate.TotalHours;
        var traits = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value! with { Conscientiousness = discipline, Impulsivity = impulse };
        Npc Make(long n, int age, ProfessionType trade)
        {
            var npc = new Npc(new NpcId(n), $"p{n} Galmor", Sex.Female, world.CurrentDate.AddYears(-age), ScenarioRunner.DefaultCulture, at,
                motherId: null, fatherId: null, household: null, health: 100, personality: traits, profession: trade, currentLocation: at, city: city.Id);
            world.AddNpc(npc);
            npc.ConfigureNeedDecay(world.NeedsRules, now);
            npc.SetHunger(100, now);
            npc.SetThirst(100, now);
            npc.SetSleep(100, now);
            npc.SetSocial(social, now);
            npc.SetCurrentAction(ActionType.Idle, now);
            return npc;
        }

        var adult = Make(id, 30, new ProfessionType(1));
        var kid = child ? Make(id + 1, 5, ProfessionType.None) : null;
        var home = new Household(new HouseholdId(id), at, adult.Id, kid is null ? [adult.Id] : [adult.Id, kid.Id], city: city.Id);
        world.AddHousehold(home);
        adult.JoinHousehold(home.Id);
        kid?.JoinHousehold(home.Id);
        return (adult, kid);
    }

    [Theory]
    [InlineData(100, 50, 2)]
    [InlineData(80, 50, 1)]
    [InlineData(50, 0, 0)]
    [InlineData(50, 100, 0)] // o impulso não conta aqui: imitaria a extroversão
    [InlineData(30, 50, -1)]
    [InlineData(0, 50, -2)]
    public void The_disciplined_stay_and_the_undisciplined_leave_the_shift_early(int discipline, int impulse, int hours)
    {
        var world = World();
        Assert.Equal(hours, Resolve.ShiftHours(world, Home(world, 1, discipline, impulse).Adult));
        var before = World(plan: false);
        Assert.Equal(0, Resolve.ShiftHours(before, Home(before, 1, discipline, impulse).Adult));
    }

    [Theory]
    [InlineData(100, 0, 20, true)]
    [InlineData(100, 0, 12, false)]
    [InlineData(0, 100, 30, false)]
    [InlineData(0, 100, 40, true)]
    public void At_the_shift_missing_company_waits_only_to_a_floor_of_each_temper(int discipline, int impulse, int social, bool waits)
    {
        var world = World();
        var npc = Home(world, 1, discipline, impulse, social: social).Adult;
        ActionType? work = ActionType.Work, bed = ActionType.Sleep;
        long now = world.CurrentDate.TotalHours;
        Assert.True(BehaviorDecisionSystem.CompanyWaits(world, npc, world.NeedsRules, world.ActionCatalog, LifeStage.Adult, now, ref work));
        Assert.Equal(waits, !BehaviorDecisionSystem.LeavesThePost(npc, now));
        npc.SetSleep(60, now);
        Assert.True(BehaviorDecisionSystem.CompanyWaits(world, npc, world.NeedsRules, world.ActionCatalog, LifeStage.Adult, now, ref bed)); // a noite espera enquanto há sono
    }

    [Theory]
    [InlineData(100, ActionType.Idle)]
    [InlineData(70, ActionType.Socialize)]
    public void Who_has_just_talked_does_not_start_again_at_each_arrival(int social, ActionType expected)
    {
        var world = World();
        var (adult, _) = Home(world, 1, child: true, social: social);
        Assert.Equal(expected, BehaviorDecisionSystem.TalksOnlyWithSomeone(world, adult, ActionType.Socialize, ActionType.Socialize, world.CurrentDate.TotalHours));
    }

    /// <summary>De dia, sessenta casas iguais: cada um acha o que fazer, e nem todos fazem alguma coisa.</summary>
    [Fact]
    public void Idle_people_at_home_find_different_things_to_do()
    {
        var world = AtNoon();
        var tasks = Enumerable.Range(0, 60).Select(i => FreeHands.Of(world, Home(world, 10 + i * 2, child: true).Adult, out _)).ToList();
        Assert.Contains(FreeHands.Task.None, tasks);
        Assert.Contains(FreeHands.Task.Craft, tasks);
        Assert.Contains(FreeHands.Task.Child, tasks);
        Assert.DoesNotContain(FreeHands.Task.Sew, tasks); // ninguém tem roupa por acabar

        var before = AtNoon(plan: false);
        Assert.All(Enumerable.Range(0, 60), i => Assert.Equal(FreeHands.Task.None, FreeHands.Of(before, Home(before, 10 + i * 2, child: true).Adult, out _)));
    }

    [Fact]
    public void What_the_hands_did_stays_in_the_world_and_is_told()
    {
        var world = AtNoon();
        long nowMs = world.CurrentDate.TotalMilliseconds, now = world.CurrentDate.TotalHours;
        bool crafted = false, played = false;
        for (int i = 0; i < 200 && !(crafted && played); i++)
        {
            var (adult, child) = Home(world, 10 + i * 2, child: true);
            var task = FreeHands.Of(world, adult, out _);
            if (task == FreeHands.Task.None) continue;
            adult.SetCurrentActionAtMs(ActionType.Idle, nowMs - 2 * WorldMillis.PerHour);
            child!.SetSocial(10, now);
            double skill = adult.Skills.Best();
            string? told = PlayerTasks.ThoughtOf(world, adult);
            FreeHands.Spend(world, adult, ScenarioRunner.DefaultSkillsRules, nowMs);
            if (task == FreeHands.Task.Craft)
            {
                crafted |= adult.Skills.Best() > skill; // um em cada oito treinos conta por todos
                Assert.Equal("Treinando o ofício em casa", told);
            }
            else
            {
                played = true;
                Assert.Equal(50, child.SocialAt(now)); // companhia, e não a dos amigos
                Assert.Equal(skill, adult.Skills.Best());
                Assert.Equal($"Brincando com {child.Name}", told);
            }
        }
        Assert.True(crafted && played);
    }

    /// <summary>Um quarto de hora de brincadeira vale um quarto da hora, e a criança que um jogador conduz não entra nela.</summary>
    [Fact]
    public void Minutes_of_play_count_as_minutes_and_a_players_child_is_left_alone()
    {
        var world = AtNoon();
        long nowMs = world.CurrentDate.TotalMilliseconds, now = world.CurrentDate.TotalHours;
        for (int i = 0; i < 200; i++)
        {
            var (adult, child) = Home(world, 10 + i * 2, child: true);
            if (FreeHands.Of(world, adult, out _) != FreeHands.Task.Child) continue;
            child!.SetSocial(10, now);
            FreeHands.Spend(world, adult, ScenarioRunner.DefaultSkillsRules, nowMs + WorldMillis.PerHour / 4); // à toa desde a hora cheia
            Assert.Equal(20, child.SocialAt(now));
            Assert.True(child.Incarnate("jogador").IsSuccess);
            Assert.NotEqual(FreeHands.Task.Child, FreeHands.Of(world, adult, out _));
            return;
        }
        Assert.Fail("ninguém brincou com a criança");
    }

    [Fact]
    public void Who_is_away_from_home_is_left_alone()
    {
        var world = AtNoon();
        for (int i = 0; i < 40; i++)
        {
            var (adult, _) = Home(world, 10 + i * 2, child: true);
            adult.MoveTo(new CellCoord(adult.CurrentLocation.X + 1, adult.CurrentLocation.Y), world.CurrentDate.TotalHours);
            Assert.Equal(FreeHands.Task.None, FreeHands.Of(world, adult, out _));
        }
    }

    /// <summary>Quem tem um poder e, só com falta de gente, decide pela utilidade, passa pelo mesmo passo do humor que os outros: o luto a deixa em casa em parte dos dias.</summary>
    [Fact]
    public void A_mourner_with_a_power_stays_home_on_the_days_grief_says_so()
    {
        var extraordinary = LivingWorld.Simulation.Extraordinary.Culture.ExtraordinaryScenarioLoader.Load("""
            { "Extraordinary": { "Enabled": true, "Descriptors": [ { "Id": "p", "Source": "s", "Effects": ["soul.see-spirits"], "Mode": "Triggered", "Reliability": "Guaranteed" } ] } }
            """).Value!;
        var world = ScenarioRunner.Create(5, extraordinary: extraordinary).World;
        new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: world.Extraordinary)).Run(world, 3 * 24 + 10);
        long now = world.CurrentDate.TotalHours;
        var people = world.Npcs.Where(n => n.IsAlive && n.Employer is not null && n.CurrentAction == ActionType.Work).ToList();
        foreach (var npc in people)
        {
            npc.SetHunger(100, now);
            npc.SetThirst(100, now);
            npc.SetSleep(100, now);
            npc.ImprintPersonality(npc.Personality with { Conscientiousness = 100, Impulsivity = 0 }); // aguenta no posto mesmo com falta de gente
            npc.SetSocial(20, now);
            npc.SetPsyche(LivingWorld.Domain.Cognition.PsycheState.Empty with { AffectTick = now, CalmFromTick = now + 1000, Grief = 1000 });
            world.UpsertExtraordinaryCarrier(new(npc.Id, ["p"], true, "active", new(1, "", ""), null, 1));
        }
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler);
        var home = people.Where(n => BehaviorDecisionSystem.MoodShapesRoutine(world, ctx, n, ActionType.Work, now) == ActionType.Idle).ToHashSet();
        Assert.InRange(home.Count, 1, people.Count - 1);
        LivingWorld.Tests.Shared.SimulationWakeTestHelper.WakeAllAlive(world);
        new BehaviorDecisionSystem().Tick(world, ctx);
        Assert.Contains(people, n => n.CurrentAction == ActionType.Work);
        Assert.All(home, n => Assert.NotEqual(ActionType.Work, n.CurrentAction));
    }

    private static WorldState AtNoon(bool plan = true)
    {
        var world = World(plan);
        while (world.CurrentDate.Hour != 12) world.CurrentDate = world.CurrentDate.AddHours(1);
        return world;
    }
}
