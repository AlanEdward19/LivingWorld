using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Tenure;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>O que uma rodada anual (do namoro ou da feira do serviço) já contou: terra e casas vagas por cidade, dote e vontade por pessoa.
/// Só vale dentro da rodada, enquanto ninguém casa nem muda de casa: quem muda alguém a limpa.</summary>
public sealed class MarriageRound
{
    internal Dictionary<CityId, int> Land { get; } = [];
    internal Dictionary<CityId, List<(HomeTitle? Title, long Rent)>> VacantHouses { get; } = [];
    internal Dictionary<CityId, double> Barn { get; } = [];
    internal Dictionary<long, long> Dowry { get; } = [];
    internal Dictionary<long, double> Willingness { get; } = [];

    internal void Clear()
    {
        Land.Clear();
        VacantHouses.Clear();
        Barn.Clear();
        Dowry.Clear();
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
        double early = Early(world, npc, custom);
        double sociable = (npc.Personality.Extroversion + npc.Personality.Agreeableness) / 200.0;
        double company = 1 - custom.SingleLifeWeight * Math.Max(0, 1 - 2 * sociable);
        double lean = custom.LeanYearWeight <= 0 ? 1 : 1 - custom.LeanYearWeight * (1 - Barn(world, npc.City, round));
        double value = early * company * lean;
        if (round is not null) round.Willingness[npc.Id.Value] = value;
        return value;
    }

    /// <summary>Quanto da vontade de casar sobra só pela idade que o costume espera (1 = já está em idade, ou o costume não olha a idade).</summary>
    public static double Early(WorldState world, Npc npc, MarriageCustom custom)
    {
        var now = world.CurrentDate;
        double adult = world.LifeStageRules.ChildMaxAge + 1;
        double usual = npc.Sex == Sex.Female ? custom.UsualAgeWomen : custom.UsualAgeMen;
        double age = (now.TotalHours - npc.BirthDate.TotalHours) / (double)now.Calendar.HoursPerYear;
        double ripe = usual <= adult ? 1 : Math.Clamp((age - adult) / (usual - adult), 0, 1);
        return ripe >= 1 ? 1
            : Math.Max(0, 1 - custom.AgeNormWeight * (1 - ripe) * (0.5 + HouseholdMeans.Prudence(world, npc, now.TotalHours)));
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
        if ((ca.Income || cb.Income) && !Earns(world, a) && !Earns(world, b) && !settled) return false;
        long need = Need(world, a, b, settled, round);
        long have = a.Wallet.Amount + b.Wallet.Amount;
        return have >= need || have + DowryOf(world, a, round) + DowryOf(world, b, round) >= need;
    }

    /// <summary>Tem trabalho: o da equipe de um local ou o do livro de carreiras (#694: o emprego fora do mapa não põe ninguém na equipe do prédio).</summary>
    private static bool Earns(WorldState world, Npc npc) => world.HasWork(npc);

    /// <summary>O que falta ao casal para montar casa, dito a quem um jogador conduz; nulo se não falta nada (ou se não há do que viver, que é outra recusa).</summary>
    internal static string? WhatIsMissing(WorldState world, Npc a, Npc b)
    {
        if (!Holdings.HasLivelihood(world, a, b) || CanSetUp(world, a, b)) return null;
        bool settled = Holdings.HoldsOwnHome(world, a) || Holdings.HoldsOwnHome(world, b);
        long missing = Need(world, a, b, settled, null) - a.Wallet.Amount - b.Wallet.Amount - DowryOf(world, a) - DowryOf(world, b);
        return missing > 0 ? $"vocês ainda não têm com que montar casa: faltam {missing} moedas" : "para montar casa, um de vocês precisa de trabalho";
    }

    /// <summary>Moedas que o casal precisa para montar casa: o enxoval e, sem casa dele nem uma vazia que o dono lhe ceda (#171), os dias de trabalho da obra
    /// e do material (<c>StreetRules.HouseHours</c>) ao jornal do mundo. O que um dos dois já chefia vem montado, e um mundo sem o
    /// costume não pede nada.</summary>
    internal static long Need(WorldState world, Npc a, Npc b, bool settled, MarriageRound? round)
    {
        if (settled || CustomOf(world, a) is not { } ca || CustomOf(world, b) is not { } cb) return 0; // sem o costume declarado, ninguém junta nada antes de casar
        double setup = Math.Max(ca.SetupMonths, cb.SetupMonths) * 2 * HouseholdMeans.MonthlyCostPerPerson(world);
        if ((ca.OwnHome || cb.OwnHome) && world.StreetsOn && world.StreetRules.HouseIsWork && !HasHouse(world, a, b, setup, round))
            setup += (world.StreetRules.HouseHours + world.StreetRules.HouseGatherHours) / WorkdayHours * PavingDecision.DayWage(world);
        return (long)setup;
    }

    /// <summary>O casal tem onde montar casa sem obra: um dos dois é dono da casa em que mora (#171), ou há na cidade uma casa vazia e o dono dela
    /// (um deles, um parente, a comuna ou outro que a alugue pelo que os dois ganham) a cede.</summary>
    private static bool HasHouse(WorldState world, Npc a, Npc b, double setup, MarriageRound? round)
    {
        if (OwnsWhereTheyLive(world, a) || OwnsWhereTheyLive(world, b)) return true;
        var vacant = VacantHouses(world, a.City, round);
        if (!world.TenureOn) return vacant.Count > 0;
        long spare = a.Wallet.Amount + (b.Id == a.Id ? 0 : b.Wallet.Amount) - (long)setup;
        foreach (var (title, rent) in vacant)
            if (title is null || HouseMarket.OpenTo(world, title, rent, a, b, spare)) return true;
        return false;
    }

