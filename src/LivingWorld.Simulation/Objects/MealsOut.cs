using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#349: a comida de fora, tudo em dado (<c>Shopping.mealsOut</c>). Quem está em casa com fome e sem comida, sem tempo de cozinhar ou cansado demais sai para comer (a lanchonete, o restaurante), pelo
/// caminho comum das idas (<see cref="ShopTrip"/>); paga a refeição, mata a fome na hora e traz a de quem ficou em casa com fome. No turno, a pausa só alimenta quem levou a marmita (da despensa de casa) ou
/// compra o almoço perto do trabalho. A moeda vai da carteira ao caixa e a refeição sai do estoque do lugar. A mesma regra para o NPC e para o corpo do jogador.</summary>
public static class MealsOut
{
    public const string Empty = "empty";
    public const string NoTime = "time";
    public const string Tired = "tired";
    public const string Ordered = "order";

    private const long MinuteMs = 60_000L;
    private const string Hunger = "hunger";

    public static MealsOutRules? RulesOf(WorldState world) => Groceries.RulesOf(world)?.MealsOut;

    /// <summary>O afazer de depois da refeição espera agora (<see cref="MealsOutRules.ChoresWait"/>): alguém da casa está cozinhando ou comendo.</summary>
    internal static bool ChoresWait(WorldState world, Npc npc) =>
        RulesOf(world) is { ChoresWait: true } && npc.Household is { } hid && world.FindHousehold(hid) is { } household && Groceries.MealUnderWay(world, household);

    /// <summary>Um lugar de comer com refeição no estoque, a caminhada até ele, a ida (#296: de carro, se é de carro que ela vai) e o preço.</summary>
    private readonly record struct Eatery(MealPlace Place, Workplace Store, long WalkMs, long GoMs, long Price);

    private static IEnumerable<Eatery> Eateries(WorldState world, MealsOutRules m, Npc npc, long nowMs, bool home = true)
    {
        var meal = new ResourceType(m.Resource);
        foreach (var place in m.Places)
            foreach (var store in world.Workplaces)
                if (!store.Closed && store.LocationType.Id == place.LocationType && store.Stock.GetValueOrDefault(meal) >= 1 && store.Prices.GetValueOrDefault(meal) is > 0 and var price
                    && ShopTrip.WalkToMs(world, npc, store, place.WalkMin) is var walk)
                    yield return new Eatery(place, store, walk, home ? ShopTrip.GoMs(world, npc, walk, 0, place.StayMin, nowMs) : walk, price);
    }

    // ------------------------------------------------------------------------------------------------ sair para comer

    /// <summary>Por que esta pessoa comeria fora agora (<see cref="Empty"/>, <see cref="NoTime"/>, <see cref="Tired"/>), ou nulo. Só lê o mundo.</summary>
    internal static string? Reason(WorldState world, GroceryRules g, MealsOutRules m, Npc npc, Household household, HouseFood house, long nowMs)
    {
        if ((HomeLife.Value(world, npc, Hunger, nowMs) ?? 100) >= m.HungerBelow || Groceries.MealUnderWay(world, household)) return null;
        if (Groceries.DaysOf(world, g, household, nowMs) < Groceries.EmptyDays) return Empty;
        if (FoodSpoilage.Usable(world, npc, household, g.MealResource, nowMs) >= 1) return null; // a refeição pronta: é só sentar
        if (HomePlan.NextCommitment(world, npc, nowMs) is { } next && next.Leave > nowMs && next.Leave - nowMs < m.CookMin * MinuteMs) return NoTime;
        return m.TiredBelow > 0 && (HomeLife.Value(world, npc, "sleep", nowMs) ?? 100) < m.TiredBelow
            && (house.LastMealOutMs <= 0 || nowMs - house.LastMealOutMs >= (long)(m.TiredEveryHours * WorldMillis.PerHour)) ? Tired : null;
    }

