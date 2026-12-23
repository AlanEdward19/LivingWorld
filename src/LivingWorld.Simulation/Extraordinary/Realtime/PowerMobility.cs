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

/// <summary>Um lançamento já conferido: o estado no ar e, no arco, a célula em que pousa.</summary>
public readonly record struct PowerLaunch(PowerAir Air, CellCoord? Landing);

/// <summary>ADR-0073: o corpo fora do chão, igual para jogador e NPC. A altura e o ponto no ar são conta sobre o instante (nada por
/// tick); o pouso é um evento em ms. Prédio mais alto que o corpo barra: quem voa não entra na célula, quem salta pousa antes dela.
/// Pousar é sempre em chão aberto.</summary>
public static partial class PowerMobility
{
    private const int MaxLandingSearch = 64;

    public static PowerAir? AirOf(WorldState world, Npc npc) =>
        world.Extraordinary.Enabled && npc.IsAlive ? world.CarrierOf(npc.Id)?.Runtime?.Air : null;

    /// <summary>Altura do corpo agora (m): a do estado no ar; a do cruzeiro de quem viaja voando; 0 no chão.</summary>
    public static double HeightM(WorldState world, Npc npc)
    {
        if (!world.Extraordinary.Enabled || !npc.IsAlive || world.CarrierOf(npc.Id) is not { } carrier) return 0;
        return carrier.Runtime?.Air is { } air ? HeightM(air, world.CurrentDate.TotalMilliseconds) : CruiseM(world, npc, carrier);
    }

    internal static double HeightM(PowerAir air, long now)
    {
        double t = Fraction(air, now);
        return (air.FromCm + (air.ToCm - air.FromCm) * t + 4 * air.ApexCm * t * (1 - t)) / 100.0;
    }

    private static double Fraction(PowerAir air, long now) =>
        air.EndMs <= air.StartMs ? 1 : Math.Clamp((now - air.StartMs) / (double)(air.EndMs - air.StartMs), 0, 1);

    /// <summary>O ponto do corpo em arco agora, em células; nulo para quem não está num salto nem numa amarra.</summary>
    internal static (double X, double Y)? ArcPoint(WorldState world, Npc npc)
    {
        if (AirOf(world, npc) is not { } air || air.Kind == PowerAir.Flight) return null;
        double t = Fraction(air, world.CurrentDate.TotalMilliseconds);
        return ((air.FromX + (air.ToX - air.FromX) * t) / FinePose.PerCell, (air.FromY + (air.ToY - air.FromY) * t) / FinePose.PerCell);
    }

    /// <summary>Altura (m) do que está de pé na célula: o prédio concluído ou a construção de um poder; 0 = chão aberto.</summary>
    public static double ObstacleM(WorldState world, CellCoord cell)
    {
        double built = BuildingGroundIndex.Covering(world, cell) is { } building ? HeightM(building) : 0;
        return world.IsExtraordinaryConstructCell(cell) ? Math.Max(built, WorldScale.FloorMeters) : built;
    }

    internal static double HeightM(Building building) => BuildingLayoutCache.Of(building).Layout.Floors * WorldScale.FloorMeters;

    private static bool OpenGround(WorldState world, CellCoord cell) => world.Map.TryGetCell(cell, out _) && ObstacleM(world, cell) <= 0;

    // --- partir ---

    /// <summary>Por que o corpo não sai do chão daqui, ou nulo.</summary>
    private static string? Grounded(WorldState world, Npc npc)
    {
        if (AirOf(world, npc) is not null) return $"movement: {npc.Name} já está no ar";
        if (PowerCombat.IsHeld(world, npc)) return $"movement: {npc.Name} está {LivingWorld.Domain.Objects.Gendered.Pick("preso", "presa", npc.Sex)}";
        if (npc.Interior is not null || PlayerGround.InsideBuilding(world, npc) is not null) return "movement: precisa de céu aberto";
        return null;
    }

    internal static Result<PowerLaunch> PlanAscent(WorldState world, Npc npc, string powerId, PowerAscend ascend, double? heightM)
    {
        if (Grounded(world, npc) is { } refused) return Result<PowerLaunch>.Fail(refused);
        double height = heightM ?? ascend.MaxM;
        if (height <= 0 || height > ascend.MaxM)
            return Result<PowerLaunch>.Fail(string.Create(CultureInfo.InvariantCulture, $"z: a altura vai de 0 a {ascend.MaxM} m"));
        long now = world.CurrentDate.TotalMilliseconds;
        return Result<PowerLaunch>.Ok(new(new PowerAir(powerId, PowerAir.Flight, now, now + ClimbMs(height, ascend.ClimbMps), 0, Cm(height))
        {
            ClimbMps = ascend.ClimbMps,
            EnergyPerSecond = ascend.EnergyPerSecond,
        }, null));
    }

