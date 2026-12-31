using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Venture;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Tenure;

/// <summary>Como uma família entra numa casa vazia (#171): é dela, é de parente, compra, aluga ou é abrigo da comuna.</summary>
internal readonly record struct HomeOffer(string Kind, long Price, long Rent, double Yearly);

/// <summary>O mercado de casas e de terra (#171): quem entra numa casa vazia se acerta com o dono; quem precisa de casa maior, ou mais perto, troca;
/// quem tem moeda parada compra terra da comuna ou de quem está em aperto; quem perdeu a casa acha outra no prazo.</summary>
internal static class HouseMarket
{
    private static long ReserveOf(WorldState world) => PavingDecision.DayWage(world) * world.StreetRules.SiteReserveDays;

    /// <summary>Um jogador conduz alguém da casa: ela não compra nem troca de casa sem ordem dele.</summary>
    private static bool Conducted(WorldState world, Household household)
    {
        for (int i = 0; i < household.Members.Count; i++)
            if (world.FindNpc(household.Members[i]) is { IsAlive: true, ControllerId: not null }) return true;
        return false;
    }

    /// <summary>A pessoa pode comprar, vender ou alugar agora: viva, livre (#165: quem está preso ou sequestrado continua dono, mas não negocia) e
    /// sem jogador que a conduza (a ordem é dele).</summary>
    private static bool Deals(WorldState world, long npc) =>
        world.FindNpc(new NpcId(npc)) is { IsAlive: true, ControllerId: null } n && !world.IsHeld(n.Id);

    /// <summary>A casa é de uma criança (#173: a que herdou dos pais e foi morar com quem a acolheu): fica dela até crescer. Pode ser alugada, e o
    /// aluguel é dela; vendida, não.</summary>
    private static bool IsWards(WorldState world, HomeTitle title) => world.FamilyRules.Kin is not null && world.FindNpc(new NpcId(title.Owner)) is { IsAlive: true } owner && !Deeds.Grown(world, owner);

    /// <summary>O casal que ainda não montou casa (#192) teria trato com o dono desta casa vazia: é de um deles ou de parente, o aluguel cabe no que os
    /// dois ganham, ou <paramref name="spare"/> (o que sobra do enxoval) paga um ano dele. É a conta de <see cref="OfferFor"/> antes de haver família.</summary>
    internal static bool OpenTo(WorldState world, HomeTitle title, long rent, Npc a, Npc b, long spare)
    {
        if (Deeds.Kin(world, title.Owner, a) || Deeds.Kin(world, title.Owner, b)) return true;
        if (Deeds.Alive(world, title.Owner) && !Deals(world, title.Owner)) return false;
        return rent <= world.EconomyRules.Tenure!.MaxRentShare * (WageOf(world, a) + WageOf(world, b)) || spare >= 12 * rent;
    }

    private static long WageOf(WorldState world, Npc npc) =>
        world.IsHeld(npc.Id) ? 0
        : world.Careers?.JobOf(npc.Id.Value) is not null ? LivingWorld.Simulation.Careers.CareerWork.MonthlyOf(world, npc) // #694: o cargo de carreira paga pelo livro, e não pela tabela de profissões
        : npc.Employer is null ? 0 : LivingWorld.Simulation.Economy.Labor.WageMarket.MonthlyOf(world, npc);