    /// <summary>A casa em que <paramref name="npc"/> mora é dele, pelo livro das posses.</summary>
    internal static bool OwnsWhereTheyLive(WorldState world, Npc npc) => npc.Service is null && npc.Household is { } id
        && world.FindHousehold(id)?.Dwelling is { } dwelling && world.Titles?.HomeOf(dwelling.Value)?.Owner == npc.Id.Value;

    /// <summary>A família de quem casou mora na casa de um dos dois (#171): não sai dela nem levanta outra; quem morava com o dono fica.</summary>
    internal static bool OwnsItsHouse(WorldState world, Household household)
    {
        if (world.FamilyRules.Marriage is null || household.Dwelling is not { } dwelling || world.Titles?.HomeOf(dwelling.Value) is not { Owner: >= 0 } title) return false;
        return world.FindNpc(new NpcId(title.Owner)) is { IsAlive: true, Service: null } owner && owner.Household == household.Id;
    }

    /// <summary>As casas prontas e vazias da cidade, com o dono e o aluguel de hoje.</summary>
    private static List<(HomeTitle? Title, long Rent)> VacantHouses(WorldState world, CityId city, MarriageRound? round)
    {
        if (round is not null && round.VacantHouses.TryGetValue(city, out var known)) return known;
        var tenants = DwellingCapacity.TenantsByBuilding(world);
        var vacant = new List<(HomeTitle?, long)>();
        double demand = 0;
        foreach (var b in world.Buildings)
        {
            if (b.City != city || b.UnderWork is not null || b.Position is null || world.Careers?.Lets(b.Id.Value) == true || tenants.ContainsKey(b.Id) || !BuildWorks.IsHouseType(world, b.BuildingTypeId) || LivingWorld.Simulation.Fire.Fires.Uninhabitable(world, b.Id.Value)) continue;
            var title = world.TenureOn ? world.Titles?.HomeOf(b.Id.Value) : null;
            if (title is not null && demand == 0) demand = HousePricing.Demand(world, city, tenants);
            vacant.Add((title, title is null ? 0 : HousePricing.RentOf(world, HousePricing.Of(world, b, demand))));
        }
        if (round is not null) round.VacantHouses[city] = vacant;
        return vacant;
    }

    /// <summary>O dote que os pais vivos podem dar a <paramref name="child"/>: a parte do costume sobre o que cada um tem acima da
    /// reserva da casa dele.</summary>
    internal static long DowryOf(WorldState world, Npc child, MarriageRound? round = null)
    {
        if (round is not null && round.Dowry.TryGetValue(child.Id.Value, out long known)) return known;
        long sum = GiftOf(world, child, child.MotherId) + (child.FatherId == child.MotherId ? 0 : GiftOf(world, child, Fatherhood.Role(world, child)));
        if (round is not null) round.Dowry[child.Id.Value] = sum;
        return sum;
    }

    private static long GiftOf(WorldState world, Npc child, NpcId? parentId)
    {
        if (CustomOf(world, child) is not { DowryShare: > 0 } custom || parentId is not { } id || id == child.Id
            || world.FindNpc(id) is not { IsAlive: true, ControllerId: null } parent) return 0; // #923: dar o dote é de quem conduz
        int mouths = 1;
        if (parent.Household is { } home && world.FindHousehold(home) is { } house) mouths = Math.Max(1, house.Members.Count);
        double reserve = custom.DowryReserveMonths * HouseholdMeans.MonthlyCostPerPerson(world) * mouths / 2;
        return (long)(custom.DowryShare * Math.Max(0, parent.Wallet.Amount - reserve));
    }

    /// <summary>Quem serve já juntou, com o dote, metade do que montar casa pede (a outra metade é de quem casar com ele).</summary>
    internal static bool HasHalfTheSetup(WorldState world, Npc npc, MarriageRound? round = null) =>
        2 * (npc.Wallet.Amount + DowryOf(world, npc, round)) >= Need(world, npc, npc, settled: false, round);

    /// <summary>No casamento, os pais põem o enxoval: cada um dá a parte do costume, até somar o que montar casa custa ao casal, tenha ele
    /// poupança ou não. Quem já entra em casa montada não recebe. A moeda só muda de mão.</summary>
    internal static void PayDowries(WorldState world, TickContext ctx, Npc a, Npc b)
    {
        if (world.FamilyRules.Marriage is null || !world.EconomyRules.Enabled) return;
        bool settled = Holdings.HoldsOwnHome(world, a) || Holdings.HoldsOwnHome(world, b);
        long missing = Need(world, a, b, settled, null);
        foreach (var (child, spouse) in new[] { (a, b), (b, a) })
            foreach (var parentId in new[] { Fatherhood.Role(world, child), child.MotherId })
            {
                if (missing <= 0) return;
                long gift = Math.Min(missing, GiftOf(world, child, parentId));
                if (gift <= 0 || world.FindNpc(parentId!.Value) is not { } parent || !parent.TryDebitWallet(new Money(gift)).IsSuccess) continue;
                child.CreditWallet(new Money(gift));
                missing -= gift;
                ctx.LogEvent(WorldEventKind.DowryPaid, $"{parent.Id.Value}|{child.Id.Value}|{spouse.Id.Value}|{gift}", sourceSystem: "MarriageSystem");
            }
    }
}
