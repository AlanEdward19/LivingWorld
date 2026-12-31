using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Population.Body;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Health;

/// <summary>#764: a família foge da cidade com doença temida para a vizinha, e leva a doença. #1274: um começo de surto por cidade.</summary>
public class EpidemicFlightTests(ITestOutputHelper output)
{
    private const int Plague = 2;
    private static readonly WorldCalendar Calendar = ScenarioRunner.DefaultCalendar;
    private static readonly ResourceType Food = new(1);
    private static readonly DiseaseEvolutionRules Fled = new() { MutationPerCase = 0, SpilloverPerAnimalYear = 0, HouseholdFlightFear = 0.3, QuarantineFear = 1 };

    /// <summary>Duas cidades iguais, com casa e comida; <paramref name="deaths"/> de cada dez doentes que a primeira viu morreram.</summary>
    private static (WorldState World, City Sick, City Other) TwoTowns(ulong seed, int deaths, DiseaseEvolutionRules evolution, int houses = 12)
    {
        var profile = new DiseaseProfile(Plague, 0.3, 0, 20, 720) { Route = DiseaseRoute.Respiratory, HealthPenalty = 10, BedriddenShare = 0 };
        var rules = CityRules.Create(
            enabled: true, foodShortageThreshold: 20, housingShortageThreshold: 20, securityShortageThreshold: 20, emigrationRatePerDeficitUnit: 0.1,
            0, 1, 1, 0.2,
            foundingConcentrationThreshold: 0.5, foundingResourceThreshold: 0.5, foundingRouteThreshold: 0.5,
            foundingDefensibilityThreshold: 0.5, foundingLeadershipThreshold: 0.5, organizationTicks: 10, materializationIdleTicksBeforeEligible: 5).Value!;
        var world = new WorldState(Calendar, seed, ScenarioRunner.DefaultMap(17), ScenarioRunner.DefaultPopulationCatalog, ScenarioRunner.DefaultPopulationRules,
            ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog, ScenarioRunner.DefaultLifeStageRules, familyRules: ScenarioRunner.DefaultFamilyRules,
            diseaseRules: new DiseaseRules(true, [profile], int.MaxValue, 0) { Evolution = evolution, CommunityContactsPerDay = 3 }, cityRules: rules);
        world.CurrentDate = WorldDate.Epoch(Calendar).AddYears(80);
        var towns = new[] { new CellCoord(0, 0), new CellCoord(6, 6) }.Select(at => new City(world.NextCityId(), at, 0, null, AggregatePopulationPool.Empty)).ToArray();
        foreach (var town in towns)
        {
            world.AddCity(town);
            for (int h = 0; h < houses; h++)
            {
                var people = Enumerable.Range(0, 3).Select(_ => HormonesTests.Person(world, Sex.Male, 30)).ToArray();
                var home = new Household(world.NextHouseholdIdAndAdvance(), town.Location, people[0].Id, [.. people.Select(p => p.Id)], city: town.Id);
                home.Deposit(Food, 5000);
                world.AddHousehold(home);
                foreach (var p in people) { p.JoinHousehold(home.Id); p.JoinCity(town.Id); p.MoveTo(town.Location, world.CurrentDate.TotalHours); }
            }
        }
        if (deaths > 0)
        {
            world.AddStrain(new DiseaseStrain(Plague, profile, DiseaseOrigin.Mutation, 1, 1, 0, towns[0].Id)
            { Cases = 1000, Deaths = deaths, Recognized = true, Seen = [new(towns[0].Id, 10, deaths, [])] });
        }
        return (world, towns[0], towns[1]);
    }

    private static void Sicken(WorldState world, City town, int people)
    {
        long now = world.CurrentDate.TotalHours;
        foreach (var npc in world.Npcs.Where(n => n.City == town.Id).OrderBy(n => n.Id.Value).Take(people).ToList())
            world.AddInfection(new Infection(npc.Id, Plague, now + 20 * 24) { InfectedTick = now, OnsetTick = now, Symptomatic = true });
    }

