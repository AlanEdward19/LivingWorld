using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#360 (AD-306): o aperto de dinheiro da casa, tudo em dado (<c>Shopping.shortfall</c>), a mesma regra para o NPC e para o corpo do jogador. Antes, a aposentada que morava só ficava com 2 moedas do
/// dia 4 ao 7 e passava fome até a aposentadoria. Agora: (1) no balcão, quando o dinheiro da casa não paga a lista do fresco, ela leva o básico barato (arroz, feijão, macarrão: o mantimento seco que não
/// estraga, <c>basic</c>); (2) com a comida acabando e o dinheiro sem pagar nem o básico, o freguês leva fiado na caderneta da venda até o limite (<c>tab</c>); (3) sem fiado e sem um dia de comida coberto,
/// liga para um parente ou para quem tem laço com ela e pede o básico até a renda (<c>ask</c>): quem é pedido decide pelo altruísmo, pelo afeto e pela confiança que tem nela, pelo favor que deve a ela e
/// pelo parentesco, e empresta só do que sobra da própria reserva. A dívida fica no livro (<see cref="FoodLedger.Debts"/>) e é paga quando a renda chega (<see cref="OnIncome"/>: a aposentadoria, o
/// salário), guardando a reserva da casa e o básico de alguns dias; quem paga ganha a confiança de quem emprestou, quem passa da carência a perde. A moeda só muda de mão: o fiado sai do estoque da venda e
/// entra no caixa dela no pagamento.</summary>
public static class Shortfall
{
    private const long HourMs = WorldMillis.PerHour;

    public static ShortfallRules? RulesOf(WorldState world) => Groceries.RulesOf(world)?.Shortfall;

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * HourMs;

    /// <summary>#360: o básico seco na despensa da casa (0 sem o bloco): a ajuda mútua da vila o conta como comida.</summary>
    public static long DryFood(WorldState world, Household household) =>
        RulesOf(world) is { } sf ? household.Stock.GetValueOrDefault(new ResourceType(sf.Basic)) : 0;

    /// <summary>O preço do básico no balcão de <paramref name="store"/> (0: a loja não vende o básico, ou está sem ele).</summary>
    internal static long BasicPrice(ShortfallRules sf, Workplace store)
    {
        var basic = new ResourceType(sf.Basic);
        return store.Stock.GetValueOrDefault(basic) > 0 ? store.Prices.GetValueOrDefault(basic) : 0;
    }

    // ------------------------------------------------------------------------------------------------ (1) o básico e (2) o fiado, no balcão

    /// <summary>#350: a sacola do aperto. <c>Fresh</c>: as unidades do fresco; <c>Paid</c>: as do básico pagas; <c>OnTab</c>: as do básico no fiado; <c>Coins</c>: o que sai da carteira (fresco e básico).</summary>
    internal readonly record struct CounterBuy(long Fresh, long Paid, long OnTab, long Coins);

