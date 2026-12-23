using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Population.Family;

/// <summary>A criança pequena e quem cuida dela (#201): levar ou deixar ao sair, o peso no passo e na carga, beber e comer com quem a leva,
/// o risco de ficar só. Sem a regra, ela fica em casa como antes.</summary>
public class ChildCareTests
{
    private static readonly Personality Mid = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static (WorldState World, WorldClock Clock) Create(SmallChildRules? rules, ulong seed = 7) =>
        ScenarioRunner.Create(seed, familyRules: ScenarioRunner.DefaultFamilyRules with { SmallChild = rules });

    private static TickContext Ctx(WorldState world, Sink? sink = null) => new(world, world.Rng, world.Scheduler, sink ?? new Sink());

    private static Npc Person(WorldState world, Sex sex, int age, Household? home, CellCoord at, Npc? mother = null, double weight = 0)
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), "npc", sex, world.CurrentDate.AddYears(-age), new CultureId(1), at,
            mother?.Id, null, household: null, health: 100, personality: Mid, profession: new ProfessionType(1), currentLocation: at);
        if (weight > 0) npc.SetBody(0.8, weight, 4);
        world.AddNpc(npc);
        if (home is null) return npc;
        home.AddMember(npc.Id);
        npc.JoinHousehold(home.Id);
        return npc;
    }

    /// <summary>Uma casa só com a mãe e a criança de <paramref name="childAge"/> anos (12 kg), e o destino a algumas horas dali.</summary>
    private static (WorldState World, Household Home, Npc Mother, Npc Child, CellCoord Far) House(SmallChildRules? rules, int childAge = 1, double weight = 12)
    {
        var (world, _) = Create(rules);
        var at = world.Households.First(h => !h.IsEmpty).Location;
        var mother = Person(world, Sex.Female, 30, null, at);
        var home = new Household(world.NextHouseholdIdAndAdvance(), at, mother.Id, [mother.Id],
            new Dictionary<ResourceType, long> { [new ResourceType(1)] = 50, [new ResourceType(2)] = 50 });
        world.AddHousehold(home);
        mother.JoinHousehold(home.Id);
        var child = Person(world, Sex.Male, childAge, home, at, mother, weight);
        return (world, home, mother, child, new CellCoord(at.X + 20, at.Y));
    }

    private static void Leave(WorldState world, Npc who, CellCoord to, long stay, Sink? sink = null) =>
        ChildCare.OnDeparture(world, Ctx(world, sink), who, to, stay, world.CurrentDate.TotalHours);

    private static void Arrive(WorldState world, Npc who, CellCoord at)
    {
        who.MoveTo(at, world.CurrentDate.TotalHours);
        ChildCare.OnMoved(world, who, at, world.CurrentDate.TotalHours, null);
    }

    [Fact]
    public void Who_would_leave_the_baby_alone_for_the_whole_shift_takes_it_and_walks_slower_with_less_room()
    {
        var (world, home, mother, child, far) = House(SmallChildRules.Default);
        long before = Mobility.TravelMs(world, mother, home.Location, far, 1.0);
        long room = PersonalCarry.RoomOf(world, mother).WeightG;

        Leave(world, mother, far, stay: 9);

        Assert.Equal(mother.Id.Value, child.CarriedBy);
        Assert.Equal(12_000, mother.Arms!.Grams);
        Assert.Equal(room - 12_000, PersonalCarry.RoomOf(world, mother).WeightG);
        double expected = Mobility.LoadFactorOfKg(world.StreetRules, 12);
        Assert.True(expected > 1);
        Assert.Equal(expected, Mobility.TravelMs(world, mother, home.Location, far, 1.0) / (double)before, 2);
        Assert.Equal(home.Location, child.CurrentLocation); // só chega quando ela chega

        Arrive(world, mother, far);
        Assert.Equal(far, child.CurrentLocation);
        Arrive(world, mother, home.Location);
        Assert.Equal(home.Location, child.CurrentLocation);
        Assert.Null(child.CarriedBy);
        Assert.Null(mother.Arms);
    }

    [Fact]
    public void The_child_stays_when_someone_of_the_house_stays_when_the_trip_is_short_and_when_the_rule_is_off()
    {
        var kept = House(SmallChildRules.Default);
        var brother = Person(kept.World, Sex.Male, 9, kept.Home, kept.Home.Location, kept.Mother);
        Leave(kept.World, kept.Mother, kept.Far, stay: 9);
        Assert.Null(kept.Child.CarriedBy);
        // o irmão que também sai deixaria a pequena só: aos 9 anos não a leva, e ela fica (o risco vale)
        kept.Mother.MoveTo(kept.Far, 1);
        Leave(kept.World, brother, kept.Far, stay: 3);
        Assert.Null(kept.Child.CarriedBy);
        Assert.Equal(1, kept.World.InventionTally.ChildrenLeftAlone);

        var near = House(SmallChildRules.Default, childAge: 4, weight: 16);
        Leave(near.World, near.Mother, new CellCoord(near.Home.Location.X + 1, near.Home.Location.Y), stay: 0);
        Assert.Null(near.Child.CarriedBy);

        var off = House(null);
        Leave(off.World, off.Mother, off.Far, stay: 9);
        Assert.Null(off.Child.CarriedBy);
        Assert.Null(off.Mother.Arms);
    }

    [Fact]
    public void A_heavier_burden_and_a_smaller_risk_tip_the_choice_to_leaving()
    {
        int Taken(SmallChildRules rules, long stay)
        {
            var (world, _, mother, child, far) = House(rules, childAge: 2);
            Leave(world, mother, far, stay);
            return child.CarriedBy is null ? 0 : 1;
        }
        Assert.Equal(1, Taken(SmallChildRules.Default, 9));
        Assert.Equal(0, Taken(SmallChildRules.Default with { BurdenWeight = 10 }, 9));
        Assert.Equal(0, Taken(SmallChildRules.Default with { RiskPerHourAlone = 0, UnmetNeedRisk = 0 }, 9));
        Assert.Equal(0, Taken(SmallChildRules.Default with { MaxPerCarrier = 0 }, 9));
    }

    [Fact]
    public void In_arms_the_child_drinks_and_eats_what_the_adult_carries()
    {
        var (world, home, mother, child, far) = House(SmallChildRules.Default, childAge: 2);
        Leave(world, mother, far, stay: 9);
        Arrive(world, mother, far);
        mother.SetCurrentAction(ActionType.Work, 1);
        home.Withdraw(new ResourceType(1), 50);
        home.Withdraw(new ResourceType(2), 50);
        int water = world.EconomyRules.WaterResourceId, food = world.EconomyRules.FoodResourceId;
        long now = world.CurrentDate.TotalHours;
        child.SetThirst(25, now);
        child.SetHunger(25, now);

        ChildCare.Held(world, child, mother, now);
        Assert.Equal(25, child.ThirstAt(now)); // nada à mão: nada se cria

        world.Invention!.Carry(mother.Id.Value, water, 1);
        world.Invention.Carry(mother.Id.Value, food, 1);
        Assert.Same(mother, ChildCare.CarrierOf(world, child));
        ChildCare.Held(world, child, mother, now);
        Assert.True(child.ThirstAt(now) > 60 && child.HungerAt(now) > 60);
        Assert.Equal(0, world.Invention.CarriedQuantity(mother.Id.Value, water));
        Assert.Equal(0, world.Invention.CarriedQuantity(mother.Id.Value, food));
    }

    [Fact]
    public void The_packed_lunch_counts_the_child_in_arms()
    {
        int Packed(bool withChild)
        {
            var (world, home, mother, child, far) = House(SmallChildRules.Default, childAge: 3);
            long now = world.CurrentDate.TotalHours;
            child.SetHunger(35, now);
            if (withChild) Leave(world, mother, far, stay: 9);
            PersonalCarry.PackForTrip(world, mother, home, 10, 10, now);
            return world.Invention!.CarriedQuantity(mother.Id.Value, world.EconomyRules.FoodResourceId);
        }
        Assert.Equal(0, Packed(false));
        Assert.Equal(1, Packed(true));
    }

    [Fact]
    public void Alone_the_baby_does_not_serve_itself_until_a_neighbour_hears_and_the_crying_wakes_who_sleeps()
    {
        var (world, home, mother, child, far) = House(SmallChildRules.Default);
        long now = world.CurrentDate.TotalHours;
        child.SetHunger(100, now);
        child.SetThirst(28, now);
        mother.SetCurrentAction(ActionType.Sleep, now);
        Assert.True(ChildCare.SomeoneServes(world, home, child, now));
        Assert.True(ChildCare.CryWakes(world, home, child));

        mother.MoveTo(far, now);
        Assert.False(ChildCare.SomeoneServes(world, home, child, now));
        Assert.False(ChildCare.CryWakes(world, home, child));
        child.SetThirst(9, now);
        Assert.True(ChildCare.SomeoneServes(world, home, child, now)); // o vizinho ouviu

        var off = House(null);
        off.Mother.MoveTo(off.Far, now);
        Assert.True(ChildCare.SomeoneServes(off.World, off.Home, off.Child, now));
        Assert.False(ChildCare.CryWakes(off.World, off.Home, off.Child));
    }

    [Fact]
    public void Being_left_alone_is_a_real_risk_of_accident_that_grows_with_the_hours()
    {
        int Deaths(double factor, long hours)
        {
            int dead = 0;
            for (int i = 0; i < 60; i++)
            {
                var (world, _, mother, child, far) = House(SmallChildRules.Default with { MaxPerCarrier = 0, AloneAccidentFactor = factor });
                world.CurrentDate = world.CurrentDate.AddHours(i);
                var sink = new Sink();
                Leave(world, mother, far, hours, sink);
                if (!child.IsAlive) { dead++; Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.Accident); }
            }
            return dead;
        }
        Assert.Equal(0, Deaths(1, 9));
        int some = Deaths(1000, 90), more = Deaths(1000, 900);
        Assert.True(more > some, $"{some} e {more}");
    }

    [Fact]
    public void The_scenario_of_the_file_reaches_the_world()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        string json = File.ReadAllText(Path.Combine(dir.FullName, "scenarios", "test-civilization.json"));
        json = json[..json.LastIndexOf('}')] + ", \"SmallChild\": {\"UntilAgeYears\": 6}}";
        Assert.Equal(6, ScenarioLoaderV2.LoadWorld(json).Value.World.FamilyRules.SmallChild!.UntilAgeYears);
    }

    [Fact]
    public void The_bond_ends_when_the_carrier_dies_or_they_part()
    {
        var (world, _, mother, child, far) = House(SmallChildRules.Default);
        Leave(world, mother, far, stay: 9);
        Arrive(world, mother, far);
        mother.Die(world.CurrentDate);
        Assert.Null(ChildCare.CarrierOf(world, child));
        Assert.Null(child.CarriedBy);
    }

    [Fact]
    public void A_month_of_the_village_keeps_every_carried_child_with_its_carrier_and_repeats_to_the_bit()
    {
        string Month(SmallChildRules? rules, out long taken)
        {
            var (world, clock) = Create(rules, seed: 3);
            var last = new Dictionary<long, CellCoord>();
            for (int h = 0; h < 30 * 24; h++)
            {
                clock.Run(world, 1);
                foreach (var child in world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) < 5))
                {
                    if (child.CarriedBy is { } id && world.FindNpc(new NpcId(id)) is { IsAlive: true, Arms: { } arms } carrier && arms.Children.Contains(child.Id.Value))
                        Assert.Equal(carrier.CurrentLocation, child.CurrentLocation);
                    else if (rules is not null && last.TryGetValue(child.Id.Value, out var was) && was != child.CurrentLocation)
                        Assert.True(child.Household is not { } hh || world.FindHousehold(hh) is not { IsHomeless: false } home || home.Location == child.CurrentLocation
                            || child.AgeYears(world.CurrentDate) >= 3, $"criança {child.Id.Value} andou só para {child.CurrentLocation}");
                    last[child.Id.Value] = child.CurrentLocation;
                }
            }
            taken = world.InventionTally.ChildrenTaken;
            return WorldSnapshot.CanonicalHash(world);
        }
        string a = Month(SmallChildRules.Default, out long taken), b = Month(SmallChildRules.Default, out _);
        Assert.Equal(a, b);
        Assert.True(taken > 0);
        Assert.NotEqual(a, Month(null, out long none));
        Assert.Equal(0, none);
    }

    [Fact]
    public void The_snapshot_keeps_who_carries_whom_and_off_leaves_no_trace()
    {
        var (world, _, mother, child, far) = House(SmallChildRules.Default);
        Leave(world, mother, far, stay: 9);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(mother.Id.Value, back.FindNpc(child.Id)!.CarriedBy);
        Assert.Equal(mother.Arms!.Grams, back.FindNpc(mother.Id)!.Arms!.Grams);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));

        string off = WorldSnapshot.Serialize(House(null).World);
        Assert.DoesNotContain("\"SmallChild\":", off);
        Assert.DoesNotContain("\"CarriedBy\":", off);
        Assert.DoesNotContain("\"Arms\":", off);
    }

    [Theory]
    [InlineData("""{"SmallChild": {"UntilAgeYears": 0}}""", "SmallChild.UntilAgeYears")]
    [InlineData("""{"SmallChild": {"MinderFromAgeYears": 2}}""", "SmallChild.MinderFromAgeYears")]
    [InlineData("""{"SmallChild": {"AloneAccidentFactor": 0.5}}""", "SmallChild.AloneAccidentFactor")]
    [InlineData("""{"SmallChild": {"Nanny": 1}}""", "Nanny")]
    [InlineData("""{"SmallChild": {"Enabled": 1}}""", "SmallChild.Enabled")]
    [InlineData("""{"SmallChild": 3}""", "SmallChild")]
    public void A_bad_block_is_refused_naming_the_field(string json, string field)
    {
        var result = SmallChildScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules);
        Assert.False(result.IsSuccess);
        Assert.Contains(field, result.Error!);
    }

    [Fact]
    public void The_scenario_changes_or_turns_off_the_rule()
    {
        var rules = ScenarioRunner.DefaultFamilyRules;
        Assert.Same(rules, SmallChildScenarioBlock.Apply("{}", rules).Value);
        Assert.Null(SmallChildScenarioBlock.Apply("""{"SmallChild": {"Enabled": false}}""", rules).Value!.SmallChild);
        Assert.Equal(6, SmallChildScenarioBlock.Apply("""{"SmallChild": {"UntilAgeYears": 6}}""", rules).Value!.SmallChild!.UntilAgeYears);
    }
}
