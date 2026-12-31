using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: o que a forma e o poder mudam no corpo que luta.</summary>
public static class PowerBody
{
    /// <summary>Tamanho que a forma ativa dá (1 = o próprio).</summary>
    public static double Scale(WorldState world, Npc npc) =>
        world.CarrierOf(npc.Id) is { IsManifested: true, Runtime.FormId: not null } carrier ? PowerEffects.ActiveForm(world, carrier)?.Scale ?? 1 : 1;

    private static readonly ConditionalWeakTable<CosmosWorld, PowerEnvironment> Planets = [];

    /// <summary>ADR-0073: a gravidade e a estrela daqui, num ponto só: o que o cenário declara; com origens e sem declarar, o planeta do cosmo
    /// (#697); senão, o de costume.</summary>
    internal static PowerEnvironment EnvironmentOf(WorldState world) => world.Extraordinary.Origins is not { } origins ? PowerEnvironment.Usual
        : origins.Environment ?? (world.Cosmos is { } cosmos ? Planets.GetValue(cosmos, OfPlanet) : PowerEnvironment.Usual);

    private static PowerEnvironment OfPlanet(CosmosWorld cosmos) => new(cosmos.World.GravityMs2 / Strangers.EarthGravity, cosmos.Home.Insolation(cosmos.World));

    /// <summary>Para que gravidade e estrela o corpo do portador foi feito, se este efeito o diz: os números do dado, ou (<c>body.native:origin</c>) os
    /// de onde a pessoa veio (#697).</summary>
    internal static bool Native(WorldState world, ExtraordinaryCarrierState carrier, string effect, out PowerNative native)
    {
        if (NativeBodyMechanic.Native.TryParse(effect, out native)) return true;
        if (effect != NativeBodyMechanic.OriginToken || Strangers.Of(world, carrier.CarrierId) is not { } from) return false;
        native = new PowerNative(from.GravityG, from.Starlight);
        return true;
    }

    /// <summary>Quanto o corpo feito para outra gravidade pode aqui: na metade da que o formou, o dobro da força e da rapidez (de 1/4 a 8 vezes).</summary>
    internal static double GravityFactor(WorldState world, PowerNative native) => Math.Clamp(native.GravityG / EnvironmentOf(world).GravityG, 0.25, 8);

    /// <summary>Quanto o sol daqui rende para quem nasceu sob outra estrela: mais forte que a dela, mais energia (de 1/10 a 10 vezes).</summary>
    internal static double StarFactor(WorldState world, ExtraordinaryCarrierState carrier)
    {
        double star = EnvironmentOf(world).Star;
        foreach (string effect in PowerEffects.Declared(world, carrier)) // o que a fraqueza corta sai da recuperação inteira
            if (Native(world, carrier, effect, out var native)) return Math.Clamp(star / native.Star, 0.1, 10);
        return star;
    }

    /// <summary>Peso do golpe: a força declarada (<c>attribute.strength</c>) vezes o tamanho da forma.</summary>
    public static double Might(WorldState world, Npc npc) =>
        world.CarrierOf(npc.Id) is { IsManifested: true } ? AttributeMechanic.StrengthMultiplier(world, npc) * Scale(world, npc) : 1;
}
