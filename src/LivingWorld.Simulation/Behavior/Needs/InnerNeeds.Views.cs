using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Behavior.Needs;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Behavior.Needs;

// #147: a ficha da pessoa (a de quem o jogador conduz também): o que lhe falta agora. Só lê: olhar não acerta o nível de ninguém.
public static partial class InnerNeeds
{
    /// <summary>As de dentro que têm nome no dado, na ordem do catálogo, como estão em <paramref name="nowMs"/>; nulo sem nenhuma.</summary>
    public static IReadOnlyList<NeedReading>? Readings(WorldState world, Npc npc, long nowMs)
    {
        if (TablesOf(world.NeedsRules) is not { } tables || npc.InnerNeeds is not { } state || state.Count != tables.Count) return null;
        List<NeedReading>? list = null;
        for (int i = 0; i < tables.Count; i++)
        {
            var need = tables.Inner[i];
            if (need.Name is not { } name) continue;
            int level = LevelAt(world, tables, npc, state, i, nowMs);
            (list ??= new List<NeedReading>(tables.Count)).Add(new NeedReading(
                need.Id, name, (int)Math.Round(level / 1000.0, MidpointRounding.AwayFromZero), level < tables.Low[i], need.Color));
        }
        return list;
    }

    /// <summary>O aviso da que mais falta (na proporção da linha dela), ou nulo com tudo em dia.</summary>
    public static NeedHint? Hint(WorldState world, Npc npc, long nowMs)
    {
        if (TablesOf(world.NeedsRules) is not { } tables || npc.InnerNeeds is not { } state || state.Count != tables.Count) return null;
        NeedHint? worst = null;
        double most = 0;
        for (int i = 0; i < tables.Count; i++)
        {
            if (tables.Inner[i].Alert is not { } alert) continue;
            double lack = (tables.Low[i] - LevelAt(world, tables, npc, state, i, nowMs)) / (double)tables.Low[i];
            if (lack > most) (most, worst) = (lack, new NeedHint(tables.Inner[i].Id, alert, null, null));
        }
        return worst;
    }

    private static int LevelAt(WorldState world, NeedTables tables, Npc npc, NeedLevels state, int need, long nowMs)
    {
        var action = npc.CurrentAction ?? ActionType.Idle;
        long rate = tables.Rates(action, tables.PlaceMatters(action) ? PlaceOf(world, npc, action) : NeedPlace.Elsewhere)[need] + state.StateRates()[need];
        return (int)Math.Clamp(state.Levels()[need] + rate * Math.Max(0, nowMs - state.SettledMs) / WorldMillis.PerHour, 0, NeedLevels.Full);
    }
}
