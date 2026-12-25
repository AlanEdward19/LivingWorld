using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Invention;

/// <summary>O material da peça como coisa que se junta (#176, <see cref="CargoRules.Materials"/>). O que falta sai, nesta ordem: do que a
/// casa guarda, da despensa, e então do mais barato entre comprar de quem vende e colher (o tempo de colher pelo preço da hora da
/// pessoa); o que um não dá o outro completa. A natureza é finita: a madeira sai das árvores do mapa e o resto de um estoque por cidade
/// que cresce sozinho. Entra em unidades inteiras, que saem da economia como consumo; a sobra fica guardada em casa, em gramas.</summary>
internal static class RawMaterials
{
    private static readonly ConditionalWeakTable<WorldMap, ConcurrentDictionary<(CellCoord, int, MaterialSource), int>> CellsNear = new();

    internal static bool On(WorldState world) => world.InventionRules?.Cargo is { Materials.Count: > 0 };

    /// <summary>O que a junta de um dia trouxe: os minutos gastos colhendo, as moedas pagas, se a receita inteira já está na mão e o que veio
    /// da natureza, por material (o que a bancada do protótipo cobra onde ele nasce, #196).</summary>
    internal readonly record struct Gathered(bool Complete, long Minutes, long Coins, IReadOnlyList<Harvest>? Picked = null);

    internal readonly record struct Harvest(int Material, long Grams, long Minutes);

    /// <summary>Junta o que falta para a receita; com tudo na mão, gasta. O que veio e não basta fica guardado em casa.</summary>
    internal static Gathered Collect(WorldState world, Npc npc, IReadOnlyList<DesignPart> parts)
    {
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return default;
        var rules = world.InventionRules!;
        var ledger = world.Invention!;
        var tally = world.InventionTally;
        var recipe = PhysicsEvaluator.Recipe(parts, rules);
        var gather = PhysicsEvaluator.GatherMinutes(parts, rules);
        long minutes = 0, coins = 0;
        bool complete = true;
        List<Harvest>? harvest = null;
        foreach (var (material, grams) in recipe)
        {
            long missing = grams - ledger.StoredGrams(h.Value, material);
            if (missing <= 0 || rules.Cargo!.MaterialOf(material) is not { } source) continue;
            var resource = new ResourceType(source.Resource);
            long units = CeilDiv(missing, source.UnitGrams);
            long perUnit = 0; // minutos de colher uma unidade: a taxa do próprio design (só o que sobra da peça conta, como no avaliador)
            foreach (var g in gather) if (g.MaterialId == material) perUnit = grams > 0 ? CeilDiv(g.Minutes * source.UnitGrams, grams) : 0;

            long got = Math.Min(units, LivingWorld.Simulation.Economy.Circulation.HomeWaresSystem.SpareOf(world, home, resource));
            if (got > 0) home.Withdraw(resource, got);
            var seller = SellerOf(world, npc.City, resource);
            bool buyFirst = seller is not null && seller.Prices[resource] <= perUnit / 60.0 * InventionMarket.HourlyWage(world, npc);
            if (buyFirst) got += Buy(world, npc, home, seller!, resource, units - got, ref coins);
            long picked = Pick(world, home, source, units - got);
            got += picked;
            minutes += (long)Math.Ceiling(picked * perUnit * Transport.CartingWork(world, h.Value, home.Location, home.Location)); // #179: trazer é parte de colher
            tally.MaterialGramsGathered += picked * source.UnitGrams;
            if (picked > 0)
            {
                world.RecordResourceProduced(resource, picked);
                (harvest ??= []).Add(new Harvest(material, picked * source.UnitGrams, picked * perUnit));
            }
            if (!buyFirst && seller is not null) got += Buy(world, npc, home, seller, resource, units - got, ref coins);
            if (got > 0)
            {
                world.RecordResourceConsumed(resource, got); // virou matéria de peça: sai da conta do recurso
                ledger.Store(h.Value, material, got * source.UnitGrams);
                tally.MaterialGramsIn += got * source.UnitGrams;
            }
            if (got < units) complete = false;
        }
        if (!complete) return new Gathered(false, minutes, coins, harvest);
        foreach (var (material, grams) in recipe)
        {
            if (rules.Cargo!.MaterialOf(material) is null) continue;
            ledger.Store(h.Value, material, -grams);
            tally.MaterialGramsUsed += grams;
        }
        return new Gathered(true, minutes, coins, harvest);
    }

