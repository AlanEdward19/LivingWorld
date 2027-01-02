using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#1163: quem corre muito acima de uma pessoa. A escala do mundo que o poder pede (só leitura: quem a aplica é o hospedeiro, no relógio de todos), a freada, o
/// choque, a fome e quem consegue enxergá-lo. O jogador e o NPC passam pela mesma regra.</summary>
public static partial class HighSpeed
{
    internal const string Brake = "freada", Crash = "batida", Slipped = "derrapagem", Climbed = "parede", Fell = "telhado", Sunk = "agua", Dropped = "voo";
    private const double Slanted = 0.5; // de lado assim, o corpo raspa na parede e segue; mais de frente, bate
    private const double TouchM = 0.45;

    // --- o relógio ---

    /// <summary>Quantos por cento do tempo de todos o mundo anda agora: o que o poder pede para a velocidade de quem joga sozinho. 100 = o de sempre, e sempre que há
    /// mais de um jogador (ADR-0089).</summary>
    public static double ScalePercent(WorldState world)
    {
        if (!world.Extraordinary.Enabled || !TimeScaleMechanic.Exists(world) || PlayerService.PlayersPresent(world) != 1) return 100;
        // #1369: no céu aberto não há parede de que desviar: o mundo cede menos sozinho, e o voo se sente rápido; quem quer mais devagar pede
        foreach (var npc in world.Npcs)
        {
            if (!npc.IsAlive || npc.ControllerId is null) continue;
            bool kept = Keeps(world, npc);
            double own = kept ? KeptScale(world, npc) : ScaleAt(world, npc, -1); // #1456: quem mais pedir o mundo devagar entra aqui, com o menor deles
            if (!kept && own < SkyPercent && Soars(world, npc)) own = SkyPercent;
            return PowerCommands.FocusOf(world, npc) is { } focus ? Math.Min(own, focus.Percent) : own;
        }
        return 100;
    }

    /// <summary>A escala (%) que o poder desta pessoa pede a uma velocidade (negativa = a de agora).</summary>
    internal static double ScaleAt(WorldState world, Npc npc, double mps) =>
        world.CarrierOf(npc.Id) is { IsManifested: true } carrier ? SmoothAt(world, npc, carrier, mps) : 100;

    private const double SkyPercent = 40;
    private const double Gains = 1.05; // de um degrau ao seguinte, quem corre se vê pelo menos 5% mais rápido

    /// <summary>#1361: a escala sem degraus. Quem corre se vê à velocidade dele vezes a escala: entre dois degraus o mundo fica N vezes mais lento com N em linha reta, e
    /// aí essa conta só sobe; o degrau que a faria cair (dado de quem cria o poder) vale até onde ela ainda sobe. Parte da corrida de qualquer pessoa.</summary>
    private static double SmoothAt(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, double mps)
    {
        double run = world.Players.RunMaxMps, at = run, scale = 100, last = -1;
        while (true)
        {
            double from = double.MaxValue, percent = 100;
            foreach (string effect in PowerEffects.Of(world, carrier))
                if (TimeScaleMechanic.Step.TryParse(effect, out var step) && step.FromMps > last && step.FromMps < from) (from, percent) = (step.FromMps, step.Percent);
            if (from == double.MaxValue) return scale;
            if (mps < 0) mps = MpsOf(world, npc);
            if (mps <= at) return scale;
            last = from;
            double next = Math.Max(at, from <= run ? 2 * run : from); // devagar como qualquer pessoa, ninguém segura o mundo
            double slow = percent > scale ? percent : Math.Min(scale, Math.Max(percent, Gains * scale * at / next));
            if (mps < next) return 1 / (1 / scale + (1 / slow - 1 / scale) * (mps - at) / (next - at));
            (at, scale) = (next, slow);
        }
    }

    /// <summary>A que velocidade (m/s) o corpo vai agora, pelas próprias pernas: com <see cref="PlayerRules.Fast"/>, quem vai de carro não corre.</summary>
    public static double MpsOf(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (npc.Combat?.Thrown is { Landed: false, How: not ThrownHow.Stagger } moved && now < moved.LandMs)
            return moved.Cmps / 100.0 * (moved.LandMs - now) / Math.Max(1.0, moved.LandMs - moved.StartMs);
        if (npc.Fine is { } pose && (pose.HeadingX != 0 || pose.HeadingY != 0)) return world.Players.Fast is not null && Drives(world, npc) ? 0 : Going(world, npc, pose);
        if (npc.BodyTask is { Cmps: { } made }) return made / 100.0; // #1397
        if (npc.CurrentAction != ActionType.Travel || npc.TravelLegTo is not { } to || (world.Players.Fast is null ? PowerMobility.SprintOf(world, npc) is null : CeilingOf(world, npc) is null || Drives(world, npc))) return 0; // #1361: quem perdeu a corrida no caminho ainda vem no embalo
        long span = npc.TravelLegEndMs - npc.ActionStartedAtMs;
        return span <= 0 ? 0 : (PowerMobility.TripCells(world, npc, npc.TravelOrigin, to).Count - 1) * world.Players.CellM * 1000 / span;
    }

    /// <summary>#1361: a velocidade que o corpo solto faz de verdade: a que ele fez no último trecho (contra a parede, nenhuma) e, antes do primeiro, a do passo.</summary>
    internal static double Going(WorldState world, Npc npc, FinePose pose) => pose.Cmps is { } made ? Skidding(world, npc, pose, made / 100.0) : PlayerWalk.PaceNow(world, npc, pose);

    /// <summary>#1361: a aparência do rastro de quem corre por poder agora; nula para quem está parado ou anda como qualquer um.</summary>
    public static string? Trail(WorldState world, Npc npc) =>
        TrailMechanic.Of(world, npc) is { } trail && MpsOf(world, npc) > world.Players.RunMaxMps ? trail : null;

    // --- a física ---

    /// <summary>#1361: vai de carro: a velocidade é do veículo, não das pernas.</summary>
    internal static bool Drives(WorldState world, Npc npc) =>
        npc.BodyTask is { Action: HomeFreight.DriveAction or HomeHaulTrip.RideAction } || DailyCar.OnRoad(world, npc);

    /// <summary>Corre rápido demais para parar de uma vez?</summary>
    internal static bool Fast(WorldState world, double mps) => world.Players.Fast is not null && world.Players.Impact is not null && world.FineTime && mps > world.Players.RunMaxMps;

    /// <summary>Soltou a corrida: o corpo desliza até parar, pelo mesmo trajeto de quem é empurrado (parede, gente, água).</summary>
    internal static void Stop(WorldState world, TickContext ctx, Npc npc, double ux, double uy, double mps)
    {
        if (Sinks(world, npc)) // #1361: na água não há onde frear: ele afunda, e ela bate
            Impacts.Push(world, ctx, npc, ux, uy, Impacts.MassKg(world, npc) * mps, Sunk, null, defended: false, brake: world.Players.Fast!.BrakeG,
                shockMps: Math.Min(mps, world.Players.Impact!.MaxMps) * (world.Players.Fast.ScrapeShare ?? 0.25) * world.Players.Impact.WaterShare);
        else
        {
            var (brake, passed) = SeenBrake(world, npc, ux, uy, mps);
            Impacts.Push(world, ctx, npc, ux, uy, Impacts.MassKg(world, npc) * mps, Brake, null, defended: false, brake: brake, passed: passed, eases: Rests(world, npc, mps) ? StopsSoftly : world.Players.Fast is { RampS: > 0 } ? Braces(world, npc, mps, null) : null); // quem solta já não se força: volta a ter a folga de sempre
        }
        Unmasked(world, ctx, npc, mps);
    }

