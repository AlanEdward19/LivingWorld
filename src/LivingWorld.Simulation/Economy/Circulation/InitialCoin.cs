using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;

namespace LivingWorld.Simulation.Economy.Circulation;

/// <summary>#168: reparte a moeda declarada do começo do mundo (<see cref="LivingWorld.Domain.Economy.InitialCoinRules"/>). A soma dos caixas e
/// dos bolsos não muda: cada oficina fica com o giro dela, a cidade com a parte dela e as casas com a poupança de anos, desigual, dividida
/// entre os adultos da casa.</summary>
public static class InitialCoin
{
    public const string StreamPurpose = "initial-coin";

    public static void Spread(WorldState world)
    {
        if (world.EconomyRules.InitialCoin is not { } rules || world.Workplaces.Count == 0) return;
        long total = 0;
        foreach (var w in world.Workplaces) total += w.Treasury.Amount;
        foreach (var npc in world.Npcs) total += npc.Wallet.Amount;

        // as oficinas, até o giro delas (e até o que há)
        long left = total;
        foreach (var w in world.Workplaces.OrderBy(w => w.Id.Value))
        {
            double months = Math.Max(1e-9, world.EconomyRules.WorkingCapitalPayrollMonths);
            long want = (long)Math.Floor(Payroll.WorkingReserve(world, w) / months * rules.WorkshopPayrollMonths);
            long keep = Math.Clamp(want, 0, left);
            SetTreasury(w, keep);
            left -= keep;
        }
        foreach (var npc in world.Npcs) npc.TryDebitWallet(npc.Wallet);

        var cities = world.ActiveCities().OrderBy(c => c.Id.Value).ToList();
        long people = world.Npcs.Count(n => n.IsAlive);
        long toCities = (long)Math.Floor(left * Math.Clamp(rules.CityShare, 0, 1));
        long given = 0;
        foreach (var city in cities)
        {
            long part = people == 0 ? 0 : (long)Math.Floor(toCities * (world.Npcs.Count(n => n.IsAlive && n.City == city.Id) / (double)people));
            city.CreditTreasury(new Money(part));
            given += part;
        }
        left -= given;

        // as casas: poupança por morador × um peso lognormal da casa
        var rng = world.Rng.Stream(StreamPurpose);
        var adults = new List<(Npc Npc, double Weight)>();
        double weights = 0;
        foreach (var home in world.Households.OrderBy(h => h.Id.Value))
        {
            double z = -6;
            for (int i = 0; i < 12; i++) z += rng.NextDouble();
            var grown = home.Members.OrderBy(m => m.Value).Select(world.FindNpc).Where(n => n is { IsAlive: true }
                && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) != Domain.Population.Body.LifeStage.Child).Cast<Npc>().ToList();
            if (grown.Count == 0) continue;
            double each = home.Members.Count * DeterministicMath.Exp(rules.HomeSpread * z) / grown.Count;
            foreach (var npc in grown) { adults.Add((npc, each)); weights += each; }
        }
        long paid = 0;
        foreach (var (npc, weight) in adults)
        {
            long part = (long)Math.Floor(left * (weight / weights));
            npc.CreditWallet(new Money(part));
            paid += part;
        }
        // o arredondamento fica com a primeira cidade (ou a primeira oficina): a soma declarada fecha na unidade
        long rest = left - paid;
        if (cities.Count > 0) cities[0].CreditTreasury(new Money(rest));
        else world.Workplaces.OrderBy(w => w.Id.Value).First().CreditTreasury(new Money(rest));
    }

    private static void SetTreasury(Domain.Economy.Workplace w, long amount)
    {
        w.TryDebitTreasury(w.Treasury);
        w.CreditTreasury(new Money(amount));
    }
}
