using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

/// <summary>AD-197d/197j: o chão que o corpo conduzido pisa, lido do mundo e nunca guardado. A planta de cada prédio concluído e
/// posicionado fica na grade do mundo (a mesma das rotas, <c>StreetRoutes</c>), andar por andar (<c>BuildingLayoutCache</c>): parede
/// não se atravessa, piso, porta e escada sim; entre fora e dentro só pela porta, vinda da soleira; nos andares de cima só dentro do
/// prédio, e de um andar a outro só pela escada; quem está na célula (pela pose, no mesmo andar) ocupa a célula. Só lê.</summary>
public static partial class PlayerGround
{
    /// <summary>O prédio cuja planta cobre a célula, com o material do andar ali e a porta e a soleira dele (coordenadas do mundo).</summary>
    public readonly record struct Spot(Building Building, BuildingMaterial Material, CellCoord Door, CellCoord Doorstep, CellCoord Origin, IReadOnlySet<WallEdge> Walls)
    {
        /// <summary>#226: a aresta entre as células <paramref name="a"/> e <paramref name="b"/> (do mundo, vizinhas) é parede deste prédio neste andar (de fora ou de cômodo)?</summary>
        public bool Closed(CellCoord a, CellCoord b) =>
            Walls.Contains(WallEdge.Between(new CellCoord(a.X - Origin.X, a.Y - Origin.Y), new CellCoord(b.X - Origin.X, b.Y - Origin.Y)));
    }

    /// <summary>O prédio concluído que cobre <paramref name="cell"/> no andar <paramref name="floor"/>, ou nulo (chão aberto, ou o
    /// prédio não tem esse andar).</summary>
    public static Spot? At(WorldState world, CellCoord cell, int floor = 0)
    {
        // #264: a planta de agora, com as células que o morador acrescentou; #353: o primeiro prédio que a cobre, pelo índice de células (a mesma resposta da varredura)
        if (BuildingGroundIndex.Covering(world, cell) is not { Position: { } origin } building) return null;
        var local = new CellCoord(cell.X - origin.X, cell.Y - origin.Y);
        var cachedLayout = BuildingLayoutCache.Of(building);
        if (floor < 0 || floor >= cachedLayout.Layout.FloorLayouts.Count) return null;
        var material = cachedLayout.MaterialAt(floor, local);
        var (door, facing) = BuildingLayoutCache.DoorOf(building);
        var doorCell = new CellCoord(origin.X + door.X, origin.Y + door.Y);
        return new Spot(building, material, doorCell, new CellCoord(doorCell.X + facing.X, doorCell.Y + facing.Y), origin,
            BuildingRooms.Of(building, world.ObjectCatalog).Blocked[floor]);
    }

    /// <summary>#324: o id do prédio concluído cuja planta cobre <paramref name="cell"/> no térreo (o mesmo de <see cref="At"/>, sem montar a parede e a porta), ou nulo na rua.</summary>
    public static long? BuildingIdAt(WorldState world, CellCoord cell) => BuildingGroundIndex.Covering(world, cell)?.Id.Value; // #353: pelo índice de células (a mesma resposta da varredura)

    /// <summary>#255: o passo de <paramref name="from"/> a <paramref name="to"/> é debaixo de teto: as duas células são da planta do MESMO prédio (o piso, a
    /// porta). Neve e lama não alongam esse passo ("Chão firme −78%" dentro de casa no inverno).</summary>
    public static bool Sheltered(WorldState world, CellCoord from, CellCoord to) =>
        world.Buildings.Count > 0 && At(world, from) is { } a && At(world, to) is { } b && a.Building.Id == b.Building.Id;

    /// <summary>A porta e a soleira (fora, à frente dela) de um prédio posicionado; nulo sem posição.</summary>
    public static (CellCoord Door, CellCoord Doorstep)? DoorOf(Building building)
    {
        if (building.Position is not { } origin) return null;
        var (door, facing) = BuildingLayoutCache.DoorOf(building);
        var doorCell = new CellCoord(origin.X + door.X, origin.Y + door.Y);
        return (doorCell, new CellCoord(doorCell.X + facing.X, doorCell.Y + facing.Y));
    }

