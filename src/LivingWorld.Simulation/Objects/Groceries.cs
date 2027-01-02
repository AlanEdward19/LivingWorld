using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#298 (AD-279): a casa vai ao mercado, tudo em dado (<c>Shopping</c> do catálogo). A casa sabe quantos dias de comida tem (o estoque que não estragou, a refeição pronta incluída, pelo
/// que cada morador come por dia) e quanto fresco resta; abaixo da linha da compra grande (ou passada a semana desde a última) alguém vai fazer a compra da semana, e quando acaba o perecível antes
/// disso faz uma ida rápida só por ele. Vai a pé pelo caminho comum das idas às lojas (<see cref="ShopTrip"/>: fora do mapa, a loja aberta na chegada, sem turno antes da volta, sem a refeição da casa
/// para começar), compra no balcão pela lista (o que falta para a meta, o que cabe na geladeira e no freezer, o que a carteira paga acima da reserva; sem comida em casa a reserva não segura) e guarda
/// na volta (<see cref="FoodSpoilage.Stash"/>: a geladeira recebe o que se come antes de passar, o resto vai ao freezer). A moeda vai da carteira ao caixa, o estoque sai da loja. Também: a caixa
/// d'água enche da rede e o fornecedor repõe as lojas. A mesma regra para o jogador (pela ordem <see cref="PlayerGo"/>) e para o NPC.</summary>
public static class Groceries
{
    private const long MinuteMs = 60_000L;

    public static ShoppingRules? RulesOf(WorldState world) => HomeLife.Catalog(world)?.Shopping;

    private static GroceryRules? Of(WorldState world) => RulesOf(world)?.Groceries;

    /// <summary>A casa sem o que comer: menos de um quarto de dia de comida.</summary>
    internal const double EmptyDays = 0.25;

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;

    /// <summary>A casa desta pessoa faz as compras pelo mercado do sandbox (o caminho da vila, AD-148, não a leva à banca). #908, #1141: a ida da lista sai da porta de casa (<see cref="Shop"/>);
    /// quem não tem casa (o abrigo da #831 não tem despensa nem torneira), ou nem domicílio, não tem porta de onde sair, e vai à banca a pé pelo caminho da vila. Antes a vontade de comprar virava cama ou ficar à toa, e ele morria de sede e
    /// fome ao lado do mercado, com dinheiro no bolso. #1426: sem moradia conta por qualquer motivo (quem se separou, chegou de outra cidade), não só para quem foi despejado.</summary>
    public static bool Handles(WorldState world, Npc npc) =>
        npc.ExtraNeeds is not null && Of(world) is not null && npc.Household is { } h && world.FindHousehold(h) is { Dwelling: not null };

    /// <summary>#1426: neste mundo come-se, bebe-se e compra-se a partir de uma casa de verdade: sem moradia a família está na rua, mesmo sem despejo.</summary>
    internal static bool NeedsDwelling(WorldState world) => Of(world) is not null;

    /// <summary>A pessoa está no mercado (fora do mapa).</summary>
    public static bool IsAway(WorldState world, Npc npc) => world.Food is { Out: > 0 } food && npc.Household is { } h && food.TripOf(h.Value, npc.Id.Value) is not null;

    // ------------------------------------------------------------------------------------------------ a lista

    private static double FreshShare(WorldState world, GroceryRules g) => FoodSpoilage.RulesOf(world)?.Item(g.Resource)?.Share ?? 1;

    internal static double PerDay(GroceryRules g, Household household) => Math.Max(1, household.Members.Count) * g.PerMemberPerDay;

    /// <summary>#1147: no passo de uma hora, com menos de <paramref name="belowDays"/> dias de comida em casa, o dinheiro da comida de um dia não vai para o gasto de <paramref name="cost"/> que pode esperar (a consulta,
    /// a conta): ele levava as últimas moedas, e a casa passava dias em jejum. Quem paga as duas coisas paga.</summary>
    internal static bool FoodFirst(WorldState world, Npc npc, long cost, double belowDays, long ms) =>
        CriticalNeeds.HourChain(world) && RulesOf(world)?.Groceries is { } g && npc.Household is { } hid && world.FindHousehold(hid) is { } household
        && DaysOf(world, g, household, ms) < belowDays && HomePlan.HouseMoney(world, npc) - cost < PerDay(g, household) * FreshPrice(world, g);

    /// <summary>#1147: a conta atrasada espera a comida do dia (<see cref="FoodFirst"/>), até o aviso de despejo.</summary>
    internal static bool FoodBeforeBill(WorldState world, Npc npc, LivingWorld.Simulation.Careers.BillState bill, long ms) =>
        !bill.EvictWarned && RulesOf(world)?.Groceries is { } g && FoodFirst(world, npc, bill.Open + bill.Fee, g.TopUp.BelowDays, ms);

    /// <summary>Os dias de comida da casa: o que não estragou (a refeição pronta conta; #360: o básico seco também) pelo que a casa come por dia.</summary>
    public static double DaysOf(WorldState world, GroceryRules g, Household household, long ms) =>
        (FoodSpoilage.UsableStock(world, household, g.Resource, ms) + FoodSpoilage.UsableStock(world, household, g.MealResource, ms)
         + (RulesOf(world)?.Shortfall is { } sf ? household.Stock.GetValueOrDefault(new ResourceType(sf.Basic)) : 0)) / PerDay(g, household);

    /// <summary>Os dias de comida fresca fora do freezer (a verdura, o leite, o pão: o que não se congela acaba antes; sem o bloco, toda a comida).</summary>
    internal static double FreshDaysOf(WorldState world, GroceryRules g, Household household, long ms)
    {
        double share = FreshShare(world, g);
        if (share >= 1) return DaysOf(world, g, household, ms);
        return FoodSpoilage.FreshStock(world, household, g.Resource, ms, frozen: false) / (PerDay(g, household) * share);
    }

    /// <summary>A ida que a casa precisa agora: a grande (abaixo da linha ou passada a semana, com algo a comprar), senão a rápida (o fresco acabando ou a comida toda). Nulo: nenhuma.</summary>
    private static GroceryRun? Due(WorldState world, GroceryRules g, Household household, HouseFood house, long ms)
    {
        double days = DaysOf(world, g, household, ms);
        long untilWeek = (house.LastBigMs > 0 ? house.LastBigMs : house.SinceMs) + (long)(g.Big.EveryDays * DayMs(world)) - ms;
        bool rhythm = g.Big.EveryDays > 0 && days < g.Big.TargetDays - 1;
        if (days < g.Big.BelowDays || rhythm && untilWeek <= 0) return g.Big;
        if (rhythm && untilWeek <= (long)(g.Big.EarlyHours * WorldMillis.PerHour) && FreshRunDue(world, g, household, house, ms)) return g.Big; // #349: já que vai pelo fresco, faz a compra da semana
        if (days < g.TopUp.BelowDays || FreshRunDue(world, g, household, house, ms)) return g.TopUp;
        return null;
    }

    /// <summary>A rápida pelo fresco: o fresco fora do freezer abaixo de <c>freshBelowDays</c> e (#382) passados <c>minGapDays</c> desde a volta da última ida. Quem voltou há pouco e tem comida em casa come
    /// o que tem (a aposentada em casa o dia todo voltava a cada dia e meio por três unidades).</summary>
    private static bool FreshRunDue(WorldState world, GroceryRules g, Household household, HouseFood house, long ms) =>
        g.TopUp.FreshBelowDays > 0 && GapPassed(world, g, house, ms)
        && FreshDaysOf(world, g, household, ms) < g.TopUp.FreshBelowDays;

    /// <summary>#382: passados <c>minGapDays</c> desde a volta da última ida (#349: a da feira também conta e também espera).</summary>
    internal static bool GapPassed(WorldState world, GroceryRules g, HouseFood house, long ms) => house.LastRunMs <= 0 || ms - house.LastRunMs >= (long)(g.TopUp.MinGapDays * DayMs(world));

    /// <summary>A lista: o que falta para a meta da ida (só o fresco na ida rápida), sem passar do que cabe na geladeira e no freezer.</summary>
    private static long ListOf(WorldState world, GroceryRules g, GroceryRun run, Household household, HouseFood house, long ms)
    {
        double share = FreshShare(world, g);
        double perDay = PerDay(g, household);
        double want = run.FreshOnly && share < 1
            ? run.TargetDays * perDay * share - FoodSpoilage.FreshStock(world, household, g.Resource, ms, frozen: false)
            : run.TargetDays * perDay - DaysOf(world, g, household, ms) * perDay;
        long units = Math.Max(0, (long)Math.Ceiling(want - 1e-9));
        if (FoodSpoilage.RulesOf(world) is { } rules && house.Storage != SpoilageRules.Room)
        {
            long cold = FoodSpoilage.CapacityOf(world, rules, household, house, house.Storage);
            if (house.Freezer) cold = Sat(cold) + Sat(FoodSpoilage.CapacityOf(world, rules, household, house, SpoilStorage.Freezer));
            long used = 0;
            foreach (var lot in house.Lots) if (lot.Place != SpoilageRules.Room) used += lot.Units;
            long free = Math.Max(0, Sat(cold) - used);
            double fresh = run.FreshOnly ? 1 : share;
            if (fresh > 0) units = Math.Min(units, (long)Math.Floor(free / fresh));
        }

        return units;
    }

    private static long Sat(long capacity) => capacity == long.MaxValue ? long.MaxValue / 4 : capacity;

