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
/// Pousar é em chão aberto, seco e com saída a pé (#1019); quem escala pousa também em telhado (#825).</summary>
public static partial class PowerMobility
{
    private const int MaxLandingSearch = 64;

    public static PowerAir? AirOf(WorldState world, Npc npc) =>
        world.Extraordinary.Enabled && npc.IsAlive ? world.CarrierOf(npc.Id)?.Runtime?.Air : null;

    /// <summary>Altura do corpo agora (m): a do estado no ar; a do cruzeiro de quem viaja voando; 0 no chão.</summary>
    public static double HeightM(WorldState world, Npc npc)
    {
        if ((npc.Combat?.Thrown is not null || npc.CarriedBy is not null) && Impacts.Moving(world, npc) is { } moving) return moving.H; // #1191
        if (npc.BodyTask is { Action: Emergencies.Scenes.Action } && world.Emergencies?.Find(npc.BodyTask.Units) is { Kind: Emergencies.EmergencyScene.Ledge, Stage: Emergencies.EmergencyScene.On } ledge && ledge.Who == npc.Id.Value) return ledge.HeightM; // #1369
        if (!world.Extraordinary.Enabled || !npc.IsAlive) return 0;
        if (Impacts.BearerOf(world, npc) is { } bearer) return HeightM(world, bearer); // #1368: nos braços de quem voa, no alto com ele
        if (world.CarrierOf(npc.Id) is not { } carrier) return 0;
        return carrier.Runtime?.Air is { } air ? HeightM(air, world.CurrentDate.TotalMilliseconds) : CruiseM(world, npc);
    }

    internal static double HeightM(PowerAir air, long now)
    {
        return ArcM(air.FromCm, air.ToCm, air.ApexCm, Fraction(air, now)) / 100.0;
    }

    private static double Fraction(PowerAir air, long now) =>
        air.EndMs <= air.StartMs ? 1 : Math.Clamp((now - air.StartMs) / (double)(air.EndMs - air.StartMs), 0, 1);

    /// <summary>Vai em arco de um ponto a outro, sem quem o guie?</summary>
    private static bool Arcs(PowerAir air) => air.Kind is PowerAir.Leap or PowerAir.Tether;

