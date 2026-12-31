using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cosmos;

/// <summary>#688 (fase 19): civilização de outro mundo como agregado, função da semente e do corpo. Só um número por mundo até haver contato.</summary>
public static class Civilizations
{
    /// <summary>O corpo gerado serve à vida pelas regras do dado: na zona habitável, com o ar, a temperatura e a pressão pedidos.</summary>
    public static bool Habitable(LifeRules r, PlanetarySystem system, CelestialBody body) =>
        body.Atmosphere is { } air && Habitable(r, system.Star, body.Kind, air.PressureKPa, air.SurfaceTempK, air.Composition)
        && system.PlanetOf(body).Orbit.SemiMajorAxisKm is var at && at >= system.HabitableInnerKm && at <= system.HabitableOuterKm;

    /// <summary>A mesma conta sobre os números de um corpo que já se sabe na zona habitável.</summary>
    internal static bool Habitable(LifeRules r, Star star, BodyKind kind, double pressureKPa, double surfaceK, IReadOnlyList<GasShare> gases)
    {
        if (kind is not (BodyKind.Rocky or BodyKind.Moon) || star.Kind != StarKind.Star || star.Giant || star.AgeGyr < r.MinAgeGyr) return false;
        if (pressureKPa < r.MinPressureKPa || pressureKPa > r.MaxPressureKPa || surfaceK < r.MinSurfaceTempK || surfaceK > r.MaxSurfaceTempK) return false;
        double share = 0;
        for (int i = 0; i < gases.Count; i++) if (gases[i].Gas == r.BreathableGas) share += gases[i].Share;
        return share >= r.MinGasShare;
    }

    /// <summary>A vida deste corpo habitável (o <paramref name="index"/> do sistema) chegou a ter gente?</summary>
    internal static bool Arose(LifeRules r, Star star, int index, out ulong rng)
    {
        rng = CosmosMath.Mix(star.Seed, 0x11FE + index);
        return r.CivilizationChance > 0 && r.Stages.Count > 0 && WorldRng.NextDouble(ref rng) < r.CivilizationChance;
    }

    public static Civilization? Of(LifeRules r, PlanetarySystem system, CelestialBody body, int index)
    {
        if (!Habitable(r, system, body) || !Arose(r, system.Star, index, out ulong rng)) return null;
        ulong name = CosmosMath.Mix(CosmosMath.Mix(system.Star.Seed, 0x11FE + index), 0x5BEC);
        int stage = Math.Min(r.Stages.Count - 1, (int)(WorldRng.NextDouble(ref rng) * r.Stages.Count));
        double size = body.RadiusKm / CosmosMath.EarthRadiusKm;
        return new Civilization($"sp-{name >> 32:x8}", Math.Round(size * size * CosmosMath.LogRange(ref rng, r.Stages[stage].MinPopulation, r.Stages[stage].MaxPopulation)), stage);
    }
}
