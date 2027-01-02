using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior.Decision;

/// <summary>#1428: o plano do dia se mantém. A falta de gente, sozinha, não tira do turno nem da cama; trabalhar fora do turno cede ao sono e à falta de
/// gente; e em casa ninguém "conversa" sem ninguém. Sem a regra, o de antes (a pessoa 6 da vila pequena, semente 2, emendou 58 h de trabalho).</summary>
public class DayPlan1428Tests
{
    private static WorldState World(bool plan = true) => Village(plan).World;

    private static (WorldState World, WorldClock Clock) Village(bool plan, int people = 0)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        return ScenarioRunner.Create(1, initialPopulation: people, needsRules: needs with { Psyche = needs.Psyche with { KeepsDayPlan = plan ? true : null } });
    }

    private static Npc Person(WorldState world, long id = 1, int dx = 6, int hunger = 100, int sleep = 100, int social = 0, int ageYears = 30)
    {
        var city = world.ActiveCities().First();
        var at = new CellCoord(city.Location.X + dx, city.Location.Y);
        long now = world.CurrentDate.TotalHours;
        var npc = new Npc(new NpcId(id), $"p{id} Galmor", Sex.Female, world.CurrentDate.AddYears(-ageYears), ScenarioRunner.DefaultCulture, at,
            motherId: null, fatherId: null, household: null, health: 100, personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!,
            profession: ProfessionType.None, currentLocation: at, city: city.Id);
        world.AddNpc(npc);
        var home = new Household(new HouseholdId(id), at, npc.Id, [npc.Id], city: city.Id);
        world.AddHousehold(home);
        npc.JoinHousehold(home.Id);
        npc.ConfigureNeedDecay(world.NeedsRules, now);
        npc.SetHunger(hunger, now);
        npc.SetThirst(100, now);
        npc.SetSleep(sleep, now);
        npc.SetSocial(social, now);
        return npc;
    }

    private static bool Waits(WorldState world, Npc npc, ActionType routine)
    {
        ActionType? now = routine;
        return BehaviorDecisionSystem.CompanyWaits(world, npc, world.NeedsRules, world.ActionCatalog, LifeStage.Adult, world.CurrentDate.TotalHours, ref now);
    }

    private static ActionType WorksOn(WorldState world, Npc npc, ActionType routine)
    {
        ActionType? now = routine;
        return BehaviorDecisionSystem.WorkOutsideTheShift(world, npc, world.NeedsRules, world.ActionCatalog, LifeStage.Adult, world.CurrentDate.TotalHours, ref now);
    }

    [Theory]
    [InlineData(ActionType.Work, true)]
    [InlineData(ActionType.Sleep, true)]
    [InlineData(ActionType.Idle, false)]
    [InlineData(ActionType.Socialize, false)]
    public void Missing_company_waits_for_the_free_hours(ActionType routine, bool waits)
    {
        var world = World();
        Assert.Equal(waits, Waits(world, Person(world, sleep: 60, social: 40), routine)); // falta, mas não no fundo: TemperAndFreeHands1428Tests
        if (routine == ActionType.Sleep) Assert.False(Waits(world, Person(world, 2, sleep: 100, social: 40), routine)); // já descansou: levanta
        var before = World(plan: false);
        Assert.False(Waits(before, Person(before), routine));
    }

    [Fact]
    public void A_baby_has_no_day_plan_and_calls_for_company_at_once()
    {
        var world = World();
        Assert.False(Waits(world, Person(world, ageYears: 1), ActionType.Sleep));
    }

    [Fact]
    public void Hunger_and_tiredness_do_not_wait()
    {
        var world = World();
        Assert.False(Waits(world, Person(world, 1, hunger: 10), ActionType.Work));
        Assert.False(Waits(world, Person(world, 2, sleep: 10), ActionType.Work));
    }

    [Fact]
    public void Work_outside_the_shift_yields_to_sleep_and_to_company_but_not_to_hunger()
    {
        var world = World();
        Assert.Equal(ActionType.Sleep, WorksOn(world, Person(world, 1, sleep: 10), ActionType.Sleep));
        Assert.Equal(ActionType.Socialize, WorksOn(world, Person(world, 2), ActionType.Idle));
        Assert.Equal(ActionType.Work, WorksOn(world, Person(world, 3, hunger: 10), ActionType.Idle)); // é de onde sai o pão
        Assert.Equal(ActionType.Work, WorksOn(world, Person(world, 4, sleep: 10), ActionType.Work)); // no turno
        var before = World(plan: false);
        Assert.Equal(ActionType.Work, WorksOn(before, Person(before, 1, sleep: 10), ActionType.Sleep));
    }

    [Fact]
    public void Nobody_talks_alone_at_home_unless_missing_company()
    {
        static ActionType Leisure(WorldState w, Npc n, ActionType chosen = ActionType.Socialize) =>
            BehaviorDecisionSystem.TalksOnlyWithSomeone(w, n, ActionType.Socialize, chosen, w.CurrentDate.TotalHours);

        var world = World();
        var alone = Person(world, social: 100);
        Assert.Equal(ActionType.Idle, Leisure(world, alone));
        var visitor = Person(world, 2, dx: 7, social: 100);
        Assert.Equal(ActionType.Socialize, Leisure(world, alone, ActionType.Idle)); // chegou alguém: a conversa volta
        visitor.MoveTo(new CellCoord(visitor.CurrentLocation.X - 15, visitor.CurrentLocation.Y), world.CurrentDate.TotalHours);
        alone.SetSocial(69, world.CurrentDate.TotalHours);
        Assert.Equal(ActionType.Socialize, Leisure(world, alone)); // ainda queria ver gente
        alone.SetSocial(71, world.CurrentDate.TotalHours);
        Assert.Equal(ActionType.Idle, Leisure(world, alone));
        alone.SetSocial(10, world.CurrentDate.TotalHours);
        Assert.Equal(ActionType.Socialize, Leisure(world, alone)); // a falta de gente ainda a faz procurar

        var before = World(plan: false);
        Assert.Equal(ActionType.Socialize, Leisure(before, Person(before, social: 100)));
    }

    /// <summary>Quem está entediado, ou sente que ninguém repara nele, não se aquieta em casa por ter companhia em dia: a vontade de conversar fica, e é dela que sai a ida ao largo (#147). O cansado se aquieta.</summary>
    [Theory]
    [InlineData("leisure", ActionType.Socialize)]
    [InlineData("esteem", ActionType.Socialize)]
    [InlineData("rest", ActionType.Idle)]
    public void The_bored_do_not_settle_down_at_home(string need, ActionType stays)
    {
        var rules = LivingWorld.Simulation.Behavior.Needs.DefaultNeeds.ApplyTo(ScenarioRunner.DefaultNeedsRules);
        var (world, _) = ScenarioRunner.Create(1, initialPopulation: 0, needsRules: rules with { Psyche = rules.Psyche with { KeepsDayPlan = true } });
        var tables = LivingWorld.Simulation.Behavior.Needs.InnerNeeds.TablesOf(world.NeedsRules)!;
        var person = Person(world, social: 100);
        ActionType Chooses() => BehaviorDecisionSystem.TalksOnlyWithSomeone(world, person, ActionType.Socialize, ActionType.Socialize, world.CurrentDate.TotalHours);
        void Feel(int low) => person.SetInnerNeeds(new(new int[tables.Count], world.CurrentDate.TotalMilliseconds, 0, moodMs: 0, low: low));

        Feel(0);
        Assert.Equal(ActionType.Idle, Chooses());
        Feel(1 << Enumerable.Range(0, tables.Count).Single(i => tables.Inner[i].Id == need));
        Assert.Equal(stays, Chooses());
    }

    /// <summary>A companhia que não aguenta a noite e o turno já tira de casa na hora livre, sem esperar as noites sozinho (AD-186).</summary>
    [Theory]
    [InlineData(40, true)]
    [InlineData(80, false)]
    public void She_goes_out_before_the_loneliness_comes(int social, bool goes)
    {
        var world = World();
        Assert.Equal(goes, BehaviorDecisionSystem.CompanyDestinationOf(world, Person(world, social: social)) is not null);
        var before = World(plan: false);
        Assert.Null(BehaviorDecisionSystem.CompanyDestinationOf(before, Person(before, social: social)));
    }

    /// <summary>Quem já sai atrás de gente conta como freguês de quem pensa em abrir a casa (#186): o motivo de sair e o de abrir são o mesmo.</summary>
    [Theory]
    [InlineData(true, 40, true)]
    [InlineData(true, 80, false)]
    [InlineData(false, 40, false)]
    public void An_open_house_counts_who_goes_out_for_company(bool plan, int social, bool counts)
    {
        var world = World(plan);
        var npc = Person(world, social: social);
        npc.CreditWallet(new Money(100_000));
        var company = LivingWorld.Simulation.Cities.Houses.OpenHouseDecision.Read(world, new LivingWorld.Domain.Cities.OpenHouseRules(), world.ActiveCities().First(), 1, 1_000_000).Company;
        Assert.Equal(counts, company.Exists(w => w.Npc.Id == npc.Id));
    }

    /// <summary>Pelo tick inteiro: a falta de gente não tira da cama.</summary>
    [Fact]
    public void Lonely_people_sleep_at_night()
    {
        double with = AwakeAtNight(plan: true), before = AwakeAtNight(plan: false);
        Assert.True(with < before / 2, $"com o plano {with:P0} das horas da madrugada acordados; antes, {before:P0}");

        static double AwakeAtNight(bool plan)
        {
            var (world, clock) = Village(plan, people: 12);
            int awake = 0, hours = 0;
            for (int h = 0; h < 4 * 24; h++)
            {
                foreach (var npc in world.Npcs)
                {
                    npc.SetSocial(0, world.CurrentDate.TotalHours);
                    npc.SetHunger(100, world.CurrentDate.TotalHours);
                    npc.SetThirst(100, world.CurrentDate.TotalHours);
                }
                clock.Tick(world);
                if (h < 24 || world.CurrentDate.Hour is < 1 or > 3) continue;
                foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18))
                {
                    hours++;
                    if (npc.CurrentAction != ActionType.Sleep) awake++;
                }
            }
            return awake / (double)hours;
        }
    }
}