    /// <summary>O ponto do corpo em arco agora, em células; nulo para quem não está num salto nem numa amarra.</summary>
    internal static (double X, double Y)? ArcPoint(WorldState world, Npc npc)
    {
        if (AirOf(world, npc) is not { } air || !Arcs(air)) return null;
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

    /// <summary>Por que o corpo não sai do chão daqui, ou nulo. Da parede e do telhado (<paramref name="perched"/>) também se salta e se voa.</summary>
    private static string? Grounded(WorldState world, Npc npc, bool perched = true)
    {
        if (Aloft(world, npc) && !(perched && AirOf(world, npc) is { Kind: PowerAir.Climb })) return $"movement: {npc.Name} já está no ar";
        if (PowerCombat.IsHeld(world, npc)) return $"movement: {npc.Name} está {PowerCombat.HeldWord(npc)}";
        if (world.IsHeld(npc.Id)) return $"movement: {npc.Name} está {LivingWorld.Domain.Objects.Gendered.Pick("preso", "presa", npc.Sex)}"; // #165
        if (npc.Interior is not null || PlayerGround.InsideBuilding(world, npc) is not null) return "movement: precisa de céu aberto";
        return null;
    }

    internal static Result<PowerLaunch> PlanAscent(WorldState world, Npc npc, string powerId, PowerAscend ascend, double? heightM)
    {
        if (Grounded(world, npc) is { } refused) return Result<PowerLaunch>.Fail(refused);
        double height = heightM ?? ascend.MaxM;
        if (height <= 0 || height > ascend.MaxM)
            return Result<PowerLaunch>.Fail(string.Create(CultureInfo.InvariantCulture, $"z: a altura vai de 0 a {ascend.MaxM} m"));
        double from = HeightM(world, npc);
        if (from > 0 && HeightRefusal(world, npc, ascend, height) is { } roofed) return Result<PowerLaunch>.Fail(roofed);
        long now = world.CurrentDate.TotalMilliseconds;
        return Result<PowerLaunch>.Ok(new(new PowerAir(powerId, PowerAir.Flight, now, now + OwnMs(world, npc, ClimbMs(Math.Abs(height - from), ascend.ClimbMps)), Cm(from), Cm(height))
        {
            ClimbMps = ascend.ClimbMps,
            EnergyPerSecond = PowerMastery.InAir(world, npc.Id, powerId, ascend.EnergyPerSecond),
        }, null));
    }

    internal static Result<PowerLaunch> PlanLeap(WorldState world, Npc npc, string powerId, PowerLeap leap, CellCoord? target)
    {
        if (AimRefusal(world, npc, target, leap.RangeM) is { } refused) return Result<PowerLaunch>.Fail(refused);
        // o tempo no ar é o da queda livre do ápice, subida e descida, na gravidade daqui: 2·√(2h/g)
        double seconds = 2 * Math.Sqrt(2 * leap.ApexM / (StandardGravity * PowerBody.EnvironmentOf(world).GravityG));
        return Arc(world, npc, powerId, PowerAir.Leap, target!.Value, leap.ApexM, _ => seconds, null);
    }

    private const double GlideFromM = 3; // de mais baixo que um andar o pano nem abre

    /// <summary>Até onde as pernas levantam o corpo ao saltar da beirada para planar (m).</summary>
    internal const double GlidePushM = 1.2;

    /// <summary>O ápice do arco que sobe só <paramref name="pushM"/> e desce <paramref name="dropM"/> até o pouso (sem impulso, sai reto).</summary>
    private static double GlideApexM(double dropM, double pushM)
    {
        double b = dropM + 2 * pushM;
        return (b + Math.Sqrt(b * b - dropM * dropM)) / 4;
    }

    internal static Result<PowerLaunch> PlanGlide(WorldState world, Npc npc, string powerId, PowerGlide glide, CellCoord? target)
    {
        double height = HeightM(world, npc);
        if (height < GlideFromM && Grounded(world, npc) is null) return Result<PowerLaunch>.Fail("movement: planar pede altura; suba num telhado");
        double reach = glide.Ratio * height;
        if (target is { } far) target = Within(world, npc, far, reach); // mirou além: vai na mesma direção, até onde a altura leva
        if (AimRefusal(world, npc, target, reach) is { } refused) return Result<PowerLaunch>.Fail(refused);
        // quem está longe da beirada raspa no próprio telhado: as pernas dão o impulso que falta, e não mais que isso
        var tried = Result<PowerLaunch>.Fail("");
        for (double push = 0; push <= GlidePushM && !tried.IsSuccess; push += GlidePushM / 4)
            tried = Arc(world, npc, powerId, PowerAir.Leap, target!.Value, 0, meters => Math.Max(meters, height) / glide.Mps, null,
                (endM, meters) => height - endM >= GlideFromM && meters <= glide.Ratio * (height - endM) ? GlideApexM(height - endM, push) : null); // num telhado, só o que se desceu conta
        return tried;
    }

    /// <summary>O próprio alvo, ou a última célula na direção dele que fica a até <paramref name="rangeM"/>.</summary>
    private static CellCoord Within(WorldState world, Npc npc, CellCoord target, double rangeM)
    {
        var (x, y) = PlayerCombat.Where(world, npc);
        double dx = target.X + 0.5 - x, dy = target.Y + 0.5 - y, range = rangeM / world.Players.CellM, all = Math.Sqrt(dx * dx + dy * dy);
        var cell = target;
        for (double go = range; all > range && go > 0; go -= 0.5)
        {
            cell = new CellCoord((int)Math.Floor(x + dx / all * go), (int)Math.Floor(y + dy / all * go));
            double cx = cell.X + 0.5 - x, cy = cell.Y + 0.5 - y;
            if (Math.Sqrt(cx * cx + cy * cy) <= range) break;
        }
        return cell;
    }

    internal static Result<PowerLaunch> PlanTether(WorldState world, Npc npc, string powerId, PowerTether tether, CellCoord? target)
    {
        if (AimRefusal(world, npc, target, 2 * tether.RangeM) is { } refused) return Result<PowerLaunch>.Fail(refused);
        Result<PowerLaunch>? tried = null;
        foreach (var anchor in Anchors(world, npc, tether, target!.Value, HeightM(world, npc)))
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
        return meters <= rangeM ? null : string.Create(CultureInfo.InvariantCulture, $"longe demais (a {meters:0.0} m; alcança {rangeM:0.0} m)");
    }

    /// <summary>O arco até o alvo. Se o corpo tocaria em algo no caminho (parede, beiral, telhado; o prédio do fio também), ele pousa antes, na célula
    /// segura mais perto do alvo cujo arco passa livre; sem nenhuma, não sai. <paramref name="apexTo"/>: o ápice que serve à altura e à distância do pouso, ou nulo se não chega lá.</summary>
    private static Result<PowerLaunch> Arc(WorldState world, Npc npc, string powerId, string kind, CellCoord target, double apexM,
        Func<double, double> seconds, ThreadHold? hold, Func<double, double, double?>? apexTo = null)
    {
        var (wx, wy) = PlayerCombat.Where(world, npc);
        double startM = HeightM(world, npc);
        var from = startM > 0 ? (X: wx, Y: wy) : Eased(world, npc, wx, wy, 0);
        long? off = AirOf(world, npc) is { Kind: PowerAir.Climb, AnchorBuilding: var stood } ? stood : null;
        bool roofs = ClimbOf(world, npc) is not null;
        var start = new CellCoord((int)Math.Floor(from.X), (int)Math.Floor(from.Y));
        double dx = target.X + 0.5 - from.X, dy = target.Y + 0.5 - from.Y;
        int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) * 4));
        CellCoord? tried = null;
        var ground = new LandingGround(world, start);
        bool unsafeOnly = false;
        for (int i = steps; i > 0; i--)
        {
            double t = i / (double)steps;
            var landing = new CellCoord((int)Math.Floor(from.X + dx * t), (int)Math.Floor(from.Y + dy * t));
            if (landing == start) break;
            if (landing == tried) continue;
            tried = landing;
            var roof = roofs ? RoofAt(world, landing) : null;
            double endM = roof is null ? 0 : HeightM(roof);
            double lx = landing.X + 0.5 - from.X, ly = landing.Y + 0.5 - from.Y, meters = Math.Sqrt(lx * lx + ly * ly) * world.Players.CellM;
            if (apexTo is not null)
            {
                if (apexTo(endM, meters) is not { } peak) continue;
                apexM = peak;
            }
            if (roof is null && !OpenGround(world, landing) || !Swept(world, npc, from, (landing.X + 0.5, landing.Y + 0.5), startM, endM, apexM, off, roof?.Id.Value)
                || hold is { } held && !ThreadClears(world, held, from, (landing.X + 0.5, landing.Y + 0.5), startM, endM, apexM)) continue;
            if (roof is null && !ground.Safe(landing) && (startM > 0 || ground.Safe(start))) // quem já está na água ou no vão salta de lá para onde der
            {
                unsafeOnly = true;
                continue;
            }
            long ms = (long)Math.Round(seconds(meters) * 1000);
            var air = ArcAir(powerId, kind, world.CurrentDate.TotalMilliseconds, ms, from, landing, startM, endM, apexM);
            return Result<PowerLaunch>.Ok(new(hold is not { } at ? air : air with
            {
                AnchorBuilding = at.Building.Id.Value,
                AnchorX = (long)Math.Round(at.X * FinePose.PerCell),
                AnchorY = (long)Math.Round(at.Y * FinePose.PerCell),
                AnchorCm = Cm(at.HeightM),
            }, landing));
        }
        return Result<PowerLaunch>.Fail(unsafeOnly ? "movement: ali só há água ou vão sem saída a pé; mire em chão seco" : "movement: sem espaço para o arco (prédio ou borda no caminho)");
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
        if (launch.Air.Kind == PowerAir.Climb) Press(world, ctx, npc);
        else if (launch.Landing is not null)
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
        if (AirOf(world, npc) is not { Kind: PowerAir.Flight } air) return;
        if (heightM <= TopM(world, PlayerGround.PoseOf(world, npc)) && RoofUnder(world, npc) is { } roof) Alight(world, ctx, npc, air, roof);
        else Turn(world, ctx, npc, air, heightM, air.EnergyPerSecond);
    }

    /// <summary>Por que quem voa não vai a esta altura, ou nulo. Só lê.</summary>
    internal static string? HeightRefusal(WorldState world, Npc npc, PowerAscend ascend, double heightM)
    {
        if (heightM < 0 || heightM > ascend.MaxM) return string.Create(CultureInfo.InvariantCulture, $"z: a altura vai de 0 a {ascend.MaxM} m");
        double under = TopM(world, PlayerGround.PoseOf(world, npc));
        if (under > 0)
            return heightM <= under && RoofUnder(world, npc) is null
                ? string.Create(CultureInfo.InvariantCulture, $"{PlayerCommands.Conflict} z: há um prédio de {under} m embaixo") : null;
        if (heightM > 0) return null;
        var here = PlayerGround.PoseOf(world, npc);
        var ground = new LandingGround(world, here);
        return ground.Fits(here) ? null : $"{PlayerCommands.Conflict} z: {(ground.Closed(here) ? "embaixo é um vão sem saída a pé; vá até a rua" : "embaixo é água; vá até a margem")} para descer";
    }

    /// <summary>#1361: desliga o voo: o corpo cai dali, e o chão faz o que a altura e a resistência dele mandam.</summary>
    internal static void LetFall(WorldState world, TickContext ctx, Npc npc)
    {
        double height = HeightM(world, npc);
        if (world.Players.Impact is not { } rules || height < 0.3 || !Impacts.CanBeMoved(world, npc))
        {
            ForceDown(world, ctx, npc);
            return;
        }
        if (npc.Fine is { Hold: not null } held) npc.SetFine(held with { Hold = null }); // cai no tempo de todos
        bool stands = Math.Sqrt(2 * GravityOf(world) * height) <= rules.SafeMps || PowerCombat.Passes(world, npc, ResistMechanic.Impact) <= 0.05;
        var (wayX, wayY) = npc.Fine is { } pose && (pose.HeadingX != 0 || pose.HeadingY != 0) ? (pose.HeadingX, pose.HeadingY) : (0, 1);
        Impacts.Push(world, ctx, npc, wayX, wayY, Impacts.MassKg(world, npc) * rules.ThrowMps * 2, HighSpeed.Dropped, null, defended: false, riseMps: 0.001, falls: stands ? ThrownHow.Step : ThrownHow.Throw);
    }

    /// <summary>Cai porque desligou este voo, e ainda não chegou ao chão?</summary>
    internal static bool Dropping(WorldState world, Npc npc, string powerId) => npc.Combat?.Thrown is { Landed: false, Cause: HighSpeed.Dropped } t && world.CurrentDate.TotalMilliseconds < t.LandMs
        && world.CarrierOf(npc.Id) is { } carrier && PowerEffects.Has(world, carrier, powerId) && PowerEffects.Find(world, powerId)?.Effects.Any(e => AscendMechanic.Ascend.TryParse(e, out _)) == true;

    /// <summary>Religa o voo no meio da queda: para no ar, na altura em que está.</summary>
    internal static void Catch(WorldState world, TickContext ctx, Npc npc, string powerId)
    {
        var ascend = PowerEffects.Find(world, powerId)!.Effects.Select(e => AscendMechanic.Ascend.TryParse(e, out var a) ? a : default).First(a => a.ClimbMps > 0);
        double height = HeightM(world, npc);
        npc.SetCombat(npc.Combat! with { Thrown = null, HeldUntilMs = 0, HeldBy = 0 });
        long now = world.CurrentDate.TotalMilliseconds;
        int cm = Math.Max(1, Cm(height));
        Begin(world, ctx, npc, new(new PowerAir(powerId, PowerAir.Flight, now, now, cm, cm) { ClimbMps = ascend.ClimbMps, EnergyPerSecond = PowerMastery.InAir(world, npc.Id, powerId, ascend.EnergyPerSecond) }, null));
    }

    /// <summary>#1361: ele acendeu ou apagou a supervelocidade no meio da subida: o que falta passa a contar no relógio novo.</summary>
    internal static void Repace(WorldState world, TickContext ctx, Npc npc)
    {
        if (AirOf(world, npc) is { Kind: PowerAir.Flight } air && air.EndMs > world.CurrentDate.TotalMilliseconds)
            Turn(world, ctx, npc, air, air.ToCm / 100.0, air.EnergyPerSecond);
    }

    /// <summary>#1361: subir e descer voando é do relógio de quem voa: com o mundo devagar, leva menos do tempo do mundo.</summary>
    private static long OwnMs(WorldState world, Npc npc, long bodyMs) => Math.Max(1, (long)Math.Ceiling(bodyMs * HighSpeed.KeptPercent(world, npc) / 100));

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
                    EndMs = now + OwnMs(world, npc, ClimbMs(Math.Abs(heightM - from), air.ClimbMps)),
                    FromCm = Cm(from),
                    ToCm = Cm(heightM),
                    EnergyPerSecond = energyPerSecond,
                    DueMs = 0,
                },
            },
        });
        PowerForms.Reschedule(world, ctx, npc);
    }

    /// <summary>O voo não se sustenta (sem energia, sem o poder, dormiu): desce ali ou, por cima de um prédio, da água ou de um vão fechado, cai em arco no chão seguro mais perto.</summary>
    internal static void ForceDown(WorldState world, TickContext ctx, Npc npc)
    {
        if (AirOf(world, npc) is { Kind: PowerAir.Climb } cling)
        {
            Slip(world, ctx, npc, cling);
            return;
        }
        if (AirOf(world, npc) is not { Kind: PowerAir.Flight, ToCm: > 0 } air) return;
        var here = PlayerGround.PoseOf(world, npc);
        var ground = new LandingGround(world, here);
        if (!ground.Fits(here))
        {
            if (RoofUnder(world, npc) is { } roof)
            {
                Alight(world, ctx, npc, air, roof);
                return;
            }
            Drop(world, ctx, npc, air, ground);
            return;
        }
        Turn(world, ctx, npc, air, 0, 0);
    }

    /// <summary>De hora em hora e quando a forma acaba: quem perdeu o poder, dorme, ou é NPC já sem viagem, desce.</summary>
    internal static void CheckHold(WorldState world, TickContext ctx, Npc npc, bool hourly)
    {
        if (AirOf(world, npc) is { Kind: PowerAir.Climb } cling)
        {
            HoldClimb(world, ctx, npc, cling, hourly);
            return;
        }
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
        if (air.ToCm == 0 || Arcs(air)) due = Math.Max(air.EndMs, now + 1);
        else if (air.EnergyPerSecond > 0)
            due = PowerEnergy.DescriptorOf(world, carrier) is not { } energy ? now + 1
                : PowerEnergy.RatePerHour(world, npc, carrier, energy) is < 0 and var rate
                    ? now + Math.Max(1, (long)Math.Ceiling(PowerEnergy.NowMilli(world, carrier) / 1000.0 / -rate * WorldMillis.PerHour)) : 0;
        if (GoingOver(air)) due = Math.Min(due > 0 ? due : long.MaxValue, Math.Max(air.EndMs, now + 1));
        if (due == air.DueMs) return;
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = runtime with { Air = air with { DueMs = due } } });
        if (due > 0) ctx.ScheduleEventAtMs(due, PowerRealtimeSystem.SystemName, $"air|{npc.Id.Value}|{due}");
    }

    internal static void OnDue(WorldState world, TickContext ctx, Npc npc, long due)
    {
        if (world.CarrierOf(npc.Id) is not { Runtime: { Air: { } air } runtime } carrier || air.DueMs != due) return;
        if (air.ToCm == 0 || Arcs(air))
        {
            bool arc = Arcs(air);
            var here = !arc ? PlayerGround.PoseOf(world, npc)
                : new CellCoord((int)Math.Floor(air.ToX / (double)FinePose.PerCell), (int)Math.Floor(air.ToY / (double)FinePose.PerCell));
            PowerEnergy.Commit(world, npc, carrier with { Runtime = PowerEnergy.Settled(world, carrier) with { Air = null } });
            if (arc && air.ToCm > 0 && RoofAt(world, here) is { } roof)
            {
                var climb = ClimbOf(world, npc);
                Place(world, ctx, npc, here, (air.ToX, air.ToY));
                Stand(world, ctx, npc, climb ?? (air.PowerId, default), roof, HeightM(roof), 0);
                if (climb is null && AirOf(world, npc) is { } perch) FallOff(world, ctx, npc, perch); // não tem mais com que ficar ali
                return;
            }
            // quem desceu a parede por vontade escolheu onde pisa, e sobe de novo por ela
            var spot = air.Kind == PowerAir.Climb && OpenGround(world, here) ? here : new LandingGround(world, here).Spot;
            if (arc || spot != here) Place(world, ctx, npc, spot, arc && spot == here ? (air.ToX, air.ToY) : null);
            PowerForms.Reschedule(world, ctx, npc);
            if (npc.ControllerId is null) PlayerCommands.WakeNow(world, npc); // pousou: decide dali
        }
        else if (GoingOver(air) && world.CurrentDate.TotalMilliseconds >= air.EndMs) StepOver(world, ctx, npc, air);
        else if (PowerEnergy.NowMilli(world, carrier) <= 0) ForceDown(world, ctx, npc);
        else Reschedule(world, ctx, npc);
    }

    private static void Place(WorldState world, TickContext ctx, Npc npc, CellCoord cell, (long X, long Y)? exact)
    {
        var left = npc.CurrentLocation;
        npc.MoveTo(cell, ctx.CurrentTick);
        LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, left, ctx.CurrentTick); // #201
        if (npc.Fine is not { } pose) return;
        var (x, y) = exact ?? (cell.X * FinePose.PerCell + 500, cell.Y * FinePose.PerCell + 500);
        npc.SetFine(pose with { X = x, Y = y, AtMs = world.CurrentDate.TotalMilliseconds });
    }

    private static long ClimbMs(double meters, double mps) => Math.Max(1, (long)Math.Ceiling(meters / mps * 1000));

    private static int Cm(double meters) => (int)Math.Round(meters * 100);
}
