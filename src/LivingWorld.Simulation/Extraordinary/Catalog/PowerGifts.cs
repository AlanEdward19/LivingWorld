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
        if (PowerCatalogData.Embedded.ComesAlong(powerId)) return $"powerId: '{powerId}' vem junto com outro poder; não se dá sozinho";
        if (Known(world, powerId)) return null;
        if (parcel is null) return $"powerId: o poder '{powerId}' não existe neste mundo nem no catálogo";
        var read = PowerParcel.Read(parcel);
        return !read.IsSuccess ? read.Error : !read.Value!.Descriptors.Any(d => d.Id == powerId) ? $"powerId: o recorte não traz '{powerId}'" : PowerParcel.Problem(parcel);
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
        ExtraordinaryStateSystem.Acquire(world, ctx, npc, powerId, $"{origin}{seenBy}", causeEventId: null, seen: saw.Count > 0); // sem ninguém por perto a cultura não tem a que reagir
        Accompany(world, ctx, npc, Chosen(world, npcId), origin);
        PowerForms.Reschedule(world, ctx, npc);

        PsycheMechanic.Experience(world, npc, LifeEventKind.GainedPower, npcId.Value, ctx.CurrentTick, 1, new LifeEventImpact(kind.Salience, Joy: kind.Joy, Fear: kind.Fear));
        Seen(world, ctx, npc, power, saw, data.Seen);
        return Result<ExtraordinaryCarrierState>.Ok(world.CarrierOf(npcId)!);
    }

    /// <summary>Tira o poder. O que vem junto é refeito para os que ficam: quem perdeu a fonte da energia ganha a reserva de que os outros precisam.</summary>
    public static Result<ExtraordinaryCarrierState?> Take(WorldState world, TickContext ctx, NpcId npcId, string powerId)
    {
        if (world.FindNpc(npcId) is not { IsAlive: true } npc) return Result<ExtraordinaryCarrierState?>.Fail("npcId: pessoa ausente ou morta");
        if (PowerCatalogData.Embedded.ComesAlong(powerId)) return Result<ExtraordinaryCarrierState?>.Fail($"powerId: '{powerId}' vem junto com outro poder; tire o outro");
        if (world.CarrierOf(npcId) is not { } had || !had.PowerIds.Contains(powerId, StringComparer.Ordinal))
            return Result<ExtraordinaryCarrierState?>.Fail("powerId: a pessoa não tem este poder");
        var rest = Chosen(world, npcId).Where(p => p.Id != powerId).ToList();
        Accompany(world, ctx, npc, rest, Together, leaving: powerId);
        PowerForms.Reschedule(world, ctx, npc);
        var lost = PowerCatalogData.Embedded.Lost;
        PsycheMechanic.Experience(world, npc, LifeEventKind.LostPower, npcId.Value, ctx.CurrentTick, 1,
            new LifeEventImpact(lost.Salience, Joy: lost.Joy, Fear: lost.Fear, Grief: lost.Grief));
        return Result<ExtraordinaryCarrierState?>.Ok(world.CarrierOf(npcId));
    }

    private const string Together = "junto";

    /// <summary>Os poderes dela sem o que veio junto com eles.</summary>
    private static List<PowerDescriptor> Chosen(WorldState world, NpcId npcId) =>
        [.. world.CarrierOf(npcId)!.PowerIds.Where(id => !PowerCatalogData.Embedded.ComesAlong(id)).Select(id => PowerEffects.Find(world, id)).OfType<PowerDescriptor>()];

    /// <summary>Deixa junto de <paramref name="chosen"/> só o que eles pedem: chega o que falta, sai <paramref name="leaving"/> e depois o que sobrou, para o corpo não passar
    /// um instante sem energia.</summary>
    private static void Accompany(WorldState world, TickContext ctx, Npc npc, IReadOnlyCollection<PowerDescriptor> chosen, string origin, string? leaving = null)
    {
        var data = PowerCatalogData.Embedded;
        var along = data.Along(chosen);
        foreach (var power in along)
        {
            var brought = PowerParcel.Bring(world, PowerParcel.Of(power));
            if (!brought.IsSuccess) throw new InvalidOperationException($"powers.json: {brought.Error}");
            ExtraordinaryStateSystem.Acquire(world, ctx, npc, (string)power["Id"]!, origin, causeEventId: null, seen: false);
        }
        var keep = along.Select(p => (string)p["Id"]!).ToHashSet(StringComparer.Ordinal);
        if (leaving is not null) ExtraordinaryStateSystem.Lose(world, ctx, npc, leaving, TakenAway, falls: true);
        foreach (string id in (world.CarrierOf(npc.Id)?.PowerIds ?? []).Where(id => data.ComesAlong(id) && !keep.Contains(id)).ToList())
            ExtraordinaryStateSystem.Lose(world, ctx, npc, id, TakenAway, falls: true);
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
