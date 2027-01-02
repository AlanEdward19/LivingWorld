using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

// #1369: o caminho longo. A busca de sempre abre a rua em volta toda e desiste a 12 mil células, umas cinquenta de distância em campo aberto: da fazenda à cidade grande ninguém dirigia.
// Esta abre primeiro a célula que mais aproxima do destino, com as mesmas recusas de chão, cerca, quintal e carro parado.
public static partial class PlayerWalk
{
    private const int FarCells = 110; // daqui para cima, direto; de menos, só quando a busca de sempre desiste no limite dela: a rota que ela acha é a de antes
    private const int MaxFarCells = 120_000;
    private const int Near = 8; // o que falta pesa um oitavo a mais que o já andado: sem isso, um passo de volta no fim abre todas as células do campo que empatam
    private const int DoubtCells = 4_000, ShutCells = 800; // abriu tanto e não chegou: olha se o destino está fechado, antes de varrer o mapa

    private static bool Far(CellCoord from, CellCoord to) => Away(from, to) > FarCells;

    private static int Away(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>A rota entre dois pontos distantes, no máximo um oitavo mais longa que a mais curta; com <paramref name="beside"/>, até a célula livre mais perto do alvo ocupado, pelo primeiro caminho bom. Empate: a achada primeiro, sempre a mesma.</summary>
    private static List<CellCoord>? FarSearch(WorldState world, Npc npc, int floor, CellCoord from, CellCoord to, Func<CellCoord, PlayerGround.Spot?> at, IReadOnlySet<CellCoord>? blocked, int maxSteps, bool skirt, bool hops, Objects.ParkedCars cars, IReadOnlyDictionary<CellCoord, int>? beside, ref bool met, bool dry = false)
    {
        long? leaves = skirt ? StreetRoutes.YardOwnerAt(world, from) : null, enters = skirt ? StreetRoutes.YardOwnerAt(world, to) : null;
        var own = npc.Interior?.Building;
        var seen = new Dictionary<CellCoord, (CellCoord By, int Steps)> { [from] = (from, 0) };
        var open = new PriorityQueue<(CellCoord Cell, int Steps), (int Whole, int Left, int Turn)>();
        int turn = 0, nearest = int.MaxValue, best = beside is { Count: > 0 } ? beside.Values.Min() : -1;
        var end = to;
        open.Enqueue((from, 0), (0, 0, turn++));
        bool found = false, asked = false;
        while (!found && seen.Count < MaxFarCells && open.TryDequeue(out var step, out _))
        {
            var (cell, steps) = step;
            if (seen[cell].Steps < steps) continue; // já se chegou a ela por menos
            if (beside is null && cell == to) { found = true; break; }
            if (!asked && seen.Count > DoubtCells)
            {
                asked = true;
                if (Shut(world, own, floor, from, beside?.Keys ?? [to], at, blocked, hops, cars)) return null;
            }
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    var next = new CellCoord(cell.X + dx, cell.Y + dy);
                    int walked = steps + 1, left = Away(next, to);
                    if (seen.TryGetValue(next, out var before) && before.Steps <= walked || walked + left > (long)maxSteps) continue;
                    if (blocked?.Contains(next) == true || PlayerGround.GroundRefusal(world, floor, own, cell, next, at, hops) is not null || cars.Bar(cell, next)) continue;
                    if (dry && Wets(world, next) || skirt && floor == 0 && !hops && StreetRoutes.OthersYard(world, npc, next) && StreetRoutes.YardOwnerAt(world, next) is var yard && yard != leaves && yard != enters)
                    {
                        met = true;
                        continue;
                    }
                    seen[next] = (cell, walked);
                    open.Enqueue((next, walked), (Near * walked + (Near + 1) * left, left, turn++));
                    if (beside?.TryGetValue(next, out int off) != true || off >= nearest) continue;
                    (end, nearest) = (next, off);
                    found |= off == best;
                }
        }

        if (!found && nearest == int.MaxValue) return null;
        List<CellCoord> path = [];
        for (var c = end; c != from; c = seen[c].By) path.Add(c);
        path.Reverse();
        return path;
    }

    private const int MostDry = 200;

    /// <summary>O caminho entra no rio: há um seco, pela ponte ao lado, de até o dobro dele e mais vinte passos? Mais longe que isso ninguém vai para não molhar o pé, e a procura tem fim perto.
    /// Quem já está na água sai por onde está, e quem vai a um lugar molhado se molha.</summary>
    private static List<CellCoord>? ByTheBridge(WorldState world, Npc npc, CellCoord from, CellCoord to, List<CellCoord> path, Func<CellCoord, PlayerGround.Spot?> at, IReadOnlySet<CellCoord>? blocked, int maxSteps, Objects.ParkedCars cars, IReadOnlyDictionary<CellCoord, int>? beside)
    {
        if (path.Count is 0 or > MostDry || !path.Exists(c => Wets(world, c)) || Wets(world, from) || Wets(world, path[^1])) return null;
        bool met = false;
        return FarSearch(world, npc, 0, from, to, at, blocked, Math.Min(maxSteps, 2 * path.Count + 20), skirt: true, hops: false, cars, beside, ref met, dry: true);
    }

    /// <summary>Água sem ponte nem calçada por cima: quem pisa se molha.</summary>
    private static bool Wets(WorldState world, CellCoord cell) =>
        world.Map.TryGetCell(cell, out var ground) && ground.HasWater && (world.Ground?.PavingAt(cell.Y * world.Map.Width + cell.X) ?? GroundSurface.None) == GroundSurface.None;

    /// <summary>De trás para a frente: o lugar está cercado por todos os lados, e quem vem de longe não entra? Falso também quando o pedaço é grande demais para dizer depressa.</summary>
    private static bool Shut(WorldState world, BuildingId? own, int floor, CellCoord from, IEnumerable<CellCoord> ends, Func<CellCoord, PlayerGround.Spot?> at, IReadOnlySet<CellCoord>? blocked, bool hops, Objects.ParkedCars cars)
    {
        var reached = new HashSet<CellCoord>(ends);
        var queue = new Queue<CellCoord>(reached);
        while (queue.TryDequeue(out var cell))
        {
            if (cell == from || reached.Count > ShutCells) return false;
            if (blocked?.Contains(cell) == true) continue; // nela ninguém pisa, então por ela ninguém vem
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var before = new CellCoord(cell.X + dx, cell.Y + dy);
                    if (!reached.Contains(before) && PlayerGround.GroundRefusal(world, floor, own, before, cell, at, hops) is null && !cars.Bar(before, cell) && reached.Add(before)) queue.Enqueue(before);
                }
        }
        return true;
    }
}
