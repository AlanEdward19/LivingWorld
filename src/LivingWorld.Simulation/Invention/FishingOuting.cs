using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Invention;

/// <summary>Quem pesca pela casa neste mês (#176): a beira d'água, as horas que ainda pode dar, o dia da última saída e as horas daquele
/// dia, e as horas de pesca da vida.</summary>
public readonly record struct Fisher(long NpcId, long HouseholdId, int X, int Y, int HoursLeft, long Day, int HoursToday, long HoursEver);

/// <summary>A pescaria como ida de verdade (#176, com <see cref="Domain.Invention.CargoRules.FishResourceId"/>): no mês a casa com uma peça
/// que funciona escolhe quem pesca (<see cref="Fishing.Month"/>); na hora livre, de dia e com tempo bom, a pessoa vai à beira d'água com a
/// peça, passa ali as horas (são ação dela: não conversa, não ajuda na obra, não descansa), tira o que a peça, a água e a sorte dão e
/// volta com o peixe na carga. O peixe se come antes do grão, estraga por dia e o que a casa não come hoje se vende aos vizinhos.</summary>
public static class FishingOuting
{
    public static bool On(WorldState world) => world.InventionRules?.Cargo is { FishResourceId: > 0 };

    private static ResourceType Fish(WorldState world) => new(world.InventionRules!.Cargo!.FishResourceId);

    /// <summary>As horas de hoje da pessoa: quem tem emprego pesca depois do turno.</summary>
    private static int FreeToday(WorldState world, Npc npc) =>
        npc.Employer is null ? world.InventionRules!.FreeHoursIdle : world.InventionRules!.FreeHoursEmployed;

    private static int SpentToday(WorldState world, in Fisher f) =>
        f.Day == world.CurrentDate.TotalHours / world.Calendar.HoursPerDay ? f.HoursToday : 0;

    /// <summary>A pessoa vai pescar nos dias dela do mês: as horas do mês são as de <c>FishingDaysPerMonth</c> dias livres.</summary>
    internal static void Assign(WorldState world, Npc npc, Household home)
    {
        var rules = world.InventionRules!;
        if (NaturalWaterSystem.NearestWater(world, home.Location, rules.WaterObservationRadius * 2) is not { } shore) return;
        int at = world.Invention!.FisherIndex(npc.Id.Value);
        long ever = at >= 0 ? world.Invention.Fishers![at].HoursEver : 0;
        world.Invention.PutFisher(new Fisher(npc.Id.Value, home.Id.Value, shore.Cell.X, shore.Cell.Y,
            FreeToday(world, npc) * rules.FishingDaysPerMonth, -1, 0, ever));
    }

