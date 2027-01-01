using LivingWorld.Domain.Cities;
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
    /// <summary>Quanto esta conta pede à casa agora: a fração do que passa do guardado por morador; zero sem folga.</summary>
    internal static long Due(BillDef bill, List<Npc> members) =>
        bill.Surplus is { } s ? (long)Math.Floor(Above(members, s.KeepPerPerson) * s.Share) : 0;

    /// <summary>As moedas da casa acima de <paramref name="keepPerPerson"/> por morador.</summary>
    internal static long Above(List<Npc> members, long keepPerPerson)
    {
        long coins = 0;
        foreach (var n in members) coins += n.Wallet.Amount;
        return Math.Max(0, coins - keepPerPerson * members.Count);
    }

    /// <summary>A conta paga chega aos negócios do dado, e os moradores ganham o que ela dá. Devolve quanto foi aos negócios; o resto é da bolsa da cidade.</summary>
    internal static long PayOut(WorldState world, BillDef bill, Household household, City city, long total, long nowMs)
    {
        if (bill.Surplus is not { } surplus) return 0;
        long paid = 0;
        foreach (var payee in surplus.PayTo)
        {
            var places = Open(world, payee.LocationType);
            if (places.Exists(w => w.City == city.Id)) places.RemoveAll(w => w.City != city.Id); // o freguês prefere o da própria cidade
            long part = (long)Math.Floor(total * payee.Share);
            for (int i = 0; i < places.Count; i++)
            {
                long mine = part / places.Count + (i < part % places.Count ? 1 : 0);
                places[i].CreditTreasury(new Money(mine));
                paid += mine;
            }
        }

        foreach (var id in household.Members)
            if (world.FindNpc(id) is { IsAlive: true } npc)
                foreach (var gain in surplus.Gains) HomeLife.Add(world, npc, gain.Need, gain.Amount, nowMs);
        return paid;
    }

    /// <summary>Os locais abertos do tipo com alguém empregado: porta sem ninguém não vende.</summary>
    private static List<Workplace> Open(WorldState world, int type)
    {
        var places = new List<Workplace>();
        foreach (var w in world.Workplaces)
            if (!w.Closed && w.LocationType.Id == type && world.Careers!.Jobs.Any(j => j.Employer == w.Id.Value)) places.Add(w);
        places.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        return places;
    }
}
