using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Production;

/// <summary>O dono do celeiro decide guardar ou vender (#167, <see cref="GranaryRules"/>), uma vez por ano, com a semente já na terra. A unidade que
/// passa da próxima colheita vale o que se espera que ela renda no ano que vem — a média, nas safras lembradas, do preço que o celeiro daria
/// (a mesma conta de <see cref="Market.MarketPricingSystem.BarnScarcityPrice"/>) — menos a perda e o custo de guardar, vezes a prudência do dono.
/// Guarda enquanto isso paga o preço de hoje. O que não guarda, vende: primeiro às casas que têm moeda para encher a tulha; o resto vira ração e cerveja.</summary>
public static class Granary
{
    private const int StepsPerYear = 12;

    /// <summary>Quantos anos de comida, além da próxima colheita, vale guardar.</summary>
    /// <param name="harvests">Safras lembradas: colheita que sobra para comer ÷ o que a cidade come num ano, em milésimos.</param>
    /// <param name="leftOver">Anos de comida que já devem sobrar na próxima colheita sem guardar nada a mais.</param>
    internal static double YearsWorthKeeping(AgricultureRules ag, GranaryRules rules, IReadOnlyList<int> harvests, double prudence, double leftOver = 0)
    {
        if (harvests.Count == 0) return 0;
        double level = 0;
        for (int i = 0; i < harvests.Count; i++) level += harvests[i] / 1000.0;
        level /= harvests.Count;
        double worth = (1 - ag.BarnLossPerYear) * (1 - rules.CarryCostPerYear) * prudence;
        int most = (int)Math.Floor(rules.MaxKeepYears * StepsPerYear);
        for (int step = 0; step < most; step++)
        {
            double carried = leftOver + step / (double)StepsPerYear * (1 - ag.BarnLossPerYear), price = 0;
            for (int i = 0; i < harvests.Count; i++) price += PriceFactor(ag, harvests[i] / 1000.0 + carried);
            for (int i = 0; i < rules.Folklore.Count; i++) price += PriceFactor(ag, rules.Folklore[i] / 1000.0 * level + carried);
            if (worth * price / (harvests.Count + rules.Folklore.Count) < 1) return step / (double)StepsPerYear;
        }
        return rules.MaxKeepYears;
    }

    /// <summary>Preço no meio do ano, em vezes o de costume, com tanto de comida (em anos) depois da colheita.</summary>
    private static double PriceFactor(AgricultureRules ag, double years)
    {
        double cover = Math.Max(0.05, (years - 0.5) / (0.5 * (1 + ag.BarnReserveYears)));
        return cover >= 1 ? 1 : DeterministicMath.Exp(-ag.BarnPriceExponent * DeterministicMath.Log(cover));
    }

    /// <summary>A decisão do ano de todas as fazendas.</summary>
    internal static void KeepOrSell(
        WorldState world, TickContext ctx, AgricultureRules ag, List<(Workplace Farm, CropBatch Field)> farms, Dictionary<CityId, long> residents)
    {
        var rules = ag.Granary!;
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        foreach (var (farm, field) in farms)
        {
            long mouths = residents.GetValueOrDefault(farm.City);
            long barns = 0, reaped = 0;
            foreach (var (other, otherField) in farms)
                if (other.City == farm.City) { barns += otherField.Barn; reaped += otherField.LastHarvest - otherField.LastSeedSown; }
            double yearNeed = mouths * (double)ag.HandKeepPerYear;
            if (yearNeed <= 0) continue;
            field.RememberHarvest((int)Math.Clamp(Math.Round(1000 * reaped / yearNeed), 0, 5000), rules.MemoryYears);
            if (field.Barn <= 0) continue;

            double share = field.Barn / (double)barns;
            double daysPerYear = world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear;
            // o que a cidade ainda vai buscar no celeiro até a ceifa, com a margem abaixo da qual o preço subiria mais do que custa esperar (vender hoje o
            // que amanhã vale tanto a mais não paga): o que come, menos o que as casas já têm na tulha, mais o que os ratos levam no caminho
            double wait = CropSystem.DaysToNextHarvest(world, ag, field) / daysPerYear;
            double waitCost = 1 / ((1 - ag.BarnLossPerYear * wait) * (1 - rules.CarryCostPerYear * wait));
            double margin = Math.Max(1, (1 + ag.BarnReserveYears) * (ag.BarnPriceExponent <= 0 ? 1 : DeterministicMath.Exp(-DeterministicMath.Log(waitCost) / ag.BarnPriceExponent)));
            double untilHarvest = Math.Max(0, yearNeed * wait * margin - InHomes(world, farm.City, food)) / (1 - ag.BarnLossPerYear * wait / 2);
            double kept = YearsWorthKeeping(ag, rules, field.HarvestMemory!, Prudence(world, rules, farm), wait * (margin - 1));
            long surplus = field.Barn - (long)Math.Ceiling(share * (untilHarvest + kept * yearNeed));
            if (surplus <= 0) continue;

            long toHomes = SellToHomes(world, ag, rules, farm, field, food, surplus);
            long rest = field.TakeBarn(surplus - toHomes);
            if (rest > 0) ctx.LogEvent(WorldEventKind.ResourceLost, $"{farm.Id.Value}|{food.Id}|{rest}", sourceSystem: CropSystem.SystemName);
            ctx.LogEvent(WorldEventKind.GranarySale, $"{farm.Id.Value}|{(long)Math.Round(kept * 1000)}|{field.Barn}|{toHomes}|{rest}", sourceSystem: CropSystem.SystemName);
        }
    }

