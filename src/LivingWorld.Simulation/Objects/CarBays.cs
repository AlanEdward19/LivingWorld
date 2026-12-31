using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1418: a vaga de cada prédio, onde uma pessoa deixaria o carro: encostado ao meio-fio, alinhado à rua, o mais perto da porta que couber, sem tapar soleira, a chegada de uma porta à rua, a esquina nem a vaga
/// de outro prédio, e com a outra metade da rua livre para passar. Função só dos prédios de pé, do traçado das ruas e do dado (<c>Home.haul.curbSearchCells</c>), guardada com a foto dos prédios
/// (<see cref="BuildingGroundIndex"/>): a loja de móveis (<c>Home.build.contractor</c>), onde se carrega o porta-malas, escolhe primeiro, depois as casas, que têm carro, e por fim os outros locais de trabalho, cada grupo na ordem em que nasceu, então o novo quase nunca muda a vaga dos outros. Sem rua por perto, vale a regra da frente da porta.</summary>
internal static class CarBays
{
    /// <summary>O meio da vaga e o eixo do comprimento do carro nela.</summary>
    internal readonly record struct Bay(CellCoord At, (int X, int Y) Axis, bool Curb);

    internal sealed class Lot
    {
        public readonly Dictionary<long, Bay> Of = [];
        public int Places; // quantos locais de trabalho havia: um novo pode ser a loja de móveis
        public long Tick; // de quando são os quintais lidos: eles se refazem na virada do mês, e não com os prédios
        public ulong Yards;
        /// <summary>As células que um carro na vaga cobre (menos as soleiras).</summary>
        public readonly HashSet<CellCoord> Cells = [];
        /// <summary>As soleiras: nunca tapadas.</summary>
        public readonly HashSet<CellCoord> Steps = [];
        /// <summary>#1417: as rotas a pé que já deram a volta nas vagas (<see cref="CarWalk"/>).</summary>
        public readonly ConditionalWeakTable<IReadOnlyList<CellCoord>, IReadOnlyList<CellCoord>> Walks = new();
    }

    private const int CornerCells = 1; // tantas células de folga até a esquina e entre dois carros
    private const int TurnCells = 4; // tantas células adiante, do outro lado da rua, em que outro carro parado obriga a manobrar
    private const int PathCells = 16; // até onde a saída de uma porta procura a rua
    private const int NarrowCost = 40, SquareCost = 80, FacingCost = 20; // em décimos de célula: a rua em que o parado aperta quem passa, o largo, e quase em frente a outra vaga

    private static readonly ConditionalWeakTable<object, Lot> Lots = new();

    /// <summary>As vagas com os prédios de agora; nulo sem carro com tamanho no dado, ou com a regra desligada.</summary>
    internal static Lot? Of(WorldState world)
    {
        if (HomeFreight.HaulOf(world) is not { CurbReach: > 0 } haul || HomeFreight.VehicleOf(haul) is not { SizeM: { Count: >= 2 } } || BuildingGroundIndex.Current(world) is not { } cover) return null;
        return Lots.TryGetValue(cover, out var lot) && lot.Places == world.Workplaces.Count && SameYards(world, lot) ? lot : Made(world, cover, haul.CurbReach);
    }

    /// <summary>Os quintais são os que as vagas leram? Sem isto a vaga dependeria de quando alguém perguntou por ela, e o save aberto daria outra.</summary>
    private static bool SameYards(WorldState world, Lot lot)
    {
        long tick = world.Ground?.ObstacleTick ?? 0;
        if (lot.Tick == tick) return true;
        if (lot.Yards != StreetRoutes.YardStampOf(world)) return false;
        lot.Tick = tick;
        return true;
    }

    private static Lot Made(WorldState world, object cover, int reach)
    {
        var lot = Build(world, reach);
        Lots.AddOrUpdate(cover, lot);
        return lot;
    }

    internal static Bay? For(WorldState world, Building building) => Of(world) is { } lot && lot.Of.TryGetValue(building.Id.Value, out var bay) ? bay : null;

    /// <summary>O carro que alguém deixa em <paramref name="at"/>, fora da vaga de casa: alinhado à vaga dali ou, no meio do caminho, à rua.</summary>
    internal static CarSpot SpotAt(WorldState world, Building home, CellCoord at)
    {
        if (Of(world) is not { } lot) return new CarSpot(at.X, at.Y);
        foreach (var bay in lot.Of.Values)
            if (bay.At == at) return new CarSpot(at.X, at.Y, bay.Axis.Y != 0);
        var net = world.FindCity(home.City) is { } city ? CityStreets.Of(world, city) : StreetNetwork.Empty;
        int Run(int dx, int dy)
        {
            int n = 0;
            while (n < 8 && net.Contains(new CellCoord(at.X + dx * (n + 1), at.Y + dy * (n + 1)))) n++;
            return n;
        }
        return net.Contains(at) ? new CarSpot(at.X, at.Y, Run(0, 1) + Run(0, -1) > Run(1, 0) + Run(-1, 0)) : new CarSpot(at.X, at.Y);
    }

