using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

// #825: a parede e o telhado. O corpo sobe por fora, encostado, na célula da rua; passa a beira e fica de pé na célula coberta, na altura do alto da
// parede. O telhado é chão para quem escala: pousa nele, anda até a beira e dali desce, salta ou voa.
public static partial class PowerMobility
{
    private const double ClingSlack = 0.05; // quanto, em células, quem anda pela parede se afasta dela

    /// <summary>O poder de escalar que age agora nesta pessoa (o mais rápido), ou nulo.</summary>
    internal static (string PowerId, PowerClimb Climb)? ClimbOf(WorldState world, Npc npc)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier || carrier.Runtime?.WeakenedBy is not null) return null;
        (string, PowerClimb Climb)? best = null;
        foreach (var power in PowerEffects.Powers(world, carrier))
            foreach (string effect in PowerEffects.Effects(world, carrier, power, power.Effects))
                if (ClimbMechanic.Climb.TryParse(effect, out var climb) && (best is not { } had || climb.Mps > had.Climb.Mps)) best = (power.Id, climb);
        return best;
    }

    /// <summary>A escalada que este poder já sustenta, ou nulo.</summary>
    internal static PowerClimb? Climbing(WorldState world, Npc npc, string powerId)
    {
        if (AirOf(world, npc) is not { Kind: PowerAir.Climb } air || air.PowerId != powerId || PowerEffects.Find(world, powerId) is not { } power) return null;
        foreach (string effect in power.Effects)
            if (ClimbMechanic.Climb.TryParse(effect, out var climb)) return climb;
        return null;
    }

    /// <summary>Está de pé no telhado em que subiu ou pousou (ou descendo sobre ele)?</summary>
    public static bool OnRoof(WorldState world, Npc npc) => AirOf(world, npc) is { Kind: PowerAir.Climb } air && OnRoof(world, npc, air);

    /// <summary>#1361: está num telhado a que o embalo o levou, sem poder que o desça: dali só se sai caindo.</summary>
    internal static bool Stranded(WorldState world, Npc npc)
    {
        if (!OnRoof(world, npc) || ClimbOf(world, npc) is not null || world.CarrierOf(npc.Id) is not { } carrier) return false;
        foreach (string effect in PowerEffects.Of(world, carrier)) if (Mechanics.AscendMechanic.Ascend.TryParse(effect, out _)) return false;
        return true;
    }

    private static bool OnRoof(WorldState world, Npc npc, PowerAir air) => RoofAt(world, PlayerGround.PoseOf(world, npc))?.Id.Value == air.AnchorBuilding;

    /// <summary>O ponto da parede em que o corpo está grudado (células), para quem o desenha; nulo no telhado e para quem não escala.</summary>
    public static (double X, double Y)? HoldOf(WorldState world, Npc npc)
    {
        if (AirOf(world, npc) is not { Kind: PowerAir.Climb, AnchorBuilding: { } id } || world.FindBuilding(new BuildingId(id)) is not { Position: { } at } building) return null;
        var (x, y) = PlayerCombat.Where(world, npc);
        return Edge(building, at, x, y);
    }

    /// <summary>O prédio em cujo telhado se pode pisar nesta célula, ou nulo.</summary>
    private static Building? RoofAt(WorldState world, CellCoord cell) =>
        world.IsExtraordinaryConstructCell(cell) ? null : BuildingGroundIndex.Covering(world, cell);

    /// <summary>O telhado embaixo de quem voa e sabe escalar.</summary>
    private static Building? RoofUnder(WorldState world, Npc npc) => ClimbOf(world, npc) is null ? null : RoofAt(world, PlayerGround.PoseOf(world, npc));

    private static bool GoingOver(PowerAir air) => air.Kind == PowerAir.Climb && air.ToX != 0;

    /// <summary>Entre as quatro células ao lado, a que serve mais perto da mira (ou do corpo); empate: menor Y, depois menor X.</summary>
    private static CellCoord? Beside(WorldState world, Npc npc, CellCoord? target, Func<CellCoord, bool> fits)
    {
        var here = PlayerGround.PoseOf(world, npc);
        var (x, y) = target is { } aim ? (aim.X + 0.5, aim.Y + 0.5) : PlayerCombat.Where(world, npc);
        CellCoord? best = null;
        double nearest = double.MaxValue;
        foreach (var (dx, dy) in (ReadOnlySpan<(int, int)>)[(0, -1), (-1, 0), (1, 0), (0, 1)])
        {
            var cell = new CellCoord(here.X + dx, here.Y + dy);
            if (Squared(cell.X + 0.5, cell.Y + 0.5, x, y) is var distance && distance < nearest && fits(cell)) (best, nearest) = (cell, distance);
        }
        return best;
    }

    // --- subir ---

    internal static Result<PowerLaunch> PlanClimb(WorldState world, Npc npc, string powerId, PowerClimb climb, CellCoord? target, double? heightM)
    {
        if (Grounded(world, npc, perched: false) is { } refused) return Result<PowerLaunch>.Fail(refused);
        if (heightM <= 0) return Result<PowerLaunch>.Fail("z: a altura na parede é maior que 0");
        var wanted = target is { } aim ? RoofAt(world, aim)?.Id : null;
        if (!OpenGround(world, PlayerGround.PoseOf(world, npc)) || target is not null && wanted is null
            || Beside(world, npc, target, c => RoofAt(world, c) is { } wall && (wanted is null || wall.Id == wanted)) is not { } roof)
            return Result<PowerLaunch>.Fail("movement: nenhuma parede ao alcance da mão");
        return Result<PowerLaunch>.Ok(new(ClimbAir(world, npc, powerId, climb, RoofAt(world, roof)!, roof, 0, heightM ?? double.MaxValue), null));
    }

    /// <summary>De <paramref name="fromM"/> até a altura pedida; do alto da parede para cima, passa a beira e pisa no telhado.</summary>
    private static PowerAir ClimbAir(WorldState world, Npc npc, string powerId, PowerClimb climb, Building building, CellCoord? roof, double fromM, double wantedM)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        double top = HeightM(building), to = Math.Min(top, wantedM);
        var air = new PowerAir(powerId, PowerAir.Climb, now, now + ClimbMs(Math.Abs(to - fromM), climb.Mps), Cm(fromM), Cm(to))
        {
            ClimbMps = climb.Mps,
            EnergyPerSecond = to > 0 ? PowerMastery.InAir(world, npc.Id, powerId, climb.EnergyPerSecond) : 0,
            AnchorBuilding = building.Id.Value,
        };
        if (wantedM < top || roof is not { } cell) return air;
        const double inside = 0.25; // pisa logo depois da beira
        var (x, y) = PlayerCombat.Where(world, npc);
        return air with
        {
            ToX = (long)Math.Round(Math.Clamp(x, cell.X + inside, cell.X + 1 - inside) * FinePose.PerCell),
            ToY = (long)Math.Round(Math.Clamp(y, cell.Y + inside, cell.Y + 1 - inside) * FinePose.PerCell),
        };
    }

    /// <summary>Encosta o corpo na parede, parado: quem viajava ou andava para aqui.</summary>
    private static void Press(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.CurrentAction == ActionType.Travel)
        {
            var here = PlayerGround.PoseOf(world, npc);
            npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            var left = npc.CurrentLocation;
            npc.MoveTo(here, ctx.CurrentTick);
            LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, left, ctx.CurrentTick); // #201
        }
        if (npc.Fine is not { } pose) return;
        var (x, y) = PlayerCombat.Where(world, npc);
        if (HoldOf(world, npc) is { } hold)
        {
            double clearance = StandingCells(world, npc), dx = x - hold.X, dy = y - hold.Y;
            if (Math.Abs(dx) >= Math.Abs(dy)) x = hold.X + Math.Sign(dx) * clearance;
            else y = hold.Y + Math.Sign(dy) * clearance;
        }
        npc.SetFine(pose with
        {
            X = (long)Math.Round(x * FinePose.PerCell),
            Y = (long)Math.Round(y * FinePose.PerCell),
            HeadingX = 0,
            HeadingY = 0,
            Run = false,
            AtMs = world.CurrentDate.TotalMilliseconds,
        });
    }

    /// <summary>Chegou ao alto da parede: pisa no telhado. Se ele já não está lá, escorrega.</summary>
    private static void StepOver(WorldState world, TickContext ctx, Npc npc, PowerAir air)
    {
        var cell = new CellCoord((int)(air.ToX / FinePose.PerCell), (int)(air.ToY / FinePose.PerCell));
        if (RoofAt(world, cell) is not { } roof || roof.Id.Value != air.AnchorBuilding)
        {
            Slip(world, ctx, npc, air);
            return;
        }
        Place(world, ctx, npc, cell, (air.ToX, air.ToY));
        Stand(world, ctx, npc, (air.PowerId, new PowerClimb(air.ClimbMps, 0)), roof, HeightM(roof), 0);
    }

    /// <summary>De pé no telhado, ou descendo sobre ele desde <paramref name="fromM"/>. Ali o corpo não gasta energia.</summary>
    private static void Stand(WorldState world, TickContext ctx, Npc npc, (string PowerId, PowerClimb Climb) by, Building roof, double fromM, long ms)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var carrier = world.CarrierOf(npc.Id)!;
        PowerEnergy.Commit(world, npc, carrier with
        {
            Runtime = PowerEnergy.Settled(world, carrier) with
            {
                Air = new PowerAir(by.PowerId, PowerAir.Climb, now, now + ms, Cm(fromM), Cm(HeightM(roof))) { ClimbMps = by.Climb.Mps, AnchorBuilding = roof.Id.Value },
            },
        });
        PowerForms.Reschedule(world, ctx, npc);
    }

    /// <summary>Quem voa sobre um telhado e sabe escalar pousa nele.</summary>
    private static void Alight(WorldState world, TickContext ctx, Npc npc, PowerAir air, Building roof)
    {
        double from = HeightM(air, world.CurrentDate.TotalMilliseconds);
        Stand(world, ctx, npc, ClimbOf(world, npc)!.Value, roof, from, ClimbMs(Math.Abs(from - HeightM(roof)), air.ClimbMps > 0 ? air.ClimbMps : FallMps));
    }

    // --- na parede e no telhado ---

    /// <summary>Por que quem escala não vai a esta altura, ou nulo. Só lê.</summary>
    internal static string? ClimbRefusal(WorldState world, Npc npc, CellCoord? target, double heightM)
    {
        if (heightM < 0) return "z: a altura começa em 0";
        if (PowerCombat.IsHeld(world, npc)) return $"{PlayerCommands.Conflict} movement: {npc.Name} está {PowerCombat.HeldWord(npc)}";
        var air = AirOf(world, npc)!;
        if (world.FindBuilding(new BuildingId(air.AnchorBuilding ?? 0)) is not { } building) return $"{PlayerCommands.Conflict} movement: a parede não está mais ali";
        if (!OnRoof(world, npc, air)) return heightM <= 0 ? DeadEnd(world, npc, air, _ => PlayerGround.PoseOf(world, npc)) : null;
        if (PowerEmissions.WeaknessOf(world, npc, world.CarrierOf(npc.Id)!, air.PowerId) is { } type) return $"{PlayerCommands.Conflict} powerId: '{type}' enfraquece {npc.Name}";
        double top = HeightM(building);
        return heightM >= top ? string.Create(CultureInfo.InvariantCulture, $"{PlayerCommands.Conflict} z: já está no telhado, a {top} m")
            : Beside(world, npc, target, c => OpenGround(world, c)) is null ? $"{PlayerCommands.Conflict} movement: chegue à beira do telhado para descer"
            : heightM <= 0 ? DeadEnd(world, npc, air, ground => StreetBeside(world, npc, target, ground)) : null;
    }

    /// <summary>#1019: por que não se desce até o chão por aqui, ou nulo: lá embaixo é um vão fechado e outra beira do mesmo telhado dá para a rua.</summary>
    private static string? DeadEnd(WorldState world, Npc npc, PowerAir air, Func<LandingGround, CellCoord?> below)
    {
        var ground = new LandingGround(world, PlayerGround.PoseOf(world, npc));
        return below(ground) is { } street && ground.Closed(street) && EdgeRun(world, npc, air, ground.Safe) is not null
            ? $"{PlayerCommands.Conflict} movement: ali embaixo é um vão sem saída a pé; desça por outra beira" : null;
    }

    /// <summary>A célula da rua por onde se passa a beira do telhado: a segura mais perto da mira ou, sem ela, a aberta.</summary>
    private static CellCoord? StreetBeside(WorldState world, Npc npc, CellCoord? target, LandingGround ground) =>
        Beside(world, npc, target, ground.Safe) ?? Beside(world, npc, target, c => OpenGround(world, c));

    /// <summary>Já conferido: vai pela parede até a altura; do telhado, passa a beira para fora antes.</summary>
    internal static void ClimbTo(WorldState world, TickContext ctx, Npc npc, PowerClimb climb, CellCoord? target, double heightM)
    {
        if (AirOf(world, npc) is not { Kind: PowerAir.Climb } air || world.FindBuilding(new BuildingId(air.AnchorBuilding ?? 0)) is not { } building) return;
        double from = HeightM(air, world.CurrentDate.TotalMilliseconds);
        if (OnRoof(world, npc, air))
        {
            if ((heightM > 0 && target is not null ? Beside(world, npc, target, c => OpenGround(world, c)) // vai ficar na parede para a qual mirou
                : StreetBeside(world, npc, target, new LandingGround(world, PlayerGround.PoseOf(world, npc)))) is not { } street) return;
            PassEdge(world, ctx, npc, street);
        }
        var roof = Beside(world, npc, null, c => RoofAt(world, c)?.Id == building.Id);
        var carrier = world.CarrierOf(npc.Id)!;
        PowerEnergy.Commit(world, npc, carrier with
        {
            Runtime = PowerEnergy.Settled(world, carrier) with { Air = ClimbAir(world, npc, air.PowerId, climb, building, roof, from, heightM) },
        });
        Press(world, ctx, npc);
        PowerForms.Reschedule(world, ctx, npc);
    }

    /// <summary>Passa a beira do telhado para fora, sobre a célula da rua ao lado.</summary>
    private static void PassEdge(WorldState world, TickContext ctx, Npc npc, CellCoord street)
    {
        const double skin = 0.01;
        var (x, y) = PlayerCombat.Where(world, npc);
        Place(world, ctx, npc, street, ((long)Math.Round(Math.Clamp(x, street.X + skin, street.X + 1 - skin) * FinePose.PerCell),
            (long)Math.Round(Math.Clamp(y, street.Y + skin, street.Y + 1 - skin) * FinePose.PerCell)));
    }

    /// <summary>O passo solto de quem escala: no telhado, só sobre o mesmo prédio; na parede, só encostado nela.</summary>
    private static bool Crawls(WorldState world, Npc npc, PowerAir air, (double X, double Y) from, (double X, double Y) to)
    {
        var cell = new CellCoord((int)Math.Floor(to.X), (int)Math.Floor(to.Y));
        if (OnRoof(world, npc, air)) return RoofAt(world, cell)?.Id.Value == air.AnchorBuilding;
        if (RisesByMomentum(world, npc, air)) return false;
        if (!OpenGround(world, cell) || air.AnchorBuilding is not { } anchor) return false;
        double clearance = StandingCells(world, npc), reach = clearance + ClingSlack;
        if (!Passes(Gap(world, from.X, from.Y, 0, clearance), Gap(world, to.X, to.Y, 0, clearance), clearance)) return false;
        for (int y = cell.Y - 1; y <= cell.Y + 1; y++)
            for (int x = cell.X - 1; x <= cell.X + 1; x++)
                if (BuildingGroundIndex.Covering(world, new CellCoord(x, y))?.Id.Value == anchor
                    && Squared(Math.Clamp(to.X, x, x + 1), Math.Clamp(to.Y, y, y + 1), to.X, to.Y) <= reach * reach) return true;
        return false;
    }

    /// <summary>Perdeu o que o segurava: da parede, escorrega até a rua. No telhado fica de pé, a não ser que não tenha mais o poder: aí cai.</summary>
    private static void Slip(WorldState world, TickContext ctx, Npc npc, PowerAir air)
    {
        if (!OnRoof(world, npc, air))
        {
            var here = PlayerGround.PoseOf(world, npc);
            var ground = new LandingGround(world, here);
            if (!ground.Fits(here)) Drop(world, ctx, npc, air with { ClimbMps = FallMps }, ground);
            else if (air.ToCm > 0) Turn(world, ctx, npc, air with { ClimbMps = FallMps, ToX = 0, ToY = 0 }, 0, 0);
        }
        else if (Lost(world, npc, air)) FallOff(world, ctx, npc, air);
    }

    private static bool Lost(WorldState world, Npc npc, PowerAir air) =>
        world.CarrierOf(npc.Id) is not { IsManifested: true } carrier || !PowerEffects.Has(world, carrier, air.PowerId);

    /// <summary>Do meio do telhado rumo à beira que dá para a rua, andando só sobre ele (a planta pode ter braços, e o vizinho colado ser mais alto): em
    /// linha reta até onde o caminho deixa; de lá segue. Nulo se nenhuma beira dá para uma célula que <paramref name="serves"/>.</summary>
    private static PowerLaunch? EdgeRun(WorldState world, Npc npc, PowerAir air, Func<CellCoord, bool> serves)
    {
        const double mps = 4;
        bool Mine(CellCoord cell) => RoofAt(world, cell)?.Id.Value == air.AnchorBuilding;
        var here = PlayerGround.PoseOf(world, npc);
        var from = PlayerCombat.Where(world, npc);
        var came = new Dictionary<CellCoord, CellCoord> { [here] = here };
        var open = new Queue<CellCoord>([here]);
        CellCoord? edge = null;
        while (edge is null && open.TryDequeue(out var cell))
            foreach (var (dx, dy) in (ReadOnlySpan<(int, int)>)[(0, -1), (-1, 0), (1, 0), (0, 1)])
            {
                var next = new CellCoord(cell.X + dx, cell.Y + dy);
                if (cell != here && serves(next)) edge ??= cell;
                else if (Mine(next) && came.TryAdd(next, cell)) open.Enqueue(next);
            }
        if (edge is not { } to) return null;
        while (came[to] != here && !Straight(from, to, Mine)) to = came[to];
        double height = HeightM(air, world.CurrentDate.TotalMilliseconds), far = Math.Sqrt(Squared(to.X + 0.5, to.Y + 0.5, from.X, from.Y));
        return new(ArcAir(air.PowerId, PowerAir.Leap, world.CurrentDate.TotalMilliseconds, ClimbMs(far * world.Players.CellM, mps), from, to, height, height, 0), to);
    }

    /// <summary>A reta até o meio da célula passa só por células que servem?</summary>
    private static bool Straight((double X, double Y) from, CellCoord to, Func<CellCoord, bool> fits)
    {
        double dx = to.X + 0.5 - from.X, dy = to.Y + 0.5 - from.Y;
        int steps = (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) * 16);
        for (int i = 1; i <= steps; i++)
            if (!fits(new CellCoord((int)Math.Floor(from.X + dx * i / steps), (int)Math.Floor(from.Y + dy * i / steps)))) return false;
        return true;
    }

    /// <summary>Da beira, cai rente à parede; do meio do telhado, corre até a beira primeiro, na altura em que está (<see cref="OnDue"/> o derruba lá).</summary>
    private static void FallOff(WorldState world, TickContext ctx, Npc npc, PowerAir air)
    {
        var ground = new LandingGround(world, PlayerGround.PoseOf(world, npc));
        if (Beside(world, npc, null, ground.Fits) is { } street)
        {
            PassEdge(world, ctx, npc, street);
            Press(world, ctx, npc);
        }
        else if (EdgeRun(world, npc, air, ground.Fits) is { } run)
        {
            Begin(world, ctx, npc, run);
            return;
        }
        else
        {
            Drop(world, ctx, npc, air with { ClimbMps = FallMps }, ground);
            return;
        }
        Turn(world, ctx, npc, air with { Kind = PowerAir.Flight, AnchorBuilding = null, ClimbMps = FallMps }, 0, 0);
    }

    /// <summary>De hora em hora, e quando algo muda: quem perdeu o poder, a parede ou o sono desce; o NPC, passado o susto, também, e quem está enfraquecido no telhado cai na hora seguinte. O telhado que subiu ou
    /// baixou de andar leva quem está nele.</summary>
    private static void HoldClimb(WorldState world, TickContext ctx, Npc npc, PowerAir air, bool hourly)
    {
        bool leaves = hourly && npc.ControllerId is null && !PowerCombat.IsHeld(world, npc);
        if (!OnRoof(world, npc, air))
        {
            if (Lost(world, npc, air) || npc.CurrentAction == ActionType.Sleep || Beside(world, npc, null, c => RoofAt(world, c)?.Id.Value == air.AnchorBuilding) is null)
                Slip(world, ctx, npc, air);
            else if (leaves && air.ToCm > 0 && Climbing(world, npc, air.PowerId) is { } down) ClimbTo(world, ctx, npc, down, null, 0);
            return;
        }
        var roof = RoofAt(world, PlayerGround.PoseOf(world, npc))!;
        if (Lost(world, npc, air)) FallOff(world, ctx, npc, air);
        else if (Cm(HeightM(roof)) != air.ToCm) Stand(world, ctx, npc, (air.PowerId, new PowerClimb(air.ClimbMps, 0)), roof, HeightM(roof), 0);
        else if (hourly && ClimbOf(world, npc) is null && !PowerCombat.IsHeld(world, npc) && !(npc.ControllerId is not null && world.Players.Fast is { RampS: > 0 } && SprintOf(world, npc) is not null)) FallOff(world, ctx, npc, air); // enfraquecido por algo que não sai dali: não espera para sempre
        else if (leaves && Climbing(world, npc, air.PowerId) is { } climb)
        {
            if (Beside(world, npc, null, new LandingGround(world, PlayerGround.PoseOf(world, npc)).Fits) is not null) ClimbTo(world, ctx, npc, climb, null, 0);
            else FallOff(world, ctx, npc, air);
        }
    }
}
