using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Circulation;

/// <summary>#168: o que a cidade faz com o cofre (<see cref="CityPurseRules"/>), <c>Monthly</c>, depois da retirada do lucro, enquanto não há
/// governo (#117). Guarda a reserva de socorro (a esmola e o empréstimo seguem saindo dela); acima da reserva não cobra imposto do salário
/// (<see cref="TaxRate"/>), abre a obra que se paga (o celeiro que perde menos grão, com turma de jornal) e reparte por mês parte do que
/// ainda sobra entre as casas, por morador. A moeda só muda de mão.</summary>
[LivingCapability("CITY_PURSE", Events = [WorldEventKind.CommonsShared], Consumers = ["economy.wallets", "economy.barn", "site-work", "timeline"])]
[RunsAfter(typeof(OwnerDrawSystem))]
public sealed class CityPurseSystem : ISimulationSystem
{
    public const string SystemName = "economy-city-purse";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.EconomyRules is not { Enabled: true, Circulation.CityPurse: { } rules }) return;
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value).ToList())
        {
            long reserve = Reserve(world, city.Id, rules);
            if (city.Treasury.Amount <= reserve) continue;
            RenewGranaries(world, ctx, city, rules, reserve);
            ShareOut(world, ctx, city, rules, reserve);
        }
    }

    /// <summary>O que o cofre guarda para a fome: dias de jornal por morador.</summary>
    internal static long Reserve(WorldState world, CityId city, CityPurseRules rules)
    {
        long residents = 0;
        foreach (var household in world.Households)
            if (household.City == city) residents += household.Members.Count;
        return residents * PavingDecision.DayWage(world) * rules.ReserveDaysPerResident;
    }

    /// <summary>A alíquota do salário nesta cidade: zero com o cofre acima da reserva; sem a regra, a do cenário.</summary>
    internal static double TaxRate(WorldState world, City city) =>
        world.EconomyRules.Circulation?.CityPurse is { } rules && city.Treasury.Amount > Reserve(world, city.Id, rules) ? 0 : world.EconomyRules.WageTaxRate;

    // ---------------------------------------------------------------- a obra

    /// <summary>Quanto da reforma ainda vale (1 = nova, 0 = gasta ou nunca feita).</summary>
    internal static double GranaryQuality(WorldState world, Workplace farm, long now)
    {
        if (farm.GranaryTick <= 0 || world.EconomyRules.Circulation?.CityPurse is not { } rules) return 0;
        double years = (now - farm.GranaryTick) / ((double)world.Calendar.HoursPerMonth * world.Calendar.MonthsPerYear);
        return Math.Clamp(1 - years / rules.GranaryYears, 0, 1);
    }

    /// <summary>A parte da perda do celeiro que fica depois da reforma (1 = toda).</summary>
    internal static double GranaryLossFactor(WorldState world, Workplace farm, long now) =>
        world.EconomyRules.Circulation?.CityPurse is { } rules ? 1 - rules.GranaryLossCut * GranaryQuality(world, farm, now) : 1;

    /// <summary>A reforma do celeiro de cada fazenda comum se paga? O grão que ela salva em <see cref="CityPurseRules.PaybackYears"/> anos, ao
    /// preço de hoje, contra o jornal das horas da obra. Uma obra dessas por celeiro; o dinheiro sai do cofre já, para a turma.</summary>
    private static void RenewGranaries(WorldState world, TickContext ctx, City city, CityPurseRules rules, long reserve)
    {
        if (!world.StreetsOn || !world.StreetRules.WageBidding || !world.AgricultureRules.Enabled || rules.GranaryHoursPerThousand <= 0) return;
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        foreach (var farm in world.Workplaces.OrderBy(w => w.Id.Value))
        {
            if (farm.City != city.Id || farm.Closed || farm.Owner is not null || farm.Building is not { } barn
                || farm.LocationType.Id != CropSystem.DefaultFarmLocationTypeId || world.FindCropAt(farm.Location) is not { } field) continue;
            double quality = GranaryQuality(world, farm, ctx.CurrentTick);
            if (world.Ground!.Builds.Find(w => w.Kind == BuildKind.Granary && w.Building == barn.Value) is { } open)
            {
                TopUp(world, ctx, city, open, rules, reserve);
                continue;
            }
            if (quality > rules.GranaryRenewAt || world.Ground!.Builds.Exists(w => w.Building == barn.Value)) continue; // danificado, primeiro o reparo (ADR-0073)
            long stored = field.Barn + field.SeedReserve;
            long hours = (long)Math.Ceiling(stored / 1000.0 * rules.GranaryHoursPerThousand);
            if (hours <= 0) continue;
            long cost = PavingDecision.CostOf(hours, PavingDecision.DayWage(world), world.StreetRules);
            double saved = stored * world.AgricultureRules.BarnLossPerYear * rules.GranaryLossCut * (1 - quality)
                * Math.Max(1, farm.Prices.GetValueOrDefault(food, 1)) * rules.PaybackYears;
            // a sobra paga acima do jornal (GranaryEscrowCosts): sem braço a oferta sobe (AD-184); o que não se gastar volta ao cofre
            long escrow = Math.Min((long)Math.Ceiling(rules.GranaryEscrowCosts * cost), city.Treasury.Amount - reserve);
            if (saved < cost || escrow < cost || !city.TryDebitTreasury(new Money(escrow)).IsSuccess) continue;
            world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: 0, spending: escrow);
            BuildWorks.OpenGranary(world, ctx, city, farm, barn, hours, escrow, $"{(long)saved}|{cost}");
        }
    }

    /// <summary>O jornal guardado da obra em curso não cobre as horas que faltam à oferta de hoje (ela sobe sem braço): o cofre completa, com
    /// folga para a próxima alta, do que passa da reserva. Sem isto a obra parava com três horas por fazer.</summary>
    private static void TopUp(WorldState world, TickContext ctx, City city, BuildWork work, CityPurseRules rules, long reserve)
    {
        long day = PavingDecision.DayWage(world);
        long due = (long)Math.Ceiling((PavingDecision.CostOf(work.HoursLeft, day, world.StreetRules) + day) * (work.OfferPm + world.StreetRules.OfferRaisePm * rules.GranaryOfferRaises) / 1000.0);
        long add = Math.Min(due - work.Escrow, city.Treasury.Amount - reserve);
        if (add <= 0 || !city.TryDebitTreasury(new Money(add)).IsSuccess) return;
        work.Escrow += add;
        world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: 0, spending: add);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    // ---------------------------------------------------------------- a partilha

    private static void ShareOut(WorldState world, TickContext ctx, City city, CityPurseRules rules, long reserve)
    {
        long pot = (long)Math.Floor((city.Treasury.Amount - reserve) * rules.ShareOutPerMonth);
        if (pot <= 0) return;
        var homes = new List<(Npc Keeper, int Heads)>();
        long heads = 0;
        foreach (var household in world.Households.OrderBy(h => h.Id.Value))
        {
            if (household.City != city.Id || household.IsEmpty || KeeperOf(world, household) is not { } keeper) continue;
            homes.Add((keeper, household.Members.Count));
            heads += household.Members.Count;
        }
        long each = heads == 0 ? 0 : pot / heads;
        if (each <= 0 || !city.TryDebitTreasury(new Money(each * heads)).IsSuccess) return;
        foreach (var (keeper, n) in homes) keeper.CreditWallet(new Money(each * n));
        world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: 0, spending: each * heads);
        world.PurchaseTally.CommonsSharedCoin += each * heads;
        ctx.LogEvent(WorldEventKind.CommonsShared, $"{city.Id.Value}|{each * heads}|{heads}|{each}", sourceSystem: SystemName);
    }

    /// <summary>Quem recebe pela casa: o chefe, ou o primeiro crescido dela que não seja criado (#192); a casa só de crianças não recebe (quem as cria recebe).</summary>
    internal static Npc? KeeperOf(WorldState world, Domain.Population.Family.Household home)
    {
        if (world.FindNpc(home.Head) is { IsAlive: true } head && Grown(world, head)) return head;
        Npc? first = null;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true, Service: null } npc && Grown(world, npc) && (first is null || npc.Id.Value < first.Id.Value)) first = npc;
        return first;
    }

    private static bool Grown(WorldState world, Npc npc) => world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != LifeStage.Child;
}