    /// <summary>O trato possível desta família com o dono da casa vazia; nulo se não há (o preço e o aluguel não cabem). #1187: onde um jogador conduz
    /// alguém, compra e aluguel só por ordem dele (<paramref name="orderer"/>); sem ela, só o que não custa nada.</summary>
    public static HomeOffer? OfferFor(WorldState world, Household household, Building house, double demand, Npc? orderer = null)
    {
        if (world.Titles?.HomeOf(house.Id.Value) is not { } title) return new HomeOffer("", 0, 0, 0);
        string tie = Deeds.TieOf(world, title.Owner, household);
        if (tie.Length > 0) return new HomeOffer(tie, 0, 0, 0);
        if (Deeds.Alive(world, title.Owner) && !Deals(world, title.Owner)) return null; // a casa espera o dono poder tratar dela
        long price = HousePricing.Of(world, house, demand), rent = HousePricing.RentOf(world, price);
        long means = PavingDecision.MeansOf(world, household.Id.Value, orderer?.Id.Value) - ReserveOf(world);
        bool ordered = orderer is not null && !world.IsHeld(orderer.Id), free = orderer is null && !Conducted(world, household);
        if (means >= price && !IsWards(world, title) && (ordered || free && Deals(world, household.Head.Value)))
            return new HomeOffer("venda", price, 0, price / (double)Math.Max(1, world.StreetRules.PaybackYears));
        if ((ordered || free) && (rent <= world.EconomyRules.Tenure!.MaxRentShare * IncomeOf(world, household) || means >= 12 * rent))
            return new HomeOffer("aluguel", 0, rent, 12 * rent);
        return title.Owner == HomeTitle.Commune && household.Dwelling is null ? new HomeOffer("abrigo", 0, 0, 0) : null;
    }

    /// <summary>O salário de hoje (#170) de quem trabalha na casa; o de quem está preso não conta, nem o do criado (#192), que é dele.</summary>
    public static long IncomeOf(WorldState world, Household household)
    {
        long sum = 0;
        var members = household.Members;
        for (int i = 0; i < members.Count; i++) // por índice: sem enumerador alocado
            if (world.FindNpc(members[i]) is { IsAlive: true, Service: null } npc) sum += WageOf(world, npc);
        return sum;
    }

    /// <summary>Fecha o trato: a moeda vai da família ao dono e a casa muda de dono, ou o aluguel fica escrito.</summary>
    /// <returns>Falso se o preço não saiu da bolsa: a casa segue do dono.</returns>
    public static bool Take(WorldState world, TickContext ctx, Household household, Building house, HomeOffer offer, Npc? orderer = null)
    {
        if (world.Titles?.HomeOf(house.Id.Value) is not { } title) return true;
        title.LeaveBy = 0;
        title.Rent = offer.Rent;
        if (offer.Kind != "venda") return true;
        if (world.FindActiveCity(household.City) is not { } city || !PavingDecision.PayFrom(world, ctx, city, [household.Id.Value], offer.Price, orderer?.Id.Value)) return false;
        Deeds.PayOwner(world, ctx, title.Owner, title.City, offer.Price);
        Deeds.Transfer(world, ctx, title, orderer?.Id.Value ?? Deeds.HolderOf(world, household).Value, "venda", offer.Price);
        return true;
    }

    /// <summary>O aluguel do mês, da família ao dono; atrasado além da tolerância, a família recebe o prazo para sair.</summary>
    public static void CollectRent(WorldState world, TickContext ctx)
    {
        var rules = world.EconomyRules.Tenure!;
        foreach (var t in world.TitleBook.Homes)
        {
            if (t.Rent <= 0 || t.Occupant < 0 || world.FindHousehold(new HouseholdId(t.Occupant)) is not { IsEmpty: false } home
                || world.FindActiveCity(home.City) is null) continue;
            if (t.LeaveBy != 0 && home.RentArrearsMonths > 0 ? Settle(world, ctx, t, home, 1) : Pay(world, ctx, t, home, t.Rent)) continue;
            int arrears = home.RecordUnpaidRent();
            ctx.LogEvent(WorldEventKind.RentUnpaid, $"{t.Occupant}|{t.Building}|{t.Rent}|{arrears}", sourceSystem: TenureSystem.SystemName);
            if (arrears > rules.GraceMonths && t.LeaveBy == 0) t.LeaveBy = ctx.CurrentTick + (long)rules.NoticeDays * world.Calendar.HoursPerDay;
        }
    }

    /// <summary>O que a família com aviso de despejo deve: os meses atrasados.</summary>
    public static long Owed(HomeTitle title, Household home) => title.Rent * home.RentArrearsMonths;

