using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Crime.CrimeTestWorld;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#150 com o crime: a idade já pesa pela testosterona (<c>SexAgeExponent</c>); o que o temperamento amadurece em todo mundo não pesa de novo. A diferença entre duas
/// pessoas da mesma idade segue valendo inteira.</summary>
public class CrimeAgeTests
{
    private static readonly PersonalityRules Default = PersonalityRules.Default, Fixed = Default with { Maturation = [] };

    private static WorldState World(PersonalityRules personality)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        return ScenarioRunner.Create(1, initialPopulation: 0, needsRules: needs with { Psyche = needs.Psyche with { Personality = personality } }).World;
    }

    /// <summary>A pessoa comum da idade: 50 em tudo aos 18, e a mudança média de lá para cá, com o tanto a mais de impulsividade que o teste pedir.</summary>
    private static Personality Common(PersonalityRules rules, int age, int moreImpulsive = 0)
    {
        int Trait(int i) => (int)Math.Round(50 + rules.MeanShiftAt(i, age)) + (i == 8 ? moreImpulsive : 0);
        return Personality.Create(Trait(0), Trait(1), Trait(2), Trait(3), Trait(4), Trait(5), Trait(6), Trait(7), Trait(8), Trait(9)).Value!;
    }

    private static (double Theft, double Violence) Chance(PersonalityRules rules, int age, int moreImpulsive = 0)
    {
        var world = World(rules);
        var npc = Add(world, Common(rules, age, moreImpulsive), age: age);
        long now = world.CurrentDate.TotalHours;
        return (CrimeSystem.PlannedTheftPerYear(world, npc, 0, now, out _), Violence.Propensity(world, world.CrimeRules!.Violence, npc, now));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(35)]
    [InlineData(60)]
    public void The_common_person_of_any_age_steals_and_fights_as_much_as_the_body_says(int age)
    {
        var (matured, still) = (Chance(Default, age), Chance(Fixed, age));
        Assert.True(still.Theft > 0 && still.Violence > 0);
        Assert.Equal(still.Theft, matured.Theft, 9);
        Assert.Equal(still.Violence, matured.Violence, 9);
    }

    [Fact]
    public void Age_still_weighs_through_the_body_and_the_difference_between_two_people_stays()
    {
        Assert.True(Chance(Default, 60).Theft < Chance(Default, 20).Theft);
        Assert.True(Chance(Default, 60).Violence < Chance(Default, 20).Violence);
        var (common, rash) = (Chance(Default, 45), Chance(Default, 45, moreImpulsive: 20));
        Assert.True(rash.Theft > common.Theft && rash.Violence > common.Violence);
        Assert.Equal(Chance(Fixed, 45, moreImpulsive: 20).Violence, rash.Violence, 9);
    }
}