    /// <summary>O que <paramref name="npc"/> pode gastar: a carteira acima da reserva da casa; com a comida abaixo da linha da compra grande, a reserva não segura (comer vem antes de guardar).
    /// #362: a reserva (as contas e a meta da casa) é guardada uma vez pela casa, não uma em cada carteira: o dinheiro da casa acima dela, até o que vai na carteira de quem vai ao mercado
    /// (antes o casal guardava a conta duas vezes e quem chegava primeiro trazia 1 unidade da compra rápida, 6 da grande, e o outro voltava ao mercado). Quem mora só: como antes.</summary>
    /// <param name="theirs">#694: o que os outros da casa ainda vão pôr na carteira dele (<see cref="HousematesMoney"/>): vai com ele, mas não abre a reserva.</param>
    internal static long Spendable(WorldState world, GroceryRules g, Npc npc, Household household, long ms, long theirs = 0)
    {
        bool short_ = DaysOf(world, g, household, ms) < g.Big.BelowDays;
        long reserve = short_ ? 0 : HomePlan.Of(world)?.Goals is { } goals ? HomePlan.ReserveOf(world, npc, goals, ms) : 0;
        return HomePlan.AboveReserve(world, npc, reserve, theirs);
    }

    /// <summary>#360: o mercado do bairro (aberto ou não) e o preço do alimento da lista nele (0 sem mercado com o que vender).</summary>
    internal static Workplace? MarketOf(WorldState world, GroceryRules g) => Market(world, g, world.CurrentDate.TotalMilliseconds, open: false);

    internal static long FreshPrice(WorldState world, GroceryRules g) => MarketOf(world, g) is { } store ? store.Prices.GetValueOrDefault(new ResourceType(g.Resource)) : 0;

    /// <summary>O mercado do bairro com o alimento no estoque e preço (o primeiro pelo id), aberto em <paramref name="ms"/> se <paramref name="open"/>.</summary>
    private static Workplace? Market(WorldState world, GroceryRules g, long ms, bool open)
    {
        var resource = new ResourceType(g.Resource);
        var careers = CareerWork.CatalogOf(world);
        Workplace? first = null; // a de menor id, sem ordenar todas
        foreach (var w in world.Workplaces)
            if (w.LocationType.Id == g.LocationType && !w.Closed && (first is null || w.Id.Value < first.Id.Value) && w.Stock.GetValueOrDefault(resource) >= 1 && w.Prices.GetValueOrDefault(resource) > 0) first = w;
        return first is not null && open && careers is not null && !CareerWork.PlaceIsOpen(world, careers, g.LocationType, ms) ? null : first; // o horário é do tipo de lugar: o mesmo para todas
    }

    // ------------------------------------------------------------------------------------------------ onde comprar (#349)

    /// <summary>#1505: o nome da placa: o que o mundo deu a este tipo de lugar; sem ele, o do catálogo de empregos.</summary>
    internal static string SignOf(WorldState world, Workplace store) => world.DeclaredNames?.LocationTypes?.GetValueOrDefault(store.LocationType.Id) ?? PlaceName(world, store);

    internal static string PlaceName(WorldState world, Workplace store) => CareerWork.CatalogOf(world)?.PlaceOf(store.LocationType.Id)?.Name ?? "mercado";

    private static GroceryStore? StoreRule(GroceryRules g, int locationType)
    {
        if (g.Stores is { } stores) foreach (var s in stores) if (s.LocationType == locationType) return s;
        return null;
    }

    internal static long WalkMs(WorldState world, GroceryRules g, Npc npc, Workplace store) =>
        StoreRule(g, store.LocationType.Id) is { } rule ? ShopTrip.WalkToMs(world, npc, store, rule.WalkMin) : ShopTrip.WalkMs(world, npc, store, g.WalkMin);

    /// <summary>#296: a ida desta pessoa a esta loja para trazer <paramref name="units"/>: de carro, se é de carro que ela vai agora; senão a pé.</summary>
    private static long GoMs(WorldState world, GroceryRules g, Npc npc, Workplace store, long units, int stayMin, long ms) => ShopTrip.GoMs(world, npc, WalkMs(world, g, npc, store), units, stayMin, ms);

    /// <summary>#349: as lojas com o alimento, da melhor à pior para uma lista de <paramref name="list"/> unidades: o preço da unidade mais o caminho (<c>minuteCost</c>) dividido pelo que ela consegue trazer
    /// dali. A compra grande não vai a quem só vende o fresco, e a casa que hoje achou a feira vazia não volta lá hoje (#1122). O mercado do bairro precisa estar aberto agora; as outras, na chegada. Sem <c>stores</c>, só o mercado.</summary>
    internal static IReadOnlyList<Workplace> Ranked(WorldState world, GroceryRules g, Npc npc, HouseFood house, bool freshOnly, long list, long ms)
    {
        var market = Market(world, g, ms, open: true);
        if (g.Stores is not { } stores) return market is null ? [] : [market];
        var resource = new ResourceType(g.Resource);
        var found = new List<(double Cost, Workplace Store)>();
        if (market is not null) found.Add((Cost(market), market));
        var careers = CareerWork.CatalogOf(world);
        foreach (var rule in stores)
        {
            if (rule.FreshOnly && !freshOnly || rule.Fair?.Sellers is not null && house.FairEmpty > 0 && house.FairDay == ms / DayMs(world) + 1) continue;
            foreach (var w in world.Workplaces)
                if (!w.Closed && w.LocationType.Id == rule.LocationType && w.Stock.GetValueOrDefault(resource) >= 1 && w.Prices.GetValueOrDefault(resource) > 0
                    && (careers is null || CareerWork.PlaceIsOpen(world, careers, rule.LocationType, ms + GoMs(world, g, npc, w, list, g.Big.StayMin, ms))))
                    found.Add((Cost(w), w));
        }

        return found.OrderBy(f => f.Cost).ThenBy(f => f.Store.Id.Value).Select(f => f.Store).ToList();

        double Cost(Workplace w) => w.Prices.GetValueOrDefault(resource)
            + 2.0 * GoMs(world, g, npc, w, list, g.Big.StayMin, ms) / MinuteMs * g.MinuteCost / Math.Max(1, Math.Min(list, w.Stock.GetValueOrDefault(resource)));
    }

    /// <summary>#349: a feira de hoje que vale a ida desta pessoa: aberta na chegada, perto de casa (<c>nearMin</c>), com o fresco da casa abaixo da linha dela e sem ninguém da casa ter ido hoje.</summary>
    private static (Workplace Store, GroceryRun Run)? FairDue(WorldState world, GroceryRules g, Npc npc, Household household, HouseFood house, long ms)
    {
        if (g.Stores is not { } stores || CareerWork.CatalogOf(world) is not { } careers) return null;
        var resource = new ResourceType(g.Resource);
        foreach (var rule in stores)
        {
            if (rule.Fair is not { } fair || house.FairDay == ms / DayMs(world) + 1 || !GapPassed(world, g, house, ms) || !CareerWork.PlaceIsOpen(world, careers, rule.LocationType, ms)
                || FreshDaysOf(world, g, household, ms) >= fair.BelowDays || fair.Sellers is not null && ms < FairSellers.WantMs(world, g, rule, household, ms)) continue; // #1027: na hora desta casa
            foreach (var w in world.Workplaces)
                if (!w.Closed && w.LocationType.Id == rule.LocationType && w.Stock.GetValueOrDefault(resource) >= 1 && w.Prices.GetValueOrDefault(resource) > 0
                    && WalkMs(world, g, npc, w) is var walk && walk <= fair.NearMin * MinuteMs && CareerWork.PlaceIsOpen(world, careers, rule.LocationType, ms + walk)
                    && FairSellers.Expects(world, rule, w, household, house, ms)) // #1122: se a casa conta com quem venda
                    return (w, RunOf(fair));
        }

        return null;
    }

    /// <summary>#349: a feira perto de casa ainda abre hoje e a casa não foi: a ida só pelo fresco espera por ela (quem ainda tem o que comer não compra no mercado ao lado meia hora antes).</summary>
    private static bool FairSoon(WorldState world, GroceryRules g, Npc npc, HouseFood house, long ms)
    {
        if (g.Stores is not { } stores || CareerWork.CatalogOf(world) is not { } careers || house.FairDay == ms / DayMs(world) + 1) return false;
        foreach (var rule in stores)
        {
            if (rule.Fair is not { } fair || careers.PlaceOf(rule.LocationType) is not { } hours) continue;
            long open = ms / DayMs(world) * DayMs(world) + hours.OpenHour * (long)WorldMillis.PerHour;
            if (ms >= (fair.Sellers is null ? open : FairSellers.WantMs(world, g, rule, world.FindHousehold(npc.Household!.Value)!, ms)) || !CareerWork.PlaceIsOpen(world, careers, rule.LocationType, open)) continue;
            foreach (var w in world.Workplaces)
                if (!w.Closed && w.LocationType.Id == rule.LocationType && WalkMs(world, g, npc, w) <= fair.NearMin * MinuteMs
                    && FairSellers.Expects(world, rule, w, world.FindHousehold(npc.Household!.Value)!, house, ms)) return true;
        }

        return false;
    }

    private static GroceryRun RunOf(FairRun fair) => new(fair.BelowDays, fair.TargetDays, fair.StayMin, FreshOnly: true);

    /// <summary>A ida em curso: a da feira (pela regra dela), a grande ou a rápida.</summary>
    private static GroceryRun RunOf(GroceryRules g, GroceryTrip trip, Workplace store) =>
        trip.Fair && StoreRule(g, store.LocationType.Id)?.Fair is { } fair ? RunOf(fair) : trip.Big ? g.Big : g.TopUp;

    /// <summary>#349: a ida à feira, se cabe agora: com fome come antes, na chuva a casa com comida espera, e só com o que sobra da reserva da casa.</summary>
    private static bool GoFair(WorldState world, TickContext ctx, GroceryRules g, Npc npc, Household household, HouseFood house, long nowMs, bool woke)
    {
        if (FairDue(world, g, npc, household, house, nowMs) is not var (store, run) || BodySymptoms.WantsRest(world, npc, nowMs) || RainWaits(world, g, npc, household, nowMs)
            || (HomeLife.Value(world, npc, "hunger", nowMs) ?? 100) < g.LeaveHungerAbove) return false;
        long price = store.Prices.GetValueOrDefault(new ResourceType(g.Resource)), list = ListOf(world, g, run, household, house, nowMs);
        if (list <= 0 || Spendable(world, g, npc, household, nowMs) < price * Math.Max(1, list / 2) || WaitsForIncome(world, g, npc, household, store, list, price, 0, nowMs)
            || ShopTrip.Plan(world, npc, WalkMs(world, g, npc, store), run.StayMin, g.SlackMin, nowMs, store.LocationType.Id, woke: woke) is not { } plan) return false;
        Begin(world, ctx, npc, house, store, big: false, freshOnly: true, 0, plan, delivery: false, nowMs, fair: true);
        return true;
    }

