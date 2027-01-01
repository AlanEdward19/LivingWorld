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

/// <summary>#1027: quem vende na feira de rua e quem passeia nela (<c>groceries.stores[].fair.sellers</c>). Vender é o trabalho daquela manhã: quem está livre decide, fica na barraca até a feira fechar e
/// ganha parte do que ela vende. Sem ninguém vendendo, a barraca não abre (<see cref="FairGround.StallsOf"/>) e ninguém vai a ela. Cada casa tem a sua hora de ir (<see cref="WantMs"/>). A ida é uma saída do
/// livro de carreiras (<see cref="OutingState"/>), como a caminhada. Só quem o motor decide; sem o bloco no dado, nada muda.</summary>
public static class FairSellers
{
    /// <summary>O lugar da saída de quem vende.</summary>
    public const string Selling = "stall";
    private const long MinuteMs = 60_000L, HourMs = WorldMillis.PerHour;

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * HourMs;

    /// <summary>A abertura e o fechamento da feira no dia de <paramref name="ms"/>; nulo se hoje não é dia dela.</summary>
    private static (long Opens, long Closes)? Today(WorldState world, int locationType, long ms)
    {
        if (CareerWork.CatalogOf(world) is not { } careers || careers.PlaceOf(locationType) is not { } place) return null;
        long midnight = ms / DayMs(world) * DayMs(world), opens = midnight + place.OpenHour * HourMs;
        return CareerWork.PlaceIsOpen(world, careers, locationType, opens) ? (opens, midnight + place.CloseHour * HourMs) : null;
    }

    private static bool There(WorldState world, OutingState o, long store, long atMs) =>
        o.Place == Selling && o.Store == store && atMs >= o.AtMs && atMs < o.AtMs + o.StayMs && world.FindNpc(new NpcId(o.Npc)) is { IsAlive: true } && !world.IsHeld(new NpcId(o.Npc)); // #1122: quem foi preso ou levado não está na barraca

    /// <summary>As barracas (o índice do lugar) com alguém vendendo em <paramref name="atMs"/>.</summary>
    public static IReadOnlyList<int> StallsAt(WorldState world, Workplace store, long atMs)
    {
        if (world.Careers?.Outings is not { } list) return [];
        List<int>? open = null;
        foreach (var o in list) if (There(world, o, store.Id.Value, atMs)) (open ??= []).Add(o.Stall);
        return open ?? (IReadOnlyList<int>)[];
    }

    /// <summary>#868: quem chega à feira cumprimenta o primeiro freguês que já está lá e aceita umas palavras, pela regra da conversa do balcão. Só na chegada.</summary>
    internal static void Greet(WorldState world, Npc npc, long store, FairSellerRules rules, long nowMs)
    {
        if (!rules.Greets || !npc.IsAlive || npc.ControllerId is not null) return; // o corpo do jogador só conversa por ordem dele
        foreach (var id in Customers(world, store, nowMs).Where(id => id != npc.Id.Value).Order().ToList())
            if (world.FindNpc(new NpcId(id)) is { IsAlive: true, ControllerId: null } other && WorkTalk.AtStall(world, npc, other, nowMs)) return;
    }

    /// <summary>Quem está agora na feira comprando ou passeando.</summary>
    private static IEnumerable<long> Customers(WorldState world, long store, long nowMs)
    {
        foreach (var house in world.Food?.Houses ?? [])
            if (house.Trip is { Fair: true, Done: true } t && t.Store == store && nowMs >= t.AtMs && nowMs < t.BackMs) yield return t.Npc;
        foreach (var o in world.Careers?.Outings ?? [])
            if (o.Place == PastimeOuting.Fair && o.Store == store && nowMs >= o.AtMs && nowMs < o.AtMs + o.StayMs) yield return o.Npc;
    }

    private const long LookAgainMs = 5 * MinuteMs;

