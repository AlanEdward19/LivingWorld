using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Economy.Labor.Daily;

/// <summary>Quem conhece quem (#172): a indicação é o vínculo mais forte (parente = 1; senão confiança e afeto) entre quem procura e a
/// gente do lugar. Só lê vínculos que já existem, os de quem procura.</summary>
internal static class Acquaintance
{
    private static bool Kin(Npc a, Npc b) =>
        a.MotherId == b.Id || a.FatherId == b.Id || b.MotherId == a.Id || b.FatherId == a.Id || a.Spouse == b.Id
        || (a.MotherId is { } m && b.MotherId == m) || (a.FatherId is { } f && b.FatherId == f);

    private static double Tie(WorldState world, Npc from, Npc to) =>
        Kin(from, to) ? 1
        : world.Relationships.TryGetValue(new RelationshipKey(from.Id, to.Id), out var bond) ? Math.Clamp((bond.Trust + bond.Affection) / 200.0, 0, 1) : 0;

    /// <summary>Quanto a casa conhece a pessoa (o morador que mais a conhece).</summary>
    internal static double OfHouse(WorldState world, Household house, Npc seeker)
    {
        double best = 0;
        for (int i = 0; i < house.Members.Count; i++)
            if (world.FindNpc(house.Members[i]) is { IsAlive: true } member) best = Math.Max(best, Tie(world, member, seeker));
        return best;
    }

    /// <summary>Quanto a gente de uma oficina (dono e empregados) conhece quem procura.</summary>
    internal static double OfShop(WorldState world, Workplace shop, Npc seeker)
    {
        double best = 0;
        var known = world.RelationshipTargetsOf(seeker.Id);
        for (int i = 0; i < known.Count; i++)
            if (world.FindNpc(known[i]) is { IsAlive: true } npc && (npc.Employer == shop.Id || shop.Owner == npc.Id)) best = Math.Max(best, Tie(world, npc, seeker));
        return best;
    }

    /// <summary>Quanto quem procura é conhecido por quem trabalha no seu ofício: é por ali que a vaga chega.</summary>
    internal static double InTrade(WorldState world, Npc seeker)
    {
        double best = 0;
        var trade = LivingWorld.Simulation.Population.Trades.TradeWork.PlacedTradeOf(world, seeker); // #96: o pedreiro procura pelo ofício que tinha
        int root = LivingWorld.Simulation.Population.Trades.TradeWork.RootOf(world, trade.Id); // quem juntou outra habilidade ao ofício segue no meio dele
        var known = world.RelationshipTargetsOf(seeker.Id);
        for (int i = 0; i < known.Count; i++)
            if (world.FindNpc(known[i]) is { IsAlive: true, Employer: not null } npc && npc.City == seeker.City && LivingWorld.Simulation.Population.Trades.TradeWork.RootOf(world, npc.Profession.Id) == root)
                best = Math.Max(best, Tie(world, npc, seeker));
        return best;
    }

    /// <summary>Quanto quem procura conhece gente que mora na outra cidade: notícia da vaga e onde cair.</summary>
    internal static double InCity(WorldState world, CityId city, Npc seeker)
    {
        double best = 0;
        var known = world.RelationshipTargetsOf(seeker.Id);
        for (int i = 0; i < known.Count; i++)
            if (world.FindNpc(known[i]) is { IsAlive: true } npc && npc.City == city) best = Math.Max(best, Tie(world, npc, seeker));
        return best;
    }
}