    /// <summary>Quem decide sozinho sai para comer, se há motivo, lugar aberto na chegada, tempo e dinheiro (sem comida em casa, a reserva da casa não segura). Verdadeiro se saiu.</summary>
    internal static bool TryGo(WorldState world, TickContext ctx, GroceryRules g, Npc npc, Household household, HouseFood house, long nowMs, bool woke)
    {
        if (RulesOf(world) is not { } m || Reason(world, g, m, npc, household, house, nowMs) is not { } reason || BodySymptoms.WantsRest(world, npc, nowMs)) return false;
        long money = Affordable(world, g, npc, household, reason, nowMs);
        Eatery? best = null;
        (long AtMs, long BackMs) when = default;
        double bestScore = double.MaxValue;
        foreach (var e in Eateries(world, m, npc, nowMs))
        {
            if (e.Price > money || ShopTrip.Plan(world, npc, e.GoMs, e.Place.StayMin, m.SlackMin, nowMs, e.Place.LocationType, hungry: reason == Empty, noMeal: true, woke: woke) is not { } plan) continue;
            double score = e.Price + 2.0 * e.GoMs / MinuteMs * g.MinuteCost - m.PointCoins * Worth(world, npc, e.Place, nowMs);
            if (score < bestScore) (best, when, bestScore) = (e, plan, score);
        }

        if (best is not { } chosen) return false;
        Begin(world, ctx, npc, house, chosen, when, reason, nowMs);
        return true;
    }

    /// <summary>O que esta pessoa pode gastar comendo fora: com a casa vazia, a carteira (a reserva das contas não segura, comer vem antes); nos outros casos, o que passa da reserva da casa. Em todos fica o
    /// dinheiro da comida do mercado até a próxima renda (<see cref="IncomeBudget.FoodUntil"/>, a conta do balcão; sem renda à vista, a de um dia): quem tem pouco compra a comida de dias, não uma refeição.</summary>
    private static long Affordable(WorldState world, GroceryRules g, Npc npc, Household household, string reason, long nowMs)
    {
        long money = reason == Empty ? npc.Wallet.Amount : Groceries.Spendable(world, g, npc, household, nowMs);
        long food = (long)Math.Ceiling(IncomeBudget.FoodUntil(world, g, household, Shortfall.IncomeInDays(world, household, nowMs) ?? 1, Shortfall.RulesOf(world)?.UntilIncome?.ExtraDays ?? 0, nowMs) - 1e-9) * Groceries.FreshPrice(world, g);
        return Math.Min(money, HomePlan.HouseMoney(world, npc) - food);
    }

    /// <summary>Quantos pontos de necessidade a refeição do lugar daria a esta pessoa agora (o que passa do cheio não conta).</summary>
    private static double Worth(WorldState world, Npc npc, MealPlace place, long nowMs)
    {
        double sum = 0;
        foreach (var gain in place.Gains) sum += Math.Min(gain.Amount, 100 - (HomeLife.Value(world, npc, gain.Need, nowMs) ?? 100));
        return sum;
    }

    private static void Begin(WorldState world, TickContext ctx, Npc npc, HouseFood house, Eatery to, (long AtMs, long BackMs) plan, string reason, long nowMs)
    {
        house.Trip = new GroceryTrip { Npc = npc.Id.Value, Store = to.Store.Id.Value, AtMs = plan.AtMs, BackMs = plan.BackMs, FreshOnly = true, Meal = reason };
        world.FoodLedger().Out++;
        world.FoodChanged();
        Wardrobe.Outing(world, npc, nowMs, to.Store.Location);
        ShopTrip.Leave(world, ctx, npc, plan, "ga", "gb", nowMs, to.Store.Location, to.Store, to.WalkMs);
        string? text = reason switch { Empty => "eatOutEmpty", NoTime => "eatOutTime", Tired => "eatOutTired", _ => null };
        if (text is not null) Groceries.Say(world, npc, nowMs, text, 0, 0, Groceries.PlaceName(world, to.Store));
    }

    /// <summary>Os lugares de comer que o corpo do jogador pode escolher agora (abertos na chegada, com volta antes do turno): o tipo, o nome, o preço, os minutos da ida e se é de carro (#296).</summary>
    public static IReadOnlyList<(int Type, string Name, long Price, int GoMin, bool Car)> Offers(WorldState world, Npc npc, long nowMs)
    {
        if (RulesOf(world) is not { } m) return [];
        var list = new List<(int, string, long, int, bool)>();
        foreach (var e in Eateries(world, m, npc, nowMs))
            if (ShopTrip.Plan(world, npc, e.GoMs, e.Place.StayMin, m.SlackMin, nowMs, e.Place.LocationType, ordered: true) is not null)
                list.Add((e.Place.LocationType, Groceries.PlaceName(world, e.Store), e.Price, (int)Math.Ceiling(e.GoMs / (double)MinuteMs), e.GoMs < e.WalkMs));
        return list;
    }

