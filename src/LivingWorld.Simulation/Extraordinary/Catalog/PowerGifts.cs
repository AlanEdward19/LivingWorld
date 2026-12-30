using System.Text.Json.Nodes;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Inheritance;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Catalog;

/// <summary>#1368: dar e tirar poder de alguém, em qualquer mundo. O motor decide: confere antes de escrever, traz ao mundo só o que o poder precisa, junta uma
/// reserva se o corpo não tem com que pagar, e o ganho vira fato, lembrança e emoção na vida da pessoa e de quem viu.</summary>
public static class PowerGifts
{
    private const string TakenAway = "tirado";

    /// <summary>Por que este poder não pode ser dado neste mundo com esta origem, ou nulo. Só lê.</summary>
    public static string? Problem(WorldState world, string powerId, string origin, JsonObject? parcel)
    {
        if (PowerCatalogData.Embedded.Origin(origin) is null) return $"origin: '{origin}' não existe (use {string.Join(", ", PowerCatalogData.Embedded.Origins.Select(o => o.Id))})";
        if (Known(world, powerId)) return null;
        if (parcel is null) return $"powerId: o poder '{powerId}' não existe neste mundo nem no catálogo";
        var read = PowerParcel.Read(parcel);
        return !read.IsSuccess ? read.Error : read.Value!.Descriptors.Any(d => d.Id == powerId) ? null : $"powerId: o recorte não traz '{powerId}'";
    }

    private static bool Known(WorldState world, string powerId) => world.Extraordinary.Enabled && PowerEffects.Find(world, powerId) is not null;

    /// <summary><paramref name="parcel"/>: o recorte do catálogo (<see cref="PowerParcel"/>); nulo quando o mundo já tem o poder.</summary>
    public static Result<ExtraordinaryCarrierState> Give(WorldState world, TickContext ctx, NpcId npcId, string powerId, string origin, JsonObject? parcel)
    {
        if (world.FindNpc(npcId) is not { IsAlive: true } npc) return Fail("npcId: pessoa ausente ou morta");
        if (Problem(world, powerId, origin, parcel) is { } problem) return Fail(problem);
        if (world.CarrierOf(npcId)?.PowerIds.Contains(powerId, StringComparer.Ordinal) == true) return Fail("powerId: a pessoa já tem este poder");
        if (parcel is not null && !Known(world, powerId))
        {
            var brought = PowerParcel.Bring(world, parcel);
            if (!brought.IsSuccess) return Fail(brought.Error!);
        }

        var data = PowerCatalogData.Embedded;
        var kind = data.Origin(origin)!;
        var power = PowerEffects.Find(world, powerId)!;
        if (kind.Born && PowerInheritanceRules.Resolve(world.Extraordinary.InheritanceRules).For(powerId).Penetrance > 0) PowerGenome.Explain(world, npc, [powerId]);
        var saw = kind.Seen ? PowerWitness.Watching(world, npc) : [];
        string seenBy = saw.Count == 0 ? "" : "|" + string.Join(',', saw.Select(n => n.Id.Value));
        ExtraordinaryStateSystem.Acquire(world, ctx, npc, powerId, $"{origin}{seenBy}", causeEventId: null);
        if (data.ReserveFor(power) is { } reserve && PowerEnergy.MaxMilli(world, world.CarrierOf(npcId)!) < 1000 * PowerCatalogData.EnergyNeeded(power))
        {
            var brought = PowerParcel.Bring(world, PowerParcel.Of(reserve.Power));
            if (!brought.IsSuccess) throw new InvalidOperationException($"powers.json: {brought.Error}");
            ExtraordinaryStateSystem.Acquire(world, ctx, npc, reserve.Id, origin, causeEventId: null);
        }

        PsycheMechanic.Experience(world, npc, LifeEventKind.GainedPower, npcId.Value, ctx.CurrentTick, 1, new LifeEventImpact(kind.Salience, Joy: kind.Joy, Fear: kind.Fear));
        Seen(world, ctx, npc, power, saw, data.Seen);
        return Result<ExtraordinaryCarrierState>.Ok(world.CarrierOf(npcId)!);
    }

    /// <summary>Tira o poder, e a reserva que veio com ele se nada mais precisa dela.</summary>
    public static Result<ExtraordinaryCarrierState?> Take(WorldState world, TickContext ctx, NpcId npcId, string powerId)
    {
        if (world.FindNpc(npcId) is not { IsAlive: true } npc) return Result<ExtraordinaryCarrierState?>.Fail("npcId: pessoa ausente ou morta");
        if (world.CarrierOf(npcId) is not { } had || !had.PowerIds.Contains(powerId, StringComparer.Ordinal))
            return Result<ExtraordinaryCarrierState?>.Fail("powerId: a pessoa não tem este poder");
        var data = PowerCatalogData.Embedded;
        var left = ExtraordinaryStateSystem.Lose(world, ctx, npc, powerId, TakenAway);
        foreach (var reserve in data.Reserves)
            if (left is not null && reserve.Id != powerId && left.PowerIds.Contains(reserve.Id, StringComparer.Ordinal) && !Needed(world, left, reserve))
                left = ExtraordinaryStateSystem.Lose(world, ctx, npc, reserve.Id, TakenAway);
        PsycheMechanic.Experience(world, npc, LifeEventKind.LostPower, npcId.Value, ctx.CurrentTick, 1,
            new LifeEventImpact(data.Lost.Salience, Joy: data.Lost.Joy, Fear: data.Lost.Fear, Grief: data.Lost.Grief));
        return Result<ExtraordinaryCarrierState?>.Ok(left);
    }

    /// <summary>Algum poder que resta pede mais energia do que os outros guardam sem esta reserva?</summary>
    private static bool Needed(WorldState world, ExtraordinaryCarrierState left, PowerReserve reserve)
    {
        var rest = left.PowerIds.Where(id => id != reserve.Id).Select(id => PowerEffects.Find(world, id)).OfType<PowerDescriptor>().ToList();
        return rest.Any(p => PowerCatalogData.EnergyNeeded(p) > rest.Max(o => o.Energy?.Max ?? 0));
    }

    /// <summary>Quem viu acontecer sabe. A cultura que tem o que dizer do que apareceu reage como a qualquer uso; os outros só se espantam.</summary>
    private static void Seen(WorldState world, TickContext ctx, Npc npc, PowerDescriptor power, IReadOnlyList<Npc> saw, PowerFeeling feels)
    {
        if (saw.Count == 0) return;
        PowerWitness.Shown(world, ctx, npc, power);
        var told = world.CarrierOf(npc.Id)!.Runtime?.Witnesses ?? [];
        foreach (var other in saw)
            if (!told.Contains(other.Id.Value))
                PsycheMechanic.Experience(world, other, LifeEventKind.SawPower, npc.Id.Value, ctx.CurrentTick, feels.Strength, new LifeEventImpact(feels.Salience, Joy: feels.Joy, Fear: feels.Fear));
    }

    private static Result<ExtraordinaryCarrierState> Fail(string error) => Result<ExtraordinaryCarrierState>.Fail(error);
}
