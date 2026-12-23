using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>O que uma rodada anual do namoro já contou: terra e casas vagas por cidade, dote e vontade por pessoa. Só vale dentro
/// da rodada (nada casa nem muda de casa durante ela).</summary>
public sealed class MarriageRound
{
    internal Dictionary<CityId, int> Land { get; } = [];
    internal Dictionary<CityId, bool> VacantHouse { get; } = [];
    internal Dictionary<CityId, double> Barn { get; } = [];
    internal Dictionary<long, long> Dowry { get; } = [];
    internal Dictionary<CityId, double> TownSpare { get; } = [];
    internal Dictionary<long, double> Willingness { get; } = [];

    internal void Clear()
    {
        Land.Clear();
        VacantHouse.Clear();
        Barn.Clear();
        Dowry.Clear();
        TownSpare.Clear();
        Willingness.Clear();
    }
}

/// <summary>O costume do casamento posto em conta (#192, <see cref="MarriageCustom"/>): a idade usual, o gosto pela vida a dois, a
/// renda, a casa e o enxoval, e o dote que os pais põem. Quem não junta isso espera; quem nunca junta (ou nunca quer) fica solteiro.
/// Só lê o mundo, salvo <see cref="PayDowries"/>, que move moeda dos pais para o casal na data do casamento.</summary>
public static class MarriageMeans
{
    private const int WorkdayHours = 8;

    public static MarriageCustom? CustomOf(WorldState world, Npc npc) => world.FamilyRules.Marriage?.Of(npc.Culture.Id);

    /// <summary>Quanto da vontade de casar sobra a <paramref name="npc"/> pela idade que o costume espera e pelo gosto por companhia
    /// (1 = toda). O impulsivo repara menos na idade; a sociabilidade é o meio entre extroversão e agradabilidade.</summary>
    public static double Willingness(WorldState world, Npc npc, MarriageRound? round = null)
    {
        if (CustomOf(world, npc) is not { } custom) return 1;
        if (round is not null && round.Willingness.TryGetValue(npc.Id.Value, out double known)) return known;
        var now = world.CurrentDate;
        double adult = world.LifeStageRules.ChildMaxAge + 1;
        double usual = npc.Sex == Sex.Female ? custom.UsualAgeWomen : custom.UsualAgeMen;
        double age = (now.TotalHours - npc.BirthDate.TotalHours) / (double)now.Calendar.HoursPerYear;
        double ripe = usual <= adult ? 1 : Math.Clamp((age - adult) / (usual - adult), 0, 1);
        double early = ripe >= 1 ? 1
            : Math.Max(0, 1 - custom.AgeNormWeight * (1 - ripe) * (0.5 + HouseholdMeans.Prudence(world, npc, now.TotalHours)));
        double sociable = (npc.Personality.Extroversion + npc.Personality.Agreeableness) / 200.0;
        double company = 1 - custom.SingleLifeWeight * Math.Max(0, 1 - 2 * sociable);
        double lean = custom.LeanYearWeight <= 0 ? 1 : 1 - custom.LeanYearWeight * (1 - Barn(world, npc.City, round));
        double value = early * company * lean;
        if (round is not null) round.Willingness[npc.Id.Value] = value;
        return value;
    }

    /// <summary>O celeiro comum da cidade contra o que ela come até a colheita mais a reserva (0..1); 1 sem fazenda ou sem a regra.</summary>
    private static double Barn(WorldState world, CityId city, MarriageRound? round)
    {
        if (round is not null && round.Barn.TryGetValue(city, out double known)) return known;
        double cover = 1;
        foreach (var workplace in world.Workplaces)
            if (workplace.City == city && LivingWorld.Simulation.Economy.Market.MarketPricingSystem.BarnCover(world, workplace) is { } c)
            {
                cover = Math.Clamp(c, 0, 1);
                break;
            }
        if (round is not null) round.Barn[city] = cover;
        return cover;
    }

    /// <summary>O casal tem com que montar casa: renda, casa (dele, vaga na cidade, ou o custo da obra) e enxoval, contando o dote.</summary>
    public static bool CanSetUp(WorldState world, Npc a, Npc b, MarriageRound? round = null)
    {
        if (world.FamilyRules.Marriage is null || !world.EconomyRules.Enabled) return true;
        MarriageCustom ca = CustomOf(world, a)!, cb = CustomOf(world, b)!;
        bool settled = Holdings.HoldsOwnHome(world, a) || Holdings.HoldsOwnHome(world, b);
        if ((ca.Income || cb.Income) && a.Employer is null && b.Employer is null && !settled) return false;
        long need = Need(world, a, b, settled, round);
        long have = a.Wallet.Amount + b.Wallet.Amount;
        if (have >= need) return true;
        have += DowryOf(world, a, round) + DowryOf(world, b, round);
        return have >= need || have + TownDowryFor(world, a, b, round) >= need;
    }

    /// <summary>Moedas que o casal precisa para montar casa: o enxoval e, sem casa dele nem vaga na cidade, os dias de trabalho da obra
    /// e do material (<c>StreetRules.HouseHours</c>) ao jornal do mundo. O que um dos dois já chefia vem montado.</summary>
    internal static long Need(WorldState world, Npc a, Npc b, bool settled, MarriageRound? round)
    {
        MarriageCustom ca = CustomOf(world, a)!, cb = CustomOf(world, b)!;
        if (settled) return 0;
        double setup = Math.Max(ca.SetupMonths, cb.SetupMonths) * 2 * HouseholdMeans.MonthlyCostPerPerson(world);
        if ((ca.OwnHome || cb.OwnHome) && world.StreetsOn && world.StreetRules.HouseIsWork && !HasVacantHouse(world, a.City, round))
            setup += (world.StreetRules.HouseHours + world.StreetRules.HouseGatherHours) / WorkdayHours * PavingDecision.DayWage(world);
        return (long)setup;
    }