    /// <summary>Agora é hora de pescar para esta pessoa.</summary>
    internal static bool GoingNow(WorldState world, Npc npc)
    {
        if (world.Invention?.Fishers is not { Count: > 0 } list) return false;
        int i = world.Invention.FisherIndex(npc.Id.Value);
        if (i < 0) return false;
        var f = list[i];
        if (f.HoursLeft <= 0 || npc.Household is not { } h || h.Value != f.HouseholdId || SpentToday(world, f) >= FreeToday(world, npc)) return false;
        int hpd = world.Calendar.HoursPerDay, hour = world.CurrentDate.Hour;
        if (hour >= world.StreetRules.BuildDaylightEndHour || hour < (npc.Employer is null ? hpd / 4 : hpd / 2)) return false;
        long now = world.CurrentDate.TotalHours;
        if (npc.HungerAt(now) < world.StreetRules.HelperNeedFloor || npc.ThirstAt(now) < world.StreetRules.HelperNeedFloor) return false;
        if (world.FindHousehold(h) is not { IsHomeless: false } home
            || world.EconomyRules.FoodIn(home.Stock) >= (long)home.Members.Count * world.Calendar.DaysPerMonth
            || WaterFetch.HomeNeedsWater(world, npc) || !WeatherNow.OutdoorWorkable(world, new CellCoord(f.X, f.Y))) return false;
        if (Gear.IsHome(world, npc, home) && !HasCraft(world, npc, f.HouseholdId, atHome: true)) return false; // alguém da casa está com a peça
        if (npc.Employer is null) return true;
        var profession = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
        return Careers.CareerRoutine.Now(world, npc, world.ActionCatalog, profession, world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)))
            is not (Domain.Behavior.ActionType.Work or Domain.Behavior.ActionType.Sleep);
    }

    private static bool HasCraft(WorldState world, Npc npc, long house, bool atHome) =>
        world.Invention!.GearFor(npc.Id.Value, house, world.InventionRules!, 0, atHome).ItemId != 0;

    /// <summary>Para onde vai quem pesca agora: a beira d'água ou, sem a peça na mão e longe de casa, a casa primeiro.</summary>
    internal static CellCoord? ShoreNow(WorldState world, Npc npc)
    {
        if (!GoingNow(world, npc) || world.FindHousehold(npc.Household!.Value) is not { } home) return null;
        return Gear.IsHome(world, npc, home) || HasCraft(world, npc, home.Id.Value, atHome: false) ? ShoreOf(world, npc) : home.Location;
    }

    private static CellCoord? ShoreOf(WorldState world, Npc npc)
    {
        if (world.Invention?.Fishers is not { Count: > 0 } list) return null;
        int i = world.Invention.FisherIndex(npc.Id.Value);
        return i < 0 ? null : new CellCoord(list[i].X, list[i].Y);
    }

    /// <summary>Está na beira d'água dela, na ação de pescar (quem tem oficina na mesma célula e está no turno não está pescando).</summary>
    internal static bool AtShore(WorldState world, Npc npc) => npc.CurrentAction == Domain.Behavior.ActionType.Work
        && ShoreOf(world, npc) is { } shore && shore == npc.CurrentLocation
        && !(npc.Employer is { } e && world.FindWorkplace(e)?.Location == shore)
        && Cities.Streets.SiteWork.WorkOf(world, npc) is null;

    /// <summary>Quanto dura a pescaria de hoje (h): o que resta das horas livres; nulo se não está pescando.</summary>
    internal static long? HoursFor(WorldState world, Npc npc)
    {
        if (!AtShore(world, npc)) return null;
        var f = world.Invention!.Fishers![world.Invention.FisherIndex(npc.Id.Value)];
        return Math.Max(1, FreeToday(world, npc) - SpentToday(world, f));
    }

    /// <summary>O fim (ou a interrupção) da pescaria: as horas ficam registradas na pessoa e o peixe vai na carga dela.</summary>
    internal static void Clock(WorldState world, TickContext ctx, Npc npc, long startedAt, long now)
    {
        int hours = (int)Math.Min(now - startedAt, world.Calendar.HoursPerDay);
        if (hours <= 0) return;
        var ledger = world.Invention!;
        var f = ledger.Fishers![ledger.FisherIndex(npc.Id.Value)];
        ledger.PutFisher(f with
        {
            HoursLeft = Math.Max(0, f.HoursLeft - hours),
            Day = now / world.Calendar.HoursPerDay,
            HoursToday = SpentToday(world, f) + hours,
            HoursEver = f.HoursEver + hours,
        });
        world.InventionTally.FishingHours += hours;

        var rules = world.InventionRules!;
        var craft = Gear.CraftOf(world, npc, f.HouseholdId);
        if (craft.SpeedMmS <= 0) return; // sem a peça à mão, a tarde passou e nada veio
        int unitG = rules.UnitGramsOf(Fish(world).Id);
        double skilled = Population.Trades.TradeWork.Output(world, npc, Domain.Population.Trades.TradeActivity.Fishing); // #96: quem sabe tira mais
        double grams = Math.Min(Fishing.GramsPerHour(world, npc.City, craft) * skilled * hours * (0.75 + 0.5 * ctx.DrawFor("fishing-luck", unchecked(npc.Id.Value * 1_000_003L + now))),
            Math.Max(0, craft.PayloadG - ledger.CarriedGrams(npc.Id.Value, rules)));
        if (grams > 0) NotePractice(world, npc, f, hours, now); // antes do sorteio da ração inteira: a mesma tarde não pode valer num dia e no outro não
        long units = CropSystem.RoundStochastic(grams / unitG, ctx, "fishing-catch", npc.Id.Value, now);
        units = Math.Min(units, Fishing.Take(world, npc.City, units * unitG) / unitG);
        if (units <= 0) return;
        ledger.Carry(npc.Id.Value, Fish(world).Id, (int)units);
        world.RecordResourceProduced(Fish(world), units);
        world.InventionTally.FishGrams += units * unitG;
        world.InventionTally.FishFoodUnits += units;
    }

    /// <summary>#96: a pescaria com a peça na mão e peixe na água é prática de pesca, mesmo no dia em que nada mordeu. A ida e a volta
    /// (uma vez no dia) também são a jornada de quem vive da água, mas andar não ensina a pescar.</summary>
    private static void NotePractice(WorldState world, Npc npc, in Fisher before, int hours, long now)
    {
        if (world.EmergentTradeRules is null) return;
        long walked = 0;
        if (before.Day != now / world.Calendar.HoursPerDay && world.FindHousehold(new HouseholdId(before.HouseholdId)) is { IsHomeless: false } home)
            walked = (long)Math.Round(2 * Emergence.Mobility.TravelMs(world, npc, home.Location, new CellCoord(before.X, before.Y), 1.0, sheltered: true) / (double)WorldMillis.PerHour);
        Population.Trades.TradeWork.Note(world, npc, Domain.Population.Trades.TradeActivity.Fishing, hours, Math.Min(walked, world.Calendar.HoursPerDay - hours));
    }

    /// <summary>Quem leva peixe e já não pesca volta para casa com ele antes do que não é urgente.</summary>
    internal static CellCoord? HomewardOf(WorldState world, Npc npc)
    {
        if (world.Invention is not { Carried.Count: > 0 } ledger || !On(world) || ledger.CarriedQuantity(npc.Id.Value, Fish(world).Id) <= 0) return null;
        if (npc.Household is not { } h || world.FindHousehold(h) is not { IsHomeless: false } home || Gear.IsHome(world, npc, home) || GoingNow(world, npc)) return null;
        return home.Location;
    }

    /// <summary>O fim do dia do peixe em casa: o que a casa não come até amanhã se oferece aos vizinhos e do resto uma parte estraga.</summary>
    internal static void Day(WorldState world, TickContext ctx)
    {
        if (!On(world)) return;
        var fish = Fish(world);
        List<Household>? with = null;
        foreach (var home in world.Households)
            if (home.Stock.GetValueOrDefault(fish) > 0) (with ??= []).Add(home);
        if (with is null) return;
        with.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        double rate = world.EconomyRules.SpoilagePerDayByResource.GetValueOrDefault(fish.Id);
        foreach (var home in with)
        {
            Sell(world, home, fish);
            long left = home.Stock.GetValueOrDefault(fish);
            long spoiled = Math.Min(left, CropSystem.RoundStochastic(left * rate, ctx, "fish-spoilage", home.Id.Value, ctx.CurrentTick));
            if (spoiled <= 0 || !home.Withdraw(fish, spoiled).IsSuccess) continue;
            world.InventionTally.FishSpoiled += spoiled;
            ctx.LogEvent(LivingWorld.Domain.History.WorldEventKind.ResourceLost, $"{home.Id.Value}|{fish.Id}|{spoiled}", sourceSystem: "ProductionSystem");
        }
    }

    /// <summary>O preço de uma ração de peixe na cidade: o da ração de grão pelo valor do cenário (<c>FishValuePm</c>), até o dobro com a
    /// água vazia de peixe.</summary>
    public static long PriceIn(WorldState world, CityId city)
    {
        double scarcity = 2 - Fishing.Fullness(world, city);
        return Math.Max(1, (long)Math.Round(Crime.Theft.PriceOf(world, city, world.EconomyRules.FoodResourceId)
            * (world.InventionRules!.Cargo!.FishValuePm / 1000.0) * scarcity, MidpointRounding.AwayFromZero));
    }

    private static void Sell(WorldState world, Household home, ResourceType fish)
    {
        long spare = home.Stock.GetValueOrDefault(fish) - home.Members.Count;
        if (spare <= 0 || Grown(world, home, 0) is not { } seller) return;
        long price = PriceIn(world, home.City);
        int reach = world.InventionRules!.Cargo!.FishSaleRadiusCells;
        var near = new List<(long Days, long Id, Household Home)>();
        foreach (var other in world.Households)
        {
            if (other.Id == home.Id || other.City != home.City || other.IsHomeless || other.Members.Count == 0 || other.Stock.GetValueOrDefault(fish) >= other.Members.Count
                || Math.Abs(other.Location.X - home.Location.X) > reach || Math.Abs(other.Location.Y - home.Location.Y) > reach) continue;
            near.Add((world.EconomyRules.FoodIn(other.Stock) / other.Members.Count, other.Id.Value, other));
        }
        near.Sort((a, b) => a.Days != b.Days ? a.Days.CompareTo(b.Days) : a.Id.CompareTo(b.Id)); // quem tem menos comida em casa primeiro
        foreach (var (_, _, other) in near)
        {
            if ((Grown(world, other, price, free: true) ?? Grown(world, other, price)) is not { } buyer) continue;
            long units = Math.Min(Math.Min(spare, other.Members.Count - other.Stock.GetValueOrDefault(fish)), buyer.Wallet.Amount / price);
            if (buyer.ControllerId is not null) // #1088: a carteira de quem um jogador conduz só abre se ele quiser: o vizinho oferece
            {
                if (units > 0) LivingWorld.Simulation.Players.LifeOfferActs.AskFish(world, buyer, seller, units, units * price);
                continue;
            }
            if (units <= 0 || !buyer.TryDebitWallet(new Money(units * price)).IsSuccess) continue;
            seller.CreditWallet(new Money(units * price));
            home.Withdraw(fish, units);
            other.Deposit(fish, units);
            world.InventionTally.FishSold += units;
            world.InventionTally.FishCoins += units * price;
            if ((spare -= units) <= 0) return;
        }
    }

    /// <summary>#1088: o peixe que o vizinho ofereceu e o jogador aceitou, pelo preço dito; o motivo, se já não dá.</summary>
    internal static string? BuyOffered(WorldState world, Npc buyer, Npc seller, long units, long cost)
    {
        var fish = new ResourceType(world.InventionRules!.Cargo!.FishResourceId);
        if (buyer.Household is not { } to || world.FindHousehold(to) is not { } home || seller.Household is not { } from || world.FindHousehold(from) is not { } theirs
            || theirs.Stock.GetValueOrDefault(fish) < units) return "o vizinho já não tem o peixe";
        if (!buyer.TryDebitWallet(new Money(cost)).IsSuccess) return $"faltam moedas: custa {cost}";
        seller.CreditWallet(new Money(cost));
        theirs.Withdraw(fish, units);
        home.Deposit(fish, units);
        world.InventionTally.FishSold += units;
        world.InventionTally.FishCoins += cost;
        return null;
    }

    /// <summary>O crescido da casa com mais moeda (empate no menor id), com pelo menos <paramref name="coins"/>.</summary>
    private static Npc? Grown(WorldState world, Household home, long coins, bool free = false)
    {
        Npc? best = null;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true } npc && npc.Wallet.Amount >= coins && !(free && npc.ControllerId is not null)
                && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) is LifeStage.Adult or LifeStage.Elder
                && (best is null || npc.Wallet.Amount > best.Wallet.Amount || (npc.Wallet.Amount == best.Wallet.Amount && npc.Id.Value < best.Id.Value)))
                best = npc;
        return best;
    }
}
