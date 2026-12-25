using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#289, #296: quem recebe a visita. Ninguém é visitado no minuto em que levanta, quem saiu nos segundos da campainha não abre a porta, e quem tem visita em casa não sai a passeio.</summary>
public class VisitHost296Tests
{
    private const long Hour = WorldMillis.PerHour;

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    /// <summary>A primeira visita em <paramref name="stage"/> que um NPC recebe.</summary>
    private static (Run Run, VisitState Visit, Npc Host) Until(string stage)
    {
        var run = Couple(body: false, 7, 275);
        var world = run.World;
        VisitState? visit = null;
        for (long stop = Now(world) + 96 * Hour; visit is null; visit = world.Careers?.Visits?.FirstOrDefault(v => v.Stage == stage))
        {
            Assert.True(Now(world) < stop, "nenhuma visita no prazo");
            run.Clock.Tick(world, 5_000);
        }

        return (run, visit, world.FindNpc(new NpcId(visit.Host))!);
    }

    [Fact]
    public void Who_just_got_up_from_the_long_sleep_counts_as_just_up_before_the_ledger_looks()
    {
        var run = Couple(body: false, 14, 275);
        var world = run.World;
        var marcos = world.Npcs.Single(n => n.Name == "Marcos");
        var rules = Visits.RulesOf(world)!;
        var rhythm = world.CareersLedger().RhythmFor(marcos.Id.Value);
        void Slept(double hours)
        {
            (rhythm.Asleep, rhythm.PendingWokeMs, rhythm.SleptMs) = (true, 0, Now(world) - (long)(hours * Hour));
            marcos.SetCurrentActionAtMs(ActionType.Idle, Now(world));
            Assert.True(marcos.SetBuiltinNeedAtMs("sleep", 95, Now(world))); // o sono do dia acaba agora
        }

        Slept(7);
        Assert.True(Now(world) - Rhythm.AnchorMs(world, marcos, Now(world)) > 3 * Hour); // o livro ainda não o olhou: o dia dele seria o de antes de deitar
        Assert.True(Visits.JustUp(world, rules, marcos, Now(world)));
        Slept(1);
        Assert.False(Visits.JustUp(world, rules, marcos, Now(world))); // controle: o cochilo não é o acordar do dia
    }

    [Fact]
    public void Who_left_while_the_bell_rang_does_not_open_the_door()
    {
        var (run, visit, host) = Until("ring");
        var world = run.World;
        foreach (var id in world.FindHousehold(host.Household!.Value)!.Members) // a casa toda saiu pela rua
        {
            var member = world.FindNpc(id)!;
            member.ExitBuilding();
            member.SetFine(null);
            member.MoveTo(new(member.CurrentLocation.X + 30, member.CurrentLocation.Y), 0);
        }

        Assert.NotEqual(visit.Building, PlayerGround.InsideBuilding(world, host));
        long visitor = visit.Visitor;
        for (long until = visit.UntilMs + 1_000; Now(world) < until;) run.Clock.Tick(world, 500);
        Assert.NotEqual("inside", Visits.Of(world, visitor)?.Stage);
    }

    [Fact]
    public void Who_has_a_visit_does_not_go_out_for_a_stroll()
    {
        var run = Couple(body: false, 7, 275);
        var world = run.World;
        var plan = HomePlan.Of(world)!.Pastimes!;
        int stayed = 0;
        for (long stop = Now(world) + 7 * 24 * Hour; stayed < 5 && Now(world) < stop;)
        {
            run.Clock.Tick(world, 60_000);
            foreach (var visit in world.Careers?.Visits?.Where(v => v.Stage == "inside").ToList() ?? [])
            {
                var host = world.FindNpc(new NpcId(visit.Host))!;
                bool CanGoOut() => plan.Items.Any(i => i.Outing is not null && PastimeOuting.Can(world, host, i, plan.LeaveSlackMin, Now(world)));
                Assert.True(Visits.Receives(world, host));
                Assert.False(CanGoOut());
                world.Careers!.Visits!.Remove(visit);
                if (CanGoOut()) stayed++; // controle: sem a visita, neste mesmo minuto, sairia
                world.Careers.Visits.Add(visit);
            }
        }

        Assert.Equal(5, stayed);
    }
}
