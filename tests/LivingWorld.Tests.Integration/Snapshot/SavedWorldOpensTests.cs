using System.Text.Json.Nodes;
using LivingWorld.Api.Packs;
using LivingWorld.Api.Periods;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Integration.Snapshot;

/// <summary>O mundo salvo e reaberto é o mesmo que foi gravado, pela conferência do hash que o jogo faz ao abrir (<c>RestoredWorld.Of</c>).
/// Um mundo do menu que andava um dia era recusado como «feito numa versão antiga do jogo».</summary>
public class SavedWorldOpensTests
{
    [Fact]
    public void A_world_saved_after_a_day_opens_with_the_same_hash() => Check("serra-clara", 24); // às 10 h do dia 0 alguém vai à loja de roupas

    /// <summary>Todos os mundos que o jogo cria, os do menu e os escondidos.</summary>
    public static TheoryData<string> Worlds => [.. DefaultPeriodSeeder.PresetIds.Concat(DefaultPeriodSeeder.DataPeriodIds)];

    [Theory]
    [Trait("Category", "Scenario")]
    [MemberData(nameof(Worlds))]
    public void Every_world_saved_after_a_day_and_after_some_days_opens_with_the_same_hash(string period) => Check(period, 24, 48, 72, 120);

    private static void Check(string period, params int[] hours)
    {
        var (world, clock) = Load(period);
        int done = 0;
        foreach (int hour in hours.Prepend(0))
        {
            clock.Run(world, hour - done);
            done = hour;
            byte[] saved = PositionalSnapshot.EncodeFull(world, out _);
            var opened = PositionalSnapshot.DecodeFull(saved);
            if (WorldSnapshot.CanonicalHash(opened) == WorldSnapshot.CanonicalHash(world)) continue;
            var before = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
            var after = JsonNode.Parse(WorldSnapshot.Serialize(opened))!.AsObject();
            Assert.Fail($"{period}, hora {hour}: " + string.Join('\n', before.Select(p => p.Key).Union(after.Select(p => p.Key))
                .Select(k => (Key: k, A: before[k]?.ToJsonString() ?? "", B: after[k]?.ToJsonString() ?? "")).Where(p => p.A != p.B).Select(p => p.Key + Gap(p.A, p.B))));
        }
    }

    private static (WorldState World, WorldClock Clock) Load(string period)
    {
        var opened = new PackLibrary(null).Open(DefaultPeriodSeeder.DataPayloadFor(period) ?? DefaultPeriodSeeder.PayloadFor(period));
        Assert.True(opened.IsSuccess, opened.Error);
        var loaded = ScenarioLoaderV2.LoadWorld(opened.Value!);
        return loaded.IsSuccess ? loaded.Value : throw new InvalidOperationException($"{period}: {loaded.Error}");
    }

    private static string Gap(string a, string b)
    {
        int i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        string Cut(string s) => s.Substring(Math.Max(0, Math.Min(i, s.Length) - 150), Math.Min(300, s.Length - Math.Max(0, Math.Min(i, s.Length) - 150)));
        return $"\n antes  …{Cut(a)}\n depois …{Cut(b)}\n";
    }
}
