using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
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
public static class HighSpeed
{
    internal const string Brake = "freada", Crash = "batida", Skid = "derrapagem";
    private const double ScrapeShare = 0.25; // quanto da velocidade o corpo perde no tombo; o resto ele leva até o que houver adiante
    private const double Slanted = 0.5; // de lado assim, o corpo raspa na parede e segue; mais de frente, bate
    private const double TouchM = 0.45;

    // --- o relógio ---

    /// <summary>Quantos por cento do tempo de todos o mundo anda agora: o degrau do poder para a velocidade de quem joga sozinho. 100 = o de sempre, e sempre que há
    /// mais de um jogador (ADR-0089).</summary>
    public static double ScalePercent(WorldState world)
    {
        if (!world.Extraordinary.Enabled || !TimeScaleMechanic.Exists(world) || PlayerService.PlayersPresent(world) != 1) return 100;
        foreach (var npc in world.Npcs)
        {
            if (!npc.IsAlive || npc.ControllerId is null) continue;
            if (world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return 100;
            double mps = -1, below = 100, from = -1, above = 100, to = double.MaxValue; // o degrau em que o corpo está e o seguinte
            foreach (string effect in PowerEffects.Of(world, carrier))
            {
                if (!TimeScaleMechanic.Step.TryParse(effect, out var step)) continue;
                if (mps < 0) mps = MpsOf(world, npc);
                if (step.FromMps <= mps && step.FromMps > from) (below, from) = (step.Percent, step.FromMps);
                if (step.FromMps > mps && step.FromMps < to) (above, to) = (step.Percent, step.FromMps);
            }
            if (mps < 0 || world.Players.Fast is not { SmoothTime: true } || to == double.MaxValue) return below;
            double start = from < 0 ? Math.Min(world.Players.RunMaxMps, to) : from; // antes do primeiro degrau, a reta sai da corrida de qualquer pessoa
            return mps <= start ? below : below + (above - below) * (mps - start) / (to - start);
        }
        return 100;
    }

    /// <summary>A que velocidade (m/s) o corpo vai agora.</summary>
    public static double MpsOf(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (npc.Combat?.Thrown is { Landed: false, How: not ThrownHow.Stagger } moved && now < moved.LandMs)
            return moved.Cmps / 100.0 * (moved.LandMs - now) / Math.Max(1.0, moved.LandMs - moved.StartMs);
        if (npc.Fine is { } pose && (pose.HeadingX != 0 || pose.HeadingY != 0)) return PlayerWalk.PaceNow(world, npc, pose);
        if (npc.CurrentAction != ActionType.Travel || npc.TravelLegTo is not { } to || PowerMobility.SprintOf(world, npc) is null) return 0;
        long span = npc.TravelLegEndMs - npc.ActionStartedAtMs;
        return span <= 0 ? 0 : (PowerMobility.TripCells(world, npc, npc.TravelOrigin, to).Count - 1) * world.Players.CellM * 1000 / span;
    }

    // --- a física ---

    /// <summary>Corre rápido demais para parar de uma vez?</summary>
    internal static bool Fast(WorldState world, double mps) => world.Players.Fast is not null && world.Players.Impact is not null && world.FineTime && mps > world.Players.RunMaxMps;

    /// <summary>Soltou a corrida: o corpo desliza até parar, pelo mesmo trajeto de quem é empurrado (parede, gente, água).</summary>
    internal static void Stop(WorldState world, TickContext ctx, Npc npc, double ux, double uy, double mps) =>
        Impacts.Push(world, ctx, npc, ux, uy, Impacts.MassKg(world, npc) * mps, Brake, null, defended: false, brake: BrakeOf(world, npc, mps));

    /// <summary>#1361: quanto ele freia (em g) indo a esta velocidade, neste chão.</summary>
    private static double BrakeOf(WorldState world, Npc npc, double mps)
    {
        var fast = world.Players.Fast!;
        double brake = fast.StopM > 0 ? Math.Max(fast.BrakeG, mps * mps / (2 * 9.81 * fast.StopM)) : fast.BrakeG;
        return brake * Grip(world, npc);
    }

    /// <summary>#1361: o quanto o pé agarra no chão agora (0 a 1, 1 = firme): o terreno e, fora de casa, a lama, a neve e o gelo do dia. A rua calçada segura na lama.</summary>
    public static double Grip(WorldState world, Npc npc)
    {
        if (world.Players.Fast is not { TurnDeg: > 0 } fast || PlayerGround.InsideBuilding(world, npc) is not null) return 1;
        var cell = PlayerGround.PoseOf(world, npc);
        if (!world.Map.TryGetCell(cell, out var ground)) return 1;
        double grip = fast.TerrainGrip?.TryGetValue(ground.Terrain.Id, out double of) == true ? of : 1;
        if (WeatherNow.RowAt(world, cell) is not { } row) return grip;
        var rules = world.ClimateRules.Weather!;
        // atrito da sola em cada chão sobre o do chão seco (valores escolhidos): neve funda segura menos que rasa, e chão molhado que congelou é gelo
        double day = WeatherNow.Ground(rules, row) switch
        {
            GroundWeather.Snow => row.SnowMm >= 10 ? 0.3 : 0.45,
            GroundWeather.Frozen => row.SoilPm >= rules.WetAbovePm ? 0.15 : 0.7,
            GroundWeather.HeavyMud when !Paved(world, cell) => 0.35,
            GroundWeather.Mud when !Paved(world, cell) => 0.5,
            GroundWeather.Wet => 0.85,
            _ => 1,
        };
        return Math.Min(grip, day);
    }

    private static bool Paved(WorldState world, CellCoord cell) =>
        world.StreetsOn && world.Ground is { } ground && ground.SurfaceAt(cell) is (GroundSurface.Gravel or GroundSurface.Stone);

    /// <summary>#1361: virou de uma vez mais do que o pé segura neste chão? Voltar sobre os passos é freada, não curva.</summary>
    internal static bool Slips(WorldState world, Npc npc, FinePose pose, int hx, int hy)
    {
        if (world.Players.Fast is not { TurnDeg: > 0 } fast || hx == 0 && hy == 0) return false;
        double along = ((double)hx * pose.HeadingX + (double)hy * pose.HeadingY) / 1e6;
        return along >= 0 && along < DeterministicMath.CosTurns(fast.TurnDeg * Grip(world, npc) / 360);
    }

    /// <summary>#1361: perdeu o pé na curva: cai para onde ia, com a velocidade que tinha, e rala no chão.</summary>
    internal static void Slip(WorldState world, TickContext ctx, Npc npc, FinePose pose, double mps) =>
        Impacts.Push(world, ctx, npc, pose.HeadingX, pose.HeadingY, Impacts.MassKg(world, npc) * mps, Skid, null, defended: false, shockMps: mps * ScrapeShare);

    /// <summary>#1361: quem viaja sozinho conhece o chão: corre o que a aderência deixa.</summary>
    internal static double Careful(WorldState world, Npc npc, double mps) =>
        mps > world.Players.RunMaxMps ? world.Players.RunMaxMps + (mps - world.Players.RunMaxMps) * Grip(world, npc) : mps;

    /// <summary>Bateu de frente: o choque é o da velocidade, menos o que quem reage rápido consegue frear antes.</summary>
    internal static void Hit(WorldState world, TickContext ctx, Npc npc, double ux, double uy, double mps)
    {
        double left = mps / Math.Max(1, AttributeMechanic.ReactionSpeedMultiplier(world, npc));
        Impacts.Push(world, ctx, npc, ux, uy, Impacts.MassKg(world, npc) * left, Crash, null, defended: false);
    }

    /// <summary>Alguém estava no caminho: os dois saem na velocidade comum, e o choque é a diferença de cada um.</summary>
    internal static void Ram(WorldState world, TickContext ctx, Npc npc, Npc other, double ux, double uy, double mps)
    {
        double mass = Impacts.MassKg(world, npc), lost = Impacts.Rammed(world, ctx, other, ux, uy, mass, mps, Impacts.Body, npc);
        if (lost > 0 && npc.IsAlive) Impacts.Push(world, ctx, npc, ux, uy, mass * (mps - lost), Crash, null, defended: false, shockMps: lost, beside: other.Id.Value);
    }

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
        double reach = Reach(world, npc), ease = reach * reach * reach * reach; // quem alcança N vezes mais sustenta o próprio teto N vezes mais tempo
        if (fast.Strain <= 0 || CeilingOf(world, npc) is not { } ceiling) return 1 / ease;
        double near = Math.Min(1, mps / ceiling), cubed = near * near * near;
        return (1 + fast.Strain * cubed * cubed) / ease;
    }

