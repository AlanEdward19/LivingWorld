using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Tenure;

/// <summary>Casa, terra e cota de sócio no espólio (#171), pela norma do cenário (AD-150): a casa fica com quem já mora nela (o cônjuge, senão o
/// mais velho dos herdeiros de lá), senão com o primeiro da norma; as parcelas se repartem uma a uma; a cota se divide em partes iguais.
/// Sem herdeiro, a casa e a terra voltam à comuna e a cota ao dono da oficina.</summary>
internal static class TitleEstate
{
    public static void Settle(WorldState world, TickContext ctx, Npc? gone, long id, string how = "heranca")
    {
        if (world.Titles is not { } book) return;
        List<Npc>? heirs = null;
        List<Npc> Heirs() => heirs ??= gone is null ? []
            : (world.CrimeOn ? EstateSystem.NormHeirs(world, gone) : EstateSystem.HeirsOf(world, gone)).Where(h => h.IsAlive && h.Id != gone.Id).ToList();
        int next = 0;
        foreach (var t in book.Homes)
            if (t.Owner == id) Deeds.Transfer(world, ctx, t, HomeHeir(world, t, gone, Heirs(), ref next), how, 0);
        int turn = 0;
        foreach (var p in book.Parcels)
            if (p.Owner == id) Deeds.Transfer(world, ctx, p, Heirs().Count == 0 ? HomeTitle.Commune : Heirs()[turn++ % Heirs().Count].Id.Value, how, 0);
        if (gone is null) return;
        foreach (var shop in world.Workplaces)
        {
            if (shop.Partners is not { } partners || !partners.Any(s => s.Npc == gone.Id)) continue;
            var kept = partners.Where(s => s.Npc != gone.Id).ToList();
            int basis = partners.Where(s => s.Npc == gone.Id).Sum(s => s.Basis);
            var to = Heirs().Where(h => h.Id != shop.Owner).ToList();
            for (int i = 0; i < to.Count; i++)
            {
                int part = basis / to.Count + (i == 0 ? basis % to.Count : 0);
                int at = kept.FindIndex(s => s.Npc == to[i].Id);
                if (at >= 0) kept[at] = new WorkplaceStake(to[i].Id, kept[at].Basis + part); else kept.Add(new WorkplaceStake(to[i].Id, part));
                Deeds.Log(world, ctx, "cota", shop.Id.Value, id, to[i].Id.Value, how, part, shop.City.Value);
            }
            if (to.Count == 0) Deeds.Log(world, ctx, "cota", shop.Id.Value, id, shop.Owner?.Value ?? HomeTitle.Commune, how, basis, shop.City.Value);
            shop.SetPartners(kept);
        }
    }

    private static long HomeHeir(WorldState world, HomeTitle title, Npc? gone, List<Npc> heirs, ref int next)
    {
        if (heirs.Count == 0) return HomeTitle.Commune;
        Npc? there = null;
        foreach (var h in heirs)
        {
            // #192: o filho que serve noutra casa continua sendo da casa de onde saiu
            var at = h.Service is { } service ? new HouseholdId(service.Origin) : h.Household;
            bool lives = at is { } id && world.FindHousehold(id)?.Dwelling?.Value == title.Building;
            if (!lives) continue;
            if (h.Id == gone?.Spouse) return h.Id.Value;
            if (there is null || h.BirthDate.TotalHours < there.BirthDate.TotalHours) there = h;
        }
        return (there ?? heirs[next++ % heirs.Count]).Id.Value;
    }
}
