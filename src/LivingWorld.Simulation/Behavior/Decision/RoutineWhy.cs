using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Behavior.Decision;

/// <summary>#1198: o porquê de quem segue a rotina (trabalha, dorme, come) e, na mesa sem apetite, que só bebe (#1392). A frase é do dado (<c>SelfCare.Texts</c>). Só leitura: nada decide nem grava.</summary>
public static class RoutineWhy
{
    /// <summary>A chave do motivo, ou nulo (o corpo do jogador, quem está num uso ou à toa, que tem o porquê dele).</summary>
    public static string? Reason(WorldState world, Npc npc)
    {
        if (!npc.IsAlive || npc.ControllerId is not null || npc.BodyTask is not null || world.NeedsRules.SelfCare is null) return null;
        return npc.CurrentAction switch
        {
            ActionType.Eat => SelfCare.OnlyDrinks(world, npc) ? "drink" : "meal",
            ActionType.Sleep when LivingWorld.Simulation.Health.SickBehavior.IsBedridden(world, npc.Id) => "sick",
            ActionType.Sleep => "sleep",
            ActionType.Work => "work",
            _ => null,
        };
    }

    public static string? Text(WorldState world, Npc npc) =>
        Reason(world, npc) is { } key && world.NeedsRules.SelfCare!.Texts.TryGetValue(key, out var text) ? text : null;
}