    /// <summary>O que vai na sacola no aperto: com o dinheiro da casa sem pagar a lista do fresco (<paramref name="want"/> unidades a <paramref name="price"/>), o básico que <paramref name="money"/> paga
    /// e, com a comida da casa acabando, o que falta dele no fiado da venda (fora a entrega: a caderneta é de quem está no balcão). Nulo: não é aperto (a casa paga o fresco) ou não há básico.
    /// #350 (<c>untilIncome</c>): o dinheiro precisa durar até a renda. A casa paga a lista em fresco e ainda a comida que vai comprar antes da renda (e, com a comida acabando, as contas que vencem antes
    /// dela)? Então não é aperto. Senão, pela lista da casa (<paramref name="listed"/>; a do jogador vale como ele pediu) leva só a comida até a renda (o resto espera a renda), em fresco se o dinheiro paga,
    /// senão o fresco até onde ele dá e o resto no básico; sem pagar nem o básico, o dinheiro todo vai no básico e o fiado completa (comer vem antes das contas).</summary>
    internal static CounterBuy? AtCounter(WorldState world, GroceryRules g, Npc npc, Household household, Workplace store, long want, long price, long money, bool delivery, bool listed, long nowMs)
    {
        if (RulesOf(world) is not { } sf || want <= 0) return null;
        long bp = BasicPrice(sf, store);
        bool noBasic = bp <= 0 || bp >= price; // #349: a loja só com o fresco (o supermercado, a feira): a mesma conta, sem ter para onde descer
        if (noBasic && (sf.UntilIncome is null || !listed)) return null; // a quantidade que o jogador pediu, onde só há o fresco: leva o que a carteira paga
        if (noBasic) bp = price;
        money = Math.Max(0, money);
        long stock = store.Stock.GetValueOrDefault(new ResourceType(sf.Basic));
        bool short_ = Groceries.DaysOf(world, g, household, nowMs) < g.Big.BelowDays;
        long need = want, budget = money, fresh = 0;
        if (sf.UntilIncome is { } plan)
        {
            double? days = IncomeInDays(world, household, nowMs);
            long until = days is { } d ? (long)Math.Ceiling(IncomeBudget.FoodUntil(world, g, household, d, plan.ExtraDays, nowMs) - 1e-9) : want;
            long later = Math.Max(0, until - want) * price; // a comida que ainda compra antes da renda, além desta lista
            long bills = short_ ? IncomeBudget.BillsBefore(world, household, days, nowMs) : 0; // fora do aperto a reserva da casa já guarda as contas
            if (HomePlan.HouseMoney(world, npc) - later - bills >= want * price) return null; // a casa paga a lista e o que vem antes da renda: não é aperto
            if (plan.WaitCovered && listed && days is { } left && Groceries.DaysOf(world, g, household, nowMs) >= left) return new CounterBuy(0, 0, 0, 0); // #297 (AD-327): no aperto, a comida de casa chega até a renda: a ida espera ela (nem o básico nem o fiado)
            if (listed) need = Math.Min(want, until);
            budget = Math.Max(0, money - later - bills);
            if (need <= 0) return new CounterBuy(0, 0, 0, 0); // a comida de casa chega até a renda: o resto da lista espera
            long freshStock = store.Stock.GetValueOrDefault(new ResourceType(g.Resource));
            if (budget >= need * price) fresh = need;
            else if (plan.Lean && listed && days is { } until2 && Lean(world, g, household, until2, plan.ExtraDays, want, price, money, bills, nowMs) is { } lean)
                return new CounterBuy(Math.Min(lean, freshStock), 0, 0, Math.Min(lean, freshStock) * price); // #297 (AD-327): a comida até a renda sem a linha, em fresco; o resto espera
            else if (noBasic) return Bare(Math.Min(want, (long)Math.Ceiling(IncomeBudget.FoodUntil(world, g, household, days ?? 1, plan.ExtraDays, nowMs, line: false) - 1e-9)), freshStock, price, money);
            else if (budget >= need * bp) fresh = (budget - need * bp) / (price - bp);
            else budget = money; // nem o básico até a renda: o dinheiro todo vai na comida
            fresh = Math.Min(fresh, freshStock);
        }
        else if (HomePlan.HouseMoney(world, npc) >= want * price) return null; // a casa paga a lista do fresco: não é aperto

        long rest = need - fresh;
        long paid = Math.Min(rest, Math.Min(stock, Math.Max(0, budget - fresh * price) / bp));
        long onTab = 0;
        if (!delivery && paid < rest && short_)
            onTab = Math.Min(rest - paid, Math.Min(stock - paid, TabRoom(world, sf, npc, store, nowMs) / bp));
        if (fresh + paid + onTab <= 0) return sf.UntilIncome is null ? null : new CounterBuy(0, 0, 0, 0);
        return new CounterBuy(fresh, paid, onTab, fresh * price + paid * bp);
    }

    /// <summary>#349: sem o básico na loja e sem dinheiro para a comida até a renda e as contas, a comida que se come até lá vem antes das contas; o resto da lista espera.</summary>
    private static CounterBuy Bare(long bare, long stock, long price, long money)
    {
        long fresh = Math.Max(0, Math.Min(bare, Math.Min(stock, money / price)));
        return new CounterBuy(fresh, 0, 0, fresh * price);
    }

    /// <summary>#297 (AD-327, <c>untilIncome.lean</c>): as unidades da comida até a renda e da ida depois dela, sem a linha da compra grande, se o dinheiro (menos o que ainda compra antes da renda além
    /// desta lista e as contas que vencem antes) as paga em fresco; nulo se nem isso dá (o básico e o fiado decidem) ou se a comida de casa já chega lá.</summary>
    private static long? Lean(WorldState world, GroceryRules g, Household household, double days, double extraDays, long want, long price, long money, long bills, long nowMs)
    {
        long bare = (long)Math.Ceiling(IncomeBudget.FoodUntil(world, g, household, days, extraDays, nowMs, line: false) - 1e-9);
        long take = Math.Min(want, bare);
        if (take <= 0) return null;
        long budget = money - Math.Max(0, bare - want) * price - bills;
        return budget >= take * price ? take : null;
    }

    /// <summary>O fiado aberto de <paramref name="npc"/> na venda <paramref name="store"/>, se há.</summary>
    private static FoodDebt? TabOf(WorldState world, long npc, long store)
    {
        if (world.Food?.Debts is not { Count: > 0 } debts) return null;
        foreach (var d in debts)
            if (d.Tab && d.Borrower == npc && d.Store == store) return d;
        return null;
    }

