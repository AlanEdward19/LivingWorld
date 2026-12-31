using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Catalog;

/// <summary>#1368: o que vem junto com os poderes dados a alguém (o corpo que os aguenta, a reserva que os paga). Refeito sempre do mesmo jeito, a partir do que a
/// pessoa tem: ao ganhar, perder (por qualquer caminho) e chegar de outro universo. Quem nunca recebeu poder não passa por aqui.</summary>
internal static class PowerCompany
{
    internal const string TakenAway = "tirado";
    private const string Together = "junto";

    /// <summary>O conjunto inteiro: <paramref name="powers"/> sem o que veio junto antes e com o que falta a <paramref name="gifts"/>. O que entra passa a existir neste mundo.</summary>
    internal static List<string> Whole(WorldState world, IEnumerable<string> powers, IReadOnlyCollection<string> gifts)
    {
        var data = PowerCatalogData.Embedded;
        var whole = powers.Where(id => !data.ComesAlong(id)).ToList();
        var known = whole.Select(id => PowerEffects.Find(world, id)).OfType<PowerDescriptor>().ToList();
        foreach (var power in data.Along(known, [.. known.Where(p => gifts.Contains(p.Id))], id => PowerEffects.Find(world, id)))
        {
            var brought = PowerParcel.Bring(world, PowerParcel.Of(power));
            if (!brought.IsSuccess) throw new InvalidOperationException($"powers.json: {brought.Error}");
            whole.Add((string)power["Id"]!);
        }
        whole.Sort(StringComparer.Ordinal);
        return whole;
    }

    /// <summary>Acabou de ganhar <paramref name="gained"/>.</summary>
    internal static void Settle(WorldState world, TickContext ctx, Npc npc, string gained, string origin)
    {
        if (world.CarrierOf(npc.Id) is not { Gifts: not null } carrier || PowerCatalogData.Embedded.ComesAlong(gained)) return;
        Remake(world, ctx, npc, carrier, origin.Split('|')[0], null, "", false);
    }

    /// <summary>Perde <paramref name="powerId"/>. Chega antes o que passa a faltar e sai por último o que sobrou, para o corpo não passar um instante sem energia.</summary>
    internal static void Leave(WorldState world, TickContext ctx, Npc npc, ExtraordinaryCarrierState carrier, string powerId, string why, bool falls) =>
        Remake(world, ctx, npc, carrier, Together, powerId, why, falls);

    private static void Remake(WorldState world, TickContext ctx, Npc npc, ExtraordinaryCarrierState carrier, string origin, string? leaving, string why, bool falls)
    {
        var whole = Whole(world, carrier.PowerIds.Where(id => id != leaving), [.. carrier.Gifts!.Where(id => id != leaving)]);
        foreach (string id in whole)
            ExtraordinaryStateSystem.Acquire(world, ctx, npc, id, origin, causeEventId: null, seen: false); // o que ela já tem não muda
        if (leaving is not null) Drop(leaving, why, falls);
        foreach (string id in world.CarrierOf(npc.Id)?.PowerIds.Except(whole, StringComparer.Ordinal).ToList() ?? []) Drop(id, TakenAway, true);

        void Drop(string id, string because, bool down) => ExtraordinaryStateSystem.Drop(world, ctx, npc, world.CarrierOf(npc.Id)!, id, because, down);
    }
}
