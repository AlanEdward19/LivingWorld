using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Credit;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Tenure;

/// <summary>A casa ou a parcela que o devedor dá em garantia, e quanto vale.</summary>
internal readonly record struct Pledge(long House, long Parcel, long Value);

/// <summary>Garantia de casa e terra, penhora e corte (#171). No calote, o que foi dado em garantia passa ao credor pelo preço de agora: abate a
/// dívida e o que passa dela o credor devolve, até onde tem moeda. Sem garantia que baste, o credor leva a dívida à corte (AD-150), que manda
/// pagar em parcelas que cabem na renda; só quem falha também com a corte dá calote.</summary>
internal static class Pledges
{
    public static bool IsFree(WorldState world, long house, long parcel)
    {
        if (world.Credit is not { } book) return true;
        foreach (var loan in book.Loans)
            if ((house > 0 && loan.House == house) || (parcel > 0 && loan.Parcel == parcel)) return false;
        return true;
    }

    /// <summary>O que a pessoa pode dar em garantia: a casa ou a parcela dela que ainda não garante outra dívida, a de menor valor que cobre o
    /// pedido; senão a de maior valor.</summary>
    public static Pledge? Of(WorldState world, Npc npc, long amount)
    {
        if (!world.TenureOn || world.Titles is not { } book) return null;
        Pledge? best = null;
        void Try(Pledge p)
        {
            if (p.Value <= 0 || !IsFree(world, p.House, p.Parcel)) return;
            if (best is not { } b || (b.Value < amount ? p.Value > b.Value : p.Value >= amount && p.Value < b.Value)) best = p;
        }
        double? demand = null;
        foreach (var t in book.Homes)
            if (t.Owner == npc.Id.Value && world.FindBuilding(new BuildingId(t.Building)) is { UnderWork: null } house)
                Try(new Pledge(t.Building, 0, HousePricing.Of(world, house, demand ??= HousePricing.Demand(world, npc.City, HousePricing.Tenants(world)))));
        foreach (var p in book.Parcels)
            if (p.Owner == npc.Id.Value) Try(new Pledge(0, p.Id, HousePricing.OfLand(world, p)));
        return best;
    }

    /// <summary>#1434: a casa dada em garantia está em chamas, em ruína, interditada ou sendo refeita: o credor espera que ela volte a valer, no máximo
    /// outro prazo de cobrança inteiro (<see cref="CreditRules.DefaultAfterMissedMonths"/>). Depois fica com ela pelo valor do dia.</summary>
    internal static bool Waits(WorldState world, Loan loan) =>
        loan is { House: > 0, Balance: > 0 } && world.TenureOn && world.EconomyRules.Credit is { } rules && loan.Missed < 2 * rules.DefaultAfterMissedMonths && world.Titles?.HomeOf(loan.House) is { Owner: not HomeTitle.Commune } title && title.Owner != loan.Lender
        && world.FindBuilding(new BuildingId(loan.House)) is { } house && (house.UnderWork is not null || LivingWorld.Simulation.Fire.Fires.Uninhabitable(world, loan.House));

