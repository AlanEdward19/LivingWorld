using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Hearth;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Hearth;

/// <summary>Leitura da casa aquecida (#189): o que a morte, o contágio, o trabalho, o sono e a projeção perguntam ao fogo, à roupa e à
/// luz. Uma consulta à linha da casa ou da pessoa; com a regra desligada, respostas neutras.</summary>
public static class HearthNow
{
    internal static HouseHearth? HouseOf(WorldState world, Npc npc) =>
        world.Hearth is { } ledger && npc.Household is { } h ? ledger.House(h.Value) : null;

    /// <summary>Os graus que a roupa de inverno da pessoa segura hoje (o tanto que ainda presta); 0 sem roupa ou com a regra desligada.</summary>
    public static double GarmentC(WorldState world, NpcId npc) =>
        world.HearthRules is { } rules && world.Hearth!.GarmentOf(npc.Value) is { } g ? rules.GarmentWarmthC * g.Condition / 10_000.0 : 0;

    /// <summary>O frio sentido dentro de casa: os graus abaixo do conforto menos a parte que a roupa segura.</summary>
    private static double FeltIndoorC(WorldState world, Npc npc, int chillCenti) =>
        chillCenti <= 0 ? 0 : Math.Max(0, chillCenti / 100.0 - GarmentC(world, npc.Id) * world.HearthRules!.GarmentIndoorShare);

    internal static double FeltTodayC(WorldState world, Npc npc, HouseHearth house) => FeltIndoorC(world, npc, house.ChillCenti);

    /// <summary>Multiplicador do risco de morte do mês pelo frio dentro de casa no mês que passou (1 na casa aquecida): a criança de
    /// colo e o velho sentem mais.</summary>
    public static double ColdHazard(WorldState world, Npc npc, double ageYears)
    {
        if (HouseOf(world, npc) is not { LastChillCenti: > 0 } house) return 1;
        var rules = world.HearthRules!;
        double felt = FeltIndoorC(world, npc, house.LastChillCenti);
        return 1 + felt * (ageYears < 1 || ageYears >= 60 ? rules.ColdHazardPerC : rules.ColdHazardPerCOthers);
    }

    /// <summary>Quanto a doença que o frio favorece passa mais dentro desta casa hoje (1 na casa aquecida).</summary>
    public static double ContagionFactor(WorldState world, Household household) =>
        world.Hearth?.House(household.Id.Value) is { ChillCenti: > 0 } house ? 1 + world.HearthRules!.ContagionPerC * house.ChillCenti / 100.0 : 1;

    /// <summary>A chance de a pessoa faltar ao trabalho ao ar livre hoje pelo frio (com a roupa que tem). 0 em lugar fechado, com calor
    /// bastante ou com a regra desligada.</summary>
    public static double OutdoorLoss(WorldState world, Npc npc)
    {
        if (world.HearthRules is not { OutdoorLostPerC: > 0 } rules || npc.Employer is not { } employer
            || world.FindWorkplace(employer) is not { } workplace || !Contains(rules.OutdoorLocationTypeIds, workplace.LocationType.Id)) return 0;
        return ColdLoss(world, rules, npc, workplace.Location);
    }

    /// <summary>#189, #167: não vai ao trabalho hoje quem foi à mata, atrás de lenha ou de caça, nem (um sorteio por pessoa e dia) quem trabalha ao ar livre num dia
    /// frio demais para a roupa que tem.</summary>
    internal static bool KeptFromWork(WorldState world, Npc npc, long day) =>
        world.Wildlife?.OutToday(npc.Id.Value, day) == true
        || world.HearthOn && (GathersToday(world, npc, day) || OutdoorLoss(world, npc) is > 0 and var loss && ColdDraw(world, npc, day) < loss);

    /// <summary>O sorteio do dia da pessoa contra o frio: um só, para o trabalho e para a festa.</summary>
    private static double ColdDraw(WorldState world, Npc npc, long day) => world.Rng.DrawFor("cold-workday", unchecked(npc.Id.Value * 1_000_003L + day));

    /// <summary>#149: na folga fria demais para a roupa que tem, a pessoa não vai passar o dia no largo, na feira ou na festa: fica junto do fogo. É o mesmo sorteio do
    /// trabalho ao ar livre. O casamento e o velório a tiram de casa assim mesmo; no dia de serviço a conversa do fim da tarde é curta e segue como era.</summary>
    internal static bool TooColdToGoOut(WorldState world, Npc npc)
    {
        long day = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay;
        if (world.HearthRules is not { OutdoorLostPerC: > 0 } rules || !LivingWorld.Simulation.Behavior.Needs.SocialDays.FreeToday(world, npc, day)
            || ColdLoss(world, rules, npc, npc.CurrentLocation) is not (> 0 and var loss)) return false;
        return ColdDraw(world, npc, day) < loss
            && LivingWorld.Simulation.Behavior.Needs.Customs.PlaceNow(world, npc) is null;
    }