    /// <summary>Quanto <paramref name="npc"/> ainda pode pôr na caderneta de <paramref name="store"/>: o limite do dado menos o que deve ali. 0 sem o fiado no dado, para quem nunca comprou comida (não é
    /// freguês) e para quem passou da carência com a conta aberta.</summary>
    public static long TabRoom(WorldState world, ShortfallRules sf, Npc npc, Workplace store, long nowMs)
    {
        if (sf.Tab is not { } tab || npc.Household is not { } hid || world.Food?.Of(hid.Value) is not { Bought: > 0 }) return 0;
        var open = TabOf(world, npc.Id.Value, store.Id.Value);
        if (open is not null && nowMs - open.SinceMs > (long)(tab.GraceDays * DayMs(world))) return 0;
        return Math.Max(0, tab.Limit - (open?.Owed ?? 0));
    }

    /// <summary>Põe <paramref name="coins"/> na caderneta de <paramref name="npc"/> na venda (a conta abre agora, ou soma na aberta).</summary>
    internal static void ChargeTab(WorldState world, Npc npc, Workplace store, long coins, long nowMs)
    {
        if (coins <= 0) return;
        var debts = world.FoodLedger().Debts ??= [];
        if (TabOf(world, npc.Id.Value, store.Id.Value) is { } open) { open.Owed += coins; open.Lent += coins; }
        else debts.Add(new FoodDebt { Borrower = npc.Id.Value, Tab = true, Store = store.Id.Value, Owed = coins, Lent = coins, SinceMs = nowMs });
        world.FoodChanged();
    }

    // ------------------------------------------------------------------------------------------------ (3) o pedido de ajuda

    /// <summary>Antes de sair, a casa sem dinheiro para uma unidade do fresco e com a comida acabando vê o que cobre: o básico que o dinheiro paga e o fiado da venda; com menos de um dia coberto, pede
    /// ajuda (<see cref="Ask"/>). Verdadeiro se, no fim, dá para trazer ao menos uma unidade (do básico, do fiado ou do fresco com o que emprestaram).</summary>
    internal static bool Cover(WorldState world, TickContext ctx, GroceryRules g, Npc npc, Household household, Workplace store, long price, long nowMs)
    {
        if (RulesOf(world) is not { } sf) return false;
        long bp = BasicPrice(sf, store);
        long unit = bp is > 0 && bp < price ? bp : price;
        long tab = bp > 0 ? TabRoom(world, sf, npc, store, nowMs) : 0;
        long spendable = Groceries.Spendable(world, g, npc, household, nowMs);
        double perDay = Groceries.PerDay(g, household);
        if ((spendable + tab) / unit < perDay && Need(world, g, sf, npc, household, unit, nowMs) is > 0 and var need)
        {
            Ask(world, ctx, npc, household, need, nowMs);
            spendable = Groceries.Spendable(world, g, npc, household, nowMs);
        }

        return spendable >= unit || tab >= unit;
    }

    /// <summary>O que pedir: o básico (ou o fresco, sem ele) da casa até a renda chegar, mais o dia dela, no máximo <c>ask.days</c>, menos o dinheiro da casa.</summary>
    private static long Need(WorldState world, GroceryRules g, ShortfallRules sf, Npc npc, Household household, long unit, long nowMs)
    {
        if (sf.Ask is not { } ask) return 0;
        double days = Math.Min(ask.Days, IncomeInDays(world, household, nowMs) is { } d ? d + 1 : ask.Days);
        return (long)Math.Ceiling(days * Groceries.PerDay(g, household) - 1e-9) * unit - HomePlan.HouseMoney(world, npc);
    }

    /// <summary>Em quantos dias a próxima renda da casa chega: a aposentadoria de quem tem a idade (o dia e a hora das contas) ou, para quem tem emprego, o salário do próximo turno (um dia). Nulo: sem
    /// renda à vista.</summary>
    public static double? IncomeInDays(WorldState world, Household household, long nowMs)
    {
        if (CareerWork.CatalogOf(world) is not { } catalog) return null;
        double? best = null;
        long dayMs = DayMs(world);
        foreach (var id in household.Members)
        {
            if (world.FindNpc(id) is not { IsAlive: true } m) continue;
            if (world.Careers?.JobOf(m.Id.Value) is not null) best = Math.Min(best ?? 1, 1);
            if (catalog.Pension is not { } p || m.AgeYears(world.CurrentDate) < p.MinAgeYears) continue;
            long day = Math.Max(p.FirstDay, nowMs / dayMs);
            long at = 0;
            for (int k = 0; k <= p.EveryDays + 1; k++, day++)
            {
                if ((day - p.FirstDay) % p.EveryDays != 0) continue;
                at = day * dayMs + catalog.Rules.BillHour * HourMs;
                if (at > nowMs) break;
            }

            if (at > nowMs) best = Math.Min(best ?? double.MaxValue, (at - nowMs) / (double)dayMs);
        }

        return best;
    }

