using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Emergencies;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Emergencies;

/// <summary>#1426: o dinheiro que fica no prédio de um negócio. O <c>Treasury</c> é tudo o que ele tem; quase tudo está no banco, fora do alcance de quem entra armado. Na gaveta fica o movimento de uns dias, medido pela folha: quem
/// vende no balcão junta mais, a fábrica e o escritório quase nada, e o dado diz o tipo de lugar que guarda mais (um cofre, uma joalheria) e o quanto ele é vigiado. Sem estado: sai do quadro e do tipo do lugar.</summary>
internal static class Tills
{
    /// <summary>O que o assalto encontra: o que o lugar costuma guardar, se ele ainda tem isso.</summary>
    internal static long OnPremises(WorldState world, EmergencyRules rules, Workplace shop) => Math.Min(shop.Treasury.Amount, Known(world, rules, shop));

    /// <summary>O que se imagina que haja ali, olhando de fora: o tipo de lugar e quanta gente trabalha nele. O saldo ninguém vê.</summary>
    internal static long Known(WorldState world, EmergencyRules rules, Workplace shop)
    {
        var type = TypeOf(rules, shop);
        double days = type?.Days ?? (shop.Prices.Count > 0 ? rules.TillCounterDays ?? 4 : rules.TillBackDays ?? 0.1);
        return (long)(DayPay(world, shop) * days) + (type?.Coins ?? 0);
    }

    /// <summary>Para onde vai quem decidiu roubar um caixa: sorteio semeado entre os lugares da cidade dele, com mais chance onde se imagina mais dinheiro e menos onde há mais gente ou guarda. Não vale o dele nem o lugar onde trabalha.</summary>
    internal static Workplace? Choose(WorldState world, EmergencyRules rules, Npc npc, double draw)
    {
        double sum = 0;
        foreach (var shop in world.Workplaces) sum += Appeal(world, rules, npc, shop);
        if (sum <= 0) return null;
        double left = draw * sum;
        Workplace? last = null;
        foreach (var shop in world.Workplaces.OrderBy(w => w.Id.Value))
        {
            double weight = Appeal(world, rules, npc, shop);
            if (weight <= 0) continue;
            last = shop;
            if ((left -= weight) < 0) break;
        }

        return last;
    }

    /// <summary>Há na cidade algum caixa que valha o risco?</summary>
    internal static bool Any(WorldState world, EmergencyRules rules, Npc npc)
    {
        foreach (var shop in world.Workplaces)
            if (Appeal(world, rules, npc, shop) > 0) return true;
        return false;
    }

    private static double Appeal(WorldState world, EmergencyRules rules, Npc npc, Workplace shop)
    {
        if (shop.City != npc.City || shop.Closed || shop.Owner == npc.Id || shop.Employees.Contains(npc.Id) || shop.Building is not { } at || world.FindBuilding(at)?.Position is null) return 0;
        long known = Known(world, rules, shop);
        return known < Math.Max(1, rules.RobberyTill) ? 0 : known / (1 + (rules.TillStaffRisk ?? 0.2) * Staff(world, shop) + (TypeOf(rules, shop)?.Risk ?? 0));
    }

    private static TillType? TypeOf(EmergencyRules rules, Workplace shop)
    {
        if (rules.TillTypes is not { } types) return null;
        foreach (var type in types)
            if (type.LocationType == shop.LocationType.Id) return type;
        return null;
    }

    private static double DayPay(WorldState world, Workplace shop)
    {
        double careers = CareerWork.DayPayOf(world, shop);
        return careers > 0 ? careers : shop.Employees.Count * LivingWorld.Simulation.Cities.Streets.PavingDecision.DayWage(world);
    }

    private static int Staff(WorldState world, Workplace shop)
    {
        int jobs = 0;
        if (world.Careers is { } ledger)
            foreach (var job in ledger.Jobs)
                if (job.Employer == shop.Id.Value) jobs++;
        return Math.Max(jobs, shop.Employees.Count);
    }
}
