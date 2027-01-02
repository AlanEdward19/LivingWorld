using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1371: o lugar que serve quem chega (<see cref="PlaceUse"/>): a mesa do salão da escola, o barril da taverna. O que se come ali sai do estoque do lugar, que o repõe na cidade
/// com o caixa dele; acabou, ninguém é servido até chegar mais.</summary>
internal static class PlacePantry
{
    private const int NeighbourShare = 4; // por dia, no máximo um quarto do que os vendedores da cidade têm: as mesas todas juntas, para não esvaziar a banca de quem compra para casa

    private static readonly ConditionalWeakTable<ObjectCatalog, HashSet<string>> Serving = new(), Shared = new();

    // --- o dado ---

    internal static Result<PlaceUse?> Parse(JsonNode? node, string path, bool spends, bool other)
    {
        if (node is null) return Result<PlaceUse?>.Ok(null);
        if (node is not JsonObject block) return Fail("precisa ser um objeto");
        if (block.Select(f => f.Key).FirstOrDefault(k => k is not ("keep" or "price" or "below" or "minAge")) is { } odd) return Fail($"{odd}: campo desconhecido");
        if (!Whole("keep", 10_000, out int keep) || !Whole("price", 1_000_000, out int price) || !Whole("below", 100, out int below) || !Whole("minAge", 120, out int age)) return Fail("keep, price, below e minAge são inteiros (até 10000, 1000000, 100 e 120)");
        if (!spends && (keep > 0 || below > 0)) return Fail("keep e below só valem num uso com consumes (o que o lugar serve)");
        if (spends && other) return Fail("o lugar serve um uso com tempo próprio, sem produces, action nem remedy");
        return Result<PlaceUse?>.Ok(new PlaceUse(keep, price, below, age));

        Result<PlaceUse?> Fail(string why) => Result<PlaceUse?>.Fail($"{path}.place: {why}");
        bool Whole(string field, int most, out int value)
        {
            value = 0;
            return block[field] is null || block[field] is JsonValue v && v.TryGetValue(out value) && value >= 0 && value <= most;
        }
    }

    private static HashSet<string> Pieces(ObjectCatalog catalog, bool served) => served
        ? Serving.GetValue(catalog, static c => [.. c.Objects.Where(o => o.Uses?.Any(u => Serves(u)) == true).Select(o => o.Id)])
        : Shared.GetValue(catalog, static c => [.. c.Objects.Where(o => o.Uses?.Any(u => u.Place is not null) == true).Select(o => o.Id)]);

    // --- quem usa ---

    /// <summary>Há ali alguma peça aberta a quem está no lugar?</summary>
    internal static bool Open(WorldState world, Building building) => world.ObjectCatalog is { } catalog && Pieces(catalog, served: false) is { Count: > 0 } open && Shop(world, building) is not null
        && HomeFurniture.Of(building, catalog).Any(p => p.Spot is not null && open.Contains(p.Id));

    /// <summary>O lugar que paga este uso com o próprio estoque; nulo se ele é de despensa de casa (ou não gasta nada).</summary>
    internal static Workplace? Of(WorldState world, Building? building, ObjectUseDef use) =>
        Serves(use) && building is not null && world.EconomyRules.Enabled ? Shop(world, building) : null;

    /// <summary>O lugar entrega alguma coisa dele: o que sai do estoque, ou o que só se paga (#1281: a mesa de sinuca).</summary>
    private static bool Serves(ObjectUseDef use) => use.Place is not null && (use.Consumes is { Count: > 0 } || use.Place.Price > 0);

    private static Workplace? Shop(WorldState world, Building building)
    {
        foreach (var place in world.Workplaces)
            if (place.Building == building.Id) return place;
        return null;
    }

    /// <summary>O que o lugar cobra por este uso: o preço do dado, no bairro dele (#1367).</summary>
    private static long PriceIn(WorldState world, Workplace shop, ObjectUseDef use) => world.LocalPrice(shop.Location, use.Place!.Price);