    /// <summary>O andar em que o NPC está (0 fora de prédio ou no térreo).</summary>
    public static int FloorOf(Npc npc) => npc.Interior?.Floor.Value ?? 0;

    /// <summary>Onde o NPC está agora, na grade do mundo: a célula do prédio em que o motor o pôs (em qualquer andar); em viagem no passo
    /// fino, o ponto da rota; senão o lugar dele.</summary>
    public static CellCoord PoseOf(WorldState world, Npc npc)
    {
        // #201: no colo, a caminho; no passo fino, também ao lado dele no posto a que a ida o levou (#772)
        if (npc.CarriedBy is not null && (world.FineTime ? Population.Family.ChildCare.BearerOf(world, npc) : Population.Family.ChildCare.OnTheWayWith(world, npc)) is { } bearer) return PoseOf(world, bearer);
        if (npc.Interior is { } inside && world.FindBuilding(inside.Building) is { Position: { } origin })
            return new CellCoord(origin.X + inside.LocalCell.X, origin.Y + inside.LocalCell.Y);
        return world.FineTime && npc.CurrentAction == ActionType.Travel
            ? TravelPose.CellAt(world, npc, world.CurrentDate.TotalMilliseconds)
            : npc.CurrentLocation;
    }

    /// <summary>#237: o prédio em cuja planta o corpo está de verdade: o do <see cref="Npc.Interior"/> se a célula local é da planta
    /// (qualquer célula nos andares de cima; no térreo, célula coberta pela planta), ou o que cobre a célula onde ele está no chão.
    /// O posto de trabalho no campo (<see cref="InteriorEntry.TryStand"/>) guarda o prédio com célula local FORA da planta: ali o corpo
    /// está na rua, não dentro. Nulo na rua.</summary>
    public static long? InsideBuilding(WorldState world, Npc npc)
    {
        if (npc.Interior is { } inside)
        {
            if (world.FindBuilding(inside.Building) is { Position: not null } building
                && (inside.Floor.Value > 0 || BuildingLayoutCache.Of(building).CoversGround(inside.LocalCell)))
                return inside.Building.Value;
            return null;
        }

        if (LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.AirOf(world, npc) is not null) return null; // ADR-0073: voa por cima dele
        return BuildingIdAt(world, npc.CurrentLocation); // #398: o mesmo prédio de At, sem montar parede e porta (o alcance da conversa pergunta isto a cada vizinho)
    }

    /// <summary>Os dois estão no mesmo espaço: o mesmo andar e, acima do térreo, o mesmo prédio.</summary>
    public static bool SameLevel(Npc a, Npc b) =>
        FloorOf(a) == FloorOf(b) && (FloorOf(a) == 0 || a.Interior!.Building == b.Interior!.Building);

    /// <summary>Quem (vivo, que não seja <paramref name="self"/>) está em <paramref name="cell"/> no andar de <paramref name="self"/>
    /// agora; nulo se ninguém. Na mesma cidade de quem anda.</summary>
    public static Npc? PersonAt(WorldState world, Npc self, CellCoord cell) => PersonAt(world, self, cell, FloorOf(self), self.Interior?.Building);

    /// <summary>Quem está em <paramref name="cell"/> no andar <paramref name="floor"/> (do prédio <paramref name="building"/>, acima do térreo).</summary>
    public static Npc? PersonAt(WorldState world, Npc self, CellCoord cell, int floor, BuildingId? building)
    {
        CrowdAt(world, self, cell, floor, building, out var found);
        return found;
    }

