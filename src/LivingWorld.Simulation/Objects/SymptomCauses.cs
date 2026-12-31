using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#320: as causas de sintoma que o próprio motor começa, em dado (<c>Symptoms.heat</c>, <c>effort</c>, <c>fright</c>), pelo gancho dos episódios (<see cref="BodySymptoms.Start(WorldState, Npc, string, long)"/>):
/// o calor (a sensação térmica onde o corpo está, mais forte no esforço), o esforço (trabalhar ou andar horas sem pausa) e o susto (ver alguém desmaiar perto, acordar com um estrondo). A mesma regra
/// para jogador e NPC. Nada por tick: o calor e o esforço na passada horária de quem tem o corpo do catálogo; o susto no evento que o causa. Todo sorteio pelo RNG semeado (<c>OneShot</c>).</summary>
public static class SymptomCauses
{
    /// <summary>O episódio da causa ainda corre (não recomeça a cada hora: o corpo já está sentindo).</summary>
    private static bool Running(Npc npc, string cause, long ms)
    {
        if (npc.Symptoms is not { Episodes.Count: > 0 } state) return false;
        foreach (var e in state.Episodes)
            if (e.Cause == cause && e.EndMs > ms) return true;
        return false;
    }

    /// <summary>A pessoa está no esforço agora (a ação do motor é uma das do <c>effort</c>: trabalhar, andar)?</summary>
    private static bool Exerting(SymptomRules rules, Npc npc) =>
        rules.Effort is { } effort && npc.CurrentAction is { } action && action != ActionType.Idle && effort.AfterHours.ContainsKey(action.ToString());

    /// <summary>De hora em hora: o calor e o esforço.</summary>
    internal static void Hourly(WorldState world, TickContext ctx, Npc npc, SymptomRules rules, long ms)
    {
        if (!npc.IsAlive || Fainting.Holds(npc)) return;
        if (rules.Effort is { } effort) Effort(world, npc, effort, ms);
        if (rules.Heat is { } heat) Heat(world, ctx, npc, rules, heat, ms);
    }

    /// <summary>A sensação térmica onde o corpo está: a do tempo na célula; dentro de um prédio sem ventilação, a sombra tira <c>indoorDropC</c>. Nula sem tempo no mundo.</summary>
    public static double? FeltC(WorldState world, Npc npc, HeatRules heat)
    {
        if (world.Weather is null) return null;
        long? inside = PlayerGround.InsideBuilding(world, npc);
        var at = (inside is { } id ? WeatherNow.DoorstepOf(world, id) : null) ?? npc.CurrentLocation; // #341: dentro, o tempo é o da casa, igual em todo cômodo
        if (WeatherNow.RowAt(world, at) is not { } row) return null;
        double feel = WeatherNow.ApparentC(WeatherNow.TemperatureAt(world, at, world.CurrentDate.TotalHours), row);
        return inside is not null || LivingWorld.Simulation.Crime.CellNursling.UnderRoof(world, npc) ? feel - heat.IndoorDropC : feel;
    }

    private static void Heat(WorldState world, TickContext ctx, Npc npc, SymptomRules rules, HeatRules heat, long ms)
    {
        if (Running(npc, heat.Cause, ms) || FeltC(world, npc, heat) is not { } feel) return;
        double line = Exerting(rules, npc) ? heat.ExertAboveC : heat.RestAboveC;
        if (feel <= line) return;
        double chance = heat.PerHour * Math.Min(1, (feel - line) / heat.SpanC);
        if (heat.ThirstBelow > 0 && (HomeLife.Value(world, npc, "thirst", ms) ?? 100) < heat.ThirstBelow) chance = Math.Min(1, chance * 2); // sem água no corpo para suar
        if (ctx.OneShot($"heat-{npc.Id.Value}-{ms / WorldMillis.PerHour}").NextDouble() >= chance) return;
        BodySymptoms.Start(world, npc, heat.Cause, ms);
    }

    /// <summary>A ação do esforço feita sem parar por mais horas que o dado: o trecho conta da última pausa do turno (o almoço, o banheiro do cargo) ou do começo da ação.</summary>
    private static void Effort(WorldState world, Npc npc, EffortRules effort, long ms)
    {
        if (npc.CurrentAction is not { } action || action == ActionType.Idle || !effort.AfterHours.TryGetValue(action.ToString(), out var hours) || Running(npc, effort.Cause, ms)) return;
        long since = action == ActionType.Work ? CareerWork.RestedAtMs(world, npc, ms) : npc.ActionStartedAtMs;
        if (ms - since < hours * WorldMillis.PerHour) return;
        BodySymptoms.Start(world, npc, effort.Cause, ms);
    }

    /// <summary>O susto de quem viu <paramref name="fallen"/> desmaiar no mesmo espaço (o mesmo prédio e andar), acordado: sorteio pela chance do dado e pela estabilidade emocional.</summary>
    internal static void Witness(WorldState world, TickContext ctx, Npc fallen, long building, long ms)
    {
        if (BodySymptoms.RulesOf(world)?.Fright is not { } fright) return;
        foreach (var other in world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value).ToList())
        {
            if (other.Id == fallen.Id || other.ExtraNeeds is null || other.CurrentAction == ActionType.Sleep || Fainting.Down(other) || PlayerGround.InsideBuilding(world, other) != building || !PlayerGround.SameLevel(other, fallen)) continue;
            Startle(world, ctx, other, fright, ms, $"fright-saw-{other.Id.Value}-{fallen.Id.Value}-{ms}");
        }
    }

    /// <summary>O susto de quem acordou com um barulho que chegou forte (<c>noiseDb</c>): o estrondo, não o despertador baixinho.</summary>
    internal static void Noise(WorldState world, TickContext ctx, Npc npc, double receivedDb, long ms)
    {
        if (npc.ExtraNeeds is null || BodySymptoms.RulesOf(world)?.Fright is not { } fright || receivedDb < fright.NoiseDb) return;
        Startle(world, ctx, npc, fright, ms, $"fright-noise-{npc.Id.Value}-{ms}");
    }

    private static void Startle(WorldState world, TickContext ctx, Npc npc, FrightRules fright, long ms, string key)
    {
        double chance = Math.Clamp(fright.Chance + fright.StabilityWeight * (50 - npc.Personality.EmotionalStability) / 50.0, 0, 1);
        if (ctx.OneShot(key).NextDouble() >= chance) return;
        BodySymptoms.Start(world, npc, fright.Cause, ms);
    }
}
