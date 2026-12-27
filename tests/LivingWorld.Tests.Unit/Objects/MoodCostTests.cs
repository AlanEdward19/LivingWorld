using System.Diagnostics;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Scenarios;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Objects;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MoodCostCollection
{
    public const string Name = "Mood cost";
}

/// <summary>#262: medida de custo do catálogo de humor num mundo grande (1000 NPCs, um mês, tempo de hora cheia): o mesmo mundo com as necessidades e a vida social,
/// com e sem o catálogo de momentos. Os momentos são preguiçosos (expiram na leitura, sem passo por tick) e o sorteio de desejos roda a cada poucas horas: o custo por NPC-tick (hora cheia, linha de base de ~3 µs) sobe pouco; o teto de 1,35 só pega regressão grossa (medido 1,13–1,16).</summary>
[Collection(MoodCostCollection.Name)] // #583: tempo de relógio, então sem outro teste ao lado (na noite as rodadas iam de 103 a 294 µs)
public class MoodCostTests(ITestOutputHelper output)
{
    /// <summary>Uma rodada: o tempo de cada hora fica em <paramref name="best"/> se for o menor até agora (a mesma semente faz o mesmo trabalho em cada hora, então o que sobra é da máquina).
    /// Devolve os bytes por NPC-tick.</summary>
    private static double Round(string[] extends, int population, long[] best, out int alive)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(LivingWorld.Tests.Unit.Cities.SandboxFixtures.RepoRoot(), "scenarios", "periods", "medieval.json")))!.AsObject();
        root["InitialPopulation"] = population;
        root["Seed"] = 262;
        root["CatalogExtends"] = new JsonArray(extends.Select(e => (JsonNode)JsonValue.Create(e)!).ToArray());
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        for (int i = 0; i < 24; i++) clock.Tick(world); // aquece
        alive = world.Npcs.Count(n => n.IsAlive); // a população no começo da medida (sem comida de cenário os NPCs morrem em semanas: poucos dias bastam)
        GC.Collect();
        long bytes = GC.GetTotalAllocatedBytes(true);
        for (int i = 0; i < best.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            clock.Tick(world);
            best[i] = Math.Min(best[i], Stopwatch.GetTimestamp() - start);
        }

        return (GC.GetTotalAllocatedBytes(true) - bytes) / ((double)best.Length * alive);
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void The_mood_catalog_does_not_raise_the_cost_per_npc_tick_in_a_thousand_npc_world()
    {
        const int ticks = 24 * 4;
        long[] without = Enumerable.Repeat(long.MaxValue, ticks).ToArray(), with = Enumerable.Repeat(long.MaxValue, ticks).ToArray();
        double bytesWithout = 0, bytesWith = 0, a = 0, b = 0;
        for (int round = 0; round < 5; round++)
        {
            bytesWithout = Round(["home-life", "social"], 1000, without, out int aliveWithout);
            bytesWith = Round(["home-life", "social", "moods"], 1000, with, out int aliveWith);
            a = Stopwatch.GetElapsedTime(0, without.Sum()).TotalMicroseconds / ((double)ticks * aliveWithout);
            b = Stopwatch.GetElapsedTime(0, with.Sum()).TotalMicroseconds / ((double)ticks * aliveWith);
        }

        string line = FormattableString.Invariant($"microsPerNpcTick sem humor {a:0.000} · com humor {b:0.000} · razão {b / a:0.000}; bytes {bytesWithout:0} · {bytesWith:0} · razão {bytesWith / bytesWithout:0.000}");
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW_MEASURE_OUT") is { Length: > 0 } path) File.AppendAllText(path, line + Environment.NewLine);
        Assert.True(b / a < 1.35, $"o catálogo de humor custou {b / a:0.000}× por NPC-tick ({line})");
        Assert.True(bytesWith / bytesWithout < 1.2, $"o catálogo de humor alocou {bytesWith / bytesWithout:0.000}× por NPC-tick ({line})"); // #583: não oscila; antes do conserto dava 1,31
    }
}
