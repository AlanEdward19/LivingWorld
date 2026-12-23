using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: o que a forma e o poder mudam no corpo que luta.</summary>
public static class PowerBody
{
    /// <summary>Tamanho que a forma ativa dá (1 = o próprio).</summary>
    public static double Scale(WorldState world, Npc npc) =>
        world.CarrierOf(npc.Id) is { IsManifested: true, Runtime.FormId: not null } carrier ? PowerEffects.ActiveForm(world, carrier)?.Scale ?? 1 : 1;

    /// <summary>ADR-0073: a gravidade e a estrela daqui, num ponto só: o que o cenário declara (o cosmo o substitui quando existir).</summary>
    internal static PowerEnvironment EnvironmentOf(WorldState world) => world.Extraordinary.Origins?.Environment ?? PowerEnvironment.Usual;

    /// <summary>Quanto o corpo feito para outra gravidade pode aqui: na metade da que o formou, o dobro da força e da rapidez (de 1/4 a 8 vezes).</summary>
    internal static double GravityFactor(WorldState world, PowerNative native) => Math.Clamp(native.GravityG / EnvironmentOf(world).GravityG, 0.25, 8);

    /// <summary>Quanto o sol daqui rende para quem nasceu sob outra estrela: mais forte que a dela, mais energia (de 1/10 a 10 vezes).</summary>
    internal static double StarFactor(WorldState world, ExtraordinaryCarrierState carrier)
    {
        double star = EnvironmentOf(world).Star;
        foreach (string effect in PowerEffects.Of(world, carrier))
            if (NativeBodyMechanic.Native.TryParse(effect, out var native)) return Math.Clamp(star / native.Star, 0.1, 10);
        return star;
    }

    /// <summary>Peso do golpe: a força declarada (<c>attribute.strength</c>) vezes o tamanho da forma.</summary>
    public static double Might(WorldState world, Npc npc) =>
        world.CarrierOf(npc.Id) is { IsManifested: true } ? AttributeMechanic.StrengthMultiplier(world, npc) * Scale(world, npc) : 1;
}