    /// <summary>Executa a garantia do contrato; devolve quanto ela abateu. A posse só passa se ainda é de alguém que não o credor.</summary>
    /// <remarks>#1088: o que passa da dívida sai da carteira do credor; quando um jogador o conduz, só com a ordem dele (<paramref name="ordered"/>).</remarks>
    public static long Foreclose(WorldState world, TickContext ctx, Loan loan, bool ordered = true, long maxBack = long.MaxValue)
    {
        if (!world.TenureOn || world.Titles is not { } book || loan.Balance <= 0) return 0;
        if (!ordered && ExcessOf(world, loan) > 0) return 0;
        var home = loan.House > 0 ? book.HomeOf(loan.House) : null;
        var parcel = loan.Parcel > 0 ? book.ParcelOf(loan.Parcel) : null;
        loan.House = 0;
        loan.Parcel = 0;
        long value = 0, owner = HomeTitle.Commune;
        if (home is not null && world.FindBuilding(new BuildingId(home.Building)) is { } house)
        {
            value = HousePricing.Of(world, house, HousePricing.Demand(world, house.City, HousePricing.Tenants(world)));
            owner = home.Owner;
        }
        else if (parcel is not null) { value = HousePricing.OfLand(world, parcel); owner = parcel.Owner; }
        long to = loan.FromCity || !Deeds.Alive(world, loan.Lender) ? HomeTitle.Commune : loan.Lender;
        if (value <= 0 || owner == to || owner == HomeTitle.Commune) return 0;
        long off = Math.Min(value, loan.Balance);
        loan.Balance -= off;
        loan.Paid += off;
        long excess = value - off;
        if (excess > 0 && Deeds.Alive(world, owner))
        {
            var debtor = world.FindNpc(new NpcId(owner))!;
            if (to >= 0)
            {
                long back = Math.Min(Math.Min(excess, maxBack), world.FindNpc(new NpcId(to))!.Wallet.Amount);
                if (back > 0 && world.FindNpc(new NpcId(to))!.TryDebitWallet(new Money(back)).IsSuccess) debtor.CreditWallet(new Money(back));
            }
            else if (world.FindActiveCity(new CityId(home?.City ?? parcel!.City)) is { } city)
            {
                long back = Math.Min(excess, city.Treasury.Amount);
                if (back > 0 && city.TryDebitTreasury(new Money(back)).IsSuccess)
                {
                    world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: 0, spending: back);
                    debtor.CreditWallet(new Money(back));
                }
            }
        }
        if (parcel is not null && home is null) { Deeds.Transfer(world, ctx, parcel, to, "penhora", off); return off; }
        Deeds.Transfer(world, ctx, home!, to, "penhora", off);
        if (Deeds.FirstHouseholds(world).GetValueOrDefault(new BuildingId(home!.Building)) is { } living && Deeds.TieOf(world, to, living).Length == 0)
            home.LeaveBy = ctx.CurrentTick + (long)world.EconomyRules.Tenure!.NoticeDays * world.Calendar.HoursPerDay;
        return off;
    }

    /// <summary>Quanto a garantia vale além da dívida: o que o credor devolveria.</summary>
    internal static long ExcessOf(WorldState world, Loan loan)
    {
        if (!world.TenureOn || world.Titles is not { } book) return 0;
        long value = loan.House > 0 && world.FindBuilding(new BuildingId(loan.House)) is { } house
            ? HousePricing.Of(world, house, HousePricing.Demand(world, house.City, HousePricing.Tenants(world)))
            : loan.Parcel > 0 && book.ParcelOf(loan.Parcel) is { } parcel ? HousePricing.OfLand(world, parcel) : 0;
        return Math.Max(0, value - loan.Balance);
    }

    /// <summary>A parcela que a corte mandaria pagar; 0 se não é caso.</summary>
    internal static long CourtInstallment(WorldState world, Loan loan)
    {
        if (!world.TenureOn || !world.CrimeOn || world.EconomyRules.Tenure is not { CourtMonths: > 0 } rules || loan.JudgedTick > 0) return 0;
        if (world.FindNpc(new NpcId(loan.Borrower)) is not { IsAlive: true } debtor || loan.Balance < rules.CourtMinDays * PavingDecision.DayWage(world)) return 0;
        var lender = loan.FromCity ? null : world.FindNpc(new NpcId(loan.Lender));
        if (!loan.FromCity && (lender is not { IsAlive: true } || Deeds.Kin(world, loan.Lender, debtor))) return 0;
        long income = debtor.Household is { } id && world.FindHousehold(id) is { } home ? HouseMarket.IncomeOf(world, home) : 0;
        long most = (long)(income * rules.CourtIncomeShare);
        return most <= 0 ? 0 : Math.Min(most, (loan.Balance + rules.CourtMonths - 1) / rules.CourtMonths);
    }

    /// <summary>O credor lesado procura a autoridade: a corte manda pagar em parcelas que cabem na renda da casa do devedor. Devolve falso se não é
    /// caso (sem justiça, dívida pequena, já julgada, parente que perdoa, devedor sem renda).</summary>
    public static bool TakeToCourt(WorldState world, TickContext ctx, Loan loan)
    {
        if (CourtInstallment(world, loan) is not (> 0 and var installment)) return false;
        var rules = world.EconomyRules.Tenure!;
        var debtor = world.FindNpc(new NpcId(loan.Borrower))!;
        var lender = loan.FromCity ? null : world.FindNpc(new NpcId(loan.Lender));
        loan.JudgedTick = ctx.CurrentTick;
        loan.Installment = installment;
        loan.ChargeCap = loan.Charged; // a corte não deixa a dívida crescer
        loan.Workplace = 0;
        loan.Missed = 0;
        if (lender is not null)
        {
            // levou o caso a público: a amizade esfria dos dois lados, sem a mágoa de quem perdeu tudo
            foreach (var key in new[] { new RelationshipKey(lender.Id, debtor.Id), new RelationshipKey(debtor.Id, lender.Id) })
            {
                var bond = world.GetOrCreateRelationship(key, ctx.CurrentTick);
                bond.CoolTo(affectionCeiling: bond.Affection - 10, trustCeiling: bond.Trust - 20);
                bond.MarkContact(ctx.CurrentTick);
            }
        }
        LivingWorld.Simulation.Crime.Justice.Shame(world, debtor.Id.Value, rules.CourtInfamy, ctx.CurrentTick);
        ctx.LogEvent(WorldEventKind.DebtJudged, $"{loan.Id}|{loan.Borrower}|{loan.LenderTag}|{loan.Balance}|{loan.Installment}|parcelas",
            sourceSystem: TenureSystem.SystemName);
        return true;
    }
}
