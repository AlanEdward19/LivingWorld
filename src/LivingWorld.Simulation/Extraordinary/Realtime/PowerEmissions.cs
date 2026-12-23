using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: o que emana de uma substância, lugar, animal ou objeto. Enfraquece o portador vulnerável ao tipo e acumula dose em
/// qualquer pessoa que fique perto; a genética de cada um muda o quanto a dose pesa. Conferido de hora em hora e, a fraqueza, também no
/// uso e na troca de forma.</summary>
internal static class PowerEmissions
{
    /// <summary>Onde cada emissor está agora, na ordem do dado.</summary>
    private static List<(PowerEmitter Emitter, List<CellCoord> At)> Sources(WorldState world, PowerOriginRules rules, Func<PowerEmitter, bool> wanted)
    {
        var sources = new List<(PowerEmitter, List<CellCoord>)>();
        foreach (var emitter in rules.Emitters)
            if (wanted(emitter) && PowerFormTokens.Emission(emitter.Source) is { IsSuccess: true, Value: var emission })
                sources.Add((emitter, emission.Kind switch
                {
                    PowerEmissionKind.Place => [new CellCoord(emission.X, emission.Y)],
                    PowerEmissionKind.Resource => Deposits(world.Map, emission.X),
                    PowerEmissionKind.Animal => world.Fauna.Where(f => f.IsAlive && f.Species == emission.Key).Select(f => f.Position).ToList(),
                    _ => PowerArtifacts.Places(world, emission.Key),
                }));
        return sources;
    }

    private static readonly ConditionalWeakTable<WorldMap, ConcurrentDictionary<int, List<CellCoord>>> DepositsByMap = [];

    /// <summary>As células do mapa com o recurso: o mapa não muda, então a varredura acontece uma vez por recurso.</summary>
    private static List<CellCoord> Deposits(WorldMap map, int resource) => DepositsByMap.GetOrCreateValue(map)
        .GetOrAdd(resource, id => map.Cells.Where(c => c.Resources.Any(r => r.Id == id)).Select(c => c.Coord).ToList());

    private static bool Reaches(WorldState world, (PowerEmitter Emitter, List<CellCoord> At) source, CellCoord cell)
    {
        double cells = source.Emitter.RadiusM / world.Players.CellM, most = cells * cells;
        foreach (var at in source.At)
        {
            double dx = at.X - cell.X, dy = at.Y - cell.Y;
            if (dx * dx + dy * dy <= most) return true;
        }
        return false;
    }

    // --- fraqueza ---

    /// <summary>O tipo a que o portador é vulnerável e que o alcança agora, ou nulo. Só lê: a recusa confere por aqui, sem gravar.</summary>
    internal static string? WeaknessOf(WorldState world, Npc npc, ExtraordinaryCarrierState carrier) => Weakening(world, npc, carrier, null);

    private static string? Weakening(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, List<(PowerEmitter Emitter, List<CellCoord> At)>? hour)
    {
        if (world.Extraordinary.Origins is not { Emitters.Count: > 0 } rules) return null;
        string[] types = PowerEffects.Weaknesses(world, carrier);
        if (types.Length == 0) return null;
        var cell = PlayerGround.PoseOf(world, npc);
        foreach (var source in hour ?? Sources(world, rules, e => types.Contains(e.Type)))
            if (types.Contains(source.Emitter.Type) && Reaches(world, source, cell)) return source.Emitter.Type;
        return null;
    }

    /// <summary>A conferência da hora: as fontes são achadas uma vez só para todos os portadores, e só se algum tem fraqueza.</summary>
    internal static void RefreshAll(WorldState world, TickContext ctx, PowerOriginRules rules)
    {
        if (rules.Emitters.Count == 0) return;
        List<(PowerEmitter, List<CellCoord>)>? sources = null;
        foreach (var (state, npc) in world.LivingCarriers())
            if (state.Runtime?.WeakenedBy is not null || PowerEffects.Weaknesses(world, state).Length > 0)
                Refresh(world, ctx, npc, sources ??= Sources(world, rules, static _ => true));
    }

