using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Packs;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;
using static LivingWorld.Tests.Unit.Players.PlayerWalkTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Study;

/// <summary>#1371: o começo jogável do mundo pronto, sem nada mudado no dado: a carta, a compra da varinha, a chegada à escola, a primeira aula e o primeiro feitiço, só pelo que as metas dizem.</summary>
public partial class PowerStudyTests
{
    [Fact]
    public void The_opening_goes_from_the_letter_to_the_first_spell_by_following_the_goals()
    {
        var (w, clock) = PackFixtures.World(Period(), Pack());
        w.UsePlayers(w.Players with { BodyPace = false });
        var sink = new AllEvents();
        var ctx = new TickContext(w, w.Rng, w.Scheduler, sink);
        clock = new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink);
        var iris = w.FindNpc(new(0))!;
        iris.Incarnate("jogo");
        clock.Run(w, 2);

        // a carta chegou, e ela ainda não tem nada
        Assert.Equal((11, false), (iris.AgeYears(w.CurrentDate), PowerArtifacts.Bears(w, iris.Id, Wand)));
        var school = w.Extraordinary.Study!.Society!.School(StudyPeople.Of(w, iris.Id)!.School)!;
        Assert.Contains(school.Letter, w.CareersLedger().Notices.Last(n => n.Npc == iris.Id.Value && n.Kind == "study").Text);

        // a meta manda à loja; lá, comprar é um pedido da roda, pago pela avó
        var goal = Goal("study.kit.varinha");
        Assert.Contains(school.Name, goal.Reason);
        Assert.Equal("go", goal.Step!.Command);
        Place(w, iris, new CellCoord(goal.Step.X, goal.Step.Y));
        goal = Goal("study.kit.varinha");
        Assert.Equal(("interact", "study-buy:varinha"), (goal.Step!.Command, goal.Step.Verb));
        Assert.Contains(LifeRequests.ForSelf(w, iris), u => u.Id == goal.Step.Verb);
        long home = w.FindHousehold(iris.Household!.Value)!.Members.Sum(m => w.FindNpc(m)!.Wallet.Amount);
        var bought = StudyWheel.Do(w, ctx, iris, null, "study-buy", Wand);
        Assert.True(bought.IsSuccess, bought.Error);
        Assert.True(PowerArtifacts.Bears(w, iris.Id, Wand));
        Assert.True(w.FindHousehold(iris.Household!.Value)!.Members.Sum(m => w.FindNpc(m)!.Wallet.Amount) < home);
        Assert.DoesNotContain(PlayerGoals.Of(w, iris), g => g.Kind == "study.kit.varinha");

        // a escola: a meta diz onde e quando, até ela aprender o primeiro feitiço
        for (int h = 0; h < 24 * 8 && StudyPeople.Of(w, iris.Id)!.LessonHours == 0; h++)
        {
            Refresh(iris);
            if (Goal("study.lesson").Step is { } step) Place(w, iris, new CellCoord(step.X, step.Y));
            clock.Run(w, 1);
        }
        var page = StudyPeople.Of(w, iris.Id)!;
        Assert.True(page.LessonHours > 0);
        Assert.NotNull(page.Wand);

        Refresh(iris);
        Assert.Contains("lume, sobe", Goal("study.first-spell").Reason);
        PowerCommands.Use(w, ctx, iris, "acendalha", null, null); // pode errar: quem nunca treinou erra
        Assert.DoesNotContain(PlayerGoals.Of(w, iris), g => g.Kind == "study.first-spell");

        PlayerGoal Goal(string kind)
        {
            Refresh(iris);
            return Assert.Single(PlayerGoals.Of(w, iris), g => g.Kind == kind);
        }

        void Refresh(Npc npc)
        {
            long ms = w.CurrentDate.TotalMilliseconds;
            foreach (string need in new[] { "hunger", "thirst", "sleep", "social" }) npc.SetBuiltinNeedAtMs(need, 100, ms);
        }
    }

    [Fact]
    public void Someone_without_the_gift_gets_no_goal_of_magic()
    {
        var s = new Scene();
        Assert.DoesNotContain(PlayerGoals.Of(s.World, s.Outsider), g => g.Kind.StartsWith("study.", StringComparison.Ordinal));
        Assert.Contains(PlayerGoals.Of(s.World, s.Hero), g => g.Kind == "study.lesson");
    }
}