    internal static Result<PowerLaunch> PlanLeap(WorldState world, Npc npc, string powerId, PowerLeap leap, CellCoord? target)
    {
        if (AimRefusal(world, npc, target, leap.RangeM) is { } refused) return Result<PowerLaunch>.Fail(refused);
        // o tempo no ar é o da queda livre do ápice, subida e descida: 2·√(2h/g)
        double seconds = 2 * Math.Sqrt(2 * leap.ApexM / StandardGravity);
        return Arc(world, npc, powerId, PowerAir.Leap, target!.Value, leap.ApexM, _ => seconds, null);
    }

    internal static Result<PowerLaunch> PlanTether(WorldState world, Npc npc, string powerId, PowerTether tether, CellCoord? target)
    {
        if (AimRefusal(world, npc, target, 2 * tether.RangeM) is { } refused) return Result<PowerLaunch>.Fail(refused);
        if (Anchor(world, npc, tether, target!.Value) is not { } anchor)
            return Result<PowerLaunch>.Fail(string.Create(CultureInfo.InvariantCulture,
                $"movement: nenhum prédio de ao menos {tether.MinHeightM} m ao alcance do fio"));
        return Arc(world, npc, powerId, PowerAir.Tether, target.Value, HeightM(anchor) / 2, meters => meters / tether.Mps, anchor);
    }

    private const double StandardGravity = 9.81;

    /// <summary>Por que o corpo não salta daqui até a célula, ou nulo.</summary>
    private static string? AimRefusal(WorldState world, Npc npc, CellCoord? target, double rangeM)
    {
        if (Grounded(world, npc) is { } refused) return refused;
        if (target is not { } cell) return "x, y: diga onde pousar";
        var (x, y) = PlayerCombat.Where(world, npc);
        double dx = cell.X + 0.5 - x, dy = cell.Y + 0.5 - y;
        double meters = Math.Sqrt(dx * dx + dy * dy) * world.Players.CellM;
        return meters <= rangeM ? null : string.Create(CultureInfo.InvariantCulture, $"x, y: longe demais (a {meters:0.0} m; alcança {rangeM:0.0} m)");
    }

    /// <summary>O prédio em que o fio prende: alcança o corpo e o alvo e tem a altura; o mais alto, e o de menor id no empate.</summary>
    private static Building? Anchor(WorldState world, Npc npc, PowerTether tether, CellCoord target)
    {
        var (x, y) = PlayerCombat.Where(world, npc);
        double range = tether.RangeM / world.Players.CellM;
        long hour = world.CurrentDate.TotalHours;
        Building? best = null;
        double bestHeight = 0;
        foreach (var building in world.Buildings)
        {
            if (building.Position is not { } at || building.CompletedAtTick > hour) continue;
            var door = PlayerGround.DoorOf(building)!.Value.Door;
            if (Squared(door, x, y) > range * range || Squared(door, target.X + 0.5, target.Y + 0.5) > range * range) continue;
            double height = HeightM(building);
            if (height < tether.MinHeightM || height < bestHeight || height == bestHeight && best is not null && best.Id.Value < building.Id.Value) continue;
            best = building;
            bestHeight = height;
        }
        return best;

        static double Squared(CellCoord cell, double px, double py) => (cell.X + 0.5 - px) * (cell.X + 0.5 - px) + (cell.Y + 0.5 - py) * (cell.Y + 0.5 - py);
    }

