using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Hearth;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Hearth;

/// <summary>A casa aquecida (#189), <c>Daily</c> depois do tempo do dia: a mata cresce; cada casa vê o frio lá fora, decide se compra
/// lenha ou guarda a moeda para a comida, manda alguém catar se não tem, queima o que o frio pede (ou o que dá) e fica com os graus que
/// faltam; acende ou não a candeia; fia e cose a roupa de inverno de quem não tem. No dia 1º fecha o frio do mês, que a tábua de morte
/// lê. Um passe por casa e por dia; nada por hora. Sem a regra, não faz nada.</summary>
[LivingCapability("HEARTH", Events = [WorldEventKind.HouseWentCold, WorldEventKind.WinterGarmentMade],
    Consumers = ["population.mortality", "health.outbreak", "behavior.decision", "economy.market-pricing", "economy.labor", "visual.buildings"])]
[RunsAfter(typeof(WeatherSystem))]
public sealed partial class HearthSystem : ISimulationSystem
{
    public const string SystemName = "hearth";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.HearthRules is not { } rules || world.Hearth is not { } ledger) return;
        long day = ctx.CurrentTick / world.Calendar.HoursPerDay;
        if (ledger.Day == day) return;
        bool newMonth = ledger.Day >= 0 && world.CurrentDate.Day == 0;
        ledger.Day = day;

        RegrowWoods(world, rules, ledger);
        EnsurePrices(world, rules);
        var shops = ShopsByCity(world, rules);
        int lampPerNight = LampMilliPerNight(world, rules);
        foreach (var woods in ledger.Cities)
            woods.OrderUnits = woods.DailyNeedMilli = woods.LampOrderUnits = woods.FibreOrderUnits = 0;

        var hosts = HostsByRoof(world);
        PassOnClothes(world, ledger);
        ledger.RemoveHouses(row => world.FindHousehold(new HouseholdId(row.Household)) is not { LostHome: false });
        var households = world.Households;
        for (int i = 0; i < households.Count; i++)
        {
            var household = households[i];
            if (household.LostHome || household.Members.Count == 0) continue;
            var house = ledger.HouseOrNew(household.Id.Value);
            if (newMonth) CloseMonth(house);
            (house.Gatherer, house.GatherDay) = (0, -1); // a ida à mata era de ontem
            var woods = WoodsOf(world, rules, ledger, household.City);
            var shop = shops.GetValueOrDefault(household.City.Value);
            var view = Look(world, rules, household, day);
            var host = HostOf(world, ledger, hosts, household);
            KeepWarm(world, ctx, rules, ledger, household, house, woods, shop, view, day, host);
            KeepLight(world, ctx, rules, household, house, woods, shop, view, host is { LampOn: true } ? 0 : lampPerNight); // #1338: de favor, a luz da sala é a mesma
            KeepClothed(world, ctx, rules, ledger, household, house, woods, shop, view, day);
            FeelCold(world, ctx, rules, household, house, view);
        }
        CloseOrders(world, rules, ledger, shops);
    }

    /// <summary>#1338: quem acolhe em cada casa com gente de favor (a família mais antiga dali que não é de favor); nulo sem ninguém de favor.</summary>
    private static Dictionary<BuildingId, Household>? HostsByRoof(WorldState world)
    {
        if (world.Ground is not { Lodgers.Count: > 0 } ground || !world.StreetRules.LodgersShareTable) return null;
        var hosts = new Dictionary<BuildingId, Household>();
        var lodgers = ground.Lodgers.ToHashSet();
        foreach (var household in world.Households)
            if (!household.IsEmpty && household.Dwelling is { } roof && !lodgers.Contains(household.Id.Value)
                && (!hosts.TryGetValue(roof, out var known) || household.Id.Value < known.Id.Value)) hosts[roof] = household;
        return hosts;
    }

    /// <summary>A linha da casa que acolhe esta (a do dia, ou a da véspera se ela ainda não foi olhada hoje); nula para quem não mora de favor.</summary>
    private static HouseHearth? HostOf(WorldState world, HearthLedger ledger, Dictionary<BuildingId, Household>? hosts, Household household) =>
        hosts is not null && household.Dwelling is { } roof && hosts.TryGetValue(roof, out var host) && host != household && world.Ground!.Lodgers.Contains(household.Id.Value)
            ? ledger.House(host.Id.Value) : null;

    private static void CloseMonth(HouseHearth house)
    {
        house.LastChillCenti = house.MonthDays > 0 ? house.MonthChillCenti / house.MonthDays : 0;
        house.MonthChillCenti = house.MonthDays = 0;
    }

    // ---------- a mata

    /// <summary>A mata que a cidade alcança: os hectares da gente que a fundou, com a lenha em pé de anos de rebrota.</summary>
    internal static CityWoods WoodsOf(WorldState world, HearthRules rules, HearthLedger ledger, CityId city) =>
        ledger.City(city.Value) ?? NewWoods(world, rules, ledger, city);

    private static CityWoods NewWoods(WorldState world, HearthRules rules, HearthLedger ledger, CityId city)
    {
        long people = Math.Max(1, LivingWorld.Simulation.Cities.Queries.CityPopulationQuery.Population(world, city));
        double hectares = rules.WoodlandHaPerFounder * people;
        return ledger.AddCity(new CityWoods { City = city.Value, Hectares = hectares, StandingMilli = (long)(hectares * rules.WoodlandUnitsPerHaYear * rules.WoodlandStandingYears * 1000) });
    }

    private static void RegrowWoods(WorldState world, HearthRules rules, HearthLedger ledger)
    {
        double days = world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear;
        foreach (var woods in ledger.Cities)
        {
            double yearly = woods.Hectares * rules.WoodlandUnitsPerHaYear * 1000;
            long full = (long)(yearly * rules.WoodlandStandingYears);
            if (woods.StandingMilli < full) woods.StandingMilli = Math.Min(full, woods.StandingMilli + (long)(yearly / days));
        }
    }

    // ---------- o frio lá fora e o que ele pede

    /// <summary>Lenha (milésimos de unidade) que a casa queima num dia de média <paramref name="outsideC"/> para ficar no conforto:
    /// os graus que faltam × a casa × quem mora.</summary>
    public static int NeedMilli(WorldState world, HearthRules rules, Household household, double outsideC)
    {
        double degrees = rules.ComfortC - rules.PassiveC - outsideC;
        if (degrees <= 0) return 0;
        double cells = rules.ReferenceCells;
        if (household.Dwelling is { } dwelling && world.FindBuilding(dwelling)?.Shape is { } shape) cells = shape.Width * shape.Depth * shape.Floors;
        double size = 1 - rules.SizeWeight + rules.SizeWeight * Math.Min(3, cells / rules.ReferenceCells);
        double people = 1 - rules.ResidentWeight + rules.ResidentWeight * Math.Min(3, household.Members.Count / (double)rules.ReferenceResidents);
        return (int)Math.Round(degrees * rules.FuelMilliPerDegreeDay * size * people * Leaks(world, household));
    }

    /// <summary>#1338: a parte do frio de fora que entra: a casa de parede, telhado e fogão bem-feitos (#218) pede menos lenha, e sem fogo esfria menos.</summary>
    private static double Leaks(WorldState world, Household household) =>
        household.Dwelling is { } roof && world.FindBuilding(roof) is { Fabric: not null } house ? 1 - LivingWorld.Simulation.Cities.Crafts.BuildingCraft.Shelter(world, house) : 1;

    /// <summary>A lenha que o dia <paramref name="day"/> deve pedir pela estação (a climatologia do lugar; sem tempo, a temperatura de hoje).</summary>
    internal static int ExpectedNeedMilli(WorldState world, HearthRules rules, Household household, long day) =>
        NeedMilli(world, rules, household, SeasonC(world, household.Location, day));

    private static double SeasonC(WorldState world, CellCoord cell, long day)
    {
        var cal = world.Calendar;
        if (!world.WeatherOn) return WeatherNow.TemperatureAt(world, cell, world.CurrentDate.TotalHours);
        int daysInYear = cal.DaysPerMonth * cal.MonthsPerYear;
        return world.ClimateRules.Weather!.MeanTempAt(day % daysInYear + 0.5, cal.DaysPerMonth, cal.MonthsPerYear);
    }

    private static double TodayC(WorldState world, CellCoord cell) =>
        WeatherNow.RowAt(world, cell) is { } row ? row.MeanCenti / 100.0 : WeatherNow.TemperatureAt(world, cell, world.CurrentDate.TotalHours);

    // ---------- o que a casa tem e quem mora nela

    /// <summary>A casa neste dia: gente, moeda, despensa e o quanto o frio pesa nela.</summary>
    private readonly record struct HouseView(int Alive, double Frailty, long Cash, double FoodPerDay, long Pantry, Npc? Keeper, Npc? Idle, Npc? Worker);

    private static HouseView Look(WorldState world, HearthRules rules, Household household, long day)
    {
        int alive = 0;
        double frailty = 0;
        long cash = 0;
        Npc? keeper = null, idle = null, resting = null, worker = null, guest = null;
        var members = household.Members;
        for (int i = 0; i < members.Count; i++)
        {
            if (world.FindNpc(members[i]) is not { IsAlive: true } npc) continue;
            alive++;
            int age = npc.AgeYears(world.CurrentDate);
            frailty += age < 1 || age >= 60 ? rules.FrailWeight : 1;
            if (world.LifeStageRules.LifeStageOf(age) == LivingWorld.Domain.Population.Body.LifeStage.Child) continue;
            if (npc.ControlMode is not null || npc.ControlledAction is not null || world.IsHeld(npc.Id)) continue; // o corpo que o jogador conduz, ou o preso: a moeda e o dia não são da casa
            cash += npc.Wallet.Amount;
            if (keeper is null || npc.Id == household.Head) keeper = npc;
            if (world.LifeStageRules.LifeStageOf(age) != LivingWorld.Domain.Population.Body.LifeStage.Adult || npc.PregnantUntil is not null) continue;
            if (LivingWorld.Simulation.Cities.Visits.CityVisits.Of(world, npc.Id.Value) is not null) continue; // #204: de visita a outra cidade, não cata lenha para a casa
            if (LivingWorld.Simulation.Health.SickBehavior.IsBedridden(world, npc.Id) || LivingWorld.Simulation.Population.Family.HouseholdCare.IsDependent(world, npc.Id)) continue; // o acamado não vai à mata
            if (LivingWorld.Simulation.Behavior.Needs.Customs.Called(world, npc, day)) guest ??= npc; // #149: quem tem casamento ou velório hoje só vai à mata se não há mais ninguém
            else if (!LivingWorld.Simulation.Economy.Labor.Daily.DayWork.HasWork(world, npc)) idle ??= npc;
            else if (LivingWorld.Simulation.Behavior.Needs.SocialDays.FreeToday(world, npc, day)) resting ??= npc; // #149: na folga, quem trabalha tem o dia para a lenha da casa
            else worker ??= npc;
        }
        idle ??= resting;
        worker ??= guest;
        var ag = world.AgricultureRules;
        double perPerson = ag.Enabled ? ag.HandKeepPerYear / (double)(world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear) : 1;
        return new HouseView(alive, frailty, cash, Math.Max(0.1, alive * perPerson),
            household.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId)), keeper, idle, worker);
    }

    // ---------- o corpo

    /// <summary>Quem passa frio em casa gasta mais comida: a fome do dia cresce uma parte por grau sentido.</summary>
    private static void FeelCold(WorldState world, TickContext ctx, HearthRules rules, Household household, HouseHearth house, in HouseView view)
    {
        house.MonthChillCenti += house.ChillCenti;
        house.MonthDays++;
        if (house.ChillCenti <= 0 || rules.HungerPerC <= 0 || view.Alive == 0) return;
        double daily = world.NeedsRules.HungerDecayPerHour * world.Calendar.HoursPerDay;
        var members = household.Members;
        for (int i = 0; i < members.Count; i++)
        {
            if (world.FindNpc(members[i]) is not { IsAlive: true } npc) continue;
            double felt = HearthNow.FeltTodayC(world, npc, house);
            if (felt <= 0) continue;
            long extra = CropSystem.RoundStochastic(daily * rules.HungerPerC * felt, ctx, "hearth-hunger", npc.Id.Value, ctx.CurrentTick);
            if (extra > 0) npc.SetHunger((int)Math.Max(0, npc.HungerAt(ctx.CurrentTick) - extra), ctx.CurrentTick);
        }
    }
}
