using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Organizations;

/// <summary>#1504: a família do crime empresta a juro alto (<see cref="SharkLoanRules"/>). Quem trabalha e ficou sem dinheiro para a comida da casa pesa o aperto contra o medo e a retidão, e pega ou não.
/// Todo mês a família cobra a parcela; quem não paga vê a dívida crescer até um teto, e depois quem cobra vai atrás: é uma briga marcada pelo motor do crime, com vítima e caso. A moeda só muda de mão.</summary>
internal static class Loansharks
{
    /// <summary>O motivo da mágoa e da agressão, o mesmo de quem cobra qualquer dívida.</summary>
    public const string Motive = "divida";

    public static SharkLoanRules? Of(WorldState world, Organization family) => Rackets.Of(world, family)?.Loans;

    /// <summary>O gasto de uma pessoa por dia, comida e água, pela conta da ajuda mútua.</summary>
    private static long Daily(WorldState world) => 2 * Math.Max(1, world.EconomyRules.PriceFloor.GetValueOrDefault(world.EconomyRules.FoodResourceId, 1));

    public static (Organization Family, SharkDebt Debt)? OwedBy(WorldState world, long npc)
    {
        if (world.Organizations is not { } ledger) return null;
        foreach (var family in ledger.All)
            if (family is { IsActive: true, Debts: { } debts })
                foreach (var debt in debts) if (debt.Npc == npc) return (family, debt);
        return null;
    }

    /// <summary>A parcela atrasada que aperta esta pessoa agora; 0 = nenhuma. É motivo de furto e de assalto, como qualquer dívida.</summary>
    internal static long Pressing(WorldState world, long npc) =>
        OwedBy(world, npc) is { Debt: { Missed: > 0 } debt } ? Math.Min(debt.Installment, debt.Balance) : 0;

    // ---------------------------------------------------------------- o mês

    public static void Month(WorldState world, TickContext ctx, Organization family, IReadOnlyList<Npc> crew)
    {
        if (Of(world, family) is not { } rules || crew.Count == 0) return; // todos presos: ninguém cobra nem empresta
        Collect(world, ctx, family, rules, crew);
        Lend(world, ctx, family, rules);
    }

    private static void Collect(WorldState world, TickContext ctx, Organization family, SharkLoanRules rules, IReadOnlyList<Npc> crew)
    {
        if (family.Debts is not { } debts) return;
        foreach (var debt in debts.ToList())
        {
            // morto não paga, quem foi embora não se acha, e dos seus a família não cobra
            if (world.FindNpc(new NpcId(debt.Npc)) is not { IsAlive: true } npc || npc.City != family.City || family.Has(debt.Npc))
            {
                Close(family, debt);
                continue;
            }
            if (npc.IsAway || world.Crime?.Holds(debt.Npc) == true) continue; // fora ou preso: a conta espera por ele
            var rng = ctx.OneShot($"shark-{family.Id}-{debt.Npc}-{ctx.CurrentTick}");
            var collector = crew[(int)(rng.NextDouble() * crew.Count)];
            long due = Math.Min(debt.Installment, debt.Balance);
            if (npc.ControllerId is not null) // quem joga decide
            {
                Players.LifeOfferActs.AskShark(world, npc, collector, due, debt.Balance);
                continue;
            }
            long spare = Math.Max(0, npc.Wallet.Amount - Daily(world) * rules.LeaveDays * Mouths(world, npc));
            Pay(ctx, family, npc, debt, Math.Min(due, spare));
            if (debt.Balance > 0 && spare < due) Miss(world, ctx, rules, debt, npc, collector, due - Math.Min(due, spare));
        }
    }

    private static int Mouths(WorldState world, Npc npc) => npc.Household is { } id && world.FindHousehold(id) is { } home ? Math.Max(1, home.Members.Count) : 1;

    private static bool Pay(TickContext ctx, Organization family, Npc npc, SharkDebt debt, long coins)
    {
        if (coins <= 0 || !npc.TryDebitWallet(new Money(coins)).IsSuccess) return false;
        family.Credit(new Money(coins));
        debt.Paid += coins;
        debt.Balance -= coins;
        if (coins >= Math.Min(debt.Installment, debt.Balance + coins)) debt.Missed = 0;
        if (debt.Balance > 0) return true;
        Close(family, debt);
        ctx.LogEvent(WorldEventKind.LoanRepaid, $"{debt.Npc}|{debt.Npc}|org-{family.Id}|{debt.Paid}", sourceSystem: OrganizationMechanic.SourceSystem);
        return true;
    }

    /// <summary>Faltou: a multa entra no que falta, até o teto. Depois de <see cref="SharkLoanRules.ViolentAfter"/> meses, quem cobra guarda a mágoa e vai atrás no fim do dia, pelo caminho de qualquer briga.</summary>
    private static void Miss(WorldState world, TickContext ctx, SharkLoanRules rules, SharkDebt debt, Npc npc, Npc collector, long unpaid)
    {
        debt.Missed++;
        long fine = Math.Min((long)Math.Ceiling(unpaid * rules.MonthlyCharge), (long)Math.Floor(debt.Principal * rules.MaxCharge) - debt.Charged);
        if (fine > 0)
        {
            debt.Charged += fine;
            debt.Balance += fine;
        }
        if (debt.Missed % rules.ViolentAfter != 0 || world.CrimeRules is not { Enabled: true } crime || !crime.Violence.Enabled) return;
        Violence.AddGrudge(world, collector.Id.Value, npc.Id.Value, Motive, 30, ctx.CurrentTick);
        CrimeSystem.ScheduleFight(world, ctx, collector, npc, Motive, ctx.OneShot($"shark-hit-{debt.Npc}-{ctx.CurrentTick}"));
    }