    /// <summary>O arco até o alvo: em cada quarto de célula, o que está de pé ali e passa da altura do corpo o barra, e ele pousa na última
    /// célula aberta antes; sem nenhuma, não sai.</summary>
    private static Result<PowerLaunch> Arc(WorldState world, Npc npc, string powerId, string kind, CellCoord target, double apexM,
        Func<double, double> seconds, Building? anchor)
    {
        var (sx, sy) = PlayerCombat.Where(world, npc);
        var start = new CellCoord((int)Math.Floor(sx), (int)Math.Floor(sy));
        double dx = target.X + 0.5 - sx, dy = target.Y + 0.5 - sy;
        double length = Math.Sqrt(dx * dx + dy * dy);
        int steps = Math.Max(1, (int)Math.Ceiling(length * 4));
        CellCoord landing = start;
        double landed = 0;
        for (int i = 1; i <= steps; i++)
        {
            double t = i / (double)steps;
            var cell = new CellCoord((int)Math.Floor(sx + dx * t), (int)Math.Floor(sy + dy * t));
            if (!world.Map.TryGetCell(cell, out _)) break;
            double obstacle = ObstacleM(world, cell);
            if (obstacle <= 0) (landing, landed) = (cell, t);
            else if (anchor is null || BuildingGroundIndex.Covering(world, cell)?.Id != anchor.Id)
            {
                if (4 * apexM * t * (1 - t) <= obstacle) break;
            }
        }
        if (landing == start) return Result<PowerLaunch>.Fail("movement: sem espaço para o arco (prédio ou borda no caminho)");
        long now = world.CurrentDate.TotalMilliseconds;
        double meters = length * landed * world.Players.CellM;
        long ms = Math.Max(100, (long)Math.Round(seconds(meters) * 1000));
        return Result<PowerLaunch>.Ok(new(new PowerAir(powerId, kind, now, now + ms, 0, 0)
        {
            ApexCm = Cm(apexM),
            FromX = (long)Math.Round(sx * FinePose.PerCell),
            FromY = (long)Math.Round(sy * FinePose.PerCell),
            ToX = landing.X * FinePose.PerCell + 500,
            ToY = landing.Y * FinePose.PerCell + 500,
            AnchorBuilding = anchor?.Id.Value,
        }, landing));
    }

