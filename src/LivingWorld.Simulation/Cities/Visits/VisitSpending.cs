using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Cities.Visits;

/// <summary>#204: onde o dinheiro do visitante entra: a cama (estalagem ou casa de família) e a comida do mercado da cidade visitada.</summary>
internal static class VisitSpending
{
    /// <summary>Uma cama à venda: a célula, o preço e quem recebe (o quarto da hospedagem, <see cref="GuestLodging"/>, ou a pessoa que chefia a casa).</summary>
    public sealed record Bed(CellCoord Cell, long Price, GuestLodging.Room? Inn, Npc? Host);

    private static long Distance(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private static long Left(Npc npc, CityVisit v) => Math.Min(npc.Wallet.Amount, v.Purse - v.Lodging - v.Market);

    /// <summary>O preço da refeição na cidade: a comida mais barata das bancas de lá, mesmo a que está vazia agora (de longe ninguém
    /// sabe do estoque); nulo sem banca de comida.</summary>
    public static long? MealPrice(WorldState world, CityId city)
    {
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        long? best = null;
        var places = world.Workplaces;
        for (int i = 0; i < places.Count; i++) // por índice: quem pensa em ir pergunta a cada folga
            if (places[i] is var w && w.City == city && w.Prices.TryGetValue(food, out var price) && price > 0 && (best is null || price < best))
                best = price;
        return best;
    }

    /// <summary>A banca de comida mais perto na cidade visitada que o resto do dinheiro da viagem paga.</summary>
    public static Workplace? MarketFor(WorldState world, Npc npc, City city, CityVisit v)
    {
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        long left = Left(npc, v);
        Workplace? best = null;
        foreach (var w in world.Workplaces)
        {
            if (w.City != city.Id || w.Stock.GetValueOrDefault(food) <= 0 || !w.Prices.TryGetValue(food, out var price) || price <= 0 || price > left) continue;
            if (best is null || Distance(w.Location, npc.CurrentLocation) < Distance(best.Location, npc.CurrentLocation)) best = w;
        }
        return best;
    }

    /// <summary>Come e bebe na banca: a comida paga; a água paga se está à venda e o dinheiro dá, senão a do poço da banca, de graça como para todos.</summary>
    public static bool EatOut(WorldState world, Npc npc, Workplace market, ref CityVisit v, long now)
    {
        var econ = world.EconomyRules;
        var food = new ResourceType(econ.FoodResourceId);
        var water = new ResourceType(econ.WaterResourceId);
        if (100 - npc.HungerAt(now) >= Invention.PersonalCarry.AppetiteDeficit && Buy(world, npc, market, food, ref v))
            npc.SetHunger(Math.Max(npc.HungerAt(now), ObjectUse.ConsumeLevel(world, food, LivingWorld.Domain.Objects.ObjectEffectTargets.Hunger)), now);
        if (Buy(world, npc, market, water, ref v) || market.Withdraw(water, 1).IsSuccess)
        {
            world.RecordResourceConsumed(water, 1);
            npc.SetThirst(Math.Max(npc.ThirstAt(now), ObjectUse.ConsumeLevel(world, water, LivingWorld.Domain.Objects.ObjectEffectTargets.Thirst)), now);
        }
        return 100 - npc.HungerAt(now) < world.NeedsRules.MealTimeDeficit && 100 - npc.ThirstAt(now) < world.NeedsRules.MealTimeDeficit;
    }

    private static bool Buy(WorldState world, Npc npc, Workplace market, ResourceType resource, ref CityVisit v)
    {
        if (!market.Prices.TryGetValue(resource, out var price) || price <= 0 || price > Left(npc, v) || market.Stock.GetValueOrDefault(resource) <= 0) return false;
        if (!npc.TryDebitWallet(new Money(price)).IsSuccess) return false;
        market.Withdraw(resource, 1);
        market.CreditTreasury(new Money(price));
        BehaviorDecisionSystem.NoteTrade(world, npc, market, resource, 1, price);
        if (resource.Id == world.EconomyRules.FoodResourceId) world.RecordResourceConsumed(resource, 1);
        v = v with { Market = v.Market + price };
        world.Ground!.Visits!.Earn(v.To, CityVisits.YearOf(world), market: price);
        return true;
    }

    /// <summary>A cama mais perto que o dinheiro da viagem paga: a estalagem com diária, senão um lugar na casa de uma família de lá: a
    /// menos apertada, depois a mais perto, uma pessoa por casa (no bairro cheio a casa cheia também aluga o canto); nulo sem cama.</summary>
    public static Bed? RoomFor(WorldState world, Npc npc, City city, CityVisit v)
    {
        long left = Left(npc, v);
        if (GuestLodging.Exists(world) && npc.Household is { } h && world.FindHousehold(h) is { } home
            && GuestLodging.FindRoom(world, npc, home.Location) is { } inn && inn.Building.City == city.Id && inn.Nightly <= left)
            return new Bed(inn.Cell, inn.Nightly, inn, null);
        long price = Math.Max(1, (MealPrice(world, city.Id) ?? 1) * world.StreetRules.CityVisits!.NightMeals);
        if (price > left) return null;
        Household? best = null;
        double least = double.MaxValue;
        var guests = world.Ground!.Visits!.Now;
        foreach (var family in world.Households)
        {
            if (family.City != city.Id || family.IsHomeless || family.IsEmpty || family.Dwelling is not { } dwelling) continue;
            if (Players.LifeOfferActs.DeciderOf(world, family) is not null) continue; // hospedar na casa de quem um jogador conduz é ordem dele
            if (world.FindNpc(family.Head) is not { IsAlive: true } || world.FindBuilding(dwelling) is not { } house || Fire.Fires.Uninhabitable(world, dwelling.Value)) continue;
            double crowd = Math.Max(1, (family.Members.Count + 1) / (world.StreetRules.CrowdPersonsPerFloor * Math.Max(1, DwellingCapacity.CrowdUnits(world, house))));
            if (crowd > least || crowd == least && Distance(family.Location, npc.CurrentLocation) >= Distance(best!.Location, npc.CurrentLocation)) continue;
            if (guests.Exists(g => g.Npc != npc.Id.Value && g.Phase == VisitPhase.There && g.X == family.Location.X && g.Y == family.Location.Y)) continue;
            (best, least) = (family, crowd);
        }
        return best is null ? null : new Bed(best.Location, price, null, world.FindNpc(best.Head));
    }

    public static bool PayBed(WorldState world, Npc npc, Bed bed, ref CityVisit v, long now)
    {
        if (bed.Inn is { } inn) { if (!GuestLodging.TryCharge(world, npc, inn)) return false; }
        else if (!npc.TryDebitWallet(new Money(bed.Price)).IsSuccess) return false;
        else bed.Host!.CreditWallet(new Money(bed.Price));
        v = v with { Lodging = v.Lodging + bed.Price, Nights = v.Nights + 1, BedUntil = now + world.Calendar.HoursPerDay * 2 / 3 };
        world.Ground!.Visits!.Earn(v.To, CityVisits.YearOf(world), nights: 1, lodging: bed.Price);
        return true;
    }
}
