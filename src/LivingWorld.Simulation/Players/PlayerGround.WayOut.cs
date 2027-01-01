using System.Runtime.CompilerServices;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Players;

// #1448: a rede de segurança de quem ficou preso na rua. Só roda quando alguém empurra o que o barra, no máximo uma vez por segundo.
public static partial class PlayerGround
{
    private const int FarCells = 64; // de quem anda até tão longe não se diz que está preso
    private static readonly (int Dx, int Dy)[] Ways = [(0, -1), (-1, 0), (1, 0), (0, 1)]; // a diagonal exige os dois cantos abertos: não alcança nada a mais
    private static readonly ConditionalWeakTable<Npc, CellCoord[]> Exits = new(); // o último caminho de saída de cada um: enquanto ele seguir aberto, não se procura outro

    private static readonly ConditionalWeakTable<Npc, Shut> Shuts = new(); // o vão sem saída de cada um, enquanto o chão e as casas são os mesmos
    [ThreadStatic] internal static int Searches; // quantas vezes se procurou (testes)

    /// <summary>De onde não se saía, com que pulo, e as casas, as cercas e os montes de então.</summary>
    private sealed record Shut(CellCoord At, bool Jumps, object? Houses, (long, int, bool) Streets, long Mines);

    /// <summary>Preso num vão da rua de onde não se sai andando, nem por uma porta, nem pulando o que ele pula: o lugar mais perto a que se vai por chão aberto, por cima de uma cerca ou rente a
    /// um carro parado, nunca por dentro nem por trás de uma casa. Nulo se ele não está preso, ou se só casas o cercam.</summary>
    internal static CellCoord? WayOut(WorldState world, Npc npc)
    {
        if (npc.Fine is null || InsideBuilding(world, npc) is not null || FloorOf(npc) != 0 || LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.Aloft(world, npc)) return null;
        var start = PoseOf(world, npc);
        bool jumps = PlayerJump.Clearable(world, npc);
        if (BuildingGroundIndex.Covering(world, start) is not null) return null;
        var cars = ParkedCars.Of(world, npc, many: true);
        if (StillOpen(world, npc, start, jumps, cars)) return null;
        var now = new Shut(start, jumps, BuildingGroundIndex.Current(world), Cities.Streets.StreetRoutes.Stamp(world), world.Mines is null ? 0 : Economy.Mining.MineSpoil.ShapeOf(world));
        if (Shuts.TryGetValue(npc, out var shut) && shut == now) return null;
        Searches++;
        bool passing = false; // um carro ou uma regra da pessoa também barrou: isso muda sem mudar o chão, e a resposta não se guarda
        var dead = new HashSet<CellCoord>(); // dali já se viu que não se sai: o que se alcança dali também não sai
        if (Exit(world, npc, start, jumps, cars, dead, ref passing) is { } exit)
        {
            Exits.AddOrUpdate(npc, exit);
            return null;
        }
        var seen = new HashSet<CellCoord> { start };
        var ring = new Queue<CellCoord>([start]);
        while (ring.TryDequeue(out var cell))
        {
            if (cell != start && world.Map.TryGetCell(cell, out var ground) && !ground.HasWater && PlayerCustody.KeepsIn(world, npc, cell) && !Extraordinary.Study.StudySecrets.Hidden(world, npc, cell) && Exit(world, npc, cell, jumps, cars, dead, ref passing) is not null) return cell;
            foreach (var (dx, dy) in Ways)
            {
                var next = new CellCoord(cell.X + dx, cell.Y + dy);
                if (Math.Max(Math.Abs(next.X - start.X), Math.Abs(next.Y - start.Y)) > FarCells || BuildingGroundIndex.Covering(world, next) is not null
                    || TerrainRefusal(world, 0, null, cell, next, static _ => null) is not null || !seen.Add(next)) continue;
                ring.Enqueue(next);
            }
        }
        if (!passing && ring.Count == 0 && seen.All(cell => dead.Contains(cell))) Shuts.AddOrUpdate(npc, now);
        return null;
    }

    /// <summary>Dali se chega longe, ou a uma porta, pela regra do passo deste corpo?</summary>
    internal static bool LeadsOut(WorldState world, Npc npc, CellCoord start, bool jumps)
    {
        bool passing = false;
        return Exit(world, npc, start, jumps, ParkedCars.Of(world, npc, many: true), [], ref passing) is not null;
    }

    private static bool StillOpen(WorldState world, Npc npc, CellCoord start, bool jumps, ParkedCars cars)
    {
        if (!Exits.TryGetValue(npc, out var way) || way[0] != start) return false;
        for (int i = 1; i < way.Length; i++) if (Refused(world, npc, way[i - 1], way[i], jumps, cars) is not null) return false;
        return true;
    }

    private static string? Refused(WorldState world, Npc npc, CellCoord from, CellCoord to, bool jumps, ParkedCars cars) =>
        StepRefusal(world, npc, from, to, cars) is { } refusal && !(jumps && refusal.Contains("cerca do quintal")) ? refusal : null;

    /// <summary>O caminho que leva longe, ou a uma porta; nulo se não há.</summary>
    private static CellCoord[]? Exit(WorldState world, Npc npc, CellCoord start, bool jumps, ParkedCars cars, HashSet<CellCoord> dead, ref bool passing)
    {
        if (dead.Contains(start)) return null;
        int away = Math.Min(FarCells, Math.Max(world.Map.Width, world.Map.Height) / 2);
        var seen = new Dictionary<CellCoord, CellCoord> { [start] = start }; // de onde se chegou a cada uma
        var open = new PriorityQueue<CellCoord, (int Near, int Order)>();
        open.Enqueue(start, (0, 0));
        while (open.TryDequeue(out var cell, out var at))
        {
            if (-at.Near >= away) return Way(cell);
            foreach (var (dx, dy) in Ways)
            {
                var next = new CellCoord(cell.X + dx, cell.Y + dy);
                if (seen.ContainsKey(next) || dead.Contains(next)) continue;
                if (Refused(world, npc, cell, next, jumps, cars) is { } refusal)
                {
                    passing |= refusal is CarThere or Extraordinary.Study.StudySecrets.TurnedBack;
                    continue;
                }
                seen.Add(next, cell);
                if (BuildingGroundIndex.Covering(world, next) is not null) return Way(next); // uma porta
                open.Enqueue(next, (-Math.Max(Math.Abs(next.X - start.X), Math.Abs(next.Y - start.Y)), seen.Count));
            }
        }
        dead.UnionWith(seen.Keys);
        return null;

        CellCoord[] Way(CellCoord end)
        {
            var way = new List<CellCoord> { end };
            while (way[^1] != start) way.Add(seen[way[^1]]);
            way.Reverse();
            return [.. way];
        }
    }
}
