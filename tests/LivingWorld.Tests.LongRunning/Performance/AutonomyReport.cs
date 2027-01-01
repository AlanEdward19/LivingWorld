using System.Text.Json;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#1554. O teste só define o cenário e avança o relógio. Não inclui uma receita, uma aula ou uma frustração.</summary>
public class AutonomyReport
{
    [Fact]
    [Trait("Category", "Report")]
    public void Observe()
    {
        if (Environment.GetEnvironmentVariable("LW_AUTONOMY_OUT") is not { Length: > 0 } output) return;
        int years = int.Parse(Environment.GetEnvironmentVariable("LW_AUTONOMY_YEARS")!);
        int count = int.Parse(Environment.GetEnvironmentVariable("LW_AUTONOMY_COUNT")!);
        var runs = ParallelSeeds.Map(1, (ulong)count, seed => new[]
        {
            Run(seed, years, regional: false),
            Run(seed, years, regional: true)
        });
        File.WriteAllText(output, JsonSerializer.Serialize(runs.SelectMany(pair => pair), new JsonSerializerOptions { WriteIndented = true }));
    }

    private static object Run(ulong seed, int years, bool regional)
    {
        var (world, clock) = ScenarioRunner.Create(seed, costWeights: regional ? ScenarioRunner.RegionalCostWeights : null);
        world.UseTrades(null, new());
        world.UseEmergentNames(new(), new());
        world.UseLineages(new());
        world.UseBrain(BrainRules.Default with { AdaptiveExpectations = true, LearnFromCaregivers = true });
        Assert.Empty(world.Invention!.Designs);
        Assert.Null(world.Trades);
        int cities = world.Cities.Count;
        clock.Run(world, years * world.Calendar.HoursPerYear);

        var tally = world.InventionTally;
        var alive = world.AliveNpcIndex.Alive;
        var designs = world.Invention.Designs.Where(d => d.Origin == DesignOrigin.Invented).OrderBy(d => d.Id).ToArray();
        var trades = (world.TradeBook?.Trades ?? []).OrderBy(t => t.FoundedTick).ThenBy(t => t.ProfessionId).Select(t => new
        {
            t.Key,
            t.SkillId,
            t.FoundedTick,
            t.Forgotten,
            practitioners = alive.Count(n => n.Profession.Id == t.ProfessionId),
            skilled = alive.Count(n => n.Skills.Get(new(t.SkillId)) > 0)
        }).ToArray();

        return new
        {
            seed,
            years,
            regional,
            survivors = alive.Count,
            cityDelta = world.Cities.Count - cities,
            foundingFacts = world.Facts.Count(f => f.Kind == WorldEventKind.SettlementFounded),
            lineages = world.LineageBook?.Lineages.Count ?? 0,
            names = world.Denominations?.Items.Count ?? 0,
            sampleNames = world.Denominations?.Items.Take(3),
            trades,
            tally.Inventions,
            tally.CraftWaterTrips,
            tally.CarryInventions,
            tally.HaulAttempts,
            tally.HaulInventions,
            tally.HaulTrips,
            designsRetained = designs.Length,
            examples = designs.Take(3).Select(d => new { d.Id, d.InventorId, d.Tick, d.ParentId, d.SecondParentId, parts = d.Parts.Count }),
            hash = WorldSnapshot.CanonicalHash(world)
        };
    }
}