    private static int Leaving(WorldState world, City from)
    {
        new MigrationSystem().Tick(world, HormonesTests.Ctx(world));
        return world.Households.Count(h => h.City == from.Id && h.PendingRelocationCity is not null);
    }

    [Fact]
    public void More_houses_leave_the_town_with_a_feared_outbreak_than_the_same_town_without_it()
    {
        int more = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            int Run(int deaths, DiseaseEvolutionRules rules)
            {
                var (world, sick, _) = TwoTowns(seed, deaths, rules);
                Sicken(world, sick, 4);
                return Leaving(world, sick);
            }
            int fled = Run(9, Fled), calm = Run(0, Fled), off = Run(9, Fled with { HouseholdFlightFear = null });
            Assert.Equal((0, 0), (calm, off));
            if (fled > calm) more++;
        }
        output.WriteLine($"pares com mais casas partindo: {more} de 20");
        Assert.True(more >= 18);
    }

    [Fact]
    public void Nobody_flees_to_a_town_as_feared_and_without_the_sick_nothing_changes()
    {
        var (world, sick, other) = TwoTowns(3, 9, Fled);
        Assert.Equal(0, Leaving(world, sick)); // ninguém doente
        world.ReplaceStrain(world.FindStrain(Plague)! with { Seen = [new(sick.Id, 10, 9, []), new(other.Id, 10, 9, [])] });
        Sicken(world, sick, 4);
        Sicken(world, other, 4);
        Assert.Equal(0, Leaving(world, sick));
    }

    /// <summary>A casa foge com o doente, a doença pega no destino pelas regras comuns, e ninguém volta quando o surto da origem passa.</summary>
    [Fact]
    public void The_sick_who_flee_carry_the_disease_and_the_house_does_not_go_back()
    {
        var (world, sick, other) = TwoTowns(5, 9, Fled);
        Sicken(world, sick, 4);
        Assert.True(Leaving(world, sick) > 0);
        var carriers = world.Infections.Select(i => i.Npc).ToHashSet();
        var clock = new WorldClock([new BehaviorDecisionSystem(), new RelocationArrivalSystem()]);
        for (int i = 0; i < 300 && world.Households.Any(h => h.PendingRelocationCity is not null); i++)
        {
            clock.Tick(world);
            foreach (var npc in world.Npcs.Where(n => n.IsAlive))
                NpcWakeScheduler.ScheduleWake(world, HormonesTests.Ctx(world), npc.Id.Value, world.CurrentDate.TotalHours + 1);
        }
        Assert.Contains(carriers, id => world.FindNpc(id)!.City == other.Id);
        var before = world.Npcs.Where(n => n.City == other.Id).Select(n => n.Id).ToHashSet();
        new WorldClock([new OutbreakSystem()]).Run(world, 5 * 24);
        Assert.Contains(world.Infections, i => !carriers.Contains(i.Npc) && before.Contains(i.Npc));

        foreach (var infection in world.Infections.ToList()) world.RemoveInfection(infection.Npc, infection.Disease);
        Assert.Equal(0, Leaving(world, other));
    }

    [Theory]
    [InlineData(1ul)]
    [InlineData(2ul)]
    [InlineData(3ul)]
    public void A_disease_let_loose_over_two_towns_starts_one_outbreak_in_each(ulong seed)
    {
        var (world, a, b) = TwoTowns(seed, 0, Fled);
        // as duas cidades se alternam na ordem de número das pessoas
        foreach (var npc in world.Npcs) npc.JoinCity(npc.Id.Value % 2 == 0 ? a.Id : b.Id);
        var sink = new HormonesTests.Sink();
        var done = DiseaseIntroductions.Apply(world, HormonesTests.Ctx(world, sink), new DiseaseIntroduction { DiseaseId = Plague, Region = new(3, 3, 50), Cases = 40 });
        Assert.True(done.IsSuccess, done.Error);
        var towns = sink.Events.Where(e => e.Kind == WorldEventKind.OutbreakStarted).Select(e => e.Payload.Split('|')[2]).ToList();
        Assert.Equal(2, towns.Count);
        Assert.Equal(2, towns.Distinct().Count());
    }
}
