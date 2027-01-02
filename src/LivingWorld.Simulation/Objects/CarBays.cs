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
        public long Version; // #1426: a vaga é do tamanho do veículo de cada casa
        public ulong Models;
        public LandStamp Land;
        public ulong Outside; // #1585: os prédios vistos de fora (OutsideOf)
        public long AtMs = -1, People; // de quando é a conta da gente de cada cidade, e quanta era
        /// <summary>As células que um carro na vaga cobre (menos as soleiras).</summary>
        public readonly HashSet<CellCoord> Cells = [];
        /// <summary>As soleiras: nunca tapadas.</summary>
        public readonly HashSet<CellCoord> Steps = [];
        /// <summary>#1417: as rotas a pé que já deram a volta nas vagas (<see cref="CarWalk"/>).</summary>
        public readonly ConditionalWeakTable<IReadOnlyList<CellCoord>, IReadOnlyList<CellCoord>> Walks = new();
        /// <summary>#1426: o chão visto por cada tamanho de veículo, feito na primeira pergunta dele.</summary>
        private readonly Dictionary<CarGround.Body, Fit> _fits = [];
        public Func<CarGround.Body, CarGround> Ground = null!;
        private readonly Dictionary<CellCoord, int> _at = [];
        private readonly SortedDictionary<int, (Bay Bay, CarGround.Body Body)> _parked = [];
        private int _next;
        public readonly Dictionary<long, bool> Leaves = [];
        private readonly Dictionary<CellCoord, int[]> _away = []; // #1369: as distâncias até as saídas de cada cidade, pela primeira delas
        public int[] Away(WorldState world, CarGround.Body body, CellCoord[] exits) => _away.TryGetValue(exits[0], out var away) ? away : _away[exits[0]] = CarRoad.Away(world, FitOf(body).Ground, exits);
        public int BayAt(CellCoord at) => _at.TryGetValue(at, out int bay) ? bay : -1;
        public Fit FitOf(CarGround.Body body)
        {
            if (_fits.TryGetValue(body, out var fit)) return fit;
            _fits[body] = fit = new Fit(Ground(body));
            foreach (var (id, (bay, other)) in _parked) fit.Ground.Park(bay.At, bay.Axis, id, other);
            return fit;
        }
        public void Park(Bay bay, CarGround.Body body)
        {
            _at.TryAdd(bay.At, _next++);
            int id = _at[bay.At];
            if (!_parked.TryAdd(id, (bay, body))) return; // duas casas sem vaga própria no mesmo ponto
            foreach (var fit in _fits.Values) { fit.Ground.Park(bay.At, bay.Axis, id, body); fit.Forget(); }
        }
        public void Leave(Bay bay)
        {
            if (!_at.Remove(bay.At, out int gone) || !_parked.Remove(gone, out var was)) return;
            foreach (var fit in _fits.Values) { fit.Ground.Leave(was.Bay.At, was.Bay.Axis, gone, was.Body); fit.Forget(); }
        }
    }

    /// <summary>#1432: o chão em que um veículo deste tamanho cabe, com um carro em cada vaga, e o que já se conferiu nele (<see cref="CarRoad"/>).</summary>
    internal sealed class Fit(CarGround ground)
    {
        public readonly CarGround Ground = ground;
        public short[]?[] Room = []; // por fileira: o carro de vaga em que a manobra esbarra, mais 3; 0: ainda não olhada
        public uint[]?[] Known = []; // por fileira: um bit por manobra já olhada e, 16 acima, um por manobra que cabe entre o que não sai do lugar
        public CarGround.Foot[]?[] Feet = []; // as células que cada manobra toca
        public readonly Dictionary<CellCoord, HashSet<int>> WaysOut = []; // #1585: por saída do mapa, os pontos de onde já se sabe que um carro sai
        public int Checks; // quantas manobras foram conferidas canto por canto
        /// <summary>Mudou uma vaga: em que carro cada manobra esbarra se olha de novo.</summary>
        public void Forget()
        {
            foreach (var row in Room) if (row is not null) Array.Clear(row);
            WaysOut.Clear();
        }
    }

    private const int CornerCells = 1; // tantas células de folga até a esquina e entre dois carros
    private const int TurnCells = 4; // tantas células adiante, do outro lado da rua, em que outro carro parado obriga a manobrar
    private const int PathCells = 16; // até onde a saída de uma porta procura a rua
    private static readonly HashSet<CellCoord> None = [];
    private const int BaysTried = 60; // quantas vagas a casa sem saída experimenta
    private const int VergeCost = 15; // o mesmo, para a beira de terra ao lado da rua
    private const int NarrowCost = 40, SquareCost = 80, FacingCost = 20; // em décimos de célula: a rua em que o parado aperta quem passa, o largo, e quase em frente a outra vaga

    private static readonly ConditionalWeakTable<object, Lot> Lots = new();
    private static readonly ConditionalWeakTable<WorldState, Lot> Latest = new();

    /// <summary>As vagas com os prédios de agora; nulo sem carro com tamanho no dado, ou com a regra desligada.</summary>
    internal static Lot? Of(WorldState world)
    {
        if (HomeFreight.HaulOf(world) is not { CurbReach: > 0 } haul || HomeFreight.VehicleOf(haul) is not { SizeM: { Count: >= 2 } } || BuildingGroundIndex.Current(world) is not { } cover) return null;
        if (Lots.TryGetValue(cover, out var lot)) return Holds(lot) ? lot : Made(world, cover, haul.CurbReach);
        if (!Latest.TryGetValue(world, out var last) || !Holds(last) || last.Outside != OutsideOf(world)) return Made(world, cover, haul.CurbReach);
        Lots.AddOrUpdate(cover, last); // #1585: a foto dos prédios é outra, e por fora eles são os mesmos: o morador mexeu dentro de casa
        return last;

        bool Holds(Lot lot) => lot.Places == world.Workplaces.Count && SameYards(world, lot) && SameModels(world, lot) && SameLand(world, lot);
    }

    /// <summary>#1585: tudo o que as vagas leem dos prédios: quais estão de pé, onde, a porta, as células do chão e a caixa da planta (a árvore ao lado dela).</summary>
    private static ulong OutsideOf(WorldState world)
    {
        ulong stamp = 0;
        long now = world.CurrentDate.TotalHours;
        foreach (var building in world.Buildings)
        {
            if (building.Position is not { } at) continue;
            Mix(building.Id.Value);
            Mix(((long)at.X << 32) ^ (uint)at.Y);
            Mix(((long)building.City.GetHashCode() << 32) ^ (long)(building.Orientation ?? -1) << 8 ^ (building.CroftCells is { } croft ? croft + 1L : 0));
            Mix(building.Shape is { } shape ? ((long)shape.Width << 32) ^ shape.Depth ^ ((long)(shape.Plan is { } plan ? RuntimeHelpers.GetHashCode(plan) : 0) << 6) : 0);
            if (building.CompletedAtTick > now) continue;
            var (door, facing) = BuildingLayoutCache.DoorOf(building);
            Mix(((long)door.X << 32) ^ (uint)door.Y);
            Mix(((long)facing.X << 32) ^ (uint)facing.Y);
            foreach (var cell in BuildingLayoutCache.Of(building).GroundCells) Mix(((long)cell.X << 32) ^ (uint)cell.Y);
        }
        return stamp;

        void Mix(long value) => stamp = LivingWorld.Domain.Cities.Spatial.StableHash.Mix(unchecked((long)stamp) ^ value);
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

    /// <summary>#1426: cada casa ainda tem o modelo que as vagas leram?</summary>
    private static bool SameModels(WorldState world, Lot lot)
    {
        long version = Building.VehicleVersion;
        if (lot.Version == version) return true;
        if (lot.Models != ModelStamp(world)) return false;
        lot.Version = version;
        return true;
    }

    private static ulong ModelStamp(WorldState world)
    {
        ulong stamp = 0;
        foreach (var home in world.Buildings)
        {
            if (home.Vehicle is not { } own) continue;
            stamp = LivingWorld.Domain.Cities.Spatial.StableHash.Mix(unchecked((long)stamp) ^ home.Id.Value);
            foreach (char c in own.Model) stamp = LivingWorld.Domain.Cities.Spatial.StableHash.Mix(unchecked((long)stamp) ^ c);
        }
        return stamp;
    }

    /// <summary>O que muda o chão do carro sem mudar prédio nenhum: o calçamento (a obra de rua, o desgaste), os poços, a mina e até onde vai a cidade (nela não há árvore).</summary>
    internal readonly record struct LandStamp(long Paved, long Wells, long Mines, int Towns);

    private static bool SameLand(WorldState world, Lot lot)
    {
        long ms = world.CurrentDate.TotalMilliseconds;
        int towns = lot.Land.Towns;
        if (lot.AtMs != ms)
        {
            long people = PeopleOf(world);
            if (people != lot.People) towns = TownsOf(world);
            if (towns == lot.Land.Towns) (lot.AtMs, lot.People) = (ms, people);
        }
        return lot.Land == LandOf(world, towns);
    }

    private static LandStamp LandOf(WorldState world, int towns) =>
        new(world.Ground?.PavedStamp ?? 0, world.Ground is { } ground ? ground.WellVersion * 31 + ground.Wells?.Count ?? 0 : 0, world.Mines is null ? 0 : Economy.Mining.MineSpoil.ShapeOf(world), towns);

    private static long PeopleOf(WorldState world)
    {
        long sum = 17;
        foreach (var city in world.ActiveCities()) sum = unchecked(sum * 1_000_003 + Cities.Queries.CityPopulationQuery.Population(world, city.Id));
        return sum;
    }

    private static int TownsOf(WorldState world)
    {
        int sum = 17;
        foreach (var city in world.ActiveCities()) sum = unchecked(sum * 31 + CityOccupancy.ResolveGrownBounds(world, city, Cities.Queries.CityPopulationQuery.Population(world, city.Id)).Bounds.GetHashCode());
        return sum;
    }

    private static Lot Made(WorldState world, object cover, int reach)
    {
        var lot = Build(world, reach);
        Lots.AddOrUpdate(cover, lot);
        Latest.AddOrUpdate(world, lot);
        return lot;
    }

    /// <summary>As vagas de agora, feitas do zero (só os testes: as guardadas têm de ser estas).</summary>
    internal static Lot Anew(WorldState world) => Build(world, HomeFreight.HaulOf(world)!.CurbReach);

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
        var lot = new Lot { Places = world.Workplaces.Count, Tick = world.Ground?.ObstacleTick ?? 0, Yards = StreetRoutes.YardStampOf(world), Version = Building.VehicleVersion, Models = ModelStamp(world), Land = LandOf(world, TownsOf(world)), Outside = OutsideOf(world), AtMs = world.CurrentDate.TotalMilliseconds, People = PeopleOf(world) };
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

        CarGround.Land? land = null;
        StreetNetwork[] nets = [.. buildings.Select(b => b.Net).Distinct()]; // #1585: uma por cidade, e não uma por prédio
        bool Streets(CellCoord cell)
        {
            foreach (var net in nets) if (net.Contains(cell)) return true;
            return false;
        }
        lot.Ground = body => new CarGround(world, body, land ??= new CarGround.Land(world, buildings.Select(b => PlayerGround.DoorOf(b.Building)!.Value), Streets));
        int contractor = world.ObjectCatalog!.Home!.Build.Contractor;
        var shops = world.Workplaces.Where(w => w.LocationType.Id == contractor && w.Building is not null).Select(w => w.Building!.Value).ToHashSet();
        var works = world.Workplaces.Where(w => w.Building is not null).Select(w => w.Building!.Value).ToHashSet();
        foreach (var (building, step, outward, net) in buildings.OrderBy(b => shops.Contains(b.Building.Id) ? 0 : works.Contains(b.Building.Id) ? 2 : 1)) // estável: em cada grupo, a ordem de antes
        {
            var body = CarGround.BodyOf(world, building)!.Value;
            var bay = Curb(world, building, step, net, lot.FitOf(body).Ground, reach, paths, near, facing).Select(b => (Bay?)b).FirstOrDefault() ?? new Bay(HomeFreight.FrontParkFor(world, step, outward, building), HomeFreight.FacadeAxis(outward), false);
            lot.Of[building.Id.Value] = bay;
            lot.Park(bay, body);
            Around(building, bay, net);
        }

        // #1432: a casa de cuja vaga o carro não sai (a rua estreita que outro parado fecha) procura outra, a mais perto de que ele saia
        foreach (var (building, step, _, net) in buildings)
        {
            var body = CarGround.BodyOf(world, building)!.Value;
            if (works.Contains(building.Id) || CarRoad.Exits(net, world.Map.Width, world.Map.Height) is not { Length: > 0 } exits || Out(lot.Of[building.Id.Value])) continue;
            var old = lot.Of[building.Id.Value];
            lot.Leave(old);
            near.Clear();
            facing.Clear();
            foreach (var (other, _, _, streets) in buildings) if (other != building) Around(other, lot.Of[other.Id.Value], streets);
            int series = CarRoad.Series;
            var bay = Curb(world, building, step, net, lot.FitOf(body).Ground, reach, paths, near, facing).Take(BaysTried).Where(b => b != old && Out(b, series)).Select(b => (Bay?)b).FirstOrDefault() ?? old;
            lot.Of[building.Id.Value] = bay;
            lot.Park(bay, body);

            bool Out(Bay from, int since = int.MaxValue) => CarRoad.Find(world, net, lot, body, from.At, from.Axis, exits, null, None, since, away: lot.Away(world, body, exits)) is not null;
        }

        foreach (var (building, _, _, _) in buildings)
        {
            var bay = lot.Of[building.Id.Value];
            foreach (var cell in HomeFreight.Covered(world, bay.At, bay.Axis, (bay.Axis.Y, bay.Axis.X), building))
                if (!steps.Contains(cell)) lot.Cells.Add(cell);
        }
        return lot;

        void Around(Building home, Bay bay, StreetNetwork net) // a folga em volta de uma vaga dada
        {
            (int X, int Y) side = (bay.Axis.Y, bay.Axis.X);
            foreach (var cell in HomeFreight.Covered(world, bay.At, bay.Axis, side, home))
                for (int k = -TurnCells; k <= TurnCells; k++)
                    for (int j = -2; j <= 2; j++)
                    {
                        var across = new CellCoord(cell.X + bay.Axis.X * k + side.X * j, cell.Y + bay.Axis.Y * k + side.Y * j);
                        bool close = Math.Abs(k) <= (Math.Abs(j) == 2 ? 0 : CornerCells); // com uma célula livre no meio, em diagonal se passa a pé
                        if (close && Math.Abs(j) <= 1) near.Add(across); // na rua ou na beira de terra: um na grama e outro no calçamento, na diagonal, ficavam de para-choque colado
                        else if (net.Contains(across)) (close ? near : facing).Add(across); // o carro da frente, ou em diagonal, fecharia a rua
                    }
        }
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

    /// <summary>As vagas em que o carro cabe, no meio-fio ou rente à rua, da melhor para a pior (a mais perto da soleira). O empate é pela linha, a coluna e o eixo.</summary>
    private static IEnumerable<Bay> Curb(WorldState world, Building home, CellCoord step, StreetNetwork net, CarGround ground, int reach, HashSet<CellCoord> paths, HashSet<CellCoord> near, HashSet<CellCoord> facing)
    {
        if (net.Count == 0) return [];
        var found = new List<(Bay Bay, int Cost)>();
        var (lying, standing) = (HomeFreight.Covered(world, default, (1, 0), (0, 1), home), HomeFreight.Covered(world, default, (0, 1), (1, 0), home)); // #1585: as células do carro, uma conta por prédio
        for (int dy = -reach; dy <= reach; dy++)
            for (int dx = -reach; dx <= reach; dx++)
            {
                var at = new CellCoord(step.X + dx, step.Y + dy);
                int far = 10 * Math.Max(Math.Abs(dx), Math.Abs(dy)) + 4 * Math.Min(Math.Abs(dx), Math.Abs(dy));
                bool street = net.Contains(at);
                if (paths.Contains(at) || near.Contains(at)) continue; // a célula do meio decide sozinha a maior parte
                if (street && net.InSquare(net.IndexOf(at))) far += SquareCost;
                for (int a = 0; a < 2; a++)
                {
                    (int X, int Y) axis = a == 0 ? (1, 0) : (0, 1);
                    var cells = a == 0 ? lying : standing;
                    if ((street ? Room(world, cells, at, axis, net, paths, near) : Verge(world, cells, at, axis, net, paths, near)) is not { } wide || !ground.Clear(at.X + 0.5, at.Y + 0.5, axis.X, axis.Y) || ground.Bay(at.X + 0.5, at.Y + 0.5, axis.X, axis.Y) != -1) continue;
                    int cost = far + (street ? 0 : VergeCost) + (wide ? 0 : NarrowCost) + (Shuts(world, at, axis, net) ? SquareCost : 0) + (facing.Contains(at) ? FacingCost : 0);
                    found.Add((new Bay(at, axis, true), cost));
                }
            }
        return found.OrderBy(f => f.Cost).Select(f => f.Bay);
    }

    private static CellCoord[] At(IReadOnlyList<CellCoord> under, CellCoord at)
    {
        var cells = new CellCoord[under.Count];
        for (int i = 0; i < cells.Length; i++) cells[i] = new CellCoord(at.X + under[i].X, at.Y + under[i].Y);
        return cells;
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

    /// <summary>#1432: o carro cabe em <paramref name="at"/>, no chão livre rente à rua e ao comprido dela? Numa rua de duas células, é assim que os outros ainda passam.</summary>
    private static bool? Verge(WorldState world, IReadOnlyList<CellCoord> under, CellCoord at, (int X, int Y) axis, StreetNetwork net, HashSet<CellCoord> paths, HashSet<CellCoord> near)
    {
        (int X, int Y) side = (axis.Y, axis.X);
        if (!net.Contains(new CellCoord(at.X + side.X, at.Y + side.Y)) && !net.Contains(new CellCoord(at.X - side.X, at.Y - side.Y))) return null; // longe da rua não é beira dela
        var cells = At(under, at);
        foreach (var cell in cells)
            if (net.Contains(cell) || paths.Contains(cell) || near.Contains(cell) || !HomeFreight.Free(world, cell)) return null;
        for (int s = -1; s <= 1; s += 2)
            if (!net.Contains(new CellCoord(at.X - side.X * s, at.Y - side.Y * s)) && cells.All(c => net.Contains(new CellCoord(c.X + side.X * s, c.Y + side.Y * s)))) return true; // a faixa de terra entre duas ruas não é a beira de nenhuma
        return null;
    }

    /// <summary>#1432: da vaga deste prédio um carro sai do mapa pela rua, com os outros nas vagas deles? Sem isso ninguém sai de carro de lá: vai a pé.</summary>
    internal static bool Leaves(WorldState world, Building home)
    {
        if (Of(world) is not { } lot || !lot.Of.TryGetValue(home.Id.Value, out var bay) || world.FindCity(home.City) is not { } city) return true;
        lock (lot)
        {
            if (lot.Leaves.TryGetValue(home.Id.Value, out bool known)) return known;
            var net = CityStreets.Of(world, city);
            return lot.Leaves[home.Id.Value] = CarRoad.Exits(net, world.Map.Width, world.Map.Height) is { Length: > 0 } exits && CarRoad.Find(world, net, lot, CarGround.BodyOf(world, home)!.Value, bay.At, bay.Axis, exits, null, None, away: lot.Away(world, CarGround.BodyOf(world, home)!.Value, exits)) is not null;
        }
    }

    /// <summary>O carro cabe em <paramref name="at"/>, na rua e encostado à beira dela, longe da esquina? E sobra rua para outro passar (falso: passa apertado)? Nulo se não cabe.</summary>
    private static bool? Room(WorldState world, IReadOnlyList<CellCoord> under, CellCoord at, (int X, int Y) axis, StreetNetwork net, HashSet<CellCoord> paths, HashSet<CellCoord> near)
    {
        (int X, int Y) side = (axis.Y, axis.X);
        var cells = At(under, at);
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