    /// <summary>#1361: por quantos segundos de mundo o corpo aguenta correr assim até a fome derrubá-lo (sem desmaio no cenário, até ela acabar); nulo = não cansa disto.</summary>
    public static double? LeftSeconds(WorldState world, Npc npc)
    {
        double mps = MpsOf(world, npc), each = world.Players.Fast is null ? 0 : HungerPerMeter(world, npc, mps) * mps;
        return each <= 0 ? null : Math.Max(0, npc.HungerNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds) - world.Players.Fast!.FaintHunger) / each;
    }

    /// <summary>A fome (pontos) de cada metro: 1 kcal por quilo por quilômetro, mais o ar que o corpo empurra (com o quadrado da velocidade).</summary>
    private static double HungerPerMeter(WorldState world, Npc npc, double mps)
    {
        if (world.Players.Fast is not { HungerShare: > 0 } fast || mps <= world.Players.RunMaxMps) return 0;
        const double joulesPerKgM = 4.184, airDrag = 0.3 / 0.25, joulesPerDay = 8_400_000; // o músculo aproveita um quarto
        double joules = (Impacts.MassKg(world, npc) * joulesPerKgM + airDrag * mps * mps) * Effort(world, npc, mps);
        return fast.HungerShare * joules / joulesPerDay * Math.Abs(npc.HungerNeed.DecayRatePerHour) * 24;
    }

    /// <summary>A fome da corrida.</summary>
    internal static void Exert(WorldState world, TickContext ctx, Npc npc, double mps, double meters)
    {
        if (meters <= 0 || HungerPerMeter(world, npc, mps) is not (> 0 and var each)) return;
        var fast = world.Players.Fast!;
        long now = world.CurrentDate.TotalMilliseconds;
        npc.SetBuiltinNeedAtMs("hunger", Math.Max(0, npc.HungerNeed.ValueAtMs(now) - each * meters), now);
        if (fast.FaintHunger > 0 && npc.HungerNeed.ValueAtMs(now) <= fast.FaintHunger) Fainting.Starve(ctx, npc, now + 1);
    }

    /// <summary>#1361: a velocidade que a corrida por poder alcança com a fome de agora: abaixo de <see cref="FastBodyRules.WeakHunger"/> o corpo perde força, até a
    /// corrida de qualquer pessoa. O mundo volta a andar junto, porque a escala sai da velocidade.</summary>
    internal static double Fed(WorldState world, Npc npc, double mps) =>
        mps > world.Players.RunMaxMps && (Left(world, npc) ?? 1) * Warm(world, npc) is < 1 and var left ? world.Players.RunMaxMps + (mps - world.Players.RunMaxMps) * left : mps;

    /// <summary>#1361: quanto da corrida o frio deixa (0 a 1): fora de casa, pela sensação de agora e pelo quanto o corpo resiste ao frio.</summary>
    private static double Warm(WorldState world, Npc npc)
    {
        if (world.Players.Fast is not { StiffBelowC: { } from, StiffSpanC: > 0 and var span } fast || PlayerGround.InsideBuilding(world, npc) is not null) return 1;
        var cell = PlayerGround.PoseOf(world, npc);
        if (WeatherNow.RowAt(world, cell) is not { } row) return 1;
        double lost = Math.Clamp((from - WeatherNow.ApparentC(WeatherNow.TemperatureAt(world, cell, world.CurrentDate.TotalHours), row)) / span, 0, 1);
        return lost <= 0 ? 1 : 1 - lost * (fast.ColdDamage is { } cold ? PowerCombat.Passes(world, npc, cold) : 1);
    }

    private static double? Left(WorldState world, Npc npc) =>
        world.Players.Fast is { WeakHunger: > 0 } fast && npc.HungerNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds) is var hunger && hunger < fast.WeakHunger
            ? Math.Max(0, hunger) / fast.WeakHunger : null;

    /// <summary>O que segura a corrida por poder: <c>Share</c> (0 a 1) é quanto dela sobra, e <c>Why</c> o que mais pesa (<c>hunger</c>, <c>cold</c>,
    /// <c>weakness</c> ou <c>energy</c>).</summary>
    public readonly record struct Hold(double Share, string Why);

    /// <summary>#1361: o que segura a corrida por poder deste corpo agora; nulo se ela está inteira ou se ele não corre por poder.</summary>
    public static Hold? HoldOf(WorldState world, Npc npc)
    {
        if (world.Players.Fast is null || PowerMobility.WholeSprint(world, npc) is not { } whole || whole <= world.Players.RunMaxMps) return null;
        double run = world.Players.RunMaxMps, fed = Left(world, npc) ?? 1, warm = Warm(world, npc);
        double share = Math.Clamp(((PowerMobility.SprintOf(world, npc)?.Mps ?? run) - run) / (whole - run), 0, 1);
        if (share > 0.995) return null;
        double power = fed * warm > 0 ? share / (fed * warm) : 1; // o que falta e não é do corpo é do poder
        return new Hold(Math.Round(share, 2), power < Math.Min(fed, warm) - 1e-6 ? PowerMobility.Weakened(world, npc) ? "weakness" : "energy" : warm < fed ? "cold" : "hunger");
    }

    /// <summary>#1361: quantas vezes mais rápido que uma pessoa este corpo se mexe na briga: o que ele corre por poder sobre a corrida comum (com fome, menos).</summary>
    internal static double Hands(WorldState world, Npc npc) =>
        world.Players.Fast is { QuickHands: true } && world.Players.RunMaxMps > 0 && PowerMobility.SprintOf(world, npc) is { } sprint ? Math.Max(1, sprint.Mps / world.Players.RunMaxMps) : 1;

    /// <summary>A fome ainda derruba quem correu demais?</summary>
    internal static bool Spent(WorldState world, Npc npc) =>
        world.Players.Fast is { FaintHunger: > 0 } fast && npc.HungerNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds) <= fast.FaintHunger;

    // --- quem vê ---

    /// <summary>Quem olha consegue saber quem é? O olho comum só vê um rastro; o de quem reage mais rápido acompanha.</summary>
    internal static bool Recognizes(WorldState world, Npc observer, Npc npc) => world.Players.Fast is not { } || Follows(world, observer, MpsOf(world, npc));

    /// <summary>O olho comum só vê um rastro dele agora?</summary>
    public static bool Blurred(WorldState world, Npc npc) => world.Players.Fast is { } fast && world.CarrierOf(npc.Id) is not null && MpsOf(world, npc) >= fast.BlurMps;

    private static bool Follows(WorldState world, Npc observer, double mps) =>
        mps < world.Players.Fast!.BlurMps || mps < world.Players.Fast.BlurMps * Math.Max(1, AttributeMechanic.ReactionSpeedMultiplier(world, observer));

    /// <summary>Passou correndo: quem está à vista do caminho e nunca viu coisa assim guarda o que viu, um rastro ou a pessoa.</summary>
    internal static void Passed(WorldState world, TickContext ctx, Npc npc, IReadOnlyList<CellCoord> cells, double mps)
    {
        if (world.Players.Fast is not { } fast || mps < fast.BlurMps || !world.NeedsRules.Psyche.Enabled || cells.Count == 0) return;
        const int every = 8, sight = 20;
        var seen = new SortedDictionary<long, (Npc Who, CellCoord At)>();
        for (int i = 0; i < cells.Count; i += every)
            foreach (var other in PowerWitness.Around(world, cells[i], sight))
                if (other.Id != npc.Id && !seen.ContainsKey(other.Id.Value) && other.Psyche?.Memories.Any(m => m.Kind == LifeEventKind.SawPower) != true && PowerWitness.SeesGround(world, other, cells[i]))
                    seen[other.Id.Value] = (other, cells[i]);
        foreach (var (other, at) in seen.Values)
        {
            bool knows = Follows(world, other, mps);
            PsycheMechanic.Experience(world, other, LifeEventKind.SawPower, knows ? npc.Id.Value : 0, ctx.CurrentTick, 0.5, new LifeEventImpact(60, Fear: 0.2, Joy: 0.2));
            world.AddNpcMemory(other.Id, MemoryCategory.Episodic, knows ? $"{other.Name} viu {npc.Name} correr como ninguém corre" : $"{other.Name} viu um rastro passar e sentiu o vento, sem ver quem era",
                55, ctx.CurrentTick, knows ? [npc.Id] : [], at, LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, knows ? npc.Id : null);
            ctx.LogEvent(WorldEventKind.StreakSeen, string.Create(CultureInfo.InvariantCulture, $"{other.Id.Value}|{(knows ? npc.Id.Value : -1)}|{at.X}|{at.Y}|{(int)Math.Round(mps)}"), ImpactSystem.SystemName);
        }
    }
}