    /// <summary>#1464: quem solta a corrida perto de uma parede ou de alguém vê o que vem, no tempo dele, e finca o pé para parar antes: freia mais, até tantas vezes quantas ele tem de tempo a
    /// mais que uma pessoa. O que nem assim couber é batida.</summary>
    /// <returns>A freada (em g) e de quem ele desvia no caminho.</returns>
    private static (double Brake, HashSet<long>? Passed) SeenBrake(WorldState world, Npc npc, double ux, double uy, double mps)
    {
        double brake = BrakeOf(world, npc, mps), needs = mps * mps / (2 * 9.81 * brake), length = Math.Sqrt(ux * ux + uy * uy), cellM = world.Players.CellM;
        if (world.Players.Fast is not { RampS: > 0 } || length < 1e-6 || PlayerGround.InsideBuilding(world, npc) is not null) return (brake, null);
        (ux, uy) = (ux / length, uy / length);
        var (x, y) = PlayerCombat.Where(world, npc);
        double open = Math.Min(OpenM(world, npc, x, y, ux, uy, needs + TouchM), PowerMobility.SlideM(world, npc, x, y, ux, uy, needs + TouchM));
        bool sees = SeesInTime(world, npc, ((long)(x * FinePose.PerCell), (long)(y * FinePose.PerCell)), (int)Math.Round(ux * 1000), (int)Math.Round(uy * 1000), mps);
        var near = InTheWay(world, npc, PlayerGround.PoseOf(world, npc), open);
        HashSet<long>? passed = null;
        foreach (var (other, ox, oy) in near)
        {
            double along = ((ox - x) * ux + (oy - y) * uy) * cellM, off = ((oy - y) * ux - (ox - x) * uy) * cellM;
            if (along > open || Math.Abs(off) > PowerMobility.TouchM) continue;
            if (along <= 0 || sees && (Beside(ox, oy, 1) || Beside(ox, oy, -1))) (passed ??= []).Add(other.Id.Value); // por quem já está ao lado, ele já passou
            else open = Math.Min(open, along);
        }
        open -= PowerMobility.TouchM;
        if (open >= needs || LiftedPeople.GentleOf(world, npc) is not null) return (brake, passed); // com alguém nos braços, só o que esse corpo aguenta
        return (Math.Min(mps * mps / (2 * 9.81 * Math.Max(0.1, open)), brake * Braces(world, npc, mps, null)), passed);

        // há chão livre, sem outra pessoa, deste lado dela?
        bool Beside(double ox, double oy, int side)
        {
            double aside = side * (PowerMobility.TouchM + 0.05) / cellM, sx = ox - uy * aside, sy = oy + ux * aside;
            var cell = new CellCoord((int)Math.Floor(sx), (int)Math.Floor(sy));
            return world.Map.TryGetCell(cell, out var ground) && !ground.HasWater && PlayerGround.At(world, cell) is null && !near.Exists(o => Touches(world, sx, sy, o.X, o.Y));
        }
    }

    /// <summary>Quantos metros de chão sem parede nem cerca há a partir deste ponto (em células), até <paramref name="most"/>.</summary>
    internal static double OpenM(WorldState world, Npc npc, double x, double y, double ux, double uy, double most)
    {
        var at = new CellCoord((int)Math.Floor(x), (int)Math.Floor(y));
        for (double gone = 0.25; gone * world.Players.CellM < most; gone += 0.25)
        {
            var next = new CellCoord((int)Math.Floor(x + ux * gone), (int)Math.Floor(y + uy * gone));
            if (next == at) continue;
            if (PlayerGround.At(world, next) is not null || PlayerGround.StepRefusal(world, npc, at, next) is not null) return (gone - 0.25) * world.Players.CellM; // deslizando ninguém acerta a porta
            at = next;
        }
        return most;
    }

    private static bool Sinks(WorldState world, Npc npc) => world.Players.Fast is { RampS: > 0 } && PlayerGround.InsideBuilding(world, npc) is null && PowerMobility.Wet(world, PlayerGround.PoseOf(world, npc));

    /// <summary>#1361: a arrancada (e a perda de fôlego): a velocidade que ele faz agora, indo da que tem para a que as pernas dão, sem saltos. No ar é a mesma curva, a partir do voo
    /// que ele faz sem correr, e vale também para quem solta a corrida: ali não há chão que o freie.</summary>
    internal static double Ramped(WorldState world, Npc npc, FinePose pose, double mps, long elapsedMs)
    {
        double run = world.Players.RunMaxMps;
        if (world.Players.Fast is not { RampS: > 0 } || pose.Hold is not null && pose.Run && (mps >= (pose.Cmps ?? 0) / 100.0 || Nearing(world, npc) is null) && LiftedPeople.GentleOf(world, npc) is null && Keeps(world, npc)) return mps; // #1456: no tempo dele a arrancada é a de uma pessoa: já se vê correr, e o esforço menor também vale na hora
        if (Soars(world, npc)) run = Math.Min(mps, Math.Max(run, PowerMobility.GlideMps(world, npc, pose.Run)));
        else if (!pose.Run || mps <= run || PowerMobility.AirOf(world, npc) is not null) return mps;
        double eased = Eased(world, npc, Math.Max(run, (pose.Cmps ?? 0) / 100.0), mps, elapsedMs);
        return eased > mps && Nearing(world, npc) is { } holds ? Math.Max(mps, Math.Min(eased, holds)) : eased; // #1464: diante do que o enfraquece ele freia, não espera o embalo acabar
    }

    /// <summary>A velocidade depois de <paramref name="elapsedMs"/>, indo da que ele tem para a que quer, pela arrancada de cada um.</summary>
    private static double Eased(WorldState world, Npc npc, double has, double mps, long elapsedMs)
    {
        double x = elapsedMs / 1000.0 / RampS(world, npc), grows = 1 + x + x * x / 2, least = elapsedMs > 0 ? 0.01 : 0; // a pose guarda centímetros por segundo: num passo curto ela ainda muda um
        if (LiftedPeople.GentleOf(world, npc) is { } stands) // #1361: com alguém nos braços, no que esse corpo aguenta
        {
            double gentle = Math.Max(least, stands * 9.81 * elapsedMs / 1000);
            return has < mps ? Math.Min(mps, Math.Min(has * grows, has + gentle)) : Math.Max(mps, Math.Max(has / grows, has - gentle));
        }
        return has < mps ? Math.Min(mps, Math.Max(has * grows, has + least)) : Math.Max(mps, Math.Min(has / grows, has - least));
    }

    /// <summary>#1361: voa solto num mundo com arrancada: a velocidade feita no ar conta como a do chão. Quem escala a parede tem o passo da parede.</summary>
    internal static bool Soars(WorldState world, Npc npc) => world.Players.Fast is { RampS: > 0 } && PowerMobility.AirOf(world, npc) is { } air && !PowerMobility.Clings(world, npc, air);

