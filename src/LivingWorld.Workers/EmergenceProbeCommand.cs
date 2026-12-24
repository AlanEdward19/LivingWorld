using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Workers;

/// <summary>Mundo de prova da invenção (<c>emergence-hash</c>, #291, #175): a vila de código no mapa de região
/// (<see cref="ScenarioRunner.RegionalCostWeights"/>, AD-197o2), onde a água no caminho custa minutos a pé, com o gatilho e o limiar de
/// tentar baixos para caber em poucos anos. O teste de dois processos usa este mundo.</summary>
public static class EmergenceProbeCommand
{
    public static readonly InventionRules Eager = InventionRules.Default with { BaseAttemptChancePm = 1000, FrustrationThresholdMinutes = 30 };

    public static (WorldState World, WorldClock Clock) Create(ulong seed, CostWeights? costWeights = null) =>
        ScenarioRunner.Create(seed, costWeights: costWeights ?? ScenarioRunner.RegionalCostWeights, inventionRules: Eager);

    /// <summary>Hash canônico, quantos designs e os ids deles, separados por <c>;</c>.</summary>
    public static string Run(ulong seed, long ticks)
    {
        var (world, clock) = Create(seed);
        clock.Run(world, ticks);
        var designs = world.Invention!.Designs;
        return $"{WorldSnapshot.CanonicalHash(world)};{designs.Count};{string.Join(',', designs.Select(d => d.Id))}";
    }
}