    internal static string Label(WorldState world, Building building, ObjectUseDef use) =>
        use.Place is { Price: > 0 } && Of(world, building, use) is { } shop && PriceIn(world, shop, use) is var price ? $"{use.Name} ({price} {(price == 1 ? "moeda" : "moedas")})" : use.Name;

    /// <summary>Por que o lugar não serve agora; nulo se serve.</summary>
    internal static string? Shortage(WorldState world, Npc npc, ObjectUseDef use, Workplace shop)
    {
        if (shop.Closed) return "o lugar está fechado";
        if (!OpenAt(world, shop, world.CurrentDate.TotalMilliseconds)) return "o lugar está fechado a esta hora"; // #1281
        if (!Attended(world, shop)) return "não há ninguém para atender agora";
        if (npc.AgeYears(world.CurrentDate) < use.Place!.MinAge) return $"só servimos a partir dos {use.Place.MinAge} anos";
        foreach (var c in use.Consumes ?? [])
            if (shop.Stock.GetValueOrDefault(new ResourceType(c.Resource)) < c.Quantity) return "acabou o que servir aqui; amanhã chega mais";
        return npc.Wallet.Amount < PriceIn(world, shop, use) ? $"faltam moedas (são {PriceIn(world, shop, use)})" : null;
    }

    /// <summary>#1281: o lugar atende nessa hora (o horário é o de <c>Careers.places</c>; sem ele, sempre).</summary>
    internal static bool OpenAt(WorldState world, Workplace shop, long ms) =>
        Careers.CareerWork.CatalogOf(world) is not { } careers || Careers.CareerWork.PlaceIsOpen(world, careers, shop.LocationType.Id, ms) && (careers.PlaceOf(shop.LocationType.Id) is not { Staffed: true } || OnRota(world, shop, ms));

    /// <summary>Na escala do lugar há quem trabalhe nessa hora?</summary>
    private static bool OnRota(WorldState world, Workplace shop, long ms)
    {
        long day = Careers.CareerWork.DayOf(world, ms);
        bool hired = false;
        foreach (var job in world.Careers?.Jobs ?? [])
            if (job.Employer == shop.Id.Value)
            {
                hired = true;
                for (long d = day - 1; d <= day; d++)
                    if (Careers.CareerWork.ShiftOn(world, job, d) is var (start, end) && start <= ms && ms < end) return true;
            }

        return !hired && OwnerServes(world, shop);
    }

    /// <summary>Quem está na escala veio mesmo? Só se sabe chegando lá: quem faltou ou ainda não chegou deixa o balcão vazio. Sem empregado nenhum, o dono atende, se o dado diz (<c>ownerServes</c>).</summary>
    internal static bool Attended(WorldState world, Workplace shop)
    {
        if (Careers.CareerWork.CatalogOf(world)?.PlaceOf(shop.LocationType.Id) is not { Staffed: true }) return true;
        long now = world.CurrentDate.TotalMilliseconds;
        bool hired = false;
        foreach (var job in world.Careers?.Jobs ?? [])
            if (job.Employer == shop.Id.Value)
            {
                hired = true;
                if (job.ArriveMs > 0 && job.ArriveMs <= now && now < job.WorkEndMs) return true;
            }

        return !hired && OwnerServes(world, shop);
    }

    private static bool OwnerServes(WorldState world, Workplace shop) => Careers.CareerWork.CatalogOf(world)?.PlaceOf(shop.LocationType.Id) is { OwnerServes: true };

    /// <summary>Serve: o estoque baixa e quem usou paga.</summary>
    internal static void Serve(WorldState world, Npc npc, ObjectUseDef use, Workplace shop)
    {
        if (PriceIn(world, shop, use) is > 0 and var price && npc.TryDebitWallet(new Money(price)).IsSuccess) shop.CreditTreasury(new Money(price));
        foreach (var c in use.Consumes ?? [])
        {
            shop.Withdraw(new ResourceType(c.Resource), c.Quantity);
            world.RecordResourceConsumed(new ResourceType(c.Resource), c.Quantity);
        }
    }