    private static double RampS(WorldState world, Npc npc) => world.Players.Fast!.RampS / Reach(world, npc);

    /// <summary>#1361: quanto dura (ms) uma ida destes metros a esta velocidade, contando a arrancada.</summary>
    internal static double RampedMs(WorldState world, Npc npc, double mps, double meters)
    {
        double run = world.Players.RunMaxMps;
        if (world.Players.Fast is not { RampS: > 0 } || mps <= run) return meters / mps * 1000;
        double ramp = RampS(world, npc), needs = ramp * (mps - run);
        return 1000 * (needs < meters ? ramp * DeterministicMath.Log(mps / run) + (meters - needs) / mps : ramp * DeterministicMath.Log(1 + meters / (ramp * run)));
    }

    /// <summary>#1361: quanto ele freia (em g) indo a esta velocidade, neste chão.</summary>
    private static double BrakeOf(WorldState world, Npc npc, double mps)
    {
        var fast = world.Players.Fast!;
        bool kept = Keeps(world, npc);
        double brake = kept ? KeptBrake(world, npc, mps) : fast.StopM > 0 ? Math.Max(fast.BrakeG, mps * mps / (2 * 9.81 * fast.StopM)) : fast.BrakeG;
        if (LiftedPeople.GentleOf(world, npc) is { } stands) brake = Math.Min(brake, stands); // #1361
        return kept ? brake : brake * Grip(world, npc);
    }

    /// <summary>#1361: o quanto o pé agarra no chão agora (0 a 1, 1 = firme): o terreno e, fora de casa, a lama, a neve e o gelo do dia. A rua calçada segura na lama.</summary>
    /// <param name="leaves">De onde sai a ida que se está medindo: a duração dela não pergunta onde o corpo está, porque onde ele está sai da duração.</param>
    public static double Grip(WorldState world, Npc npc, CellCoord? leaves = null)
    {
        if (world.Players.Fast is not { TurnM: > 0 } fast || leaves is null && PlayerGround.InsideBuilding(world, npc) is not null) return 1;
        var cell = leaves ?? PlayerGround.PoseOf(world, npc);
        if (!world.Map.TryGetCell(cell, out var ground)) return 1;
        if (world.GroundMarks is not null && PowerElements.Iced(world, cell)) return (fast.DayGrip ?? Usual).Ice; // #1369
        if (fast.RampS > 0 && ground.HasWater) return WaterGrip;
        double grip = fast.TerrainGrip?.TryGetValue(ground.Terrain.Id, out double of) == true ? of : 1;
        if (world.Snares is not null && leaves is null) grip = Math.Min(grip, SnareGrip(world, cell)); // quem sai de casa não sabe do que lhe armaram
        if (WeatherNow.RowAt(world, cell) is not { } row) return grip;
        var rules = world.ClimateRules.Weather!;
        var held = fast.DayGrip ?? Usual;
        double day = WeatherNow.Ground(rules, row) switch
        {
            GroundWeather.Snow => row.SnowMm >= held.DeepSnowMm ? held.DeepSnow : held.Snow,
            GroundWeather.Frozen => row.SoilPm >= rules.WetAbovePm ? held.Ice : held.Frozen,
            GroundWeather.HeavyMud when !Paved(world, cell) => held.HeavyMud,
            GroundWeather.Mud when !Paved(world, cell) => held.Mud,
            GroundWeather.Wet or GroundWeather.Mud or GroundWeather.HeavyMud => held.Wet, // a rua calçada não vira lama, mas está molhada
            _ => 1,
        };
        return Math.Min(grip, day);
    }

    private const double WaterGrip = 0.4; // #1361: por cima da água o pé escorrega para o lado
    private static readonly DayGripRules Usual = new();

    private static bool Paved(WorldState world, CellCoord cell) =>
        world.StreetsOn && world.Ground is { } ground && ground.SurfaceAt(cell) is (GroundSurface.Gravel or GroundSurface.Stone);

    /// <summary>#1361: o que a curva faz com quem corre.</summary>
    internal enum TurnEnd { Holds, Falls, Stops }

    private const double TurnsBack = 150; // graus: voltar sobre os passos é freada, não curva

    /// <summary>#1361: virou para o rumo novo: a curva soma ao que o chão ainda não segurou. Quem já derrapava e passa do limite cai; quem não derrapava tem o aviso antes.</summary>
    internal static (FinePose Pose, TurnEnd End) Turn(WorldState world, Npc npc, FinePose pose, int hx, int hy, double mps)
    {
        double turned = hx == pose.HeadingX && hy == pose.HeadingY ? 0 : Degrees(((double)hx * pose.HeadingX + (double)hy * pose.HeadingY)
            / Math.Sqrt(((double)hx * hx + (double)hy * hy) * ((double)pose.HeadingX * pose.HeadingX + (double)pose.HeadingY * pose.HeadingY))); // #1441: o rumo guardado é arredondado, e o mesmo rumo não é curva
        if (turned >= TurnsBack) return (pose, TurnEnd.Stops);
        if (turned < 0.05) return (pose, TurnEnd.Holds);
        if ((long)pose.HeadingX * hy < (long)pose.HeadingY * hx) turned = -turned; // para o outro lado: desfaz a curva que o embalo ainda não fez
        double before = pose.Lean / 10.0, after = before + turned, most = LeanFor(world, npc, mps, 1);
        if (Skid(world, npc, mps, after) < 1) return (pose with { Lean = Tenths(after) }, TurnEnd.Holds);
        return Skid(world, npc, mps, before) > 0 && Math.Abs(after) > Math.Abs(before) ? (pose, Minds(world, npc) && Grip(world, npc) >= Slick ? TurnEnd.Stops : TurnEnd.Falls) : (pose with { Lean = Tenths(Math.Clamp(after, -most, most)) }, TurnEnd.Holds);
    }

    private static int Tenths(double degrees) => (int)Math.Round(degrees * 10);

    /// <summary>O ângulo (graus) entre dois rumos, pelo cosseno; por bisseção, para dar o mesmo em qualquer máquina.</summary>
    private static double Degrees(double cos)
    {
        double low = 0, high = 0.5;
        for (int i = 0; i < 24; i++)
        {
            double mid = (low + high) / 2;
            if (DeterministicMath.CosTurns(mid) > cos) low = mid; else high = mid;
        }
        return low * 360;
    }

    /// <summary>#1361: quanto ele derrapa (0 = nada, 1 = no limite de cair) com esta curva por segurar. Só pesa a parte da velocidade que passa da corrida de uma pessoa.</summary>
    private static double Skid(WorldState world, Npc npc, double mps, double lean)
    {
        var fast = world.Players.Fast!;
        mps = Felt(world, npc, mps); // #1456
        double over = mps - world.Players.RunMaxMps, from = fast.SkidDeg ?? 60, to = fast.FallDeg ?? 130;
        if (lean == 0 || over <= 0) return 0;
        return Math.Clamp((Math.Abs(lean) * over / mps / Grip(world, npc) - from) / (to - from), 0, 1);
    }

    private static double LeanFor(WorldState world, Npc npc, double mps, double skid)
    {
        var fast = world.Players.Fast!;
        double from = fast.SkidDeg ?? 60, to = fast.FallDeg ?? 130;
        return (from + (to - from) * skid) * Grip(world, npc) * mps / Math.Max(0.01, mps - world.Players.RunMaxMps);
    }

