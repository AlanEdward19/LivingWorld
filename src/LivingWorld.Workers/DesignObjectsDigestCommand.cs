using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;

/// <summary>#47: resumo (quantas e SHA-256) das descrições de objeto das invenções de uma vila de código com gatilho baixo, no mapa de região.</summary>
internal static class DesignObjectsDigestCommand
{
    public static string Run(ulong seed, long ticks)
    {
        var (world, clock) = ScenarioRunner.Create(seed, costWeights: ScenarioRunner.RegionalCostWeights,
            inventionRules: InventionRules.Default with { BaseAttemptChancePm = 1000, FrustrationThresholdMinutes = 30 });
        clock.Run(world, ticks);
        var objects = DesignObjects.All(world);
        return $"{objects.Count};{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(objects))))}";
    }
}
