using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Wells;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Cities;

/// <summary>#194: dez anos em vinte plantas do menu, com gente que sabe cavar desde o começo: todo mês, nenhum poço está em rua, largo, porta,
/// prédio, água ou quintal alheio, e portanto nenhum prédio novo subiu sobre um.</summary>
public class WellPlaceTests
{
    /// <summary>Confere o lugar na hora em que a obra abre, contra o traçado de todas as cidades de então.</summary>
    private sealed class Starts(WorldState world, Action<string> wrong) : IWorldEventSink
    {
        public void Record(WorldEvent evt)
        {
            if (evt.Kind != WorldEventKind.BuildWorkStarted) return;
            foreach (var work in world.Ground!.Builds)
                if (work.IsWater && work.Repairs is null && work.StartTick == world.CurrentDate.TotalHours
                    && WellSpots.Wrong(world, new CellCoord(work.X, work.Y), work.Building) is { } why) wrong($"({work.X}, {work.Y}) {why}");
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void In_ten_years_no_well_is_where_people_pass_live_or_plant_and_nothing_is_built_on_one()
    {
        var plants = Enumerable.Range(1, 14).Select(s => ("vila-pequena", (ulong)s)).Concat(Enumerable.Range(1, 6).Select(s => ("cidade-media", (ulong)s))).ToArray();
        var rows = new string[plants.Length];
        var wrong = new List<string>();
        int wells = 0, built = 0;
        Parallel.For(0, plants.Length, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
        {
            var (world, menu) = MenuWorlds.Load(plants[i].Item1, plants[i].Item2);
            var sink = new Starts(world, why => { lock (wrong) wrong.Add($"{plants[i]} ao abrir a obra: {why}"); });
            var clock = new WorldClock(menu.Systems, menu.MaxIterationsPerTick, sink);
            foreach (var city in world.ActiveCities().ToList())
            {
                city.CreditTreasury(new Money(5000));
                world.AddTechnology(new Technology(world.Npcs.First().Culture, WellTechnique.Category, new TechnologyVector([3, 3, 3]), 0, city.Id, null, [city.Id]));
            }
            int houses = world.Buildings.Count;
            var (seen, bad) = (new HashSet<long>(), new HashSet<long>());
            for (int month = 0; month < 120; month++)
            {
                clock.Run(world, world.Calendar.HoursPerMonth);
                foreach (var well in world.Ground!.Wells?.Where(w => !bad.Contains(w.Id)) ?? [])
                {
                    seen.Add(well.Id);
                    if (WellSpots.Wrong(world, well.Cell, well.Building, well.City) is not { } why) continue;
                    bad.Add(well.Id); // uma linha por poço
                    lock (wrong) wrong.Add($"{plants[i]} mês {month} poço {well.Id} (dono {well.Building}, cidade {well.City.ToString()[^4..]}) em {well.Cell}: {why}");
                }
            }
            rows[i] = $"{plants[i]}: poços={seen.Count} prédios-novos={world.Buildings.Count - houses} vivos={world.AliveNpcIndex.Alive.Count}";
            Interlocked.Add(ref wells, seen.Count);
            Interlocked.Add(ref built, world.Buildings.Count - houses);
        });
        string table = string.Join("\n", rows);
        Assert.True(wrong.Count == 0, $"{wrong.Count} erros\n{string.Join("\n", wrong.Take(40))}\n{table}");
        Assert.True(wells >= 20 && built >= 20, table); // sem poço ou sem obra nova o teste não mede nada
    }
}