    /// <summary>Grava se o portador está enfraquecido agora; a forma e o voo que não se sustentam caem.</summary>
    internal static void Refresh(WorldState world, TickContext ctx, Npc npc, List<(PowerEmitter Emitter, List<CellCoord> At)>? hour = null)
    {
        if (world.Extraordinary.Origins is null || world.CarrierOf(npc.Id) is not { } carrier) return;
        string? type = Weakening(world, npc, carrier, hour);
        if (type == carrier.Runtime?.WeakenedBy) return;
        PowerEnergy.Commit(world, npc, carrier with { Runtime = PowerEnergy.Settled(world, carrier) with { WeakenedBy = type } });
        PowerForms.CheckLoss(world, ctx, npc);
        if (type is not null) PowerMobility.ForceDown(world, ctx, npc);
        PowerForms.Reschedule(world, ctx, npc);
    }

    // --- dose ---

    /// <summary>Uma hora de exposição para quem está perto; passado o limiar, os poderes chegam a quem a genética permite.</summary>
    internal static void Expose(WorldState world, TickContext ctx, PowerOriginRules rules)
    {
        if (rules.Exposures.Count == 0) return;
        var sources = Sources(world, rules, e => e.DosePerHour > 0 && rules.Exposures.Any(x => x.Type == e.Type));
        var state = world.PowerOrigins ?? new PowerOriginState([], []);
        var doses = state.Doses.ToDictionary(d => (d.NpcId, d.Type));
        bool changed = false;
        foreach (var npc in world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value).ToList())
        {
            var cell = PlayerGround.PoseOf(world, npc);
            foreach (var exposure in rules.Exposures)
            {
                double taken = 0;
                foreach (var source in sources)
                    if (source.Emitter.Type == exposure.Type && Reaches(world, source, cell)) taken += source.Emitter.DosePerHour;
                if (taken <= 0) continue;
                var key = (npc.Id.Value, exposure.Type);
                double held = Left(world, doses.GetValueOrDefault(key), exposure, ctx.CurrentTick);
                double weighed = taken * npc.RateGene.Value;
                doses[key] = new PowerDose(npc.Id.Value, exposure.Type, (long)Math.Round((held + weighed) * 1000), ctx.CurrentTick);
                changed = true;
                Hurt(npc, exposure, held, weighed, ctx.CurrentTick);
                if (held + weighed < exposure.Threshold) continue;
                foreach (string power in exposure.Powers)
                    if (ExtraordinaryStateSystem.PassesGenotypeGate(world, npc, power))
                        ExtraordinaryStateSystem.Acquire(world, ctx, npc, power, $"exposure:{exposure.Type}", causeEventId: null);
            }
        }
        // a dose que já passou, ou de quem morreu, sai do livro
        var kept = doses.Values.Where(d => world.FindNpc(new NpcId(d.NpcId)) is { IsAlive: true }
            && rules.Exposures.FirstOrDefault(x => x.Type == d.Type) is { } rule && Left(world, d, rule, ctx.CurrentTick) > 0)
            .OrderBy(d => d.NpcId).ThenBy(d => d.Type, StringComparer.Ordinal).ToList();
        if (changed || kept.Count != state.Doses.Count) world.SetPowerOrigins(state with { Doses = kept });
    }

    private static double Left(WorldState world, PowerDose? dose, PowerExposure rule, long tick) => dose is null ? 0
        : Math.Max(0, dose.Milli / 1000.0 - rule.DecayPerDay * (tick - dose.Tick) / world.Calendar.HoursPerDay);

    /// <summary>O dano da dose, inteiro quando a soma cruza cada ponto; a exposição sozinha deixa a pessoa por um fio, sem matar.</summary>
    private static void Hurt(Npc npc, PowerExposure exposure, double held, double taken, long tick)
    {
        int points = (int)(Math.Floor((held + taken) * exposure.HealthPerDose) - Math.Floor(held * exposure.HealthPerDose));
        points = Math.Min(points, NpcStatAccessors.Health.Read(npc, tick) - 1);
        if (points > 0) NpcStatAccessors.Health.SubtractRaw(npc, points, tick);
    }
}
