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
            ActionType.Idle when !Pressed(world, npc) => "rest",
            _ => null,
        };
    }

    /// <summary>Fome, sede ou sono urgentes: quem está parado assim não descansa, e a frase não diz que sim.</summary>
    private static bool Pressed(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalHours;
        return 100 - Math.Min(npc.HungerAt(now), Math.Min(npc.ThirstAt(now), npc.SleepAt(now))) > world.NeedsRules.UrgencyThreshold;
    }

    public static string? Text(WorldState world, Npc npc) =>
        Reason(world, npc) is { } key && world.NeedsRules.SelfCare!.Texts.TryGetValue(key, out var text) ? text : null;
}
