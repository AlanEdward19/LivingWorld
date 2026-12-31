using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>Um choque no caminho do corpo lançado: a que velocidade, quando, e em que prédio ou pessoa.</summary>
internal readonly record struct ThrownShock(double Mps, long AtMs, Building? Building, Npc? Body);

/// <summary>O trajeto do corpo lançado: os trechos, onde ele acaba e em que bateu.</summary>
internal sealed record ThrownCourse(List<ThrownLeg> Legs, CellCoord End, List<ThrownShock> Shocks);

// #1191: o trajeto de quem um impacto move. Usa a mesma folga, o mesmo telhado e o mesmo pouso seguro de quem salta ou cai voando. Só roda quando alguém é movido.
public static partial class PowerMobility
{
    private const double ThrownStep = 0.125; // o caminho se confere a cada oitavo de célula
    internal const double TouchM = 0.6;
    private const double BodyHighM = 1.6; // a que distância (no plano e na altura) dois corpos se tocam
    private const double HeadroomM = WorldScale.FloorMeters - BodyHighM; // dentro de casa os pés sobem até aqui: a cabeça bate no teto
    private const double RollMps = 2.5, WadeMps = 1.2;
    private const double Scrape = 0.7; // o que sobra da velocidade para a frente quando o corpo toca o chão
    private const int MaxBumps = 3;

