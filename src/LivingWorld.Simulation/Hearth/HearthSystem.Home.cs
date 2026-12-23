using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Hearth;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Hearth;

// Parte de HearthSystem — a candeia da casa e a roupa de inverno que ela mesma fia, tece e cose.
public sealed partial class HearthSystem
{
    /// <summary>O que a candeia da casa gasta numa noite de hoje (milésimos de unidade; 1 unidade = 1 kg): do pôr do sol até a hora em que
    /// a casa costuma apagar. A noite de verão quase não gasta.</summary>
    internal static int LampMilliPerNight(WorldState world, HearthRules rules)
    {
        double sunset = world.Weather is { Day: >= 0 } w ? 12 + w.DaylightMinutes / 120.0 : 18;
        return (int)Math.Round(Math.Max(0, rules.LampUntilHour - sunset) * rules.LampGramsPerHour);
    }

    /// <summary>A casa tem comida (despensa e moeda) para os dias que põe antes de comprar luz e fibra.</summary>
    private static long ComfortMoney(WorldState world, HearthRules rules, CityShops shop, in HouseView view, Household household)
    {
        long cash = 0; // a moeda de agora: a lenha do dia já saiu dela
        var members = household.Members; // por índice: sem enumerador alocado
        for (int i = 0; i < members.Count; i++)
            if (world.FindNpc(members[i]) is { IsAlive: true, ControlMode: null } npc
                && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != LivingWorld.Domain.Population.Body.LifeStage.Child) cash += npc.Wallet.Amount;
        double missing = Math.Max(0, view.FoodPerDay * rules.ComfortsAfterFoodDays - view.Pantry);
        return cash - (long)Math.Ceiling(missing * FoodPrice(world, shop));
    }

    private static long BuyComfort(WorldState world, HearthRules rules, Household household, CityShops shop, List<Workplace> sellers, int resourceId, long wanted, in HouseView view)
    {
        var resource = new ResourceType(resourceId);
        long bought = 0;
        for (int i = 0; i < sellers.Count && bought < wanted; i++)
        {
            long here = sellers[i].Stock.GetValueOrDefault(resource);
            if (here <= 0 || !sellers[i].Prices.TryGetValue(resource, out long price) || price <= 0) continue;
            long take = Math.Min(Math.Min(here, wanted - bought), ComfortMoney(world, rules, shop, view, household) / price);
            if (take > 0) bought += Pay(world, household, sellers[i], resource, take, price);
        }
        return bought;
    }

    private static void KeepLight(WorldState world, TickContext ctx, HearthRules rules, Household household, HouseHearth house, CityWoods woods, CityShops? shop, in HouseView view, int perNight)
    {
        if (perNight <= 0) { house.LampOn = true; return; } // noite curta: ninguém precisa de candeia
        var lamp = new ResourceType(rules.LampResourceId);
        long target = Math.Max(1, (long)Math.Ceiling(perNight * rules.LampStoreDays / 1000.0));
        long stock = household.Stock.GetValueOrDefault(lamp);
        if (stock * 2 < target)
        {
            if (shop is not null && shop.Lamp.Count > 0) stock += BuyComfort(world, rules, household, shop, shop.Lamp, rules.LampResourceId, target - stock, view);
            woods.LampOrderUnits += Math.Max(0, target - stock);
        }
        if (house.LampMilli < perNight && household.Withdraw(lamp, 1).IsSuccess)
        {
            house.LampMilli += 1000;
            world.RecordResourceConsumed(lamp, 1);
        }
        house.LampOn = house.LampMilli >= perNight;
        if (house.LampOn) house.LampMilli -= perNight;
    }

