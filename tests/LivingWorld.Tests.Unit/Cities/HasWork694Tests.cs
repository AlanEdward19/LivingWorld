using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#694: o cargo do livro de carreiras é trabalho para o casamento, o primeiro filho, a violência em casa e a emigração, ainda que não ponha a pessoa na equipe de um prédio (<c>Npc.Employer</c> nulo).</summary>
public class HasWork694Tests
{
    [Fact]
    public void A_couple_with_a_career_post_has_an_earner_and_does_not_put_off_the_first_child()
    {
        var world = Load();
        var (man, woman) = (Free(world, Sex.Male), Free(world, Sex.Female));
        Broke(world, man, woman);
        double idle = HouseholdMeans.OfCouple(world, man, woman), waits = HouseholdMeans.FirstBirthReadiness(world, woman, man, null);
        Post(world, man);
        Assert.Equal(world.FamilyRules.Pressure!.MarriageEarnerShare, HouseholdMeans.OfCouple(world, man, woman) - idle, 6);
        Assert.InRange(waits, 0, 0.99);
        Assert.Equal(1, HouseholdMeans.FirstBirthReadiness(world, woman, man, null));
    }

    [Fact]
    public void A_career_post_is_not_unemployment_in_the_stress_of_the_home()
    {
        var world = Load();
        var npc = Free(world, Sex.Male);
        npc.CreditWallet(new Money(1_000_000)); // nem miséria nem fome: só o desemprego difere
        world.FindHousehold(npc.Household!.Value)!.Deposit(new LivingWorld.Domain.Geography.ResourceType(1), 100);
        var crime = world.CrimeRules!;
        double idle = DomesticViolence.ChancePerYear(world, crime.Domestic!, crime.Violence, npc, world.CurrentDate.TotalHours, 0, out string why);
        Post(world, npc);
        double works = DomesticViolence.ChancePerYear(world, crime.Domestic!, crime.Violence, npc, world.CurrentDate.TotalHours, 0, out string then);
        Assert.Equal("desemprego", why);
        Assert.NotEqual("desemprego", then);
        Assert.Equal(1 + crime.Domestic!.UnemployedStress, idle / works, 6);
    }

    [Fact]
    public void Who_holds_a_career_post_does_not_emigrate_for_lack_of_work()
    {
        var world = Load();
        var npc = world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value).First(n =>
        {
            world.CareersLedger().RemoveJob(n.Id.Value);
            return n.Employer is null && EmigrationSystem.MayLeave(world, world.FamilyRules.Pressure!.Emigration!, n, world.CurrentDate);
        });
        Post(world, npc);
        Assert.False(EmigrationSystem.MayLeave(world, world.FamilyRules.Pressure!.Emigration!, npc, world.CurrentDate));
    }

    /// <summary>A pena de prisão tira o cargo como tira o emprego comum: a casa deixa de contar com o salário no mesmo dia.</summary>
    [Fact]
    public void Prison_takes_the_career_post_and_the_couple_loses_its_earner()
    {
        var world = Load();
        var (man, woman) = (Free(world, Sex.Male), Free(world, Sex.Female));
        Broke(world, man, woman);
        double idle = HouseholdMeans.OfCouple(world, man, woman);
        Post(world, man);
        Assert.True(HouseholdMeans.OfCouple(world, man, woman) > idle);
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler);
        var crime = new CrimeCase { Id = 1, City = man.City.Value, Accused = man.Id.Value, Victim = woman.Id.Value, Kind = CrimeKind.Theft, Value = 20 };
        CourtSession.Jail(world, ctx, man, crime, 1);
        Assert.True(world.IsHeld(man.Id));
        Assert.Null(world.Careers!.JobOf(man.Id.Value));
        Assert.Equal(idle, HouseholdMeans.OfCouple(world, man, woman));
    }

    /// <summary>O aluguel olha o salário do cargo pelo livro de carreiras; o de quem está preso não conta.</summary>
    [Fact]
    public void The_rent_a_house_can_pay_counts_the_wage_of_a_career_post()
    {
        var world = Load();
        var npc = Free(world, Sex.Male);
        var home = world.FindHousehold(npc.Household!.Value)!;
        long before = LivingWorld.Simulation.Economy.Tenure.HouseMarket.IncomeOf(world, home);
        Post(world, npc);
        long wage = LivingWorld.Simulation.Careers.CareerWork.MonthlyOf(world, npc);
        Assert.True(wage > 0);
        Assert.Equal(before + wage, LivingWorld.Simulation.Economy.Tenure.HouseMarket.IncomeOf(world, home));
    }

    private static Npc Free(WorldState world, Sex sex)
    {
        var npc = world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value).First(n => n.Sex == sex && n.Employer is null && n.Household is not null && n.AgeYears(world.CurrentDate) is >= 25 and < 45 && (n.Reproduction?.Parity ?? 0) == 0);
        world.CareersLedger().RemoveJob(npc.Id.Value);
        return npc;
    }

    private static void Broke(WorldState world, params Npc[] people)
    {
        foreach (var npc in people) npc.TryDebitWallet(npc.Wallet);
    }

    private static void Post(WorldState world, Npc npc)
    {
        world.CareersLedger().AddJob(new() { Npc = npc.Id.Value, Career = "escritorio", Level = 0, Employer = world.Workplaces[0].Id.Value });
        Assert.Null(npc.Employer);
    }

    private static WorldState Load()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md"))) dir = dir.Parent;
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "scenarios", "periods", "altos-do-varal.json")))!.AsObject();
        root.Remove("Packs");
        return ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
    }
}
