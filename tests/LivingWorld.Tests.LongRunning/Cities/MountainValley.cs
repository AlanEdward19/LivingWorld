using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Cities;

/// <summary>#308: o "Vale da serra" do menu com o relevo e o mesmo cenário sem ele (sem o bloco <c>Relief</c> e sem a mina por camadas),
/// para comparar fome, população e custo na mesma semente.</summary>
internal static class MountainValley
{
    internal sealed record Outcome(int Start, int End, double PersonYears, int Deaths, int Starved, int Dehydrated, double MeanHunger, double HungryShare)
    {
        internal double StarvedPerThousand => Starved * 1000.0 / Math.Max(1, PersonYears);
        internal double DeathsPerThousand => Deaths * 1000.0 / Math.Max(1, PersonYears);
    }

    internal static (WorldState World, WorldClock Clock) Load(ulong seed, bool relief)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vale-da-serra"))!.AsObject();
        root["Seed"] = seed;
        if (!relief)
        {
            root.Remove("Relief");
            foreach (var (_, recipe) in root["Recipes"]!.AsObject()) recipe!.AsObject().Remove("Mine");
        }
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        return loaded.IsSuccess ? loaded.Value : throw new InvalidOperationException(loaded.Error);
    }

    /// <summary>Roda <paramref name="years"/> anos e conta as mortes; a fome média e a parte de gente com fome (abaixo de 30) são de uma
    /// amostra por dia.</summary>
    internal static Outcome Live(ulong seed, bool relief, int years)
    {
        var (world, baseClock) = Load(seed, relief);
        var deaths = new DeathCount();
        var clock = new WorldClock(baseClock.Systems, baseClock.MaxIterationsPerTick, deaths);
        int start = world.AliveNpcIndex.Alive.Count, hungry = 0;
        long samples = 0;
        double hunger = 0;
        long days = (long)years * world.Calendar.HoursPerYear / world.Calendar.HoursPerDay;
        for (long day = 0; day < days; day++)
        {
            clock.Run(world, world.Calendar.HoursPerDay);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                double level = npc.HungerAt(world.CurrentDate.TotalHours);
                hunger += level;
                if (level < 30) hungry++;
                samples++;
            }
        }
        return new Outcome(start, world.AliveNpcIndex.Alive.Count, samples * (double)world.Calendar.HoursPerDay / world.Calendar.HoursPerYear,
            deaths.All, deaths.Starved, deaths.Dehydrated, hunger / Math.Max(1, samples), (double)hungry / Math.Max(1, samples));
    }

    private sealed class DeathCount : IWorldEventSink
    {
        public int All, Starved, Dehydrated;

        public void Record(WorldEvent evt)
        {
            if (evt.SourceSystem != YearEventTally.DeathSource) return;
            All++;
            if (evt.Kind == WorldEventKind.Starvation) Starved++;
            else if (evt.Kind == WorldEventKind.Dehydration) Dehydrated++;
        }
    }
}