    /// <summary>O morador chamado ao lugar (a aula) se serve do que ele tem, se a fome ou a sede já pedem. Quem um jogador conduz usa a peça ele mesmo.</summary>
    internal static void Help(WorldState world, Npc npc, Workplace shop)
    {
        if (npc.ControllerId is not null || npc.CurrentAction == ActionType.Sleep || world.ObjectCatalog is not { } catalog || Pieces(catalog, served: true) is not { Count: > 0 } serving
            || shop.Building is not { } id || world.FindBuilding(id) is not { } building) return;
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (string piece in HomeFurniture.Of(building, catalog).Where(p => p.Spot is not null && serving.Contains(p.Id)).Select(p => p.Id).Distinct())
            foreach (var use in catalog.Find(piece)!.Uses!)
            {
                if (Of(world, building, use) is not null && Lacks(world, npc, use, now) && Shortage(world, npc, use, shop) is null) Give(world, npc, use, shop, now);
            }
    }

    /// <summary>Quem está no lugar por gosto escolhe o que pedir: o uso que mais lhe faz falta agora, menos o que ele pesa no bolso dela. Nada, se não lhe cabe, não vale o preço ou não há peça livre.</summary>
    internal static bool Order(WorldState world, TickContext ctx, Npc npc, Workplace shop)
    {
        if (world.ObjectCatalog is not { } catalog || Pieces(catalog, served: true) is not { Count: > 0 } serving || shop.Building is not { } id || world.FindBuilding(id) is not { } building) return false;
        long now = world.CurrentDate.TotalMilliseconds, purse = Purse(world, npc, now);
        var choices = new List<(double Worth, int Piece, string Use)>();
        var furniture = HomeFurniture.Of(building, catalog);
        for (int i = 0; i < furniture.Count; i++)
        {
            if (furniture[i].Spot is null || !serving.Contains(furniture[i].Id)) continue;
            foreach (var use in catalog.Find(furniture[i].Id)!.Uses!)
                if (use.Place is not null && PriceIn(world, shop, use) is var price && price <= purse && Of(world, building, use) is not null && Shortage(world, npc, use, shop) is null
                    && Worth(world, npc, use, now) - (price > 0 ? 100.0 * price / purse : 0) is > 0 and var worth) choices.Add((worth, i, use.Id));
        }

        foreach (var (_, piece, use) in choices.OrderByDescending(c => c.Worth).ThenBy(c => c.Piece)) // a peça ocupada, quebrada ou que enjoa: a próxima
            if (ObjectUsage.Begin(world, ctx, npc, id.Value, piece, use).IsSuccess) return true;
        return false;
    }

    /// <summary>O bolso dela cobre alguma coisa do que o lugar serve (ou ele não cobra nada)?</summary>
    internal static bool Affords(WorldState world, Npc npc, Workplace shop, long now)
    {
        if (world.ObjectCatalog is not { } catalog || Pieces(catalog, served: true) is not { Count: > 0 } serving || shop.Building is not { } id || world.FindBuilding(id) is not { } building) return true;
        long? cheapest = null;
        foreach (var piece in HomeFurniture.Of(building, catalog))
            if (serving.Contains(piece.Id))
                foreach (var use in catalog.Find(piece.Id)!.Uses!)
                    if (use.Place is not null && PriceIn(world, shop, use) is var price && Of(world, building, use) is not null && !(price >= cheapest)) cheapest = price;
        return cheapest is not > 0 || cheapest <= Purse(world, npc, now);
    }

    /// <summary>O que ela pode gastar por gosto: o que passa das contas da casa e da comida que ainda falta na despensa.</summary>
    internal static long Purse(WorldState world, Npc npc, long now)
    {
        long kept = HomePlan.Of(world)?.Goals is { } goals ? HomePlan.ReserveOf(world, npc, goals, now) : 0;
        if (Groceries.RulesOf(world)?.Groceries is { } g && npc.Household is { } h && world.FindHousehold(h) is { } home)
            kept += (long)Math.Ceiling(Math.Max(0, g.Big.BelowDays - Groceries.DaysOf(world, g, home, now)) * Groceries.PerDay(g, home) * Groceries.FreshPrice(world, g));
        return HomePlan.AboveReserve(world, npc, kept);
    }

