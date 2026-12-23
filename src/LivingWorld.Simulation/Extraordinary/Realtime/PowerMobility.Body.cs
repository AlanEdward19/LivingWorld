using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>Onde o fio prende: o prédio, o ponto da borda dele (células) e a altura (m).</summary>
internal readonly record struct ThreadHold(Building Building, double X, double Y, double HeightM);

// ADR-0073: o corpo no ar tem tamanho. Parede, beiral e telhado de tudo o que é mais alto que ele ficam a uma folga; o tiro, fino, mede só a parede.
public static partial class PowerMobility
{
    /// <summary>Do alto da parede ao ponto mais alto do telhado mais inclinado (m).</summary>
    internal const double RoofM = 2.1;

    /// <summary>Folga em volta do corpo deitado no voo e do corpo de pé (subida, descida, arco), em metros, para o tamanho comum.</summary>
    private const double FlyingBodyM = 1.2, StandingBodyM = 0.55;

    /// <summary>A altura (m) que o corpo precisa passar na célula: a parede e o telhado; 0 = chão aberto.</summary>
    internal static double TopM(WorldState world, CellCoord cell)
    {
        double wall = ObstacleM(world, cell);
        return wall > 0 && BuildingGroundIndex.Covered(world, cell) ? wall + RoofM : wall;
    }

    /// <summary>A folga do corpo em células, na proporção do tamanho dele (forma, aparência).</summary>
    private static double BodyCells(WorldState world, Npc npc, double meters) =>
        meters * Math.Max(0.1, world.CarrierOf(npc.Id)?.Appearance?.ScaleMultiplier ?? 1) / world.Players.CellM;

    /// <summary>De pé o corpo cabe numa célula: a folga nunca passa da metade dela.</summary>
    private static double StandingCells(WorldState world, Npc npc) => Math.Min(0.5, BodyCells(world, npc, StandingBodyM));

    /// <summary>Distância (células) do ponto à célula mais perto que chega à altura <paramref name="heightM"/>; <paramref name="reach"/> se nenhuma está mais perto que isso. Do
    /// telhado em que se pisa (<paramref name="off"/>, de onde sai, e <paramref name="onto"/>, onde pousa) só conta a parede, não a cumeeira.</summary>
    private static double Gap(WorldState world, double x, double y, double heightM, double reach, long? off = null, long? onto = null)
    {
        const double sole = 0.01; // de pé no alto da parede não é encostar nela
        double nearest = reach;
        for (int cy = (int)Math.Floor(y - reach); cy <= (int)Math.Floor(y + reach); cy++)
            for (int cx = (int)Math.Floor(x - reach); cx <= (int)Math.Floor(x + reach); cx++)
            {
                double dx = Math.Max(0, Math.Max(cx - x, x - cx - 1)), dy = Math.Max(0, Math.Max(cy - y, y - cy - 1));
                double distance = Math.Sqrt(dx * dx + dy * dy);
                if (distance < nearest && Top(new CellCoord(cx, cy)) is > 0 and var top && top >= heightM) nearest = distance;
            }
        return nearest;

        double Top(CellCoord cell) => (off ?? onto) is not null && BuildingGroundIndex.Covering(world, cell)?.Id.Value is { } id && (id == off || id == onto)
            ? ObstacleM(world, cell) - sole : TopM(world, cell);
    }

    /// <summary>O trecho serve: com a folga inteira ou, já perto (subiu ao lado da parede), sem chegar mais perto.</summary>
    private static bool Passes(double before, double after, double clearance) => after >= clearance || after > 0 && after >= before;

    /// <summary>Quem está no ar passa deste ponto ao outro (células)? Nulo para quem está no chão (vale a regra do chão). Quem desce já conta com
    /// a altura a que vai: não entra por cima do que o pararia no meio da descida.</summary>
    internal static bool? Drifts(WorldState world, Npc npc, (double X, double Y) from, (double X, double Y) to)
    {
        if (AirOf(world, npc) is not { } air) return null;
        if (air.ToCm == 0 && !Arcs(air) && DriftsOffLanding(world, from, to)) return false;
        if (air.Kind == PowerAir.Climb) return Crawls(world, npc, air, from, to);
        if (!world.Map.TryGetCell(new CellCoord((int)Math.Floor(to.X), (int)Math.Floor(to.Y)), out _)) return false;
        double height = Math.Min(HeightM(air, world.CurrentDate.TotalMilliseconds), air.ToCm / 100.0), clearance = BodyCells(world, npc, FlyingBodyM);
        double after = Gap(world, to.X, to.Y, height, clearance);
        return after >= clearance || Passes(Gap(world, from.X, from.Y, height, clearance), after, clearance);
    }