    private static bool Pay(WorldState world, TickContext ctx, HomeTitle t, Household home, long amount)
    {
        if (world.FindActiveCity(home.City) is not { } city || !PavingDecision.PayFrom(world, ctx, city, [home.Id.Value], amount)) return false;
        Deeds.PayOwner(world, ctx, t.Owner, t.City, amount);
        home.PayRent();
        return true;
    }

    /// <summary>Quem recebeu o aviso por atraso e junta o que deve antes do prazo fica na casa.</summary>
    private static bool Settle(WorldState world, TickContext ctx, HomeTitle t, Household home, int newMonths = 0)
    {
        if (t.Rent <= 0 || home.RentArrearsMonths == 0 || !Pay(world, ctx, t, home, Owed(t, home) + newMonths * t.Rent)) return false;
        t.LeaveBy = 0;
        return true;
    }

    /// <summary>Quem tem ordem de saída procura casa todo dia: uma vazia com trato possível, a de um parente com vaga. No fim do prazo vai de favor
    /// para a casa do parente, ou para a menos cheia da cidade: ninguém fica na rua.</summary>
    public static void Rehouse(WorldState world, TickContext ctx)
    {
        Dictionary<BuildingId, int>? tenants = null;
        foreach (var t in world.TitleBook.Homes)
        {
            if (t.LeaveBy == 0 || t.Occupant < 0 || world.FindHousehold(new HouseholdId(t.Occupant)) is not { IsEmpty: false } home
                || home.Dwelling?.Value != t.Building) continue;
            if (Settle(world, ctx, t, home)) continue;
            tenants ??= HousePricing.Tenants(world);
            var decider = LivingWorld.Simulation.Players.LifeOfferActs.DeciderOf(world, home); // #1187: até o prazo, quem um jogador conduz escolhe; no fim, só teto sem custo
            bool last = ctx.CurrentTick + world.Calendar.HoursPerDay >= t.LeaveBy;
            double demand = HousePricing.Demand(world, home.City, tenants);
            Building? to = null;
            HomeOffer? deal = null;
            Building? host = null;
            int hostLoad = int.MaxValue;
            foreach (var other in world.TitleBook.Homes)
            {
                if (other == t || other.City != home.City.Value || other.LeaveBy != 0
                    || world.FindBuilding(new BuildingId(other.Building)) is not { UnderWork: null, Position: not null } b || LivingWorld.Simulation.Fire.Fires.Uninhabitable(world, other.Building)) continue;
                int count = tenants.GetValueOrDefault(b.Id);
                if (count == 0)
                {
                    if (OfferFor(world, home, b, demand, last ? null : decider) is { } o && (deal is not { } d || o.Yearly < d.Yearly)) { to = b; deal = o; }
                    continue;
                }
                bool kin = Deeds.TieOf(world, other.Owner, home).Length > 0;
                int room = count - DwellingCapacity.Of(world, b);
                if (!last && !(kin && room < 0)) continue;
                int load = room * 2 - (kin ? 1000 : 0);
                if (load < hostLoad) { host = b; hostLoad = load; }
            }
            if (decider is not null && !last)
            {
                if (to is not null) LivingWorld.Simulation.Players.LifeOfferActs.AskHouse(world, decider, to, deal, t.LeaveBy);
                continue;
            }
            if (to is null && last && Vacant(world, home, tenants) is { } shelter) { to = shelter; deal = new HomeOffer("abrigo", 0, 0, 0); }
            if ((to ?? host) is not { } chosen) { if (last) t.LeaveBy = 0; continue; }
            home.Evict(ctx.CurrentTick);
            ctx.LogEvent(WorldEventKind.Evicted, $"{home.Id.Value}|{t.Building}", sourceSystem: TenureSystem.SystemName);
            if (to is not null) Take(world, ctx, home, to, deal!.Value);
            else if (world.Ground is { } ground && !ground.Lodgers.Contains(home.Id.Value)) ground.Lodgers.Add(home.Id.Value);
            world.MoveHousehold(home, chosen.Id, DwellingCapacity.InteriorCellOf(chosen, chosen.Position!.Value));
            tenants[chosen.Id] = tenants.GetValueOrDefault(chosen.Id) + 1;
            t.LeaveBy = 0;
        }
    }

