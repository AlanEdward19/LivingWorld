using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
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
    internal const string Brake = "freada", Crash = "batida";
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
        Impacts.Push(world, ctx, npc, ux, uy, Impacts.MassKg(world, npc) * mps, Brake, null, defended: false, brake: world.Players.Fast!.BrakeG);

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

    /// <summary>A fome da corrida: 1 kcal por quilo por quilômetro, mais o ar que o corpo empurra (com o quadrado da velocidade).</summary>
    internal static void Exert(WorldState world, TickContext ctx, Npc npc, double mps, double meters)
    {
        if (world.Players.Fast is not { HungerShare: > 0 } fast || mps <= world.Players.RunMaxMps || meters <= 0) return;
        const double joulesPerKgM = 4.184, airDrag = 0.3 / 0.25, joulesPerDay = 8_400_000; // o músculo aproveita um quarto
        double joules = (Impacts.MassKg(world, npc) * joulesPerKgM + airDrag * mps * mps) * meters;
        long now = world.CurrentDate.TotalMilliseconds;
        double perDay = Math.Abs(npc.HungerNeed.DecayRatePerHour) * 24;
        npc.SetBuiltinNeedAtMs("hunger", Math.Max(0, npc.HungerNeed.ValueAtMs(now) - fast.HungerShare * joules / joulesPerDay * perDay), now);
        if (fast.FaintHunger > 0 && npc.HungerNeed.ValueAtMs(now) <= fast.FaintHunger) Fainting.Starve(ctx, npc, now + 1);
    }

    /// <summary>#1361: a velocidade que a corrida por poder alcança com a fome de agora: abaixo de <see cref="FastBodyRules.WeakHunger"/> o corpo perde força, até a
    /// corrida de qualquer pessoa. O mundo volta a andar junto, porque a escala sai da velocidade.</summary>
    internal static double Fed(WorldState world, Npc npc, double mps) =>
        mps > world.Players.RunMaxMps && Left(world, npc) is { } left ? world.Players.RunMaxMps + (mps - world.Players.RunMaxMps) * left : mps;

    private static double? Left(WorldState world, Npc npc) =>
        world.Players.Fast is { WeakHunger: > 0 } fast && npc.HungerNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds) is var hunger && hunger < fast.WeakHunger
            ? Math.Max(0, hunger) / fast.WeakHunger : null;

    /// <summary>Quanto da corrida por poder a fome deixa a este corpo (0 a 1); nulo se ela está inteira ou se ele não corre por poder.</summary>
    public static double? FedShare(WorldState world, Npc npc) => Left(world, npc) is { } left && PowerMobility.SprintOf(world, npc) is not null ? Math.Round(left, 2) : null;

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
