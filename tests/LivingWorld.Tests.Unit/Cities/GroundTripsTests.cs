using System.Text.Json;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities.Streets;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#158: as viagens do mês em blocos: a mesma conta de um dicionário, sem o tick que copia a tabela inteira quando a vila cresce ou volta de um save.</summary>
public class GroundTripsTests
{
    private const int Side = 400;

    /// <summary>Viagens espalhadas sem sorteio: um gerador congruencial de semente fixa.</summary>
    private static IEnumerable<(CellCoord From, CellCoord To)> Walks(int count, int places, uint seed)
    {
        uint x = seed;
        int Next(int below) => (int)((x = x * 1664525 + 1013904223) >> 8) % below;
        for (int i = 0; i < count; i++)
        {
            int a = Next(places), b = Next(places);
            yield return (new CellCoord(a * 7 % Side, a / Side), new CellCoord(b * 7 % Side, b / Side));
        }
    }

    [Fact]
    public void Every_trip_is_counted_as_in_a_dictionary_month_after_month()
    {
        var ground = new GroundLedger(Side, Side, 0);
        for (uint month = 1; month <= 4; month++) // cada mês maior que o anterior, menos o último
        {
            var expected = new SortedDictionary<long, int>();
            foreach (var (from, to) in Walks(month == 4 ? 300 : (int)month * 6000, 150, month))
            {
                if (from == to) continue;
                ground.RecordTrip(from, to);
                long key = ((long)ground.IndexOf(from) << 32) | (uint)ground.IndexOf(to);
                expected[key] = expected.GetValueOrDefault(key) + 1;
            }

            Assert.Equal(expected.Count, ground.PendingTripPairs);
            Assert.Equal(expected.Select(e => (e.Key, e.Value)), ground.Trips.Select(t => (t.Key, t.Count)));
            Assert.Equal(expected.Select(e => ((int)(e.Key >> 32), (int)e.Key, e.Value)), ground.DrainTrips());
            Assert.Equal(0, ground.PendingTripPairs);
        }
    }

    /// <summary>A vila vai de 100 a mais de 5.000 pessoas no mesmo mês, ou volta de um save no meio dele: nenhuma viagem aloca mais que um bloco de contas e um de listas (o dicionário
    /// pedia 1,9 MB de uma vez no mesmo caminho).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_single_trip_pays_for_the_whole_table(bool fromSave)
    {
        var ground = new GroundLedger(Side, Side, 0);
        var walks = Walks(60_000, 4000, 9).ToList();
        ground.RecordTrip(new CellCoord(1, 1), new CellCoord(2, 2));
        int start = 0;
        if (fromSave)
        {
            for (; start < 9000; start++) ground.RecordTrip(walks[start].From, walks[start].To);
            var kept = ground.Trips.Select(t => (t.Key, t.Count)).ToList();
            ground = JsonSerializer.Deserialize<GroundLedger>(JsonSerializer.Serialize(ground))!;
            Assert.Equal(kept, ground.Trips.Select(t => (t.Key, t.Count)));
        }

        long worst = 0;
        for (int i = start; i < walks.Count; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            ground.RecordTrip(walks[i].From, walks[i].To);
            worst = Math.Max(worst, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.True(ground.PendingTripPairs > 50_000);
        Assert.InRange(worst, 1, 16_000);
    }
}