    /// <summary>Uma casa vazia da comuna: o abrigo de quem não paga nada.</summary>
    private static Building? Vacant(WorldState world, Household home, Dictionary<BuildingId, int> tenants)
    {
        foreach (var t in world.TitleBook.Homes)
            if (t.Owner == HomeTitle.Commune && t.City == home.City.Value && tenants.GetValueOrDefault(new BuildingId(t.Building)) == 0
                && world.FindBuilding(new BuildingId(t.Building)) is { UnderWork: null, Position: not null } b && !LivingWorld.Simulation.Fire.Fires.Uninhabitable(world, t.Building)) return b;
        return null;
    }

    /// <summary>Quem já tem casa troca quando vale (família maior que a casa, trabalho longe, casa herdada melhor): cada família pensa nisso uma
    /// vez por ano. A casa de antes continua do dono, para vender ou alugar.</summary>
    public static void Swap(WorldState world, TickContext ctx, long month)
    {
        if (!world.StreetsOn) return; // sem a rua de verdade não há rota com que comparar os lugares
        var tenants = HousePricing.Tenants(world);
        var vacant = new List<Building>();
        foreach (var t in world.TitleBook.Homes)
            if (world.FindBuilding(new BuildingId(t.Building)) is { UnderWork: null, Position: not null } b && tenants.GetValueOrDefault(b.Id) == 0 && !LivingWorld.Simulation.Fire.Fires.Uninhabitable(world, t.Building)) vacant.Add(b);
        if (vacant.Count == 0) return;
        var members = new List<Npc>();
        foreach (var home in world.Households.OrderBy(h => h.Id.Value).ToList())
        {
            if (vacant.Count == 0) return;
            if ((home.Id.Value + month) % world.Calendar.MonthsPerYear != 0 || home.IsEmpty || home.PendingRelocationCity is not null
                || home.Dwelling is not { } dwelling || world.FindBuilding(dwelling) is not { } house
                || world.Titles?.HomeOf(dwelling.Value) is not { } title || title.Occupant != home.Id.Value || Conducted(world, home)) continue;
            members.Clear();
            bool adult = false;
            for (int i = 0; i < home.Members.Count; i++)
                if (world.FindNpc(home.Members[i]) is { IsAlive: true } n)
                {
                    members.Add(n);
                    adult |= world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult;
                }
            if (!adult) continue;
            HomePlaces? places = null;
            double demand = 0, here = -1;
            Building? best = null;
            HomeOffer bestDeal = default;
            double gain = 0;
            double floor = world.StreetRules.OwnHomeDaysPerYear * (double)PavingDecision.DayWage(world);
            foreach (var b in vacant)
            {
                if (b.City != home.City) continue;
                if (places is null)
                {
                    places = HomePlaces.Of(world, home.City, members);
                    demand = HousePricing.Demand(world, home.City, tenants);
                }
                if (OfferFor(world, home, b, demand) is not { } offer) continue;
                if (here < 0) here = places.YearlyCost(world, home.Location);
                double worth = RoomWorth(world, members.Count, b), was = RoomWorth(world, members.Count, house);
                if (here + worth - was + 12 * title.Rent - offer.Yearly < Math.Max(gain, floor) - 1) continue; // nem colada no trabalho e na água valeria: sem medir as rotas
                double better = here - places.YearlyCost(world, b.Position!.Value) + worth - was + 12 * title.Rent - offer.Yearly;
                if (better <= gain) continue;
                gain = better;
                best = b;
                bestDeal = offer;
            }
            // mudar custa: só vale se paga, no ano, o que vale a casa própria para quem não tem (AD-184)
            if (best is null || gain < floor) continue;
            Take(world, ctx, home, best, bestDeal);
            world.MoveHousehold(home, best.Id, DwellingCapacity.InteriorCellOf(best, best.Position!.Value));
            vacant.Remove(best);
        }
    }