    private static void Close(Organization family, SharkDebt debt)
    {
        family.Debts!.Remove(debt);
        if (family.Debts.Count == 0) family.Debts = null;
    }

    // ---------------------------------------------------------------- quem pega

    private static void Lend(WorldState world, TickContext ctx, Organization family, SharkLoanRules rules)
    {
        if (Free(family, rules) <= 0) return;
        HashSet<HouseholdId>? asked = null;
        var alive = world.AliveNpcIndex.Alive;
        for (int i = 0; i < alive.Count; i++)
        {
            var npc = alive[i];
            if (npc.City != family.City || npc.ControllerId is not null || npc.Household is not { } home || asked?.Contains(home) == true || Terms(world, family, rules, npc) is not { } amount) continue;
            (asked ??= []).Add(home); // uma pessoa por casa pensa nisso no mês
            double need = 1 - Cash(world, npc) / (double)(Daily(world) * rules.NeedDays * Mouths(world, npc));
            double doubt = (npc.Personality.RiskAversion + npc.Personality.Conscientiousness) / 200.0; // o medo deles e a retidão
            if (ctx.OneShot($"shark-ask-{npc.Id.Value}-{ctx.CurrentTick}").NextDouble() < need * (1 - doubt)) Grant(ctx, family, rules, npc, amount);
        }
    }

    /// <summary>Quanto a família ainda põe na rua.</summary>
    private static long Free(Organization family, SharkLoanRules rules)
    {
        long lent = 0;
        if (family.Debts is { } debts) foreach (var debt in debts) lent += Math.Max(0, debt.Principal - debt.Paid);
        return Math.Min(family.Treasury.Amount, (long)Math.Floor((family.Treasury.Amount + lent) * rules.FundShare) - lent);
    }

    private static long Cash(WorldState world, Npc npc)
    {
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home) return npc.Wallet.Amount;
        long cash = 0;
        foreach (var member in home.Members) if (world.FindNpc(member) is { IsAlive: true } other) cash += other.Wallet.Amount;
        return cash;
    }

    /// <summary>Quanto a família empresta a esta pessoa, ou nulo: adulta, com trabalho (é dele que sai a parcela), sem moeda em casa e sem dever já a nenhuma família, ela ou quem mora com ela.</summary>
    internal static long? Terms(WorldState world, Organization family, SharkLoanRules rules, Npc npc)
    {
        if (!world.HasWork(npc) || npc.AgeYears(world.CurrentDate) < 18 || npc.IsAway || world.Crime?.Holds(npc.Id.Value) == true || world.Organizations!.Of(npc.Id.Value).Any(o => Rackets.Of(world, o) is not null)) return null;
        long daily = Daily(world) * Mouths(world, npc);
        if (Cash(world, npc) >= daily * rules.NeedDays) return null;
        long amount = Math.Min(daily * rules.AskDays, Free(family, rules));
        if (amount < daily) return null;
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home) return OwedBy(world, npc.Id.Value) is null ? amount : null;
        foreach (var member in home.Members) if (OwedBy(world, member.Value) is not null) return null;
        return amount;
    }

    internal static long Due(SharkLoanRules rules, long amount) => amount + (long)Math.Ceiling(amount * rules.MonthlyCharge * rules.TermMonths);

    private static bool Grant(TickContext ctx, Organization family, SharkLoanRules rules, Npc npc, long amount)
    {
        if (!family.TryDebit(new Money(amount))) return false;
        npc.CreditWallet(new Money(amount));
        long due = Due(rules, amount);
        var debts = family.Debts ??= [];
        int at = debts.FindIndex(d => d.Npc > npc.Id.Value);
        debts.Insert(at < 0 ? debts.Count : at, new SharkDebt { Npc = npc.Id.Value, Principal = amount, Balance = due, Charged = due - amount, Installment = (long)Math.Ceiling(due / (double)rules.TermMonths), Tick = ctx.CurrentTick });
        ctx.LogEvent(WorldEventKind.LoanGranted, string.Create(CultureInfo.InvariantCulture, $"{npc.Id.Value}|org-{family.Id}|familia|{npc.Id.Value}|comida|{amount}|{due}|{debts.Find(d => d.Npc == npc.Id.Value)!.Installment}|{rules.TermMonths}|0"),
            sourceSystem: OrganizationMechanic.SourceSystem);
        return true;
    }

    // ---------------------------------------------------------------- quem joga

    /// <summary>O jogador pagou a parcela: o erro diz por que não deu.</summary>
    internal static string? PlayerPays(WorldState world, TickContext ctx, Npc npc, long coins) =>
        OwedBy(world, npc.Id.Value) is not { } owed ? "você já não deve nada a eles"
        : Pay(ctx, owed.Family, npc, owed.Debt, Math.Min(coins, owed.Debt.Balance)) ? null : "você não tem isso agora";

    /// <summary>O jogador disse não, ou deixou passar o prazo.</summary>
    internal static void PlayerMisses(WorldState world, TickContext ctx, Npc npc, Npc collector, long due)
    {
        if (OwedBy(world, npc.Id.Value) is { } owed && collector.IsAlive && owed.Family.Has(collector.Id.Value) && Of(world, owed.Family) is { } rules)
            Miss(world, ctx, rules, owed.Debt, npc, collector, Math.Min(due, owed.Debt.Balance));
    }

    /// <summary>O jogador pediu, a um membro ao lado dele.</summary>
    internal static long? PlayerBorrows(WorldState world, TickContext ctx, Npc npc, Organization family) =>
        Of(world, family) is { } rules && Terms(world, family, rules, npc) is { } amount && Grant(ctx, family, rules, npc, amount) ? amount : null;
}
