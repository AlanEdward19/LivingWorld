using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Catalog;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#825: o que a pessoa aprendeu (domínio e formas) é dela, não do poder: perdido o último, espera pelo próximo.</summary>
internal static class PowerPractices
{
    /// <summary>Vai deixar de ser portadora: guarda o que aprendeu, se aprendeu algo.</summary>
    internal static void Keep(WorldState world, NpcId id, ExtraordinaryCarrierState carrier)
    {
        var runtime = PowerEnergy.Settled(world, carrier);
        // #1368: tirar e dar de novo não enche a reserva nem o fôlego
        bool gifted = carrier.Gifts is not null || carrier.PowerIds.Any(PowerCatalogData.Embedded.ComesAlong);
        long? spent = gifted && runtime.EnergyMilli is { } energy
            && (PowerEnergy.DescriptorOf(world, carrier) is null || energy < PowerEnergy.MaxMilli(world, carrier)) ? runtime.EnergyMilli : null;
        Bring(world, id, new PowerPractice(id.Value, runtime.MasteryMilli, runtime.LearnedForms, spent, gifted ? PowerBreath.Spent(world, carrier) : null, runtime.Paths));
    }

    /// <summary>Junta <paramref name="learned"/> ao que a pessoa já guardava.</summary>
    internal static void Bring(WorldState world, NpcId id, PowerPractice? learned)
    {
        if (learned is null || Merge(Find(world, id), learned with { NpcId = id.Value }) is not { } kept) return;
        var origins = world.PowerOrigins ?? new PowerOriginState([], []);
        var others = (origins.Practice ?? []).Where(p => p.NpcId != id.Value);
        world.SetPowerOrigins(origins with { Practice = [.. others.Append(kept).OrderBy(p => p.NpcId)] });
    }

    /// <summary>Voltou a ter poder: retoma o que tinha aprendido, junto do que já traz.</summary>
    internal static ExtraordinaryCarrierState Recall(WorldState world, ExtraordinaryCarrierState carrier)
    {
        if (Find(world, carrier.CarrierId) is not { } kept) return carrier;
        Forget(world, carrier.CarrierId);
        var runtime = carrier.Runtime ?? new PowerRuntime();
        var all = Merge(kept, new PowerPractice(kept.NpcId, runtime.MasteryMilli, runtime.LearnedForms))!;
        runtime = runtime with { MasteryMilli = all.MasteryMilli, LearnedForms = all.Forms, Paths = PowerMastery.Joined(kept.Paths, runtime.Paths) };
        if (runtime.BreathMilli is null && kept.BreathMilli is { } breath) runtime = runtime with { BreathMilli = breath, BreathAtMs = world.CurrentDate.TotalMilliseconds };
        return carrier with { Runtime = runtime.EnergyMilli is null && kept.EnergyMilli is { } left ? runtime with { EnergyMilli = left, EnergyAtMs = world.CurrentDate.TotalMilliseconds } : runtime };
    }

    /// <summary>Já não é daqui o que ela guardava: voltou a ter poder, ou saiu de vez do mundo (quem só morreu ainda pode voltar, e lembra).</summary>
    internal static void Forget(WorldState world, NpcId id)
    {
        if (world.PowerOrigins is not { Practice: { } practice } origins || !practice.Any(p => p.NpcId == id.Value)) return;
        var others = practice.Where(p => p.NpcId != id.Value).ToList();
        world.SetPowerOrigins(others.Count == 0 && origins is { Artifacts.Count: 0, Doses.Count: 0, Placed: false, Sky: null } ? null
            : origins with { Practice = others.Count > 0 ? others : null });
    }

    internal static PowerPractice? Find(WorldState world, NpcId id) => world.PowerOrigins?.Practice?.FirstOrDefault(p => p.NpcId == id.Value);

    /// <summary>O maior domínio e todas as formas; nulo se não há nada a guardar.</summary>
    private static PowerPractice? Merge(PowerPractice? a, PowerPractice b)
    {
        var forms = (a?.Forms ?? []).Union(b.Forms ?? [], StringComparer.Ordinal).OrderBy(f => f, StringComparer.Ordinal).ToList();
        int mastery = Math.Max(a?.MasteryMilli ?? 0, b.MasteryMilli);
        long? energy = b.EnergyMilli ?? a?.EnergyMilli;
        long? breath = b.BreathMilli ?? a?.BreathMilli;
        // #1444: ganhou o poder e nada viveu com ele: não há o que guardar
        var paths = PowerMastery.Joined(a?.Paths, b.Paths)?.Where(p => p != new PowerPath { PowerId = p.PowerId, New = true }).ToList();
        if (paths is { Count: 0 }) paths = null;
        return mastery == 0 && forms.Count == 0 && energy is null && breath is null && paths is null ? null : new PowerPractice(b.NpcId, mastery, forms.Count > 0 ? forms : null, energy, breath, paths);
    }
}