    /// <summary>#360: <paramref name="npc"/> liga pedindo <paramref name="need"/> moedas: aos parentes primeiro, depois a quem tem laço com ela (o afeto dele por ela, do maior), um de cada vez, até alguém
    /// emprestar. Não se pede de novo antes de <c>ask.everyHours</c> (a casa inteira), nem a quem ainda se deve, nem a quem dorme, nem com um pedido ainda esperando resposta. Quem é pedido empresta até
    /// <c>share</c> do que tem acima da reserva da casa dele, se aceitar pela chance do dado (o RNG semeado). O corpo de um jogador (com <c>ask.answerHours</c>) é pedido pela mesma ordem, mas quem decide é
    /// o jogador: o pedido fica esperando (<see cref="Answer"/>) e a ligação para aí. Devolve quem emprestou e quanto, ou nulo.</summary>
    public static (Npc Lender, long Amount)? Ask(WorldState world, TickContext ctx, Npc npc, Household household, long need, long nowMs)
    {
        if (RulesOf(world) is not { Ask: { } ask } || need <= 0 || FoodSpoilage.Open(world, household, nowMs) is not { } house) return null;
        if (house.AskedMs > 0 && nowMs - house.AskedMs < (long)(ask.EveryHours * HourMs) || Waiting(world, household)) return null;
        house.AskedMs = nowMs;
        world.FoodChanged();
        return Call(world, ctx.OneShot, ask, npc, household, need, nowMs, null);
    }

    /// <summary>A ligação: os de <see cref="Lenders"/> em ordem, menos os de <paramref name="tried"/> (que já recusaram), até alguém emprestar ou o corpo de um jogador ficar de responder.</summary>
    private static (Npc Lender, long Amount)? Call(WorldState world, Func<string, WorldRng> roll, ShortfallAsk ask, Npc npc, Household household, long need, long nowMs, List<long>? tried)
    {
        foreach (var (lender, kin) in Lenders(world, ask, npc, household))
        {
            if (tried?.Contains(lender.Id.Value) == true) continue;
            long spare = Spare(world, ask, lender, nowMs);
            if (spare <= 0) continue; // sem sobra, ele nem tem como: diz que não pode, sem sorteio
            long amount = Math.Min(need, spare);
            if (lender.ControllerId is not null) // o jogador decide: o cliente pergunta, e a resposta (ou o prazo) segue a ligação
            {
                (world.FoodLedger().Requests ??= []).Add(new FoodLoanRequest
                {
                    Borrower = npc.Id.Value,
                    Lender = lender.Id.Value,
                    Need = need,
                    Amount = amount,
                    AtMs = nowMs,
                    UntilMs = nowMs + (long)(ask.AnswerHours * HourMs),
                    Tried = tried is { Count: > 0 } ? [.. tried] : null,
                });
                world.FoodChanged();
                Say(world, npc, lender, nowMs, "asked", amount);
                return null;
            }

            world.Relationships.TryGetValue(new RelationshipKey(lender.Id, npc.Id), out var rel);
            double chance = ask.Base + ask.Altruism * (lender.Personality.Altruism - 50) / 50.0 + ask.Affection * (rel?.Affection ?? 0) / 100.0
                + ask.Trust * (rel?.Trust ?? 0) / 100.0 + ask.Favor * (rel?.Debt ?? 0) / 100.0 + (kin ? ask.Kin : 0);
            if (roll($"shortfall-ask-{npc.Id.Value}-{lender.Id.Value}-{nowMs}").NextDouble() >= Math.Clamp(chance, 0, 1))
            {
                Say(world, npc, lender, nowMs, "refused", 0);
                (tried ??= []).Add(lender.Id.Value);
                continue;
            }

            if (Lend(world, ask, npc, lender, amount, nowMs)) return (lender, amount);
        }

        return null;
    }

