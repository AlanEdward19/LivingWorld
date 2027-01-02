using System.Diagnostics;
using System.Text.Json.Nodes;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using Xunit.Abstractions;

namespace LivingWorld.Tests.LongRunning;

/// <summary>#1426: as cidades dos mundos de herói não desmancham com os anos: quem sai do emprego é reposto e a bolsa acha o equilíbrio. A noite roda um ano, que já separa as duas regras (sem os postos do dado,
/// o emprego cai mais de um décimo no primeiro ano); os dez anos levam perto de meia hora por mundo e se pedem com <c>LW_PURSE_MONTHS=120</c> (outra semente com <c>LW_PURSE_SEED</c>, o registro em
/// <c>LW_PURSE_OUT</c>).</summary>
[Trait("Category", "Heavy")]
public class HeroCityPurseTests(ITestOutputHelper output)
{
    private const int TwoYears = 24;

    private static int Months => int.TryParse(Environment.GetEnvironmentVariable("LW_PURSE_MONTHS"), out int months) && months > 0 ? months : 12;
    private static ulong Seed => ulong.TryParse(Environment.GetEnvironmentVariable("LW_PURSE_SEED"), out ulong seed) ? seed : 6944;

    [Theory]
    [InlineData("noite-do-berco", 0.9)] // sem o conserto sobram 0,83 da bolsa no fim do primeiro ano; com ele, 0,95
    [InlineData("campina-do-poente", 0.81)] // sem ele, 0,78; com ele, 0,84 a 0,85
    public void The_towns_keep_their_jobs_and_the_purse_settles(string period, double firstYear)
    {
        var (world, first) = Load(period);
        long coins = Coins(world);
        int people = world.AliveNpcIndex.Alive.Count, jobs = world.Careers!.Jobs.Count;
        var purse = new List<long> { Purse(world) };
        var hungry = new Hungry();
        var clock = new WorldClock(first.Systems, first.MaxIterationsPerTick, hungry);
        var watch = Stopwatch.StartNew();
        for (int month = 0; month < Months; month++)
        {
            clock.Run(world, world.Calendar.HoursPerMonth);
            purse.Add(Purse(world));
        }

        int alive = world.AliveNpcIndex.Alive.Count, working = world.Careers.Jobs.Count;
        string line = $"{period} (semente {Seed}, {Months} meses, {watch.Elapsed.TotalMinutes:F0} min): empregos {jobs} → {working}, vivos {people} → {alive}, mortos de fome {hungry.Starved}, "
            + $"bolsas das cidades por ano [{string.Join(", ", purse.Where((_, i) => i % 12 == 0).Select(p => p / 1000))}] mil";
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW_PURSE_OUT") is { Length: > 0 } path) File.AppendAllLines(path, [line]);
        Assert.True(coins == Coins(world), $"{line}: a moeda era {coins} e é {Coins(world)}");
        Assert.True(working >= jobs * (Months <= 12 ? 0.95 : 0.8), line);
        Assert.True(alive >= people * 0.8, line);
        if (Months >= 12) Assert.True(purse[12] >= purse[0] * firstYear, $"{line}: a bolsa seca depressa já no primeiro ano");
        if (Months > 2 * TwoYears) Assert.True(purse[^1] >= purse[^(TwoYears + 1)] * 0.8, $"{line}: nos dois últimos anos a bolsa ainda seca");
    }

    private static (WorldState World, WorldClock First) Load(string period)
    {
        string scenarios = Scenarios();
        var (json, ids) = PeriodPacks.Split(File.ReadAllText(Path.Combine(scenarios, "periods", $"{period}.json"))).Value;
        var packs = ids.Select(id => WorldPack.Parse(File.ReadAllText(Path.Combine(scenarios, "packs", id, "pack.json"))).Value!).ToList();
        var root = JsonNode.Parse(WorldPackMerger.Apply(json, packs).Value!.Json)!;
        root["Seed"] = Seed;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value;
    }

    private static long Purse(WorldState world) => world.Cities.Sum(c => c.Treasury.Amount);

    private static long Coins(WorldState world) => Purse(world) + world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount)
        + (world.Organizations?.All.Sum(o => o.Treasury.Amount) ?? 0); // #1504: o caixa das famílias do crime também é moeda da cidade

    private sealed class Hungry : IWorldEventSink
    {
        public int Starved { get; private set; }
        public void Record(WorldEvent evt) => Starved += evt.Kind == WorldEventKind.Starvation ? 1 : 0;
    }

    private static string Scenarios()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "scenarios");
    }
}