    /// <summary>A roupa de inverno gasta-se com o uso nos dias de frio; a casa compra fibra para quem não tem (ou tem uma que já não presta)
    /// e alguém dela fia, tece e cose nas horas de luz que sobram. Quem primeiro ganha é o mais novo e o mais velho.</summary>
    private static void KeepClothed(WorldState world, TickContext ctx, HearthRules rules, HearthLedger ledger, Household household, HouseHearth house,
        CityWoods woods, CityShops? shop, in HouseView view, long day)
    {
        bool cold = house.NeedMilli > 0;
        int wear = cold ? (int)Math.Round((10_000 - rules.GarmentWornOutPm * 10) / (rules.GarmentWinters * world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear / 2.0)) : 0;
        Npc? next = null;
        double nextNeed = -1;
        int lacking = 0;
        var members = household.Members;
        for (int i = 0; i < members.Count; i++)
        {
            if (world.FindNpc(members[i]) is not { IsAlive: true } npc) continue;
            var garment = ledger.GarmentOf(npc.Id.Value);
            if (garment is not null)
            {
                garment.Condition = Math.Max(0, garment.Condition - wear);
                if (garment.Condition > rules.GarmentWornOutPm * 10) continue;
            }
            int age = npc.AgeYears(world.CurrentDate);
            if (age < rules.GarmentMinAgeYears) continue;
            lacking++;
            double urgency = Math.Abs(age - 30) + (garment is null ? 100 : 0); // sem nada antes de puída; depois os extremos da idade
            if (urgency > nextNeed) { next = npc; nextNeed = urgency; }
        }
        if (next is null || view.Keeper is null) return;

        var fibre = new ResourceType(rules.FibreResourceId);
        long have = household.Stock.GetValueOrDefault(fibre);
        if (house.SewnCentiHours == 0 && have < rules.FibrePerGarment)
        {
            long wanted = rules.FibrePerGarment - have;
            woods.FibreOrderUnits += lacking * rules.FibrePerGarment;
            if (shop is not null && shop.Fibre.Count > 0) have += BuyComfort(world, rules, household, shop, shop.Fibre, rules.FibreResourceId, wanted, view);
            if (have < rules.FibrePerGarment) return;
        }
        if (house.SewnCentiHours == 0)
        {
            if (!household.Withdraw(fibre, rules.FibrePerGarment).IsSuccess) return;
            world.RecordResourceConsumed(fibre, rules.FibrePerGarment);
        }
        // o serão precisa de luz: à luz do fogo rende metade, no escuro nada
        double hours = rules.SewHoursPerEvening * (house.LampOn ? 1 : house.BurnedMilli > 0 ? 0.5 : 0);
        house.SewnCentiHours += Math.Max(1, (int)Math.Round(hours * 100));
        if (house.SewnCentiHours < rules.GarmentWorkHours * 100) return;
        house.SewnCentiHours = 0;
        ledger.Dress(new WinterGarment { Npc = next.Id.Value, Material = rules.FibreResourceId, Maker = view.Keeper.Id.Value, MadeDay = day });
        ctx.LogEvent(WorldEventKind.WinterGarmentMade, $"{view.Keeper.Id.Value}|{next.Id.Value}|{rules.FibreResourceId}", sourceSystem: SystemName);
    }

    /// <summary>A roupa de quem morreu fica com quem é da casa e não tem (ou tem uma pior); sem casa, vai com ele.</summary>
    private static void PassOnClothes(WorldState world, HearthLedger ledger)
    {
        List<WinterGarment>? left = null;
        foreach (var garment in ledger.Garments)
            if (world.FindNpc(new NpcId(garment.Npc)) is not { IsAlive: true }) (left ??= []).Add(garment);
        if (left is null) return;
        ledger.RemoveGarments(g => left.Contains(g));
        int minAge = world.HearthRules!.GarmentMinAgeYears;
        foreach (var garment in left)
        {
            if (world.FindNpc(new NpcId(garment.Npc))?.Household is not { } home || world.FindHousehold(home) is not { } household) continue;
            Npc? heir = null;
            int worst = garment.Condition;
            foreach (var id in household.Members)
            {
                if (world.FindNpc(id) is not { IsAlive: true } npc || npc.AgeYears(world.CurrentDate) < minAge) continue;
                int now = ledger.GarmentOf(id.Value)?.Condition ?? -1;
                if (now < worst) { worst = now; heir = npc; }
            }
            if (heir is null) continue;
            garment.Npc = heir.Id.Value;
            ledger.Dress(garment);
        }
    }
}
