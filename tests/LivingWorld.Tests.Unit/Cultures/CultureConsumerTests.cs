using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;
using static LivingWorld.Tests.Unit.Cultures.CultureWorlds;

namespace LivingWorld.Tests.Unit.Cultures;

/// <summary>#115: os consumidores da cultura, em pares da mesma seed contra o braço de controle.</summary>
public class CultureConsumerTests
{
    private const int Seeds = 20;
    private const int Pass = 18;
    private static readonly CultureRules Rules = CultureRules.Medieval;

    [Trait("Category", "Scenario")]
    [Trait("Speed", "Slow")]
    [Fact]
    public void Forced_collectivism_brings_more_aid_per_house()
    {
        double AidPerHouse(ulong seed, CultureRules rules)
        {
            var (world, _) = ScenarioRunner.Create(seed, initialPopulation: 100, cultureRules: rules);
            var sink = new Sink();
            new WorldClock(ScenarioRunner.DefaultSystems(), 1000, sink).Run(world, 4L * world.Calendar.HoursPerYear);
            return (double)sink.Count(WorldEventKind.AidGiven) / world.Households.Count;
        }
        var pairs = ParallelSeeds.Map(1, Seeds, seed =>
            (Preset: AidPerHouse(seed, Rules), High: AidPerHouse(seed, Rules.With((1, "coletivismo", 95)))));
        Assert.True(pairs.Count(p => p.High > p.Preset) >= Pass, string.Join(" ", pairs.Select(p => $"{p.Preset:F2}->{p.High:F2}")));
    }

    /// <summary>Casas que resolvem mudar em um ano: 30 de um adulto na cidade de origem e 30 na outra, com a mesma mesa. Em
    /// <paramref name="dissonant"/>, a origem vive o contrário do que os moradores dela acreditam.</summary>
    private static int Movers(ulong seed, bool dissonant)
    {
        var cities = CityRules.Create(
            enabled: true, foodShortageThreshold: 20, housingShortageThreshold: 20, securityShortageThreshold: 20,
            emigrationRatePerDeficitUnit: 0.1, 1, 1, 1, 0,
            foundingConcentrationThreshold: 0.5, foundingResourceThreshold: 0.5, foundingRouteThreshold: 0.5,
            foundingDefensibilityThreshold: 0.5, foundingLeadershipThreshold: 0.5,
            organizationTicks: 10, materializationIdleTicksBeforeEligible: 5).Value!;
        var world = Empty(seed, Rules, cities);
        var random = new Random((int)seed);
        var (origin, other) = (AddCity(world, 1, 1), AddCity(world, 8, 8));
        foreach (var city in new[] { origin, other })
            for (int i = 0; i < 30; i++)
                AddHome(world, city, AddPerson(world, city, 25 + random.Next(30), 1, RandomPersonality(random)))
                    .Deposit(new ResourceType(1), 200);
        Years(world, 1);
        if (dissonant)
            origin.SetCulture(origin.Culture with { Values = [.. origin.Culture.Values!.Select(v => v > CultureModel.Scale / 2 ? 0 : CultureModel.Scale)] });

        var clock = new WorldClock([new MigrationSystem()]);
        clock.Run(world, world.Calendar.HoursPerYear);
        return world.Households.Count(h => h.City == origin.Id && h.PendingRelocationCity is not null);
    }

    [Fact]
    public void Houses_leave_a_city_where_they_do_not_recognise_themselves()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, seed => (At: Movers(seed, false), Out: Movers(seed, true)));
        Assert.True(pairs.Count(p => p.Out > p.At) >= Pass, string.Join(" ", pairs.Select(p => $"{p.At}->{p.Out}")));
    }

    /// <summary>De 200 jovens, cada um numa casa de ferreiro, quantos seguem o ofício da casa.</summary>
    private static int Followers(ulong seed, double tradition)
    {
        var world = Empty(seed, Rules.With((1, "tradicao", tradition)));
        var city = AddCity(world, 5, 5);
        var random = new Random((int)seed);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        int followed = 0;
        for (int i = 0; i < 200; i++)
        {
            var adult = AddPerson(world, city, 40, 1, RandomPersonality(random));
            adult.SwitchProfession(new ProfessionType(2));
            var youth = AddPerson(world, city, 12, 1, RandomPersonality(random));
            AddHome(world, city, adult, youth);
            VocationMechanic.Choose(world, ctx, youth, ScenarioRunner.DefaultSkillsRules, ScenarioRunner.DefaultLifeStageRules);
            if (youth.Profession.Id == 2) followed++;
        }
        return followed;
    }

    [Fact]
    public void More_children_follow_the_house_trade_the_more_tradition_the_city_holds()
    {
        var runs = ParallelSeeds.Map(1, Seeds, seed => (Low: Followers(seed, 5), Mid: Followers(seed, 50), High: Followers(seed, 95)));
        Assert.True(runs.Count(r => r.Low < r.Mid && r.Mid < r.High) >= Pass, string.Join(" ", runs));
    }

    [Trait("Category", "Scenario")]
    [Trait("Speed", "Slow")]
    [Fact]
    public void Without_drift_the_same_people_live_another_decade()
    {
        string PeopleAfter(double drift)
        {
            var (world, _) = ScenarioRunner.Create(7, initialPopulation: 100, cultureRules: Rules with { DriftPerYear = drift });
            new WorldClock(ScenarioRunner.DefaultSystems(), 1000).Run(world, 10L * world.Calendar.HoursPerYear);
            // as regras diferem por construção: compara o que as pessoas viveram, não a regra
            return System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(world))!["Npcs"]!.ToJsonString();
        }
        var arms = ParallelSeeds.Map([0, 1], arm => PeopleAfter(arm == 0 ? 0 : Rules.DriftPerYear));
        Assert.NotEqual(arms[0], arms[1]);
    }

    [Fact]
    public void Values_weigh_on_the_decision_without_ever_making_a_score_negative()
    {
        var model = CultureModel.Create(Rules).Value!;
        var steal = model.DecisionOf(LivingWorld.Domain.Behavior.ActionType.Steal)!;
        int[] Extreme(int value) => [.. Rules.Axes.Select(_ => value)];
        Assert.Equal(1, model.Multiplier(steal, model.Norm), 9);
        Assert.True(model.Multiplier(steal, Extreme(CultureModel.Scale)) < 1);
        Assert.True(model.Multiplier(steal, Extreme(0)) > 1);
        Assert.All(new[] { 0, CultureModel.Scale }, v => Assert.True(model.Multiplier(model.AidGive!, Extreme(v)) >= 0));
    }
}
