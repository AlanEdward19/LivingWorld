using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

/// <summary>#1059 (custo): o caminho de quem persegue o corpo possuído, guardado enquanto o alvo, o andar e as plantas são os mesmos. A busca parte do
/// ALVO e guarda a quantos passos dele fica cada célula; o passo seguinte é a vizinha um passo mais perto, em ordem fixa. Por isso a escolha só depende da
/// célula e do alvo: com o caminho guardado ou refeito do zero (o mundo reaberto no meio) o passo é o mesmo. Derivado, fora do save e do hash.</summary>
internal sealed class PursuitPaths
{
    private const int MaxCells = 4000; // o teto da busca do "ir até" (PlayerWalk.Route)

    private sealed record Field(object? Ground, int Floor, BuildingId? Own, CellCoord Goal, Dictionary<CellCoord, int> Steps, Dictionary<CellCoord, PlayerGround.Spot?> Spots);

    private readonly Dictionary<long, Field> _byWalker = [];

    /// <summary>Quantas buscas foram feitas (para o teste de custo).</summary>
    internal int Searches { get; private set; }

    internal int Kept => _byWalker.Count;

    internal void Forget(long walker) => _byWalker.Remove(walker);

    /// <summary>A célula seguinte de <paramref name="here"/> até <paramref name="goal"/> pela regra do chão; nula se já está lá ou se não há caminho.</summary>
    internal CellCoord? Next(WorldState world, long walker, int floor, BuildingId? own, CellCoord here, CellCoord goal)
    {
        if (here == goal) return null;
        BuildingGroundIndex.Covered(world, goal); // a foto das plantas de agora: outra foto, outro caminho
        if (!_byWalker.TryGetValue(walker, out var field) || !ReferenceEquals(field.Ground, world.GroundCover) || field.Floor != floor || field.Own != own
            || field.Goal != goal || !field.Steps.ContainsKey(here))
        {
            field = Search(world, floor, own, here, goal);
            _byWalker[walker] = field;
        }

        if (!field.Steps.TryGetValue(here, out int left)) return null;
        CellCoord? best = null;
        long bestDistance = long.MaxValue;
        foreach (var next in Around(here))
        {
            if (!field.Steps.TryGetValue(next, out int steps) || steps != left - 1 || !Open(world, field, here, next)) continue;
            long dx = next.X - goal.X, dy = next.Y - goal.Y, d = dx * dx + dy * dy;
            if (d < bestDistance) (best, bestDistance) = (next, d);
        }

        return best;
    }

    private Field Search(WorldState world, int floor, BuildingId? own, CellCoord here, CellCoord goal)
    {
        Searches++;
        var field = new Field(world.GroundCover, floor, own, goal, new() { [goal] = 0 }, []);
        var queue = new Queue<CellCoord>();
        queue.Enqueue(goal);
        while (queue.Count > 0 && field.Steps.Count < MaxCells && !field.Steps.ContainsKey(here))
        {
            var cell = queue.Dequeue();
            foreach (var before in Around(cell))
            {
                if (field.Steps.ContainsKey(before) || !world.Map.TryGetCell(before, out _) || !Open(world, field, before, cell)) continue;
                field.Steps[before] = field.Steps[cell] + 1;
                queue.Enqueue(before);
            }
        }

        return field;
    }

    private static bool Open(WorldState world, Field field, CellCoord from, CellCoord to)
    {
        PlayerGround.Spot? At(CellCoord c) => field.Spots.TryGetValue(c, out var spot) ? spot : field.Spots[c] = PlayerGround.At(world, c, field.Floor);
        return PlayerGround.TerrainRefusal(world, field.Floor, field.Own, from, to, At) is null;
    }

    private static IEnumerable<CellCoord> Around(CellCoord cell)
    {
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (dx != 0 || dy != 0) yield return new CellCoord(cell.X + dx, cell.Y + dy);
    }
}