    /// <summary>#1361: a velocidade que a derrapagem deixa.</summary>
    internal static double Skidding(WorldState world, Npc npc, FinePose pose, double mps) =>
        pose.Lean == 0 || world.Players.Fast is not { TurnM: > 0 } fast || mps <= world.Players.RunMaxMps ? mps
            : world.Players.RunMaxMps + (mps - world.Players.RunMaxMps) * (1 - (fast.SkidLoss ?? 0.6) * Skid(world, npc, mps, pose.Lean / 10.0));

    /// <summary>#1361: o quanto o corpo derrapa agora (0 a 1), para a tela.</summary>
    public static double SkidOf(WorldState world, Npc npc) =>
        world.Players.Fast is { TurnM: > 0 } && npc.Fine is { Lean: not 0 } pose && (pose.HeadingX != 0 || pose.HeadingY != 0) ? Skid(world, npc, Going(world, npc, pose), pose.Lean / 10.0) : 0;

    /// <summary>#1361: andou tantos metros: o chão segura um tanto da curva, um raio de <see cref="FastBodyRules.TurnM"/> por radiano (é a velocidade ao quadrado sobre o raio,
    /// no passo de quem corre).</summary>
    internal static FinePose Settled(WorldState world, Npc npc, FinePose pose, double meters) =>
        pose.Lean == 0 || world.Players.Fast is not { TurnM: > 0 } fast ? pose
            : pose with { Lean = Math.Sign(pose.Lean) * Math.Max(0, Math.Abs(pose.Lean) - (int)Math.Ceiling(meters / fast.TurnM * 573 * Grip(world, npc))) };

    /// <summary>#1361: perdeu o pé: cai para onde ia, com a velocidade que tinha, e rala no chão.</summary>
    internal static void Slip(WorldState world, TickContext ctx, Npc npc, double ux, double uy, double mps)
    {
        var (setter, unseen, news) = WhoLaid(world, npc); // #1361: escorregou no que alguém espalhou ali
        Impacts.Push(world, ctx, npc, ux, uy, Impacts.MassKg(world, npc) * mps, Slipped, setter, defended: false, unseen: unseen, news: news, eases: Rests(world, npc, mps) ? StopsSoftly : null,
            shockMps: Math.Min(mps, world.Players.Impact!.MaxMps) * Math.Sqrt(Math.Sqrt(Math.Max(1, mps / world.Players.Impact.MaxMps))) * (world.Players.Fast!.ScrapeShare ?? 0.25)); // acima do limite do empurrão ele mais rola do que rala: o dano ainda cresce, bem menos
        Unmasked(world, ctx, npc, mps);
    }

    /// <summary>#1361: apagou correndo: o corpo leva o embalo, cai e se fere conforme a velocidade. Quem apaga ao volante não cai do carro.</summary>
    internal static void Collapse(WorldState world, TickContext ctx, Npc npc)
    {
        double mps = MpsOf(world, npc);
        if (Fast(world, mps) && !Impacts.Down(world, npc) && Way(world, npc) is var (ux, uy)) Slip(world, ctx, npc, ux, uy, mps);
    }

    /// <summary>#1361: as pernas de agora já não dão a velocidade em que ele vem (a forma acabou, a energia zerou, algo o enfraqueceu): sem força ele cai; com ela, freia
    /// deslizando.</summary>
    /// <returns>Se perdeu a corrida.</returns>
    internal static bool Loses(WorldState world, TickContext ctx, Npc npc, double? came = null)
    {
        if (world.Players.Fast is null || Impacts.Down(world, npc) || PowerMobility.AirOf(world, npc) is not null) return false;
        double mps = came ?? MpsOf(world, npc);
        if (!Fast(world, mps)) return false;
        double able = Math.Max(world.Players.RunMaxMps, PlayerWalk.CanExert(world, npc) ? PowerMobility.SprintOf(world, npc)?.Mps ?? 0 : 0);
        able = Math.Max(able, npc.Fine is { } pose && (pose.HeadingX != 0 || pose.HeadingY != 0) ? PlayerWalk.LegsNow(world, npc, pose) // qualquer poder que apresse o passo, não só o de correr
            : PowerMobility.PacedMps(world, npc, world.Players.WalkMps, running: false));
        if (able > world.Players.RunMaxMps && world.Players.Fast.RampS > 0 && npc.Fine is { Run: true, Cmps: not null } && !PowerMobility.Weakened(world, npc)) return false; // ainda corre por poder: perde velocidade aos poucos
        if (!TooFast(world, mps, able) || Way(world, npc) is not var (ux, uy)) return false;
        if (PowerMobility.Weakened(world, npc)) Slip(world, ctx, npc, ux, uy, mps);
        else Stop(world, ctx, npc, ux, uy, mps);
        return true;
    }

    /// <summary>#1441: perto do que o enfraquece, quem corre sente a força faltar antes de chegar: a velocidade (m/s) que ainda tem ali é a que ele perde sozinho no espaço que resta, até a que
    /// lhe sobra lá dentro. Quem é apanhado de repente (um golpe, algo que veio até ele) cai como sempre. Nulo = nada por perto.</summary>
    internal static double? Nearing(WorldState world, Npc npc) => npc.Fine is { Run: true, Cmps: { } made } pose
        && (pose.HeadingX != 0 || pose.HeadingY != 0) ? Nearing(world, npc, new CellCoord(pose.CellX, pose.CellY), (pose.HeadingX, pose.HeadingY), made / 100.0, world.TickDeltaMs) : null;

    /// <summary>O mesmo para quem está em <paramref name="cell"/> a <paramref name="mps"/> e só volta a sentir daqui a <paramref name="sliceMs"/>.</summary>
    private static double? Nearing(WorldState world, Npc npc, CellCoord cell, (double X, double Y) way, double mps, long sliceMs)
    {
        if (world.Players.Fast is not { RampS: > 0 } || world.Extraordinary.Origins is not { Emitters.Count: > 0 }
            || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier || PowerMobility.WholeSprint(world, npc) is not { } whole || whole <= world.Players.RunMaxMps) return null;
        double run = world.Players.RunMaxMps, room = world.Players.Fast.StopM > 0 ? world.Players.Fast.StopM : RampS(world, npc) * whole, length = Math.Max(1e-6, Math.Sqrt(way.X * way.X + way.Y * way.Y)), step = mps * sliceMs / 1000 + world.Players.CellM; // o que anda até sentir de novo, e a folga da grade
        if (PowerEmissions.AheadOf(world, npc, carrier, cell, (way.X / length, way.Y / length), room + step, 1 / room) is not var (left, keeps)) return null;
        double least = Math.Max(run, whole * keeps);
        return Math.Sqrt(least * least + Math.Max(0, whole * whole - least * least) * Math.Max(0, left - step) / room);
    }

    /// <summary>#1361: vai tão acima do que as pernas dão que não para de uma vez?</summary>
    internal static bool TooFast(WorldState world, double mps, double able) => mps - able > Math.Max(world.Players.RunMaxMps, mps / 3);

