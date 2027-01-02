using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>#258: o chão que o cenário entrega pronto (<see cref="StreetRules.Pavement"/>): a rua do traçado de cada cidade com a superfície declarada e a
/// calçada em volta dela e entre a porta de cada prédio e a rua. Roda uma vez, ao criar o mundo (depois dos prédios e do chão da história); o calçamento é
/// o mesmo do chão (condição, desgaste, conserto), então nada aqui é regra à parte. Função do mapa, dos prédios e do cenário: determinística, sem sorteio.</summary>
public static class StreetPavement
{
    public static void Seed(WorldState world)
    {
        if (!world.StreetsOn || world.StreetRules.Pavement is null && world.Map.Settlements.All(s => s.Pavement is null)) return;
        var ground = world.Ground!;

        var occupied = new HashSet<CellCoord>();
        foreach (var building in world.Buildings)
            if (building.Position is { } origin)
                foreach (var cell in BuildingFootprintGenerator.Generate(building))
                    occupied.Add(new CellCoord(origin.X + cell.Cell.X, origin.Y + cell.Cell.Y));

        bool Open(CellCoord cell) =>
            world.Map.TryGetCell(cell, out var mapCell) && world.Map.IsBuildable(mapCell) && !occupied.Contains(cell)
            && !HillGround.Takes(world, cell); // #308: nem sobre a mina, nem na boca da gruta

        void Pave(CellCoord cell, GroundSurface surface)
        {
            if (!Open(cell)) return;
            int i = ground.IndexOf(cell);
            if (i < 0) return;
            ground.SetPaving(i, surface, 1000);
            ground.SetSurface(i, surface);
        }

        var drawn = world.Map.Settlements.SelectMany(s => s.Streets).ToHashSet(); // #1369: a calçada de um lugar não corta a estrada do outro
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            if ((world.Map.Settlements.FirstOrDefault(s => s.Cell == city.Location)?.Pavement ?? world.StreetRules.Pavement) is not { } seed) continue; // #1369
            var street = SurfaceOf(seed.Street);
            var sidewalk = seed.Sidewalk is null ? GroundSurface.None : SurfaceOf(seed.Sidewalk);
            if (street == GroundSurface.None) continue;
            var network = CityStreets.Of(world, city);
            var streetCells = new HashSet<CellCoord>(network.Cells);
            var dirt = world.Map.Settlements.FirstOrDefault(s => s.Cell == city.Location)?.Dirt?.ToHashSet(); // #1369
            foreach (var cell in network.Cells) if (dirt?.Contains(cell) != true) Pave(cell, street);
            if (sidewalk == GroundSurface.None) continue;
            // a calçada: as células ao lado da rua, até a largura declarada (de 4 em 4 vizinhos), fora prédio e água
            var ring = new HashSet<CellCoord>(streetCells);
            if (dirt is not null) ring.ExceptWith(dirt);
            Widen(ring, Math.Clamp(seed.SidewalkWidth, 0, 4));
            if (world.Map.Settlements.FirstOrDefault(s => s.Cell == city.Location)?.Avenues is { } avenues) Widen([.. avenues], RoadKind.Avenue.Walk); // #214
            // e o caminho da porta até a rua de cada prédio
            foreach (var (building, origin, croft) in CityStreets.Placed(world, city))
                foreach (var cell in CityStreets.LotOf(world, city, building, origin, croft).FrontPath)
                    Pave(cell, sidewalk);

            void Widen(HashSet<CellCoord> around, int width)
            {
                for (int step = 0; step < width; step++)
                {
                    var next = new List<CellCoord>();
                    foreach (var cell in around.OrderBy(c => c.Y).ThenBy(c => c.X))
                        foreach (var near in (ReadOnlySpan<CellCoord>)[new(cell.X, cell.Y + 1), new(cell.X + 1, cell.Y), new(cell.X, cell.Y - 1), new(cell.X - 1, cell.Y)])
                            if (!around.Contains(near) && !streetCells.Contains(near) && !drawn.Contains(near) && Open(near)) next.Add(near);
                    foreach (var cell in next)
                    {
                        around.Add(cell);
                        Pave(cell, sidewalk);
                    }
                }
            }
        }

        ground.SurfaceVersion++;
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    /// <summary>#1369: a rua desta cidade é asfaltada (<c>Pavement.Street</c> = <c>Asphalt</c>): gasta e se conserta como a de pedra, e se desenha com faixa e calçada.</summary>
    public static bool IsAsphalt(WorldState world, City city) =>
        world.Map.Settlements.FirstOrDefault(s => s.Cell == city.Location)?.Pavement is { } own ? Asphalt(own.Street)
        : world.StreetRules.Pavement is { } all && Asphalt(all.Street);

    public static bool AnyAsphalt(WorldState world) =>
        world.StreetRules.Pavement is { } all && Asphalt(all.Street) || world.Map.Settlements.Any(s => s.Pavement is { } own && Asphalt(own.Street));

    /// <summary>As células das ruas desenhadas com asfalto: a estrada continua estrada no trecho mais perto da vila de terra.</summary>
    public static IReadOnlySet<CellCoord> DrawnLanes(WorldState world) =>
        world.Map.Settlements.Where(s => s.Pavement is { } own && Asphalt(own.Street)).SelectMany(s => s.Streets.Except(s.Dirt ?? []).Except(s.Walks ?? [])).ToHashSet();

    /// <summary>#1505: esta célula de uma cidade de ruas desenhadas é de gente a pé: um calçadão, ou o largo do ponto de fundação fora das ruas.</summary>
    public static Func<CellCoord, bool> OnFoot(WorldState world, City city)
    {
        if (world.Map.Settlements.FirstOrDefault(s => s.Cell == city.Location) is not { Streets.Count: > 0 } place) return static _ => false;
        var walks = place.Walks?.ToHashSet();
        var lanes = place.Streets.Except(place.Walks ?? []).ToHashSet();
        int reach = world.CityRules.EffectiveLayout().SquareRadiusCells;
        return cell => !lanes.Contains(cell) && (walks?.Contains(cell) == true || Math.Max(Math.Abs(cell.X - place.Cell.X), Math.Abs(cell.Y - place.Cell.Y)) <= reach);
    }

    private static bool Asphalt(string name) => name.Trim().ToLowerInvariant() is "asphalt" or "asfalto";

    private static GroundSurface SurfaceOf(string name) => name.Trim().ToLowerInvariant() switch
    {
        "gravel" or "cascalho" => GroundSurface.Gravel,
        "stone" or "pedra" or "asphalt" or "asfalto" => GroundSurface.Stone,
        _ => GroundSurface.None,
    };
}