    /// <summary>O empréstimo, a mesma regra para quem emprestou ser NPC ou jogador: a moeda passa de carteira, a dívida entra no livro, quem recebeu gosta mais de quem ajudou e fica devendo o favor.</summary>
    private static bool Lend(WorldState world, ShortfallAsk ask, Npc npc, Npc lender, long amount, long nowMs)
    {
        if (amount <= 0 || !lender.TryDebitWallet(new Money(amount)).IsSuccess) return false;
        npc.CreditWallet(new Money(amount));
        (world.FoodLedger().Debts ??= []).Add(new FoodDebt { Borrower = npc.Id.Value, Lender = lender.Id.Value, Owed = amount, Lent = amount, SinceMs = nowMs });
        long hours = world.CurrentDate.TotalHours;
        var mine = world.GetOrCreateRelationship(new RelationshipKey(npc.Id, lender.Id), hours);
        mine.Shift(RelationshipAxis.Affection, ask.Gratitude); // quem foi ajudado passa a gostar mais de quem ajudou
        mine.Shift(RelationshipAxis.Debt, ask.Debt); // e fica devendo o favor (a reciprocidade: quando ele precisar, ela empresta com mais boa vontade)
        world.FoodChanged();
        Say(world, npc, lender, nowMs, "lent", amount);
        return true;
    }

    /// <summary>A casa tem um pedido esperando a resposta de um jogador (não liga de novo enquanto espera).</summary>
    private static bool Waiting(WorldState world, Household household)
    {
        if (world.Food?.Requests is not { Count: > 0 } list) return false;
        foreach (var r in list)
            if (world.FindNpc(new NpcId(r.Borrower))?.Household == household.Id) return true;
        return false;
    }

    /// <summary>Os pedidos de ajuda esperando a resposta do corpo <paramref name="lender"/> (a oferta "loan" da roda do jogador).</summary>
    public static IEnumerable<FoodLoanRequest> RequestsTo(WorldState world, long lender)
    {
        if (world.Food?.Requests is not { Count: > 0 } list) yield break;
        foreach (var r in list)
            if (r.Lender == lender) yield return r;
    }

    /// <summary>#360: o jogador responde ao pedido de <paramref name="borrower"/>: empresta (o que pediu, até o que tem na carteira; a mesma dívida, gratidão e favor do NPC) ou recusa (a ligação segue
    /// para o próximo da lista, como na recusa de um NPC). Devolve o motivo de não poder ou nulo.</summary>
    public static string? Answer(WorldState world, TickContext ctx, Npc lender, long borrower, bool lend, long nowMs)
    {
        if (RulesOf(world) is not { Ask: { } ask } || world.Food?.Requests is not { } list || list.FindIndex(r => r.Lender == lender.Id.Value && r.Borrower == borrower) is not (>= 0 and var i))
            return "o pedido não está mais de pé";
        var req = list[i];
        if (world.FindNpc(new NpcId(borrower)) is not { IsAlive: true } npc) { Drop(world, req); return "quem pediu já não está"; }
        if (lend)
        {
            long amount = Math.Min(req.Amount, lender.Wallet.Amount);
            if (amount <= 0) return "sem dinheiro na carteira para emprestar";
            Drop(world, req);
            Lend(world, ask, npc, lender, amount, nowMs);
            return null;
        }

        Drop(world, req);
        Declined(world, ctx.OneShot, ask, req, npc, lender, nowMs, "refused");
        return null;
    }

    private static void Drop(WorldState world, FoodLoanRequest req)
    {
        if (world.Food?.Requests is not { } list) return;
        list.Remove(req);
        if (list.Count == 0) world.Food.Requests = null;
        world.FoodChanged();
    }

    /// <summary>O jogador recusou (ou não respondeu no prazo): a recusa é dita e quem pediu liga para os seguintes da lista.</summary>
    private static void Declined(WorldState world, Func<string, WorldRng> roll, ShortfallAsk ask, FoodLoanRequest req, Npc npc, Npc? lender, long nowMs, string key)
    {
        Say(world, npc, lender, nowMs, Groceries.RulesOf(world)?.Texts?.ContainsKey(key) == true ? key : "refused", 0);
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return;
        var tried = req.Tried ?? [];
        tried.Add(req.Lender);
        Call(world, roll, ask, npc, household, req.Need, nowMs, tried);
    }

