using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Careers;

/// <summary>#1426: a casa com folga gasta parte dela (<see cref="BillSurplus"/>). Sem isto o salário virava poupança sem fim: o que se compra tem teto (a comida da semana, um móvel de cada), e a moeda que a cidade pagava
/// não voltava. A casa sem folga não gasta nada, e a moeda só muda de mão.</summary>
internal static class SpareMoney
{
    /// <summary>Quanto esta conta pede à casa agora: a fração do que passa do guardado por morador, na parte dos negócios que estão abertos; zero sem folga ou com tudo fechado.</summary>
    internal static long Due(WorldState world, BillDef bill, Household household, List<Npc> members) =>
        bill.Surplus is { } s && Above(members, s.KeepPerPerson) is > 0 and var above ? (long)Math.Floor(above * s.Share * Shops(world, s, household).Sum(x => x.Share)) : 0;

    internal static bool AnyOpen(WorldState world, BillDef bill, Household household) => bill.Surplus is { } s && Shops(world, s, household).Count > 0;

    /// <summary>As moedas da casa acima de <paramref name="keepPerPerson"/> por morador.</summary>
    internal static long Above(List<Npc> members, long keepPerPerson)
    {
        long coins = 0;
        foreach (var n in members) coins += n.Wallet.Amount;
        return Math.Max(0, coins - keepPerPerson * members.Count);
    }

    /// <summary>A conta paga chega aos negócios abertos do dado, e os moradores ganham o que ela dá. Devolve quanto foi aos negócios; o resto é o imposto da compra, da cidade.</summary>
    internal static long PayOut(WorldState world, BillDef bill, Household household, long total, long nowMs)
    {
        if (bill.Surplus is not { } surplus || Shops(world, surplus, household) is not { Count: > 0 } shops) return 0;
        long sold = total - (long)Math.Floor(total * surplus.SalesTax), left = sold;
        double weights = shops.Sum(x => x.Share);
        for (int i = 0; i < shops.Count; i++)
        {
            long part = i == shops.Count - 1 ? left : Math.Min(left, (long)Math.Floor(sold * shops[i].Share / weights));
            left -= part;
            var places = shops[i].Places;
            for (int p = 0; p < places.Count; p++) places[p].CreditTreasury(new Money(part / places.Count + (p < part % places.Count ? 1 : 0)));
        }

        foreach (var id in household.Members)
            if (world.FindNpc(id) is { IsAlive: true } npc)
                foreach (var gain in surplus.Gains) HomeLife.Add(world, npc, gain.Need, gain.Amount, nowMs);
        return sold;
    }

    /// <summary>Os negócios do dado que atendem esta casa agora, com o peso de cada tipo: os da cidade dela e, sem nenhum do tipo ali, os de fora. Porta fechada ou sem ninguém empregado não vende.</summary>
    private static List<(double Share, List<Workplace> Places)> Shops(WorldState world, BillSurplus surplus, Household household)
    {
        var shops = new List<(double, List<Workplace>)>();
        foreach (var payee in surplus.PayTo)
        {
            var places = new List<Workplace>();
            foreach (var w in world.Workplaces)
                if (!w.Closed && (w.LocationType.Id == payee.LocationType || payee.Also?.Contains(w.LocationType.Id) == true) && world.Careers!.Jobs.Exists(j => j.Employer == w.Id.Value)) places.Add(w);
            if (places.Exists(w => w.City == household.City)) places.RemoveAll(w => w.City != household.City); // o freguês prefere o da própria cidade
            places.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
            if (places.Count > 0) shops.Add((payee.Share, places));
        }

        return shops;
    }
}
