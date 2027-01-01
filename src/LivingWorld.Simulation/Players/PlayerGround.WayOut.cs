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
        if (Exit(world, npc, start, jumps, cars) is { } exit)
        {
            Exits.AddOrUpdate(npc, exit);
            return null;
        }
        var seen = new HashSet<CellCoord> { start };
        var ring = new Queue<CellCoord>([start]);
        while (ring.TryDequeue(out var cell))
        {
            if (cell != start && world.Map.TryGetCell(cell, out var ground) && !ground.HasWater && PlayerCustody.KeepsIn(world, npc, cell) && !Extraordinary.Study.StudySecrets.Hidden(world, npc, cell) && Exit(world, npc, cell, jumps, cars) is not null) return cell;
            foreach (var (dx, dy) in Ways)
            {
                var next = new CellCoord(cell.X + dx, cell.Y + dy);
                if (Math.Max(Math.Abs(next.X - start.X), Math.Abs(next.Y - start.Y)) > FarCells || BuildingGroundIndex.Covering(world, next) is not null
                    || TerrainRefusal(world, 0, null, cell, next, static _ => null) is not null || !seen.Add(next)) continue;
                ring.Enqueue(next);
            }
        }
        return null;
    }

    /// <summary>Dali se chega longe, ou a uma porta, pela regra do passo deste corpo?</summary>
    internal static bool LeadsOut(WorldState world, Npc npc, CellCoord start, bool jumps) => Exit(world, npc, start, jumps, ParkedCars.Of(world, npc, many: true)) is not null;

    private static bool StillOpen(WorldState world, Npc npc, CellCoord start, bool jumps, ParkedCars cars)
    {
        if (!Exits.TryGetValue(npc, out var way) || way[0] != start) return false;
        for (int i = 1; i < way.Length; i++) if (!Passes(world, npc, way[i - 1], way[i], jumps, cars)) return false;
        return true;
    }

    private static bool Passes(WorldState world, Npc npc, CellCoord from, CellCoord to, bool jumps, ParkedCars cars) =>
        StepRefusal(world, npc, from, to, cars) is not { } refusal || jumps && refusal.Contains("cerca do quintal");

    /// <summary>O caminho que leva longe, ou a uma porta; nulo se não há.</summary>
    private static CellCoord[]? Exit(WorldState world, Npc npc, CellCoord start, bool jumps, ParkedCars cars)
    {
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
                if (seen.ContainsKey(next) || !Passes(world, npc, cell, next, jumps, cars)) continue;
                seen.Add(next, cell);
                if (BuildingGroundIndex.Covering(world, next) is not null) return Way(next); // uma porta
                open.Enqueue(next, (-Math.Max(Math.Abs(next.X - start.X), Math.Abs(next.Y - start.Y)), seen.Count));
            }
        }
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
