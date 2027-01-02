using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>Por que alguém furta (AD-150).</summary>
public enum TheftMotive : byte
{
    Hunger = 1,
    Poverty = 2,
    Opportunity = 3,
}

internal enum TheftTargetKind : byte
{
    Person = 1,
    House = 2,
    Stall = 3,
    Till = 4,

    /// <summary>Espólio no chão de quem morreu longe de casa (AD-168).</summary>
    Ground = 5,

    /// <summary>Um objeto que dá poder, da casa de outra família (ADR-0073).</summary>
    Artifact = 6,

    /// <summary>A comida que a cozinha do celeiro pôs para fora hoje, com a banca vazia (#191).</summary>
    Barn = 7,

    /// <summary>Peça inventada de outra casa (#164).</summary>
    Item = 8,

    /// <summary>Animal do rebanho de outra casa (#164, #179).</summary>
    Animal = 9,
}

/// <summary>O que um furto pode levar: de quem (pessoa, casa, banca ou caixa de oficina, espólio no chão), o quê e quanto, e onde
/// acontece. <see cref="LeavingId"/>: o espólio (AD-168; 0 = outro alvo); <see cref="ItemId"/>: a peça ou o animal (#164).</summary>
internal readonly record struct TheftTarget(
    TheftTargetKind Kind, Npc? Person, Household? House, Workplace? Shop, int ResourceId, long Units, long Coin, long Value,
    CellCoord Where, long LeavingId = 0, long ItemId = 0)
{
    public long VictimId => Kind switch
    {
        TheftTargetKind.Person => Person!.Id.Value,
        TheftTargetKind.House or TheftTargetKind.Item or TheftTargetKind.Artifact or TheftTargetKind.Animal => Person?.Id.Value ?? House!.Head.Value,
        TheftTargetKind.Ground => Person?.Id.Value ?? House?.Head.Value ?? -1,
        _ => Shop!.Owner?.Value ?? -1,
    };
}

/// <summary>Furto realista (AD-150): escolhe o alvo pelo motivo entre todos os bens que existem (moeda de quem está ao lado ou
/// guardada em casa, comida da despensa, estoque e caixa de oficina e banca), executa (sucesso reduzido pela guarda), move o
/// que foi levado (a moeda e o recurso só mudam de dono: a vítima sente a falta, o ladrão come, usa ou vende a um receptador),
/// registra o furto e entrega o caso à justiça. Ordem de id em toda escolha; sorteio só do RNG semeado.</summary>
internal static class Theft
{
    public const string SourceName = "CrimeSystem";

    public static string MotiveName(TheftMotive motive) => motive switch
    {
        TheftMotive.Hunger => "fome",
        TheftMotive.Poverty => "miseria",
        _ => "oportunidade",
    };

    /// <summary>Quanto a necessidade aperta (0 no limite do desespero, 1 com a fome ou a sede em zero); negativo = não está
    /// desesperado.</summary>
    public static double NeedOf(TheftRules rules, Npc npc, long now)
    {
        int worst = Math.Min(npc.HungerAt(now), npc.ThirstAt(now));
        if (worst > rules.DesperateBelow) return -1;
        return rules.DesperateBelow <= 0 ? 1.0 : 1.0 - worst / (double)rules.DesperateBelow;
    }

    /// <summary>O que falta em casa para a necessidade desesperada (comida para a fome, água para a sede; a pior primeiro);
    /// -1 = nada falta (o que precisa está em casa: vai comer ou beber) ou não está desesperado.</summary>
    public static int MissingAtHome(WorldState world, Npc npc, long now)
    {
        var rules = world.TheftRules;
        var economy = world.EconomyRules;
        int hunger = npc.HungerAt(now), thirst = npc.ThirstAt(now);
        var home = npc.Household is { } id ? world.FindHousehold(id) : null;
        // AD-157b: com a carga pessoal, a comida e a água que a pessoa leva também são dela; com fome e pão na carga, come em vez
        // de furtar (antes olhava só a despensa, que fica vazia quando a casa leva a comida consigo)
        bool Lacks(int resource) => (home is null || (resource == economy.FoodResourceId ? economy.FoodIn(home.Stock) : home.Stock.GetValueOrDefault(new ResourceType(resource))) < 1)
            && (world.Invention is not { } carry || carry.CarriedQuantity(npc.Id.Value, resource) < 1);
        if (thirst <= rules.DesperateBelow && !Lacks(economy.WaterResourceId)) return -1; // com sede e água em casa, beber vem antes
        bool hungry = hunger <= rules.DesperateBelow && Lacks(economy.FoodResourceId);
        bool thirsty = thirst <= rules.DesperateBelow && Lacks(economy.WaterResourceId);
        if (hungry && (!thirsty || hunger <= thirst)) return economy.FoodResourceId;
        return thirsty ? economy.WaterResourceId : -1;
    }

