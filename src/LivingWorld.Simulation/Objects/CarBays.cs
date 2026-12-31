using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1418: a vaga de cada prédio, onde uma pessoa deixaria o carro: encostado ao meio-fio, alinhado à rua, o mais perto da porta que couber, sem tapar soleira, a chegada de uma porta à rua, a esquina nem a vaga
/// de outro prédio, e com a outra metade da rua livre para passar. Função só dos prédios de pé, do traçado das ruas e do dado (<c>Home.haul.curbSearchCells</c>), guardada com a foto dos prédios
/// (<see cref="BuildingGroundIndex"/>): a loja de móveis (<c>Home.build.contractor</c>), onde se carrega o porta-malas, escolhe primeiro, e os outros na ordem em que nasceram, então o novo quase nunca muda a vaga dos outros. Sem rua por perto, vale a regra da frente da porta.</summary>
internal static class CarBays
{
    /// <summary>O meio da vaga e o eixo do comprimento do carro nela.</summary>
    internal readonly record struct Bay(CellCoord At, (int X, int Y) Axis, bool Curb);

    internal sealed class Lot
    {
        public readonly Dictionary<long, Bay> Of = [];
        public int Places; // quantos locais de trabalho havia: um novo pode ser a loja de móveis
        /// <summary>As células que um carro na vaga cobre (menos as soleiras).</summary>
        public readonly HashSet<CellCoord> Cells = [];
        /// <summary>As soleiras: nunca tapadas.</summary>
        public readonly HashSet<CellCoord> Steps = [];
        /// <summary>#1417: as rotas a pé que já deram a volta nas vagas (<see cref="CarWalk"/>).</summary>
        public readonly ConditionalWeakTable<IReadOnlyList<CellCoord>, IReadOnlyList<CellCoord>> Walks = new();
    }

    private const int CornerCells = 1; // tantas células de folga até a esquina e entre dois carros
    private const int PathCells = 12; // até onde a saída de uma porta procura a rua
    private const int NarrowCost = 40, SquareCost = 80; // em décimos de célula: a rua em que o parado aperta quem passa, e o largo

    private static readonly ConditionalWeakTable<object, Lot> Lots = new();

    /// <summary>As vagas com os prédios de agora; nulo sem carro com tamanho no dado, ou com a regra desligada.</summary>
    internal static Lot? Of(WorldState world)
    {
        if (HomeFreight.HaulOf(world) is not { CurbReach: > 0 } haul || HomeFreight.VehicleOf(haul) is not { SizeM: { Count: >= 2 } } || BuildingGroundIndex.Current(world) is not { } cover) return null;
        return Lots.TryGetValue(cover, out var lot) && lot.Places == world.Workplaces.Count ? lot : Made(world, cover, haul.CurbReach);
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
        var lot = new Lot { Places = world.Workplaces.Count };
        var steps = lot.Steps;
        var paths = new HashSet<CellCoord>(); // por onde cada porta chega à rua
        var near = new HashSet<CellCoord>(); // as vagas já dadas, com a folga entre dois carros e o outro lado da rua
        var buildings = new List<(Building Building, CellCoord Step, (int X, int Y) Out, StreetNetwork Net)>();
        long now = world.CurrentDate.TotalHours;
        foreach (var building in world.Buildings)
        {
            if (building.Position is null || building.CompletedAtTick > now || PlayerGround.DoorOf(building) is not { } door) continue;
            var net = world.FindCity(building.City) is { } city ? CityStreets.Of(world, city) : StreetNetwork.Empty;
            (int X, int Y) outward = (door.Doorstep.X - door.Door.X, door.Doorstep.Y - door.Door.Y);
            buildings.Add((building, door.Doorstep, outward, net));
            steps.Add(door.Doorstep);
            for (int i = 0; i <= PathCells; i++)
            {
                var cell = new CellCoord(door.Doorstep.X + outward.X * i, door.Doorstep.Y + outward.Y * i);
                paths.Add(cell);
                if (net.Contains(cell)) break;
            }
        }

        int contractor = world.ObjectCatalog!.Home!.Build.Contractor;
        var shops = world.Workplaces.Where(w => w.LocationType.Id == contractor && w.Building is not null).Select(w => w.Building!.Value).ToHashSet();
        foreach (var (building, step, outward, net) in buildings.OrderBy(b => shops.Contains(b.Building.Id) ? 0 : 1)) // estável: o resto na ordem de antes
        {
            var bay = Curb(world, step, net, reach, paths, near) ?? new Bay(HomeFreight.FrontParkFor(world, step, outward), HomeFreight.FacadeAxis(outward), false);
            lot.Of[building.Id.Value] = bay;
            (int X, int Y) side = (bay.Axis.Y, bay.Axis.X);
            foreach (var cell in HomeFreight.Covered(world, bay.At, bay.Axis, side))
            {
                if (!steps.Contains(cell)) lot.Cells.Add(cell);
                for (int k = -CornerCells; k <= CornerCells; k++)
                {
                    near.Add(new CellCoord(cell.X + bay.Axis.X * k, cell.Y + bay.Axis.Y * k));
                    if (!bay.Curb) continue;
                    for (int j = -2; j <= 2; j++)
                        if (new CellCoord(cell.X + side.X * j, cell.Y + side.Y * j) is var across && net.Contains(across)) near.Add(across); // o carro da frente fecharia a rua
                }
            }
        }

        return lot;
    }

    /// <summary>A vaga no meio-fio mais perto da soleira, ou nula sem rua ao alcance. O empate é pela linha, a coluna e o eixo.</summary>
    private static Bay? Curb(WorldState world, CellCoord step, StreetNetwork net, int reach, HashSet<CellCoord> paths, HashSet<CellCoord> near)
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
                    int cost = far + (wide ? 0 : NarrowCost);
                    if (cost < least) (best, least) = (new Bay(at, axis, true), cost);
                }
            }
        return best;
    }

    /// <summary>O carro cabe em <paramref name="at"/>, na rua e encostado à beira dela, longe da esquina? E sobra rua para outro passar (falso: passa apertado)? Nulo se não cabe.</summary>
    private static bool? Room(WorldState world, CellCoord at, (int X, int Y) axis, StreetNetwork net, HashSet<CellCoord> paths, HashSet<CellCoord> near)
    {
        (int X, int Y) side = (axis.Y, axis.X);
        var cells = HomeFreight.Covered(world, at, axis, side);
        foreach (var cell in cells)
            if (!net.Contains(cell) || paths.Contains(cell) || near.Contains(cell) || !HomeFreight.Free(world, cell)) return null;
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