    /// <summary>#349: há banca neste ponto do mapa agora? Um lugar sem prédio das compras ou da comida de fora só tem banca se é a feira, e enquanto ela está aberta; o supermercado e a lanchonete ficam fora do
    /// mapa (o ponto deles é só por onde se vai). Qualquer outro local, sim.</summary>
    public static bool HasStallNow(WorldState world, Workplace store)
    {
        if (store.Building is not null || RulesOf(world) is not { } rules) return true;
        int type = store.LocationType.Id;
        if (rules.MealsOut?.Places.Any(p => p.LocationType == type) == true) return false;
        if (rules.Groceries is not { } g || StoreRule(g, type) is not { } rule) return true;
        return rule.Fair is { } fair && CareerWork.CatalogOf(world) is { } careers && CareerWork.PlaceIsOpen(world, careers, type, world.CurrentDate.TotalMilliseconds)
            && (fair.Sellers is null || FairSellers.StallsAt(world, store, world.CurrentDate.TotalMilliseconds).Count > 0); // #1027: sem quem venda, a barraca não abre
    }

    /// <summary>#349: as outras lojas que o corpo do jogador pode escolher agora (abertas na chegada, com volta antes do turno; a feira, só para quem mora perto): o tipo, o nome, o preço, os minutos da ida, se é de carro (#296) e a lista da casa nela.</summary>
    public static IReadOnlyList<(int Type, string Name, long Price, int GoMin, bool Car, long List)> StoreOffers(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world) is not { Stores: { } stores } g || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household
            || world.Food?.Of(hid.Value) is not { } house) return [];
        var resource = new ResourceType(g.Resource);
        var list = new List<(int, string, long, int, bool, long)>();
        foreach (var rule in stores)
            foreach (var w in world.Workplaces)
            {
                if (w.Closed || w.LocationType.Id != rule.LocationType || w.Stock.GetValueOrDefault(resource) < 1 || w.Prices.GetValueOrDefault(resource) <= 0) continue;
                var run = rule.Fair is { } at ? RunOf(at) : g.Big;
                long walk = WalkMs(world, g, npc, w), units = ListOf(world, g, run, household, house, nowMs);
                long go = rule.Fair is null ? GoMs(world, g, npc, w, units, run.StayMin, nowMs) : walk;
                if (rule.Fair is { } fair && walk > fair.NearMin * MinuteMs || ShopTrip.Plan(world, npc, go, run.StayMin, g.SlackMin, nowMs, rule.LocationType, ordered: true) is null) continue;
                list.Add((rule.LocationType, PlaceName(world, w), w.Prices.GetValueOrDefault(resource), (int)Math.Ceiling(go / (double)MinuteMs), go < walk, units));
            }

        return list;
    }

    // ------------------------------------------------------------------------------------------------ a ida

    /// <summary>Quem ninguém conduz, em casa e acordado, adulto, vê a lista da casa e, com alguma ida devida e ninguém da casa no mercado, sai para ela (a grande; sem tempo para ela, a rápida, se
    /// também devida). Com fome e comida em casa, come antes. Quem está de cama pela doença (ou não tem como ir) e vê a casa quase sem comida pede a entrega do mercado (<c>delivery</c>).
    /// Verdadeiro se saiu ou pediu.</summary>
    /// <param name="starving">#908: o corpo conduzido, parado numa forma (#958), que a fome já está matando: vai como o corpo livre iria.</param>
    public static bool Shop(WorldState world, TickContext ctx, Npc npc, long nowMs, bool woke = false, bool starving = false)
    {
        if (Of(world) is not { } g || !Decides(world, npc, starving) || !npc.IsAlive || !OldEnough(world, g, npc) || !CriticalNeeds.AtHomeNow(world, npc) || CareerWork.IsAway(world, npc)) return false;
        if (FairSellers.TryGo(world, ctx, g, npc, nowMs, woke)) return true; // #1027: vender na feira de hoje
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household || world.Food?.Of(hid.Value) is not { Trip: null } house) return false;
        if (CriticalNeeds.HourChain(world) && household.Members.Count > 1 && DaysOf(world, g, household, nowMs) < EmptyDays) // #1147: a despensa vazia de uma casa com mais gente: a compra, que alimenta todos por dias; a refeição de um só se ela não cabe agora
            return RunList(world, ctx, g, npc, household, house, nowMs, woke) || MealsOut.TryGo(world, ctx, g, npc, household, house, nowMs, woke);
        if (MealsOut.TryGo(world, ctx, g, npc, household, house, nowMs, woke) || GoFair(world, ctx, g, npc, household, house, nowMs, woke)) return true; // #349: a refeição de fora e a feira do dia
        return RunList(world, ctx, g, npc, household, house, nowMs, woke);
    }

    /// <summary>A ida da lista da casa (a grande ou a rápida), o pedido de ajuda de quem não tem como pagar e a entrega de quem não pode ir. Verdadeiro se saiu ou pediu.</summary>
    private static bool RunList(WorldState world, TickContext ctx, GroceryRules g, Npc npc, Household household, HouseFood house, long nowMs, bool woke)
    {
        if (Due(world, g, household, house, nowMs) is not { } run) return Craving(world, ctx, g, npc, household, house, nowMs, woke);
        if (run.FreshOnly && DaysOf(world, g, household, nowMs) >= EmptyDays && FairSoon(world, g, npc, house, nowMs)) return false;
        var stores = Ranked(world, g, npc, house, run.FreshOnly, ListOf(world, g, run, household, house, nowMs), nowMs);
        if (stores.Count == 0) return false;
        var store = stores[0];
        long price = store.Prices.GetValueOrDefault(new ResourceType(g.Resource));
        double days = DaysOf(world, g, household, nowMs);
        bool broke = Spendable(world, g, npc, household, nowMs) < price;
        long theirsFor = broke ? price * Math.Max(1, ListOf(world, g, run, household, house, nowMs)) : 0;
        long theirs = broke ? HousematesMoney(world, g, npc, household, theirsFor, price, take: false) : 0; // #694: só conta; muda de mão quando a ida ou a entrega começa
        if (theirs > 0) broke = Spendable(world, g, npc, household, nowMs, theirs) < price;
        if (broke && MarketOf(world, g) is { } tabs) (store, stores) = (tabs, [tabs]); // #349: o básico barato e o fiado são da venda do bairro
        if (broke) // quem não paga uma unidade deixa para outro da casa
        {
            // #360 (AD-306): a casa inteira sem dinheiro para o fresco e com a comida acabando vê o básico barato e o fiado da venda e, sem um dia coberto, pede ajuda antes de sair
            if (HomePlan.HouseMoney(world, npc) >= price || days >= g.Big.BelowDays || !Shortfall.Cover(world, ctx, g, npc, household, store, price, nowMs)) return false;
        }
        bool resting = BodySymptoms.WantsRest(world, npc, nowMs);
        bool tried = !resting && !RainWaits(world, g, npc, household, nowMs) && ((HomeLife.Value(world, npc, "hunger", nowMs) ?? 100) >= g.LeaveHungerAbove || days < EmptyDays); // com fome e comida em casa, come antes de sair; #362: na chuva, a casa com comida espera
        bool empty = g.HungryBelow > 0 && days < 0.25 && !MealUnderWay(world, household); // #404: sem o que comer em casa e ninguém cozinhando ou comendo: a janela da refeição (o hábito ainda não cumprido) não segura a ida
        // #1147: de hora em hora a janela da janta cobre toda a noite livre de quem trabalha, e a manhã de quem entra às 13 h cabe na cama: com menos de um dia de comida, a ida não espera por nenhuma das duas.
        // Os pais comiam o resto da despensa, voltavam a deitar com dinheiro no bolso e saíam até as 22 h: a criança passava o dia numa casa vazia
        bool lastDay = days < g.TopUp.BelowDays && household.Members.Count > 1 && CriticalNeeds.HourChain(world); // quem mora só não deixa ninguém em jejum: dorme, e compra ao acordar
        bool hungry = lastDay || empty && HungryAndEmpty(world, g, npc, days, nowMs); // #404: com fome e a despensa vazia a cama espera a compra
        if (tried)
            foreach (var option in run == g.Big ? new[] { g.Big, g.TopUp } : new[] { g.TopUp })
            {
                if (option == g.TopUp && run == g.Big && days >= g.TopUp.BelowDays && !FreshRunDue(world, g, household, house, nowMs)) break; // a rápida não era devida
                long list = ListOf(world, g, option, household, house, nowMs);
                foreach (var shop in stores)
                {
                    if (list <= 0 || WaitsForIncome(world, g, npc, household, shop, list, shop.Prices.GetValueOrDefault(new ResourceType(g.Resource)), theirs, nowMs)) continue;
                    if (ShopTrip.Plan(world, npc, GoMs(world, g, npc, shop, list, option.StayMin, nowMs), option.StayMin, g.SlackMin, nowMs, shop.LocationType.Id, hungry: hungry, noMeal: empty || lastDay, woke: woke) is not { } plan) continue;
                    if (theirs > 0) HousematesMoney(world, g, npc, household, theirsFor, price, take: true);
                    Begin(world, ctx, npc, house, shop, option == g.Big, option.FreshOnly, 0, plan, delivery: false, nowMs);
                    return true;
                }
            }

        if (stores.Count > 1 || store.LocationType.Id != g.LocationType) // a entrega é do mercado do bairro
        {
            if (Market(world, g, nowMs, open: true) is not { } near) return false;
            store = near;
            price = store.Prices.GetValueOrDefault(new ResourceType(g.Resource));
        }

        // a entrega: quem está de cama, ou quis ir e não teve como (o turno, a loja fechando na chegada), com a casa quase sem comida; a refeição para começar e a cama esperam
        bool cannotGo = resting || tried && (empty || !HomePlan.MealAtHand(world, npc, nowMs)) && (hungry || !Rhythm.WantsBed(world, npc, nowMs));
        if (g.Delivery is not { } d || days >= d.BelowDays || !cannotGo) return false;
        long units = ListOf(world, g, g.Big, household, house, nowMs);
        if (units <= 0) return false;
        theirsFor = Spendable(world, g, npc, household, nowMs) < price + d.Fee ? price * units + d.Fee : 0; // #694: o que falta para a lista e a taxa, e não só para a comida
        theirs = theirsFor > 0 ? HousematesMoney(world, g, npc, household, theirsFor, price + d.Fee, take: false) : 0;
        if (Spendable(world, g, npc, household, nowMs, theirs) < price + d.Fee) return false;
        if (theirs > 0) HousematesMoney(world, g, npc, household, theirsFor, price + d.Fee, take: true);
        Begin(world, ctx, npc, house, store, big: true, freshOnly: false, 0, (nowMs, nowMs + (long)(d.Hours * WorldMillis.PerHour)), delivery: true, nowMs);
        return true;
    }

    /// <summary>Tem idade para ir ao mercado: a do dado ou, na casa sem ninguém dessa idade (#694, <c>aloneMinAgeYears</c>), é o mais velho dela. Sem isto o órfão de 15 anos morria de fome com moeda no bolso
    /// e o mercado aberto.</summary>
    private static bool OldEnough(WorldState world, GroceryRules g, Npc npc)
    {
        double age = npc.AgeYears(world.CurrentDate);
        if (age >= g.MinAgeYears) return true;
        if (g.AloneMinAgeYears <= 0 || age < g.AloneMinAgeYears || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return false;
        foreach (var id in household.Members)
        {
            if (id == npc.Id || world.FindNpc(id) is not { IsAlive: true } other || world.IsTakenAway(id)) continue; // o adulto preso não faz a compra
            if ((CareerWork.IsAway(world, other) || AtPost(world, other)) && DaysOf(world, g, household, world.CurrentDate.TotalMilliseconds) < EmptyDays) continue; // sem o que comer em casa e o pai no turno: a filha de 14 anos ficava o dia a zero com moeda e o mercado aberto
            double his = other.AgeYears(world.CurrentDate);
            if (his >= g.MinAgeYears || his > age || his == age && id.Value < npc.Id.Value) return false;
        }

        return true;
    }

    /// <summary>#694: no posto do bairro (<c>OnSite</c>) o turno não tem hora de volta no livro: está fora quem trabalha longe de casa agora.</summary>
    private static bool AtPost(WorldState world, Npc npc) =>
        (npc.CurrentAction == ActionType.Work || npc.TravelPurpose == ActionType.Work) && CareerWork.OnSiteOf(world, npc) is not null && !CriticalNeeds.AtHomeNow(world, npc);

    /// <summary>#694: a criança que herdou não vai ao mercado, e quem vai não tem dinheiro: o responsável leva o dela, até <paramref name="cost"/>. Sem isto a mãe com 1 moeda deixava a compra para os filhos
    /// de 13 e 7 anos, donos de 27 mil, e a casa passava fome. A que foi levada não empresta; a acolhida, sem pai nem mãe na casa, paga só a parte dela da lista, e ao menos <paramref name="least"/> (uma unidade), se tiver. O corpo que um jogador conduz fica com
    /// o dele. O filho que faz a compra leva a que o pai, no turno, deixou em casa: o de 11 anos ficava sem comer com o dinheiro no bolso do pai.
    /// Com a despensa vazia, a do cônjuge também é da casa: a mulher sem moeda passava o dia ao lado dos filhos com fome, o mercado aberto e 131 mil na carteira do marido, no trabalho. Devolve as moedas; <paramref name="take"/>: elas mudam de mão agora.</summary>
    internal static long HousematesMoney(WorldState world, GroceryRules g, Npc npc, Household household, long cost, long least, bool take)
    {
        long lack = Math.Max(0, cost - npc.Wallet.Amount), sum = 0;
        bool minor = npc.AgeYears(world.CurrentDate) < g.MinAgeYears, empty = CriticalNeeds.HourChain(world) && DaysOf(world, g, household, world.CurrentDate.TotalMilliseconds) < EmptyDays;
        foreach (var id in household.Members)
        {
            if (sum >= lack) break;
            if (id == npc.Id || world.FindNpc(id) is not { IsAlive: true, ControllerId: null, Service: null } child || world.IsTakenAway(id)) continue;
            bool shares = minor && (id == npc.MotherId || id == npc.FatherId) || empty && id == npc.Spouse;
            if (!shares && child.AgeYears(world.CurrentDate) >= g.MinAgeYears) continue;
            bool withParent = shares || household.Members.Any(m => (m == child.MotherId || m == child.FatherId) && world.FindNpc(m) is { IsAlive: true });
            long part = Math.Min(Math.Min(lack - sum, child.Wallet.Amount), withParent ? long.MaxValue : Math.Max(least, cost / household.Members.Count));
            if (part <= 0) continue;
            if (take)
            {
                child.TryDebitWallet(new Money(part));
                npc.CreditWallet(new Money(part));
            }

            sum += part;
        }

        return sum;
    }

    /// <summary>#420 (AD-361): sem ida da lista devida, a ida só pelo desejo da gestante (<see cref="Cravings.Errand"/>): a ida rápida (<c>topUp.stayMin</c>) pelo caminho comum, o mercado aberto na
    /// chegada, com dinheiro para uma unidade do tipo. Verdadeiro se saiu.</summary>
    private static bool Craving(WorldState world, TickContext ctx, GroceryRules g, Npc npc, Household household, HouseFood house, long nowMs, bool woke)
    {
        if (Cravings.RulesOf(world) is not { Buy: > 0 } c || Cravings.Errand(world, npc, household, house, g.MinAgeYears, nowMs) is not { } want) return false;
        if (Market(world, g, nowMs, open: true) is not { } store || BodySymptoms.WantsRest(world, npc, nowMs)) return false; // o desejo não espera a chuva (a ida é curta e é por ela)
        if (Cravings.PriceOf(want.Kind, store.Prices.GetValueOrDefault(new ResourceType(g.Resource))) is var each && (each <= 0 || HomePlan.AboveReserve(world, npc, 0) < each)) return false;
        if ((HomeLife.Value(world, npc, "hunger", nowMs) ?? 100) < g.LeaveHungerAbove) return false; // com fome, come antes de sair
        if (ShopTrip.Plan(world, npc, store, g.WalkMin, g.TopUp.StayMin, g.SlackMin, nowMs, woke: woke) is not { } plan) return false;
        BeginCraving(world, ctx, npc, house, store, want.Her, want.Kind, c.Buy, plan, nowMs);
        return true;
    }

    /// <summary>#420: a casa reage ao desejo (pelo cuidado da casa, <see cref="HomeTending"/>: quem está à toa em casa, entre um passatempo e outro): a ida só pelo desejo, se cabe agora.</summary>
    public static bool CravingRun(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (Cravings.RulesOf(world) is not { Buy: > 0 } || Of(world) is not { } g || !Decides(world, npc) || !npc.IsAlive || npc.AgeYears(world.CurrentDate) < g.MinAgeYears || !CriticalNeeds.AtHomeNow(world, npc)
            || CareerWork.IsAway(world, npc) || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household || world.Food?.Of(hid.Value) is not { Trip: null } house) return false;
        return Craving(world, ctx, g, npc, household, house, nowMs, woke: false);
    }

    private static void BeginCraving(WorldState world, TickContext ctx, Npc npc, HouseFood house, Workplace store, Npc her, FoodKind kind, long units, (long AtMs, long BackMs) plan, long nowMs)
    {
        house.Trip = new GroceryTrip { Npc = npc.Id.Value, Store = store.Id.Value, AtMs = plan.AtMs, BackMs = plan.BackMs, FreshOnly = true, Kind = kind.Id, KindUnits = units, KindOnly = true };
        world.FoodChanged();
        world.FoodLedger().Out++;
        Wardrobe.Outing(world, npc, nowMs, store.Location);
        ShopTrip.Leave(world, ctx, npc, plan, "ga", "gb", nowMs, store.Location, store, WalkMs(world, Of(world)!, npc, store));
        Cravings.Went(world, npc, house, her, kind, nowMs);
    }

    /// <summary>#420: o desejo da gestante que o corpo do jogador pode ir comprar agora (a oferta "Sair ▸ Comprar …"): a gestante e o tipo, ou nulo. A mesma regra do NPC (<see cref="Cravings.Errand"/>).</summary>
    public static (Npc Her, FoodKind Kind)? CravingOffer(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world) is not { } g || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household || world.Food?.Of(hid.Value) is not { Trip: null } house) return null;
        return Cravings.Errand(world, npc, household, house, g.MinAgeYears, nowMs);
    }

    /// <summary>#420: a ordem do jogador "comprar o desejo dela": o corpo conduzido sai pela mesma ida do NPC. Devolve o motivo da recusa ou nulo.</summary>
    public static string? PlayerCraving(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (Of(world) is not { } g || Cravings.RulesOf(world) is not { Buy: > 0 } c) return "o cenário não tem desejos de gravidez";
        if (CareerWork.IsAway(world, npc)) return "já está fora de casa";
        if (!CriticalNeeds.AtHomeNow(world, npc)) return "precisa estar em casa (a ida sai da porta de casa)";
        if (CravingOffer(world, npc, nowMs) is not { } want) return "não há desejo a comprar agora";
        if (Market(world, g, nowMs, open: false) is not { } store) return "o mercado não tem o que vender";
        if (ShopTrip.Plan(world, npc, store, g.WalkMin, g.TopUp.StayMin, g.SlackMin, nowMs, ordered: true) is not { } plan)
            return CareerWork.CatalogOf(world) is { } careers && !CareerWork.PlaceIsOpen(world, careers, g.LocationType, nowMs + ShopTrip.WalkMs(world, npc, store, g.WalkMin)) ? "o mercado está fechado na chegada" : "não dá tempo antes do turno";
        BeginCraving(world, ctx, npc, world.Food!.Of(npc.Household!.Value.Value)!, store, want.Her, want.Kind, c.Buy, plan, nowMs);
        return null;
    }

    /// <summary>#404 (<c>groceries.hungryBelow</c>): a casa não tem o que comer (menos de um quarto de dia de comida, a linha de "sem comida" da ida) e a fome de quem vai está abaixo da linha do dado:
    /// a compra vem antes da cama (a ida não espera o sono, e sem como ir a entrega também não).</summary>
    internal static bool HungryAndEmpty(WorldState world, GroceryRules g, Npc npc, double days, long nowMs) =>
        g.HungryBelow > 0 && days < 0.25 && ((HomeLife.Value(world, npc, "hunger", nowMs) ?? 100) < g.HungryBelow || CriticalNeeds.HourChain(world) && MateHungry(world, g, npc, nowMs));

    /// <summary>#1147: alguém da casa, em casa, está com fome abaixo da mesma linha: quem pode ir compra por ele (a criança não vai ao mercado).</summary>
    private static bool MateHungry(WorldState world, GroceryRules g, Npc npc, long nowMs)
    {
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return false;
        foreach (var id in household.Members)
            if (id != npc.Id && world.FindNpc(id) is { IsAlive: true } mate && (HomeLife.Value(world, mate, "hunger", nowMs) ?? 100) < g.HungryBelow && CriticalNeeds.AtHomeNow(world, mate)) return true;
        return false;
    }

    /// <summary>#1147: de hora em hora, quem ia ficar ao lado de quem está mal de fome numa casa sem comida vai buscar a comida, que é o socorro. Verdadeiro se saiu ou pediu a entrega.</summary>
    internal static bool FetchesFor(WorldState world, TickContext ctx, Npc helper, Npc patient, long nowMs)
    {
        if (!CriticalNeeds.HourChain(world) || Of(world) is not { HungryBelow: > 0 } g || helper.Household is not { } hid || helper.Household != patient.Household || helper.AgeYears(world.CurrentDate) < g.MinAgeYears
            || world.FindHousehold(hid) is not { } household || world.Food?.Of(hid.Value) is not { Trip: null } || DaysOf(world, g, household, nowMs) >= EmptyDays
            || (HomeLife.Value(world, patient, "hunger", nowMs) ?? 100) >= g.HungryBelow) return false;
        Fainting.Drop(world, ctx, helper, nowMs);
        return Shop(world, ctx, helper, nowMs);
    }

    /// <summary>#404: a casa de quem ninguém conduz não tem o que comer (com o dado <c>hungryBelow</c>): a ida ao mercado (ou a entrega) vem antes do cuidado que pode esperar (o banho, a roupa, a TV).
    /// No mundo de passo de uma hora cada despertar achava um cuidado desses e a compra, no fim da fila, nunca chegava: a despensa vazia por dois dias, a fome a 0 e os desmaios. #475 (<c>firstBelowDays</c>):
    /// a compra devida entra na decisão já com a casa abaixo dessa linha de dias, não só sem comida: quem come antes do cuidado (#443) gasta a despensa antes, e a ida que só nascia no despertar sem nada a
    /// fazer caía com o mercado fechado. O corpo do jogador livre decide pelo mesmo caminho. Verdadeiro se saiu.</summary>
    /// <param name="woke">O sono acabou neste despertar (a ação ainda é a cama, mas a pessoa já levantou descansada).</param>
    public static bool ShopsFirst(WorldState world, TickContext ctx, Npc npc, long nowMs, bool woke = false) =>
        Of(world) is { } g && FirstLine(g) > 0 && Decides(world, npc) && npc.Household is { } hid && world.FindHousehold(hid) is { } household
        && DaysOf(world, g, household, nowMs) < FirstLine(g) && Shop(world, ctx, npc, nowMs, woke) && CareerWork.IsAway(world, npc);

    /// <summary>#694: o turno de hoje leva a pessoa antes de o mercado, aberto agora, fechar, e só a devolve com ele fechado: a compra é antes de sair ou fica para amanhã.</summary>
    private static bool ShiftOutlastsStore(WorldState world, GroceryRules g, Npc npc, long nowMs)
    {
        if (CareerWork.CatalogOf(world) is not { } careers || careers.PlaceOf(g.LocationType) is null || world.Careers?.JobOf(npc.Id.Value) is not { } job || !CareerWork.PlaceIsOpen(world, careers, g.LocationType, nowMs)) return false;
        long closes = nowMs;
        while (closes < nowMs + DayMs(world) && CareerWork.PlaceIsOpen(world, careers, g.LocationType, closes)) closes += WorldMillis.PerHour;
        return CareerWork.ShiftLeavesBefore(world, npc, nowMs, closes) && careers.Find(job.Career)?.Levels.ElementAtOrDefault(job.Level) is { } level
            && !CareerWork.PlaceIsOpen(world, careers, g.LocationType, CareerWork.Shift(world, level, nowMs / DayMs(world)).End);
    }

    /// <summary>#475: o crítico que vem antes da compra devida. Com comida em casa, todo crítico (o banho de quem está imundo vem antes de sair). Com a casa sem o que comer (a linha "sem comida" da
    /// ida), só o vital da lista do dado (<c>NeedCritical.sleepFirst</c>: a bexiga, a sede) segura a ida: a fome é o que a compra atende, a higiene e o tédio esperam e, com a fome abaixo de
    /// <c>hungryBelow</c>, o sono também (#404: a cama espera a compra). O casal com a fome a 0, imundo e exausto ficava à toa das 18 h às 22 h com o mercado aberto, sem ir.</summary>
    public static Func<string, bool>? CriticalFirst(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world) is not { FirstBelowDays: > 0 } g || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household || DaysOf(world, g, household, nowMs) is var days && days >= Math.Max(EmptyDays, g.TopUp.BelowDays)) return null;
        // #1147: o tédio não segura a compra de quem tem menos de um dia de comida para a casa: o pai com a diversão a 0 via TV até a hora do turno e voltava às 22 h, e os filhos passavam a noite com a despensa vazia
        // #694: nem o banho segura a última ida antes do turno: quem trabalha à noite acordava às 11 h, imundo, via TV à espera do chuveiro e saía; o mercado fechava antes da volta. O sono e o vital ainda vêm antes
        var vital = CriticalNeeds.RulesOf(world)?.SleepFirst;
        if (days >= EmptyDays)
            return !CriticalNeeds.HourChain(world) ? null : ShiftOutlastsStore(world, g, npc, nowMs) ? id => id == "sleep" || vital?.Contains(id) != false : household.Members.Count > 1 ? id => id != "fun" : null;
        bool bedWaits = HungryAndEmpty(world, g, npc, days, nowMs);
        return id => id != "hunger" && (id == "sleep" ? !bedWaits : vital?.Contains(id) != false);
    }

    /// <summary>#475: os dias de comida abaixo dos quais a compra vem antes do cuidado que pode esperar: <c>firstBelowDays</c>, e ao menos a casa sem comida (#404, com <c>hungryBelow</c>); 0: nenhuma.</summary>
    private static double FirstLine(GroceryRules g) => Math.Max(g.HungryBelow > 0 ? 0.25 : 0, g.FirstBelowDays);

    /// <summary>#475: quem decide a compra da casa sozinho: quem ninguém conduz e o corpo do jogador deixado ao livre-arbítrio, sem ordem (o mesmo caminho; a ordem do jogador vai por <see cref="PlayerGo"/>).</summary>
    private static bool Decides(WorldState world, Npc npc, bool starving = false) =>
        npc.ControllerId is null || Of(world) is { FirstBelowDays: > 0 } && (starving || CriticalNeeds.FreeBody(world, npc));

    /// <summary>#404: alguém da casa está num uso que gasta comida (cozinhando, comendo): a refeição da casa está de fato a caminho, mesmo com a despensa já sem nada.</summary>
    internal static bool MealUnderWay(WorldState world, Household household)
    {
        if (Of(world) is not { } g) return false;
        bool anyUse = !CriticalNeeds.HourChain(world); // #1147: de hora em hora o copo d'água e o banho ocupam a hora inteira, e numa casa cheia há sempre um: só o que gasta comida é refeição. No tempo real são minutos
        foreach (var id in household.Members)
            if (world.FindNpc(id) is { IsAlive: true, BodyTask: { Action: ObjectUsage.Action, Use: { } use } task }
                && ObjectUsage.Resolve(world, task.Building, task.Piece, use) is { IsSuccess: true } r && r.Value!.Use.Consumes is { } spent
                && spent.Any(c => anyUse || c.Resource == g.Resource || c.Resource == g.MealResource)) return true;
        return false;
    }

    /// <summary>#350: a casa que conta o dinheiro até a renda já tem a comida até lá e o dinheiro não paga a lista: a ida espera a renda (no balcão a sacola sairia vazia).</summary>
    private static bool WaitsForIncome(WorldState world, GroceryRules g, Npc npc, Household household, Workplace store, long list, long price, long theirs, long nowMs) =>
        Shortfall.AtCounter(world, g, npc, household, store, list, price, Spendable(world, g, npc, household, nowMs, theirs), delivery: false, listed: true, nowMs) is { Fresh: 0, Paid: 0, OnTab: 0 };

    private static void Begin(WorldState world, TickContext ctx, Npc npc, HouseFood house, Workplace store, bool big, bool freshOnly, long units, (long AtMs, long BackMs) plan, bool delivery, long nowMs, bool fair = false)
    {
        house.Trip = new GroceryTrip { Npc = npc.Id.Value, Store = store.Id.Value, AtMs = plan.AtMs, BackMs = plan.BackMs, Big = big, FreshOnly = freshOnly, Units = units, Delivery = delivery, Fair = fair };
        if (fair)
        {
            house.FairDay = nowMs / DayMs(world) + 1;
            house.Trip.Stall = FairGround.Pick(world, store, npc, plan.AtMs);
        }

        world.FoodChanged();
        if (Cravings.RulesOf(world) is { Buy: > 0 } c && world.FindHousehold(npc.Household!.Value) is { } home && Cravings.Errand(world, npc, home, house, Of(world)!.MinAgeYears, nowMs, alongside: true) is { } want) // #420: a compra de sempre traz também o desejo da gestante
        {
            house.Trip.Kind = want.Kind.Id;
            house.Trip.KindUnits = c.Buy;
            Cravings.Went(world, npc, house, want.Her, want.Kind, nowMs, tell: false);
        }

        if (delivery) // a entrega: compra agora pelo telefone (a lista, a taxa), chega em casa depois
        {
            Counter(world, ctx, Of(world)!, npc, world.FindHousehold(npc.Household!.Value)!, house, house.Trip, nowMs);
            house.Trip.Done = true;
            if (house.Trip.Carried + house.Trip.Basic <= 0) { house.Trip = null; return; }
            ctx.ScheduleEventAtMs(plan.BackMs, LivingWorld.Simulation.Players.BodyTaskSystem.SystemName, $"{npc.Id.Value}|{plan.BackMs}|gb");
            Say(world, npc, nowMs, "ordered", house.Trip.Carried + house.Trip.Basic, house.Trip.CarriedCoins + house.Trip.BasicCoins);
            return;
        }

        world.FoodLedger().Out++;
        Wardrobe.Outing(world, npc, nowMs, store.Location); // veste a roupa de sair (no frio, o agasalho), como para a loja de roupa; #388: o frio do mercado também conta
        ShopTrip.Leave(world, ctx, npc, plan, "ga", "gb", nowMs, store.Location, store, WalkMs(world, Of(world)!, npc, store));
        Say(world, npc, nowMs, fair ? "goFair" : StoreRule(Of(world)!, store.LocationType.Id) is not null ? "goStore" : big ? "goBig" : "goTopUp", 0, 0, PlaceName(world, store));
    }

    /// <summary>#362 (AD-299): chove na porta e a casa ainda tem comida (<c>waitRain</c>: os dias de comida e de fresco acima do piso)? Então a ida espera a chuva passar; abaixo do piso a comida acabou
    /// de verdade e vai mesmo molhando. A entrega de quem está de cama não espera (ninguém sai).</summary>
    private static bool RainWaits(WorldState world, GroceryRules g, Npc npc, Household household, long ms) =>
        g.WaitRain is { } wait && WeatherNow.RowAt(world, npc.CurrentLocation) is { Kind: Precipitation.Rain }
        && DaysOf(world, g, household, ms) >= wait.AboveDays && FreshDaysOf(world, g, household, ms) >= wait.FreshAboveDays;

    /// <summary>#362 (AD-299): a sugestão da ida ao jogador lê a mesma regra do NPC: chove e a casa pode esperar. Ele ainda pode ir (<see cref="PlayerGo"/> não recusa pela chuva).</summary>
    public static bool CanWaitRain(WorldState world, Npc npc, long nowMs) =>
        Of(world) is { } g && npc.Household is { } hid && world.FindHousehold(hid) is { } household && RainWaits(world, g, npc, household, nowMs);

    /// <summary>A lista grande da casa de <paramref name="npc"/> agora (o rótulo da ordem do jogador); 0 sem o bloco, sem casa ou com a despensa cheia.</summary>
    public static long ListUnits(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world) is not { } g || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household || world.Food?.Of(hid.Value) is not { } house) return 0;
        return ListOf(world, g, g.Big, household, house, nowMs);
    }

    /// <summary>#298 (cliente): o alimento no balcão do mercado do bairro (estoque e preço), aberto ou não agora; nulo sem mercado com o que vender.</summary>
    public static LivingWorld.Simulation.Players.InteractionResource? Shelf(WorldState world)
    {
        if (Of(world) is not { } g || Market(world, g, world.CurrentDate.TotalMilliseconds, open: false) is not { } store) return null;
        var resource = new ResourceType(g.Resource);
        return new LivingWorld.Simulation.Players.InteractionResource(g.Resource, store.Stock.GetValueOrDefault(resource), store.Prices.GetValueOrDefault(resource));
    }

    /// <summary>A ordem do jogador "ir ao mercado": o corpo conduzido sai pelo mesmo caminho (o mercado aberto na chegada, sem turno antes da volta), com a lista dele (<paramref name="units"/>) ou,
    /// sem ela (0), a lista da casa (a grande). Devolve o motivo da recusa ou nulo.</summary>
    /// <param name="locationType">#349: a loja escolhida (<see cref="StoreOffers"/>); 0: o mercado do bairro.</param>
    public static string? PlayerGo(WorldState world, TickContext ctx, Npc npc, long units, long nowMs, int locationType = 0)
    {
        if (Of(world) is not { } g) return "o cenário não tem mercado";
        if (CareerWork.IsAway(world, npc)) return "já está fora de casa";
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return "sem casa";
        if (world.Food?.Of(hid.Value) is not { } house) house = FoodSpoilage.Open(world, household, nowMs)!;
        if (house is null) return "sem casa";
        if (house.Trip is not null) return "alguém da casa já está no mercado";
        if (!CriticalNeeds.AtHomeNow(world, npc)) return "precisa estar em casa (a ida sai da porta de casa)";
        var rule = locationType == 0 ? null : StoreRule(g, locationType);
        if (locationType != 0 && rule is null) return "essa loja não existe no bairro";
        if (rule is not null) return PlayerStore(world, ctx, g, rule, npc, household, house, units, nowMs);
        if (Market(world, g, nowMs, open: false) is not { } store) return "o mercado não tem o que vender";
        if (ShopTrip.Plan(world, npc, store, g.WalkMin, g.Big.StayMin, g.SlackMin, nowMs, ordered: true) is not { } plan)
            return CareerWork.CatalogOf(world) is { } careers && !CareerWork.PlaceIsOpen(world, careers, g.LocationType, nowMs + ShopTrip.WalkMs(world, npc, store, g.WalkMin)) ? "o mercado está fechado na chegada" : "não dá tempo antes do turno";
        if (units <= 0 && ListOf(world, g, g.Big, household, house, nowMs) <= 0) return "a despensa está cheia";
        long price = store.Prices.GetValueOrDefault(new ResourceType(g.Resource)), basic = RulesOf(world)?.Shortfall is { } sf ? Shortfall.BasicPrice(sf, store) : 0;
        if (npc.Wallet.Amount < (basic > 0 ? Math.Min(basic, price) : price) && (basic <= 0 || Shortfall.TabRoom(world, RulesOf(world)!.Shortfall!, npc, store, nowMs) < basic))
            return $"falta dinheiro: a unidade custa {price} e você tem {npc.Wallet.Amount}";
        Begin(world, ctx, npc, house, store, big: true, freshOnly: false, units, plan, delivery: false, nowMs);
        return null;
    }

    private static string? PlayerStore(WorldState world, TickContext ctx, GroceryRules g, GroceryStore rule, Npc npc, Household household, HouseFood house, long units, long nowMs)
    {
        var resource = new ResourceType(g.Resource);
        foreach (var store in world.Workplaces)
        {
            if (store.Closed || store.LocationType.Id != rule.LocationType || store.Stock.GetValueOrDefault(resource) < 1 || store.Prices.GetValueOrDefault(resource) <= 0) continue;
            if (npc.Wallet.Amount < store.Prices.GetValueOrDefault(resource)) return $"falta dinheiro: a unidade custa {store.Prices.GetValueOrDefault(resource)} e você tem {npc.Wallet.Amount}";
            var run = rule.Fair is { } fair ? RunOf(fair) : g.Big;
            long list = units > 0 ? units : ListOf(world, g, run, household, house, nowMs), walk = rule.Fair is null ? GoMs(world, g, npc, store, list, run.StayMin, nowMs) : WalkMs(world, g, npc, store);
            if (ShopTrip.Plan(world, npc, walk, run.StayMin, g.SlackMin, nowMs, rule.LocationType, ordered: true) is not { } plan)
                return CareerWork.CatalogOf(world) is { } careers && !CareerWork.PlaceIsOpen(world, careers, rule.LocationType, nowMs + walk) ? "está fechado na chegada" : "não dá tempo antes do turno";
            if (list <= 0) return "a despensa está cheia"; // a lista de quem escolheu a loja vale como pedido dele: até onde a carteira der
            Begin(world, ctx, npc, house, store, big: rule.Fair is null, freshOnly: rule.Fair is not null, list, plan, delivery: false, nowMs, fair: rule.Fair is not null);
            return null;
        }

        return "não há o que comprar lá agora";
    }

    /// <summary>Os eventos da ida: na chegada (<c>ga</c>) a compra no balcão; na volta (<c>gb</c>) guarda em casa (a entrega também chega por <c>gb</c>). Evento que já não é o da ida dela sai sem efeito.</summary>
    public static void TripEvent(WorldState world, TickContext ctx, Npc npc, long atMs, string stage)
    {
        if (Of(world) is not { } g || npc.Household is not { } hid || world.Food?.Of(hid.Value) is not { Trip: { } trip } house || trip.Npc != npc.Id.Value
            || world.FindHousehold(hid) is not { } household) return;
        if (trip.Meal is not null) { MealsOut.TripEvent(world, ctx, g, npc, household, house, trip, atMs, stage); return; } // #349
        long nowMs = world.CurrentDate.TotalMilliseconds;
        if (stage == "ga" && trip.AtMs == atMs && !trip.Done)
        {
            if (npc.IsAlive && FairSellers.WaitsForStall(world, ctx, npc, trip)) { world.FoodChanged(); return; } // #1201
            trip.Done = true;
            if (npc.IsAlive) Counter(world, ctx, g, npc, household, house, trip, nowMs);
            if (world.FindWorkplace(new WorkplaceId(trip.Store)) is { } fair && FairGround.RuleOf(world, fair)?.Sellers is { } sellers) FairSellers.Greet(world, npc, trip.Store, sellers, nowMs); // #868
            world.FoodChanged();
            return;
        }

        if (stage != "gb" || trip.BackMs != atMs) return;
        house.Trip = null;
        if (!trip.KindOnly && !(trip.Fair && house.FairEmpty > 0 && trip.Carried + trip.Basic == 0)) house.LastRunMs = nowMs; // #1122: a feira vazia não adia a compra; // #420: a ida só pelo desejo não conta como a da lista
        if (!trip.Delivery) world.FoodLedger().Out--;
        var from = world.FindWorkplace(new WorkplaceId(trip.Store));
        PutAway(world, g, npc, household, house, trip, from, nowMs);
        world.FoodChanged();
        if (!trip.Delivery) ShopTrip.Return(world, ctx, npc);
    }

    /// <summary>#1264: pega no meio da ida: a sacola já paga vai à despensa e a casa deixa de esperar; sem ter chegado ao balcão, a casa pode mandar outro.</summary>
    internal static void CutTrip(WorldState world, TickContext ctx, Npc npc)
    {
        if (!IsAway(world, npc) || world.Food!.Of(npc.Household!.Value.Value) is not { Trip: { } trip } house) return;
        long last = house.LastRunMs;
        trip.BackMs = world.CurrentDate.TotalMilliseconds;
        TripEvent(world, ctx, npc, trip.BackMs, "gb");
        if (!trip.Done) house.LastRunMs = last;
    }

    /// <summary>O que a sacola trouxe vai à despensa e à geladeira, com o aviso.</summary>
    private static void PutAway(WorldState world, GroceryRules g, Npc npc, Household household, HouseFood house, GroceryTrip trip, Workplace? from, long nowMs)
    {
        double shelf = from is not null && StoreRule(g, from.LocationType.Id) is { } sold ? sold.ShelfWear : g.ShelfWear; // #349: o que já viveu na prateleira
        if (trip.Carried + trip.Basic > 0)
        {
            if (trip.Carried > 0) FoodSpoilage.Stash(world, household, g.Resource, trip.Carried, trip.CarriedCoins, trip.FreshOnly, PerDay(g, household) * FreshShare(world, g), nowMs, tight: trip.Tight, wear: shelf); // #505: a cesta que foi comprada
            if (trip.Basic > 0 && RulesOf(world)?.Shortfall is { } sf) FoodSpoilage.Stash(world, household, sf.Basic, trip.Basic, trip.BasicCoins, freshOnly: false, 0, nowMs); // #360: o básico seco vai à despensa
            if (trip.Delivery) house.Deliveries++;
            else if (trip.Fair) house.FairRuns++;
            else if (trip.Big) { house.BigRuns++; house.LastBigMs = nowMs; }
            else house.TopUps++;
        }

        if (trip.KindCarried > 0) FoodSpoilage.Stash(world, household, g.Resource, trip.KindCarried, trip.KindCoins, freshOnly: true, PerDay(g, household) * FreshShare(world, g), nowMs, trip.Kind); // #420: o desejo, como veio
        if (trip.Carried + trip.Basic > 0)
        {
            if (npc.IsAlive && !trip.KindOnly) Say(world, npc, nowMs, trip.Delivery ? "delivered" : from is not null && StoreRule(g, from.LocationType.Id) is not null ? "storedFrom" : "stored", trip.Carried + trip.Basic, trip.CarriedCoins + trip.BasicCoins, from is null ? "" : PlaceName(world, from));
            if (npc.IsAlive && trip.Basic > 0) Shortfall.Say(world, npc, null, nowMs, trip.OnTab > 0 ? "tab" : "basic", trip.OnTab > 0 ? trip.OnTab : trip.BasicCoins);
        }
    }

    /// <summary>#1027: quem vendeu na feira leva dela o fresco da casa, se está na hora de comprar: pelo preço da barraca, com o que sobra da reserva da casa, como numa ida (a casa não volta lá hoje).</summary>
    internal static void TakeHome(WorldState world, TickContext ctx, Npc npc, Workplace store, int stall, long nowMs)
    {
        if (Of(world) is not { } g || StoreRule(g, store.LocationType.Id)?.Fair is not { } fair || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household || world.Food?.Of(hid.Value) is not { Trip: null } house
            || house.FairDay == nowMs / DayMs(world) + 1 || !GapPassed(world, g, house, nowMs) || FreshDaysOf(world, g, household, nowMs) >= fair.BelowDays) return;
        var resource = new ResourceType(g.Resource);
        long price = store.Prices.GetValueOrDefault(resource), list = ListOf(world, g, RunOf(fair), household, house, nowMs);
        if (price <= 0 || list <= 0 || store.Stock.GetValueOrDefault(resource) < 1 || Spendable(world, g, npc, household, nowMs) < price * Math.Max(1, list / 2)) return;
        var bag = new GroceryTrip { Npc = npc.Id.Value, Store = store.Id.Value, AtMs = nowMs, BackMs = nowMs, FreshOnly = true, Fair = true, Stall = stall };
        CounterList(world, ctx, g, npc, household, house, bag, store, resource, price, nowMs);
        if (bag.Carried + bag.Basic <= 0) return;
        house.FairDay = nowMs / DayMs(world) + 1;
        house.LastRunMs = nowMs;
        PutAway(world, g, npc, household, house, bag, store, nowMs);
        world.FoodChanged();
    }

    /// <summary>No balcão: a lista (a do jogador ou a da casa), limitada ao estoque e ao que se pode gastar; a moeda vai ao caixa, o estoque sai da loja e vai na sacola até em casa.</summary>
    private static void Counter(WorldState world, TickContext ctx, GroceryRules g, Npc npc, Household household, HouseFood house, GroceryTrip trip, long nowMs)
    {
        var resource = new ResourceType(g.Resource);
        if (world.FindWorkplace(new WorkplaceId(trip.Store)) is not { Closed: false } store) { Say(world, npc, nowMs, "noBuy", 0, 0); return; }
        foreach (var id in store.Employees) // quem atende é um contato (a gripe pega no balcão, #321)
            if (world.FindNpc(id) is { IsAlive: true } clerk && clerk.Id != npc.Id && store.Building is { } b && LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, clerk) == b.Value)
                Illness.OnContact(world, ctx, npc, clerk, "shop", nowMs);
        LivingWorld.Simulation.Careers.WorkTalk.AtCounter(world, npc, store, nowMs); // #357: o freguês e quem atende trocam umas palavras no balcão
        if (trip.Fair && FairGround.RuleOf(world, store)?.Sellers is not null) trip.Stall = FairSellers.Arrive(world, store, npc, house, trip.Stall, nowMs); // #1122
        bool atFair = trip.Fair || world.NeedsRules.SelfCare is not null; // #1201: com o bloco, também a compra de sempre feita na feira
        var seller = !atFair || trip.Stall is null && !trip.Fair ? null : FairSellers.At(world, store, trip.Stall, nowMs); // #1027
        if (seller is null && atFair && FairGround.RuleOf(world, store)?.Sellers is not null) { Say(world, npc, nowMs, "noBuy", 0, 0); return; } // quem vendia foi embora
        long price = store.Prices.GetValueOrDefault(resource), till = store.Treasury.Amount;
        if (trip.KindOnly) // #420: a ida só pelo desejo: o tipo no balcão (a prateleira do dado), pelo preço dele
        {
            if (CounterKind(world, g, npc, household, store, trip, price, nowMs) <= 0) Cravings.Missed(world, npc, trip.Kind, nowMs);
            return;
        }

        CounterList(world, ctx, g, npc, household, house, trip, store, resource, price, nowMs);
        if (trip.Kind is not null) CounterKind(world, g, npc, household, store, trip, price, nowMs); // #420: o desejo, depois da lista, com o que sobrou
        if (seller is not null) FairSellers.Served(world, ctx, npc, store, seller, store.Treasury.Amount - till, nowMs); // #1027
    }

    /// <summary>#420: o tipo de comida da ida (<c>trip.Kind</c>) no balcão: o que a prateleira tem dele (a fração do dado no estoque), pelo preço dele, até o que se pode gastar. Devolve as unidades.</summary>
    private static long CounterKind(WorldState world, GroceryRules g, Npc npc, Household household, Workplace store, GroceryTrip trip, long price, long nowMs)
    {
        var resource = new ResourceType(g.Resource);
        if (Cravings.KindOf(world, trip.Kind) is not { } kind || trip.KindUnits <= 0) return 0;
        long each = Cravings.PriceOf(kind, price);
        long spend = npc.ControllerId is not null ? npc.Wallet.Amount : HomePlan.AboveReserve(world, npc, 0); // o desejo da gestante passa pela reserva da casa (é pouco e é para ela)
        long units = each <= 0 ? 0 : Math.Min(trip.KindUnits, Math.Min(Cravings.ShelfOf(kind, store.Stock.GetValueOrDefault(resource)), spend / each));
        if (units <= 0) return 0;
        var cost = new Money(each * units);
        if (!npc.TryDebitWallet(cost).IsSuccess) return 0;
        if (!store.Withdraw(resource, units).IsSuccess) { npc.CreditWallet(cost); return 0; }
        store.CreditTreasury(cost);
        LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.NoteTrade(world, npc, store, resource, units, cost.Amount);
        trip.KindCarried = units;
        trip.KindCoins = cost.Amount;
        return units;
    }

    /// <summary>A lista da casa no balcão (a parte de sempre da ida).</summary>
    private static void CounterList(WorldState world, TickContext ctx, GroceryRules g, Npc npc, Household household, HouseFood house, GroceryTrip trip, Workplace store, ResourceType resource, long price, long nowMs)
    {
        long want = trip.Units > 0 ? trip.Units : ListOf(world, g, RunOf(g, trip, store), household, house, nowMs);
        long spend = npc.ControllerId is not null ? npc.Wallet.Amount : Spendable(world, g, npc, household, nowMs);
        long fee = trip.Delivery ? g.Delivery?.Fee ?? 0 : 0;
        // #505 (AD-365): a cesta da casa pelo gosto de quem mora e, com o dinheiro apertado, pelo preço; a sacola paga a cesta que leva (sem o dado, o fator é 1: o preço do balcão)
        double factor = 1;
        if (FoodSpoilage.RulesOf(world) is { } spoil && spoil.Item(g.Resource) is { Kinds: not null } kinds)
        {
            trip.Tight = FoodBasket.Tight(world, spend - fee, want * price);
            factor = FoodBasket.PriceFactor(kinds, FoodBasket.Weights(world, household, kinds, trip.Tight));
        }

        if (Shortfall.AtCounter(world, g, npc, household, store, want, price, spend - fee, trip.Delivery, listed: trip.Units <= 0, nowMs) is { } tight) // #360: o dinheiro da casa não paga o fresco: o básico e o fiado; #350: o fresco até onde o dinheiro dá
        {
            if (tight.Fresh + tight.Paid + tight.OnTab <= 0) { Say(world, npc, nowMs, "noBuy", 0, 0); return; }
            var basic = new ResourceType(RulesOf(world)!.Shortfall!.Basic);
            long bp = store.Prices.GetValueOrDefault(basic);
            long freshCoins = FoodBasket.Coins(tight.Fresh, price, Math.Min(1, factor)); // no aperto a cesta é a barata (nunca acima do que o aperto contou)
            var paid = new Money(tight.Coins - tight.Fresh * price + freshCoins + fee);
            if (!npc.TryDebitWallet(paid).IsSuccess) return;
            if (tight.Fresh > 0 && !store.Withdraw(resource, tight.Fresh).IsSuccess) { npc.CreditWallet(paid); return; }
            if (tight.Paid + tight.OnTab > 0 && !store.Withdraw(basic, tight.Paid + tight.OnTab).IsSuccess)
            {
                if (tight.Fresh > 0) store.Deposit(resource, tight.Fresh, world.EconomyRules);
                npc.CreditWallet(paid);
                return;
            }

            store.CreditTreasury(paid);
            if (tight.OnTab > 0) Shortfall.ChargeTab(world, npc, store, tight.OnTab * bp, nowMs);
            if (tight.Fresh > 0) LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.NoteTrade(world, npc, store, resource, tight.Fresh, freshCoins);
            if (tight.Paid + tight.OnTab > 0) LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.NoteTrade(world, npc, store, basic, tight.Paid + tight.OnTab, tight.Paid * bp + tight.OnTab * bp);
            trip.Carried = tight.Fresh;
            trip.CarriedCoins = freshCoins + (tight.Paid + tight.OnTab > 0 ? 0 : fee);
            trip.Basic = tight.Paid + tight.OnTab;
            trip.BasicCoins = trip.Basic > 0 ? tight.Paid * bp + tight.OnTab * bp + fee : 0;
            trip.OnTab = tight.OnTab * bp;
            return;
        }

        long units = price <= 0 ? 0 : Math.Min(want, Math.Min(store.Stock.GetValueOrDefault(resource), FoodBasket.Afford(Math.Max(0, spend - fee), price, factor)));
        if (units <= 0) { Say(world, npc, nowMs, "noBuy", 0, 0); return; }
        var cost = new Money(FoodBasket.Coins(units, price, factor) + fee);
        if (!npc.TryDebitWallet(cost).IsSuccess) return;
        if (!store.Withdraw(resource, units).IsSuccess) { npc.CreditWallet(cost); return; }
        store.CreditTreasury(cost);
        LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.NoteTrade(world, npc, store, resource, units, cost.Amount - fee);
        trip.Carried = units;
        trip.CarriedCoins = cost.Amount; // o aviso sai na volta ("stored", com o que trouxe e quanto custou): um por ida, para não encher o livro de avisos
    }

    // ------------------------------------------------------------------------------------------------ despertar

    /// <summary>Quando olhar de novo pela lista: com uma ida devida e ninguém no mercado, daqui a <c>retryMin</c> (o mercado abrir, o turno passar, a fome passar). <c>long.MaxValue</c>: nada.</summary>
    public static long NextWakeMs(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world) is not { } g || !Decides(world, npc) || npc.CurrentAction == ActionType.Sleep || npc.Household is not { } hid || world.Food?.Of(hid.Value) is not { Trip: null } house
            || world.FindHousehold(hid) is not { } household || !OldEnough(world, g, npc)) return long.MaxValue;
        long fair = FairSellers.NextMs(world, g, npc, household, house, nowMs); // #1027: a hora desta casa na feira, a de sair para vender
        return Due(world, g, household, house, nowMs) is null && FairDue(world, g, npc, household, house, nowMs) is null && Cravings.Errand(world, npc, household, house, g.MinAgeYears, nowMs) is null ? fair : Math.Min(fair, nowMs + g.RetryMin * MinuteMs); // #420: o desejo também
    }

    // ------------------------------------------------------------------------------------------------ a torneira e o fornecedor

    /// <summary>#694: a volta que não chegou (quem foi ao mercado ou comer fora morreu ou mudou de casa no caminho, e o evento dela já não acha esta casa): a ida acaba e a casa volta a poder comprar, como a da peça
    /// (#430). Sem isto a ida ficava aberta para sempre e quem sobrava morria de fome com dinheiro e o mercado cheio. A entrega já paga chega mesmo assim; a sacola de quem se foi, não.</summary>
    private static void DropLostTrips(WorldState world, long nowMs)
    {
        if (world.Food?.Houses is not { Count: > 0 } houses) return;
        foreach (var house in houses)
        {
            if (house.Trip is not { } lost || nowMs - lost.BackMs <= WorldMillis.PerHour) continue; // de hora em hora esta passada corre antes dos eventos da última hora: a volta de minutos atrás ainda vai chegar
            house.Trip = null;
            if (!lost.Delivery) world.FoodLedger().Out--;
            else if (Of(world) is { } g && world.FindHousehold(new HouseholdId(house.Household)) is { IsEmpty: false } household && world.FindNpc(new NpcId(lost.Npc)) is { } buyer)
                PutAway(world, g, buyer, household, house, lost, world.FindWorkplace(new WorkplaceId(lost.Store)), nowMs);
            world.FoodChanged();
        }
    }

    /// <summary>De hora em hora: a caixa d'água de cada casa enche da rede (<c>tap</c>) e, na hora e no dia do dado, o fornecedor entrega nas lojas até o nível do dado (<c>supply</c>), pago do caixa.
    /// O fornecedor é a economia de fora do mapa: o pagamento vai ao tesouro da cidade (que paga a aposentadoria), e a moeda não some do mundo (a conservação dos testes de economia).</summary>
    public static void Hourly(WorldState world, long nowMs, long tick = 0)
    {
        if (RulesOf(world) is not { } rules) return;
        Shortfall.Hourly(world, nowMs); // #360: a dívida vencida e a de quem morreu
        DropLostTrips(world, nowMs);
        if (rules.Tap is { } tap)
        {
            var water = new ResourceType(tap.Resource);
            foreach (var household in world.Households)
            {
                if (household.IsEmpty || household.Dwelling is null) continue;
                long keep = household.Members.Count * tap.KeepPerMember;
                long have = household.Stock.GetValueOrDefault(water);
                if (have < keep) household.Deposit(water, keep - have);
            }
        }

        if (rules.Supply.Count == 0) return;
        long dayMs = DayMs(world);
        long day = nowMs / dayMs;
        int hour = (int)(nowMs % dayMs / WorldMillis.PerHour);
        if (nowMs % WorldMillis.PerHour >= MinuteMs) return; // só na passada da hora cheia
        foreach (var rule in rules.Supply)
        {
            long every = Math.Max(1, (long)Math.Round(rule.EveryDays));
            if (hour != rule.Hour || day % every != 0) continue;
            var resource = new ResourceType(rule.Resource);
            foreach (var w in world.Workplaces.OrderBy(w => w.Id.Value))
            {
                if (w.Closed || w.LocationType.Id != rule.LocationType) continue;
                long missing = rule.Keep - w.Stock.GetValueOrDefault(resource);
                if (missing <= 0) continue;
                long units = rule.UnitCost > 0 ? Math.Min(missing, (w.Treasury.Amount - CareerWork.WorkingCash(world, w)) / rule.UnitCost) : missing; // #694
                if (units <= 0) continue;
                long cost = units * rule.UnitCost;
                if (cost > 0)
                {
                    if (!w.TryDebitTreasury(new Money(cost)).IsSuccess) continue;
                    if (world.FindCity(w.City) is { } city)
                    {
                        city.CreditTreasury(new Money(cost));
                        world.RecordTreasury(city.Id, tick, revenue: cost, spending: 0);
                    }
                }

                w.Deposit(resource, units, world.EconomyRules);
            }
        }
    }

    /// <summary>O aviso da ida (o livro de avisos é de todos e guarda poucos): só a casa de quem o jogador conduz recebe, como o cuidado do corpo (<c>CriticalNeeds</c>); a ida acontece igual para todos.</summary>
    internal static void Say(WorldState world, Npc npc, long nowMs, string key, long units, long coins, string place = "")
    {
        if (RulesOf(world)?.Texts?.GetValueOrDefault(key) is not { } text) return;
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household || !household.Members.Any(m => world.FindNpc(m)?.ControllerId is not null)) return;
        HomePlan.Note(world, npc, nowMs, Fill(text, npc.Name, place, units, coins));
    }

    internal static string Fill(string text, string who, string place, long units, long coins) => text.Replace("{who}", who).Replace("{place}", place)
        .Replace("{n}", units.ToString(System.Globalization.CultureInfo.InvariantCulture)).Replace("{coins}", coins.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