    /// <summary>AD-197u: quantas pessoas (vivas, que não sejam <paramref name="self"/>) estão em <paramref name="cell"/> no andar
    /// <paramref name="floor"/>, e a de menor id entre elas (<paramref name="first"/>). Uma só passada pelos vivos.</summary>
    public static int CrowdAt(WorldState world, Npc self, CellCoord cell, int floor, BuildingId? building, out Npc? first)
    {
        first = null;
        int count = 0;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (other.Id == self.Id || other.City != self.City || FloorOf(other) != floor) continue;
            if (floor > 0 && other.Interior!.Building != building) continue;
            if (other.CurrentAction != ActionType.Travel && other.Interior is null && other.CurrentLocation != cell)
                continue; // parado em outra célula: não precisa de pose
            if (PoseOf(world, other) != cell) continue;
            count++;
            if (first is null || other.Id.Value < first.Id.Value) first = other;
        }
        return count;
    }

    /// <summary>Dá para pisar em <paramref name="cell"/> no térreo? Dentro do mapa; fora de prédio, sim; dentro, se ali não é parede.</summary>
    public static bool Walkable(WorldState world, CellCoord cell) =>
        world.Map.TryGetCell(cell, out _) && (At(world, cell) is not { } spot || InteriorWalkability.IsWalkable(spot.Material));

    /// <summary>O passo de <paramref name="from"/> a <paramref name="to"/> (vizinhas) no andar do corpo passa pelas paredes? No térreo,
    /// entre fora e dentro só pela porta (da soleira para a porta e de volta) e entre dois prédios nunca; acima do térreo, só dentro do
    /// mesmo prédio; na diagonal, sem cortar o canto de uma parede; sem gente na célula.</summary>
    public static Result<Unit> Step(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        int floor = FloorOf(npc);
        if (GroundRefusal(world, floor, npc.Interior?.Building, from, to, cell => At(world, cell, floor), Hops(world, npc), npc) is { } refusal)
            return Result<Unit>.Fail(refusal);
        if (floor == 0 && LivingWorld.Simulation.Objects.ParkedCars.Of(world, npc).Bar(from, to)) return Result<Unit>.Fail(CarThere);
        if (Extraordinary.Study.StudySecrets.Hidden(world, npc, to)) return Result<Unit>.Fail(Extraordinary.Study.StudySecrets.TurnedBack); // #1371
        if (PlayerCustody.LeaveRefusal(world, npc, to) is { } held) return Result<Unit>.Fail(held); // #165
        // AD-197u: a célula (1,5 m, 2,25 m²) comporta gente; só barra quando já está cheia (PlayerRules.CellCrowd)
        int crowd = CrowdAt(world, npc, to, floor, npc.Interior?.Building, out var someone);
        if (crowd > 0 && crowd >= world.Players.CellCrowd) return Result<Unit>.Fail($"move: {PossessorLore.NameFor(world, npc, someone!)} está ali");
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>#255: o motivo de o corpo não poder dar o passo de <paramref name="from"/> a <paramref name="to"/> pela regra do chão (parede, fora do mapa), ou nulo.</summary>
    internal static string? StepRefusal(WorldState world, Npc npc, CellCoord from, CellCoord to) =>
        StepRefusal(world, npc, from, to, FloorOf(npc) == 0 ? LivingWorld.Simulation.Objects.ParkedCars.Of(world, npc) : default);

    /// <summary>O mesmo, com os carros parados já lidos: quem pergunta por muitas células os lê uma vez.</summary>
    private static string? StepRefusal(WorldState world, Npc npc, CellCoord from, CellCoord to, LivingWorld.Simulation.Objects.ParkedCars cars)
    {
        int floor = FloorOf(npc);
        return GroundRefusal(world, floor, npc.Interior?.Building, from, to, cell => At(world, cell, floor), Hops(world, npc), npc)
            ?? (floor == 0 && cars.Bar(from, to) ? CarThere : null)
            ?? (Extraordinary.Study.StudySecrets.Hidden(world, npc, to) ? Extraordinary.Study.StudySecrets.TurnedBack : null); // #1371
    }

    private const string CarThere = "move: há um carro parado ali"; // #1361

    /// <summary>#255: a vizinha de <paramref name="from"/> aonde o corpo pode ir e que fica mais perto do rumo de <paramref name="toward"/> (empate: ordem fixa); nula se nenhuma.</summary>
    internal static CellCoord? OpenNeighbour(WorldState world, Npc npc, CellCoord from, CellCoord toward)
    {
        int floor = FloorOf(npc);
        var cache = new Dictionary<CellCoord, Spot?>();
        Spot? Lookup(CellCoord c)
        {
            if (!cache.TryGetValue(c, out var spot)) cache[c] = spot = At(world, c, floor);
            return spot;
        }

        bool hops = Hops(world, npc);
        var cars = floor == 0 ? LivingWorld.Simulation.Objects.ParkedCars.Of(world, npc, many: true) : default;
        CellCoord? best = null;
        long bestDistance = long.MaxValue;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                var next = new CellCoord(from.X + dx, from.Y + dy);
                if (GroundRefusal(world, floor, npc.Interior?.Building, from, next, Lookup, hops, npc) is not null || cars.Bar(from, next)) continue;
                long d = (long)(next.X - toward.X) * (next.X - toward.X) + (long)(next.Y - toward.Y) * (next.Y - toward.Y);
                if (d < bestDistance) { best = next; bestDistance = d; }
            }

        return best;
    }

    /// <summary>Passa por cima da cerca agora? Quem corre por risco de vida, ou quem está no meio de um pulo que a alcança (#1441).</summary>
    private static bool Hops(WorldState world, Npc npc) => Escape.Hops(world, npc) || PlayerJump.Clears(world, npc);

    /// <summary>#684: a regra do passo a pé: a parede (<see cref="TerrainRefusal"/>) e a cerca do quintal, que só se cruza pelo portão
    /// (<see cref="StreetRoutes.FenceBetween"/>, o mesmo dado das rotas dos moradores). Conversar por cima da cerca pode: a linha de vista lê só a parede.
    /// <paramref name="hops"/>: o corpo corre por risco de vida (<see cref="Escape.Hops"/>) e pula a cerca. <paramref name="body"/>: de quem é o passo, quando a velocidade dele conta.</summary>
    internal static string? GroundRefusal(WorldState world, int floor, BuildingId? ownBuilding, CellCoord from, CellCoord to, Func<CellCoord, Spot?> at, bool hops = false, Npc? body = null) =>
        TerrainRefusal(world, floor, ownBuilding, from, to, at, body)
        ?? (floor == 0 && !hops && StreetRoutes.FenceBetween(world, from, to) && at(from) is null && at(to) is null ? "move: cerca do quintal (entra e sai pelo portão)" : null);

    /// <summary>#248: a regra do chão (sem gente) do passo de <paramref name="from"/> a <paramref name="to"/> no andar
    /// <paramref name="floor"/>; o motivo da recusa ou nulo. <paramref name="at"/> diz o prédio em cada célula nesse andar: é a MESMA regra
    /// do passo do corpo e da máscara que o cliente consulta (<see cref="Mask"/>), então o cliente nunca prevê com regra própria.</summary>
    internal static string? TerrainRefusal(WorldState world, int floor, BuildingId? ownBuilding, CellCoord from, CellCoord to, Func<CellCoord, Spot?> at, Npc? body = null)
    {
        if (!world.Map.TryGetCell(to, out _)) return "move: fora do mapa";
        if (floor == 0 && world.Mines is not null && LivingWorld.Simulation.Economy.Mining.MineSpoil.Blocks(world, to)
            && !LivingWorld.Simulation.Economy.Mining.MineSpoil.Blocks(world, from)) return "move: a mina (o poço ou o monte de rejeito)"; // #308: quem já estava ali sai
        if (floor == 0 && world.Map.Geology?.CanWade(from, to) == false && !(body is not null && Extraordinary.Realtime.PowerMobility.Skims(world, body))) return "move: água funda demais para andar"; // #1427: quem caiu ali volta para a beira
        var here = at(from);
        var there = at(to);
        long hereId = here?.Building.Id.Value ?? -1, thereId = there?.Building.Id.Value ?? -1;
        if (floor > 0 && (there is null || thereId != ownBuilding?.Value))
            return "move: parede (no andar de cima só se anda dentro do prédio)";
        if (hereId != thereId)
        {
            // #226: a parede é aresta: de fora para dentro só pela abertura da porta (da soleira para a célula da porta, em linha reta)
            bool entering = here is null && there is { } inn && to == inn.Door && from == inn.Doorstep;
            bool leaving = there is null && here is { } outn && from == outn.Door && to == outn.Doorstep;
            if (!entering && !leaving) return "move: parede (entra e sai só pela porta)";
        }
        else if (from.X != to.X && from.Y != to.Y)
        {
            // diagonal: as duas vias (por cada canto) precisam estar abertas, sem cortar a ponta de uma parede
            var c1 = new CellCoord(to.X, from.Y);
            var c2 = new CellCoord(from.X, to.Y);
            if (!Open(world, c1, thereId, at) || !Open(world, c2, thereId, at)
                || (there is { } t && (t.Closed(from, c1) || t.Closed(c1, to) || t.Closed(from, c2) || t.Closed(c2, to))))
                return "move: canto de parede";
        }
        else if (there is { } wall && wall.Closed(from, to)) return "move: parede";
        return null;
    }

    /// <summary>#1441: no meio de um pulo que passa por cima da cerca de um quintal que está ao lado?</summary>
    internal static bool OverFence(WorldState world, Npc npc, int dx, int dy)
    {
        if (npc.Fine is not { } pose || FloorOf(npc) != 0 || npc.Interior is not null || !PlayerJump.Clears(world, npc)) return false;
        double length = Math.Sqrt((double)dx * dx + (double)dy * dy);
        if (length == 0) return false;
        var from = new CellCoord(pose.CellX, pose.CellY);
        var aside = new CellCoord((int)Math.Floor((pose.X + dx * 1000 / length * PushedReach) / FinePose.PerCell), from.Y);
        var ahead = new CellCoord(from.X, (int)Math.Floor((pose.Y + dy * 1000 / length * PushedReach) / FinePose.PerCell));
        return Cities.Streets.StreetRoutes.FenceBetween(world, from, aside) || Cities.Streets.StreetRoutes.FenceBetween(world, from, ahead);
    }

    /// <summary>#1448: o que barra o corpo no rumo em que ele tenta andar agora, em palavras de quem joga; nulo se passa ou se está parado.</summary>
    /// <param name="toward">O rumo que a pessoa pede quando o desenho já a segura e o corpo está parado; nulo, o rumo em que ele anda.</param>
    public static string? Barrier(WorldState world, Npc npc, (int X, int Y)? toward = null)
    {
        if (npc.Fine is { } still && toward is { } wish) return Barred(world, npc, still with { HeadingX = wish.X, HeadingY = wish.Y }, PushedReach);
        return npc.Fine is { } moving ? Barred(world, npc, moving, 0.3) : null;
    }

    private const double PushedReach = 0.45; // quem o desenho segura está a um ombro da cerca, mais longe que quem encosta na parede

    private static string? Barred(WorldState world, Npc npc, FinePose pose, double reach)
    {
        if (pose.HeadingX == 0 && pose.HeadingY == 0 || Impacts.Down(world, npc) || LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.AirOf(world, npc) is not null) return null;
        var from = new CellCoord(pose.CellX, pose.CellY);
        if (from != PoseOf(world, npc)) return null;
        string? said = null;
        foreach (var (hx, hy) in (ReadOnlySpan<(int, int)>)[(pose.HeadingX, pose.HeadingY), (pose.HeadingX, 0), (0, pose.HeadingY)]) // raspando ainda se anda: só barra quem não passa em eixo nenhum
        {
            if (hx == 0 && hy == 0) continue;
            var to = new CellCoord((int)Math.Floor((pose.X + hx * reach) / FinePose.PerCell), (int)Math.Floor((pose.Y + hy * reach) / FinePose.PerCell));
            if (to == from || Step(world, npc, from, to) is not { IsSuccess: false, Error: { } why }) return null;
            said ??= why;
        }
        return said is null ? null : said.Contains("cerca do quintal") ? PlayerJump.Clearable(world, npc) ? "Uma cerca: pule por cima ou saia pelo portão" : "Uma cerca, alta demais para este corpo agora: saia pelo portão" : said.StartsWith("move: ") ? char.ToUpperInvariant(said[6]) + said[7..] : said;
    }

    /// <summary>#248: a máscara de passos ao redor de <paramref name="center"/> (janela de lado 2·<paramref name="radius"/>+1, linha a linha a partir
    /// do canto de cima à esquerda): para cada célula, um bit por vizinha (<c>(dy+1)·3+(dx+1)</c>, sem o do meio) dizendo se o passo é permitido
    /// pela regra do chão (<see cref="GroundRefusal"/>); a gente na célula é regra à parte (<see cref="PlayerRules.CellCrowd"/>). Uma só
    /// leitura dos prédios da janela, não uma por passo.</summary>
    public static int[] Mask(WorldState world, int floor, BuildingId? ownBuilding, CellCoord center, int radius, Npc? body = null)
    {
        int x0 = center.X - radius - 1, y0 = center.Y - radius - 1, side = 2 * radius + 3;
        var spots = new Dictionary<CellCoord, Spot?>();
        long now = world.CurrentDate.TotalHours;
        foreach (var building in world.Buildings)
        {
            if (building.Position is not { } origin || building.CompletedAtTick > now) continue;
            if (origin.X > x0 + side + 64 || origin.Y > y0 + side + 64 || origin.X < x0 - 64 || origin.Y < y0 - 64) continue; // longe demais para cobrir a janela
            var footprint = BuildingFootprintGenerator.Generate(building);
            var layouts = BuildingLayoutCache.Of(building).Layout.FloorLayouts;
            if (floor < 0 || floor >= layouts.Count) continue;
            var (door, facing) = LotGeometry.DoorOf(footprint);
            var doorCell = new CellCoord(origin.X + door.X, origin.Y + door.Y);
            var doorstep = new CellCoord(doorCell.X + facing.X, doorCell.Y + facing.Y);
            IReadOnlySet<WallEdge>? walls = null;
            foreach (var cell in layouts[floor].Cells)
            {
                var world0 = new CellCoord(origin.X + cell.Cell.X, origin.Y + cell.Cell.Y);
                if (world0.X >= x0 && world0.X < x0 + side && world0.Y >= y0 && world0.Y < y0 + side)
                    spots[world0] = new Spot(building, cell.Material, doorCell, doorstep, origin,
                        walls ??= BuildingRooms.Of(building, world.ObjectCatalog).Blocked[floor]);
            }
        }
        Spot? Lookup(CellCoord c) => spots.TryGetValue(c, out var spot) ? spot : null;
        bool hops = body is not null && Hops(world, body);
        var cars = body is not null && floor == 0 ? LivingWorld.Simulation.Objects.ParkedCars.Of(world, body, many: true) : default;
        bool[]? parked = null; // #1361: cada célula da janela se pergunta uma vez, não uma por vizinha
        for (int k = 0; cars.Any && k < side * side; k++)
            if (cars.At(new CellCoord(x0 + k % side, y0 + k / side))) (parked ??= new bool[side * side])[k] = true;
        int inner = 2 * radius + 1;
        var mask = new int[inner * inner];
        for (int j = 0; j < inner; j++)
            for (int i = 0; i < inner; i++)
            {
                var from = new CellCoord(x0 + 1 + i, y0 + 1 + j);
                int bits = 0;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        var step = new CellCoord(from.X + dx, from.Y + dy);
                        if (body is not null && !PlayerCustody.KeepsIn(world, body, step)) continue; // #165: a beira da cela, para o cliente prever como a parede
                        if (GroundRefusal(world, floor, ownBuilding, from, step, Lookup, hops, body) is null && !(parked is not null && parked[(j + 1 + dy) * side + i + 1 + dx] && !parked[(j + 1) * side + i + 1])) bits |= 1 << ((dy + 1) * 3 + (dx + 1));
                    }
                mask[j * inner + i] = bits;
            }
        return mask;
    }

    /// <summary>A célula do canto da diagonal está aberta no mesmo espaço (fora, ou no mesmo prédio e andar sem parede)?</summary>
    private static bool Open(WorldState world, CellCoord cell, long buildingId, Func<CellCoord, Spot?> at)
    {
        if (!world.Map.TryGetCell(cell, out _)) return false;
        var spot = at(cell);
        return (spot?.Building.Id.Value ?? -1) == buildingId;
    }
}
