using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Organizations;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Organizations;

/// <summary>Mundos pequenos para os testes de organização (#116).</summary>
internal static class OrganizationWorlds
{
    public const int Smith = 2;
    public const string Guild = "guilda";

    public sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent e) => Events.Add(e);
        public IEnumerable<WorldEvent> Of(WorldEventKind kind) => Events.Where(e => e.Kind == kind);
    }

    public static readonly Personality Mid = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    public static OrganizationRules Rules(Func<OrganizationType, OrganizationType>? change = null) =>
        new() { Types = [.. MedievalOrganizations.Types.Select(change ?? (t => t))] };

    public static (WorldState World, City City) Empty(ulong seed = 1, OrganizationRules? rules = null)
    {
        var calendar = ScenarioRunner.DefaultCalendar;
        var world = new WorldState(calendar, seed, ScenarioRunner.DefaultMap(seed), ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, economyRules: ScenarioRunner.DefaultEconomyRules, economyCatalog: ScenarioRunner.DefaultEconomyCatalog,
            familyRules: ScenarioRunner.DefaultFamilyRules);
        world.CurrentDate = WorldDate.Epoch(calendar).AddYears(90);
        world.UseOrganizations(rules ?? Rules());
        return (world, AddCity(world, 5, 5));
    }

    public static City AddCity(WorldState world, int x, int y)
    {
        var city = new City(world.NextCityId(), new CellCoord(x, y), 0, null, AggregatePopulationPool.Empty);
        world.AddCity(city);
        return city;
    }

    public static Npc AddPerson(WorldState world, City city, double age = 35, int profession = Smith, long wallet = 0)
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), "p", Sex.Male,
            world.CurrentDate.AddHours(-(long)(age * world.Calendar.HoursPerYear)), new CultureId(1), city.Location, null, null,
            null, 100, Mid, new ProfessionType(profession), city.Location, wallet: new Money(wallet), city: city.Id);
        world.AddNpc(npc);
        return npc;
    }

    public static void AddHome(WorldState world, City city, Npc alone)
    {
        var home = new Household(world.NextHouseholdIdAndAdvance(), city.Location, alone.Id, [alone.Id], city: city.Id);
        world.AddHousehold(home);
        alone.JoinHousehold(home.Id);
    }

    public static void Trusts(WorldState world, Npc from, Npc to, double trust, double? affection = null)
    {
        long now = world.CurrentDate.TotalHours;
        world.GetOrCreateRelationship(new RelationshipKey(from.Id, to.Id), now).CopyAxesFrom(Relationship.FromAxes(trust, affection ?? trust, 50, 0, now));
    }

    public static void AllTrust(WorldState world, IReadOnlyList<Npc> people, double trust = 80)
    {
        foreach (var a in people) foreach (var b in people) if (a.Id != b.Id) Trusts(world, a, b, trust);
    }

    public static TickContext Ctx(WorldState world, IWorldEventSink? sink = null) => new(world, world.Rng, world.Scheduler, sink);

    public static void Month(WorldState world, IWorldEventSink? sink = null)
    {
        new OrganizationSystem().Tick(world, Ctx(world, sink));
        world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerMonth);
    }

    public static (WorldState World, City City, List<Npc> People, Organization Guild) WithGuild(int members = 5, OrganizationRules? rules = null, long wallet = 0)
    {
        var (world, city) = Empty(rules: rules);
        var people = Enumerable.Range(0, members).Select(i => AddPerson(world, city, 30 + i, wallet: wallet)).ToList();
        var guild = OrganizationMechanic.Found(world, Ctx(world), Guild, city.Id, people);
        Assert.True(guild.IsSuccess, guild.Error);
        return (world, city, people, guild.Value!);
    }

    public static long Coin(WorldState world) =>
        world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.Cities.Sum(c => c.Treasury.Amount)
        + (world.Organizations?.All.Sum(o => o.Treasury.Amount) ?? 0);
}
