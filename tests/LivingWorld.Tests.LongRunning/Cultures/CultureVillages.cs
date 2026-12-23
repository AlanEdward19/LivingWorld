using System.Text.Json;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.LongRunning.Cultures;

/// <summary>#785: três vilas padrão (gente, oficinas, doença, crime, crédito e todos os sistemas) no mesmo mapa de região, a três horas
/// de caminhada uma da outra, todas da mesma cultura no começo. É o mundo inteiro em que se mede se um povo se divide; o
/// <c>test-civilization.json</c> não serve porque se extingue (#141).</summary>
internal static class CultureVillages
{
    private static readonly CellCoord[] Sites = [new(5, 5), new(65, 5), new(5, 65)];
    private const int Side = 100;

    /// <summary>Migração e fundação como em <c>scenarios/default.json</c>.</summary>
    private static readonly CityRules Moving = CityRules.Create(true, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 1, 1).Value!;

    public sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Emerged { get; } = [];
        public void Record(WorldEvent e) { if (e.Kind == WorldEventKind.CultureEmerged) Emerged.Add(e); }
    }

    public static (WorldState World, WorldClock Clock, Sink Sink) Create(ulong seed, int perVillage, CultureRules rules)
    {
        var catalog = new GeographyCatalog(new HashSet<int> { 1, 2, 3 }, new HashSet<int> { 1 }, new HashSet<int>());
        var map = MapGenerator.Generate(seed, Side, Side, WorldScale.RegionCells, catalog, ScenarioRunner.RegionalCostWeights, [],
            dryAnchors: Sites).Value!;
        var world = new WorldState(ScenarioRunner.DefaultCalendar, seed, map, ScenarioRunner.DefaultPopulationCatalog with { CultureIds = new HashSet<int> { 1 } },
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, economyRules: ScenarioRunner.DefaultEconomyRules, economyCatalog: ScenarioRunner.DefaultEconomyCatalog,
            familyRules: ScenarioRunner.DefaultFamilyRules, perfRules: ScenarioRunner.DefaultPerfRules, historyRules: HistoryRules.Disabled,
            processRecipes: ScenarioRunner.DefaultProcessRecipes,
            biomeSeasonTemperatureRules: ScenarioRunner.DefaultBiomeSeasonTemperatureRules,
            diseaseRules: LivingWorld.Domain.Health.DiseasePresets.PreIndustrial, climateRules: LivingWorld.Domain.Climate.ClimateRules.Default,
            theftRules: LivingWorld.Domain.Crime.TheftRules.Default, ontogenyRules: LivingWorld.Domain.Ontogeny.OntogenyDefaults.Human,
            agricultureRules: AgricultureRules.Default, naturalWaterRules: NaturalWaterRules.Default,
            cityRules: Moving with { Layout = CityLayoutRules.Default with { Streets = StreetRules.Off } });
        world.UseInvention(ScenarioRunner.DefaultInventionRules);
        world.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        world.UsePresence(ScenarioRunner.DefaultPresenceRules);
        world.UseBrain(LivingWorld.Domain.Cognition.BrainRules.Default);
        world.UseCultures(rules);
        var cities = Sites.Select(site => new City(world.NextCityId(), site, 0, null, AggregatePopulationPool.Empty)).ToList();
        foreach (var city in cities) world.AddCity(city);
        foreach (var city in cities) ScenarioRunner.SeedDefaultWorkplaces(world, city);
        foreach (var city in cities) PopulationSeeder.SeedInitial(world, perVillage, ScenarioRunner.DefaultCulture, city.Location, city.Id);
        ScenarioRunner.SeedInitialEconomyBuffer(world);
        WorkplaceOwnership.AssignFoundingMasters(world, ScenarioRunner.DefaultCraftLocationTypeIds);
        world.OweOpeningPass();
        var sink = new Sink();
        return (world, new WorldClock(ScenarioRunner.DefaultSystems(), 1000, sink), sink);
    }
}