    /// <summary>O mesmo ponto, afastado (sem sair da célula) do que está de pé em volta e chega à altura: a folga de quem sobe ou desce ali.</summary>
    private static (double X, double Y) Eased(WorldState world, Npc npc, double x, double y, double heightM)
    {
        int cx = (int)Math.Floor(x), cy = (int)Math.Floor(y);
        double c = StandingCells(world, npc), dx = x - cx, dy = y - cy;
        bool Wall(int ox, int oy) => TopM(world, new CellCoord(cx + ox, cy + oy)) is > 0 and var top && top >= heightM;
        if (Wall(-1, 0)) dx = Math.Max(dx, c);
        if (Wall(1, 0)) dx = Math.Min(dx, 1 - c);
        if (Wall(0, -1)) dy = Math.Max(dy, c);
        if (Wall(0, 1)) dy = Math.Min(dy, 1 - c);
        foreach (int ox in (ReadOnlySpan<int>)[-1, 1])
            foreach (int oy in (ReadOnlySpan<int>)[-1, 1])
            {
                double ax = ox < 0 ? dx : 1 - dx, ay = oy < 0 ? dy : 1 - dy;
                if (ax * ax + ay * ay < c * c && Wall(ox, oy)) dx = ox < 0 ? c : 1 - c; // a quina
            }
        return (cx + dx, cy + dy);
    }

    /// <summary>Afasta o corpo solto da parede ao lado, antes de subir ou descer até <paramref name="heightM"/>.</summary>
    private static void Ease(WorldState world, Npc npc, double heightM)
    {
        if (npc.Fine is not { } pose || PlayerGround.PoseOf(world, npc) is var cell && (pose.CellX != cell.X || pose.CellY != cell.Y)) return;
        double x = pose.X / (double)FinePose.PerCell, y = pose.Y / (double)FinePose.PerCell;
        var (ex, ey) = Eased(world, npc, x, y, heightM);
        if (ex != x || ey != y) npc.SetFine(pose with { X = (long)Math.Round(ex * FinePose.PerCell), Y = (long)Math.Round(ey * FinePose.PerCell) });
    }