    /// <summary>A ordem do jogador "comer fora": o corpo conduzido sai pela mesma ida. Devolve o motivo da recusa ou nulo.</summary>
    public static string? PlayerGo(WorldState world, TickContext ctx, Npc npc, int locationType, long nowMs)
    {
        if (RulesOf(world) is not { } m || CareerWork.CatalogOf(world) is not { } careers) return "o cenário não tem onde comer fora";
        if (CareerWork.IsAway(world, npc)) return "já está fora de casa";
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household || FoodSpoilage.Open(world, household, nowMs) is not { } house) return "sem casa";
        if (house.Trip is not null) return "alguém da casa já saiu para comprar ou comer";
        if (!CriticalNeeds.AtHomeNow(world, npc)) return "precisa estar em casa (a ida sai da porta de casa)";
        foreach (var e in Eateries(world, m, npc, nowMs))
        {
            if (e.Place.LocationType != locationType) continue;
            if (npc.Wallet.Amount < e.Price) return $"a refeição custa {e.Price}";
            if (ShopTrip.Plan(world, npc, e.GoMs, e.Place.StayMin, m.SlackMin, nowMs, locationType, ordered: true) is not { } plan)
                return CareerWork.PlaceIsOpen(world, careers, locationType, nowMs + e.GoMs) ? "não dá tempo antes do turno" : "está fechado na chegada";
            Begin(world, ctx, npc, house, e, plan, Ordered, nowMs);
            return null;
        }