    /// <summary>Para onde vai o corpo que sai a <paramref name="mps"/> no rumo (<paramref name="ux"/>, <paramref name="uy"/>), de tamanho 1.</summary>
    internal static ThrownCourse Course(WorldState world, Npc npc, (double X, double Y) from, double fromM, double ux, double uy, double mps, ThrownHow how, double massKg,
        BodyImpactRules rules, long now, long? pusher, double? brakeG = null, double riseMps = 0, HashSet<long>? passed = null, double? eases = null)
    {
        var legs = new List<ThrownLeg>();
        var shocks = new List<ThrownShock>();
        double g = StandardGravity * PowerBody.EnvironmentOf(world).GravityG, cellM = world.Players.CellM, clearance = StandingCells(world, npc);
        Building? inside = PlayerGround.InsideBuilding(world, npc) is { } id ? world.FindBuilding(new BuildingId(id)) : null;
        int floor = inside is null ? 0 : PlayerGround.FloorOf(npc);
        var rooms = inside is null ? null : BuildingRooms.Of(inside, world.ObjectCatalog);
        var start = CellOf(from.X, from.Y);
        long? off = fromM > 0 ? RoofAt(world, start)?.Id.Value : null;
        double x = from.X, y = from.Y, h = fromM, vh = mps, vz = 0;
        if (how == ThrownHow.Throw)
        {
            double slant = Math.Sqrt(1 + rules.Lift * rules.Lift);
            (vh, vz) = (mps / slant, mps * rules.Lift / slant);
        }
        if (riseMps > 0) (vh, vz) = (0, riseMps); // #1361: subiu correndo pela parede e a força acabou: desce por onde subiu
        double at = now; // ms, com fração
        var good = start;
        var others = Near(world, npc, inside, floor, from, pusher, Math.Max(2, mps * mps / 4));
        if (brakeG is not null && world.Players.Fast is { RampS: > 0 }) others.RemoveAll(o => Impacts.Down(world, o.Npc) || passed?.Contains(o.Npc.Id.Value) == true); // #1464: por cima de quem já está no chão ele passa, como quando corre
        double holds = eases ?? (brakeG is null ? 1 : Math.Max(1, AttributeMechanic.ReactionSpeedMultiplier(world, npc))); // quem freia, ou sai correndo de um telhado, divide o choque como na batida de frente (HighSpeed.Hit)
        bool ramps = brakeG is not null && world.Players.Fast is { RampS: > 0 };
        Building? hit = null;
        var cars = inside is null ? Objects.ParkedCars.Of(world, npc, many: true) : default; // #1361

        if (vz > 0 || h > 0) Fly();
        if (vh > 0 && (brakeG is not null || !Wet(CellOf(x, y))) && h <= 0) Slide(brakeG is { } grip ? grip * StandardGravity / g : how == ThrownHow.Step ? rules.Friction / 4 : rules.Friction);
        Settle();
        return new ThrownCourse(legs, CellOf(x, y), shocks);

        bool Wet(CellCoord cell) => inside is null && world.Map.TryGetCell(cell, out var ground) && ground.HasWater;

        void End(ThrownLegKind kind, double seconds, double apexM = 0, bool wall = false)
        {
            at += seconds * 1000;
            legs.Add(new ThrownLeg(kind, (long)Math.Round(at), (long)Math.Round(x * FinePose.PerCell), (long)Math.Round(y * FinePose.PerCell), Math.Max(0, Cm(h)), Cm(apexM), wall));
        }

        void Shock(double speed, Building? building, Npc? body = null, double after = 0) => shocks.Add(new ThrownShock(speed, (long)Math.Round(at + after * 1000), building, body));

        // #1361: o mapa acaba ali: o corpo para, mas não há em que bater
        bool Beyond(double nx, double ny) => !world.Map.TryGetCell(CellOf(nx, ny), out _);

        // algo barra o corpo entre os dois pontos, na altura em que ele está?
        bool Barred(double nx, double ny, double height)
        {
            if (Beyond(nx, ny)) return true;
            if (inside is not null)
            {
                double chest = floor * WorldScale.FloorMeters + 1;
                return BuildingGroundIndex.Covering(world, CellOf(nx, ny))?.Id != inside.Id
                    || PowerIndoors.Stops(world, inside, rooms!, new ShotPoint(x, y, chest), new ShotPoint(nx, ny, chest));
            }
            if (height < Objects.ParkedCars.HighM && cars.Bar(CellOf(x, y), CellOf(nx, ny))) return true;
            double after = Gap(world, nx, ny, height, clearance, off);
            return after < clearance && !Passes(Gap(world, x, y, height, clearance, off), after, clearance);
        }

        (double X, double Y) Ahead(double meters) => (x + ux * meters / cellM, y + uy * meters / cellM);

        Npc? Bumped(double nx, double ny, double height)
        {
            for (int i = 0; i < others.Count && shocks.Count(s => s.Body is not null) < MaxBumps; i++)
            {
                var (other, ox, oy, oh) = others[i];
                if (Math.Abs(oh - height) > BodyHighM || Squared(nx, ny, ox, oy) * cellM * cellM > TouchM * TouchM) continue;
                others.RemoveAt(i);
                return other;
            }
            return null;
        }

        // os dois seguem juntos: o que cada um leva do choque é a diferença até a velocidade comum
        void Bump(Npc other, double after)
        {
            double common = vh * massKg / (massKg + Impacts.MassKg(world, other));
            Shock((vh - common) / holds, null, other, after);
            vh = common;
        }

        void Fly()
        {
            double sh = h, sz = vz, t = 0;
            double ApexM() => g * t * t / 8;
            void Again() => (sh, sz, t) = (h, sz - g * t, 0);
            for (int guard = 0; guard < 100_000; guard++)
            {
                double dt = vh > 0 ? Math.Min(0.05, ThrownStep * cellM / vh) : 0.05, nt = t + dt, nh = sh + sz * nt - g * nt * nt / 2;
                bool ground = nh <= 0;
                if (ground) (nt, nh) = ((sz + Math.Sqrt(sz * sz + 2 * g * sh)) / g, 0);
                var (nx, ny) = Ahead(vh * Math.Max(0, nt - t));
                double low = Math.Min(h, nh);
                if (vh > 0 && Barred(nx, ny, Math.Min(low, inside is null ? double.MaxValue : 1)))
                {
                    var below = inside is null ? BuildingGroundIndex.Covering(world, CellOf(nx, ny)) : inside;
                    if (inside is null && below is not null && !Barred(nx, ny, h)) // vinha por cima: é o telhado
                    {
                        (x, y, t) = (nx, ny, nt);
                        h = HeightM(below);
                        Shock(Math.Abs(sz - g * t), below, null, t);
                        End(ThrownLegKind.Air, t, ApexM(), wall: true);
                        RollOff(below);
                        return;
                    }
                    hit = below ?? Touching(nx, ny);
                    if (!Beyond(nx, ny)) Shock(vh / holds, hit, null, t);
                    double rise = sz - g * t, held = Beyond(nx, ny) ? 0 : rules.Friction * vh; // #1361: apertado contra a parede, o atrito come a subida: ninguém escorrega parede acima
                    vh = 0;
                    if (t > 0) End(ThrownLegKind.Air, t, ApexM(), wall: true);
                    Again();
                    if (rise > 0) sz = Math.Max(0, rise - held);
                    if (h <= 0 && sz <= 0)
                    {
                        End(ThrownLegKind.Slide, 0.05, wall: true);
                        return;
                    }
                    continue;
                }
                (x, y, h, t) = (nx, ny, nh, nt);
                if (off is not null && RoofAt(world, CellOf(x, y))?.Id.Value != off) off = null; // passou da beira
                if (vh > 0 && Bumped(x, y, h) is { } body)
                {
                    Bump(body, t);
                    End(ThrownLegKind.Air, t, ApexM(), wall: true);
                    Again();
                }
                if (inside is not null && h > HeadroomM && sz > g * t) // #1361: o teto segura quem sobe dentro de casa
                {
                    h = HeadroomM;
                    Shock(sz - g * t, inside, null, t);
                    End(ThrownLegKind.Air, t, ApexM(), wall: true);
                    (sh, sz, t) = (h, 0, 0);
                }
                if (!ground) continue;
                bool water = Wet(CellOf(x, y));
                Shock(Math.Abs(sz - g * t) * (water ? rules.WaterShare : 1), null, null, t);
                End(ThrownLegKind.Air, t, ApexM());
                vh = water ? 0 : vh * Scrape;
                return;
            }
        }

        // o telhado não segura ninguém: rola até a beira e cai na rua
        void RollOff(Building building)
        {
            vh = 0;
            var spot = new LandingGround(world, CellOf(x, y)).Spot;
            double tx = spot.X + 0.5, ty = spot.Y + 0.5, far = Math.Sqrt(Squared(tx, ty, x, y));
            int steps = Math.Max(1, (int)Math.Ceiling(far / ThrownStep));
            double ex = tx, ey = ty;
            for (int i = 1; i <= steps; i++)
            {
                double k = i / (double)steps;
                (ex, ey) = (x + (tx - x) * k, y + (ty - y) * k);
                if (BuildingGroundIndex.Covering(world, CellOf(ex, ey))?.Id != building.Id) break;
            }
            double roll = Math.Sqrt(Squared(ex, ey, x, y)) * cellM, high = h;
            (x, y) = (ex, ey);
            End(ThrownLegKind.Wade, Math.Max(0.1, roll / RollMps));
            (x, y, h) = (tx, ty, 0);
            double fall = Math.Sqrt(2 * high / g);
            Shock(g * fall, null, null, fall);
            End(ThrownLegKind.Air, fall, high / 4);
        }

        void Slide(double friction)
        {
            double brake = friction * g, v0 = vh, total = v0 * v0 / (2 * brake), done = 0;
            while (done < total)
            {
                double next = Math.Min(total, done + ThrownStep * cellM), speed = Math.Sqrt(Math.Max(0, v0 * v0 - 2 * brake * done));
                var (nx, ny) = Ahead(next - done);
                if (Barred(nx, ny, 0))
                {
                    double t = (v0 - speed) / brake;
                    if (ramps && Aside(nx, ny) is var (sx, sy)) // #1464: só o ombro pegaria na quina: sai de lado o bastante e segue
                    {
                        (x, y) = (x + sx, y + sy);
                        continue;
                    }
                    if (brakeG is not null && Along(nx, ny) is var (wx, wy)) // #1163: quem freia raspando na parede segue ao longo dela, como corria
                    {
                        if (t > 0) End(ThrownLegKind.Slide, t);
                        (v0, done) = (speed * Math.Abs(wx + wy), 0);
                        (ux, uy) = (Math.Sign(wx), Math.Sign(wy));
                        total = v0 * v0 / (2 * brake);
                        continue;
                    }
                    speed /= holds;
                    if (ramps) speed = Math.Min(speed, rules.MaxMps) / Math.Sqrt(1 + rules.Lift * rules.Lift); // #1464: como na batida, parte do choque o joga para cima: soltar nunca é pior que seguir
                    hit = inside ?? BuildingGroundIndex.Covering(world, CellOf(nx, ny)) ?? Touching(nx, ny);
                    if (!Beyond(nx, ny)) Shock(speed, hit, null, t);
                    End(ThrownLegKind.Slide, Math.Max(0.05, t), wall: true);
                    return;
                }
                (x, y, done) = (nx, ny, next);
                if (Walkable(CellOf(x, y))) good = CellOf(x, y);
                bool wet = Wet(CellOf(x, y));
                var body = wet ? null : Bumped(x, y, 0);
                if (body is null && !wet) continue;
                double seconds = (v0 - Math.Sqrt(Math.Max(0, v0 * v0 - 2 * brake * done))) / brake;
                vh = v0 - brake * seconds;
                if (body is not null) Bump(body, seconds);
                End(ThrownLegKind.Slide, Math.Max(0.05, seconds), wall: true);
                if (body is null) return;
                (v0, done) = (vh, 0);
                total = v0 * v0 / (2 * brake);
            }
            if (total > 0) End(ThrownLegKind.Slide, v0 / brake);
        }

        // barrado pelo ombro: quanto (células) sair de lado, no máximo a folga do corpo, para passar
        (double X, double Y)? Aside(double nx, double ny)
        {
            for (double off = 0.05; off <= clearance + 0.05; off += 0.05)
                foreach (int side in (ReadOnlySpan<int>)[1, -1])
                    if ((-uy * off * side, ux * off * side) is var (sx, sy) && !Barred(x + sx, y + sy, 0) && !Barred(nx + sx, ny + sy, 0)) return (sx, sy);
            return null;
        }

        // barrado na diagonal: o lado em que ainda se passa, se o rumo ia bastante para lá
        (double X, double Y)? Along(double nx, double ny) =>
            ux != 0 && uy != 0 && !HighSpeed.HeadOn((int)(ux * 1000)) && !Barred(nx, y, 0) ? (ux, 0)
            : ux != 0 && uy != 0 && !HighSpeed.HeadOn((int)(uy * 1000)) && !Barred(x, ny, 0) ? (0, uy) : null;

        Building? Touching(double nx, double ny)
        {
            Building? nearest = null;
            double best = double.MaxValue;
            var c = CellOf(nx, ny);
            for (int cy = c.Y - 1; cy <= c.Y + 1; cy++)
                for (int cx = c.X - 1; cx <= c.X + 1; cx++)
                    if (BuildingGroundIndex.Covering(world, new CellCoord(cx, cy)) is { } b
                        && Squared(Math.Clamp(nx, cx, cx + 1), Math.Clamp(ny, cy, cy + 1), nx, ny) is var d && d < best) (nearest, best) = (b, d);
            return nearest;
        }

        bool Walkable(CellCoord cell) => inside is null ? OpenGround(world, cell)
            : inside.Position is { } o && BuildingLayoutCache.Of(inside).IsWalkable(floor, new CellCoord(cell.X - o.X, cell.Y - o.Y));

        // ninguém fica na água, num vão sem saída nem em cima de um móvel: sai dali por si, e o NPC acaba no meio da célula, onde o motor o põe
        void Settle()
        {
            if (legs.Count == 0) return;
            h = 0;
            var cell = CellOf(x, y);
            if (inside is not null)
            {
                if (!Walkable(cell)) To(good);
            }
            else if (new LandingGround(world, cell) is var ground && !ground.Fits(cell)) To(ground.Spot);
            if (npc.Fine is not null) return;
            cell = CellOf(x, y);
            var last = legs[^1];
            legs[^1] = last with { X = cell.X * FinePose.PerCell + 500, Y = cell.Y * FinePose.PerCell + 500 };
            (x, y) = (cell.X + 0.5, cell.Y + 0.5);
        }

        void To(CellCoord cell)
        {
            double meters = Math.Sqrt(Squared(cell.X + 0.5, cell.Y + 0.5, x, y)) * cellM;
            (x, y) = (cell.X + 0.5, cell.Y + 0.5);
            End(ThrownLegKind.Wade, Math.Max(0.3, meters / WadeMps));
        }
    }

