using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#1361: levar uma pessoa crescida nos braços. A força diz quem ele aguenta, o peso tira velocidade e gasta mais fôlego e mais fome, e quem o leva correndo arranca e freia no que um
/// corpo sem poder suporta. Depressa demais, o vento fere quem vai de carona; numa batida ou num tombo, os dois se machucam (<see cref="Impacts"/>). Quem está desperto só vai se quiser.</summary>
public static class LiftedPeople
{
    public const string LiftVerb = "lift", PutVerb = "putdown";

    /// <summary>Quantos quilos cada quilo de músculo ergue e leva: um adulto comum leva outro do tamanho dele.</summary>
    private const double KgPerMuscleKg = 2.6;

    /// <summary>A partir de que idade é gente crescida demais para o colo de sempre.</summary>
    private const int FromAge = 6;

    /// <summary>O quanto um corpo nos braços aguenta (em g) sem apagar, e a velocidade (m/s) a partir da qual o vento fere quem não tem o poder.</summary>
    internal const double GentleG = 4, WindMps = 120;

    /// <summary>De quem ele aceita colo: afeto e confiança (0 a 100).</summary>
    private const double Fond = 25, Trusts = 25;

    /// <summary>Quem esta pessoa leva nos braços agora, ou nulo.</summary>
    public static Npc? Held(WorldState world, Npc npc) =>
        npc.Arms is { Lifted: true } arms && world.FindNpc(new NpcId(arms.Children[0])) is { IsAlive: true } held && held.CarriedBy == npc.Id.Value ? held : null;

    /// <summary>Quem leva esta pessoa crescida nos braços agora, ou nulo.</summary>
    public static Npc? BearerOf(WorldState world, Npc npc) => npc.CarriedBy is { } id && world.FindNpc(new NpcId(id)) is { IsAlive: true } by && Held(world, by)?.Id == npc.Id ? by : null;

    /// <summary>O peso (kg) que ele consegue levar.</summary>
    internal static double MostKg(WorldState world, Npc npc) => npc.MuscleMass * KgPerMuscleKg * AttributeMechanic.StrengthMultiplier(world, npc);

    /// <summary>Quanto da velocidade sobra com o peso (1 = tudo).</summary>
    internal static double Share(WorldState world, Npc npc) => Held(world, npc) is { } held ? 1 - 0.5 * Math.Min(1, held.Weight / Math.Max(1, MostKg(world, npc))) : 1;

    /// <summary>Quantas vezes mais a corrida custa com o peso.</summary>
    internal static double Toil(WorldState world, Npc npc) => Held(world, npc) is { } held ? 1 + held.Weight / Math.Max(20, npc.Weight) : 1;

    /// <summary>Não está em condição de dizer sim nem não.</summary>
    private static bool Helpless(WorldState world, Npc other) => Impacts.Down(world, other) || Fainting.Holds(other) || other.Health < 15;

    /// <summary>Faz sentido oferecer? Quem está ao alcance da mão, crescido, com o mundo no passo fino.</summary>
    internal static bool Offered(WorldState world, Npc npc, Npc other) =>
        world.FineTime && world.Players.Fast is { RampS: > 0 } && npc.Arms is null && npc.CarriedBy is null && other is { IsAlive: true, CarriedBy: null, Arms: null }
        && other.AgeYears(world.CurrentDate) >= FromAge && MostKg(world, npc) >= other.Weight && !HighSpeed.Drives(world, npc) && !HighSpeed.Drives(world, other);

    /// <summary>Por que não dá, ou nulo.</summary>
    internal static string? Refusal(WorldState world, Npc npc, Npc other)
    {
        if (!Offered(world, npc, other)) return $"não consegue levar {other.Name} agora";
        if (Impacts.Down(world, npc) || Extraordinary.Realtime.PowerMobility.Aloft(world, npc) || Extraordinary.Realtime.PowerMobility.Aloft(world, other)) return "só com os dois no chão";
        if (world.IsHeld(other.Id)) return $"{other.Name} está sob custódia";
        if (Helpless(world, other)) return null;
        if (other.ControllerId is not null) return $"{other.Name} decide por si";
        if (other.Combat is { RetaliateAtMs: > 0, RetaliateTarget: var foe } && foe == npc.Id.Value) return $"{other.Name} está lutando com você";
        if (other.Household is not null && other.Household == npc.Household) return null;
        return world.Relationships.TryGetValue(new RelationshipKey(other.Id, npc.Id), out var tie) && tie.Affection >= Fond && tie.Trust >= Trusts
            ? null : $"{other.Name} não quer ir no seu colo";
    }

