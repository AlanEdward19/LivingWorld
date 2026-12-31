using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

// #1448: a rede de segurança de quem ficou preso na rua. Só roda quando alguém empurra o que o barra, no máximo uma vez por segundo.
public static partial class PlayerGround
{
    private const int FarCells = 64; // de quem anda até tão longe não se diz que está preso
    private static readonly (int Dx, int Dy)[] Ways = [(0, -1), (-1, 0), (1, 0), (0, 1)]; // a diagonal exige os dois cantos abertos: não alcança nada a mais

    /// <summary>Preso num vão da rua de onde não se sai andando, nem por uma porta, nem pulando o que ele pula: o lugar mais perto a que se vai por chão aberto, por cima de uma cerca ou rente a
    /// um carro parado, nunca por dentro nem por trás de uma casa. Nulo se ele não está preso, ou se só casas o cercam.</summary>
    internal static CellCoord? WayOut(WorldState world, Npc npc)
    {
        if (npc.Fine is null || InsideBuilding(world, npc) is not null || FloorOf(npc) != 0 || LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.Aloft(world, npc)) return null;
        var start = PoseOf(world, npc);
        bool jumps = PlayerJump.Clearable(world, npc);
        if (BuildingGroundIndex.Covering(world, start) is not null || LeadsOut(world, npc, start, jumps)) return null;
        var seen = new HashSet<CellCoord> { start };
        var ring = new Queue<CellCoord>([start]);
        while (ring.TryDequeue(out var cell))
        {
            if (cell != start && world.Map.TryGetCell(cell, out var ground) && !ground.HasWater && PlayerCustody.KeepsIn(world, npc, cell) && LeadsOut(world, npc, cell, jumps)) return cell;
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
    internal static bool LeadsOut(WorldState world, Npc npc, CellCoord start, bool jumps)
    {
        int away = Math.Min(FarCells, Math.Max(world.Map.Width, world.Map.Height) / 2);
        var seen = new HashSet<CellCoord> { start };
        var open = new PriorityQueue<CellCoord, (int Near, int Order)>();
        open.Enqueue(start, (0, 0));
        while (open.TryDequeue(out var cell, out var at))
        {
            if (-at.Near >= away) return true;
            foreach (var (dx, dy) in Ways)
            {
                var next = new CellCoord(cell.X + dx, cell.Y + dy);
                if (seen.Contains(next) || StepRefusal(world, npc, cell, next) is { } refusal && !(jumps && refusal.Contains("cerca do quintal"))) continue;
                if (BuildingGroundIndex.Covering(world, next) is not null) return true; // uma porta
                seen.Add(next);
                open.Enqueue(next, (-Math.Max(Math.Abs(next.X - start.X), Math.Abs(next.Y - start.Y)), seen.Count));
            }
        }
        return false;
    }
}