        return "não há refeição à venda agora";
    }

    /// <summary>Os eventos da ida: na chegada (<c>ga</c>) paga e come; na volta (<c>gb</c>) guarda a refeição que trouxe para quem ficou.</summary>
    internal static void TripEvent(WorldState world, TickContext ctx, GroceryRules g, Npc npc, Household household, HouseFood house, GroceryTrip trip, long atMs, string stage)
    {
        long nowMs = world.CurrentDate.TotalMilliseconds;
        if (stage == "ga" && trip.AtMs == atMs && !trip.Done)
        {
            trip.Done = true;
            world.FoodChanged();
            if (npc.IsAlive && !Eat(world, npc, household, house, trip, nowMs)) Groceries.Say(world, npc, nowMs, "noMeal", 0, 0);
            return;
        }

        if (stage != "gb" || trip.BackMs != atMs) return;
        house.Trip = null;
        world.FoodLedger().Out--;
        world.FoodChanged();
        if (trip.Carried > 0 && RulesOf(world) is { } m) FoodSpoilage.Stash(world, household, m.Resource, trip.Carried, trip.CarriedCoins, freshOnly: true, Groceries.PerDay(g, household), nowMs);
        if (trip is { Carried: > 0, For: { } who } && RulesOf(world) is { TakeawayHoldMin: > 0 } hold) house.Held = who.Select(id => new MealHeld(id, nowMs + hold.TakeawayHoldMin * MinuteMs)).ToList();
        ShopTrip.Return(world, ctx, npc);
    }

    /// <summary>As refeições deste recurso guardadas para outros da casa, que esta pessoa não come.</summary>
    internal static long HeldForOthers(WorldState world, HouseFood house, Npc npc, int resource, long nowMs)
    {
        if (house.Held is not { } held || RulesOf(world)?.Resource != resource) return 0;
        long units = 0;
        foreach (var h in held) if (h.Npc != npc.Id.Value && h.UntilMs > nowMs && world.FindNpc(new NpcId(h.Npc)) is { IsAlive: true }) units++;
        return units;
    }

    /// <summary>A pessoa sentou para comer: a refeição dela não está mais guardada (e a que venceu volta a ser de todos).</summary>
    internal static void Release(WorldState world, Household household, Npc npc, long nowMs)
    {
        if (world.Food?.Of(household.Id.Value) is not { Held: { } held } house) return;
        held.RemoveAll(h => h.Npc == npc.Id.Value || h.UntilMs <= nowMs);
        if (held.Count == 0) house.Held = null;
        world.FoodChanged();
    }

    private static bool Eat(WorldState world, Npc npc, Household household, HouseFood house, GroceryTrip trip, long nowMs)
    {
        if (RulesOf(world) is not { } m || world.FindWorkplace(new WorkplaceId(trip.Store)) is not { Closed: false } store) return false;
        MealPlace? place = null;
        foreach (var p in m.Places) if (p.LocationType == store.LocationType.Id) place = p;
        if (place is null || Pay(world, npc, store, m.Resource, 1) is not { } coins) return false;
        foreach (var gain in place.Gains) HomeLife.Add(world, npc, gain.Need, gain.Amount, nowMs);
        Fed(world, npc, place, nowMs);
        house.MealsOut++;
        house.MealsOutCoins += coins;
        house.LastMealOutMs = nowMs;
        if (m.Takeaway && Groceries.RulesOf(world)?.Groceries is { } g)
        {
            var hungry = HungryAtHome(world, g, m, npc, household, nowMs);
            long price = store.Prices.GetValueOrDefault(new ResourceType(m.Resource));
            long carried = Math.Min(hungry.Count, Math.Min(store.Stock.GetValueOrDefault(new ResourceType(m.Resource)), // o dinheiro da comida até a renda e o das contas ficam: leva as que dá
                Math.Max(0, trip.Meal == Ordered ? npc.Wallet.Amount : Affordable(world, g, npc, household, trip.Meal!, nowMs)) / price));
            if (carried > 0 && Pay(world, npc, store, m.Resource, carried) is { } more)
            {
                (trip.Carried, trip.CarriedCoins) = (carried, more);
                if (carried < hungry.Count) trip.For = hungry.OrderByDescending(h => h.Child).ThenBy(h => h.Level).ThenBy(h => h.Id).Take((int)carried).Select(h => h.Id).ToList();
            }
        }

        Groceries.Say(world, npc, nowMs, "ateOut", 1 + trip.Carried, coins + trip.CarriedCoins, Groceries.PlaceName(world, store));
        return true;
    }

    /// <summary>#1505: o lugar de comer deste balcão que serve agora: aberto, com refeição e a um preço que esta carteira paga. Nulo se não é um, ou se não serve.</summary>
    internal static (MealPlace Place, long Price)? ServesNow(WorldState world, Npc npc, Workplace store)
    {
        if (RulesOf(world) is not { } m || store.Closed || m.Places.FirstOrDefault(p => p.LocationType == store.LocationType.Id) is not { } place || !Groceries.HasStallNow(world, store)) return null;
        var meal = new ResourceType(m.Resource);
        long price = store.Prices.GetValueOrDefault(meal);
        if (price <= 0 || price > npc.Wallet.Amount || store.Stock.GetValueOrDefault(meal) < 1) return null;
        return CareerWork.CatalogOf(world) is { } careers && !CareerWork.PlaceIsOpen(world, careers, store.LocationType.Id, world.CurrentDate.TotalMilliseconds) ? null : (place, price);
    }

    /// <summary>#1505: quem já está no balcão come ali mesmo: a mesma conta de quem sai de casa para comer. Devolve o que custou, ou nulo.</summary>
    internal static long? EatHere(WorldState world, Npc npc, Workplace store, long nowMs)
    {
        if (ServesNow(world, npc, store) is not var (place, _) || Pay(world, npc, store, RulesOf(world)!.Resource, 1) is not { } coins) return null;
        foreach (var gain in place.Gains) HomeLife.Add(world, npc, gain.Need, gain.Amount, nowMs);
        Fed(world, npc, place, nowMs);
        return coins;
    }

    /// <summary>Quem ficou em casa com fome e ganha uma refeição na volta.</summary>
    private static List<(bool Child, double Level, long Id)> HungryAtHome(WorldState world, GroceryRules g, MealsOutRules m, Npc npc, Household household, long nowMs)
    {
        var hungry = new List<(bool Child, double Level, long Id)>();
        foreach (var id in household.Members)
            if (id != npc.Id && world.FindNpc(id) is { IsAlive: true } mate && CriticalNeeds.AtHomeNow(world, mate) && (HomeLife.Value(world, mate, Hunger, nowMs) ?? 100) is var level && level < m.HungerBelow
                && BodySymptoms.Refusing(world, mate, Hunger, nowMs) is null) // quem está enjoado não pede: a refeição estragaria
                hungry.Add((mate.AgeYears(world.CurrentDate) < g.MinAgeYears, level, id.Value));
        return hungry;
    }

    /// <summary>#836: o que o jogador lê antes de sair, com os textos do dado: o custo previsto (a dele e a de quem ficou com fome, até onde a carteira paga) e o aviso de que o que sobra não paga a comida
    /// da casa até a próxima renda, a conta que segura quem ninguém conduz. Só lê.</summary>
    public static string CostText(WorldState world, Npc npc, long price, long nowMs)
    {
        string cost = $"{price} moedas";
        if (RulesOf(world) is not { } m || Groceries.RulesOf(world) is not { Groceries: { } g, Texts: { } texts } || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household || price <= 0) return cost;
        long meals = m.Takeaway ? Math.Max(1, Math.Min(1 + HungryAtHome(world, g, m, npc, household, nowMs).Count, npc.Wallet.Amount / price)) : 1;
        if (meals > 1 && texts.TryGetValue("eatOutCost", out var many)) cost = Groceries.Fill(many, "", "", meals, meals * price);
        return texts.TryGetValue("eatOutTight", out var tight) && meals * price > Affordable(world, g, npc, household, Empty, nowMs) ? $"{cost}; {tight}" : cost;
    }

    /// <summary>A venda no balcão: a moeda da carteira ao caixa, a refeição sai do estoque. Devolve o que custou, ou nulo se não há dinheiro ou estoque.</summary>
    private static long? Pay(WorldState world, Npc npc, Workplace store, int resource, long units)
    {
        var meal = new ResourceType(resource);
        var cost = new Money(store.Prices.GetValueOrDefault(meal) * units);
        if (cost.Amount <= 0 || store.Stock.GetValueOrDefault(meal) < units || !npc.TryDebitWallet(cost).IsSuccess) return null;
        if (!store.Withdraw(meal, units).IsSuccess) { npc.CreditWallet(cost); return null; }
        store.CreditTreasury(cost);
        BehaviorDecisionSystem.NoteTrade(world, npc, store, meal, units, cost.Amount);
        return cost.Amount;
    }

    private static void Fed(WorldState world, Npc npc, MealPlace place, long atMs)
    {
        if (npc.ExtraNeeds is not null) HomePlan.NoteServed(world, npc, Hunger, atMs);
        FoodNutrition.AteOut(world, npc, place.Diet, atMs);
    }

    // ------------------------------------------------------------------------------------------------ o almoço do turno

    /// <summary>Quem sai para o turno com pausa de comer leva a marmita da despensa de casa (a primeira do dado que há e que a pessoa aceita), se está de pé há tempo de prepará-la.</summary>
    internal static void Pack(WorldState world, TickContext? ctx, Npc npc, CareerJob job, IReadOnlyList<ShiftBreak>? breaks, long nowMs)
    {
        job.Lunchbox = 0;
        if (npc.ExtraNeeds is null) return;
        Bite(world, ctx, npc, NextMealMs(job, breaks), nowMs);
        if (RulesOf(world)?.Lunch is null || breaks is null || !breaks.Any(b => b.Gains.Any(x => x.Need == Hunger && x.Amount > 0))) return;
        job.Lunchbox = FromPantry(world, ctx, npc, nowMs);
    }

    /// <summary>#1147 (<c>bedtime.chain</c>): de hora em hora, quem ia sair com fome (abaixo da linha em que a procura, <c>seek</c>) come algo às pressas antes de fechar a porta, da despensa, como já se troca às pressas
    /// (<c>Wardrobe.Hurry</c>). A hora entre acordar e sair não tem outro instante de decisão: sem isto a pessoa saía em jejum com a comida em casa. Come também quem, no ritmo do próprio corpo, chegaria à próxima
    /// refeição do turno (<paramref name="nextMs"/>) abaixo da linha crítica: o herói gasta o dobro, saía com 60 e chegava ao almoço com zero.</summary>
    private static void Bite(WorldState world, TickContext? ctx, Npc npc, long nextMs, long nowMs)
    {
        if (npc.ControllerId is not null || PlateOf(world) is not { } plate || CriticalNeeds.RulesOf(world) is not { Seek: { } seek }
            || (HomeLife.Value(world, npc, Hunger, nowMs) ?? 100) is var level && (!seek.TryGetValue(Hunger, out double line) || level >= line && !StarvesBy(world, npc, level, nextMs, nowMs)) || BodySymptoms.Refusing(world, npc, Hunger, nowMs) is not null) return;
        if (FromPantry(world, ctx, npc, nowMs, packed: false) is not (> 0 and var share)) return;
        HomeLife.Add(world, npc, Hunger, plate * share, nowMs);
        HomePlan.NoteServed(world, npc, Hunger, nowMs);
    }

    /// <summary>A primeira pausa de comer do turno em <paramref name="job"/>, ou o fim dele se não há.</summary>
    private static long NextMealMs(CareerJob job, IReadOnlyList<ShiftBreak>? breaks)
    {
        long next = job.WorkEndMs;
        foreach (var b in breaks ?? [])
            foreach (var gain in b.Gains)
                if (gain.Need == Hunger && gain.Amount > 0) next = Math.Min(next, job.ArriveMs + (long)(b.AfterHours * WorldMillis.PerHour));
        return next;
    }

    private static bool StarvesBy(WorldState world, Npc npc, double level, long atMs, long nowMs) =>
        CriticalNeeds.RulesOf(world) is { } rules && rules.Below.TryGetValue(Hunger, out double low) && CriticalNeeds.LazyOf(npc, Hunger) is { } lazy
        && level - HomeLife.AwakeRate(world, npc, Hunger, lazy.DecayRatePerHour) * Math.Max(0, atMs - nowMs) / WorldMillis.PerHour < low;

    private static double FromPantry(WorldState world, TickContext? ctx, Npc npc, long nowMs, bool packed = true)
    {
        if (RulesOf(world)?.Lunch is not { } lunch || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household || world.Food?.Of(hid.Value) is not { } house
            || !CriticalNeeds.HourChain(world) && nowMs - Rhythm.AnchorMs(world, npc, nowMs) < lunch.PackMin * MinuteMs) return 0; // acordou em cima da hora: saiu sem marmita (#1147: no passo de uma hora os minutos do despertar não existem)
        foreach (var item in lunch.Box)
        {
            if (FoodSpoilage.Usable(world, npc, household, item.Resource, nowMs) < 1) continue;
            var use = new ObjectUseDef("lunchbox", "Marmita", 1, [new UseEffect(Hunger, 1)], [new UseConsume(item.Resource, 1)]);
            FoodSpoilage.Take(world, ctx, npc, use, nowMs);
            FoodNutrition.Finished(world, npc);
            household.Withdraw(new ResourceType(item.Resource), 1);
            if (packed) house.Lunchboxes++;
            world.FoodChanged();
            return item.Share;
        }

        return 0;
    }

    /// <summary>#1147: longe de casa e com fome, num posto sem marmita própria (a banca da feira), a pessoa come o que trouxe: uma unidade sai da despensa, como na pausa do turno comum. Casa sem comida, nada.</summary>
    internal static bool EatPacked(WorldState world, Npc npc, long nowMs)
    {
        if (PlateOf(world) is not { } plate || BodySymptoms.Refusing(world, npc, Hunger, nowMs) is not null || FromPantry(world, null, npc, nowMs) is not (> 0 and var share)) return false;
        HomeLife.Add(world, npc, Hunger, plate * share, nowMs);
        return true;
    }

    /// <summary>A pausa de comer do turno: quanto da fome dela a pessoa mata (0 a 1). A marmita que levou; senão o almoço comprado no lugar mais barato aberto na hora; senão nada. Sem <c>lunch</c> no dado, 1
    /// (a pausa alimenta de graça). <paramref name="job"/> nulo: o turno comum, sem carreira (a marmita sai da despensa na hora).</summary>
    internal static double AtBreak(WorldState world, Npc npc, CareerJob? job, long atMs, long nowMs) => AtBreak(world, npc, job, atMs, nowMs, out _);

    /// <summary>#1147: os pontos de fome que a pausa de comer mata. A mesma porção da despensa que em casa enche a pessoa dava 27 a 30 pontos no posto, menos de três horas de fome: quem saía às 8 h alimentado voltava às
    /// 18 h com a fome a zero. Com <see cref="LunchRules.Plate"/> no dado, o prato vale o que vale; sem ele, a fração dos pontos do cargo, como antes.</summary>
    internal static double LunchGain(WorldState world, Npc npc, CareerJob? job, double amount, long atMs, long nowMs)
    {
        double share = AtBreak(world, npc, job, atMs, nowMs, out var plate);
        return share * Math.Max(amount, plate ?? 0);
    }

    /// <summary>#1147: o prato cheio vale no passo de uma hora com a rotina encadeada (<c>bedtime.chain</c>), em que quem volta do turno com fome não come nos minutos seguintes. Fora dele, os pontos do cargo.</summary>
    private static double? PlateOf(WorldState world) =>
        CriticalNeeds.HourChain(world) ? RulesOf(world)?.Lunch?.Plate : null;

    private static double AtBreak(WorldState world, Npc npc, CareerJob? job, long atMs, long nowMs, out double? plate)
    {
        plate = PlateOf(world);
        if (RulesOf(world) is not { Lunch: not null } m || npc.ExtraNeeds is null) return 1;
        if (job is { Lunchbox: > 0 and var share }) { job.Lunchbox = 0; return share; }
        if (job is null && FromPantry(world, null, npc, atMs) is > 0 and var packed) return packed;
        var house = npc.Household is { } hid ? world.Food?.Of(hid.Value) : null;
        Eatery? best = null;
        // #1147: com fome crítica no meio do turno e dinheiro no bolso, a pessoa almoça: a comida que a casa ainda vai comprar até a renda não a deixa em jejum até a noite
        bool faint = plate is not null && CriticalNeeds.RulesOf(world) is { } body && body.Below.TryGetValue(Hunger, out double low) && (HomeLife.Value(world, npc, Hunger, nowMs) ?? 100) < low;
        long money = !faint && npc.Household is { } own && world.FindHousehold(own) is { } family && Groceries.RulesOf(world)?.Groceries is { } g ? Affordable(world, g, npc, family, Empty, atMs) : npc.Wallet.Amount; // a comida da casa até a renda vem antes
        if (CareerWork.CatalogOf(world) is { } careers)
            foreach (var e in Eateries(world, m, npc, nowMs, home: false))
                if (e.Price <= money && CareerWork.PlaceIsOpen(world, careers, e.Place.LocationType, atMs) && (best is not { } b || e.Price < b.Price)) best = e;
        if (best is { } to && Pay(world, npc, to.Store, m.Resource, 1) is { } coins)
        {
            if (house is not null) { house.LunchesBought++; house.MealsOutCoins += coins; world.FoodChanged(); }
            FoodNutrition.AteOut(world, npc, to.Place.Diet, atMs);
            if (plate is not null) foreach (var gain in to.Place.Gains) if (gain.Need == Hunger) plate = gain.Amount; // o prato pago é o do lugar
            if (npc.ControllerId is not null) Groceries.Say(world, npc, nowMs, "lunchBought", 1, coins, Groceries.PlaceName(world, to.Store));
            return 1;
        }

        if (house is not null) { house.LunchesMissed++; world.FoodChanged(); }
        if (npc.ControllerId is not null) Groceries.Say(world, npc, nowMs, "lunchMissed", 0, 0);
        return 0;
    }

    /// <summary>O turno acabou antes da pausa de comer: a pessoa come a marmita na volta.</summary>
    internal static void Unpack(WorldState world, Npc npc, CareerJob job, IReadOnlyList<ShiftBreak>? breaks, long nowMs)
    {
        if (job.Lunchbox <= 0) return;
        double gain = 0;
        foreach (var b in breaks ?? []) foreach (var x in b.Gains) if (x.Need == Hunger) gain = Math.Max(gain, x.Amount);
        HomeLife.Add(world, npc, Hunger, Math.Max(gain, PlateOf(world) ?? 0) * job.Lunchbox, nowMs);
        job.Lunchbox = 0;
        if (npc.ExtraNeeds is not null) HomePlan.NoteServed(world, npc, Hunger, nowMs);
    }
}
