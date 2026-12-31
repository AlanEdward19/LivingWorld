using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1012: o que só emana enquanto dura um evento do céu (<c>sky:&lt;evento&gt;</c>). Vale ao ar livre, onde o evento se vê: o eclipse, onde a sombra passa; o que é luz
/// fraca, de noite; a tempestade da estrela, a qualquer hora. Conferido de hora em hora, com o que o céu do mundo já tem.</summary>
internal static class PowerSkySources
{
    private const string Token = "sky.source";

    internal static CosmosEventKind? KindOf(string name) => name switch
    {
        "eclipse" => CosmosEventKind.SolarEclipse,
        "storm" => CosmosEventKind.SolarStorm,
        "comet" => CosmosEventKind.Comet,
        "shower" => CosmosEventKind.MeteorShower,
        "supernova" => CosmosEventKind.Supernova,
        _ => null,
    };

    /// <summary>Uma hora do céu: o que começou e o que acabou vira registro, e é a causa do que o emissor fizer.</summary>
    internal static void Hourly(WorldState world, TickContext ctx, PowerOriginRules rules)
    {
        List<PowerSkyNow>? now = null;
        bool any = false;
        foreach (var emitter in rules.Emitters)
        {
            if (!emitter.Source.StartsWith("sky:", StringComparison.Ordinal)) continue;
            any = true;
            string? seen = Seen(world, KindOf(emitter.Source[4..])!.Value);
            var had = Of(world, emitter.Id);
            if (had is not null && had.EventId == seen)
            {
                (now ??= []).Add(had);
                continue;
            }
            if (had is not null) Tell(ctx, emitter, had.EventId, "acabou", had.LogId);
            if (seen is not null) (now ??= []).Add(new PowerSkyNow(emitter.Id, seen, Tell(ctx, emitter, seen, "começou", null)));
        }
        if (!any || now is null && world.PowerOrigins?.Sky is null) return;
        world.SetPowerOrigins((world.PowerOrigins ?? new PowerOriginState([], [])) with { Sky = now });
    }

    private static long Tell(TickContext ctx, PowerEmitter emitter, string seen, string what, long? cause) =>
        ctx.LogEvent(WorldEventKind.ExtraordinaryEffectApplied, $"-1|{Token}|{emitter.Type}|{what}|{seen}", PowerRealtimeSystem.SystemName, cause);

    /// <summary>O evento deste tipo que se vê daqui nesta hora, ou nulo.</summary>
    private static string? Seen(WorldState world, CosmosEventKind kind)
    {
        if (world.Cosmos is not { } cosmos) return null;
        long now = world.CurrentDate.TotalMilliseconds, hour = now - now % WorldMillis.PerHour, end = hour + WorldMillis.PerHour;
        if (kind == CosmosEventKind.SolarEclipse) { if (EclipseShade.Mean(world, hour, end) <= 0) return null; }
        else if (kind != CosmosEventKind.SolarStorm && !PowerSun.IsNight(world, now)) return null;
        foreach (var found in cosmos.Events.Window(hour, end, k => k == kind))
            if (found.EndMs > hour) return found.Id;
        return null;
    }

    private static PowerSkyNow? Of(WorldState world, string emitterId)
    {
        if (world.PowerOrigins?.Sky is not { } sky) return null;
        for (int i = 0; i < sky.Count; i++)
            if (sky[i].EmitterId == emitterId) return sky[i];
        return null;
    }

    /// <summary>O emissor emana agora sobre esta célula: o evento dura e nada a cobre.</summary>
    internal static bool Reaches(WorldState world, string emitterId, CellCoord cell) => Of(world, emitterId) is not null && !BuildingGroundIndex.Covered(world, cell);

    /// <summary>O registro do evento do céu que faz emanar este tipo agora sobre esta célula; nulo se não é o céu.</summary>
    internal static long? CauseOf(WorldState world, string type, CellCoord cell)
    {
        if (world.PowerOrigins?.Sky is not { } sky) return null;
        for (int i = 0; i < sky.Count; i++)
            if (PowerEmissions.EmitterOf(world, sky[i].EmitterId)?.Type == type && Reaches(world, sky[i].EmitterId, cell)) return sky[i].LogId;
        return null;
    }
}
