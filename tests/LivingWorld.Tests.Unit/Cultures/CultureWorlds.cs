using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cultures;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cultures;

/// <summary>Mundos pequenos para os testes de cultura (#115): cidades e pessoas postas à mão, só com o que o teste mede.</summary>
internal static class CultureWorlds
{
    public sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent e) => Events.Add(e);
        public int Count(WorldEventKind kind) => Events.Count(e => e.Kind == kind);
    }

    public static readonly Personality Mid = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    public static CultureRules With(this CultureRules rules, params (int Culture, string Axis, double Value)[] values) => rules with
    {
        Cultures = [.. values.GroupBy(v => v.Culture).OrderBy(g => g.Key)
            .Select(g => new CultureProfile(g.Key, g.ToDictionary(v => v.Axis, v => v.Value)))],
    };

    public static WorldState Empty(ulong seed, CultureRules? rules, CityRules? cityRules = null)
    {
        var calendar = ScenarioRunner.DefaultCalendar;
        var world = new WorldState(calendar, seed, ScenarioRunner.DefaultMap(seed), ScenarioRunner.DefaultPopulationCatalog with { CultureIds = [1, 2] },
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, cityRules: cityRules, familyRules: ScenarioRunner.DefaultFamilyRules);
        world.CurrentDate = WorldDate.Epoch(calendar).AddYears(90);
        world.UseCultures(rules);
        return world;
    }

    public static City AddCity(WorldState world, int x, int y, CityId? from = null)
    {
        var city = new City(world.NextCityId(), new CellCoord(x, y), 0, from, AggregatePopulationPool.Empty);
        world.AddCity(city);
        return city;
    }

    public static Npc AddPerson(WorldState world, City city, double ageYears, int culture = 1, Personality? personality = null,
        NpcId? mother = null, NpcId? father = null)
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), "p", Sex.Female,
            world.CurrentDate.AddHours(-(long)(ageYears * world.Calendar.HoursPerYear)), new CultureId(culture), city.Location, mother, father,
            null, 100, personality ?? Mid, ProfessionType.None, city.Location, city: city.Id);
        world.AddNpc(npc);
        return npc;
    }

    public static Household AddHome(WorldState world, City city, params Npc[] members)
    {
        var home = new Household(world.NextHouseholdIdAndAdvance(), city.Location, members[0].Id, [.. members.Select(m => m.Id)], city: city.Id);
        world.AddHousehold(home);
        foreach (var m in members) m.JoinHousehold(home.Id);
        return home;
    }

    public static Personality RandomPersonality(Random random)
    {
        int Trait() => 20 + random.Next(61);
        return Personality.Create(Trait(), Trait(), Trait(), Trait(), Trait(), Trait(), Trait(), Trait(), Trait(), Trait()).Value!;
    }

    public static void Years(WorldState world, int years, IWorldEventSink? sink = null, Action<int, TickContext>? eachYear = null)
    {
        var system = new CultureSystem();
        for (int year = 0; year < years; year++)
        {
            var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
            eachYear?.Invoke(year, ctx);
            system.Tick(world, ctx);
            world.CurrentDate = world.CurrentDate.AddYears(1);
        }
    }

    public static double Distance(Npc a, IEnumerable<Npc> others) =>
        others.Average(o => CultureModel.Distance(a.CultureValues!, o.CultureValues!));
}
