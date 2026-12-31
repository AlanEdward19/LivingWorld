using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Crafts;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#218: a casa muda com o que se inventa. Nada é feito com técnica que a cidade não tem; a técnica nasce de uma obra; a reforma é
/// obra paga; e o que ela dá (abrigo, ar) é o que os outros sistemas leem.</summary>
public class BuildingCraftTests
{
    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static (WorldState World, WorldClock Clock, Sink Sink) World(ulong seed = 4, Func<BuildingCraftRules, BuildingCraftRules?>? rules = null)
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", seed, streets: r => r with { Crafts = (rules ?? (x => x))(r.Crafts!) });
        var sink = new Sink();
        return (world, new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink), sink);
    }

    private static BuildingPart Part(WorldState world, string look) => world.StreetRules.Crafts!.Parts.Single(p => p.Look == look);

    private static City CityOf(WorldState world) => world.ActiveCities().OrderBy(c => c.Id.Value).First();

    private static void Teach(WorldState world, BuildingPart part, int level)
    {
        var city = CityOf(world);
        var rules = world.StreetRules.Crafts!;
        int axis = Enumerable.Range(0, world.PavingRules.AxisMax + 1).First(a => BuildingCraft.LevelOf(rules, a, world.PavingRules.AxisMax) == level);
        world.AddTechnology(new Technology(world.AliveNpcIndex.Alive[0].Culture, BuildingCraft.CategoryOf(part), new TechnologyVector([0, axis, 0]), 0, city.Id, null, [city.Id]));
    }

    private static Building Home(WorldState world) =>
        world.FindBuilding(world.Households.Where(h => h.Dwelling is not null && !h.IsEmpty).OrderBy(h => h.Id.Value).First().Dwelling!.Value)!;

    [Fact]
    public void First_work_with_a_technique_is_where_the_technology_comes_from()
    {
        var (world, clock, sink) = World(rules: r => r with { MonthlyChance = 1, IdeaPerMasterYear = 1000, ShelterDaysPerYear = 400, AirDaysPerYear = 300 });
        Assert.DoesNotContain(world.Buildings, b => b.Fabric is not null);
        bool Found() => world.Technologies.Any(t => t.Category.StartsWith("building:", StringComparison.Ordinal));
        for (int month = 0; month < 48 && !Found(); month++)
        {
            clock.Run(world, world.Calendar.HoursPerMonth);
            if (!Found()) Assert.DoesNotContain(world.Buildings, b => b.Fabric is not null); // ninguém tem o que ninguém inventou
        }

        var learned = sink.Events.First(e => e.Kind == WorldEventKind.TechnologyDiscovered && sink.Events.Any(c => c.EventId == e.CauseEventId && c.Kind == WorldEventKind.BuildingImproved));
        var improved = sink.Events.Single(e => e.EventId == learned.CauseEventId);
        Assert.EndsWith("|tentativa", improved.Payload, StringComparison.Ordinal);
        var done = sink.Events.Single(e => e.EventId == improved.CauseEventId);
        Assert.Equal(WorldEventKind.BuildWorkDone, done.Kind);
        var f = done.Payload.Split('|');
        Assert.True(long.Parse(f[6]) + long.Parse(f[7]) > 0, "a obra foi feita por gente: " + done.Payload);
        Assert.Equal(WorldEventKind.BuildWorkStarted, sink.Events.Single(e => e.EventId == done.CauseEventId).Kind);
    }

    [Fact]
    public void Rule_off_never_changes_a_building()
    {
        var (world, clock, sink) = World(rules: _ => null);
        clock.Run(world, world.Calendar.HoursPerYear * 2);
        Assert.DoesNotContain(world.Buildings, b => b.Fabric is not null);
        Assert.DoesNotContain(world.Technologies, t => t.Category.StartsWith("building:", StringComparison.Ordinal));
        Assert.DoesNotContain(sink.Events, e => e.Kind == WorldEventKind.BuildingImproved);
    }

    [Fact]
    public void Better_technique_shelters_more_and_wears_with_the_years()
    {
        var (world, _, _) = World();
        var rules = world.StreetRules.Crafts!;
        var house = Home(world);
        var home = world.Households.First(h => h.Dwelling == house.Id);
        Assert.Equal(0, BuildingCraft.Shelter(world, house));
        double dirty = Quarter.HomeSqualor(world, home);

        long now = world.CurrentDate.TotalHours;
        double last = 0;
        for (int level = 1; level <= rules.Levels; level++)
        {
            house.Fabric = new BuildingFabric();
            foreach (var part in rules.Parts) house.Fabric.Set(new FabricPart { Part = part.Key, Level = level, Tech = "0", DoneTick = now });
            double shelter = BuildingCraft.Shelter(world, house);
            Assert.True(shelter > last, $"nível {level}: {shelter} ≤ {last}");
            Assert.True(shelter <= rules.MaxShelterPm / 1000.0);
            last = shelter;
        }
        Assert.True(Quarter.HomeSqualor(world, home) < dirty, "a casa que escoa é mais limpa");

        foreach (var made in house.Fabric!.Parts) made.DoneTick = now - (long)rules.LifeYears * 10 * world.Calendar.HoursPerYear;
        double old = BuildingCraft.Shelter(world, house);
        Assert.True(old < last && old > 0, $"gasta: {old} de {last}");
    }

    [Fact]
    public void Renewal_is_a_work_and_the_house_keeps_its_old_parts_until_it_ends()
    {
        var (world, clock, sink) = World(rules: r => r with { MonthlyChance = 1, ShelterDaysPerYear = 400, AirDaysPerYear = 300 });
        var part = Part(world, "drain");
        Teach(world, part, 2);
        BuildWork? open = null;
        for (int day = 0; day < 120 && open is null; day++)
        {
            clock.Run(world, 24);
            open = world.Ground!.Builds.FirstOrDefault(w => w.Fit is { Part: not null, Trial: null });
        }
        Assert.NotNull(open);
        Assert.Equal((part.Key, 2), (open.Fit!.Part, open.Fit.Level));
        Assert.True(open.HoursLeft > 0);
        Assert.Null(world.FindBuilding(new BuildingId(open.Building))!.Fabric?.Of(part.Key));
        for (int day = 0; day < 720 && !sink.Events.Exists(e => e.Kind == WorldEventKind.BuildingImproved); day++) clock.Run(world, 24);

        var improved = sink.Events.First(e => e.Kind == WorldEventKind.BuildingImproved);
        var f = improved.Payload.Split('|');
        Assert.Equal((part.Key, "2", "reforma"), (f[2], f[3], f[5]));
        Assert.Equal(2, world.FindBuilding(new BuildingId(long.Parse(f[0])))!.Fabric!.LevelOf(part.Key));
        // velhas e novas convivem: nem toda casa refez a parte ao mesmo tempo
        Assert.Contains(world.Buildings, b => b.UnderWork is null && b.Fabric is null);
    }

    /// <summary>#1339: o saber é de quem sabe fazer (#175). Sem ninguém com mão para o nível, a cidade não o faz mais, e as casas prontas ficam.</summary>
    [Fact]
    public void A_city_with_nobody_able_to_do_it_stops_building_that_way()
    {
        var (world, _, _) = World();
        var rules = world.StreetRules.Crafts!;
        var part = Part(world, "roof");
        var city = CityOf(world);
        Teach(world, part, 2);
        var house = Home(world);
        house.Fabric = new BuildingFabric();
        house.Fabric.Set(new FabricPart { Part = part.Key, Level = 2, Tech = "0.0.0", DoneTick = world.CurrentDate.TotalHours });
        double needs = BuildingCraft.SkillFor(world, rules, 2);

        Assert.Equal(2, BuildingCraft.Known(world, rules, city.Id, part, needs).Level);
        Assert.Equal(0, BuildingCraft.Known(world, rules, city.Id, part, needs - 1).Level);
        foreach (var npc in world.AliveNpcIndex.Alive.Where(n => n.City == city.Id && n.Skills.Values.Values.Any(v => v >= needs)).ToList()) npc.Die(world.CurrentDate);
        Assert.True(BuildingCraft.HandOf(world, city.Id) < needs);
        Assert.Empty(BuildingCraftWorks.ForNewHouse(world, city, house.Position!.Value, 6, 1_000_000).Parts);
        Assert.True(BuildingCraft.Shelter(world, house) > 0, "a casa pronta continua feita como foi");
    }

    /// <summary>#165, #151: a mão que está presa ou que depende de outro não faz casa, nem conta para a ideia.</summary>
    [Theory]
    [InlineData("presos")]
    [InlineData("dependentes")]
    public void Hands_that_are_held_or_depend_on_care_build_nothing(string what)
    {
        var (world, _, _) = World();
        var city = CityOf(world);
        double needs = BuildingCraft.SkillFor(world, world.StreetRules.Crafts!, 1);
        Assert.True(BuildingCraft.HandOf(world, city.Id) >= needs);
        long now = world.CurrentDate.TotalHours;
        var able = world.AliveNpcIndex.Alive.Where(n => n.City == city.Id && n.Skills.Values.Values.Any(v => v >= needs)).ToList();
        if (what == "presos")
            foreach (var npc in able) LivingWorld.Simulation.Crime.CourtCustody.Put(world, npc, LivingWorld.Simulation.Crime.CustodyKind.Sentence, 0, city.Location, now + 2400, now);
        else
            world.RestoreHouseholdCare(new LivingWorld.Simulation.Population.Family.CareLedger { Elders = [.. able.OrderBy(n => n.Id.Value).Select(n => new LivingWorld.Simulation.Population.Family.ElderCare { Npc = n.Id.Value, Dependent = true })] });
        Assert.True(BuildingCraft.HandOf(world, city.Id) < needs);
    }

    /// <summary>A técnica nova é do povo de quem a teria: a mão mais hábil da cidade, e não a primeira pessoa da lista.</summary>
    [Fact]
    public void The_new_technique_belongs_to_the_people_of_the_most_able_hand()
    {
        var (world, _, sink) = World(rules: r => r with { MonthlyChance = 0, IdeaPerMasterYear = 1000, ShelterDaysPerYear = 400, AirDaysPerYear = 300 });
        var city = CityOf(world);
        var mine = world.AliveNpcIndex.Alive.Where(n => n.City == city.Id).ToList();
        var master = mine.OrderByDescending(n => n.Skills.Best()).ThenBy(n => n.Id.Value).First();
        var others = new LivingWorld.Domain.Population.CultureId(master.Culture.Id + 1);
        foreach (var npc in mine.Where(n => n != master)) npc.AdoptCulture(others);
        foreach (var npc in mine) npc.CreditWallet(new Money(100_000));
        new BuildingCraftSystem().Tick(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, sink));
        var trial = Assert.Single(world.Ground!.Builds, b => b.Fit?.Trial is not null);
        Assert.StartsWith($"{master.Culture.Id}|", trial.Fit!.Trial, StringComparison.Ordinal);
    }

    [Fact]
    public void Where_the_year_is_mild_a_shelter_part_is_worth_nothing()
    {
        var (world, _, _) = World();
        var rules = world.StreetRules.Crafts!;
        var wall = Part(world, "wall") with { AirPm = 0, Floors = 0 };
        Assert.Equal(0, BuildingCraft.YearlyValue(world, rules, wall, 0, 1, 5, 1, harshness: 0, squalor: 0));
        Assert.True(BuildingCraft.YearlyValue(world, rules, wall, 0, 1, 5, 1, harshness: 0.5, squalor: 0) > 0);
        Assert.Equal(0, BuildingCraft.YearlyValue(world, rules, wall, 2, 1, 5, 1, harshness: 0.5, squalor: 0)); // pior do que tem: nada
    }

    [Fact]
    public void Fabric_travels_in_the_snapshot_and_in_the_hash_and_the_client_reads_the_look()
    {
        var (world, _, _) = World();
        string before = WorldSnapshot.CanonicalHash(world);
        var house = Home(world);
        var part = Part(world, "roof");
        house.Fabric = new BuildingFabric();
        house.Fabric.Set(new FabricPart { Part = part.Key, Level = 2, Tech = "1.2.3.4", DoneTick = 5 });
        world.TouchBuildings();
        string after = WorldSnapshot.CanonicalHash(world);
        Assert.NotEqual(before, after);
        Assert.Equal(after, WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world))));

        var state = ObservableProjector.BuildingStates(new ObservableContext(world), world.Buildings.ToList()).Single(b => b.BuildingId == house.Id.Value);
        var seen = Assert.Single(state.Fabric!);
        Assert.Equal(("roof", 2, "1.2.3.4"), (seen.Look, seen.Level, seen.Tech));
    }

    /// <summary>Épica #687: o mundo gravado antes da regra reabre com o mesmo hash, e nele a regra fica desligada.</summary>
    [Fact]
    public void A_world_saved_before_the_crafts_reopens_with_the_same_hash_and_the_rule_off()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 1);
        var (removed, same, reopened) = SavedBefore.Reopen(world, "Crafts");
        Assert.Equal(1, removed);
        Assert.True(same);
        Assert.Null(reopened.StreetRules.Crafts);
        Assert.NotNull(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).StreetRules.Crafts);
    }
}