    /// <summary>Pode comprar o recurso agora: tem moeda para o preço de uma banca da cidade que ainda o tem.</summary>
    public static bool CanBuy(WorldState world, Npc npc, int resourceId)
    {
        if (npc.Wallet.Amount < 1) return false;
        var resource = new ResourceType(resourceId);
        foreach (var shop in world.Workplaces)
        {
            if (shop.City != npc.City || shop.Stock.GetValueOrDefault(resource) < 1 || !Sells(world, shop)) continue;
            if (npc.Wallet.Amount >= Math.Max(1, shop.Prices.GetValueOrDefault(resource)) && !LivingWorld.Simulation.Objects.PlacePantry.Keeps(world, shop, resource)) return true; // #1371: a mesa da escola não é banca
        }
        return false;
    }

    /// <summary>Medo da punição (0..1) de quem pensa em furtar ou agredir: o exemplo recente na cidade, a própria punição
    /// lembrada e os guardas, o maior dos três, vezes o peso do cenário.</summary>
    public static double Deterrence(WorldState world, Npc npc, long now) => CrimeSystem.DeterrenceOf(world, npc, now);

    public static int GuardsIn(WorldState world, CityId city)
    {
        int guardId = world.TheftRules.GuardProfessionId;
        if (guardId < 0) return 0;
        int guards = 0;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.City == city && LivingWorld.Simulation.Population.Trades.TradeWork.Practises(world, npc, guardId)) guards++;
        return guards;
    }

    /// <summary>Alvo do furto conforme o motivo. Fome: comida da banca ou de outra casa (a mais perto), senão a moeda de quem
    /// está ao lado. Miséria: a moeda (de quem está ao lado ou guardada na casa mais rica e perto), senão comida. Oportunidade:
    /// o que valer mais, descontada a distância (casa, caixa de oficina, estoque de oficina).</summary>
    public static TheftTarget? FindTarget(WorldState world, Npc thief, TheftMotive motive, bool foodOnly = false, WorldRng? rng = null, int resourceId = -1)
    {
        var pocket = Pocket(world, thief);
        if (motive == TheftMotive.Hunger)
        {
            int needed = resourceId >= 0 ? resourceId : world.EconomyRules.FoodResourceId;
            if (KnownLeavings.Target(world, thief, needed) is { } known) return known; // #164: o que ficou no chão e ninguém guarda
            if (thief.Household is not null && (Food(world, thief, needed) is { } food)) return food;
            // a moeda de quem está ao lado só serve se há onde comprar o que falta (na fome sem nada à venda, não)
            return foodOnly || !OnSale(world, thief.City, needed) ? null : pocket;
        }

        if (motive == TheftMotive.Poverty)
            return pocket ?? KnownLeavings.Target(world, thief) ?? Purse(world, thief) ?? (thief.Household is not null ? Food(world, thief, world.EconomyRules.FoodResourceId) : null);

        // oportunidade: o que estiver à mão e valer a pena, na chance do valor descontada a distância (sem sorteio, o maior)
        Span<double> scores = stackalloc double[8];
        // o objeto que dá poder (ADR-0073) é nulo sem objetos no cenário; a peça, o animal e o espólio conhecido (#164), sem os blocos deles
        var candidates = new[]
        {
            pocket, Purse(world, thief), Till(world, thief), Goods(world, thief), KnownLeavings.Target(world, thief), Item(world, thief),
            LivingWorld.Simulation.Extraordinary.Realtime.PowerArtifacts.Loot(world, thief), Animal(world, thief),
        };
        double total = 0;
        for (int i = 0; i < candidates.Length; i++)
        {
            scores[i] = candidates[i] is { } c ? c.Value * (c.Kind == TheftTargetKind.Animal ? world.CrimeRules!.Journey!.LivestockLure : 1.0) / (1.0 + Distance(thief.CurrentLocation, c.Where) / 20.0) : 0;
            total += scores[i];
        }
        if (total <= 0) return null;
        if (rng is not null)
        {
            double pick = rng.NextDouble() * total;
            for (int i = 0; i < candidates.Length; i++)
                if ((pick -= scores[i]) < 0 && candidates[i] is not null) return candidates[i];
        }
        int best = 0;
        for (int i = 1; i < candidates.Length; i++) if (scores[i] > scores[best]) best = i;
        return candidates[best];
    }

    private static bool OnSale(WorldState world, CityId city, int resourceId)
    {
        var resource = new ResourceType(resourceId);
        foreach (var shop in world.Workplaces)
            if (shop.City == city && shop.Stock.GetValueOrDefault(resource) >= 1 && Sells(world, shop) && !LivingWorld.Simulation.Objects.PlacePantry.Keeps(world, shop, resource)) return true;
        return false;
    }

    /// <summary>#1122: há quem venda ali: a oficina fechada e a feira sem banca aberta não vendem nada.</summary>
    private static bool Sells(WorldState world, Workplace shop) => !shop.Closed
        && (LivingWorld.Simulation.Objects.FairGround.RuleOf(world, shop) is null || LivingWorld.Simulation.Objects.Groceries.HasStallNow(world, shop));

    private static int Distance(CellCoord a, CellCoord b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    private static bool SameHome(Npc thief, Npc other) => thief.Household is { } home && other.Household == home;

    internal static long PriceOf(WorldState world, CityId city, int resourceId)
    {
        var resource = new ResourceType(resourceId);
        long best = 0;
        foreach (var shop in world.Workplaces)
            if (shop.City == city && shop.Prices.TryGetValue(resource, out long price) && price > best) best = price;
        return Math.Max(1, best);
    }

    /// <summary>A parte da moeda que se leva (a fração do cenário), até o teto do que se acha e carrega num furto.</summary>
    private static long CoinTaken(TheftRules rules, long amount) =>
        Math.Min(rules.MaxCoinTaken, Math.Min(amount, Math.Max(1, (long)(amount * rules.MaxLootFraction))));

    /// <summary>Quem tem mais moeda na mesma célula, fora da própria casa (empate: menor id).</summary>
    private static TheftTarget? Pocket(WorldState world, Npc thief)
    {
        Npc? best = null;
        foreach (var other in world.AliveNpcIndex.At(thief.CurrentLocation))
        {
            if (other.Id == thief.Id || other.Wallet.Amount < 1 || SameHome(thief, other) || !Players.HandReach.Touches(world, thief, other)) continue;
            if (best is null || other.Wallet.Amount > best.Wallet.Amount
                || (other.Wallet.Amount == best.Wallet.Amount && other.Id.Value < best.Id.Value))
                best = other;
        }
        if (best is null) return null;
        long coin = CoinTaken(world.TheftRules, best.Wallet.Amount);
        return new TheftTarget(TheftTargetKind.Person, best, null, null, 0, 0, coin, coin, thief.CurrentLocation);
    }

    /// <summary>Comida: a banca da cidade com comida (menor id), senão a casa com comida mais perto da do ladrão.</summary>
    private static TheftTarget? Food(WorldState world, Npc thief, int foodId)
    {
        var rules = world.TheftRules;
        var food = new ResourceType(foodId);
        long want = rules.FoodDaysTaken * (long)Math.Max(1, HomeSize(world, thief));
        long price = PriceOf(world, thief.City, foodId);
        Workplace? stall = null;
        foreach (var shop in world.Workplaces)
            if (shop.City == thief.City && shop.Stock.GetValueOrDefault(food) >= 1 && (stall is null || shop.Id.Value < stall.Id.Value) && !LivingWorld.Simulation.Objects.PlacePantry.Keeps(world, shop, food))
                stall = shop;
        if (stall is not null)
        {
            long units = Math.Min(want, stall.Stock.GetValueOrDefault(food));
            return new TheftTarget(TheftTargetKind.Stall, null, null, stall, foodId, units, 0, units * price, stall.Location);
        }

        if (world.DearthRules?.Theft is { } worth && foodId == world.EconomyRules.FoodResourceId)
            return WorthyFood(world, thief, worth, food, want, price); // #191

        var origin = HomeCell(world, thief);
        Household? house = null;
        int bestDistance = int.MaxValue;
        foreach (var h in world.Households)
        {
            if (h.City != thief.City || h.Id == thief.Household || h.IsEmpty || h.Stock.GetValueOrDefault(food) < 1) continue;
            int d = Distance(origin, h.Location);
            if (d < bestDistance || (d == bestDistance && h.Id.Value < house!.Id.Value)) { house = h; bestDistance = d; }
        }
        if (house is null) return null;
        long taken = Math.Min(want, house.Stock.GetValueOrDefault(food));
        return new TheftTarget(TheftTargetKind.House, world.FindNpc(house.Head), house, null, foodId, taken, 0, taken * price, house.Location);
    }

    /// <summary>#191: com a banca vazia, o furto que compensa: a despensa com folga (mais dias por morador que o limite da regra) ou a cozinha do celeiro,
    /// pelo que se leva e pela distância. A casa tão pobre quanto a do ladrão não é alvo; sem nada que valha, não há furto.</summary>
    private static TheftTarget? WorthyFood(WorldState world, Npc thief, DearthTheftRules rules, ResourceType food, long want, long price)
    {
        var origin = HomeCell(world, thief);
        TheftTarget? best = null;
        double bestScore = 0;
        foreach (var h in world.Households)
        {
            if (h.City != thief.City || h.Id == thief.Household || h.IsEmpty) continue;
            long stock = h.Stock.GetValueOrDefault(food);
            if (stock < 1 || stock <= rules.WorthDays * h.Members.Count) continue;
            long units = Math.Min(want, stock);
            double score = units / (1.0 + Distance(origin, h.Location) / 20.0);
            if (score > bestScore)
                (best, bestScore) = (new TheftTarget(TheftTargetKind.House, world.FindNpc(h.Head), h, null, food.Id, units, 0, units * price, h.Location), score);
        }
        // o grão guardado fica trancado (quem o levasse comeria o que dura até a colheita); ao alcance está a comida que a cozinha põe para fora no dia
        foreach (var farm in LivingWorld.Simulation.Economy.Relief.DearthKitchen.WithFoodOut(world, thief.City))
        {
            long units = BarnUnits(world, farm, want, rules);
            double score = units * rules.GranaryAppeal / (1.0 + Distance(origin, farm.Location) / 20.0);
            if (score > bestScore)
                (best, bestScore) = (new TheftTarget(TheftTargetKind.Barn, null, null, farm, food.Id, units, 0, units * price, farm.Location), score);
        }
        return best;
    }

    /// <summary>O que quem passa leva da comida que a cozinha do celeiro pôs para fora (#191).</summary>
    private static long BarnUnits(WorldState world, Workplace farm, long want, DearthTheftRules rules) =>
        Math.Min(Math.Min(want, rules.GranaryReach), LivingWorld.Simulation.Economy.Relief.DearthKitchen.FoodOut(world, farm));

    /// <summary>A moeda guardada em casa: a casa (de outra família) cujo membro mais rico tem mais moeda, descontada a distância.</summary>
    private static TheftTarget? Purse(WorldState world, Npc thief)
    {
        var origin = HomeCell(world, thief);
        Household? house = null;
        Npc? keeper = null;
        double bestScore = 0;
        foreach (var h in world.Households)
        {
            if (h.City != thief.City || h.Id == thief.Household || h.IsEmpty) continue;
            Npc? richest = null;
            foreach (var memberId in h.Members)
                if (world.FindNpc(memberId) is { IsAlive: true } m && m.Wallet.Amount >= 1
                    && (richest is null || m.Wallet.Amount > richest.Wallet.Amount
                        || (m.Wallet.Amount == richest.Wallet.Amount && m.Id.Value < richest.Id.Value)))
                    richest = m;
            if (richest is null) continue;
            double score = richest.Wallet.Amount / (1.0 + Distance(origin, h.Location) / 20.0);
            if (score > bestScore || (score == bestScore && house is not null && h.Id.Value < house.Id.Value))
            {
                house = h; keeper = richest; bestScore = score;
            }
        }
        if (house is null || keeper is null) return null;
        long coin = CoinTaken(world.TheftRules, keeper.Wallet.Amount);
        return new TheftTarget(TheftTargetKind.House, keeper, house, null, 0, 0, coin, coin, house.Location);
    }

    /// <summary>A caixa de uma oficina da cidade (a mais cheia): leva-se o que está à mão, até o teto do cenário.</summary>
    private static TheftTarget? Till(WorldState world, Npc thief)
    {
        Workplace? best = null;
        foreach (var shop in world.Workplaces)
            if (shop.City == thief.City && shop.Treasury.Amount >= 1 && shop.Owner != thief.Id
                && !shop.Employees.Contains(thief.Id)
                && (best is null || shop.Treasury.Amount > best.Treasury.Amount))
                best = shop;
        if (best is null) return null;
        long coin = CoinTaken(world.TheftRules, best.Treasury.Amount);
        return new TheftTarget(TheftTargetKind.Till, null, null, best, 0, 0, coin, coin, best.Location);
    }

    /// <summary>Estoque de oficina que não é comida nem água (ferramenta, ferro): o de maior valor à mão.</summary>
    private static TheftTarget? Goods(WorldState world, Npc thief)
    {
        var economy = world.EconomyRules;
        TheftTarget? best = null;
        foreach (var shop in world.Workplaces)
        {
            if (shop.City != thief.City || shop.Owner == thief.Id || shop.Employees.Contains(thief.Id)) continue;
            foreach (var (resource, stock) in shop.Stock.OrderBy(p => p.Key.Id))
            {
                if (stock < 1 || resource.Id == economy.FoodResourceId || resource.Id == economy.WaterResourceId) continue;
                long units = Math.Min(stock, world.TheftRules.GoodsUnitsTaken);
                long value = units * PriceOf(world, thief.City, resource.Id);
                if (best is null || value > best.Value.Value)
                    best = new TheftTarget(TheftTargetKind.Stall, null, null, shop, resource.Id, units, 0, value, shop.Location);
            }
        }
        return best;
    }

    /// <summary>#164: a peça inventada de maior valor numa casa da cidade (fora a que está à venda, a que alguém leva consigo e a do espólio).</summary>
    private static TheftTarget? Item(WorldState world, Npc thief)
    {
        if (world.CrimeRules?.JourneyOn is not { CraftedItems: true } rules || world.Invention is not { Items.Count: > 0 } ledger || thief.Household is not { } own) return null;
        TheftTarget? best = null;
        foreach (var item in ledger.Items)
        {
            if (item.ForSale || item.HouseholdId == own.Value || item.City != thief.City || ledger.IsOut(item.Id)
                || LivingWorld.Simulation.Extraordinary.Realtime.PowerArtifacts.IsArtifact(world, item.Id)) continue;
            long value = item.Price > 0 ? item.Price : Math.Max(1, rules.CraftedItemValue * item.QualityPm / 1000);
            if (best is { } b && (value < b.Value || (value == b.Value && item.Id > b.ItemId))) continue;
            if (world.FindHousehold(new HouseholdId(item.HouseholdId)) is not { IsEmpty: false } house) continue;
            best = new TheftTarget(TheftTargetKind.Item, world.FindNpc(house.Head), house, null, 0, 1, 0, value, house.Location, ItemId: item.Id);
        }
        return best;
    }

    /// <summary>#164: o animal de maior preço no curral de outra casa da cidade (empate: o menor id).</summary>
    private static TheftTarget? Animal(WorldState world, Npc thief)
    {
        if (world.CrimeRules?.JourneyOn is not { Livestock: true } || world.InventionRules?.Haul is not { } haul || world.Invention?.Herd is not { Count: > 0 } herd
            || thief.Household is not { } own || world.FindHousehold(own) is not { IsHomeless: false }) return null;
        TheftTarget? best = null;
        foreach (var animal in herd)
        {
            if (!LivingWorld.Simulation.Invention.DraftHerd.CanBeStolen(world, animal, thief)) continue;
            long value = LivingWorld.Simulation.Invention.DraftHerd.PriceOf(world, animal, haul.SpeciesOf(animal.Species)!);
            if (best is { } b && (value < b.Value || (value == b.Value && animal.Id > b.ItemId))) continue;
            if (world.FindHousehold(new HouseholdId(animal.HouseholdId)) is not { IsEmpty: false } house) continue;
            best = new TheftTarget(TheftTargetKind.Animal, world.FindNpc(house.Head), house, null, 0, 1, 0, value, house.Location, ItemId: animal.Id);
        }
        return best;
    }

    /// <summary>#164: o que há agora do alvo que o ladrão saiu para buscar; nulo = não há mais nada ali.</summary>
    internal static TheftTarget? Planned(WorldState world, Npc thief, Errand errand)
    {
        var where = new CellCoord(errand.ToX, errand.ToY);
        bool byNeed = (TheftMotive)errand.Motive == TheftMotive.Hunger; // a sede leva os mesmos dias que a fome, como quando saiu
        switch ((TheftTargetKind)errand.TargetKind)
        {
            case TheftTargetKind.House when world.FindHousehold(new HouseholdId(errand.TargetId)) is { IsEmpty: false } house && house.Location == where:
                if (errand.ResourceId != 0) return Goods(world, thief, house, null, errand.ResourceId, where, byNeed);
                Npc? keeper = null;
                foreach (var id in house.Members)
                    if (world.FindNpc(id) is { IsAlive: true } m && m.Wallet.Amount >= 1
                        && (keeper is null || m.Wallet.Amount > keeper.Wallet.Amount || (m.Wallet.Amount == keeper.Wallet.Amount && m.Id.Value < keeper.Id.Value)))
                        keeper = m;
                if (keeper is null) return null;
                long purse = CoinTaken(world.TheftRules, keeper.Wallet.Amount);
                return new TheftTarget(TheftTargetKind.House, keeper, house, null, 0, 0, purse, purse, where);
            case TheftTargetKind.Artifact:
                return LivingWorld.Simulation.Extraordinary.Realtime.PowerArtifacts.Loot(world, thief, errand.TargetId) is { } power && power.Where == where ? power : null;
            case TheftTargetKind.Till when world.FindWorkplace(new WorkplaceId(errand.TargetId)) is { Treasury.Amount: >= 1 } shop:
                long coin = CoinTaken(world.TheftRules, shop.Treasury.Amount);
                return new TheftTarget(TheftTargetKind.Till, null, null, shop, 0, 0, coin, coin, where);
            case TheftTargetKind.Stall when world.FindWorkplace(new WorkplaceId(errand.TargetId)) is { } stall:
                return Goods(world, thief, null, stall, errand.ResourceId, where, byNeed);
            case TheftTargetKind.Barn when world.DearthRules?.Theft is { } dearth && world.FindWorkplace(new WorkplaceId(errand.TargetId)) is { } farm && farm.Location == where:
                long units = BarnUnits(world, farm, world.TheftRules.FoodDaysTaken * (long)Math.Max(1, HomeSize(world, thief)), dearth); // quem chega depois da cozinha vazia não leva nada
                return units < 1 ? null : new TheftTarget(TheftTargetKind.Barn, null, null, farm, errand.ResourceId, units, 0, units * PriceOf(world, thief.City, errand.ResourceId), where);
            case TheftTargetKind.Ground:
                return KnownLeavings.At(world, thief, errand.TargetId, errand.ResourceId);
            case TheftTargetKind.Item when world.Invention is { } ledger && !ledger.IsOut(errand.TargetId):
                foreach (var item in ledger.Items)
                    if (item.Id == errand.TargetId && !item.ForSale && world.FindHousehold(new HouseholdId(item.HouseholdId)) is { IsEmpty: false } owner
                        && owner.Location == where && owner.Id != thief.Household)
                        return new TheftTarget(TheftTargetKind.Item, world.FindNpc(owner.Head), owner, null, 0, 1, 0,
                            item.Price > 0 ? item.Price : Math.Max(1, world.CrimeRules!.Journey!.CraftedItemValue * item.QualityPm / 1000), where, ItemId: item.Id);
                return null;
            case TheftTargetKind.Animal when world.InventionRules?.Haul is { } haul && world.Invention?.Herd is { } herd:
                foreach (var animal in herd)
                    if (animal.Id == errand.TargetId && LivingWorld.Simulation.Invention.DraftHerd.CanBeStolen(world, animal, thief)
                        && world.FindHousehold(new HouseholdId(animal.HouseholdId)) is { IsEmpty: false } keeps && keeps.Location == where)
                        return new TheftTarget(TheftTargetKind.Animal, world.FindNpc(keeps.Head), keeps, null, 0, 1, 0,
                            LivingWorld.Simulation.Invention.DraftHerd.PriceOf(world, animal, haul.SpeciesOf(animal.Species)!), where, ItemId: animal.Id);
                return null;
            default:
                return null;
        }
    }

    private static TheftTarget? Goods(WorldState world, Npc thief, Household? house, Workplace? shop, int resourceId, CellCoord where, bool byNeed) =>
        Chosen(world, thief, house, shop, resourceId, where, byNeed) is { Units: > 0 } target ? target : null;

    /// <summary>AD-197j: o alvo que quem furta escolheu (o jogador, ao lado dele): a despensa de uma casa, o estoque de uma oficina ou um
    /// espólio no chão, levando o que um furto leva (a comida de alguns dias da casa de quem furta, ou poucas unidades do resto).</summary>
    internal static TheftTarget Chosen(WorldState world, Npc thief, Household? house, Workplace? shop, int resourceId, CellCoord where, bool byNeed = false)
    {
        var resource = new ResourceType(resourceId);
        long stock = house?.Stock.GetValueOrDefault(resource) ?? shop!.Stock.GetValueOrDefault(resource);
        long want = byNeed || resourceId == world.EconomyRules.FoodResourceId
            ? world.TheftRules.FoodDaysTaken * (long)Math.Max(1, HomeSize(world, thief)) : world.TheftRules.GoodsUnitsTaken;
        long units = Math.Min(stock, want);
        long value = units * PriceOf(world, thief.City, resourceId);
        return house is not null
            ? new TheftTarget(TheftTargetKind.House, world.FindNpc(house.Head), house, null, resourceId, units, 0, value, where)
            : new TheftTarget(TheftTargetKind.Stall, null, null, shop, resourceId, units, 0, value, where);
    }

    private static int HomeSize(WorldState world, Npc npc) =>
        npc.Household is { } id && world.FindHousehold(id) is { } h ? h.Members.Count : 1;

    private static CellCoord HomeCell(WorldState world, Npc npc) =>
        npc.Household is { } id && world.FindHousehold(id) is { } h ? h.Location : npc.CurrentLocation;

    /// <summary>Executa o furto: sucesso (reduzido pela guarda), testemunhas, o que muda de mão, o evento e o caso.</summary>
    public static void Commit(WorldState world, TickContext ctx, Npc thief, TheftMotive motive, TheftTarget target, WorldRng rng,
        IReadOnlyList<long>? seenOnTheWay = null, long walkedMs = 0)
    {
        var rules = world.TheftRules;
        long tick = ctx.CurrentTick;
        double success = rules.BaseSuccess * Math.Max(0.0, 1.0 - GuardsIn(world, thief.City) * rules.GuardEffect)
            * (1.0 - CityWatch.TheftEffect(world, thief, target.Where)); // #165 e #1020: a guarda da cidade
        bool took = rng.NextDouble() < success;
        long qty = 0, value = 0;
        if (took) (qty, value) = Move(world, ctx, thief, target);
        if (qty <= 0) took = false;
        if (!took) value = target.Value;

        var victim = target.Kind is TheftTargetKind.Person or TheftTargetKind.House or TheftTargetKind.Ground or TheftTargetKind.Item or TheftTargetKind.Artifact or TheftTargetKind.Animal ? target.Person : null;
        string good = GoodName(world, target);
        long caseId = -1;
        int seers = 0;
        long accused = -1;
        if (world.CrimeOn && world.CrimeRules!.Justice.Enabled)
        {
            // AD-191: comida e água vão à justiça pelo preço de costume (o piso), não pelo da carestia
            long judged = value;
            var economy = world.EconomyRules;
            // 2ª rodada: a clemência acaba no reincidente — a partir de CustomaryMercyConvictions condenações, o valor do dia
            int convictions = world.Crime?.RecordOf(thief.Id.Value)?.Convictions ?? 0;
            if (world.CrimeRules.Justice.CustomaryValue && convictions < world.CrimeRules.Justice.CustomaryMercyConvictions
                && (target.ResourceId == economy.FoodResourceId || target.ResourceId == economy.WaterResourceId)
                && target.Kind is not (TheftTargetKind.Person or TheftTargetKind.Item or TheftTargetKind.Animal) && target.Coin == 0)
                judged = Math.Min(value, (took ? qty : target.Units) * Math.Max(1, economy.PriceFloor.GetValueOrDefault(target.ResourceId, 1)));
            bool fromRelieved = target.Kind == TheftTargetKind.House && LivingWorld.Simulation.Economy.Relief.DearthKitchen.RelievedLately(world, target.House, tick);
            if (fromRelieved) judged = (long)Math.Ceiling(judged * world.DearthRules!.Theft!.ReliefTheftGravity); // #191: furtar de quem acabou de ser socorrido
            var outcome = Justice.OnCrime(world, ctx, CrimeKind.Theft, thief, victim, target.VictimId, target.Where, judged, good,
                MotiveName(motive), caught: !took, rng, sightings: seenOnTheWay);
            caseId = outcome.CaseId; seers = outcome.Seers; accused = outcome.Accused;
            if (fromRelieved && victim is { IsAlive: true } && accused >= 0 && accused != victim.Id.Value && world.CrimeRules.Violence.Enabled)
                Violence.AddGrudge(world, victim.Id.Value, accused, "traicao", world.CrimeRules.Violence.BetrayalTheftGrudge, tick);
        }
        else if (!took || rng.NextDouble() < rules.DiscoveryChance)
        {
            accused = thief.Id.Value; seers = 1;
        }

        ctx.LogEvent(WorldEventKind.TheftCommitted,
            $"{thief.Id.Value}|{target.VictimId}|{KindName(target.Kind)}|{MotiveName(motive)}|{good}|{(took ? qty : 0)}|{value}|{(took ? "levou" : "falhou")}|{seers}|{caseId}"
            + (world.CrimeRules?.JourneyOn is null ? "" : $"|{walkedMs}|{seenOnTheWay?.Count ?? 0}"), SourceName); // #164: o caminho e quem o viu nele
        if (victim is not null && accused >= 0)
            Discovered(world, ctx, world.FindNpc(new NpcId(accused)), victim, took ? target.Coin : 0, took);

        if (!took && victim is { IsAlive: true } && world.CrimeOn && world.CrimeRules!.Violence.Enabled
            && victim.CurrentLocation == target.Where && rng.NextDouble() < rules.CaughtFightChance)
        {
            LivingWorld.Simulation.Extraordinary.Realtime.PowerCombat.NoteAttack(world, thief, victim, world.CurrentDate.TotalMilliseconds); // ADR-0073: quem começou foi o ladrão
            Violence.Fight(world, ctx, victim, thief, "flagrante", rng); // pego no ato: a vítima reage
        }
    }

    /// <summary>A vítima soube (ou acredita saber) quem foi: perde confiança nele; quem confiava sente a traição (mágoa).</summary>
    public static void Discovered(WorldState world, TickContext ctx, Npc? accused, Npc victim, long coin, bool took)
    {
        if (accused is null || accused.Id == victim.Id) return;
        long tick = ctx.CurrentTick;
        bool known = world.Relationships.TryGetValue(new RelationshipKey(victim.Id, accused.Id), out var before);
        double trustBefore = known ? before!.Trust : 0;
        var relationship = world.GetOrCreateRelationship(new RelationshipKey(victim.Id, accused.Id), tick);
        relationship.ApplyEvent(RelationshipEventType.Betrayal, world.FamilyRules);
        relationship.MarkContact(tick);
        if (world.CrimeOn && world.CrimeRules!.Violence.Enabled && trustBefore >= world.CrimeRules.Violence.BetrayalTrust)
            Violence.AddGrudge(world, victim.Id.Value, accused.Id.Value, "traicao", world.CrimeRules.Violence.BetrayalTheftGrudge, tick);
        ctx.LogEvent(WorldEventKind.TheftDiscovered,
            $"{accused.Id.Value}|{victim.Id.Value}|{coin}|{(took ? 1 : 0)}", SourceName);
    }

    private static string KindName(TheftTargetKind kind) => kind switch
    {
        TheftTargetKind.Person => "pessoa",
        TheftTargetKind.House => "casa",
        TheftTargetKind.Stall => "banca",
        TheftTargetKind.Ground => "espolio",
        TheftTargetKind.Item => "peca",
        TheftTargetKind.Animal => "animal",
        TheftTargetKind.Artifact => "artefato",
        TheftTargetKind.Barn => "celeiro",
        _ => "caixa",
    };

    private static string GoodName(WorldState world, in TheftTarget target)
    {
        if (target.Kind == TheftTargetKind.Ground && target.ResourceId == 0) return "recipiente"; // AD-168: só a peça no chão
        if (target.Kind == TheftTargetKind.Item) return "peca"; // #164
        if (target.Kind == TheftTargetKind.Animal) return "animal";
        if (target.Kind == TheftTargetKind.Artifact) return "artefato";
        if (target.ResourceId == 0) return "moeda";
        var economy = world.EconomyRules;
        if (target.ResourceId == economy.FoodResourceId) return "comida";
        if (target.ResourceId == economy.WaterResourceId) return "agua";
        foreach (var recipe in world.EconomyCatalog.Recipes.Values)
            if (recipe.Tool?.ResourceId == target.ResourceId) return "ferramenta";
        return $"recurso-{target.ResourceId}";
    }

    /// <summary>Move o que foi levado; devolve (quantidade, valor). Moeda vai à carteira; comida, à despensa do ladrão; outro
    /// bem é vendido a um receptador (oficina da cidade que o usa) por uma fração do preço, ou guardado em casa.</summary>
    private static (long Qty, long Value) Move(WorldState world, TickContext ctx, Npc thief, in TheftTarget target)
    {
        // AD-168: do espólio no chão leva o que couber na carga (vai para casa com ele), não direto para a despensa
        if (target.Kind == TheftTargetKind.Ground) return LivingWorld.Simulation.Invention.Leavings.Loot(world, thief, target.LeavingId);
        if (target.Kind == TheftTargetKind.Item) // #164: a peça muda de dono (o uso e o desgaste seguem com a casa do ladrão)
        {
            if (thief.Household is not { } owner) return (0, 0);
            world.Invention!.GiveItem(target.ItemId, owner.Value, thief.City);
            return (1, target.Value);
        }
        if (target.Kind == TheftTargetKind.Animal) // #164: o animal passa ao curral do ladrão
            return thief.Household is { } pen && LivingWorld.Simulation.Invention.DraftHerd.Take(world, target.ItemId, pen.Value) ? (1, target.Value) : (0, 0);
        if (target.Kind == TheftTargetKind.Artifact) return LivingWorld.Simulation.Extraordinary.Realtime.PowerArtifacts.Steal(world, ctx, thief, target);
        if (target.ResourceId == 0)
        {
            long coin = target.Coin;
            if (target.Kind == TheftTargetKind.Till)
            {
                if (!target.Shop!.TryDebitTreasury(new Money(coin)).IsSuccess) return (0, 0);
            }
            else if (!target.Person!.TryDebitWallet(new Money(coin)).IsSuccess) return (0, 0);
            thief.CreditWallet(new Money(coin));
            return (coin, coin);
        }

        var resource = new ResourceType(target.ResourceId);
        var withdrawn = target.Kind == TheftTargetKind.House
            ? target.House!.Withdraw(resource, target.Units)
            : target.Kind == TheftTargetKind.Barn ? Result<long>.Ok(LivingWorld.Simulation.Economy.Relief.DearthKitchen.Rob(world, target.Shop!, target.Units))
            : target.Shop!.Withdraw(resource, target.Units);
        long units = withdrawn.IsSuccess ? withdrawn.Value : 0;
        if (units <= 0) return (0, 0);
        long value = units * PriceOf(world, thief.City, target.ResourceId);
        if (target.ResourceId != world.EconomyRules.FoodResourceId && target.ResourceId != world.EconomyRules.WaterResourceId
            && Fence(world, thief, target.Shop, resource, units, value))
            return (units, value);
        if (thief.Household is { } home && world.FindHousehold(home) is { } household) household.Deposit(resource, units);
        return (units, value);
    }

    /// <summary>Receptação: uma oficina da cidade (que não a roubada) que usa o bem como ferramenta ou insumo compra o furto
    /// por <see cref="TheftRules.FenceShare"/> do valor, se tem caixa e espaço. A moeda só muda de mão.</summary>
    private static bool Fence(WorldState world, Npc thief, Workplace? source, ResourceType resource, long units, long value)
    {
        long pay = Math.Max(1, (long)(value * world.TheftRules.FenceShare));
        foreach (var buyer in world.Workplaces.OrderBy(w => w.Id.Value))
        {
            if (buyer.City != thief.City || buyer == source || buyer.Treasury.Amount < pay) continue;
            if (!world.EconomyCatalog.Recipes.TryGetValue(buyer.LocationType.Id, out var recipe)) continue;
            if (recipe.Tool?.ResourceId != resource.Id && !recipe.Inputs.ContainsKey(resource.Id)) continue;
            if (world.EconomyRules.CapacityOf(resource, buyer.LocationType) - buyer.Stock.GetValueOrDefault(resource) < units) continue;
            if (!buyer.TryDebitTreasury(new Money(pay)).IsSuccess) continue;
            buyer.Deposit(resource, units, world.EconomyRules);
            thief.CreditWallet(new Money(pay));
            return true;
        }
        return false;
    }
}
