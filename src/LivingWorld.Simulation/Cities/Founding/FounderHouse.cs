using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Founding;

/// <summary>#195 (era a #193): a casa de quem funda. O aglomerado já existe quando vira cidade, então não é a casa que vai ao largo: o
/// largo se abre na porta de quem liderou a saída, onde houver chão para ele. O centro da cidade passa a ser esse largo, e daí saem
/// sozinhos o preço da casa (<see cref="BuildingValuation"/>: a centralidade) e os lotes seguintes (do largo para fora). Quem funda sem
/// ter casa ali escolhe primeiro: a casa que levantar é a de menor profundidade de rua entre os lotes.</summary>
internal static class FounderHouse
{
    internal static bool On(WorldState world) => world.StreetRules.Places is not null && world.CityRules.EffectiveLayout().Enabled;

    /// <summary>A casa de quem funda, se ela é um dos prédios do aglomerado e está pronta.</summary>
    internal static Building? Of(WorldState world, IReadOnlyList<Building> cluster, Npc? founder)
    {
        if (!On(world) || founder?.Household is not { } own || world.FindHousehold(own) is not { Dwelling: { } dwelling }) return null;
        foreach (var b in cluster)
            if (b.Id == dwelling && b.UnderWork is null && b.Position is not null && CityOccupancy.IsDwelling(world, b.BuildingTypeId)) return b;
        return null;
    }

    /// <summary>O centro do largo à porta da casa: em frente dela, deslocado de lado o que for preciso para não cobrir prédio nem água.
    /// Nulo se nenhum desses cabe no mapa, fora da mãe e com menos coisa em cima do que o ponto de sempre (<paramref name="fallback"/>).</summary>
    internal static CellCoord? SquareAt(WorldState world, City mother, Building house, CellCoord fallback)
    {
        int radius = Math.Max(0, world.CityRules.EffectiveLayout().SquareRadiusCells);
        var (door, facing) = LotGeometry.DoorOf(BuildingFootprintGenerator.Generate(house));
        var origin = house.Position!.Value;
        var front = new CellCoord(origin.X + door.X + facing.X * (radius + 1), origin.Y + door.Y + facing.Y * (radius + 1));
        var side = new CellCoord(-facing.Y, facing.X);
        var taken = WorkStands.BlockedCells(world);
        var motherBounds = CityOccupancy.ResolveGrownBounds(world, mother, CityPopulationQuery.Population(world, mother.Id)).Bounds;

        CellCoord? best = null;
        int bestCovered = Covered(fallback) + 1; // empate com o ponto de sempre: fica a porta da casa
        for (int k = 0; k <= radius; k++)
            foreach (int slide in k == 0 ? [0] : new[] { k, -k })
            {
                var center = new CellCoord(front.X + side.X * slide, front.Y + side.Y * slide);
                if (!world.Map.TryGetCell(center, out var ground) || ground.HasWater || motherBounds.Contains(center)
                    || world.ActiveCities().Any(c => c.Location == center)) continue;
                int covered = Covered(center);
                if (covered >= bestCovered) continue;
                bestCovered = covered;
                best = center;
            }
        return best;

        // células do largo que não podem ser largo: prédio, água ou fora do mapa
        int Covered(CellCoord center)
        {
            int count = 0;
            for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    var at = new CellCoord(center.X + dx, center.Y + dy);
                    if (taken.Contains(at) || !world.Map.TryGetCell(at, out var ground) || ground.HasWater) count++;
                }
            return count;
        }
    }

    /// <summary>A cidade ainda espera a casa de quem a fundou, e esta é a família dele (a casa nova dela será essa).</summary>
    internal static bool Awaits(WorldState world, City city, Household household) =>
        On(world) && city.FounderHouse is null && city.FounderId is { } founder && household.Members.Contains(new NpcId(founder));

    /// <summary>A família entrou numa casa da cidade: se é a de quem a fundou e ainda não havia uma, esta fica sendo a casa do fundador.</summary>
    internal static void MovedIn(WorldState world, Household household, BuildingId house)
    {
        if (world.FindActiveCity(household.City) is not { } city || !Awaits(world, city, household)) return;
        city.MarkFounderHouse(house);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Cities));
    }

    /// <summary>Passos de rua do largo até a porta de quem mora na planta (a célula de rua mais rasa que encosta nela ou no recuo).</summary>
    internal static int StreetDepth(WorldState world, City city, CellCoord origin, IReadOnlyList<FootprintCell> footprint)
    {
        var network = CityStreets.Of(world, city);
        var (door, facing) = LotGeometry.DoorOf(footprint);
        int reach = world.CityRules.EffectiveLayout().MaxFrontYardCells() + 1;
        for (int k = 1; k <= reach; k++)
        {
            int at = network.IndexOf(new CellCoord(origin.X + door.X + facing.X * k, origin.Y + door.Y + facing.Y * k));
            if (at >= 0) return network.Depth[at];
        }
        return int.MaxValue;
    }
}
