using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

// #1019: onde o corpo que vem de cima pode ser posto: chão aberto, seco e de onde se sai a pé. Só roda quando alguém é posto no chão, nunca por tick.
public static partial class PowerMobility
{
    private const double FallAcrossMps = 15; // o mais rápido que uma queda leva o corpo para o lado

    /// <summary>#1448: preso num vão de onde não se sai a pé (na rua, no chão), o ponto livre mais perto; nulo se dali se sai.</summary>
    internal static CellCoord? WayOut(WorldState world, Npc npc)
    {
        if (PlayerGround.InsideBuilding(world, npc) is not null || PlayerGround.FloorOf(npc) != 0 || Aloft(world, npc)) return null;
        var here = PlayerGround.PoseOf(world, npc);
        var ground = new LandingGround(world, here);
        return ground.Closed(here) && ground.Safe(ground.Spot) ? ground.Spot : null;
    }

    /// <summary>O chão em volta de <paramref name="from"/>, para um pouso. Guarda o que já conferiu: um vão fechado se percorre uma vez só.</summary>
    private sealed class LandingGround(WorldState world, CellCoord from)
    {
        // longe o bastante para não ser vão nenhum; num mapa pequeno, o que de qualquer célula dele sempre dá para andar
        private readonly int _away = Math.Min(MaxLandingSearch, Math.Max(world.Map.Width, world.Map.Height) / 2);
        private Dictionary<CellCoord, bool>? _leadsOut;
        private (CellCoord Cell, bool Safe)? _nearest;

        /// <summary>A célula em que o corpo pousa: a própria, se serve, ou a que serve mais perto (empate: menor Y, depois menor X). Se nenhuma serve
        /// ao alcance da busca, a de chão aberto mais perto; sem nem isso, a própria.</summary>
        public CellCoord Spot => Found.Cell;

        private (CellCoord Cell, bool Safe) Found => _nearest ??= Nearest(Safe) is { } safe ? (safe, true) : (Nearest(cell => OpenGround(world, cell)) ?? from, false);

        /// <summary>Pousar ali é seguro?</summary>
        public bool Safe(CellCoord cell) => world.Map.TryGetCell(cell, out var ground) && !ground.HasWater && OpenGround(world, cell) && LeadsOut(cell);

        /// <summary>É um vão fechado: chão aberto de onde não se sai a pé?</summary>
        public bool Closed(CellCoord cell) => OpenGround(world, cell) && !LeadsOut(cell);

        /// <summary>O corpo pode ser posto ali? Seguro ou, se nada em volta é, qualquer chão aberto.</summary>
        public bool Fits(CellCoord cell) => Safe(cell) || OpenGround(world, cell) && !Found.Safe;

        /// <summary>Dali se vai a pé para longe, pela regra do passo do corpo (<see cref="PlayerGround.TerrainRefusal"/>)? A água se vadeia. Por dentro
        /// das casas não se passa: elas têm uma porta só. No aberto basta uma reta; senão procura, sempre pela célula mais afastada.</summary>
        private bool LeadsOut(CellCoord start)
        {
            if (_leadsOut is not null && _leadsOut.TryGetValue(start, out bool known)) return known;
            foreach (var (dx, dy) in Ways)
            {
                var cell = start;
                int walked = 0;
                while (walked < _away && Steps(cell, new CellCoord(cell.X + dx, cell.Y + dy))) (cell, walked) = (new CellCoord(cell.X + dx, cell.Y + dy), walked + 1);
                if (walked == _away) return true;
            }
            _leadsOut ??= [];
            var seen = new HashSet<CellCoord> { start };
            var open = new PriorityQueue<CellCoord, int>();
            open.Enqueue(start, 0);
            bool leads = false;
            while (!leads && open.TryDequeue(out var cell, out int near))
            {
                if (leads = -near >= _away) break;
                foreach (var (dx, dy) in Ways)
                {
                    var next = new CellCoord(cell.X + dx, cell.Y + dy);
                    if (seen.Contains(next) || !Steps(cell, next)) continue;
                    if (leads = _leadsOut.TryGetValue(next, out bool out_) && out_) break;
                    seen.Add(next);
                    open.Enqueue(next, -Math.Max(Math.Abs(next.X - start.X), Math.Abs(next.Y - start.Y)));
                }
            }
            foreach (var cell in seen) _leadsOut[cell] = leads;
            return leads;
        }

        private static readonly (int Dx, int Dy)[] Ways = [(0, -1), (-1, 0), (1, 0), (0, 1)]; // a diagonal exige os dois cantos abertos: não alcança nada a mais

        /// <summary>O passo de uma célula da rua à vizinha, também na rua.</summary>
        private bool Steps(CellCoord cell, CellCoord next) =>
            BuildingGroundIndex.Covering(world, next) is null && PlayerGround.TerrainRefusal(world, 0, null, cell, next, static _ => null) is null;

        private CellCoord? Nearest(Func<CellCoord, bool> serves)
        {
            if (serves(from)) return from;
            for (int radius = 1; radius <= MaxLandingSearch; radius++)
            {
                CellCoord? best = null;
                long bestDistance = long.MaxValue;
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx += Math.Abs(dy) == radius ? 1 : 2 * radius)
                    {
                        if ((long)dx * dx + (long)dy * dy is var d && d >= bestDistance) continue;
                        var cell = new CellCoord(from.X + dx, from.Y + dy);
                        if (serves(cell)) (best, bestDistance) = (cell, d);
                    }
                if (best is { } found) return found;
            }
            return null;
        }
    }

    /// <summary>Cai de onde está até onde pode ser posto: em arco ou, sem arco que passe, já por cima do lugar.</summary>
    private static void Drop(WorldState world, TickContext ctx, Npc npc, PowerAir air, LandingGround ground)
    {
        if (Fall(world, npc, air, ground) is { } fall)
        {
            Begin(world, ctx, npc, fall);
            return;
        }
        Place(world, ctx, npc, ground.Spot, null);
        Turn(world, ctx, npc, air with { Kind = PowerAir.Flight, AnchorBuilding = null, ToX = 0, ToY = 0 }, 0, 0);
    }

    /// <summary>Quem já desce até o chão não passa para cima da água nem de um vão fechado: pousaria ali.</summary>
    private static bool DriftsOffLanding(WorldState world, (double X, double Y) from, (double X, double Y) to)
    {
        var here = new CellCoord((int)Math.Floor(from.X), (int)Math.Floor(from.Y));
        var there = new CellCoord((int)Math.Floor(to.X), (int)Math.Floor(to.Y));
        if (here == there || !OpenGround(world, there)) return false;
        var ground = new LandingGround(world, here);
        return !ground.Safe(there) && ground.Safe(here);
    }
}
