using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Workers;

/// <summary>Mundo de prova do ar (`air-hash`, #178): a vila de código no mapa de região, com quem se frustra cedo e tenta sempre, para que as
/// ideias de ir pelo ar nasçam em meses. O teste de dois processos exige o mesmo hash e as mesmas peças.</summary>
public static class AirProbeCommand
{
    /// <summary>Hash canônico, quantos designs voam, ids deles e quantas ideias, provas e falhas, separados por <c>;</c>.</summary>
    public static string Run(ulong seed, long ticks)
    {
        var rules = InventionRules.Default with { BaseAttemptChancePm = 1000, FrustrationThresholdMinutes = 30, Air = new AirRules() };
        var (world, clock) = ScenarioRunner.Create(seed, inventionRules: rules, costWeights: ScenarioRunner.RegionalCostWeights);
        clock.Run(world, ticks);
        var air = world.Invention!.AirDesigns ?? [];
        var t = world.InventionTally;
        return $"{WorldSnapshot.CanonicalHash(world)};{air.Count};{string.Join(',', air)};{t.AirIdeas},{t.AirAttempts},{t.AirPrototypeFailures}";
    }
}
