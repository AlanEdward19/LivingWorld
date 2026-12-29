using System.Text.Json.Nodes;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using Xunit.Abstractions;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>#1383: o que a regra do corpo (<c>Players.Impact</c> e <c>Players.Fast</c>, agora em todo mundo novo) muda na vida de cem pessoas sem poder nenhum: as
/// mesmas sementes com e sem ela.</summary>
[Trait("Category", "Scenario")]
public class CommonPeopleImpactTests(ITestOutputHelper output)
{
    private const int Years = 4;

    private sealed class Tally : IWorldEventSink
    {
        public int Assaults, Homicides, Deaths, Falls, Throws, ByWind, ByRubble, Hurt, GaleHurt, FallDeaths;

        public void Record(WorldEvent e)
        {
            if (e.Kind == WorldEventKind.Assault) Assaults++;
            else if (e.Kind == WorldEventKind.GaleInjury) GaleHurt++;
            else if (e.Kind == WorldEventKind.BodyThrown)
            {
                var part = e.Payload.Split('|');
                if (part[2] == "lancado") Throws++;
                else Falls++;
                if (part[3] == "vento") ByWind++;
                if (part[3] == "desabamento") ByRubble++;
                if (part[5] != "0") Hurt++;
            }
            else if (e.SourceSystem == "NpcDeath")
            {
                Deaths++;
                if (e.Kind == WorldEventKind.Homicide) Homicides++;
                if (e.Payload.Contains("queda", StringComparison.Ordinal)) FallDeaths++;
            }
        }

        public override string ToString() => $"brigas {Assaults}, homicídios {Homicides}, mortes {Deaths} (de queda {FallDeaths}), feridos do vento {GaleHurt}; quedas {Falls}, "
            + $"lançados {Throws}, do vento {ByWind}, de desabamento {ByRubble}, com ferimento no choque {Hurt}";
    }

    private static (Tally Tally, int Alive) Live(string period, ulong seed, bool on)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "periods", period + ".json")))!.AsObject();
        root["Seed"] = seed;
        if (!on) (root["Players"] ??= new JsonObject())["Impact"] = null;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        var tally = new Tally();
        new WorldClock(clock.Systems, clock.MaxIterationsPerTick, tally).Run(world, (long)world.Calendar.HoursPerYear * Years);
        return (tally, world.Npcs.Count(n => n.IsAlive));
    }

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("LivingWorld.sln não encontrado");
    }

    [Theory]
    [InlineData("medieval")]
    [InlineData("bairro")] // tem tempo: também há vendaval
    public void Common_people_fall_sometimes_and_nobody_flies(string period)
    {
        var runs = Enumerable.Range(1, 6).AsParallel().AsOrdered().WithDegreeOfParallelism(3)
            .Select(seed => (Seed: seed, Off: Live(period, (ulong)seed, false), On: Live(period, (ulong)seed, true))).ToList();
        foreach (var (seed, off, on) in runs)
        {
            output.WriteLine($"{period} semente {seed} sem: vivos {off.Alive}; {off.Tally}");
            output.WriteLine($"{period} semente {seed} com: vivos {on.Alive}; {on.Tally}");
        }

        int Sum(Func<Tally, int> of) => runs.Sum(r => of(r.On.Tally));
        Assert.Equal(0, runs.Sum(r => r.Off.Tally.Falls + r.Off.Tally.Throws));
        Assert.Equal(0, Sum(t => t.Throws)); // sem poder, ninguém voa
        Assert.True(Sum(t => t.Falls - t.ByWind - t.ByRubble) <= Sum(t => t.Assaults) / 2, "a maior parte dos golpes não derruba");
    }
}