    /// <summary>Quem pode ser pedido, na ordem de quem liga: os parentes vivos fora da casa (pais, filhos, irmãos), depois quem tem afeto por ela de ao menos <c>minAffection</c> (do maior; o id desempata),
    /// todos adultos, acordados e sem conta aberta com ela; o corpo de um jogador só com <c>ask.answerHours</c> no dado.</summary>
    private static List<(Npc Lender, bool Kin)> Lenders(WorldState world, ShortfallAsk ask, Npc npc, Household household)
    {
        var list = new List<(Npc Lender, bool Kin, double Affection)>();
        int minAge = Groceries.RulesOf(world)?.Groceries?.MinAgeYears ?? 16;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (other.Household == npc.Household || other.CurrentAction == ActionType.Sleep || other.AgeYears(world.CurrentDate) < minAge) continue;
            if (other.ControllerId is not null && (ask.AnswerHours <= 0 || RequestsTo(world, other.Id.Value).Any())) continue; // o corpo do jogador só com o prazo da resposta no dado, um pedido por vez
            bool kin = IsKin(npc, other);
            double affection = world.Relationships.TryGetValue(new RelationshipKey(other.Id, npc.Id), out var rel) ? rel.Affection : 0;
            if (!kin && affection < Math.Max(ask.MinAffection, 1e-9)) continue;
            if (Owes(world, npc.Id.Value, other.Id.Value)) continue; // ainda deve a ele: não pede de novo
            list.Add((other, kin, affection));
        }