    private static Lot Build(WorldState world, int reach)
    {
        var lot = new Lot { Places = world.Workplaces.Count, Tick = world.Ground?.ObstacleTick ?? 0, Yards = StreetRoutes.YardStampOf(world) };
        var steps = lot.Steps;
        var paths = new HashSet<CellCoord>(); // por onde cada porta e cada portão de quintal chega à rua
        var near = new HashSet<CellCoord>(); // as vagas já dadas, com a folga entre dois carros e o outro lado da rua
        var facing = new HashSet<CellCoord>(); // do outro lado da rua, logo adiante de uma vaga: a pé se passa entre os dois, de carro só com manobra
        var buildings = new List<(Building Building, CellCoord Step, (int X, int Y) Out, StreetNetwork Net)>();
        long now = world.CurrentDate.TotalHours;
        foreach (var building in world.Buildings)
        {
            if (building.Position is null || building.CompletedAtTick > now || PlayerGround.DoorOf(building) is not { } door) continue;
            var net = world.FindCity(building.City) is { } city ? CityStreets.Of(world, city) : StreetNetwork.Empty;
            (int X, int Y) outward = (door.Doorstep.X - door.Door.X, door.Doorstep.Y - door.Door.Y);
            buildings.Add((building, door.Doorstep, outward, net));
            steps.Add(door.Doorstep);
            WayOut(world, door.Doorstep, outward, net, paths);
            foreach (var gate in StreetRoutes.GatesOf(world, building.Id.Value)) paths.Add(gate.To); // nem o portão do quintal
        }

        int contractor = world.ObjectCatalog!.Home!.Build.Contractor;
        var shops = world.Workplaces.Where(w => w.LocationType.Id == contractor && w.Building is not null).Select(w => w.Building!.Value).ToHashSet();
        var works = world.Workplaces.Where(w => w.Building is not null).Select(w => w.Building!.Value).ToHashSet();
        foreach (var (building, step, outward, net) in buildings.OrderBy(b => shops.Contains(b.Building.Id) ? 0 : works.Contains(b.Building.Id) ? 2 : 1)) // estável: em cada grupo, a ordem de antes
        {
            var bay = Curb(world, step, net, reach, paths, near, facing) ?? new Bay(HomeFreight.FrontParkFor(world, step, outward), HomeFreight.FacadeAxis(outward), false);
            lot.Of[building.Id.Value] = bay;
            (int X, int Y) side = (bay.Axis.Y, bay.Axis.X);
            foreach (var cell in HomeFreight.Covered(world, bay.At, bay.Axis, side))
            {
                if (!steps.Contains(cell)) lot.Cells.Add(cell);
                for (int k = -TurnCells; k <= TurnCells; k++)
                    for (int j = -2; j <= 2; j++)
                    {
                        var across = new CellCoord(cell.X + bay.Axis.X * k + side.X * j, cell.Y + bay.Axis.Y * k + side.Y * j);
                        bool close = Math.Abs(k) <= (Math.Abs(j) == 2 ? 0 : CornerCells); // com uma célula livre no meio, em diagonal se passa a pé
                        if (close && j == 0) near.Add(across);
                        else if (net.Contains(across)) (close ? near : facing).Add(across); // o carro da frente, ou em diagonal, fecharia a rua
                    }
            }
        }

        return lot;
    }

    /// <summary>Por onde se vai da soleira à rua a pé, a volta nos prédios, quintais e cercas incluída, até a primeira célula dela: essas células nenhuma vaga tapa. Primeiro a saída reta, e senão a mais curta.</summary>
    private static void WayOut(WorldState world, CellCoord step, (int X, int Y) outward, StreetNetwork net, HashSet<CellCoord> paths)
    {
        var line = new List<CellCoord>();
        for (int i = 0; i <= PathCells; i++)
        {
            var cell = new CellCoord(step.X + outward.X * i, step.Y + outward.Y * i);
            if (i > 0 && !Open(line[^1], cell)) break;
            line.Add(cell);
            if (!net.Contains(cell)) continue;
            paths.UnionWith(line);
            return;
        }

        var back = new Dictionary<CellCoord, CellCoord> { [step] = step };
        var queue = new Queue<CellCoord>([step]);
        while (queue.TryDequeue(out var at))
        {
            if (net.Contains(at))
            {
                for (var c = at; ; c = back[c])
                {
                    paths.Add(c);
                    if (c == step) return;
                }
            }

            foreach (var (dx, dy) in new[] { (outward.X, outward.Y), (outward.Y, outward.X), (-outward.Y, -outward.X), (-outward.X, -outward.Y) })
                if (new CellCoord(at.X + dx, at.Y + dy) is var next && Math.Max(Math.Abs(next.X - step.X), Math.Abs(next.Y - step.Y)) <= PathCells && !back.ContainsKey(next) && Open(at, next))
                {
                    back[next] = at;
                    queue.Enqueue(next);
                }
        }

        paths.Add(step);

        bool Open(CellCoord from, CellCoord to) => HomeFreight.Free(world, to) && StreetRoutes.YardOwnerAt(world, to) is null && !StreetRoutes.FenceBetween(world, from, to);
    }