    /// <summary>O corpo faz o arco inteiro de um ponto a outro (células) sem tocar em nada? Conferido a cada oitavo de célula, com a menor altura
    /// do trecho nas duas pontas dele (o arco é côncavo: no meio do trecho ele nunca está mais baixo).</summary>
    private static bool Swept(WorldState world, Npc npc, (double X, double Y) from, (double X, double Y) to, double startM, double endM, double apexM,
        long? off = null, long? onto = null)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y, clearance = StandingCells(world, npc);
        int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) * 8));
        double before = Gap(world, from.X, from.Y, startM, clearance, off, onto), x = from.X, y = from.Y, height = startM;
        for (int i = 1; i <= steps; i++)
        {
            double t = i / (double)steps, nx = from.X + dx * t, ny = from.Y + dy * t, next = ArcM(startM, endM, apexM, t), low = Math.Min(height, next);
            double after = Math.Min(Gap(world, x, y, low, clearance, off, onto), Gap(world, nx, ny, low, clearance, off, onto));
            if (!Passes(before, after, clearance)) return false;
            (before, x, y, height) = (after, nx, ny, next);
        }
        return true;
    }

    private static double ArcM(double fromM, double toM, double apexM, double t) => fromM + (toM - fromM) * t + 4 * apexM * t * (1 - t);

    /// <summary>A queda de quem voa por cima de um prédio e não se sustenta: um arco até o chão seguro mais perto que ele alcança sem tocar no
    /// telhado. Nula se não há nenhum.</summary>
    private static PowerLaunch? Fall(WorldState world, Npc npc, PowerAir air, LandingGround ground)
    {
        var from = PlayerCombat.Where(world, npc);
        long now = world.CurrentDate.TotalMilliseconds;
        double height = HeightM(air, now);
        long? off = air.Kind == PowerAir.Climb ? air.AnchorBuilding : null;
        var here = PlayerGround.PoseOf(world, npc);
        var street = ground.Spot;
        int dx = Math.Sign(street.X - here.X), dy = Math.Sign(street.Y - here.Y);
        for (int beyond = 0; beyond <= 6; beyond++)
        {
            var landing = new CellCoord(street.X + dx * beyond, street.Y + dy * beyond);
            if (!ground.Fits(landing)) continue;
            double across = Math.Sqrt(Squared(landing.X + 0.5, landing.Y + 0.5, from.X, from.Y)) * world.Players.CellM;
            foreach (double share in (ReadOnlySpan<double>)[0.25, 0.5, 1, 2])
            {
                double apex = height * share;
                if (!Swept(world, npc, from, (landing.X + 0.5, landing.Y + 0.5), height, 0, apex, off)) continue;
                return new(ArcAir(air.PowerId, PowerAir.Leap, now, Math.Max(ClimbMs(height + 2 * apex, air.ClimbMps), ClimbMs(across, FallAcrossMps)), from, landing, height, 0, apex), landing);
            }
        }
        return null;
    }

    private static PowerAir ArcAir(string powerId, string kind, long now, long ms, (double X, double Y) from, CellCoord landing, double startM, double endM,
        double apexM) => new(powerId, kind, now, now + Math.Max(100, ms), Cm(startM), Cm(endM))
        {
            ApexCm = Cm(apexM),
            FromX = (long)Math.Round(from.X * FinePose.PerCell),
            FromY = (long)Math.Round(from.Y * FinePose.PerCell),
            ToX = landing.X * FinePose.PerCell + 500,
            ToY = landing.Y * FinePose.PerCell + 500,
        };

    // --- o fio ---

    private const int FootprintReach = 64; // nenhuma planta se afasta mais que isto da porta, em células

    /// <summary>Onde o fio pode prender, do melhor ao pior: na borda de cada prédio ao alcance do corpo e do alvo, o ponto mais alto primeiro e, no
    /// empate, o prédio de menor id. De cada prédio, o ponto mais perto do meio do balanço e o mais perto do corpo. O alcance é o do fio
    /// esticado, do chão ao ponto. Se a linha passa livre, quem confere é <see cref="ThreadClears"/>.</summary>
    private static List<ThreadHold> Anchors(WorldState world, Npc npc, Mechanics.PowerTether tether, CellCoord target, double startM)
    {
        var (x, y) = PlayerCombat.Where(world, npc);
        double tx = target.X + 0.5, ty = target.Y + 0.5, range = tether.RangeM / world.Players.CellM;
        long hour = world.CurrentDate.TotalHours;
        var holds = new List<ThreadHold>();
        foreach (var building in world.Buildings)
        {
            if (building.Position is not { } at || building.CompletedAtTick > hour) continue;
            var door = PlayerGround.DoorOf(building)!.Value.Door;
            if (Squared(door.X, door.Y, x, y) > (range + FootprintReach) * (range + FootprintReach) || HeightM(building) < tether.MinHeightM) continue;
            var middle = Edge(building, at, (x + tx) / 2, (y + ty) / 2);
            Add(building, middle);
            if (Edge(building, at, x, y) is { } near && near != middle) Add(building, near);
        }
        return holds.OrderByDescending(h => h.HeightM).ThenBy(h => h.Building.Id.Value).ToList(); // estável: o ponto do meio antes

        void Add(Building building, (double X, double Y)? edge)
        {
            if (edge is not { } hold) return;
            double far = Math.Max(Squared(hold.X, hold.Y, x, y), Squared(hold.X, hold.Y, tx, ty));
            if (far >= range * range) return;
            double height = Math.Min(HeightM(building), Math.Sqrt(range * range - far) * world.Players.CellM);
            if (height >= tether.MinHeightM && height > startM) holds.Add(new ThreadHold(building, hold.X, hold.Y, height));
        }
    }

    private static double Squared(double ax, double ay, double bx, double by) => (ax - bx) * (ax - bx) + (ay - by) * (ay - by);

    /// <summary>O ponto da planta mais perto de (<paramref name="px"/>, <paramref name="py"/>); nulo se este ponto já está sobre ela.</summary>
    private static (double X, double Y)? Edge(Building building, CellCoord origin, double px, double py)
    {
        (double X, double Y)? edge = null;
        double nearest = double.MaxValue;
        foreach (var local in BuildingLayoutCache.Of(building).GroundCells)
        {
            int cx = origin.X + local.X, cy = origin.Y + local.Y;
            double ex = Math.Clamp(px, cx, cx + 1), ey = Math.Clamp(py, cy, cy + 1), distance = Squared(ex, ey, px, py);
            if (distance <= 0) return null;
            if (distance < nearest || distance == nearest && edge is { } e && (ey < e.Y || ey == e.Y && ex < e.X)) (edge, nearest) = ((ex, ey), distance);
        }
        return edge;
    }

    /// <summary>Do começo ao fim do balanço, nada corta o fio esticado do corpo ao ponto: nem outro prédio, nem o que o prende, que ele só toca na
    /// borda do ponto.</summary>
    private static bool ThreadClears(WorldState world, ThreadHold hold, (double X, double Y) from, (double X, double Y) to, double startM, double endM, double apexM)
    {
        int moments = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(Squared(from.X, from.Y, to.X, to.Y)) * 2));
        var origin = hold.Building.Position!.Value;
        var plan = BuildingLayoutCache.Of(hold.Building).GroundCells;
        for (int m = 0; m <= moments; m++)
        {
            double k = m / (double)moments, x = from.X + (to.X - from.X) * k, y = from.Y + (to.Y - from.Y) * k, body = ArcM(startM, endM, apexM, k);
            if (Pierces(plan, (x - origin.X, y - origin.Y), (hold.X - origin.X, hold.Y - origin.Y))) return false;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(Squared(hold.X, hold.Y, x, y)) * 4));
            for (int i = 1; i < steps; i++)
            {
                double t = i / (double)steps;
                var cell = new CellCoord((int)Math.Floor(x + (hold.X - x) * t), (int)Math.Floor(y + (hold.Y - y) * t));
                if (BuildingGroundIndex.Covering(world, cell) is { } other && other.Id != hold.Building.Id && HeightM(other) >= body + (hold.HeightM - body) * t) return false;
            }
        }
        return true;
    }

    /// <summary>A linha do corpo ao ponto entra na planta do prédio que prende o fio (tocar a borda não é entrar). O fio está sempre abaixo do topo
    /// dele: onde a linha entra, atravessa a parede. Tudo em células, na mesma origem.</summary>
    internal static bool Pierces(HashSet<CellCoord> plan, (double X, double Y) body, (double X, double Y) hold)
    {
        const double skin = 1e-6; // o que ainda é borda
        foreach (var cell in plan)
        {
            // a borda comum a duas células da planta é parede de dentro: conta como planta
            double x0 = cell.X + skin, x1 = cell.X + 1 + (plan.Contains(new CellCoord(cell.X + 1, cell.Y)) ? skin : -skin);
            double y0 = cell.Y + skin, y1 = cell.Y + 1 + (plan.Contains(new CellCoord(cell.X, cell.Y + 1)) ? skin : -skin);
            double enter = 0, leave = 1;
            if (Clip(body.X, hold.X - body.X, x0, x1, ref enter, ref leave) && Clip(body.Y, hold.Y - body.Y, y0, y1, ref enter, ref leave)) return true;
        }
        return false;
    }

    private static bool Clip(double from, double delta, double low, double high, ref double enter, ref double leave)
    {
        if (delta == 0) return from > low && from < high;
        double a = (low - from) / delta, b = (high - from) / delta;
        enter = Math.Max(enter, Math.Min(a, b));
        leave = Math.Min(leave, Math.Max(a, b));
        return enter < leave;
    }
}