    /// <summary>O que vale por ano ter lugar para todos: por morador que cabe com folga (a planta de referência é de uma família de cinco), os dias
    /// de jornal da casa própria.</summary>
    private static double RoomWorth(WorldState world, int members, Building house)
    {
        if (HousePricing.Cells(house) is not (> 0 and var cells)) return 0;
        double fits = cells * 5.0 / world.EconomyRules.Tenure!.ReferenceCells;
        return Math.Min(members, fits) * world.StreetRules.OwnHomeDaysPerYear * PavingDecision.DayWage(world);
    }

    private static bool Behind(Credit.CreditLedger credit, long npc)
    {
        foreach (var l in credit.Loans) if (l.Borrower == npc && l.Missed > 0) return true;
        return false;
    }

    /// <summary>A terra troca de mão uma vez por mês em cada cidade: compra quem tem mais moeda parada (acima da reserva, menos o medo do risco);
    /// vende antes quem está em aperto (parcela de dívida atrasada), depois a comuna, até a parte que o cenário deixa sair do comum.</summary>
    public static void SellLand(WorldState world, TickContext ctx)
    {
        var rules = world.EconomyRules.Tenure!;
        if (world.EconomyRules.Venture is not { } venture) return;
        var book = world.TitleBook;
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            Parcel? offered = null;
            int total = 0, owned = 0;
            foreach (var p in book.Parcels)
            {
                if (p.City != city.Id.Value) continue;
                total++;
                if (p.Owner == HomeTitle.Commune) continue;
                owned++;
                if (offered is null && Deals(world, p.Owner) && Pledges.IsFree(world, 0, p.Id) && world.Credit is { } credit
                    && Behind(credit, p.Owner)) offered = p;
            }
            if (offered is null && owned < (int)(total * rules.MaxPrivateLand))
                offered = book.Parcels.FirstOrDefault(p => p.City == city.Id.Value && p.Owner == HomeTitle.Commune);
            if (offered is null || HousePricing.OfLand(world, offered) is not (> 0 and var price)) continue;
            Npc? buyer = null;
            double most = 0;
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.ControllerId is not null || world.IsHeld(npc.Id) || npc.City != city.Id || npc.Id.Value == offered.Owner || npc.Wallet.Amount < price
                    || world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child) continue;
                double free = (npc.Wallet.Amount - VentureCapital.ReserveOf(world, venture, npc)) * (1 - npc.Personality.RiskAversion / 100.0);
                if (free < price) continue;
                // a família compra até o lote que uma família lavra, e quem já tem terra pesa menos a próxima: ela não junta toda na mão do mais rico
                var home = npc.Household is { } h ? world.FindHousehold(h) : null;
                int mine = 0;
                double held = offered.Hectares;
                foreach (var p in book.Parcels)
                {
                    if (p.Owner == npc.Id.Value) mine++;
                    if (p.Owner == npc.Id.Value || (home is not null && p.Owner >= 0 && home.Members.Contains(new NpcId(p.Owner))
                        && world.FindNpc(new NpcId(p.Owner)) is not { Service: not null })) held += p.Hectares;
                }
                if (held > offered.Hectares && held > rules.MaxHoldingHectares + 1e-9) continue; // a primeira parcela, sempre
                free /= 1 + mine;
                if (free <= most) continue;
                most = free;
                buyer = npc;
            }
            if (buyer is null || !buyer.TryDebitWallet(new Money(price)).IsSuccess) continue;
            Deeds.PayOwner(world, ctx, offered.Owner, offered.City, price);
            Deeds.Transfer(world, ctx, offered, buyer.Id.Value, "venda", price);
        }
    }
}
