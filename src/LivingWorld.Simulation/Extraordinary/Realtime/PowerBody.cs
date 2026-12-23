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

    /// <summary>Peso do golpe: a força declarada (<c>attribute.strength</c>) vezes o tamanho da forma.</summary>
    public static double Might(WorldState world, Npc npc) =>
        world.CarrierOf(npc.Id) is { IsManifested: true } ? AttributeMechanic.StrengthMultiplier(world, npc) * Scale(world, npc) : 1;
}