    /// <summary>A vaga no meio-fio mais perto da soleira, ou nula sem rua ao alcance. O empate é pela linha, a coluna e o eixo.</summary>
    private static Bay? Curb(WorldState world, CellCoord step, StreetNetwork net, int reach, HashSet<CellCoord> paths, HashSet<CellCoord> near, HashSet<CellCoord> facing)
    {
        if (net.Count == 0) return null;
        Bay? best = null;
        int least = int.MaxValue;
        for (int dy = -reach; dy <= reach; dy++)
            for (int dx = -reach; dx <= reach; dx++)
            {
                var at = new CellCoord(step.X + dx, step.Y + dy);
                int far = 10 * Math.Max(Math.Abs(dx), Math.Abs(dy)) + 4 * Math.Min(Math.Abs(dx), Math.Abs(dy));
                if (far >= least || !net.Contains(at)) continue;
                if (net.InSquare(net.IndexOf(at))) far += SquareCost;
                for (int a = 0; a < 2; a++)
                {
                    (int X, int Y) axis = a == 0 ? (1, 0) : (0, 1);
                    if (Room(world, at, axis, net, paths, near) is not { } wide) continue;
                    int cost = far + (wide ? 0 : NarrowCost) + (Shuts(world, at, axis, net) ? SquareCost : 0) + (facing.Contains(at) ? FacingCost : 0);
                    if (cost < least) (best, least) = (new Bay(at, axis, true), cost);
                }
            }
        return best;
    }

    /// <summary>Há chão livre atrás do carro, na beira da rua, que só sai para ela por trás dele (a boca de um vão entre dois prédios ou quintais)?</summary>
    private static bool Shuts(WorldState world, CellCoord at, (int X, int Y) axis, StreetNetwork net)
    {
        for (int s = -1; s <= 1; s += 2)
        {
            int open = 0;
            for (int i = -1; i <= 1; i++) if (Ground(i, s)) open++;
            if (open > 0 && !(Ground(-1, s) && Ground(-2, s)) && !(Ground(1, s) && Ground(2, s))) return true;
        }
        return false;

        bool Ground(int i, int s) => new CellCoord(at.X + axis.X * i + axis.Y * s, at.Y + axis.Y * i + axis.X * s) is var cell
            && !net.Contains(cell) && HomeFreight.Free(world, cell) && StreetRoutes.YardOwnerAt(world, cell) is null;
    }

    /// <summary>O carro cabe em <paramref name="at"/>, na rua e encostado à beira dela, longe da esquina? E sobra rua para outro passar (falso: passa apertado)? Nulo se não cabe.</summary>
    private static bool? Room(WorldState world, CellCoord at, (int X, int Y) axis, StreetNetwork net, HashSet<CellCoord> paths, HashSet<CellCoord> near)
    {
        (int X, int Y) side = (axis.Y, axis.X);
        var cells = HomeFreight.Covered(world, at, axis, side);
        foreach (var cell in cells)
            if (!net.Contains(cell) || paths.Contains(cell) || near.Contains(cell) || world.Mines?.Keeps(cell) == true || !HomeFreight.Free(world, cell)) return null; // #308: nem sobre o poço ou o chão do monte da mina
        int along = 0;
        foreach (var cell in cells) along = Math.Max(along, Math.Abs((cell.X - at.X) * axis.X + (cell.Y - at.Y) * axis.Y));
        for (int s = -1; s <= 1; s += 2)
        {
            bool edge = true;
            for (int i = -along - CornerCells; edge && i <= along + CornerCells; i++)
            {
                var own = new CellCoord(at.X + axis.X * i, at.Y + axis.Y * i);
                edge = net.Contains(own) && !net.Contains(new CellCoord(own.X + side.X * s, own.Y + side.Y * s));
            }
            if (!edge) continue;
            bool wide = true;
            for (int i = -along; wide && i <= along; i++)
                for (int j = 1; wide && j <= 2; j++)
                    wide = net.Contains(new CellCoord(at.X + axis.X * i - side.X * s * j, at.Y + axis.Y * i - side.Y * s * j));
            return wide;
        }
        return null;
    }
}
