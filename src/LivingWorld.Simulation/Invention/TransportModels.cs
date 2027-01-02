using System.Globalization;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Invention;

/// <summary>As duas propostas e as quantidades que a pessoa consegue estimar ao abrir a bancada.</summary>
public sealed record TransportTrialWork(long Household, long Grams, int TripMinutes, int Material, long MaterialGrams,
    string Leading, long LeadingCapacity, int LeadingBuildMinutes,
    string Alternate, long AlternateCapacity, int AlternateBuildMinutes);

/// <summary>Maquete feita e previsão usada. A vida útil também limita a frequência de novas experimentações da mesma pessoa.</summary>
public sealed record BuiltTransportModel(long Inventor, long Household, long Tick, long ExpiresTick, long EventId,
    int Material, long MaterialGrams, long WorkMinutes, int LeadingTrips, int AlternateTrips, bool ChoseAlternate);

internal static class TransportModels
{
    private const int AssemblyMinutes = 120;
    private const int MaxRetained = 64;

    internal static bool Available(WorldState world, Npc npc, InventionMind mind, double skill, long now)
    {
        var rules = world.InventionRules!;
        return rules.TransportModels && rules.LandVehicles && PrototypeBench.On(world) && RawMaterials.On(world)
            && !mind.NeedsClosed && mind.NeedMl > 0 && mind.FrustrationMinutes >= AssemblyMinutes
            && skill >= 5 && npc.Household is not null && npc.ControllerId is null
            && world.Invention!.TransportModels?.Exists(m => m.Inventor == npc.Id.Value && m.ExpiresTick > now) != true;
    }

    internal static bool TryOpen(WorldState world, TickContext ctx, Npc npc, InventionMind mind,
        IReadOnlyList<DesignPart> leading, IReadOnlyList<DesignPart>? alternate, IReadOnlyList<MaterialSpec> belief, bool compareOnFoot)
    {
        var rules = world.InventionRules!;
        if (npc.Household is not { } home || rules.Material(leading[0].Material) is not { CoatingOnly: false } material ||
            rules.Cargo?.MaterialOf(material.Id) is null) return false;
        if (alternate is null && !compareOnFoot) return false;
        int pull = (int)Math.Round(rules.HumanPullN * Math.Clamp(
            BodyMechanic.WorkCapacityMultiplier(world, npc) * AttributeMechanic.StrengthMultiplier(world, npc), 0.25, 2));
        var personal = pull == rules.HumanPullN ? rules : rules with { HumanPullN = pull };
        var first = PhysicsEvaluator.Haul(leading, personal, belief);
        long capacity = rules.FootCarryKg * 1000L;
        int alternateMinutes = 0;
        if (alternate is not null)
        {
            var second = PhysicsEvaluator.Haul(alternate, personal, belief);
            if (!second.Works) return false;
            (capacity, alternateMinutes) = (second.CapacityG, second.BuildMinutes);
        }
        if (!first.Works || (first.CapacityG == capacity && first.BuildMinutes == alternateMinutes)) return false;

        // Tabuleiro e peças móveis são representados por uma peça do material que a pessoa já usou no desenho.
        short side = (short)Math.Min(150, material.MaxPieceMm);
        short depth = (short)Math.Min(15, material.MaxThicknessMm);
        var board = new DesignPart(PartShape.Box, side, side, depth, 0, (short)material.Id, 0, JointKind.Fixed, -1, 0, 0, 0);
        IReadOnlyList<DesignPart> parts = [board];
        if (!PhysicsEvaluator.IsBuildable(parts, rules.Materials)) return false;
        long grams = PhysicsEvaluator.Recipe(parts, rules).Single().Grams;
        if (grams <= 0 || !RawMaterials.Enough(world, npc, parts)) return false;

        long buildMinutes = AssemblyMinutes + PhysicsEvaluator.GatherMinutes(parts, rules).Sum(g => g.Minutes);
        long hours = Math.Max(1, buildMinutes / 60);
        if (!InventionSystem.PrototypeMaterial(world, npc, parts, ref hours, out var got)) return false;
        // O corte informa quanto falta levar. A primeira carga é aproximada pelo que cabe nos braços.
        long load = mind.NeedMl * (long)rules.WaterDensityKgM3 / 1000 + rules.FootCarryKg * 1000L;
        int minutes = Math.Clamp(mind.FrustrationMinutes, 30, 240);
        var trial = new TransportTrialWork(home.Value, load, minutes, material.Id, grams,
            Design.Encode(leading), first.CapacityG, first.BuildMinutes,
            alternate is null ? "" : Design.Encode(alternate), capacity, alternateMinutes);

        world.Invention!.PutCarryMind(mind);
        world.InventionTally.ModelsStarted++;
        PrototypeBench.Open(world, ctx, npc, string.Create(CultureInfo.InvariantCulture, $"M|{npc.Id.Value}"),
            parts, buildMinutes, floats: false, got.Picked, trial);
        return true;
    }

    internal static void Complete(WorldState world, TickContext ctx, Npc npc, PrototypeWork work, TransportTrialWork trial, long eventId)
    {
        if (npc.Household?.Value != trial.Household || !world.InventionRules!.TransportModels) return;
        var first = TripModel.Run(trial.Grams, trial.LeadingCapacity, trial.TripMinutes, trial.LeadingBuildMinutes);
        var second = TripModel.Run(trial.Grams, trial.AlternateCapacity, trial.TripMinutes, trial.AlternateBuildMinutes);
        bool alternate = TripModel.Prefers(second, first);
        if (!first.Finished && !second.Finished) alternate = false; // fora da escala da maquete, conserva o juízo anterior

        world.InventionTally.ModelsBuilt++;
        if (alternate) world.InventionTally.ModelsChangedChoice++;
        long now = ctx.CurrentTick;
        var ledger = world.Invention!;
        var models = ledger.TransportModels ??= [];
        if (models.Count >= MaxRetained) models.RemoveAt(0);
        models.Add(new(npc.Id.Value, trial.Household, now, now + 2L * world.Calendar.HoursPerMonth, eventId,
            trial.Material, trial.MaterialGrams, work.MinutesWorked, first.Trips, second.Trips, alternate));
        ledger.TouchPrototypes();
        int index = ledger.CarryMindIndex(npc.Id.Value);
        if (index < 0) return;
        var mind = ledger.CarryMinds[index];
        string chosen = alternate ? trial.Alternate : trial.Leading;
        if (chosen.Length == 0)
        {
            // A experiência disse que a casa pode seguir como está. Reconsidera depois da vida útil da maquete.
            world.InventionTally.ModelsKeptWalking++;
            ledger.PutCarryMind(mind with { BusyUntilTick = models[^1].ExpiresTick });
            return;
        }
        if (Design.Decode(chosen) is { } parts)
            CarryInvention.Schedule(world, ctx, npc, mind, parts, DesignOrigin.Invented, 0, now, eventId);
    }

    internal static void Expire(WorldState world, long now)
    {
        var ledger = world.Invention!;
        var models = ledger.TransportModels!;
        int removed = models.RemoveAll(m => m.ExpiresTick <= now || world.FindNpc(new NpcId(m.Inventor)) is not { IsAlive: true });
        if (removed == 0) return;
        if (models.Count == 0) ledger.TransportModels = null;
        ledger.TouchPrototypes();
    }
}
