using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#273: a cama melhor recupera mais sono. O dado é o efeito <c>sleep:magnitude</c> do descritor da cama (o mesmo do catálogo de sempre): a taxa de recuperação do sono (<c>SleepRecoverPerHour</c>) vale
/// <c>1 + magnitude</c> vezes na noite em que a casa tem essa cama. Nenhuma cama é citada pelo nome.</summary>
public static class BedQuality
{
    /// <summary>O extra do descritor da cama (0 sem efeito de sono).</summary>
    public static double Of(ObjectDescriptor? descriptor)
    {
        double sum = 0;
        if (descriptor?.Effects is { } effects)
            foreach (var e in effects)
                if (e.Target == ObjectEffectTargets.Sleep && e.Magnitude > 0) sum += e.Magnitude;
        return sum;
    }

    /// <summary>O fator da noite: a melhor cama da casa de quem dorme (as de fábrica e as compradas, na planta de agora). 1 = a cama de sempre.</summary>
    public static double Factor(WorldState world, Npc npc)
    {
        if (world.ObjectCatalog is not { } catalog || HomeLife.HomeOf(world, npc) is not { } home) return 1;
        double best = 0;
        foreach (var piece in HomeFurniture.Of(home, catalog))
        {
            if (piece.Spot is null || catalog.Find(piece.Id) is not { } descriptor || !descriptor.UsePoints.Any(p => p.Action == (int)ActionType.Sleep)) continue;
            best = Math.Max(best, Of(descriptor));
        }

        return 1 + best;
    }
}
