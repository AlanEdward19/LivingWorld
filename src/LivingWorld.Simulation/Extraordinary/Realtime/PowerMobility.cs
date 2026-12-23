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
/// tick); o pouso é um evento em ms. O corpo tem folga: nada mais alto que ele
/// chega perto (parede, beiral, telhado): quem voa para antes, quem salta pousa antes.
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
        return carrier.Runtime?.Air is { } air ? HeightM(air, world.CurrentDate.TotalMilliseconds) : CruiseM(world, npc);
    }

    internal static double HeightM(PowerAir air, long now)
    {
        return ArcM(air.FromCm, air.ToCm, air.ApexCm, Fraction(air, now)) / 100.0;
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
        if (Aloft(world, npc)) return $"movement: {npc.Name} já está no ar";
        if (PowerCombat.IsHeld(world, npc) || world.Crime?.Holds(npc.Id.Value) == true) return $"movement: {npc.Name} está {LivingWorld.Domain.Objects.Gendered.Pick("preso", "presa", npc.Sex)}";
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
        // o tempo no ar é o da queda livre do ápice, subida e descida, na gravidade daqui: 2·√(2h/g)
        double seconds = 2 * Math.Sqrt(2 * leap.ApexM / (StandardGravity * PowerBody.EnvironmentOf(world).GravityG));
        return Arc(world, npc, powerId, PowerAir.Leap, target!.Value, leap.ApexM, _ => seconds, null);
    }

    internal static Result<PowerLaunch> PlanTether(WorldState world, Npc npc, string powerId, PowerTether tether, CellCoord? target)
    {
        if (AimRefusal(world, npc, target, 2 * tether.RangeM) is { } refused) return Result<PowerLaunch>.Fail(refused);
        Result<PowerLaunch>? tried = null;
        foreach (var anchor in Anchors(world, npc, tether, target!.Value))
        {
            tried = Arc(world, npc, powerId, PowerAir.Tether, target.Value, anchor.HeightM / 2, meters => meters / tether.Mps, anchor);
            if (tried.Value.IsSuccess) return tried.Value;
        }
        return tried ?? Result<PowerLaunch>.Fail(string.Create(CultureInfo.InvariantCulture,
            $"movement: nenhum prédio de ao menos {tether.MinHeightM} m ao alcance do fio"));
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

    /// <summary>O arco até o alvo. Se o corpo tocaria em algo no caminho (parede, beiral, telhado; o prédio do fio também), ele pousa antes, na célula
    /// aberta mais perto do alvo cujo arco passa livre; sem nenhuma, não sai.</summary>
    private static Result<PowerLaunch> Arc(WorldState world, Npc npc, string powerId, string kind, CellCoord target, double apexM,
        Func<double, double> seconds, ThreadHold? hold)
    {
        var (wx, wy) = PlayerCombat.Where(world, npc);
        var from = Eased(world, npc, wx, wy, 0);
        var start = new CellCoord((int)Math.Floor(from.X), (int)Math.Floor(from.Y));
        double dx = target.X + 0.5 - from.X, dy = target.Y + 0.5 - from.Y;
        int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) * 4));
        CellCoord? tried = null;
        for (int i = steps; i > 0; i--)
        {
            double t = i / (double)steps;
            var landing = new CellCoord((int)Math.Floor(from.X + dx * t), (int)Math.Floor(from.Y + dy * t));
            if (landing == start) break;
            if (landing == tried) continue;
            tried = landing;
            if (!OpenGround(world, landing) || !Swept(world, npc, from, (landing.X + 0.5, landing.Y + 0.5), 0, apexM)
                || hold is { } held && !ThreadClears(world, held, from, (landing.X + 0.5, landing.Y + 0.5), apexM)) continue;
            double lx = landing.X + 0.5 - from.X, ly = landing.Y + 0.5 - from.Y;
            long ms = (long)Math.Round(seconds(Math.Sqrt(lx * lx + ly * ly) * world.Players.CellM) * 1000);
            var air = ArcAir(powerId, kind, world.CurrentDate.TotalMilliseconds, ms, from, landing, 0, apexM);
            return Result<PowerLaunch>.Ok(new(hold is not { } at ? air : air with
            {
                AnchorBuilding = at.Building.Id.Value,
                AnchorX = (long)Math.Round(at.X * FinePose.PerCell),
                AnchorY = (long)Math.Round(at.Y * FinePose.PerCell),
                AnchorCm = Cm(at.HeightM),
            }, landing));
        }
        return Result<PowerLaunch>.Fail("movement: sem espaço para o arco (prédio ou borda no caminho)");
    }

    /// <summary>O corpo sai do chão: para de andar (no arco) e o pouso fica marcado.</summary>
    internal static void Begin(WorldState world, TickContext ctx, Npc npc, PowerLaunch launch)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier) return;
        long now = world.CurrentDate.TotalMilliseconds;
        if (FlightOf(world, npc) is not null) // ainda no trecho de chão de uma viagem voando: ela acaba aqui, senão o corpo trocaria de rota
        {
            var here = PlayerGround.PoseOf(world, npc);
            npc.SetCurrentActionAtMs(ActionType.Idle, now);
            Place(world, ctx, npc, here, null);
            carrier = world.CarrierOf(npc.Id)!;
        }
        PowerEnergy.Commit(world, npc, carrier with { Runtime = PowerEnergy.Settled(world, carrier) with { Air = launch.Air } });
        if (launch.Landing is not null)
        {
            if (npc.CurrentAction == ActionType.Travel && npc.ControllerId is null) npc.SetCurrentActionAtMs(ActionType.Idle, now);
            if (npc.Fine is { } pose) npc.SetFine(pose with { HeadingX = 0, HeadingY = 0, Run = false, AtMs = now });
        }
        else Ease(world, npc, 0);
        PowerForms.Reschedule(world, ctx, npc);
    }

    // --- no ar ---

    /// <summary>Muda a altura do voo, ou desce até o chão com zero. Sobre prédio não se desce abaixo dele.</summary>
    internal static void ChangeHeight(WorldState world, TickContext ctx, Npc npc, double heightM)
    {
        if (AirOf(world, npc) is { Kind: PowerAir.Flight } air) Turn(world, ctx, npc, air, heightM, air.EnergyPerSecond);
    }

    /// <summary>Por que quem voa não vai a esta altura, ou nulo. Só lê.</summary>
    internal static string? HeightRefusal(WorldState world, Npc npc, PowerAscend ascend, double heightM)
    {
        if (heightM < 0 || heightM > ascend.MaxM) return string.Create(CultureInfo.InvariantCulture, $"z: a altura vai de 0 a {ascend.MaxM} m");
        double under = TopM(world, PlayerGround.PoseOf(world, npc));
        return under > 0 && heightM <= under
            ? string.Create(CultureInfo.InvariantCulture, $"{PlayerCommands.Conflict} z: há um prédio de {under} m embaixo") : null;
    }

    private static void Turn(WorldState world, TickContext ctx, Npc npc, PowerAir air, double heightM, double energyPerSecond)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        double from = HeightM(air, now);
        if (heightM < from) Ease(world, npc, heightM);
        var carrier = world.CarrierOf(npc.Id)!;
        PowerEnergy.Commit(world, npc, carrier with
        {
            Runtime = PowerEnergy.Settled(world, carrier) with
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

    /// <summary>O voo não se sustenta (sem energia, sem o poder, dormiu): desce ali ou, por cima de um prédio, cai em arco no chão aberto mais perto.</summary>
    internal static void ForceDown(WorldState world, TickContext ctx, Npc npc)
    {
        if (AirOf(world, npc) is not { Kind: PowerAir.Flight, ToCm: > 0 } air) return;
        var here = PlayerGround.PoseOf(world, npc);
        if (!OpenGround(world, here))
        {
            if (Fall(world, npc, air) is { } fall)
            {
                Begin(world, ctx, npc, fall);
                return;
            }
            Place(world, ctx, npc, NearestOpen(world, here), null);
        }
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
                    ? now + Math.Max(1, (long)Math.Ceiling(PowerEnergy.NowMilli(world, carrier) / 1000.0 / -rate * WorldMillis.PerHour)) : 0;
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
            PowerEnergy.Commit(world, npc, carrier with { Runtime = PowerEnergy.Settled(world, carrier) with { Air = null } });
            bool open = OpenGround(world, here);
            if (air.Kind != PowerAir.Flight || !open) Place(world, ctx, npc, open ? here : NearestOpen(world, here), air.Kind == PowerAir.Flight || !open ? null : (air.ToX, air.ToY));
            PowerForms.Reschedule(world, ctx, npc);
            if (npc.ControllerId is null) PlayerCommands.WakeNow(world, npc); // pousou: decide dali
        }
        else if (PowerEnergy.NowMilli(world, carrier) <= 0) ForceDown(world, ctx, npc);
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