    /// <summary>Toma a pessoa nos braços.</summary>
    internal static Result<Unit> Take(WorldState world, TickContext ctx, Npc npc, Npc other)
    {
        if (Refusal(world, npc, other) is { } no) return Result<Unit>.Fail($"{PlayerCommands.Conflict} interact: {no}");
        if (ObjectUsage.Active(other)) ObjectUsage.Stop(world, ctx, other);
        Crime.Kidnapping.Put(other, npc.CurrentLocation, ctx.CurrentTick);
        if (other.CurrentAction != ActionType.Sleep) other.SetCurrentAction(ActionType.Idle, ctx.CurrentTick);
        other.SetCarriedBy(npc.Id.Value);
        npc.SetArms(new ArmsLoad([other.Id.Value], (int)Math.Round(other.Weight * 1000)) { Lifted = true });
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>Põe no chão, onde ele está.</summary>
    internal static void PutDown(WorldState world, Npc npc)
    {
        if (npc.Arms is not { Lifted: true } arms) return;
        var held = Held(world, npc);
        npc.SetArms(null);
        if (held is null)
        {
            if (world.FindNpc(new NpcId(arms.Children[0])) is { } gone && gone.CarriedBy == npc.Id.Value) gone.SetCarriedBy(null);
            return;
        }
        held.SetCarriedBy(null);
        Crime.Kidnapping.Put(held, npc.CurrentLocation, world.CurrentDate.TotalHours);
        if (npc.Interior is { } inside) held.EnterBuilding(inside.Building, inside.Floor, inside.LocalCell);
        PlayerCommands.WakeNow(world, held);
    }

    /// <summary>Quem o leva mudou de célula: ele vai junto.</summary>
    internal static void Moved(WorldState world, Npc npc, long tick)
    {
        if (Held(world, npc) is not { } held) PutDown(world, npc);
        else if (held.CurrentLocation != npc.CurrentLocation) held.MoveTo(npc.CurrentLocation, tick);
    }

    /// <summary>Correu este trecho com alguém nos braços: o vento de quem não tem o poder para se proteger, e a primeira corrida, que ninguém esquece. Uma vez por segundo de mundo.</summary>
    internal static void Rode(WorldState world, TickContext ctx, Npc npc, double mps, long elapsedMs)
    {
        if (npc.Arms is not { Lifted: true } || Held(world, npc) is not { } held) return;
        long tick = ctx.CurrentTick, now = world.CurrentDate.TotalMilliseconds;
        if (world.NeedsRules.Psyche.Enabled && mps >= world.Players.Fast!.BlurMps && held.CurrentAction != ActionType.Sleep && !Helpless(world, held)
            && held.Psyche?.Memories.Any(m => m.Kind == LifeEventKind.SawPower && m.Other == npc.Id.Value) != true)
        {
            bool afraid = held.Personality.RiskAversion > held.Personality.Openness;
            PsycheMechanic.Experience(world, held, LifeEventKind.SawPower, npc.Id.Value, tick, 0.9, afraid ? new LifeEventImpact(60, Fear: 0.6) : new LifeEventImpact(60, Fear: 0.1, Joy: 0.5));
            world.AddNpcMemory(held.Id, MemoryCategory.Episodic, $"{npc.Name} levou {held.Name} nos braços, mais depressa do que qualquer coisa", 70, tick, [npc.Id], npc.CurrentLocation,
                LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, npc.Id);
        }
        if (mps <= WindMps || now / WorldMillis.PerSecond == (now - elapsedMs) / WorldMillis.PerSecond) return;
        double over = mps / WindMps;
        Impacts.WindBurn(world, ctx, held, npc, (int)Math.Ceiling(6 * (over * over - 1)));
    }
}
