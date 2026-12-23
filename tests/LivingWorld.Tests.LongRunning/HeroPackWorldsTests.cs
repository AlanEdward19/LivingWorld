using System.Diagnostics;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using Xunit.Abstractions;

namespace LivingWorld.Tests.LongRunning;

/// <summary>#694: os quatro mundos de teste vivem sozinhos por cinco anos e saem iguais em dois processos.</summary>
public class HeroPackWorldsTests(ITestOutputHelper output)
{
    public static TheoryData<string> Packs => new("brasa-interior", "doze-vidas", "fio-e-telhado", "filho-do-poente");

    [Theory]
    [MemberData(nameof(Packs))]
    public void The_same_seed_gives_the_same_world_in_two_processes(string id)
    {
        string scenario = Path.Combine(Path.GetTempPath(), $"lw-hero-{id}-{Environment.ProcessId}.json");
        File.WriteAllText(scenario, DefaultPeriodSeeder.PayloadFor("vila-pequena"));
        try
        {
            string[] runs = new string[3];
            Parallel.Invoke(
                () => runs[0] = WorkersProcess.RunDigest($"pack-hash \"{scenario}\" 720 \"{PackPath(id)}\""),
                () => runs[1] = WorkersProcess.RunDigest($"pack-hash \"{scenario}\" 720 \"{PackPath(id)}\""),
                () => runs[2] = WorkersProcess.RunDigest($"pack-hash \"{scenario}\" 720"));
            Assert.Equal(runs[0], runs[1]);
            Assert.NotEqual(runs[0].Split(';')[0], runs[2].Split(';')[0]);
            Assert.True(int.Parse(runs[0].Split(';')[2]) > 0, "ninguém tem poder: o teste não mediu nada");
        }
        finally
        {
            File.Delete(scenario);
        }
    }

    /// <summary>2º aceite: cinco anos sem extinção nem erro. O custo sai no registro (e no arquivo de <c>LW_HERO_PACKS_OUT</c>), ao lado do
    /// mesmo mundo sem pacote.</summary>
    [Theory]
    [MemberData(nameof(Packs))]
    public void Five_years_pass_without_extinction(string id)
    {
        var plain = Live(null);
        var packed = Live(id);
        string line = $"{id} (semente {Seed}, poder com {packed.Bearer}): vivos {packed.Alive} (sem pacote {plain.Alive}), portadores {packed.Carriers}, homicídios {packed.Homicides} (sem pacote {plain.Homicides}), "
            + $"formas assumidas {packed.Forms}, {packed.Ms} ms em 5 anos (sem pacote {plain.Ms} ms)";
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW_HERO_PACKS_OUT") is { Length: > 0 } path) File.AppendAllLines(path, [line]);
        Assert.True(packed.Alive >= plain.Alive / 2, $"{id}: {packed.Alive} vivos contra {plain.Alive} sem o pacote");
        Assert.True(packed.Carriers > 0, $"{id}: o poder se perdeu em cinco anos");
    }

    private const ulong Seed = 694; // a mesma dos passos de gravação (scripts/hero-packs-steps.sh)

    private static (int Alive, int Carriers, int Homicides, int Forms, long Ms, string Bearer) Live(string? id)
    {
        var scenario = System.Text.Json.Nodes.JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!;
        scenario["Seed"] = Seed;
        string json = scenario.ToJsonString();
        if (id is not null)
        {
            var pack = WorldPack.Parse(File.ReadAllText(PackPath(id)));
            Assert.True(pack.IsSuccess, pack.Error);
            var merged = WorldPackMerger.Apply(json, [pack.Value!]);
            Assert.True(merged.IsSuccess, merged.Error);
            json = merged.Value!.Json;
        }
        var loaded = ScenarioLoaderV2.LoadWorld(json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, first) = loaded.Value;
        var counts = new Counts();
        var clock = new WorldClock(first.Systems, first.MaxIterationsPerTick, counts);
        var watch = Stopwatch.StartNew();
        clock.Run(world, 2);
        var bearer = world.PowerOrigins?.Artifacts.Select(a => world.FindNpc(new LivingWorld.Domain.Shared.NpcId(a.BearerId))).FirstOrDefault();
        clock.Run(world, 5L * world.Calendar.MonthsPerYear * world.Calendar.HoursPerMonth - 2);
        return (world.AliveNpcIndex.Alive.Count, world.ExtraordinaryCarriers.Count(c => world.FindNpc(c.CarrierId) is { IsAlive: true }), counts.Homicides, counts.Forms, watch.ElapsedMilliseconds,
            bearer is null ? "ninguém" : $"{bearer.Id.Value} {bearer.Name}");
    }

    private sealed class Counts : IWorldEventSink
    {
        public int Homicides { get; private set; }
        public int Forms { get; private set; }

        public void Record(WorldEvent evt)
        {
            if (evt.Kind == WorldEventKind.Homicide) Homicides++;
            else if (evt.Kind == WorldEventKind.PowerFormChanged && evt.Payload.EndsWith("|assumiu", StringComparison.Ordinal)) Forms++;
        }
    }

    private static string PackPath(string id)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "scenarios", "packs", id, "pack.json");
    }
}