    private static bool HasVacantHouse(WorldState world, CityId city, MarriageRound? round)
    {
        if (round is not null && round.VacantHouse.TryGetValue(city, out bool known)) return known;
        var tenants = DwellingCapacity.TenantsByBuilding(world);
        bool vacant = false;
        foreach (var b in world.Buildings)
            if (b.City == city && b.UnderWork is null && b.Position is not null && !tenants.ContainsKey(b.Id) && BuildWorks.IsHouseType(world, b.BuildingTypeId))
            {
                vacant = true;
                break;
            }
        if (round is not null) round.VacantHouse[city] = vacant;
        return vacant;
    }

    /// <summary>O dote que os pais vivos podem dar a <paramref name="child"/>: a parte do costume sobre o que cada um tem acima da
    /// reserva da casa dele.</summary>
    internal static long DowryOf(WorldState world, Npc child, MarriageRound? round = null)
    {
        if (round is not null && round.Dowry.TryGetValue(child.Id.Value, out long known)) return known;
        long sum = GiftOf(world, child, child.MotherId) + (child.FatherId == child.MotherId ? 0 : GiftOf(world, child, child.FatherId));
        if (round is not null) round.Dowry[child.Id.Value] = sum;
        return sum;
    }

    private static long GiftOf(WorldState world, Npc child, NpcId? parentId)
    {
        if (CustomOf(world, child) is not { DowryShare: > 0 } custom || parentId is not { } id || id == child.Id
            || world.FindNpc(id) is not { IsAlive: true } parent) return 0;
        int mouths = 1;
        if (parent.Household is { } home && world.FindHousehold(home) is { } house) mouths = Math.Max(1, house.Members.Count);
        double reserve = custom.DowryReserveMonths * HouseholdMeans.MonthlyCostPerPerson(world) * mouths / 2;
        return (long)(custom.DowryShare * Math.Max(0, parent.Wallet.Amount - reserve));
    }

    /// <summary>O dote que a cidade pode dar ao casal (#141, <see cref="MarriageCustom.TownDowryShare"/>): a parte do costume sobre o
    /// que o cofre tem acima da reserva para os moradores.</summary>
    internal static long TownDowryFor(WorldState world, Npc a, Npc b, MarriageRound? round = null)
    {
        MarriageCustom ca = CustomOf(world, a)!, cb = CustomOf(world, b)!;
        var custom = cb.TownDowryShare > ca.TownDowryShare ? cb : ca;
        if (custom.TownDowryShare <= 0 || world.FindCity(a.City) is not { } city) return 0;
        if (round is null || !round.TownSpare.TryGetValue(a.City, out double spare))
        {
            int people = 0;
            foreach (var npc in world.AliveNpcIndex.Alive)
                if (npc.City == a.City) people++;
            spare = Math.Max(0, city.Treasury.Amount - custom.DowryReserveMonths * HouseholdMeans.MonthlyCostPerPerson(world) * people);
            if (round is not null) round.TownSpare[a.City] = spare;
        }
        return (long)(custom.TownDowryShare * spare);
    }

    /// <summary>Quem serve já juntou, com o dote, metade do que montar casa pede (a outra metade é de quem casar com ele).</summary>
    internal static bool HasHalfTheSetup(WorldState world, Npc npc) =>
        2 * (npc.Wallet.Amount + DowryOf(world, npc)) >= Need(world, npc, npc, settled: false, null);

    /// <summary>No casamento, os pais põem o enxoval: cada um dá a parte do costume, até somar o que montar casa custa ao casal, tenha ele
    /// poupança ou não. O que ainda faltar às bolsas dos dois, a cidade completa se tem esse costume. Quem já entra em casa montada
    /// não recebe. A moeda só muda de mão.</summary>
    internal static void PayDowries(WorldState world, TickContext ctx, Npc a, Npc b)
    {
        if (world.FamilyRules.Marriage is null || !world.EconomyRules.Enabled) return;
        bool settled = Holdings.HoldsOwnHome(world, a) || Holdings.HoldsOwnHome(world, b);
        long need = Need(world, a, b, settled, null), missing = need;
        foreach (var (child, spouse) in new[] { (a, b), (b, a) })
            foreach (var parentId in new[] { child.FatherId, child.MotherId })
            {
                if (missing <= 0) break;
                long gift = Math.Min(missing, GiftOf(world, child, parentId));
                if (gift <= 0 || world.FindNpc(parentId!.Value) is not { } parent || !parent.TryDebitWallet(new Money(gift)).IsSuccess) continue;
                child.CreditWallet(new Money(gift));
                missing -= gift;
                ctx.LogEvent(WorldEventKind.DowryPaid, $"{parent.Id.Value}|{child.Id.Value}|{spouse.Id.Value}|{gift}", sourceSystem: "MarriageSystem");
            }
        long help = Math.Min(need - a.Wallet.Amount - b.Wallet.Amount, TownDowryFor(world, a, b));
        if (help <= 0 || world.FindCity(a.City) is not { } city || !city.TryDebitTreasury(new Money(help)).IsSuccess) return;
        a.CreditWallet(new Money(help));
        world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: 0, spending: help);
        ctx.LogEvent(WorldEventKind.AidGiven, $"city-{city.Id.Value}|{a.Id.Value}|{help}|dowry", sourceSystem: "MarriageSystem");
    }
}
