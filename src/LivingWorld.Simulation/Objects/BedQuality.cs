using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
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

    /// <summary>O fator da noite: a melhor cama da casa de quem dorme (as de fábrica e as compradas, na planta de agora). 1 = a cama de sempre. #424: a cama gasta descansa menos (<c>worn.rate</c> do
    /// bloco <c>Wear</c>); sem o bloco, o de antes.</summary>
    public static double Factor(WorldState world, Npc npc)
    {
        if (world.ObjectCatalog is not { } catalog || HomeLife.HomeOf(world, npc) is not { } home) return 1;
        int best = BestBed(world, home, catalog);
        return best < 0 ? 1 : Value(world, home, best, catalog);
    }

    /// <summary>#424: o índice da melhor cama posta da casa (a primeira, no empate), ou -1 sem cama: a que dá o fator da noite e a que a noite gasta.</summary>
    internal static int BestBed(WorldState world, Building home, ObjectCatalog catalog)
    {
        int best = -1;
        double value = 0;
        var pieces = HomeFurniture.Of(home, catalog);
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is null || catalog.Find(pieces[i].Id) is not { } descriptor || !descriptor.UsePoints.Any(p => p.Action == (int)ActionType.Sleep)) continue;
            double v = Value(world, home, i, catalog);
            if (best < 0 || v > value) (best, value) = (i, v);
        }

        return best;
    }

    private static double Value(WorldState world, Building home, int piece, ObjectCatalog catalog) =>
        (1 + Of(catalog.Find(HomeFurniture.Of(home, catalog)[piece].Id))) * FurnitureWear.BedRate(world, home, piece, catalog);
}
