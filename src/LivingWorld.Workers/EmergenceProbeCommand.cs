using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Workers;

/// <summary>Mundo de prova da emergência (`emergence-hash`, #291): a vila de código com a mobilidade ligada, pressão a partir de
/// 2 horas de caminhada e 5.000 de ferro na primeira cidade. A pergunta é de horas a pé, então o mapa é o de região
/// (<see cref="ScenarioRunner.RegionalCostWeights"/>, AD-197o2): na vila de 1,5 m por célula a viagem mais longa leva um minuto e
/// nenhuma tecnologia de mobilidade tem por que nascer. O teste de dois processos e a medida de taxa usam este mesmo mundo.</summary>
public static class EmergenceProbeCommand
{
    public static (WorldState World, WorldClock Clock) Create(ulong seed, CostWeights? costWeights = null)
    {
        var (world, clock) = ScenarioRunner.Create(
            seed, costWeights: costWeights ?? ScenarioRunner.RegionalCostWeights,
            emergenceRules: EmergenceRules.Mobility with { PressureTravelTicks = 2 });
        world.ActiveCities().First().DepositStock(new ResourceType(4), 5000);
        return (world, clock);
    }

    /// <summary>Hash canônico, quantas tecnologias e os vetores delas, separados por <c>;</c>.</summary>
    public static string Run(ulong seed, long ticks)
    {
        var (world, clock) = Create(seed);
        clock.Run(world, ticks);
        return $"{WorldSnapshot.CanonicalHash(world)};{world.Technologies.Count};{string.Join(',', world.Technologies.Select(t => t.Vector.Key))}";
    }
}
