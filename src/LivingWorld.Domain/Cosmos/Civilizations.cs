using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cosmos;

/// <summary>#688 (fase 19): civilização de outro mundo como agregado, função da semente e do corpo. Só um número por mundo até haver contato.</summary>
public static class Civilizations
{
    /// <summary>O corpo gerado serve à vida pelas regras do dado: na zona habitável, com o ar, a temperatura e a pressão pedidos.</summary>
    public static bool Habitable(LifeRules r, PlanetarySystem system, CelestialBody body)
    {
        if (body.Kind is not (BodyKind.Rocky or BodyKind.Moon) || system.Star.Kind != StarKind.Star || system.Star.Giant || system.Star.AgeGyr < r.MinAgeGyr) return false;
        if (body.Atmosphere is not { } air || air.PressureKPa < r.MinPressureKPa || air.PressureKPa > r.MaxPressureKPa) return false;
        if (air.SurfaceTempK < r.MinSurfaceTempK || air.SurfaceTempK > r.MaxSurfaceTempK) return false;
        double share = 0;
        foreach (var gas in air.Composition) if (gas.Gas == r.BreathableGas) share += gas.Share;
        double at = system.PlanetOf(body).Orbit.SemiMajorAxisKm;
        return share >= r.MinGasShare && at >= system.HabitableInnerKm && at <= system.HabitableOuterKm;
    }

    public static Civilization? Of(LifeRules r, PlanetarySystem system, CelestialBody body, int index)
    {
        if (r.CivilizationChance <= 0 || r.Stages.Count == 0 || !Habitable(r, system, body)) return null;
        ulong rng = CosmosMath.Mix(system.Star.Seed, 0x11FE + index), name = CosmosMath.Mix(rng, 0x5BEC);
        if (WorldRng.NextDouble(ref rng) >= r.CivilizationChance) return null;
        int stage = Math.Min(r.Stages.Count - 1, (int)(WorldRng.NextDouble(ref rng) * r.Stages.Count));
        double size = body.RadiusKm / CosmosMath.EarthRadiusKm;
        return new Civilization($"sp-{name >> 32:x8}", Math.Round(size * size * CosmosMath.LogRange(ref rng, r.Stages[stage].MinPopulation, r.Stages[stage].MaxPopulation)), stage);
    }
}
