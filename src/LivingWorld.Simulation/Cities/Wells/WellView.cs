using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Wells;

/// <summary>#194: o que a leitura de fora (API) pergunta do poço.</summary>
public static class WellView
{
    /// <summary>A casa dona; nula se é da cidade ou se ninguém mora lá.</summary>
    public static Household? OwnerOf(WorldState world, Well well) => WellSources.Owner(world, well);

    /// <summary>Quanto mina por dia agora (condição e estiagem contam).</summary>
    public static long InflowPerDay(WorldState world, Well well) => world.StreetRules.Wells is null ? 0 : WellSystem.InflowPerDay(world, well);
}