    private static long InHomes(WorldState world, CityId city, ResourceType food)
    {
        long units = 0;
        foreach (var home in world.Households)
            if (home.City == city) units += home.Stock.GetValueOrDefault(food);
        return units;
    }

    /// <summary>1 para o dono comum (e a fazenda sem dono, tocada pela cidade); mais para o consciencioso, menos para o descuidado.</summary>
    private static double Prudence(WorldState world, GranaryRules rules, Workplace farm) =>
        farm.Owner is { } id && world.FindNpc(id) is { IsAlive: true } owner ? 1 + rules.PrudenceSpan * (owner.Personality.Conscientiousness - 50) / 50.0 : 1;

    /// <summary>As casas da cidade, por ordem, enchem a tulha com a moeda que passa da folga; ao preço de hoje, para o caixa da fazenda.</summary>
    private static long SellToHomes(WorldState world, AgricultureRules ag, GranaryRules rules, Workplace farm, CropBatch field, ResourceType food, long surplus)
    {
        if (rules.HomeStoreDays <= 0) return 0;
        long price = Math.Max(1, farm.Prices.GetValueOrDefault(food, world.EconomyRules.PriceFloor.GetValueOrDefault(food.Id, 1)));
        double perDay = ag.HandKeepPerYear / (double)(world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear);
        long sold = 0;
        foreach (var home in world.Households)
        {
            if (sold >= surplus) break;
            if (home.City != farm.City || home.Members.Count == 0) continue;
            long room = (long)(home.Members.Count * perDay * rules.HomeStoreDays) - home.Stock.GetValueOrDefault(food);
            if (room <= 0) continue;
            var buyer = Purse(world, home, out long coins);
            long spare = coins - (long)Math.Ceiling(home.Members.Count * perDay * rules.HomeCushionDays * price);
            long units = Math.Min(Math.Min(room, surplus - sold), spare / price);
            if (buyer is null || units <= 0) continue;
            long due = units * price, left = due;
            for (var payer = buyer; payer is not null && left > 0; payer = Purse(world, home, out _))
            {
                long part = Math.Min(left, payer.Wallet.Amount);
                payer.TryDebitWallet(new Money(part));
                left -= part;
            }
            farm.CreditTreasury(new Money(due));
            home.Deposit(food, field.TakeBarn(units));
            BehaviorDecisionSystem.NoteTrade(world, buyer, farm, food, units, due);
            sold += units;
        }
        return sold;
    }

    /// <summary>Quem da casa tem mais moeda (empate: o menor id) e a soma de todos. O corpo do jogador não compra sozinho.</summary>
    private static Npc? Purse(WorldState world, Household home, out long total)
    {
        total = 0;
        Npc? richest = null;
        foreach (var id in home.Members)
        {
            if (world.FindNpc(id) is not { IsAlive: true, ControlMode: null } npc || npc.Wallet.Amount <= 0
                || world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child) continue;
            total += npc.Wallet.Amount;
            if (richest is null || npc.Wallet.Amount > richest.Wallet.Amount || (npc.Wallet.Amount == richest.Wallet.Amount && npc.Id.Value < richest.Id.Value))
                richest = npc;
        }
        return richest;
    }
}