    /// <summary>#1464: quantos metros o corpo inteiro, com a largura dele, desliza deste ponto (células) até um prédio ou carro o barrar, até <paramref name="most"/>.</summary>
    internal static double SlideM(WorldState world, Npc npc, double x, double y, double ux, double uy, double most)
    {
        double clearance = StandingCells(world, npc), cellM = world.Players.CellM, was = Gap(world, x, y, 0, clearance);
        var cars = Objects.ParkedCars.Of(world, npc, many: true);
        for (double gone = ThrownStep; gone * cellM < most; gone += ThrownStep)
        {
            double nx = x + ux * gone, ny = y + uy * gone, gap = Gap(world, nx, ny, 0, clearance);
            if (gap < clearance && !Passes(was, gap, clearance) || cars.Bar(CellOf(nx - ux * ThrownStep, ny - uy * ThrownStep), CellOf(nx, ny))) return (gone - ThrownStep) * cellM;
            was = gap;
        }
        return most;
    }

    private static CellCoord CellOf(double x, double y) => new((int)Math.Floor(x), (int)Math.Floor(y));

    /// <summary>Quem está perto o bastante para estar no caminho, no mesmo espaço, por id: onde está e a que altura.</summary>
    private static List<(Npc Npc, double X, double Y, double H)> Near(WorldState world, Npc npc, Building? inside, int floor, (double X, double Y) from, long? pusher, double meters)
    {
        var near = new List<(Npc, double, double, double)>();
        double reach = meters / world.Players.CellM + 1;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (other.Id == npc.Id || other.Id.Value == pusher || !Impacts.CanBeMoved(world, other) || Impacts.BearerOf(world, other) is not null) continue; // no colo: quem o leva é que está no caminho
            var (x, y) = PlayerCombat.Where(world, other);
            if (Squared(x, y, from.X, from.Y) > reach * reach || PlayerGround.InsideBuilding(world, other) != inside?.Id.Value || inside is not null && PlayerGround.FloorOf(other) != floor) continue;
            near.Add((other, x, y, HeightM(world, other)));
        }
        near.Sort((a, b) => a.Item1.Id.Value.CompareTo(b.Item1.Id.Value));
        return near;
    }

    /// <summary>Tira do ar, da parede ou da viagem quem um impacto pega, sem o pôr no chão: o trajeto do impacto começa dali.</summary>
    internal static void Snatch(WorldState world, TickContext ctx, Npc npc)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { Runtime: not null } carrier) return;
        PowerCommands.StopCharge(world, ctx, npc);
        if (AirOf(world, npc) is null) return;
        carrier = world.CarrierOf(npc.Id)!;
        PowerEnergy.Commit(world, npc, carrier with { Runtime = PowerEnergy.Settled(world, carrier) with { Air = null } });
        PowerForms.Reschedule(world, ctx, npc);
    }
}