        list.Sort((a, b) => a.Kin != b.Kin ? (a.Kin ? -1 : 1) : a.Affection != b.Affection ? b.Affection.CompareTo(a.Affection) : a.Lender.Id.Value.CompareTo(b.Lender.Id.Value));
        return list.ConvertAll(x => (x.Lender, x.Kin));
    }

    private static bool IsKin(Npc a, Npc b) =>
        a.MotherId == b.Id || a.FatherId == b.Id || b.MotherId == a.Id || b.FatherId == a.Id
        || (a.MotherId is { } mother && mother == b.MotherId) || (a.FatherId is { } father && father == b.FatherId);

    private static bool Owes(WorldState world, long borrower, long lender)
    {
        if (world.Food?.Debts is not { Count: > 0 } debts) return false;
        foreach (var d in debts)
            if (!d.Tab && d.Borrower == borrower && d.Lender == lender) return true;
        return false;
    }

    /// <summary>O que <paramref name="lender"/> pode emprestar: <c>share</c> do que a casa dele tem acima da reserva dela (as contas, a meta), até a carteira dele.</summary>
    private static long Spare(WorldState world, ShortfallAsk ask, Npc lender, long nowMs)
    {
        long reserve = HomePlan.Of(world)?.Goals is { } goals ? HomePlan.ReserveOf(world, lender, goals, nowMs) : 0;
        return (long)Math.Floor(HomePlan.AboveReserve(world, lender, reserve) * ask.Share);
    }

    /// <summary>#360: o corpo do jogador pede ajuda pela mesma regra (a ordem "Pedir ajuda" de dentro de casa). Devolve o motivo da recusa ou nulo (alguém emprestou, ou o pedido espera a resposta de
    /// outro jogador: <paramref name="waiting"/>).</summary>
    public static string? PlayerAsk(WorldState world, TickContext ctx, Npc npc, long nowMs) => PlayerAsk(world, ctx, npc, nowMs, out _);

    public static string? PlayerAsk(WorldState world, TickContext ctx, Npc npc, long nowMs, out bool waiting)
    {
        waiting = false;
        if (RulesOf(world) is not { Ask: { } ask } sf || Groceries.RulesOf(world)?.Groceries is not { } g) return "o cenário não tem o pedido de ajuda";
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return "sem casa";
        if (!CanAsk(world, npc, nowMs)) return "a casa ainda tem comida ou dinheiro para ela";
        if (world.Food?.Of(hid.Value) is { AskedMs: > 0 } house && nowMs - house.AskedMs < (long)(ask.EveryHours * HourMs)) return "já pediu ajuda há pouco";
        long unit = Groceries.MarketOf(world, g) is { } store && BasicPrice(sf, store) is > 0 and var bp ? bp : Groceries.FreshPrice(world, g);
        long need = unit > 0 ? Need(world, g, sf, npc, household, unit, nowMs) : 0;
        if (need <= 0) return "a casa ainda tem dinheiro para a comida";
        if (Ask(world, ctx, npc, household, need, nowMs) is not null) return null;
        waiting = Waiting(world, household);
        return waiting ? null : "ninguém pôde emprestar agora";
    }

    /// <summary>A casa de <paramref name="npc"/> está no aperto em que se pede ajuda: com a comida abaixo da linha da compra grande e sem dinheiro para um dia de comida fresca. Só lê o mundo.</summary>
    public static bool CanAsk(WorldState world, Npc npc, long nowMs)
    {
        if (RulesOf(world) is not { Ask: not null } || Groceries.RulesOf(world)?.Groceries is not { } g || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return false;
        long price = Groceries.FreshPrice(world, g);
        return price > 0 && Groceries.DaysOf(world, g, household, nowMs) < g.Big.BelowDays && HomePlan.HouseMoney(world, npc) < price * Groceries.PerDay(g, household);
    }

    // ------------------------------------------------------------------------------------------------ a renda paga a dívida

    /// <summary>#360: a renda de <paramref name="npc"/> chegou (a aposentadoria, o salário): paga o que deve do aperto, da conta mais antiga à mais nova, guardando a reserva da casa (as contas e a meta)
    /// e o básico de <c>keepDays</c> dias; o resto espera a próxima renda. O fiado vai ao caixa da venda; o empréstimo, à carteira de quem emprestou, que passa a confiar mais.</summary>
    public static void OnIncome(WorldState world, Npc npc, long nowMs)
    {
        if (world.Food?.Requests is { Count: > 0 } asked) // a renda chegou: o pedido ainda sem resposta já não é preciso
            foreach (var r in asked.Where(r => r.Borrower == npc.Id.Value).ToList()) Drop(world, r);
        if (world.Food?.Debts is not { Count: > 0 } debts || RulesOf(world) is not { } sf || Groceries.RulesOf(world)?.Groceries is not { } g) return;
        bool any = false;
        foreach (var d in debts)
            if (d.Borrower == npc.Id.Value) { any = true; break; }
        if (!any) return;
        Pay(world, sf, npc, debts, FreeToPay(world, sf, g, npc, nowMs), null, nowMs);
    }

    /// <summary>O que <paramref name="npc"/> pode pagar das dívidas agora sem descer da reserva da casa (as contas e a meta) nem do básico de <c>keepDays</c> dias: a mesma conta da renda.</summary>
    private static long FreeToPay(WorldState world, ShortfallRules sf, GroceryRules g, Npc npc, long nowMs)
    {
        long keep = HomePlan.Of(world)?.Goals is { } goals ? HomePlan.ReserveOf(world, npc, goals, nowMs) : 0;
        if (npc.Household is { } hid && world.FindHousehold(hid) is { } household && Groceries.MarketOf(world, g) is { } market)
            keep += (long)Math.Ceiling(sf.KeepDays * Groceries.PerDay(g, household) - 1e-9) * (BasicPrice(sf, market) is > 0 and var bp ? bp : Groceries.FreshPrice(world, g));
        return HomePlan.AboveReserve(world, npc, keep);
    }

    /// <summary>Paga, da conta mais antiga à mais nova, até <paramref name="free"/> moedas das dívidas de <paramref name="npc"/> (só as com <paramref name="onlyLender"/>, se dado): o fiado ao caixa da venda,
    /// o empréstimo à carteira de quem emprestou, que confia mais quando a conta fecha. Devolve quanto pagou. A mesma regra para a renda (<see cref="OnIncome"/>) e para o acerto em pessoa (#455).</summary>
    private static long Pay(WorldState world, ShortfallRules sf, Npc npc, List<FoodDebt> debts, long free, long? onlyLender, long nowMs)
    {
        long paid = 0;
        for (int i = 0; i < debts.Count && free > 0; i++)
        {
            var d = debts[i];
            if (d.Borrower != npc.Id.Value || onlyLender is { } only && (d.Tab || d.Lender != only)) continue;
            long pay = Math.Min(free, d.Owed);
            if (!npc.TryDebitWallet(new Money(pay)).IsSuccess) break;
            Npc? lender = null;
            if (d.Tab)
            {
                if (world.FindWorkplace(new WorkplaceId(d.Store)) is { } store) store.CreditTreasury(new Money(pay));
                else if (world.FindCity(npc.City) is { } city) city.CreditTreasury(new Money(pay));
            }
            else if (world.FindNpc(new NpcId(d.Lender)) is { } l) { lender = l; l.CreditWallet(new Money(pay)); }

            d.Owed -= pay;
            free -= pay;
            paid += pay;
            if (d.Owed > 0) continue;
            if (lender is not null && sf.Ask is { } ask)
            {
                long hours = world.CurrentDate.TotalHours;
                world.GetOrCreateRelationship(new RelationshipKey(lender.Id, npc.Id), hours).Shift(RelationshipAxis.Trust, ask.RepaidTrust); // pagou: quem emprestou confia mais
                world.GetOrCreateRelationship(new RelationshipKey(npc.Id, lender.Id), hours).Shift(RelationshipAxis.Debt, -ask.Debt); // e o favor está pago
            }

            Say(world, npc, lender, nowMs, d.Tab ? "tabPaid" : "repaid", d.Lent);
        }

        debts.RemoveAll(x => x.Owed <= 0);
        if (debts.Count == 0) world.Food!.Debts = null;
        world.FoodChanged();
        return paid;
    }

    /// <summary>#455: o que <paramref name="borrower"/> deve a <paramref name="lender"/> do aperto (sem o fiado da venda).</summary>
    public static long OwedTo(WorldState world, long borrower, long lender)
    {
        long sum = 0;
        if (world.Food?.Debts is { Count: > 0 } debts)
            foreach (var d in debts)
                if (!d.Tab && d.Borrower == borrower && d.Lender == lender) sum += d.Owed;
        return sum;
    }

    /// <summary>#455: <paramref name="borrower"/> acerta em pessoa com <paramref name="lender"/>: <paramref name="ownWallet"/> verdadeiro (quem deve escolheu pagar: até o que tem na carteira) ou
    /// falso (quem emprestou cobrou: só o que a renda pagaria, sem descer da reserva da casa). Mesmos efeitos do pagamento pela renda. Devolve quanto pagou (0: nada).</summary>
    public static long Settle(WorldState world, Npc borrower, Npc lender, bool ownWallet, long nowMs)
    {
        if (world.Food?.Debts is not { Count: > 0 } debts || RulesOf(world) is not { } sf || Groceries.RulesOf(world)?.Groceries is not { } g) return 0;
        long free = ownWallet ? borrower.Wallet.Amount : FreeToPay(world, sf, g, borrower, nowMs);
        return free <= 0 || OwedTo(world, borrower.Id.Value, lender.Id.Value) <= 0 ? 0 : Pay(world, sf, borrower, debts, free, lender.Id.Value, nowMs);
    }

    /// <summary>De hora em hora, só com conta aberta: a dívida de quem morreu se perde; o empréstimo passado da carência tira a confiança de quem emprestou (uma vez); o pedido ao jogador passado do prazo
    /// da resposta conta como recusa (a ligação segue para os seguintes).</summary>
    public static void Hourly(WorldState world, long nowMs)
    {
        if (world.Food?.Requests is { Count: > 0 } asked && RulesOf(world)?.Ask is { } rules)
            foreach (var r in asked.Where(r => r.UntilMs <= nowMs || world.FindNpc(new NpcId(r.Borrower)) is not { IsAlive: true } || world.FindNpc(new NpcId(r.Lender)) is not { IsAlive: true }).ToList())
            {
                Drop(world, r);
                if (world.FindNpc(new NpcId(r.Borrower)) is { IsAlive: true } borrower)
                    Declined(world, world.Rng.OneShot, rules, r, borrower, world.FindNpc(new NpcId(r.Lender)), nowMs, "noAnswer");
            }

        if (world.Food?.Debts is not { Count: > 0 } debts || RulesOf(world) is not { } sf) return;
        bool changed = false;
        for (int i = debts.Count - 1; i >= 0; i--)
        {
            var d = debts[i];
            bool gone = world.FindNpc(new NpcId(d.Borrower)) is not { IsAlive: true } || !d.Tab && world.FindNpc(new NpcId(d.Lender)) is not { IsAlive: true };
            if (gone) { debts.RemoveAt(i); changed = true; continue; }
            if (d.Late || d.Tab || sf.Ask is not { } ask || nowMs - d.SinceMs <= (long)(ask.GraceDays * DayMs(world))) continue;
            d.Late = true;
            world.GetOrCreateRelationship(new RelationshipKey(new NpcId(d.Lender), new NpcId(d.Borrower)), world.CurrentDate.TotalHours).Shift(RelationshipAxis.Trust, ask.LateTrust);
            changed = true;
        }

        if (debts.Count == 0) world.Food!.Debts = null;
        if (changed) world.FoodChanged();
    }

    /// <summary>O que <paramref name="npc"/> deve do aperto agora (o fiado e os empréstimos), para a ficha.</summary>
    public static long OwedBy(WorldState world, long npc)
    {
        long sum = 0;
        if (world.Food?.Debts is { Count: > 0 } debts)
            foreach (var d in debts)
                if (d.Borrower == npc) sum += d.Owed;
        return sum;
    }

    /// <summary>O aviso (o texto de <c>Shopping.texts</c>) na casa de quem pediu e na de quem emprestou, se é a de quem o jogador conduz (como os avisos da ida ao mercado).</summary>
    internal static void Say(WorldState world, Npc npc, Npc? lender, long nowMs, string key, long coins)
    {
        if (Groceries.RulesOf(world)?.Texts?.GetValueOrDefault(key) is not { } text) return;
        string line = text.Replace("{who}", npc.Name).Replace("{lender}", lender?.Name ?? "")
            .Replace("{coins}", coins.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("{owed}", OwedBy(world, npc.Id.Value).ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var who in lender is null ? [npc] : new[] { npc, lender })
            if (who.Household is { } hid && world.FindHousehold(hid) is { } household && household.Members.Any(m => world.FindNpc(m)?.ControllerId is not null))
                HomePlan.Note(world, who, nowMs, line);
    }
}
