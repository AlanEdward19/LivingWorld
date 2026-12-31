using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Cultures;
using LivingWorld.Simulation.Population.Family;
using static LivingWorld.Tests.Unit.Cultures.CultureWorlds;

namespace LivingWorld.Tests.Unit.Cultures;

/// <summary>#1226: o que cada um acha do outro povo se aprende em casa, muda com a convivência e pesa em quem se ajuda e com quem se casa.</summary>
public class PeopleOpinionTests
{
    private const int Pairs = 20, Pass = 18, Other = 2;

    private static readonly CultureRules Rules = new CultureRules { Opinions = new() }.With((1, "coletivismo", 50), (2, "coletivismo", 80));

    private static double After(ulong seed, int years, Action<WorldState, LivingWorld.Domain.Cities.City, Npc> live, bool child = false, int? taught = null)
    {
        var world = Empty(seed, Rules);
        var city = AddCity(world, 2, 2);
        var random = new Random((int)seed);
        var foreigner = AddPerson(world, AddCity(world, 9, 9), 40, Other); // o outro povo existe, longe
        var parent = AddPerson(world, city, 30, personality: RandomPersonality(random));
        var person = child ? AddPerson(world, city, 1, personality: RandomPersonality(random), mother: parent.Id) : parent;
        AddHome(world, city, child ? [parent, person] : [parent]);
        if (taught is { } value) world.Cultures!.Opinions = [new(parent.Id.Value, Other, value)];
        live(world, city, person);
        Years(world, years);
        Assert.True(foreigner.IsAlive);
        return PeopleOpinions.Of(world, person, Other);
    }

    [Fact]
    public void A_child_learns_the_distrust_of_whoever_raises_it()
    {
        var pairs = Enumerable.Range(1, Pairs).Select(s => (Wary: After((ulong)s, 8, (_, _, _) => { }, child: true, taught: -900),
            Open: After((ulong)s, 8, (_, _, _) => { }, child: true, taught: 500))).ToList();
        Assert.True(pairs.Count(p => p.Wary < p.Open - 0.3) >= Pass, string.Join(" ", pairs));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Living_with_them_lowers_the_distrust(bool friend)
    {
        void Meet(WorldState world, LivingWorld.Domain.Cities.City city, Npc person)
        {
            var neighbour = AddPerson(world, city, 30, Other);
            if (friend) world.GetOrCreateRelationship(new RelationshipKey(person.Id, neighbour.Id), 0).Shift(RelationshipAxis.Affection, 60);
        }
        var pairs = Enumerable.Range(1, Pairs).Select(s => (Apart: After((ulong)s, 10, (_, _, _) => { }, taught: -600), Together: After((ulong)s, 10, Meet, taught: -600))).ToList();
        Assert.True(pairs.Count(p => p.Together > p.Apart + 0.1) >= Pass, string.Join(" ", pairs));
        Assert.All(pairs, p => Assert.Equal(-0.6, p.Apart, 3)); // sem contato, a opinião não muda sozinha
    }

    [Fact]
    public void A_crime_blamed_on_one_of_them_raises_it_and_one_with_no_suspect_does_not()
    {
        double Robbed(bool suspect) => After(3, 1, (world, city, person) =>
        {
            world.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
            var thief = world.Npcs.First(n => n.Culture.Id == Other);
            world.Crime!.Cases.Add(new CrimeCase
            {
                Closed = true, // a corte já decidiu: o caso sai do livro muito antes da virada do ano
                Id = 1,
                Kind = CrimeKind.Theft,
                Offender = thief.Id.Value,
                Victim = person.Id.Value,
                Tick = world.CurrentDate.TotalHours,
                Accused = suspect ? thief.Id.Value : -1,
            });
            Justice.Daily(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler), 1);
            Assert.Empty(world.Crime.Cases);
        }, taught: 200);
        Assert.Equal(-0.2, Robbed(true), 3);
        Assert.Equal(0.2, Robbed(false), 3);
    }

    [Fact]
    public void An_adult_starts_wary_of_a_strange_people_and_has_no_opinion_of_his_own()
    {
        Assert.True(After(1, 1, (_, _, _) => { }) < 0);
        var world = Empty(1, Rules);
        var one = AddPerson(world, AddCity(world, 2, 2), 30);
        Years(world, 1);
        Assert.Equal(1, PeopleOpinions.Factor(world, one, one));
    }

    [Fact]
    public void Who_distrusts_them_wants_less_to_marry_one_of_them()
    {
        double Want(ulong seed, int opinion)
        {
            var world = Empty(seed, Rules);
            var city = AddCity(world, 2, 2);
            var random = new Random((int)seed);
            var who = AddPerson(world, city, 25, personality: RandomPersonality(random));
            var other = new Npc(world.NextNpcIdAndAdvance(), "o", Sex.Male, who.BirthDate, new CultureId(Other), city.Location, null, null, null, 100,
                RandomPersonality(random), ProfessionType.None, city.Location, city: city.Id);
            world.AddNpc(other);
            world.Cultures!.Opinions = [new(who.Id.Value, Other, opinion)];
            return CourtshipSystem.Wish(world, who, other).Want;
        }
        var pairs = Enumerable.Range(1, Pairs).Select(s => (Wary: Want((ulong)s, -800), Neutral: Want((ulong)s, 0), Open: Want((ulong)s, 800))).ToList();
        Assert.True(pairs.Count(p => p.Wary < p.Neutral && p.Neutral < p.Open) >= Pass, string.Join(" ", pairs));
    }

    [Fact]
    public void The_opinions_survive_the_snapshot_and_without_the_rule_nothing_is_written()
    {
        var world = Empty(5, Rules);
        var city = AddCity(world, 2, 2);
        AddPerson(world, city, 30);
        AddPerson(world, city, 30, Other);
        Years(world, 2);
        Assert.Equal(2, world.Cultures!.Opinions!.Count);
        var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(again));
        Assert.Equal(world.Cultures.Opinions, again.Cultures!.Opinions);

        var plain = Empty(5, Rules with { Opinions = null });
        AddPerson(plain, AddCity(plain, 2, 2), 30);
        Years(plain, 2);
        Assert.DoesNotContain("Opinions", WorldSnapshot.Serialize(plain));
    }

    [Fact]
    public void The_scenario_reads_the_block_and_refuses_a_wrong_number_with_the_path()
    {
        Assert.Equal(new PeopleOpinionRules { CrimeDrop = 0.1 }, CultureScenarioBlock.Read("""{"CultureValues":{"Opinions":{"CrimeDrop":0.1}}}""").Value!.Rules!.Opinions);
        Assert.StartsWith("CultureValues.Opinions.CrimeDrop", CultureScenarioBlock.Read("""{"CultureValues":{"Opinions":{"CrimeDrop":2}}}""").Error);
    }
}