    /// <summary>#1361: algo mudou no poder de quem viaja: confere a corrida já (fora da conta de quem chamou, que pode estar no meio do passo dele). O corpo conduzido confere
    /// no passo dele. <paramref name="came"/>: a que velocidade vinha, para quem já não tem o poder de que ela sairia (#1368).</summary>
    internal static void Falter(WorldState world, TickContext ctx, Npc npc, double? came = null)
    {
        if (world.Players.Fast is null || !world.FineTime || npc.CurrentAction != ActionType.Travel || !Fast(world, came ?? MpsOf(world, npc))) return;
        ctx.ScheduleEventAtMs(world.CurrentDate.TotalMilliseconds + 1, ImpactSystem.SystemName, $"{TripEvent}|{npc.Id.Value}|{npc.ActionStartedAtMs}|{Loss}{(came is { } mps ? string.Create(CultureInfo.InvariantCulture, $":{mps * 100:0}") : "")}");
    }

    /// <summary>Para onde o corpo vai agora: o rumo do passo solto ou o do caminho.</summary>
    private static (double X, double Y)? Way(WorldState world, Npc npc)
    {
        if (npc.Fine is { } pose && (pose.HeadingX != 0 || pose.HeadingY != 0)) return (pose.HeadingX, pose.HeadingY);
        if (npc.BodyTask is { Cmps: not null } errand) return (errand.CellX - npc.CurrentLocation.X, errand.CellY - npc.CurrentLocation.Y); // #1397
        if (npc.CurrentAction != ActionType.Travel || npc.TravelLegTo is not { } to) return null;
        var cells = PowerMobility.TripCells(world, npc, npc.TravelOrigin, to);
        long span = npc.TravelLegEndMs - npc.ActionStartedAtMs;
        if (cells.Count < 2 || span <= 0) return null;
        int at = Math.Clamp((int)((world.CurrentDate.TotalMilliseconds - npc.ActionStartedAtMs) * (cells.Count - 1) / span), 0, cells.Count - 2);
        return (cells[at + 1].X - cells[at].X, cells[at + 1].Y - cells[at].Y);
    }

    // --- quem viaja sozinho ---

    internal const string TripEvent = "trip";
    private const string Loss = "perde";
    private static readonly double[] Paces = [1, 0.75, 0.5, 0.3, 0.15];