    /// <summary>O corpo sai do chão: para de andar (no arco) e o pouso fica marcado.</summary>
    internal static void Begin(WorldState world, TickContext ctx, Npc npc, PowerLaunch launch)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier) return;
        long now = world.CurrentDate.TotalMilliseconds;
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = PowerEnergy.Settled(world, npc, carrier) with { Air = launch.Air } });
        if (launch.Landing is not null)
        {
            if (npc.CurrentAction == ActionType.Travel && npc.ControllerId is null) npc.SetCurrentActionAtMs(ActionType.Idle, now);
            if (npc.Fine is { } pose) npc.SetFine(pose with { HeadingX = 0, HeadingY = 0, Run = false, AtMs = now });
        }
        PowerForms.Reschedule(world, ctx, npc);
    }

    // --- no ar ---

    /// <summary>Muda a altura do voo, ou desce até o chão com zero. Sobre prédio não se desce abaixo dele.</summary>
    internal static Result<Unit> ChangeHeight(WorldState world, TickContext ctx, Npc npc, PowerAscend ascend, double heightM)
    {
        if (AirOf(world, npc) is not { Kind: PowerAir.Flight } air) return Result<Unit>.Fail($"{PlayerCommands.Conflict} z: {npc.Name} não está voando");
        if (heightM < 0 || heightM > ascend.MaxM)
            return Result<Unit>.Fail(string.Create(CultureInfo.InvariantCulture, $"z: a altura vai de 0 a {ascend.MaxM} m"));
        double under = ObstacleM(world, PlayerGround.PoseOf(world, npc));
        if (under > 0 && heightM <= under)
            return Result<Unit>.Fail(string.Create(CultureInfo.InvariantCulture, $"{PlayerCommands.Conflict} z: há um prédio de {under} m embaixo"));
        Turn(world, ctx, npc, air, heightM, air.EnergyPerSecond);
        return Result<Unit>.Ok(Unit.Value);
    }

    private static void Turn(WorldState world, TickContext ctx, Npc npc, PowerAir air, double heightM, double energyPerSecond)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        double from = HeightM(air, now);
        var carrier = world.CarrierOf(npc.Id)!;
        world.UpsertExtraordinaryCarrier(carrier with
        {
            Runtime = PowerEnergy.Settled(world, npc, carrier) with
            {
                Air = air with
                {
                    StartMs = now,
                    EndMs = now + ClimbMs(Math.Abs(heightM - from), air.ClimbMps),
                    FromCm = Cm(from),
                    ToCm = Cm(heightM),
                    EnergyPerSecond = energyPerSecond,
                    DueMs = 0,
                },
            },
        });
        PowerForms.Reschedule(world, ctx, npc);
    }

    /// <summary>O voo não se sustenta (sem energia, sem o poder, dormiu): desce no chão aberto mais perto.</summary>
    internal static void ForceDown(WorldState world, TickContext ctx, Npc npc)
    {
        if (AirOf(world, npc) is not { Kind: PowerAir.Flight, ToCm: > 0 } air) return;
        var here = PlayerGround.PoseOf(world, npc);
        if (!OpenGround(world, here)) Place(world, ctx, npc, NearestOpen(world, here), null);
        Turn(world, ctx, npc, air, 0, 0);
    }

    /// <summary>De hora em hora e quando a forma acaba: quem perdeu o poder, dorme, ou é NPC já sem viagem, desce.</summary>
    internal static void CheckHold(WorldState world, TickContext ctx, Npc npc, bool hourly)
    {
        if (AirOf(world, npc) is not { Kind: PowerAir.Flight } air || world.CarrierOf(npc.Id) is not { } carrier) return;
        if (!carrier.IsManifested || !PowerEffects.Has(world, carrier, air.PowerId) || npc.CurrentAction == ActionType.Sleep
            || hourly && npc.ControllerId is null && npc.CurrentAction != ActionType.Travel)
            ForceDown(world, ctx, npc);
    }

    /// <summary>Marca o próximo instante do corpo no ar: o pouso ou o fim da energia.</summary>
    internal static void Reschedule(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { Runtime: { Air: { } air } runtime } carrier) return;
        long now = world.CurrentDate.TotalMilliseconds, due = 0;
        if (air.ToCm == 0) due = Math.Max(air.EndMs, now + 1);
        else if (air.EnergyPerSecond > 0)
            due = PowerEnergy.DescriptorOf(world, carrier) is not { } energy ? now + 1
                : PowerEnergy.RatePerHour(world, npc, carrier, energy) is < 0 and var rate
                    ? now + Math.Max(1, (long)Math.Ceiling(PowerEnergy.NowMilli(world, npc, carrier) / 1000.0 / -rate * WorldMillis.PerHour)) : 0;
        if (due == air.DueMs) return;
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = runtime with { Air = air with { DueMs = due } } });
        if (due > 0) ctx.ScheduleEventAtMs(due, PowerRealtimeSystem.SystemName, $"air|{npc.Id.Value}|{due}");
    }

    internal static void OnDue(WorldState world, TickContext ctx, Npc npc, long due)
    {
        if (world.CarrierOf(npc.Id) is not { Runtime: { Air: { } air } runtime } carrier || air.DueMs != due) return;
        if (air.ToCm == 0)
        {
            var here = air.Kind == PowerAir.Flight ? PlayerGround.PoseOf(world, npc)
                : new CellCoord((int)Math.Floor(air.ToX / (double)FinePose.PerCell), (int)Math.Floor(air.ToY / (double)FinePose.PerCell));
            world.UpsertExtraordinaryCarrier(carrier with { Runtime = PowerEnergy.Settled(world, npc, carrier) with { Air = null } });
            bool open = OpenGround(world, here);
            if (air.Kind != PowerAir.Flight || !open) Place(world, ctx, npc, open ? here : NearestOpen(world, here), air.Kind == PowerAir.Flight || !open ? null : (air.ToX, air.ToY));
            PowerForms.Reschedule(world, ctx, npc);
            if (npc.ControllerId is null) PlayerCommands.WakeNow(world, npc); // pousou: decide dali
        }
        else if (PowerEnergy.NowMilli(world, npc, carrier) <= 0) ForceDown(world, ctx, npc);
        else Reschedule(world, ctx, npc);
    }

    private static void Place(WorldState world, TickContext ctx, Npc npc, CellCoord cell, (long X, long Y)? exact)
    {
        npc.MoveTo(cell, ctx.CurrentTick);
        if (npc.Fine is not { } pose) return;
        var (x, y) = exact ?? (cell.X * FinePose.PerCell + 500, cell.Y * FinePose.PerCell + 500);
        npc.SetFine(pose with { X = x, Y = y, AtMs = world.CurrentDate.TotalMilliseconds });
    }

    /// <summary>A célula de chão aberto mais perto (empate: menor Y, depois menor X); a própria se não há nenhuma por perto.</summary>
    private static CellCoord NearestOpen(WorldState world, CellCoord from)
    {
        for (int radius = 1; radius <= MaxLandingSearch; radius++)
        {
            CellCoord? best = null;
            long bestDistance = long.MaxValue;
            for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius || (long)dx * dx + (long)dy * dy is var d && d >= bestDistance) continue;
                    var cell = new CellCoord(from.X + dx, from.Y + dy);
                    if (OpenGround(world, cell)) (best, bestDistance) = (cell, (long)dx * dx + (long)dy * dy);
                }
            if (best is { } found) return found;
        }
        return from;
    }

    private static long ClimbMs(double meters, double mps) => Math.Max(1, (long)Math.Ceiling(meters / mps * 1000));

    private static int Cm(double meters) => (int)Math.Round(meters * 100);
}