    /// <summary>#1201: chegou à feira e a barraca escolhida na saída não tem quem venda: vai a outra aberta; sem nenhuma, espera por ali a que alguém vem montar (a
    /// hora em que quem já saiu chega, ou olha de novo daqui a pouco) enquanto ainda há tempo para comprar (verdadeiro: a compra fica para essa hora). Senão, volta de mãos vazias, como antes.</summary>
    internal static bool WaitsForStall(WorldState world, TickContext ctx, Npc npc, GroceryTrip trip)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (world.NeedsRules.SelfCare is null || world.FindWorkplace(new WorkplaceId(trip.Store)) is not { Closed: false } store || FairGround.RuleOf(world, store) is not { Sellers: not null } fair
            || At(world, store, trip.Stall, now) is not null) return false;
        if (FairGround.Pick(world, store, npc, now) is { } open) { trip.Stall = open; return false; }
        long opens = now + LookAgainMs, last = Math.Min(trip.BackMs, trip.AtMs + fair.StayMin * MinuteMs);
        foreach (var o in world.Careers?.Outings ?? [])
            if (o.Place == Selling && o.Store == trip.Store && o.AtMs > now && world.FindNpc(new NpcId(o.Npc)) is { IsAlive: true }) opens = Math.Min(opens, o.AtMs);
        if (opens >= last) return false;
        trip.AtMs = opens;
        trip.Stall = FairGround.Pick(world, store, npc, opens);
        ctx.ScheduleEventAtMs(opens, LivingWorld.Simulation.Players.BodyTaskSystem.SystemName, $"{npc.Id.Value}|{opens}|ga");
        return true;
    }

    /// <summary>Quem vende na barraca <paramref name="stall"/> agora.</summary>
    internal static Npc? At(WorldState world, Workplace store, int? stall, long nowMs)
    {
        if (world.Careers?.Outings is not { } list) return null;
        foreach (var o in list) if (o.Stall == stall && There(world, o, store.Id.Value, nowMs)) return world.FindNpc(new NpcId(o.Npc));
        return null;
    }

    /// <summary>A saída de quem está agora numa barraca da feira, vendendo ou passeando; nula a caminho ou fora dela.</summary>
    internal static OutingState? AtFair(WorldState world, Npc npc)
    {
        if (PastimeOuting.Of(world, npc) is not { Place: Selling or PastimeOuting.Fair } o) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        return now >= o.AtMs && now < o.AtMs + o.StayMs ? o : null;
    }

    // ------------------------------------------------------------------------------------------------ quem vende

    /// <summary>A decisão da manhã, uma por pessoa e dia de feira: sai do acaso semeado, sem mexer no sorteio de mais nada.</summary>
    private static bool Decided(WorldState world, Npc npc, FairSellerRules rules, long ms)
    {
        bool jobless = !world.HasWork(npc);
        return world.Rng.OneShot($"fair-sell-{npc.Id.Value}-{ms / DayMs(world)}").NextDouble() < rules.Chance + (jobless ? rules.Jobless : 0);
    }

    /// <summary>Quando esta pessoa sai de casa para vender hoje (se decidiu, mora perto e há mercadoria e lugar), e a barraca dela.</summary>
    private static (long LeaveMs, long WalkMs, long Closes, Workplace Store, int Stall)? Offer(WorldState world, GroceryRules g, Npc npc, long ms)
    {
        if (g.Stores is not { } stores) return null;
        foreach (var rule in stores)
        {
            if (rule.Fair is not { Sellers: { } rules } fair || Today(world, rule.LocationType, ms) is not var (opens, closes) || ms >= closes) continue;
            if (npc.AgeYears(world.CurrentDate) < rules.MinAgeYears || !Decided(world, npc, rules, ms)) continue;
            foreach (var store in world.Workplaces)
            {
                if (store.Closed || store.LocationType.Id != rule.LocationType || Groceries.WalkMs(world, g, npc, store) is var walk && walk > fair.NearMin * MinuteMs) continue;
                if (Math.Max(ms + walk, opens) + rules.MinHours * HourMs > closes) continue;
                var taken = world.Careers?.Outings?.Where(o => o.Place == Selling && o.Store == store.Id.Value).Select(o => o.Stall).ToList() ?? [];
                int places = Math.Min(FairGround.PlacesOf(world, store).Count, Math.Max(1, HomesNear(world, store, fair.NearMin) / rules.HomesPerStall)), free = 0;
                while (free < places && taken.Contains(free)) free++;
                if (free >= places || store.Stock.GetValueOrDefault(new ResourceType(g.Resource)) < rules.PerStall * (taken.Count + 1L)) continue; // sem lugar ou sem mercadoria para mais uma
                return (opens - rules.SetupMin * MinuteMs - walk, walk, closes, store, free);
            }
        }

        return null;
    }

    /// <summary>Quantas casas com gente moram a até <paramref name="nearMin"/> minutos da feira: a freguesia dela.</summary>
    private static int HomesNear(WorldState world, Workplace store, int nearMin)
    {
        double cells = nearMin * 60.0 * Math.Max(0.3, world.Players.WalkMps) / (1.4 * world.Players.CellM);
        int homes = 0;
        foreach (var h in world.Households)
            if (!h.IsEmpty && !h.IsHomeless && Math.Max(Math.Abs(h.Location.X - store.Location.X), Math.Abs(h.Location.Y - store.Location.Y)) <= cells) homes++;
        return homes;
    }

    /// <summary>Quem decidiu vender hoje sai para a barraca, se nada em casa vem antes (a refeição, a cama, a doença) e nenhum compromisso cai antes da volta.</summary>
    internal static bool TryGo(WorldState world, TickContext ctx, GroceryRules g, Npc npc, long nowMs, bool woke)
    {
        if (npc.ControllerId is not null || Offer(world, g, npc, nowMs) is not { } o || nowMs < o.LeaveMs || BodySymptoms.WantsRest(world, npc, nowMs)
            || (HomeLife.Value(world, npc, "hunger", nowMs) ?? 100) < g.LeaveHungerAbove) return false;
        long at = nowMs + o.WalkMs;
        if (ShopTrip.Plan(world, npc, o.WalkMs, (int)((o.Closes - at) / MinuteMs), g.SlackMin, nowMs, 0, woke: woke) is not { } plan) return false;
        Begin(world, ctx, npc, new OutingState { Npc = npc.Id.Value, Item = Selling, Place = Selling, StayMs = o.Closes - at, Store = o.Store.Id.Value, Stall = o.Stall }, plan, o.Store, nowMs);
        long every = (long)(FairGround.RuleOf(world, o.Store)!.Sellers!.PauseHours * HourMs);
        for (long pause = at + every; pause < o.Closes; pause += every)
            ctx.ScheduleEventAtMs(pause, LivingWorld.Simulation.Players.BodyTaskSystem.SystemName, $"{npc.Id.Value}|{pause}|op");
        Groceries.Say(world, npc, nowMs, "goSell", 0, 0);
        return true;
    }

    private static void Begin(WorldState world, TickContext ctx, Npc npc, OutingState state, (long AtMs, long BackMs) plan, Workplace store, long nowMs)
    {
        ShopTrip.Leave(world, ctx, npc, plan, "oa", "ob", nowMs, store.Location, store);
        state.Stage = PastimeOuting.Away;
        state.LeftMs = nowMs;
        state.AtMs = plan.AtMs;
        state.BackMs = plan.BackMs;
        PastimeOuting.Add(world.CareersLedger(), state);
        world.CareersChanged();
    }

    /// <summary>Na feira: a chegada de quem passeia (<c>oa</c>: come alguma coisa e fala com quem vende) e a pausa de quem vende (<c>op</c>).</summary>
    internal static void Event(WorldState world, Npc npc, OutingState trip, long atMs, string stage)
    {
        if (!npc.IsAlive || world.FindWorkplace(new WorkplaceId(trip.Store)) is not { Closed: false } store || FairGround.RuleOf(world, store)?.Sellers is not { } rules) return;
        if (stage == "oa" && trip.Place == PastimeOuting.Fair && trip.AtMs == atMs)
        {
            if (Arrive(world, store, npc, HouseOf(world, npc), trip.Stall, atMs) is not { } stall || At(world, store, stall, atMs) is not { } seller) return;
            if (trip.Stall != stall) { trip.Stall = stall; world.CareersChanged(); }
            Snack(world, npc, store, rules, seller);
            WorkTalk.AtStall(world, npc, seller, atMs);
            Greet(world, npc, trip.Store, rules, atMs);
        }
        else if (stage == "op" && trip.Place == Selling && atMs > trip.AtMs && atMs < trip.AtMs + trip.StayMs)
        {
            foreach (var gain in rules.PauseGains) HomeLife.Add(world, npc, gain.Need, gain.Amount, atMs);
            if (CriticalNeeds.HourChain(world) && CriticalNeeds.HungryNow(world, npc, world.CurrentDate.TotalMilliseconds)) MealsOut.EatPacked(world, npc, world.CurrentDate.TotalMilliseconds); // #1147: a banca vende o que tem, e pode não ter: a comida é a que trouxe de casa
            Snack(world, npc, store, rules, null); // o que come da própria banca ela paga à feira, sem parte
        }
    }

    /// <summary>Uma unidade da banca, comida ali (mais, no passo de uma hora, enquanto há fome): paga da carteira; sem dinheiro ou sem estoque, não come.</summary>
    private static void Snack(WorldState world, Npc npc, Workplace store, FairSellerRules rules, Npc? seller)
    {
        if (Groceries.RulesOf(world)?.Groceries is not { } g || rules.Snack <= 0) return;
        var resource = new ResourceType(g.Resource);
        long now = world.CurrentDate.TotalMilliseconds, price = store.Prices.GetValueOrDefault(resource);
        do
        {
            if (price <= 0 || store.Stock.GetValueOrDefault(resource) < 1 || (HomeLife.Value(world, npc, "hunger", now) ?? 100) > 100 - rules.Snack || !npc.TryDebitWallet(new Money(price)).IsSuccess) return;
            store.Withdraw(resource, 1);
            store.CreditTreasury(new Money(price));
            LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.NoteTrade(world, npc, store, resource, 1, price);
            HomeLife.Add(world, npc, "hunger", rules.Snack, now);
            if (seller is not null) Pay(world, store, seller, price, now);
        }
        while (CriticalNeeds.HourChain(world) && CriticalNeeds.HungryNow(world, npc, now)); // #1147: a manhã na banca é longa: quem está com fome compra outra, até passar a fome
    }

    /// <summary>O freguês foi atendido: a parte de quem vende, o contato (a gripe pega na banca) e as palavras do balcão.</summary>
    internal static void Served(WorldState world, TickContext ctx, Npc customer, Workplace store, Npc seller, long coins, long nowMs)
    {
        Pay(world, store, seller, coins, nowMs);
        if (seller.Id == customer.Id) return;
        Illness.OnContact(world, ctx, customer, seller, "shop", nowMs);
        WorkTalk.AtStall(world, customer, seller, nowMs);
    }

    /// <summary>O corpo do jogador comprou a pé numa barraca: a parte é de quem vende na mais perto dele.</summary>
    internal static void PlayerBought(WorldState world, Npc buyer, Workplace store, long coins)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (FairGround.RuleOf(world, store)?.Sellers is null || StallsAt(world, store, now) is not { Count: > 0 } open) return;
        var places = FairGround.PlacesOf(world, store);
        var here = buyer.CurrentLocation;
        int near = open.OrderBy(i => Math.Max(Math.Abs(places[i % places.Count].Cell.X - here.X), Math.Abs(places[i % places.Count].Cell.Y - here.Y))).ThenBy(i => i).First();
        if (At(world, store, near, now) is { } seller) Pay(world, store, seller, coins, now);
    }

    private static void Pay(WorldState world, Workplace store, Npc seller, long coins, long nowMs)
    {
        if (FairGround.RuleOf(world, store)?.Sellers is not { } rules || PastimeOuting.Of(world, seller) is not { Place: Selling } trip) return;
        long part = (long)Math.Round(coins * rules.Cut, MidpointRounding.AwayFromZero);
        if (part <= 0 || !store.TryDebitTreasury(new Money(part)).IsSuccess) return;
        seller.CreditWallet(new Money(part));
        trip.Earned += part;
        world.CareersChanged();
        Shortfall.OnIncome(world, seller, nowMs); // a renda paga o fiado, como a do turno
    }

    /// <summary>A volta de quem vendeu: o que as horas de barraca deram e tiraram, e o fresco que a casa precisava.</summary>
    internal static void Settle(WorldState world, TickContext ctx, Npc npc, OutingState trip, long nowMs)
    {
        if (world.FindWorkplace(new WorkplaceId(trip.Store)) is not { } store || FairGround.RuleOf(world, store)?.Sellers is not { } rules) return;
        foreach (var e in rules.Effects) HomeLife.Add(world, npc, e.Need, e.PerHour * trip.StayMs / HourMs, nowMs);
        Groceries.Say(world, npc, nowMs, "sold", 0, trip.Earned);
        Groceries.TakeHome(world, ctx, npc, store, trip.Stall, nowMs);
    }

    // ------------------------------------------------------------------------------------------------ quem vai

    /// <summary>#1122: esta casa conta com alguém vendendo na feira de hoje? Não sabe de longe: conta, até dar com a feira vazia. Cada ida perdida seguida divide a vontade (<c>doubt</c>), e quem conhece
    /// alguém que saiu para vender hoje ouviu dele. Uma decisão por casa e dia, do acaso semeado.</summary>
    internal static bool Expects(WorldState world, GroceryStore rule, Workplace store, Household household, HouseFood? house, long ms)
    {
        if (rule.Fair?.Sellers is not { } rules || house is not { FairEmpty: > 0 and var lost } || Told(world, store, household)) return true;
        double will = 1;
        for (int i = 0; i < lost; i++) will *= 1 - (rules.Doubt ?? DefaultDoubt);
        return world.Rng.OneShot($"fair-hope-{household.Id.Value}-{ms / DayMs(world)}").NextDouble() < will;
    }

    /// <summary>Sem <c>doubt</c> no dado: cada ida perdida corta a vontade pela metade.</summary>
    private const double DefaultDoubt = 0.5;

    private static bool Told(WorldState world, Workplace store, Household household)
    {
        if (world.Careers?.Outings is not { } list) return false;
        foreach (var o in list)
            if (o.Place == Selling && o.Store == store.Id.Value)
                foreach (var member in household.Members)
                    if (member.Value == o.Npc || world.Relationships.ContainsKey(new RelationshipKey(member, new NpcId(o.Npc)))) return true;
        return false;
    }

    /// <summary>#1122: na chegada: a barraca escolhida na saída ou, se ali não há ninguém, outra aberta; nula e a casa se lembra quando a feira está vazia.</summary>
    internal static int? Arrive(WorldState world, Workplace store, Npc npc, HouseFood? house, int? stall, long nowMs)
    {
        if (At(world, store, stall, nowMs) is null) stall = FairGround.Pick(world, store, npc, nowMs);
        if (house is null || stall is not null && house.FairEmpty == 0) return stall;
        house.FairEmpty = stall is null ? house.FairEmpty + 1 : 0;
        world.FoodChanged();
        return stall;
    }

    /// <summary>A hora em que esta casa quer ir à feira de hoje: espalhada pela manhã, uma por casa e dia, e mais cedo quanto menos fresco ela tem (sem nada, na abertura).</summary>
    internal static long WantMs(WorldState world, GroceryRules g, GroceryStore rule, Household household, long ms)
    {
        if (rule.Fair is not { } fair || Today(world, rule.LocationType, ms) is not var (opens, closes)) return long.MaxValue;
        double fresh = Math.Clamp(Groceries.FreshDaysOf(world, g, household, ms) / fair.BelowDays, 0, 1);
        long span = Math.Max(0, closes - opens - (fair.StayMin + fair.NearMin) * MinuteMs);
        return opens + (long)(span * fresh * world.Rng.OneShot($"fair-when-{household.Id.Value}-{ms / DayMs(world)}").NextDouble());
    }

    /// <summary>Quando olhar de novo por causa da feira de hoje: a hora de sair para vender, a hora da casa ou, passada ela, daqui a pouco (alguém ainda pode montar a barraca).</summary>
    internal static long NextMs(WorldState world, GroceryRules g, Npc npc, Household household, HouseFood house, long nowMs)
    {
        long next = long.MaxValue, retry = nowMs + g.RetryMin * MinuteMs;
        if (g.Stores is not { } stores || npc.ControllerId is not null) return next;
        foreach (var rule in stores)
        {
            if (rule.Fair is not { Sellers: not null } fair || Today(world, rule.LocationType, nowMs) is not var (_, closes) || nowMs >= closes) continue;
            if (Offer(world, g, npc, nowMs) is { } o) next = Math.Min(next, o.LeaveMs > nowMs ? o.LeaveMs : retry);
            if (house.FairDay != nowMs / DayMs(world) + 1 && Groceries.GapPassed(world, g, house, nowMs) && Groceries.FreshDaysOf(world, g, household, nowMs) < fair.BelowDays)
                next = Math.Min(next, WantMs(world, g, rule, household, nowMs) is var want && want > nowMs ? want : retry);
        }

        return next;
    }

    private static HouseFood? HouseOf(WorldState world, Npc npc) => npc.Household is { } home ? world.Food?.Of(home.Value) : null;

    /// <summary>O passeio na feira cabe agora? A feira do dado (<c>outing.store</c>), aberta na chegada, a pé de casa, e em que a casa conta com quem venda (<see cref="Expects"/>).</summary>
    internal static (Workplace Store, (long AtMs, long BackMs) Plan, int Stall)? Stroll(WorldState world, Npc npc, PlanOuting o, int slackMin, int stayMin, long nowMs)
    {
        if (Groceries.RulesOf(world)?.Groceries is not { } g || Today(world, o.Store, nowMs) is not var (_, closes) || nowMs >= closes) return null;
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } home || g.Stores?.FirstOrDefault(r => r.LocationType == o.Store) is not { } rule) return null;
        foreach (var store in world.Workplaces)
            if (!store.Closed && store.LocationType.Id == o.Store && FairGround.RuleOf(world, store) is { Sellers: not null } fair && Groceries.WalkMs(world, g, npc, store) is var walk && walk <= fair.NearMin * MinuteMs
                && nowMs + walk + stayMin * MinuteMs <= closes && FairGround.PlacesOf(world, store).Count > 0 && Expects(world, rule, store, home, HouseOf(world, npc), nowMs)
                && ShopTrip.Plan(world, npc, walk, stayMin, slackMin, nowMs, o.Store) is { } plan) return (store, plan, FairGround.Pick(world, store, npc, nowMs + walk) ?? 0);
        return null;
    }

    internal static bool StartStroll(WorldState world, TickContext ctx, Npc npc, string item, PlanOuting o, int slackMin, int stayMin, long nowMs)
    {
        if ((Stroll(world, npc, o, slackMin, stayMin, nowMs) ?? Stroll(world, npc, o, slackMin, stayMin = o.StayMinMin, nowMs)) is not { } go) return false;
        Begin(world, ctx, npc, new OutingState { Npc = npc.Id.Value, Item = item, Place = PastimeOuting.Fair, StayMs = stayMin * MinuteMs, Store = go.Store.Id.Value, Stall = go.Stall }, go.Plan, go.Store, nowMs);
        return true;
    }
}