    /// <summary>Quantos pontos o uso daria a ela agora. Zero se o corpo não pede: de barriga cheia, ninguém come nem bebe só por comer.</summary>
    private static double Worth(WorldState world, Npc npc, ObjectUseDef use, long now)
    {
        double sum = 0;
        foreach (var effect in use.Effects)
        {
            double gives = effect.PerHour * use.DurationMin / 60.0, lacks = 100 - (HomeLife.Value(world, npc, effect.Need, now) ?? 100);
            if (gives <= 0) continue;
            if (effect.Need is "hunger" or "thirst" && lacks < gives / 2) return 0;
            sum += Math.Min(gives, lacks);
        }

        return sum;
    }

    private static bool Lacks(WorldState world, Npc npc, ObjectUseDef use, long now) =>
        use.Place is { Below: > 0 and var below } && use.Effects.Any(e => e.PerHour > 0 && e.Need is "hunger" or "thirst" && HomeLife.Value(world, npc, e.Need, now) < below);

    private static void Give(WorldState world, Npc npc, ObjectUseDef use, Workplace shop, long now)
    {
        Serve(world, npc, use, shop);
        foreach (var effect in use.Effects) HomeLife.Add(world, npc, effect.Need, effect.PerHour * use.DurationMin / 60.0, now);
    }

    // --- o lugar ---

    /// <summary>O que este lugar guarda disto é o da mesa dele: não está à venda nem conta como comida da cidade. Quem põe preço nele vende.</summary>
    internal static bool Keeps(WorldState world, Workplace place, ResourceType resource)
    {
        if (world.ObjectCatalog is not { } catalog || Pieces(catalog, served: true) is not { Count: > 0 } serving || place.Prices.GetValueOrDefault(resource) > 0 || place.Building is not { } id || world.FindBuilding(id) is not { } building) return false;
        foreach (var piece in HomeFurniture.Of(building, catalog))
        {
            if (piece.Spot is null || !serving.Contains(piece.Id)) continue;
            foreach (var use in catalog.Find(piece.Id)!.Uses!)
                if (use is { Place: not null, Consumes: { } consumes })
                    foreach (var c in consumes)
                        if (c.Resource == resource.Id) return true;
        }

        return false;
    }

    /// <summary>Quem vende isto: todos, menos quem o guarda para a própria mesa. Sem ninguém assim, a mesma lista.</summary>
    internal static List<Workplace> Sellers(WorldState world, List<Workplace> workplaces, ResourceType resource) =>
        workplaces.Exists(w => Keeps(world, w, resource)) ? workplaces.FindAll(w => !Keeps(world, w, resource)) : workplaces;

    /// <summary>Quanto de cada coisa o lugar quer ter guardado, e se alguma ele dá de graça.</summary>
    private static SortedDictionary<int, (long Units, bool Free)> Wants(WorldState world, Workplace place)
    {
        var wants = new SortedDictionary<int, (long Units, bool Free)>();
        if (world.ObjectCatalog is not { } catalog || Pieces(catalog, served: true) is not { Count: > 0 } serving || place.Building is not { } id || world.FindBuilding(id) is not { } building) return wants;
        foreach (var piece in HomeFurniture.Of(building, catalog))
            if (piece.Spot is not null && serving.Contains(piece.Id))
                foreach (var use in catalog.Find(piece.Id)!.Uses!)
                    if (use is { Place: { } at, Consumes: { } consumes })
                        foreach (var c in consumes)
                        {
                            var (units, free) = wants.GetValueOrDefault(c.Resource);
                            wants[c.Resource] = (units + at.Keep * c.Quantity, free || at.Price == 0);
                        }
        return wants;
    }

