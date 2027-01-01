using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>Onde a visita (#1022) e as penas da época (#1023) encontram a fuga de quem tem um poder que o tira da cela (#1247).</summary>
public class JailBreakVisits1022Tests
{
    private static readonly JailBreakRules Sure = new() { ChancePerDay = 1, FamilyHolds = 0, CaughtPerGuard = 0 };

    private static (Extraordinary.Realtime.PowerArena Arena, Custody Held) Cell(CourtRules court, bool player = false)
    {
        var a = Of(3, Power("porta", "\"npc.teleport:50\""), "porta", player: player);
        a.World.UseCrime(CrimeRules.Default with { Court = court });
        a.Hero.ImprintPersonality(a.Hero.Personality with { RiskAversion = 0 });
        var crime = new CrimeCase { Id = a.World.Crime!.NextCaseId++, Accused = a.Hero.Id.Value, City = a.Hero.City.Value, Victim = a.Other.Id.Value, ReportedBy = a.Other.Id.Value };
        a.World.Crime.Cases.Add(crime);
        long now = a.World.CurrentDate.TotalHours;
        CourtCustody.Put(a.World, a.Hero, CustodyKind.Sentence, crime.Id, a.Hero.CurrentLocation, now + 9600, now);
        return (a, a.World.Crime.Court!.CustodyOf(a.Hero.Id.Value)!);
    }

    /// <summary>O caso sai do livro logo depois do julgamento: a vítima vem da pena, e sem ela ninguém vira vítima por engano.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_breaks_out_after_the_case_left_the_book_still_owes_a_name_to_the_right_people(bool known)
    {
        var (a, held) = Cell(new CourtRules { JailVisits = new VisitRules(), Breakout = Sure });
        long? other = known ? a.Other.Id.Value : null;
        (held.Victim, held.Accuser) = (other, other);
        a.World.Crime!.Cases.Clear();
        Assert.True(JailBreak.Tried(a.World, a.Ctx, a.World.Crime.Court!, held, a.Hero));
        var outlaw = Assert.Single(a.World.Crime.Court!.Outlaws);
        Assert.Equal((other, other), (outlaw.Victim, outlaw.Accuser));
    }

    [Theory]
    [InlineData("cadeia", true)]
    [InlineData("trabalho", false)]
    public void The_attempt_before_the_trial_costs_days_in_jail_only_where_there_is_jail(string penalty, bool jailed)
    {
        var (a, held) = Cell(new CourtRules { JailVisits = new VisitRules(), Breakout = Sure, Penalties = new PenaltyRules { Exists = [penalty] } });
        (held.Attempts, held.LastVisitTick) = (1, 7);
        CourtCustody.Release(a.World, a.Ctx, held, "sentenca", silent: true);
        JailBreak.Owed(a.World, a.Ctx, a.Hero, a.World.Crime!.Cases[0], held);
        Assert.Equal(jailed ? 7 : null, a.World.Crime.Court!.CustodyOf(a.Hero.Id.Value)?.LastVisitTick);
        Assert.Equal(jailed, a.World.Crime.Court.CustodyOf(a.Hero.Id.Value) is not null);
    }

    [Fact]
    public void The_time_out_of_the_game_does_not_count_as_time_without_visits_and_the_basket_waits()
    {
        var (a, held) = Cell(new CourtRules { JailVisits = new VisitRules() }, player: true);
        (held.FoodLeft, held.LastVisitTick) = (2, a.World.CurrentDate.TotalHours);
        PlayerAway.Leave(a.World, a.Ctx, a.Hero);
        for (int day = 1; day <= 10; day++)
        {
            a.World.CurrentDate = a.World.CurrentDate.AddHours(a.World.Calendar.HoursPerDay);
            CourtSession.Daily(a.World, a.Ctx, day, courtDay: false);
        }
        PlayerAway.Return(a.World, a.Ctx, a.Hero);
        Assert.Same(held, a.World.Crime!.Court!.CustodyOf(a.Hero.Id.Value));
        Assert.Equal((2L, a.World.CurrentDate.TotalHours), (held.FoodLeft, held.LastVisitTick!.Value));
    }

    /// <summary>Dado por morto enquanto está fora do jogo: a comida da cela vai com o que é dele para os seus, e não some na volta da corte.</summary>
    [Fact]
    public void The_food_left_to_someone_given_up_for_dead_goes_home()
    {
        var (a, held) = Cell(new CourtRules { JailVisits = new VisitRules() }, player: true);
        var home = a.World.FindHousehold(a.Hero.Household!.Value)!;
        var food = new ResourceType(a.World.EconomyRules.FoodResourceId);
        held.FoodLeft = 2;
        PlayerAway.Leave(a.World, a.Ctx, a.Hero);
        long before = home.Stock.GetValueOrDefault(food), since = a.Hero.DisappearedAtTick!.Value;
        new PlayerSearchSystem().HandleEvent(a.World, a.Ctx, new ScheduledEvent(since, 0, PlayerSearchSystem.SystemName, $"presume|{a.Hero.Id.Value}|{since}"));
        Assert.NotNull(a.Hero.PresumedDeadAtTick);
        Assert.Equal((0L, before + 2), (held.FoodLeft, home.Stock.GetValueOrDefault(food)));
    }
}
