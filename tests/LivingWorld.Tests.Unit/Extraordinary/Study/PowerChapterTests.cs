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
        var pedro = w.FindNpc(new(0))!;
        pedro.Incarnate("jogo");
        clock.Run(w, 2);

        // a carta chegou, e ele ainda não tem nada
        Assert.Equal((11, false), (pedro.AgeYears(w.CurrentDate), PowerArtifacts.Bears(w, pedro.Id, Wand)));
        var school = w.Extraordinary.Study!.Society!.School(StudyPeople.Of(w, pedro.Id)!.School)!;
        Assert.Contains(school.Letter, w.CareersLedger().Notices.Last(n => n.Npc == pedro.Id.Value && n.Kind == "study").Text);

        // a meta manda à loja; lá, comprar é um pedido da roda, pago pela avó
        var goal = Goal("study.kit.varinha");
        Assert.Contains(school.Name, goal.Reason);
        Assert.Equal("go", goal.Step!.Command);
        Place(w, pedro, new CellCoord(goal.Step.X, goal.Step.Y));
        goal = Goal("study.kit.varinha");
        Assert.Equal(("interact", "study-buy:varinha"), (goal.Step!.Command, goal.Step.Verb));
        Assert.Contains(LifeRequests.ForSelf(w, pedro), u => u.Id == goal.Step.Verb);
        long home = w.FindHousehold(pedro.Household!.Value)!.Members.Sum(m => w.FindNpc(m)!.Wallet.Amount);
        var bought = StudyWheel.Do(w, ctx, pedro, null, "study-buy", Wand);
        Assert.True(bought.IsSuccess, bought.Error);
        Assert.True(PowerArtifacts.Bears(w, pedro.Id, Wand));
        Assert.True(w.FindHousehold(pedro.Household!.Value)!.Members.Sum(m => w.FindNpc(m)!.Wallet.Amount) < home);
        Assert.DoesNotContain(PlayerGoals.Of(w, pedro), g => g.Kind == "study.kit.varinha");

        // a escola: a meta diz onde e quando, e a primeira aula é ainda no primeiro dia: ele aprende o primeiro feitiço
        for (int h = 0; w.CurrentDate.TotalHours < 24 && StudyPeople.Of(w, pedro.Id)!.LessonHours == 0; h++)
        {
            Refresh(pedro);
            if (Goal("study.lesson").Step is { } step) Place(w, pedro, new CellCoord(step.X, step.Y));
            clock.Run(w, 1);
        }
        var page = StudyPeople.Of(w, pedro.Id)!;
        Assert.True(page.LessonHours > 0);
        Assert.NotNull(page.Wand);

        Refresh(pedro);
        Assert.Contains("lume, sobe", Goal("study.first-spell").Reason);
        PowerCommands.Use(w, ctx, pedro, "acendalha", null, null); // pode errar: quem nunca treinou erra
        Assert.DoesNotContain(PlayerGoals.Of(w, pedro), g => g.Kind == "study.first-spell");

        PlayerGoal Goal(string kind)
        {
            Refresh(pedro);
            return Assert.Single(PlayerGoals.Of(w, pedro), g => g.Kind == kind);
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