    /// <summary>Uma vez por dia o lugar repõe o que serviu: compra de quem vende na cidade com o próprio caixa; a mesa de graça (a da escola), quando o caixa acaba, a cidade paga. A água perto de um rio vem dele, menos o que a seca tirou.</summary>
    internal static void Daily(WorldState world, TickContext ctx)
    {
        if (world.ObjectCatalog is not { } catalog || Pieces(catalog, served: true).Count == 0) return;
        var left = new Dictionary<(CityId, int), long>(); // o que ainda se pode comprar hoje em cada cidade
        var rules = world.EconomyRules;
        foreach (var place in world.Workplaces.OrderBy(w => w.Id.Value))
        {
            if (place.Closed) continue;
            foreach (var (id, (units, free)) in Wants(world, place))
            {
                var resource = new ResourceType(id);
                long held = place.Stock.GetValueOrDefault(resource), missing = Math.Min(units, rules.CapacityOf(resource, place.LocationType)) - held;
                if (missing <= 0) continue;
                if (id == rules.WaterResourceId && world.NaturalWaterRules is { Enabled: true } water && NaturalWaterSystem.WalkToWater(world, place.Location, water.SearchRadiusCells) <= water.MaxWalkTicks)
                {
                    long drawn = (long)Math.Ceiling(missing * Math.Clamp(Climate.WeatherNow.SpringYield(world, place.Location), 0, 1)); // na seca vem menos, e o resto se compra
                    place.Deposit(resource, drawn, rules);
                    world.RecordResourceProduced(resource, drawn);
                    missing -= drawn;
                    if (missing <= 0) continue;
                }

                var near = Sellers(world, [.. world.Workplaces.Where(w => w.City == place.City && !w.Closed && !w.RationedSale).OrderBy(w => w.Id.Value)], resource);
                if (!left.TryGetValue((place.City, id), out long today)) today = near.Sum(w => w.Stock.GetValueOrDefault(resource)) / NeighbourShare;
                missing = Math.Min(missing, today);
                left[(place.City, id)] = today;
                if (missing <= 0) continue;
                if (free) Fund(world, ctx, place, near, resource, missing);
                if (Freight.On(world) && world.FindActiveCity(place.City) is { } city)
                {
                    long before = OnTheWay(world, place, id);
                    Freight.Request(world, city, place, resource, missing, near, place.Treasury);
                    left[(place.City, id)] = today - (OnTheWay(world, place, id) - before); // só o que se pediu hoje sai da conta do dia
                    continue;
                }


                long bought = InputSupplySystem.Buy(rules, near, place, resource, missing, place.Treasury, out var paid);
                if (bought <= 0) continue;
                left[(place.City, id)] = today - bought;
                place.TryDebitTreasury(paid);
                place.Deposit(resource, bought, rules);
            }
        }
    }

    private static long OnTheWay(WorldState world, Workplace place, int resource)
    {
        long units = 0;
        foreach (var order in world.Invention?.FreightOrders ?? [])
            if (order.To == place.Id.Value && order.City == place.City && order.ResourceId == resource) units += order.Units;
        return units;
    }

    /// <summary>A cidade cobre o que falta no caixa de quem serve de graça, até o preço da compra de hoje.</summary>
    private static void Fund(WorldState world, TickContext ctx, Workplace place, List<Workplace> near, ResourceType resource, long units)
    {
        long price = near.Where(w => w.Stock.GetValueOrDefault(resource) > 0).Select(w => InputSupplySystem.PriceOf(world.EconomyRules, w, resource)).DefaultIfEmpty(0).Max();
        long lacking = Math.Max(0, price * units - place.Treasury.Amount);
        if (lacking == 0 || world.FindActiveCity(place.City) is not { } city) return;
        var gift = new Money(Math.Min(lacking, city.Treasury.Amount));
        if (gift.Amount <= 0 || !city.TryDebitTreasury(gift).IsSuccess) return;
        place.CreditTreasury(gift);
        world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: 0, spending: gift.Amount);
    }
}