    /// <summary>A pessoa tem por onde conseguir o material agora: guardado, na despensa, à venda ou na natureza.</summary>
    internal static bool Within(WorldState world, Npc npc, MaterialSpec material)
    {
        if (world.InventionRules!.Cargo?.MaterialOf(material.Id) is not { } source) return true;
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return false;
        var resource = new ResourceType(source.Resource);
        if (world.Invention!.StoredGrams(h.Value, material.Id) > 0 || LivingWorld.Simulation.Economy.Circulation.HomeWaresSystem.SpareOf(world, home, resource) > 0) return true;
        if (SellerOf(world, npc.City, resource) is not null) return true;
        return source.Source == MaterialSource.Tree
            ? PlayerNature.NearestLive(world, home.Location, world.InventionRules.Cargo.TreeRadiusCells) is not null
            : Left(world, home.City, source) >= source.UnitGrams;
    }

    /// <summary>Somando o que a casa guarda, a despensa, tudo o que a cidade tem à venda e a natureza em volta, a receita inteira existe.
    /// Da árvore basta haver uma viva perto: o que ela dá só se sabe ao cortar.</summary>
    internal static bool Enough(WorldState world, Npc npc, IReadOnlyList<DesignPart> parts)
    {
        if (!On(world)) return true;
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return false;
        var rules = world.InventionRules!;
        foreach (var (material, grams) in PhysicsEvaluator.Recipe(parts, rules))
        {
            long missing = grams - world.Invention!.StoredGrams(h.Value, material);
            if (missing <= 0 || rules.Cargo!.MaterialOf(material) is not { } source) continue;
            var resource = new ResourceType(source.Resource);
            long units = CeilDiv(missing, source.UnitGrams) - LivingWorld.Simulation.Economy.Circulation.HomeWaresSystem.SpareOf(world, home, resource);
            if (units <= 0) continue;
            if (source.Source == MaterialSource.Tree && PlayerNature.NearestLive(world, home.Location, rules.Cargo.TreeRadiusCells) is not null) continue;
            if (source.Source != MaterialSource.Tree) units -= Left(world, home.City, source) / source.UnitGrams;
            if (units > 0 && world.EconomyRules.Enabled)
                foreach (var w in world.Workplaces)
                    if (w.City == npc.City && !w.Closed && w.Prices.GetValueOrDefault(resource) > 0) units -= Math.Max(0, w.Stock.GetValueOrDefault(resource));
            if (units > 0) return false;
        }
        return true;
    }

    /// <summary>Quem da cidade vende o recurso mais barato, com estoque; empate no menor id.</summary>
    private static Workplace? SellerOf(WorldState world, CityId city, ResourceType resource)
    {
        if (!world.EconomyRules.Enabled) return null;
        Workplace? best = null;
        long price = 0;
        foreach (var w in world.Workplaces)
        {
            if (w.City != city || w.Closed || w.Stock.GetValueOrDefault(resource) < 1 || !w.Prices.TryGetValue(resource, out long p) || p <= 0) continue;
            if (best is null || p < price || (p == price && w.Id.Value < best.Id.Value)) { best = w; price = p; }
        }
        return best;
    }

