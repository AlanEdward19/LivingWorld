using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Economy.Mining;

/// <summary>#308: o monte de rejeito. Ao abrir o poço a mina marca o chão do monte: um disco fora de prédio, água, caminho e de outra mina, de
/// preferência encosta abaixo, longe da reta entre a casa e a boca. O monte cresce ali com a terra e a pedra que ninguém leva, até encher o
/// disco (daí em diante o rejeito volta para as galerias velhas). Ninguém trabalha, passa, passeia nem constrói no chão marcado.</summary>
internal static class MineSpoil
{
    /// <summary>Do centro da boca à beira do monte (células), e a folga do corpo em volta do monte e do poço.</summary>
    private const double MouthGap = 2, BodyGap = 0.75, PitGap = 0.95;

    /// <summary>A terra solta ocupa mais que a do lugar; o cone de encosta de 35° tem altura 0,7 do raio.</summary>
    internal const double Bulk = 1.4, HeightPerRadius = 0.7;

    private const int Directions = 16, LeastRadius = 2, MostRadius = 4;

    /// <summary>Marca em <paramref name="shaft"/> o chão do monte; sem chão que sirva, a mina fica sem monte (o rejeito volta para dentro).</summary>
    internal static void Reserve(WorldState world, MineLedger ledger, MineCut shaft, Workplace workplace, bool stoneIsSold)
    {
        var g = world.Map.Geology!;
        var (door, house) = HouseOf(world, workplace);
        var built = Unlotted(world);
        // a pedra que se vende não vai para o monte: só a terra do poço, que cabe no disco menor
        for (int radius = stoneIsSold ? LeastRadius : MostRadius; radius >= LeastRadius; radius--)
        {
            double lowest = double.MaxValue;
            for (int k = 0; k < Directions; k++)
            {
                double reach = MouthGap + radius, turn = k / (double)Directions;
                var centre = new CellCoord(shaft.X + (int)Math.Round(DeterministicMath.CosTurns(turn) * reach), shaft.Y + (int)Math.Round(DeterministicMath.SinTurns(turn) * reach));
                if (g.IndexOf(centre) < 0 || g.HeightM(centre) >= lowest) continue;
                if (Distance(centre, door, shaft.Cell) < radius + 1 || Distance(centre, house, shaft.Cell) < radius + 1 || !Fits(world, ledger, centre, radius, built)) continue;
                lowest = g.HeightM(centre);
                (shaft.SpoilX, shaft.SpoilY, shaft.SpoilCells) = (centre.X, centre.Y, radius);
            }
            if (shaft.SpoilCells > 0) return;
        }
    }

    private static bool Fits(WorldState world, MineLedger ledger, CellCoord centre, int radius, HashSet<CellCoord> built)
    {
        foreach (var cell in Disc(centre, radius))
            if (!FreeAround(world, ledger, cell, built)
                || (world.Ground is { } ground && world.StreetsOn && ground.SurfaceAt(cell) != Cities.Streets.GroundSurface.None)) return false;
        return true;
    }

