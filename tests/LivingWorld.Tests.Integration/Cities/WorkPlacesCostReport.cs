using System.Diagnostics;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#195: quanto custa a escolha do lote (<c>WorkPlaces</c>) numa cidade grande, ao lado do tick da mesma cidade. "Antes" é o lote mais perto
/// do largo. Rode com <c>LW_PLACES_COST_OUT=arquivo bash scripts/test.sh --project integration --filter WorkPlacesCostReport</c>;
/// <c>LW_MEASURE_POP</c> (padrão 1000).</summary>
[Trait("Category", "Report")]
public class WorkPlacesCostReport
{
    [Fact]
    public void WorkPlacesCostReport_writes_the_cost_of_a_choice_and_of_the_tick()
    {
        var path = Environment.GetEnvironmentVariable("LW_PLACES_COST_OUT");
        if (string.IsNullOrEmpty(path)) return;
        int people = int.TryParse(Environment.GetEnvironmentVariable("LW_MEASURE_POP"), out int p) ? p : 1000;
        using var output = new StreamWriter(path);
        void Line(FormattableString text) { output.WriteLine(FormattableString.Invariant(text)); output.Flush(); }
        foreach (ulong seed in new ulong[] { 1, 2, 7 })
        {
            var (world, clock) = ScaleScenarioFixture.CreateWorld(seed, people);
            Assert.True(WorkPlaces.On(world));
            clock.Run(world, 48);
            foreach (var (name, type, crew) in new[] { ("ferraria", 2, 4), ("lavoura", 1, 20) })
            {
                Choose(world, type, crew, rule: true); // compila e monta a planta da cidade, que as duas usam
                Choose(world, type, crew, rule: false);
                List<(double Ms, long Bytes)> before = [], cold = [], warm = [];
                for (int i = 0; i < 9; i++)
                {
                    before.Add(Time(() => Choose(world, type, crew, rule: false)));
                    StreetRoutes.StateOf(world).Pairs.Clear(); // a obra que abre muda o chão: as rotas se refazem
                    cold.Add(Time(() => Choose(world, type, crew, rule: true)));
                    warm.Add(Time(() => Choose(world, type, crew, rule: true)));
                }
                Line($"escolha {name} seed={seed} pop={people} antes={Mid(before)} depois_frio={Mid(cold)} depois_quente={Mid(warm)} lote={Choose(world, type, crew, rule: true)}");
            }
            long hours = world.Calendar.HoursPerYear;
            int shops = world.Workplaces.Count;
            var tick = Time(() => clock.Run(world, hours));
            Line($"tick seed={seed} pop={people} ms={tick.Ms / hours:F3} bytes={tick.Bytes / hours} oficinas_abertas={world.Workplaces.Count - shops} mundo={WorldSnapshot.CanonicalHash(world)[..12]}");
        }
    }

    private static string Mid(List<(double Ms, long Bytes)> runs) =>
        FormattableString.Invariant($"{runs.Select(r => r.Ms).Order().ElementAt(runs.Count / 2):F3}ms/{runs.Select(r => r.Bytes).Order().ElementAt(runs.Count / 2)}B");

    private static (double Ms, long Bytes) Time(Action act)
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        act();
        return (Stopwatch.GetElapsedTime(start).TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - bytes);
    }

    private static CellCoord? Choose(WorldState world, int type, int crew, bool rule)
    {
        var city = world.ActiveCities().OrderBy(c => c.Id.Value).First();
        var id = new BuildingId(world.NextBuildingId);
        var candidate = new Building(id, city.Id, type, world.CurrentDate.TotalHours, shape: BuildingSizes.For(world, id, type, crew));
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
        return (rule ? WorkPlaces.Resolve(candidate, city, world, bounds, type, crew, founder: null)
            : BuildingPlacementResolver.ResolveSized(candidate, city, world, bounds, chooseOrientation: true))?.Lot.Position;
    }
}