    /// <summary>Compra o que dá sem mexer no dinheiro da comida (a mesma reserva de quem compra a peça pronta).</summary>
    private static long Buy(WorldState world, Npc npc, Household home, Workplace seller, ResourceType resource, long units, ref long coins)
    {
        long price = seller.Prices[resource];
        long food = seller.Prices.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId));
        if (food <= 0) food = InventionMarket.MarketFor(world, npc)?.Prices.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId)) ?? 1;
        long spare = npc.Wallet.Amount - home.Members.Count * InventionMarket.FoodReserveDays * Math.Max(1, food);
        long bought = Math.Min(Math.Min(units, seller.Stock.GetValueOrDefault(resource)), Math.Max(0, spare) / price);
        LivingWorld.Simulation.Players.LifeAnswer? agreed = null;
        if (npc.ControllerId is not null && bought > 0) // #1088: gastar no material é de quem conduz: ele diz até quanto
        {
            agreed = LivingWorld.Simulation.Players.LifeOffers.Agreed(world, npc, LivingWorld.Simulation.Players.LifeOfferActs.Material, null, resource.Id);
            if (agreed is null) LivingWorld.Simulation.Players.LifeOfferActs.AskMaterial(world, npc, resource.Id, bought * price);
            bought = Math.Min(bought, (agreed?.Amount ?? 0) / price);
        }
        if (bought <= 0 || !npc.TryDebitWallet(new Money(bought * price)).IsSuccess) return 0;
        if (agreed is not null) LivingWorld.Simulation.Players.LifeOffers.Spend(world, agreed);
        seller.Withdraw(resource, bought);
        seller.CreditTreasury(new Money(bought * price));
        coins += bought * price;
        world.InventionTally.MarketGramsBought += bought * world.InventionRules!.UnitGramsOf(resource.Id);
        return bought;
    }

    /// <summary>Colhe até <paramref name="units"/> unidades: das árvores vivas mais perto de casa ou do estoque em volta da cidade.</summary>
    private static long Pick(WorldState world, Household home, CargoMaterial source, long units)
    {
        if (units <= 0) return 0;
        long got = 0;
        if (source.Source == MaterialSource.Tree)
        {
            int radius = world.InventionRules!.Cargo!.TreeRadiusCells;
            long nowMs = world.CurrentDate.TotalMilliseconds;
            while (got < units && PlayerNature.NearestLive(world, home.Location, radius) is { } tree)
            {
                long cut = PlayerNature.Take(world, tree, nowMs, units - got);
                if (cut <= 0) break;
                got += cut;
            }
            return got;
        }
        got = Math.Min(units, Left(world, home.City, source) / source.UnitGrams);
        if (got <= 0) return 0;
        var nature = world.Invention!.Nature ??= [];
        int i = IndexOf(nature, home.City, source.Material);
        if (i < 0) nature.Insert(~i, new MaterialStock(home.City, source.Material, Capacity(world, home.City, source) - got * source.UnitGrams));
        else nature[i] = nature[i] with { Grams = nature[i].Grams - got * source.UnitGrams };
        world.Invention.Touch();
        return got;
    }

    /// <summary>O que a natureza em volta da cidade tem agora (cheia até alguém colher).</summary>
    internal static long Left(WorldState world, CityId city, CargoMaterial source) =>
        world.Invention!.Nature is { } nature && IndexOf(nature, city, source.Material) is >= 0 and var i ? nature[i].Grams : Capacity(world, city, source);

    private static long Capacity(WorldState world, CityId city, CargoMaterial source) =>
        world.FindCity(city) is { } c ? CellsOf(world, c.Location, source.Source) * (long)source.GramsPerCell : 0;

    /// <summary>Células que dão o material em volta da cidade (volátil: função pura do mapa).</summary>
    private static int CellsOf(WorldState world, CellCoord at, MaterialSource source)
    {
        int radius = world.InventionRules!.Cargo!.GatherRadiusCells;
        var memo = CellsNear.GetOrCreateValue(world.Map);
        if (memo.TryGetValue((at, radius, source), out int count)) return count;
        count = 0;
        int rock = world.StreetRules.StoneTerrainId;
        for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
                if (world.Map.TryGetCell(new CellCoord(at.X + dx, at.Y + dy), out var cell)
                    && source switch { MaterialSource.Water => cell.HasWater, MaterialSource.Rock => cell.Terrain.Id == rock, _ => !cell.HasWater }) count++;
        memo[(at, radius, source)] = count;
        return count;
    }

    /// <summary>Crescimento logístico mensal do que já foi colhido; o que voltou inteiro sai do livro.</summary>
    internal static void Regrow(WorldState world)
    {
        if (world.Invention!.Nature is not { Count: > 0 } nature || world.InventionRules!.Cargo is not { } cargo) return;
        for (int i = nature.Count - 1; i >= 0; i--)
        {
            var s = nature[i];
            if (cargo.MaterialOf(s.MaterialId) is not { RegrowthPm: > 0 } source) continue;
            long k = Capacity(world, s.City, source);
            if (s.Grams >= k) { nature.RemoveAt(i); continue; }
            long grown = (long)((double)source.RegrowthPm / 1000 * s.Grams * (1 - (double)s.Grams / k));
            nature[i] = s with { Grams = Math.Min(k, s.Grams + Math.Max(1, grown)) };
        }
        if (nature.Count == 0) world.Invention.Nature = null;
        world.Invention.Touch();
    }

    /// <summary>Índice na lista ordenada por cidade e material; negativo = complemento de onde entra.</summary>
    private static int IndexOf(List<MaterialStock> nature, CityId city, int material)
    {
        for (int i = 0; i < nature.Count; i++)
        {
            int order = nature[i].City.Value.CompareTo(city.Value);
            if (order == 0) order = nature[i].MaterialId.CompareTo(material);
            if (order == 0) return i;
            if (order > 0) return ~i;
        }
        return ~nature.Count;
    }

    private static long CeilDiv(long a, long b) => (a + b - 1) / b;
}