    /// <summary>A célula e as oito em volta são chão que se pisa: sem prédio, água, entrada de gruta nem outra mina, e sem galeria de gruta embaixo da
    /// célula. A mina só toma chão assim, e ninguém constrói encostado nela (<see cref="MineLedger.KeepsClear"/>): por isso sempre há por onde dar a volta.</summary>
    internal static bool FreeAround(WorldState world, MineLedger? ledger, CellCoord at, HashSet<CellCoord> built)
    {
        if (world.Map.Geology is { } g)
        {
            if (g.CaveAt(at) is not null) return false; // a galeria e os lugares de dormir dela
            foreach (var cave in g.Caves)
            {
                var (mouth, front) = (cave.Mouth, cave.Front);
                if (Beside(at, mouth) || Beside(at, front) || Beside(at, new CellCoord((mouth.X + front.X) / 2, (mouth.Y + front.Y) / 2))) return false; // e a passagem
            }
        }
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                var cell = new CellCoord(at.X + dx, at.Y + dy);
                if (!world.Map.TryGetCell(cell, out var ground) || ground.HasWater || ledger?.Keeps(cell) == true
                    || WorkStands.IsUnderBuilding(world, cell) || BuildingGroundIndex.Covered(world, cell) || built.Contains(cell)) return false;
            }
        return true;
    }

    private static bool Beside(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) <= 1;

    /// <summary>O chão que a mina não pode tomar além do prédio de lote gravado: o das cidades em que há prédio sem lote (a posição dele é achada a cada
    /// vez) e o dos poços de água.</summary>
    internal static HashSet<CellCoord> Unlotted(WorldState world)
    {
        var cells = new HashSet<CellCoord>();
        foreach (var city in world.ActiveCities())
        {
            if (!world.Buildings.Any(b => b.City == city.Id && b.Position is null)) continue;
            var bounds = CityOccupancy.ResolveGrownBounds(world, city, Cities.Queries.CityPopulationQuery.Population(world, city.Id)).Bounds;
            cells.UnionWith(CityOccupancy.OccupiedCellsOfCity(world, city, bounds, new BuildingId(long.MaxValue)));
        }
        cells.UnionWith(Cities.Wells.WellGround.CellsOf(world)); // #194: nem o poço de água nem a cova dele
        return cells;
    }

    /// <summary>As células em que um corpo encostaria no monte cheio.</summary>
    internal static IEnumerable<CellCoord> Disc(CellCoord centre, int radius)
    {
        double limit = (radius + BodyGap) * (radius + BodyGap);
        for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
                if (dx * dx + dy * dy <= limit) yield return new CellCoord(centre.X + dx, centre.Y + dy);
    }

    /// <summary>Quem vai da casa ao posto em linha reta não passa pelo monte nem por cima do poço.</summary>
    internal static bool ClearWalk(WorldState world, Workplace workplace, MineCut shaft, CellCoord stand)
    {
        var (door, house) = HouseOf(world, workplace);
        return Clears(door) && Clears(house);

        bool Clears(CellCoord from) => Distance(shaft.Cell, from, stand) >= PitGap
            && (shaft.SpoilCells == 0 || Distance(new CellCoord(shaft.SpoilX, shaft.SpoilY), from, stand) >= shaft.SpoilCells + BodyGap - 0.25);
    }

    /// <summary>A soleira da casa da mina e a célula do local de trabalho: os dois pontos de onde se sai para a boca.</summary>
    private static (CellCoord Door, CellCoord House) HouseOf(WorldState world, Workplace workplace)
    {
        if (workplace.Building is not { } id || world.FindBuilding(id) is not { Position: { } origin } building) return (workplace.Location, workplace.Location);
        var (door, facing) = LotGeometry.DoorOf(BuildingFootprintGenerator.Generate(building));
        return (new CellCoord(origin.X + door.X + facing.X, origin.Y + door.Y + facing.Y), workplace.Location);
    }

    /// <summary>A distância (células) do centro de <paramref name="p"/> ao segmento entre os centros de <paramref name="a"/> e <paramref name="b"/>.</summary>
    internal static double Distance(CellCoord p, CellCoord a, CellCoord b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
        double t = length <= 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length, 0, 1);
        double ex = a.X + t * dx - p.X, ey = a.Y + t * dy - p.Y;
        return Math.Sqrt(ex * ex + ey * ey);
    }

    /// <summary>O raio do monte de agora, em metros: o do cone que guarda o rejeito, até encher o chão marcado.</summary>
    internal static double RadiusM(MineCut shaft)
    {
        if (shaft.SpoilCells == 0 || shaft.SpoilLitres <= 0) return 0;
        double volume = shaft.SpoilLitres / 1000.0 * Bulk;
        double radius = DeterministicMath.Exp(DeterministicMath.Log(3 * volume / (Math.PI * HeightPerRadius)) / 3);
        return Math.Min(radius, shaft.SpoilCells * WorldScale.CellMeters);
    }

    /// <summary>O chão que <see cref="Blocks"/> tranca hoje, num número: muda só quando uma célula passa a ser do poço ou do monte.</summary>
    internal static long ShapeOf(WorldState world)
    {
        long shape = 17;
        foreach (var mine in world.Mines?.Mines ?? [])
            foreach (var cut in mine.Cuts)
            {
                if (!cut.Shaft) continue;
                double radius = RadiusM(cut), reach = radius / WorldScale.CellMeters + 0.5;
                shape = unchecked((((shape * 31 + cut.X) * 31 + cut.Y) * 31 + cut.SpoilX) * 31 + cut.SpoilY);
                shape = unchecked(shape * 31 + (radius <= 0 ? 0 : (long)Math.Ceiling(reach * reach))); // a distância ao quadrado entre células é inteira
            }
        return shape;
    }

    /// <summary>Hoje a célula está tomada pelo poço ou pelo monte (o do tamanho de agora): não se pisa.</summary>
    internal static bool Blocks(WorldState world, CellCoord cell)
    {
        if (world.Mines is not { } ledger || !ledger.Keeps(cell)) return false;
        foreach (var mine in ledger.Mines)
            foreach (var cut in mine.Cuts)
            {
                if (!cut.Shaft) continue;
                if (cut.Cell == cell) return true;
                double radius = RadiusM(cut);
                if (radius <= 0) continue;
                double dx = cell.X - cut.SpoilX, dy = cell.Y - cut.SpoilY, reach = radius / WorldScale.CellMeters + 0.5;
                if (dx * dx + dy * dy < reach * reach) return true;
            }
        return false;
    }
}