    /// <summary>#1361: a que velocidade (m/s) o NPC faz uma ida destes metros: a maior que o chão deixa e que a fome paga, sobrando o que a prudência dele guarda. 0 = vai como
    /// qualquer pessoa. Quem não teme nada não guarda nada, e pode errar a conta.</summary>
    internal static double PlanMps(WorldState world, Npc npc, double top, double meters, CellCoord? leaves = null, IReadOnlyList<CellCoord>? way = null, bool errand = false)
    {
        double most = Careful(world, npc, top, leaves);
        if (LiftedPeople.WindOf(world, npc) is { } stands) most = Math.Min(most, stands); // #1361: não mais do que aguenta quem ele leva
        if (leaves is { } from) most = Considerate(world, npc, most, from, way);
        if (world.Players.Fast is not { WeakHunger: > 0, HungerShare: > 0 } fast || most <= world.Players.RunMaxMps) return most;
        double has = npc.HungerNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds), keeps = errand ? fast.WeakHunger : fast.WeakHunger * Math.Min(1, npc.Personality.RiskAversion / 50.0); // #1397: por uma visita ou uma compra ninguém passa fome
        foreach (double share in Paces)
        {
            double mps = world.Players.RunMaxMps + (most - world.Players.RunMaxMps) * share;
            if (has - HungerPerMeter(world, npc, mps) * meters >= keeps) return mps;
        }
        return 0;
    }

    /// <summary>#1361: destes metros, a que velocidade o fôlego chega ao fim sem faltar; 0 = vai como qualquer pessoa.</summary>
    internal static double BreathMps(WorldState world, Npc npc, double most, double meters, CellCoord? leaves)
    {
        double run = world.Players.RunMaxMps;
        if (most <= run) return most;
        foreach (double share in BreathPaces)
            if (run + (most - run) * share is var mps && PowerBreath.Pays(world, npc, mps, RampedMs(world, npc, mps, meters), leaves)) return mps;
        return 0;
    }

    private static readonly double[] BreathPaces = [1, 0.85, 0.7, 0.55, 0.4, 0.28, 0.18, 0.1, 0.05];

    /// <summary>#1361: saiu correndo: se a fome não chega até lá, ou se ele corre mais do que o chão segura, o tombo tem hora no caminho, pela regra de quem é conduzido.</summary>
    internal static void Departed(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.Players.Fast is not { WeakHunger: > 0 } fast || !world.FineTime || npc.TravelLegTo is not { } to || TravelPose.HourlyLeg(npc)
            || PowerMobility.SprintOf(world, npc, leaves: npc.TravelOrigin) is not { } sprint || PowerMobility.FlightPlan(world, npc, npc.TravelOrigin, to) is not null) return;
        double mps = MpsOf(world, npc);
        if (!Fast(world, mps)) return;
        long span = npc.TravelLegEndMs - npc.ActionStartedAtMs;
        double cost = HungerPerMeter(world, npc, mps) * mps * span / 1000, has = npc.HungerNeed.ValueAtMs(npc.ActionStartedAtMs), at = 2;
        if (cost > 0 && has - cost < fast.FaintHunger) at = Math.Max(0, (has - fast.FaintHunger) / cost);
        double firm = world.Players.RunMaxMps + (sprint.Mps - world.Players.RunMaxMps) * Grip(world, npc, npc.TravelOrigin);
        if (mps > firm * 1.001)
        {
            var rng = ctx.OneShot($"run-slip-{npc.Id.Value}-{npc.ActionStartedAtMs}");
            if (rng.NextDouble() < 1 - firm / mps) at = Math.Min(at, rng.NextDouble());
        }
        if (RopeShare(world, npc, npc.TravelOrigin, to, mps) is var rope && rope < at)
            ctx.ScheduleEventAtMs(npc.ActionStartedAtMs + Math.Max(1, (long)(span * rope)), ImpactSystem.SystemName, $"{TripEvent}|{npc.Id.Value}|{npc.ActionStartedAtMs}|corda");
        else if (at < 1) ctx.ScheduleEventAtMs(npc.ActionStartedAtMs + Math.Max(1, (long)(span * at)), ImpactSystem.SystemName, $"{TripEvent}|{npc.Id.Value}|{npc.ActionStartedAtMs}|cai");
    }

    /// <summary>#1361: a hora marcada no caminho chegou: se ele ainda faz essa ida, cai (ou confere se perdeu a corrida). O trecho andado ele paga ao cair.</summary>
    internal static void OnTrip(WorldState world, TickContext ctx, Npc npc, long started, string kind)
    {
        if (npc.CurrentAction != ActionType.Travel || npc.ActionStartedAtMs != started) return;
        if (kind == "cai") Collapse(world, ctx, npc);
        else if (kind == "corda") SpringTrip(world, ctx, npc);
        else Loses(world, ctx, npc, kind.Length > Loss.Length && long.TryParse(kind.AsSpan(Loss.Length + 1), CultureInfo.InvariantCulture, out long cmps) ? cmps / 100.0 : null);
    }

    /// <summary>#1361: quem viaja sozinho conhece o chão: corre o que a aderência deixa; quem gosta de risco abusa um pouco.</summary>
    internal static double Careful(WorldState world, Npc npc, double mps, CellCoord? leaves = null)
    {
        if (mps <= world.Players.RunMaxMps) return mps;
        double grip = Grip(world, npc, leaves), dares = Math.Max(0, 40 - npc.Personality.RiskAversion) / 80.0;
        return world.Players.RunMaxMps + (mps - world.Players.RunMaxMps) * (grip + (1 - grip) * dares);
    }

    /// <summary>Bateu de frente: o choque é o da velocidade, menos o que quem reage rápido consegue frear antes.</summary>
    internal static void Hit(WorldState world, TickContext ctx, Npc npc, double ux, double uy, double mps, int? pace = null)
    {
        double left = mps / Braces(world, npc, mps, pace);
        Impacts.Push(world, ctx, npc, ux, uy, Impacts.MassKg(world, npc) * left, Crash, null, defended: false);
        Unmasked(world, ctx, npc, mps);
    }

    /// <summary>Alguém estava no caminho: os dois saem na velocidade comum, e o choque é a diferença de cada um.</summary>
    internal static void Ram(WorldState world, TickContext ctx, Npc npc, Npc other, double ux, double uy, double mps, int? pace = null)
    {
        double left = world.Players.Fast is { RampS: > 0 } ? mps / Braces(world, npc, mps, pace) : mps; // #1441
        double mass = Impacts.MassKg(world, npc), lost = Impacts.Rammed(world, ctx, other, ux, uy, mass, left, Impacts.Body, npc);
        if (lost > 0 && npc.IsAlive) Impacts.Push(world, ctx, npc, ux, uy, mass * (left - lost), Crash, null, defended: false, shockMps: lost, beside: other.Id.Value);
        Unmasked(world, ctx, npc, mps);
    }

    private const double PersonSightM = 25, PersonNightSightM = 8; // de que distância se vê alguém de pé no caminho

    /// <summary>#1441: quantas vezes mais tempo do que uma pessoa ele tem a esta velocidade: o mundo devagar que o poder lhe dá, vezes o quanto reage depressa. É dele, haja ou não outro jogador
    /// (com outro o relógio de todos não muda, mas o corpo continua a ver assim).</summary>
    private static double Quickness(WorldState world, Npc npc, double mps) =>
        Math.Max(1, AttributeMechanic.ReactionSpeedMultiplier(world, npc)) * (world.Players.Fast is { RampS: > 0 } ? Math.Max(100 / Math.Max(1, ScaleAt(world, npc, mps)), Minds(world, npc) ? mps / Math.Max(1, SeemsMps(world, npc, mps)) : 1) : 1);

    /// <summary>#1441: por quanto a freada de última hora divide o choque: no tempo dele, ele vê e segura o corpo. Quem se força além do limite não tem folga para isso.</summary>
    internal static double Braces(WorldState world, Npc npc, double mps, int? pace) =>
        Beyond(world, pace) ? Math.Max(1, AttributeMechanic.ReactionSpeedMultiplier(world, npc))
            : Math.Max(Quickness(world, npc, mps), world.Players.Fast is { RampS: > 0 } && ScaleAt(world, npc, mps) < 100 ? mps / (2 * world.Players.RunMaxMps) : 1); // o que passa do último degrau do poder ele já vê parado: o choque não passa do de duas corridas de uma pessoa

    /// <summary>#1441: vindo neste rumo, viu a tempo quem está à frente? Conta o caminho aberto atrás dele (quem sai de trás de uma casa aparece em cima da hora), a luz, o tempo que ele tem e o
    /// chão, que precisa segurar o desvio.</summary>
    internal static bool SeesInTime(WorldState world, Npc npc, (long X, long Y) at, int hx, int hy, double mps)
    {
        if (world.Players.Fast is not { RampS: > 0 } fast || PlayerGround.InsideBuilding(world, npc) is not null) return false;
        double most = PowerSun.IsNight(world, world.CurrentDate.TotalMilliseconds) ? PersonNightSightM : PersonSightM, cellM = world.Players.CellM, seen = 0;
        double swerve = Math.Sqrt(4 * TouchM * Math.Max(TouchM, fast.TurnM) / Math.Max(0.05, Grip(world, npc))); // m para sair da frente, pelo raio da curva que o chão segura
        double needs = Math.Max(swerve, DodgeS * mps / Quickness(world, npc, mps));
        if (needs > most) return false;
        for (int i = 1; seen < needs; i++, seen += cellM)
            if (PlayerGround.At(world, new CellCoord((int)Math.Floor(at.X / (double)FinePose.PerCell - i * hx / 1000.0), (int)Math.Floor(at.Y / (double)FinePose.PerCell - i * hy / 1000.0))) is not null) return false;
        return true;
    }

    /// <summary>A que distância (células) do outro ele passa sem o tocar.</summary>
    internal static double ClearCells(WorldState world) => (TouchM + 0.05) / Math.Max(0.1, world.Players.CellM);

    /// <summary>Quem está perto o bastante para ser atropelado neste trecho.</summary>
    internal static List<(Npc Npc, double X, double Y)> InTheWay(WorldState world, Npc npc, CellCoord cell, double meters)
    {
        long? inside = PlayerGround.InsideBuilding(world, npc);
        int reach = (int)Math.Ceiling(meters / world.Players.CellM) + 1;
        var near = new List<(Npc, double, double)>();
        foreach (var other in PowerWitness.Around(world, cell, reach).DistinctBy(n => n.Id.Value).OrderBy(n => n.Id.Value))
        {
            if (other.Id == npc.Id || !Impacts.CanBeMoved(world, other) || Impacts.Down(world, other) || PlayerGround.InsideBuilding(world, other) != inside || PlayerGround.FloorOf(other) != PlayerGround.FloorOf(npc)
                || Impacts.BearerOf(world, other) is not null || PowerMobility.HeightM(world, other) > 1.6) continue;
            var (x, y) = PlayerCombat.Where(world, other);
            near.Add((other, x, y));
        }
        return near;
    }

    internal static bool Touches(WorldState world, double x, double y, double ox, double oy) =>
        ((x - ox) * (x - ox) + (y - oy) * (y - oy)) * world.Players.CellM * world.Players.CellM <= TouchM * TouchM;

    /// <summary>Barrado num eixo, o que sobra do rumo no outro: pouco = foi de frente.</summary>
    internal static bool HeadOn(int along) => Math.Abs(along) < Slanted * 1000;

    // --- o teto de cada um ---

    /// <summary>#1361: quantas vezes a velocidade que o poder diz esta pessoa alcança: o que nasceu com ela (sempre o mesmo, da semente do mundo) e o domínio do poder.</summary>
    internal static double Reach(WorldState world, Npc npc)
    {
        if (world.Players.Fast is not { } fast || fast is { CeilingSpread: 0, CeilingGain: 0 }) return 1;
        double born = fast.CeilingSpread > 0 ? 1 + fast.CeilingSpread * (2 * DeterministicChoice.InUnitInterval(world.OriginSeed(), npc.Id, "speed-ceiling") - 1) : 1;
        return born * (1 + fast.CeilingGain * PowerEnergy.MasteryShare(world.CarrierOf(npc.Id)));
    }

    /// <summary>#1361: o teto (m/s) deste corpo: o mais rápido que algum poder ou forma que ele sabe o deixa ir; nulo para quem não corre por poder.</summary>
    public static double? CeilingOf(WorldState world, Npc npc) => PowerMobility.WholeSprint(world, npc, forms: true);

    /// <summary>Quanto a corrida pesa a esta velocidade: o ar que o corpo empurra é do poder, na medida do alcance de cada um; perto do próprio teto, cresce depressa.</summary>
    private static double Effort(WorldState world, Npc npc, double mps)
    {
        var fast = world.Players.Fast!;
        double reach = Reach(world, npc), ease = reach * reach * reach * reach; // quem alcança N vezes mais sustenta o próprio teto muito mais tempo
        ease *= Rested(world, npc); // exausto, cada metro pesa mais
        if (fast.Strain <= 0 || CeilingOf(world, npc) is not { } ceiling) return 1 / ease;
        double near = Math.Min(1, mps / ceiling), steep = 1;
        for (int i = fast.StrainPower ?? 6; i > 0; i--) steep *= near;
        return (1 + fast.Strain * steep) / ease;
    }

    /// <summary>#1361: por quantos segundos de mundo o corpo aguenta correr assim até a fome derrubá-lo (sem desmaio no cenário, até ela acabar), contando que ele perde
    /// velocidade quando a fome aperta; nulo = não cansa disto. <paramref name="felt"/>: no relógio de quem joga, que anda mais que o do mundo enquanto ele corre.</summary>
    public static double? LeftSeconds(WorldState world, Npc npc, bool felt = false)
    {
        bool alone = felt && TimeScaleMechanic.Exists(world) && PlayerService.PlayersPresent(world) == 1;
        double kept = alone && Keeps(world, npc) ? KeptScale(world, npc) / 100 : 0; // #1456
        double Clock(double at) => kept > 0 ? kept : alone ? ScaleAt(world, npc, at) / 100 : 1;
        double mps = MpsOf(world, npc), run = world.Players.RunMaxMps;
        if (world.Players.Fast is not { } fast || HungerPerMeter(world, npc, mps) * mps is not (> 0 and var each)) return null;
        double has = npc.HungerNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds), whole = Math.Max(fast.FaintHunger, Math.Min(has, fast.WeakHunger));
        double seconds = Math.Max(0, has - whole) / each / Clock(mps);
        const int slices = 12;
        double slice = (whole - fast.FaintHunger) / slices;
        for (int i = 0; i < slices && slice > 0; i++)
        {
            double then = run + (mps - run) * (whole - (i + 0.5) * slice) / whole;
            if (HungerPerMeter(world, npc, then) * then is > 0 and var slower) seconds += slice / slower / Clock(then);
        }
        return Math.Min(seconds, PowerBreath.LeftSeconds(world, npc, mps) / Clock(mps) ?? double.MaxValue);
    }

    /// <summary>A fome (pontos) de cada metro: 1 kcal por quilo por quilômetro, mais o ar que o corpo empurra (com o quadrado da velocidade).</summary>
    internal static double HungerPerMeter(WorldState world, Npc npc, double mps)
    {
        if (world.Players.Fast is not { HungerShare: > 0 } fast || mps <= world.Players.RunMaxMps || Drives(world, npc)) return 0;
        const double joulesPerKgM = 4.184, airDrag = 0.3 / 0.25, joulesPerDay = 8_400_000; // o músculo aproveita um quarto
        double pace = fast.PaceCost > 0 ? fast.PaceCost * Math.Sqrt(mps - world.Players.RunMaxMps) : airDrag * mps * mps;
        double joules = (Impacts.MassKg(world, npc) * joulesPerKgM + pace) * Effort(world, npc, mps);
        return fast.HungerShare * joules / joulesPerDay * Math.Abs(npc.HungerNeed.DecayRatePerHour) * 24;
    }

    /// <summary>A fome da corrida.</summary>
    internal static void Exert(WorldState world, TickContext? ctx, Npc npc, double mps, double meters)
    {
        if (meters <= 0 || HungerPerMeter(world, npc, mps) is not (> 0 and var each)) return;
        var fast = world.Players.Fast!;
        long now = world.CurrentDate.TotalMilliseconds;
        npc.SetBuiltinNeedAtMs("hunger", Math.Max(0, npc.HungerNeed.ValueAtMs(now) - each * meters), now);
        if (fast.SleepShare > 0) npc.SetBuiltinNeedAtMs("sleep", Math.Max(0, npc.SleepNeed.ValueAtMs(now) - each * meters * fast.SleepShare), now);
        if (ctx is not null && fast.FaintHunger > 0 && npc.HungerNeed.ValueAtMs(now) <= fast.FaintHunger) Fainting.Starve(ctx, npc, now + 1);
    }

    /// <summary>#1361: a velocidade que a corrida por poder alcança com a fome de agora: abaixo de <see cref="FastBodyRules.WeakHunger"/> o corpo perde força, até a
    /// corrida de qualquer pessoa. O mundo volta a andar junto, porque a escala sai da velocidade.</summary>
    internal static double Fed(WorldState world, Npc npc, double mps, CellCoord? leaves = null) =>
        mps > world.Players.RunMaxMps && Vigor(world, npc, leaves) is < 1 and var left ? world.Players.RunMaxMps + (mps - world.Players.RunMaxMps) * left : mps;

    /// <summary>#1361: quanto do corpo a fome, o frio e o cansaço deixam (0 a 1).</summary>
    internal static double Vigor(WorldState world, Npc npc, CellCoord? leaves = null) => (Left(world, npc) ?? 1) * Warm(world, npc, leaves) * Rested(world, npc);

    /// <summary>#1361: quanto da corrida o frio deixa (0 a 1), pelo frio que o corpo sente e pelo quanto resiste a ele: fora, a sensação de agora mais a roupa de inverno; dentro, a
    /// casa sem lenha (#1338). Medindo uma ida, é o frio de onde ela sai (<paramref name="leaves"/>).</summary>
    private static double Warm(WorldState world, Npc npc, CellCoord? leaves = null)
    {
        if (world.Players.Fast is not { StiffBelowC: { } from, StiffSpanC: > 0 and var span } fast || FeltC(world, npc, leaves) is not { } feels) return 1;
        double lost = Math.Clamp((from - feels) / span, 0, 1);
        return lost <= 0 ? 1 : Math.Clamp(1 - lost * (fast.ColdDamage is { } cold ? PowerCombat.Passes(world, npc, cold) : 1), 0, 1); // #1370: quem é fraco ao frio trava de vez, não passa disso
    }

    /// <summary>O frio no corpo de quem corre, em °C; nulo onde não há o que sentir (sem clima, ou dentro de casa aquecida).</summary>
    private static double? FeltC(WorldState world, Npc npc, CellCoord? leaves)
    {
        if (leaves is null && PlayerGround.InsideBuilding(world, npc) is { } roof) return Hearth.HearthNow.IndoorC(world, npc, new(roof));
        var cell = leaves ?? PlayerGround.PoseOf(world, npc);
        return WeatherNow.RowAt(world, cell) is { } row
            ? WeatherNow.ApparentC(WeatherNow.TemperatureAt(world, cell, world.CurrentDate.TotalHours), row) + Hearth.HearthNow.GarmentC(world, npc.Id) : null;
    }

    /// <summary>#1361: quanto da corrida o cansaço deixa (0,05 a 1).</summary>
    private static double Rested(WorldState world, Npc npc) =>
        world.Players.Fast is { WeakSleep: > 0 } fast ? Math.Clamp(npc.SleepNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds) / fast.WeakSleep, 0.05, 1) : 1;

    private static double? Left(WorldState world, Npc npc) =>
        world.Players.Fast is { WeakHunger: > 0 } fast && npc.HungerNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds) is var hunger && hunger < fast.WeakHunger
            ? Math.Max(0, hunger) / fast.WeakHunger : null;

    /// <summary>O que segura a corrida por poder: <c>Share</c> (0 a 1) é quanto dela sobra, e <c>Why</c> o que mais pesa (<c>hunger</c>, <c>tired</c>, <c>cold</c>,
    /// <c>weakness</c> ou <c>energy</c>).</summary>
    public readonly record struct Hold(double Share, string Why);

    /// <summary>#1361: o que segura a corrida por poder deste corpo agora; nulo se ela está inteira ou se ele não corre por poder.</summary>
    public static Hold? HoldOf(WorldState world, Npc npc)
    {
        if (world.Players.Fast is null || PowerMobility.WholeSprint(world, npc) is not { } whole || whole <= world.Players.RunMaxMps) return null;
        double run = world.Players.RunMaxMps, fed = Left(world, npc) ?? 1, warm = Warm(world, npc), rested = Rested(world, npc);
        double able = PowerMobility.SprintOf(world, npc)?.Mps ?? run, share = Math.Clamp((able - run) / (whole - run), 0, 1);
        if (Nearing(world, npc) is { } near && near < able) return new Hold(Math.Round(Math.Clamp((near - run) / (whole - run), 0, 1), 2), "weakness"); // #1441
        if (share > 0.995) return null;
        double body = fed * warm * rested, power = body > 0 ? share / body : 1; // o que falta e não é do corpo é do poder
        string why = warm < Math.Min(fed, rested) ? "cold" : rested < fed ? "tired" : "hunger";
        return new Hold(Math.Round(share, 2), power < Math.Min(fed, Math.Min(warm, rested)) - 1e-6 ? PowerMobility.Weakened(world, npc) ? "weakness" : PowerBreath.Share(world, npc) < PowerBreath.Winded ? "breath" : "energy" : why);
    }

    /// <summary>#1361: quantas vezes mais rápido que uma pessoa este corpo se mexe na briga: o que ele corre por poder sobre a corrida comum (com fome, menos). Só com o poder em
    /// uso: correndo agora, ou numa forma que dá a corrida.</summary>
    internal static double Hands(WorldState world, Npc npc)
    {
        if (world.Players.Fast is not { QuickHands: true } || world.Players.RunMaxMps <= 0 || PowerMobility.SprintOf(world, npc) is not { } sprint) return 1;
        return MpsOf(world, npc) > world.Players.RunMaxMps || PowerMobility.FormRuns(world, npc) ? Math.Max(1, sprint.Mps / world.Players.RunMaxMps) : 1;
    }

    /// <summary>#1361: o golpe rápido custa a fome de correr por aquele instante.</summary>
    internal static void PayHands(WorldState world, TickContext? ctx, Npc npc, long tookMs)
    {
        if (Hands(world, npc) > 1 && PowerMobility.SprintOf(world, npc) is { } sprint) Exert(world, ctx, npc, sprint.Mps, sprint.Mps * tookMs / 1000);
    }

    /// <summary>A fome ainda derruba quem correu demais?</summary>
    internal static bool Spent(WorldState world, Npc npc) =>
        world.Players.Fast is { FaintHunger: > 0 } fast && npc.HungerNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds) <= fast.FaintHunger;

    // --- quem vê ---

    /// <summary>Quem olha consegue saber quem é? O olho comum só vê um rastro; o de quem reage mais rápido acompanha.</summary>
    internal static bool Recognizes(WorldState world, Npc observer, Npc npc) => world.Players.Fast is not { } || Follows(world, observer, MpsOf(world, npc));

    /// <summary>O olho comum só vê um rastro dele agora?</summary>
    public static bool Blurred(WorldState world, Npc npc) => world.Players.Fast is { } fast && world.CarrierOf(npc.Id) is not null && MpsOf(world, npc) >= fast.BlurMps;

    /// <summary>#1369: o olho acompanha este corpo agora?</summary>
    internal static bool Follows(WorldState world, Npc observer, Npc npc) => world.Players.Fast is null || Follows(world, observer, MpsOf(world, npc));

    private static bool Follows(WorldState world, Npc observer, double mps) =>
        mps < world.Players.Fast!.BlurMps || mps < world.Players.Fast.BlurMps * Math.Max(1, AttributeMechanic.ReactionSpeedMultiplier(world, observer));

    /// <summary>Passou correndo: quem está à vista do caminho e nunca viu coisa assim guarda o que viu, um rastro ou a pessoa.</summary>
    internal static void Passed(WorldState world, TickContext ctx, Npc npc, IReadOnlyList<CellCoord> cells, double mps)
    {
        if (mps >= SurelyBelowMps && cells.Count > 1) // #1361: a ida inteira de uma vez, ou um trecho dela
        {
            var boom = Boom(world, ctx, npc, [.. cells.Select(c => (c.X + 0.5, c.Y + 0.5))], mps, npc.BodyTask is { Cmps: { } had } going && had / 100.0 > SoundMps(world, cells[0]) ? going.Boom : null);
            if (npc.BodyTask is { } task && task.Boom != boom) npc.SetBodyTask(task with { Boom = boom });
        }
        if (world.Players.Fast is not { } fast || mps < fast.BlurMps || !world.NeedsRules.Psyche.Enabled || cells.Count == 0) return;
        if (fast.RampS > 0) { Astonish(world, ctx, npc, cells, mps, shown: false); return; } // #1361
        const int every = 8, sight = 20;
        var seen = new SortedDictionary<long, (Npc Who, CellCoord At)>();
        for (int i = 0; i < cells.Count; i += every)
            foreach (var other in PowerWitness.Around(world, cells[i], sight))
                if (other.Id != npc.Id && !seen.ContainsKey(other.Id.Value) && other.Psyche?.Memories.Any(m => m.Kind == LifeEventKind.SawPower) != true && PowerWitness.SeesGround(world, other, cells[i]))
                    seen[other.Id.Value] = (other, cells[i]);
        foreach (var (other, at) in seen.Values)
        {
            bool knows = Follows(world, other, mps);
            PsycheMechanic.Experience(world, other, LifeEventKind.SawPower, knows ? npc.Id.Value : Knowledge.Nobody, ctx.CurrentTick, 0.5, new LifeEventImpact(60, Fear: 0.2, Joy: 0.2));
            world.AddNpcMemory(other.Id, MemoryCategory.Episodic, knows ? $"{other.Name} viu {npc.Name} correr como ninguém corre" : $"{other.Name} viu um rastro passar e sentiu o vento, sem ver quem era",
                55, ctx.CurrentTick, knows ? [npc.Id] : [], at, LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, knows ? npc.Id : null);
            ctx.LogEvent(WorldEventKind.StreakSeen, string.Create(CultureInfo.InvariantCulture, $"{other.Id.Value}|{(knows ? npc.Id.Value : -1)}|{at.X}|{at.Y}|{(int)Math.Round(mps)}"), ImpactSystem.SystemName);
        }
    }
}