    private static double ColdLoss(WorldState world, HearthRules rules, Npc npc, CellCoord where)
    {
        if (WeatherNow.RowAt(world, where) is not { } row) return 0;
        double feels = WeatherNow.ApparentC(row.MeanCenti / 100.0, row);
        if (feels >= rules.OutdoorBelowC) return 0;
        return Math.Clamp((rules.OutdoorBelowC - feels - GarmentC(world, npc.Id)) * rules.OutdoorLostPerC, 0, 1);
    }

    private static bool Contains(IReadOnlyList<int> ids, int id)
    {
        for (int i = 0; i < ids.Count; i++) if (ids[i] == id) return true;
        return false;
    }

    /// <summary>A pessoa foi à mata catar lenha hoje (o dia de trabalho dela é esse).</summary>
    public static bool GathersToday(WorldState world, Npc npc, long day) =>
        HouseOf(world, npc) is { } house && house.GatherDay == day && house.Gatherer == npc.Id.Value;

    /// <summary>#149: a pessoa está na mata agora, atrás de lenha ou de caça: enquanto é dia, nem a festa nem o largo a chamam. O casamento e o velório, sim.</summary>
    internal static bool Afield(WorldState world, Npc npc)
    {
        if (!world.HearthOn && world.Wildlife is null) return false;
        long day = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay;
        return ((world.HearthOn && GathersToday(world, npc, day)) || world.Wildlife?.OutToday(npc.Id.Value, day) == true)
            && LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.IsDaylight(world) && LivingWorld.Simulation.Behavior.Needs.Customs.PlaceNow(world, npc) is null;
    }

    /// <summary>A luz que a casa da pessoa tem à noite: 0 candeia (ou regra desligada, ou sem casa), 1 só o fogo, 2 nada.</summary>
    /// <param name="known">A linha da casa dela, se já foi achada (a linha da casa é a mesma enquanto a casa existe).</param>
    internal static int Darkness(WorldState world, Npc npc, HouseHearth? known) =>
        !world.HearthOn || (known ?? HouseOf(world, npc)) is not { LampOn: false } house ? 0 : house.BurnedMilli > 0 ? 1 : 2;

    /// <summary>A casa está com o fogo aceso hoje (a fumaça da chaminé).</summary>
    public static bool Heated(WorldState world, HouseholdId household) => world.Hearth?.House(household.Value) is { BurnedMilli: > 0 };

    /// <summary>A casa acende a candeia nestas noites: elas são compridas e há com que (#1338).</summary>
    internal static bool LampBurns(WorldState world, Household household) =>
        world.Hearth?.House(household.Id.Value) is { LampOn: true } && HearthSystem.LampMilliPerNight(world, world.HearthRules!) > 0;

    /// <summary>A casa tem com que se alumiar à noite: candeia ou fogo. Com a regra desligada, sempre.</summary>
    public static bool HasLight(WorldState world, HouseholdId household) =>
        world.Hearth is not { } ledger || ledger.House(household.Value) is not { } house || house.LampOn || house.BurnedMilli > 0;

    /// <summary>Alguma das casas do prédio tem com que se alumiar (<see cref="HasLight"/>).</summary>
    public static bool AnyLight(WorldState world, IReadOnlyList<Household> homes)
    {
        for (int i = 0; i < homes.Count; i++)
            if (HasLight(world, homes[i].Id)) return true;
        return false;
    }

    /// <summary>O recurso é lenha, fibra ou luz da casa (não é comida nem mercadoria da despensa).</summary>
    public static bool IsHearthResource(WorldState world, int resourceId) =>
        world.HearthRules is { } rules && (resourceId == rules.FuelResourceId || resourceId == rules.FibreResourceId || resourceId == rules.LampResourceId);

    /// <summary>Unidades no estoque da casa: lenha e luz (0 com a regra desligada).</summary>
    public static (long Firewood, long Lamp) StockOf(WorldState world, Household household) =>
        world.HearthRules is { } rules
            ? (household.Stock.GetValueOrDefault(new LivingWorld.Domain.Geography.ResourceType(rules.FuelResourceId)),
               household.Stock.GetValueOrDefault(new LivingWorld.Domain.Geography.ResourceType(rules.LampResourceId)))
            : (0, 0);
}
