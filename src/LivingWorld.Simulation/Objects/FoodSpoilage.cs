using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#322: um alimento da despensa como a casa o vê: unidades frescas, passando e estragadas (dos lotes frescos; o resto do estoque são mantimentos secos) e quando o próximo lote estraga.</summary>
public sealed record FoodItemView(int Resource, string Name, long Units, long Fresh, long Passing, long Spoiled, long? NextSpoilMs, long Frozen = 0);

/// <summary>#322: a conta da comida da casa desde <c>SinceMs</c>: comprado (unidades e moeda), comido, jogado fora (unidades e valor), vezes que alguém passou mal, e onde a comida está guardada.</summary>
public sealed record FoodAccountView(long SinceMs, long Bought, long BoughtCoins, long Eaten, long EatenCoins, long Wasted, long WastedCoins, long Sick, string Storage,
    long BigRuns = 0, long TopUps = 0, bool Freezer = false, IReadOnlyList<string>? Broken = null, long? ShopperOut = null, IReadOnlyList<PieceWearView>? Wear = null,
    long FairRuns = 0, long MealsOut = 0, long MealsOutCoins = 0, long Lunchboxes = 0, long LunchesBought = 0);

/// <summary>#322: a despensa e a conta da comida, para o painel das contas e para desenhar a comida estragada.</summary>
/// <param name="Diet">#505: a dieta de quem olha (nula sem o dado da dieta ou antes de comer).</param>
public sealed record FoodView(IReadOnlyList<FoodItemView> Items, FoodAccountView Account, DietView? Diet = null);

/// <summary>#322 (AD-270): a comida que estraga, tudo em dado (<c>Spoilage</c> do catálogo). Cada compra traz uma parte fresca (um lote com validade) e a refeição pronta é toda fresca; o
/// desgaste do lote (fração da validade vivida) corre pelo lugar de guarda da casa — a geladeira com luz alonga, sem luz a comida fica no ambiente — e é calculado na leitura (preguiçoso):
/// só muda de taxa quando o lugar muda (corte e religação da luz, a passada de hora). A pessoa olha e cheira antes de comer: o claramente estragado todo mundo percebe, o estragado só às
/// vezes (o cuidadoso mais); o que percebe ela joga fora, a não ser que não haja outra comida e a fome (ou a falta de dinheiro) aperte. Comer o passando ou o estragado sem perceber pode
/// adoecer: o episódio do bloco <c>Symptoms</c> (<see cref="BodySymptoms.Start(WorldState, Npc, string, long)"/>), pelo RNG semeado. A mesma regra para o jogador e para o NPC.</summary>
public static class FoodSpoilage
{
    private const double HourMs = WorldMillis.PerHour;

    private enum Look { Fresh, Passing, Spoiled, Refused }

    public static SpoilageRules? RulesOf(WorldState world) => HomeLife.Catalog(world)?.Spoilage;

    /// <summary>O desgaste do lote em <paramref name="ms"/>: o assentado mais o vivido desde então no lugar de guarda da casa.</summary>
    internal static double WearAt(SpoilageRules rules, HouseFood house, FoodLot lot, long ms) =>
        rules.Item(lot.Resource) is { } item ? WearAt(item, house, lot, ms) : lot.Wear;

    private static double WearAt(SpoilItem item, HouseFood house, FoodLot lot, long ms) =>
        lot.Wear + Math.Max(0, ms - lot.AtMs) / HourMs / item.LifeIn(PlaceOf(house, lot), lot.Kind); // #505: o tipo tem a validade dele

    /// <summary>#298: o lugar de guarda de fato do lote: o congelado só dura no freezer que gela (sem ele, vai para a geladeira, ou fica no ambiente); o que não coube fica fora; o resto, o lugar da casa.</summary>
    internal static string PlaceOf(HouseFood house, FoodLot lot) => lot.Place switch
    {
        SpoilStorage.Freezer => house.Freezer ? SpoilStorage.Freezer : house.Storage,
        SpoilageRules.Room => SpoilageRules.Room,
        _ => house.Storage,
    };

    /// <summary>A peça de guarda <paramref name="s"/> está no lugar, inteira (#298) e com o serviço (a luz)?</summary>
    private static bool Works(WorldState world, SpoilStorage s, Household household, HouseFood? house, IReadOnlyList<HomePiece> pieces)
    {
        if (s.Power is { } power && CareerWork.ServiceCut(world, household.Id.Value, power)) return false;
        if (house?.Broken is { } broken)
            foreach (var b in broken) if (b.Object == s.Object) return false;
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Spot is not null && pieces[i].Id == s.Object) return true;
        return false;
    }

    /// <summary>#428: a peça de guarda <paramref name="obj"/> da casa está gelando agora (no lugar, inteira e com a luz): as horas dela contam no desgaste (<c>Wear</c>, <c>run: on</c>).</summary>
    internal static bool Running(WorldState world, Household household, HouseFood? house, string obj)
    {
        if (RulesOf(world) is not { } rules || PiecesOf(world, household) is not { } pieces) return false;
        foreach (var s in rules.Storage)
            if (s.Object == obj && Works(world, s, household, house, pieces)) return true;
        return false;
    }

    private static IReadOnlyList<HomePiece>? PiecesOf(WorldState world, Household household) =>
        world.ObjectCatalog is { } catalog && household.Dwelling is { } dwelling && world.FindBuilding(dwelling) is { } home ? HomeFurniture.Of(home, catalog) : null;

    /// <summary>Onde a comida da casa está guardada agora: a primeira peça de guarda do dado (fora o freezer, #298) que está no lugar, inteira e com o serviço (a luz); senão, o ambiente.</summary>
    internal static string StorageOf(WorldState world, SpoilageRules rules, Household household, HouseFood? house = null)
    {
        if (rules.Storage.Count == 0 || PiecesOf(world, household) is not { } pieces) return SpoilageRules.Room;
        foreach (var s in rules.Storage)
            if (s.Kind != SpoilStorage.Freezer && Works(world, s, household, house, pieces)) return s.Kind;
        return SpoilageRules.Room;
    }

    /// <summary>#298: a casa tem freezer gelando (a peça, ou o congelador da geladeira, inteira e com luz)?</summary>
    internal static bool FreezerOf(WorldState world, SpoilageRules rules, Household household, HouseFood? house)
    {
        if (rules.Storage.Count == 0 || PiecesOf(world, household) is not { } pieces) return false;
        foreach (var s in rules.Storage)
            if (s.Kind == SpoilStorage.Freezer && Works(world, s, household, house, pieces)) return true;
        return false;
    }

    /// <summary>#298: quantas unidades frescas cabem no tipo de guarda <paramref name="kind"/> da casa (a soma das peças que funcionam; uma peça sem limite no dado: sem limite).</summary>
    internal static long CapacityOf(WorldState world, SpoilageRules rules, Household household, HouseFood? house, string kind)
    {
        if (PiecesOf(world, household) is not { } pieces) return 0;
        long sum = 0;
        foreach (var s in rules.Storage)
        {
            if (s.Kind != kind || !Works(world, s, household, house, pieces)) continue;
            foreach (var p in pieces)
            {
                if (p.Spot is null || p.Id != s.Object) continue;
                if (s.Capacity <= 0) return long.MaxValue;
                sum += s.Capacity;
            }
        }

        return sum;
    }

    /// <summary>O lugar de guarda mudou (a luz cortou ou voltou, #298: a peça quebrou ou foi consertada, o freezer chegou)? Assenta o desgaste até agora no lugar antigo e passa ao novo. Só dentro do tick.</summary>
    public static void Restorage(WorldState world, long household, long nowMs)
    {
        if (RulesOf(world) is not { } rules || world.Food?.Of(household) is not { } house || world.FindHousehold(new HouseholdId(household)) is not { } home) return;
        string kind = StorageOf(world, rules, home, house);
        bool freezer = FreezerOf(world, rules, home, house);
        if (kind == house.Storage && freezer == house.Freezer) return;
        foreach (var lot in house.Lots)
        {
            lot.Wear = WearAt(rules, house, lot, nowMs);
            lot.AtMs = nowMs;
        }

        house.Storage = kind;
        house.Freezer = freezer;
        world.FoodChanged();
    }

    /// <summary>A conta da comida da casa (criada na primeira vez, com a parte fresca da despensa de partida). Só dentro do tick.</summary>
    private static HouseFood Ensure(WorldState world, SpoilageRules rules, Household household, long nowMs)
    {
        var ledger = world.FoodLedger();
        if (ledger.Of(household.Id.Value) is { } house) return house;
        house = ledger.Add(household.Id.Value, nowMs, StorageOf(world, rules, household));
        house.Freezer = FreezerOf(world, rules, household, house);
        foreach (var item in rules.Items)
        {
            long stock = household.Stock.GetValueOrDefault(new ResourceType(item.Resource));
            long units = item.Share >= 1 ? stock : Math.Min(stock, (long)household.Members.Count * item.SeedPerMember);
            if (units > 0) AddSplit(ledger, house, item, units, nowMs, PriceMilli(world, item.Resource), null, FoodBasket.Weights(world, household, item, 0)); // #505: a despensa de partida pelo gosto da casa
        }

        world.FoodChanged();
        return house;
    }

    /// <summary>#298: a conta da comida da casa (aberta agora, se ainda não estava). Nula sem o bloco. Só dentro do tick.</summary>
    internal static HouseFood? Open(WorldState world, Household household, long nowMs) => RulesOf(world) is { } rules ? Ensure(world, rules, household, nowMs) : null;

    private static void AddLot(FoodLedger ledger, HouseFood house, int resource, long units, double wear, long nowMs, long unitCostMilli, string? place = null, string? kind = null) =>
        house.Lots.Add(new FoodLot { Seq = ledger.NextSeq++, Resource = resource, Units = units, Wear = wear, AtMs = nowMs, UnitCostMilli = unitCostMilli, Place = place, Kind = kind });

    /// <summary>#420: a parte fresca que entra (a compra, a despensa de partida) dividida pelos tipos de comida do dado na proporção da compra comum (<c>share</c>; a maior sobra leva a unidade, o
    /// empate roda pelo número do lote: a compra pequena não é sempre carne), um lote por tipo, com o custo pelo fator do tipo (a média da compra comum é o custo da compra). Sem tipos, um lote só.
    /// #505: <paramref name="weights"/> é a cesta da casa (<see cref="FoodBasket.Weights"/>: o gosto de quem mora e o preço no aperto), no lugar da <c>share</c> do dado; nula: a do dado.</summary>
    private static void AddSplit(FoodLedger ledger, HouseFood house, SpoilItem item, long units, long nowMs, long unitCostMilli, string? place, double[]? weights = null, double wear = 0)
    {
        if (Split(ledger, item, units, weights) is not { } got)
        {
            AddLot(ledger, house, item.Resource, units, wear, nowMs, unitCostMilli, place);
            return;
        }

        double mix = item.MixPrice();
        for (int i = 0; i < got.Length; i++)
            if (got[i] > 0) AddLot(ledger, house, item.Resource, got[i], wear, nowMs, (long)Math.Round(unitCostMilli * item.Kinds![i].Price / mix), place, item.Kinds[i].Id);
    }

    /// <summary>As <paramref name="units"/> divididas pelos tipos do alimento na proporção da cesta (<paramref name="weights"/>; nula: a <c>share</c> do dado). Nulo sem tipos.</summary>
    private static long[]? Split(FoodLedger ledger, SpoilItem item, long units, double[]? weights)
    {
        if (item.Kinds is not { Count: > 0 } kinds) return null;
        double weight = 0;
        for (int i = 0; i < kinds.Count; i++) weight += Share(i);
        if (weight <= 0) return null;
        int n = kinds.Count;
        var got = new long[n];
        Span<double> rest = stackalloc double[n];
        long given = 0;
        for (int i = 0; i < n; i++)
        {
            double exact = units * Share(i) / weight;
            got[i] = (long)Math.Floor(exact + 1e-9);
            rest[i] = Share(i) > 0 ? exact - got[i] : -1;
            given += got[i];
        }

        int turn = (int)(ledger.NextSeq % n);
        while (given < units)
        {
            int best = -1;
            for (int j = 0; j < n; j++)
            {
                int i = (turn + j) % n;
                if (rest[i] >= 0 && (best < 0 || rest[i] > rest[best] + 1e-9)) best = i;
            }

            got[best]++;
            rest[best] = -0.5; // já levou a sua
            given++;
        }

        return got;
        double Share(int i) => weights is not null && i < weights.Length ? weights[i] : kinds[i].Share;
    }

    /// <summary>#420: as unidades boas (não estragadas) do tipo de comida <paramref name="kind"/> em casa, de qualquer alimento (o cru e a refeição feita dele). Só lê o mundo.</summary>
    /// <param name="resource">Só deste alimento (0: de todos).</param>
    public static long KindStock(WorldState world, Household household, string kind, long ms, int resource = 0)
    {
        if (RulesOf(world) is not { } rules || world.Food?.Of(household.Id.Value) is not { } house) return 0;
        long sum = 0;
        foreach (var item in rules.Items)
        {
            if (resource != 0 && item.Resource != resource) continue;
            foreach (var (lot, units) in Present(house, household, item.Resource))
                if (lot.Kind == kind && WearAt(rules, house, lot, ms) < rules.SpoiledAt) sum += units;
        }
        return sum;
    }

    /// <summary>#420: o lote é de um tipo que enjoa a pessoa agora (as aversões da gravidez).</summary>
    private static bool Shuns(IReadOnlyList<string>? shun, FoodLot lot) => shun is not null && lot.Kind is { } k && shun.Contains(k);

    /// <summary>#420: o motivo de a pessoa deixar o que há do recurso (o que a enjoa, ou o desejo da gestante da casa), ou nulo. Só lê o mundo.</summary>
    public static string? Shunning(WorldState world, Npc npc, Household household, int resource, long ms)
    {
        if (world.Food?.Of(household.Id.Value) is not { } house || Cravings.Shunned(world, npc, ms) is not { } shun) return null;
        var own = Cravings.Averse(world, npc, ms);
        foreach (var (lot, _) in Present(house, household, resource))
            if (Shuns(shun, lot)) return Shuns(own, lot) ? "o enjoo da gravidez não deixa comer o que há" : "o que há em casa é o desejo da gestante";
        return null;
    }

    /// <summary>O preço mais barato do recurso nas bancas do mundo, em milésimos (o valor da comida jogada fora e dos mantimentos); 0 sem banca.</summary>
    private static long PriceMilli(WorldState world, int resource)
    {
        long best = 0;
        var key = new ResourceType(resource);
        foreach (var w in world.Workplaces)
            if (w.Prices.TryGetValue(key, out var p) && p > 0 && (best == 0 || p < best)) best = p;
        return best * 1000;
    }

    /// <summary>O estoque caiu por fora (outra regra tirou da despensa): os lotes mais velhos saem primeiro. A refeição pronta que entrou por fora vira lote de agora.</summary>
    private static void Reconcile(WorldState world, HouseFood house, Household household, SpoilItem item, long nowMs)
    {
        long stock = household.Stock.GetValueOrDefault(new ResourceType(item.Resource));
        long sum = 0;
        foreach (var lot in house.Lots) if (lot.Resource == item.Resource) sum += lot.Units;
        if (sum > stock)
        {
            long excess = sum - stock;
            foreach (var lot in house.Lots)
            {
                if (excess == 0) break;
                if (lot.Resource != item.Resource) continue;
                long take = Math.Min(excess, lot.Units);
                lot.Units -= take;
                excess -= take;
            }

            house.Lots.RemoveAll(l => l.Units <= 0);
            world.FoodChanged();
        }
        else if (sum < stock && item.Share >= 1)
        {
            AddLot(world.FoodLedger(), house, item.Resource, stock - sum, 0, nowMs, 0);
            world.FoodChanged();
        }
    }

    /// <summary>As unidades de cada lote do recurso como estão de fato (sem mexer: os mais velhos que o estoque já não tem saem da conta).</summary>
    private static IEnumerable<(FoodLot Lot, long Units)> Present(HouseFood house, Household household, int resource)
    {
        long stock = household.Stock.GetValueOrDefault(new ResourceType(resource));
        long sum = 0;
        foreach (var lot in house.Lots) if (lot.Resource == resource) sum += lot.Units;
        long excess = Math.Max(0, sum - stock);
        foreach (var lot in house.Lots)
        {
            if (lot.Resource != resource) continue;
            long gone = Math.Min(excess, lot.Units);
            excess -= gone;
            if (lot.Units - gone > 0) yield return (lot, lot.Units - gone);
        }
    }

    private static Look LookOf(WorldState world, SpoilageRules rules, Npc npc, FoodLot lot, double wear)
    {
        if (wear < rules.PassingAt) return Look.Fresh;
        if (wear < rules.SpoiledAt) return Look.Passing;
        return Notices(world, rules, npc, lot, wear) ? Look.Refused : Look.Spoiled;
    }

    /// <summary>A pessoa percebe que o lote estragou? O claro sempre; antes, a chance do dado sobe com o desgaste e com o cuidado dela. O sorteio é dela e do lote (o mesmo a cada olhada).</summary>
    private static bool Notices(WorldState world, SpoilageRules rules, Npc npc, FoodLot lot, double wear)
    {
        if (wear >= rules.ObviousAt) return true;
        double chance = rules.NoticeBase + (1 - rules.NoticeBase) * (wear - rules.SpoiledAt) / (rules.ObviousAt - rules.SpoiledAt);
        foreach (var (trait, weight) in rules.NoticeTraits) chance += weight * (SocialInteractions.TraitOf(npc.Personality, trait) - 50) / 50.0;
        return world.Rng.OneShot($"spoil-look-{npc.Id.Value}-{lot.Seq}").NextDouble() < chance;
    }

    /// <summary>As unidades do recurso que a pessoa recusaria (percebeu que estragou).</summary>
    private static long Refused(WorldState world, SpoilageRules rules, Npc npc, HouseFood house, Household household, int resource, long ms)
    {
        long refused = 0;
        var shun = Cravings.Shunned(world, npc, ms); // #420: o que enjoa a gestante ela também recusa (sem jogar fora); o desejo dela a casa deixa para ela
        foreach (var (lot, units) in Present(house, household, resource))
            if (Shuns(shun, lot) || LookOf(world, rules, npc, lot, WearAt(rules, house, lot, ms)) == Look.Refused) refused += units;
        return refused;
    }

    /// <summary>Come mesmo o que viu estragado? Só sem outra comida em casa (nem do mesmo, nem de outro alimento) e com a fome apertando (ou sem dinheiro para comprar e com fome).</summary>
    private static bool EatsAnyway(WorldState world, SpoilageRules rules, Npc npc, HouseFood house, Household household, int resource, long ms)
    {
        double hunger = HomeLife.Value(world, npc, "hunger", ms) ?? 100;
        bool broke = hunger < rules.PoorHungerBelow && Money(world, household) < PriceMilli(world, world.EconomyRules.FoodResourceId) / 1000;
        if (hunger >= rules.DesperateHungerBelow && !broke) return false;
        foreach (var item in rules.Items)
        {
            if (item.Resource != resource && item.Serves != resource && world.ObjectCatalog is { } catalog && !HomeTending.IsMeal(catalog, item.Resource)) continue; // #360: o arroz e feijão em casa também é outra coisa para comer
            if (household.Stock.GetValueOrDefault(new ResourceType(item.Resource)) - Refused(world, rules, npc, house, household, item.Resource, ms) > 0) return false;
        }

        return true;
    }

    private static long Money(WorldState world, Household household)
    {
        long sum = 0;
        foreach (var m in household.Members)
            if (world.FindNpc(m) is { IsAlive: true } n) sum += n.Wallet.Amount;
        return sum;
    }

    /// <summary>Quantas unidades do recurso a pessoa aceita comer agora (o que viu estragado sai, a não ser que coma mesmo assim). Só lê o mundo.</summary>
    public static long Usable(WorldState world, Npc npc, Household household, int resource, long ms)
    {
        long stock = household.Stock.GetValueOrDefault(new ResourceType(resource));
        if (RulesOf(world) is not { } rules || rules.Item(resource) is null || world.Food?.Of(household.Id.Value) is not { } house) return stock;
        if (house.Held is not null) stock -= MealsOut.HeldForOthers(world, house, npc, resource, ms); // #349: a refeição guardada para outro da casa
        if (stock <= 0) return 0;
        long refused = Refused(world, rules, npc, house, household, resource, ms);
        return refused == 0 || EatsAnyway(world, rules, npc, house, household, resource, ms) ? stock : stock - refused;
    }

    /// <summary>#362: o recurso que vai de fato no prato de quem gasta <paramref name="c"/> no uso <paramref name="use"/>. Numa refeição (<c>untilFull</c>) que não cozinha (sem <c>produces</c>), o
    /// alimento do dado que <c>serves</c> esse recurso (a refeição pronta da panela no lugar da comida crua) quando há dele em casa, na quantidade, que a pessoa não viu estragado; senão, o do catálogo.
    /// A mesma regra para o jogador e o NPC, à mesa ou na cadeira ao lado. Só lê o mundo.</summary>
    private static int ServedAs(WorldState world, SpoilageRules rules, Npc npc, Household household, UseConsume c, long ms) => ServedAs(world, rules, npc, household, c.Resource, c.Quantity, ms);

    private static int ServedAs(WorldState world, SpoilageRules rules, Npc npc, Household household, int resource, long quantity, long ms)
    {
        foreach (var item in rules.Items)
        {
            if (item.Serves != resource) continue;
            long stock = household.Stock.GetValueOrDefault(new ResourceType(item.Resource));
            var house = world.Food?.Of(household.Id.Value);
            if (house?.Held is not null) stock -= MealsOut.HeldForOthers(world, house, npc, item.Resource, ms); // #349: a refeição guardada para outro da casa não vai no prato desta pessoa
            if (stock < quantity) continue;
            if (house is not null && stock - Refused(world, rules, npc, house, household, item.Resource, ms) < quantity) continue;
            if (item.Share <= 0 && Usable(world, npc, household, resource, ms) >= quantity) continue; // #360: o básico seco (arroz, feijão) só vai no prato sem a comida da lista em casa: o fresco vai antes de passar
            return item.Resource;
        }

        return resource;
    }

    /// <summary>#362: só a refeição (o uso que vai até a fome encher, <c>untilFull</c>) que não cozinha é servida da panela. O lanche da geladeira (três minutos, um pedaço) segue com a comida crua:
    /// servido da panela, ele comia a sobra antes de passar (sem luz, ninguém mais se intoxicava com a refeição estragada) e deixava a crua envelhecer até o lixo (semente 280, 0 → 2).</summary>
    private static bool Serves(WorldState world, SpoilageRules rules, Npc npc, ObjectUseDef use, long ms) =>
        rules.Serving() && use.Produces is not { Count: > 0 } && (use.UntilFull is not null
            || rules.NightServes && RestedWake.NightLine(world, "hunger") is { } night && use.DurationMin <= night.MaxMin && RestedWake.NightWake(world, npc, ms) // #386: na madrugada, sem a refeição (só o uso curto), o lanche leva a sobra pronta em vez da crua
            || StandsToEat(world, npc, use));

    /// <summary>#1147: na casa pequena em que a mesa e a cadeira não couberam não há a refeição inteira: come-se de pé, e o lanche leva o que há (a panela pronta, o arroz e feijão). Sem isto a pessoa passava
    /// fome por dias com o mantimento na despensa, que contava como comida em casa e segurava até a ida ao mercado.</summary>
    private static bool StandsToEat(WorldState world, Npc npc, ObjectUseDef use)
    {
        if (!Feeds(use) || world.ObjectCatalog is not { } catalog || HomeLife.HomeOf(world, npc) is not { } home) return false;
        foreach (var piece in HomeFurniture.Of(home, catalog))
            if (piece.Spot is not null && catalog.Find(piece.Id)?.Uses is { } uses)
                foreach (var other in uses)
                    if (other.UntilFull is not null && Feeds(other)) return false;
        return true;

        static bool Feeds(ObjectUseDef u)
        {
            foreach (var e in u.Effects)
                if (e.Need == "hunger" && e.PerHour > 0) return true;
            return false;
        }
    }

    /// <summary>#341: a ceia: em casa, na hora de deitar, o uso curto vem antes da refeição inteira (<c>bedtime.topUp</c>) e leva a sobra pronta, como na madrugada: sem isto, quem ia deitar comia a crua com a
    /// sobra na geladeira. Só muda o prato (<see cref="Served"/>): o peso (<see cref="Priority"/>) segue preferindo a mesa a quem ainda pode sentar.</summary>
    private static bool Supper(WorldState world, SpoilageRules rules, Npc npc, ObjectUseDef use, long ms) =>
        rules.NightServes && rules.Serving() && use.Produces is not { Count: > 0 } && RestedWake.NightLine(world, "hunger") is { } night && use.DurationMin <= night.MaxMin
        && CriticalNeeds.RulesOf(world)?.Bedtime?.TopUp == true && CriticalNeeds.AtHomeNow(world, npc) && Rhythm.WantsBed(world, npc, ms);

    /// <summary>#358 (AD-303): o fogão cozinha para quantos comem. O uso que produz um alimento com <c>perEater</c> no dado (a refeição) faz <c>perEater</c> porções por morador vivo da casa
    /// (arredondado para cima, ao menos uma), até o que o catálogo rende; o que ele gasta cai na mesma proporção (arredondado para o mais perto, ao menos uma unidade: o fogão profissional do casal
    /// faz as duas com uma crua, e segue rendendo mais que o simples). Quem mora só não faz três porções e deixa duas envelhecendo na geladeira; o casal segue cozinhando para dois. O mesmo uso se nada muda (sem o dado, a casa grande, o uso que não cozinha). Só lê o mundo.</summary>
    public static ObjectUseDef Portioned(WorldState world, Npc npc, ObjectUseDef use)
    {
        if (use.Produces is not { Count: > 0 } produces || RulesOf(world) is not { } rules || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return use;
        double perEater = 0;
        long made = 0;
        foreach (var p in produces)
        {
            made += p.Quantity;
            if (rules.Item(p.Resource) is { PerEater: > 0 } item && item.PerEater > perEater) perEater = item.PerEater;
        }

        if (perEater <= 0 || made <= 0) return use;
        int eaters = 0;
        foreach (var m in household.Members)
            if (world.FindNpc(m) is { IsAlive: true }) eaters++;
        long portions = Math.Max(1, (long)Math.Ceiling(perEater * Math.Max(1, eaters) - 1e-9));
        if (portions >= made) return use;
        static UseConsume[] Scale(IReadOnlyList<UseConsume> list, long portions, long made, long half) // half = made - 1: para cima; made / 2: o mais perto
        {
            var scaled = new UseConsume[list.Count];
            for (int k = 0; k < list.Count; k++) scaled[k] = list[k] with { Quantity = Math.Max(1, (list[k].Quantity * portions + half) / made) };
            return scaled;
        }

        return use with { Produces = Scale(produces, portions, made, made - 1), Consumes = use.Consumes is { Count: > 0 } consumes ? Scale(consumes, portions, made, made / 2) : use.Consumes };
    }

    /// <summary>#362: o uso como a pessoa o faz agora: o prato com o que a casa serve (<see cref="ServedAs"/>; o casal que come junto divide a panela, cada um com a sua porção). O mesmo uso se nada muda.
    /// Só lê o mundo.</summary>
    public static ObjectUseDef Served(WorldState world, Npc npc, ObjectUseDef use, long ms)
    {
        use = Portioned(world, npc, use); // #358: o fogão cozinha para quantos comem
        if (use.Consumes is not { Count: > 0 } consumes || RulesOf(world) is not { } rules || !Serves(world, rules, npc, use, ms) && !Supper(world, rules, npc, use, ms) || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return use;
        UseConsume[]? plate = null;
        for (int k = 0; k < consumes.Count; k++)
        {
            int resource = ServedAs(world, rules, npc, household, consumes[k], ms);
            if (resource == consumes[k].Resource) continue;
            plate ??= [.. consumes];
            plate[k] = consumes[k] with { Resource = resource };
        }

        return plate is null ? use : use with { Consumes = plate };
    }

    /// <summary>O peso do uso na escolha do que comer: o que gasta comida que a pessoa aceita e que já passou do fresco (a sobra de três dias) vale <c>EatFirst</c> vezes mais — usa-se antes que
    /// estrague. #295: o que gasta um alimento com <c>Ready</c> (a refeição pronta) bom em casa vale <c>Ready</c> vezes mais: quem cozinhou come o que fez em vez da comida crua. Vale o maior dos dois.
    /// #362: o que o catálogo lista e a casa substitui no prato (<see cref="Served"/>) não pesa: a cadeira serve a refeição da panela a quem a mesa não coube, mas não disputa com a mesa livre
    /// (a pessoa sozinha senta à mesa, como antes). #358: o uso que gasta a comida crua com a sobra da panela em casa (um alimento que a <c>serves</c>, bom para a pessoa) não ganha o <c>EatFirst</c> e
    /// vale 1/<c>Ready</c> da sobra: a sobra cozida vai antes do cru (o lanche da crua que está passando passava na frente da refeição pronta, e com a mesa ocupada empatava com a cadeira que serve a
    /// segunda porção). 1 sem o bloco ou sem nada a preferir. Só lê o mundo.</summary>
    public static double Priority(WorldState world, Npc npc, ObjectUseDef use, long ms)
    {
        if (use.Consumes is not { Count: > 0 } consumes || RulesOf(world) is not { } rules || npc.Household is not { } hid
            || world.Food?.Of(hid.Value) is not { } house || world.FindHousehold(hid) is not { } household) return 1;
        double factor = 1, behind = 1;
        bool serves = Serves(world, rules, npc, use, ms);
        var shun = Cravings.Shunned(world, npc, ms);
        var want = Cravings.Wanted(world, npc, ms); // #420: o uso que serve o desejado pesa o do dado
        foreach (var c in consumes)
        {
            if (rules.Item(c.Resource) is not { } item || rules.EatFirst <= 1 && item.Ready <= 1 && !rules.Serving() && want is null) continue;
            if (serves && ServedAs(world, rules, npc, household, c, ms) != c.Resource) continue; // #362: a comida crua que a panela substitui no prato não pesa (nem a sobra passando)
            int left = rules.Serving() ? ServedAs(world, rules, npc, household, c.Resource, 1, ms) : c.Resource;
            bool leftover = left != c.Resource; // #358: há a sobra cozida em casa (o alimento que serve esta crua, bom para a pessoa): ela vai antes, e a crua que está passando não ganha a vez
            if (leftover && rules.Item(left) is { Ready: > 1 } cooked) behind = Math.Min(behind, 1 / cooked.Ready);
            foreach (var (lot, _) in Present(house, household, c.Resource))
            {
                double wear = WearAt(rules, house, lot, ms);
                var look = LookOf(world, rules, npc, lot, wear);
                if (look == Look.Refused || Shuns(shun, lot)) continue;
                if (want is not null && lot.Kind == want.Id && Cravings.RulesOf(world)!.Weight > factor) factor = Cravings.RulesOf(world)!.Weight;
                if (wear >= rules.PassingAt && rules.EatFirst > factor && !leftover) factor = rules.EatFirst;
                if (item.Ready > factor) factor = item.Ready;
            }
        }

        return factor * behind;
    }

    /// <summary>#397: a casa da pessoa tem comida pronta (o alimento com <c>Ready</c> &gt; 1, a refeição da panela) feita desde <paramref name="sinceMs"/> e ainda na despensa: a comida no fogão à espera
    /// de quem vai comer. Só lê o mundo.</summary>
    public static bool ReadySince(WorldState world, Npc npc, long sinceMs)
    {
        if (RulesOf(world) is not { } rules || npc.Household is not { } hid || world.Food?.Of(hid.Value) is not { } house || world.FindHousehold(hid) is not { } household) return false;
        foreach (var item in rules.Items)
        {
            if (item.Ready <= 1) continue;
            foreach (var (lot, units) in Present(house, household, item.Resource))
                if (units > 0 && lot.AtMs >= sinceMs) return true;
        }

        return false;
    }

    /// <summary>O que a casa conta como comida para a lista de compras e para cozinhar: o estoque menos o que já estragou (a casa sabe o que vence). Só lê o mundo.</summary>
    public static long UsableStock(WorldState world, Household household, int resource, long ms)
    {
        long stock = household.Stock.GetValueOrDefault(new ResourceType(resource));
        if (RulesOf(world) is not { } rules || rules.Item(resource) is not { } item || world.Food?.Of(household.Id.Value) is not { } house) return stock;
        var lots = house.Lots; // a conta de <see cref="Present"/>, no lugar: é a pergunta mais feita da despensa
        long sum = 0;
        for (int i = 0; i < lots.Count; i++)
            if (lots[i].Resource == resource) sum += lots[i].Units;
        long excess = Math.Max(0, sum - stock), usable = stock;
        for (int i = 0; i < lots.Count && sum > 0; i++)
        {
            var lot = lots[i];
            if (lot.Resource != resource) continue;
            long gone = Math.Min(excess, lot.Units), units = lot.Units - gone;
            excess -= gone;
            if (units > 0 && WearAt(item, house, lot, ms) >= rules.SpoiledAt) usable -= units;
        }

        return usable;
    }

    /// <summary>#349: o mesmo para esta pessoa, sem a refeição que a casa guarda para outro: com só ela em casa, quem tem fome cozinha a sua. Só lê o mundo.</summary>
    public static long UsableStock(WorldState world, Npc npc, Household household, int resource, long ms) =>
        UsableStock(world, household, resource, ms) - (world.Food?.Of(household.Id.Value) is { Held: not null } house ? MealsOut.HeldForOthers(world, house, npc, resource, ms) : 0);

    /// <summary>A pessoa chegou para comer ou cozinhar: olha e cheira o que vai gastar e joga fora o que viu estragado (a não ser que vá comer mesmo assim). Antes de conferir a despensa.</summary>
    public static void Inspect(WorldState world, Npc npc, ObjectUseDef use, long nowMs)
    {
        if (use.Consumes is not { Count: > 0 } consumes || RulesOf(world) is not { } rules || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return;
        HouseFood? house = null;
        foreach (var c in consumes)
        {
            if (rules.Item(c.Resource) is not { } item) continue;
            house ??= Ensure(world, rules, household, nowMs);
            Reconcile(world, house, household, item, nowMs);
            if (EatsAnyway(world, rules, npc, house, household, item.Resource, nowMs)) continue;
            long thrown = 0;
            foreach (var lot in house.Lots)
            {
                if (lot.Resource != item.Resource || LookOf(world, rules, npc, lot, WearAt(rules, house, lot, nowMs)) != Look.Refused) continue;
                thrown += Discard(world, house, household, lot);
            }

            if (thrown == 0) continue;
            house.Lots.RemoveAll(l => l.Units <= 0);
            world.FoodChanged();
            Tell(world, rules, npc, nowMs, "threw", item.Name, thrown);
        }
    }

    private static long Discard(WorldState world, HouseFood house, Household household, FoodLot lot)
    {
        long units = lot.Units;
        if (units <= 0 || !household.Withdraw(new ResourceType(lot.Resource), units).IsSuccess) return 0;
        world.RecordResourceConsumed(new ResourceType(lot.Resource), units); // o que vai ao lixo sai do mundo como o que se come
        house.Wasted += units;
        house.WastedMilli += units * lot.UnitCostMilli;
        lot.Units = 0;
        return units;
    }

    /// <summary>A pessoa gasta o que o uso consome (chamado antes de a despensa ser descontada): os lotes frescos que ela aceita, do mais velho ao mais novo (usar antes que estrague), depois os
    /// mantimentos e, por último, o que viu estragado e come mesmo assim. Quem come o passando ou o estragado pode adoecer (o RNG semeado); quem cozinha com ele passa o desgaste à refeição.</summary>
    public static void Take(WorldState world, TickContext? ctx, Npc npc, ObjectUseDef use, long nowMs)
    {
        if (use.Consumes is not { Count: > 0 } consumes || RulesOf(world) is not { } rules || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return;
        bool eating = use.Effects.Any(e => e.Need == "hunger" && e.PerHour > 0);
        if (eating) MealsOut.Release(world, household, npc, nowMs);
        bool cooking = !eating && use.Produces is { Count: > 0 };
        HouseFood? house = null;
        var worst = Look.Fresh;
        double worstWear = 0;
        long costMilli = 0;
        string? worstName = null;
        // #420: o desejo e as aversões da gravidez. Quem come: o desejado vai primeiro e inteiro; o que enjoa ela deixa (só come sem outra coisa, como o estragado). Quem cozinha na casa da
        // gestante: o desejado que vai ao fogão primeiro, o que enjoa por último; o que não vai ao fogão (a fruta, o sorvete) o fogão não gasta.
        FoodKind? prefer = null;
        IReadOnlyList<string>? shun = null;
        if (eating) { prefer = Cravings.Wanted(world, npc, nowMs); shun = Cravings.Shunned(world, npc, nowMs); }
        else if (cooking && Cravings.RulesOf(world) is not null && Cravings.WantedIn(world, household, nowMs) is var wanted)
        {
            prefer = wanted?.Kind is { Cook: true } k ? k : null;
            shun = Cravings.AvoidIn(world, household, nowMs);
        }

        string? ateKind = null, cookedKind = null;
        // #505 (AD-365): o que ela come pelo tipo: a saciedade, o valor na dieta e a diversão de cada unidade (o que não tem tipo, pela base do dado)
        var nourish = eating && rules.Nourishes ? new FoodNutrition.Plate(world, rules) : null;
        bool Off(FoodLot lot) => Shuns(shun, lot) || cooking && lot.Kind is { } kid && rules.Item(lot.Resource)?.Kind(kid) is { Cook: false };
        foreach (var c in consumes)
        {
            if (rules.Item(c.Resource) is not { } item) continue;
            house ??= Ensure(world, rules, household, nowMs);
            Reconcile(world, house, household, item, nowMs);
            long left = c.Quantity;
            long tracked = 0;
            foreach (var lot in house.Lots) if (lot.Resource == item.Resource) tracked += lot.Units;
            long staples = Math.Max(0, household.Stock.GetValueOrDefault(new ResourceType(item.Resource)) - tracked);
            // #298: com as compras da casa no dado, o prato mistura o fresco e o mantimento na fração do dado (arroz e feijão com a carne e a salada), não o fresco inteiro antes; sem elas, como antes
            bool mix = item.Share is > 0 and < 1 && Groceries.RulesOf(world) is not null; // #360: o básico seco (share 0) é todo mantimento
            long freshTaken = 0;
            if (mix) house.FreshDue += c.Quantity * item.Share;
            for (int pass = 0; pass < 3 && left > 0; pass++) // 0: o fresco que ela aceita (no prato misto, a parte fresca); 1: o fresco que sobrou de pedir (faltou mantimento); 2: o que viu estragado (só sobra se come mesmo assim)
            {
                if (pass == 1 && !mix) continue;
                long limit = pass == 0 && mix ? Math.Min(left, (long)Math.Floor(house.FreshDue + 1e-9)) : left;
                if (pass == 0 && prefer is not null) // #420: o desejado vai primeiro e inteiro, acima da fração do prato
                    foreach (var lot in house.Lots)
                    {
                        if (left == 0) break;
                        if (lot.Resource != item.Resource || lot.Units <= 0 || lot.Kind != prefer.Id) continue;
                        double wear = WearAt(rules, house, lot, nowMs);
                        var look = LookOf(world, rules, npc, lot, wear);
                        if (look == Look.Refused) continue;
                        long take = Math.Min(left, lot.Units);
                        lot.Units -= take;
                        left -= take;
                        limit = Math.Max(0, Math.Min(limit - take, left));
                        freshTaken += take;
                        costMilli += take * lot.UnitCostMilli;
                        if (eating) ateKind = prefer.Id;
                        nourish?.Add(item, lot.Kind, take);
                        cookedKind ??= lot.Kind;
                        if (look > worst) { worst = look; worstName = item.Name; }
                        if (look != Look.Fresh && wear > worstWear) worstWear = wear;
                    }

                if (pass == 0 && mix && rules.UseFirstAt > 0) // #298: o que está para vencer vai primeiro e inteiro, acima da fração do prato
                    foreach (var lot in house.Lots)
                    {
                        if (left == 0) break;
                        if (lot.Resource != item.Resource || lot.Units <= 0 || Off(lot)) continue;
                        double wear = WearAt(rules, house, lot, nowMs);
                        if (wear < rules.UseFirstAt || wear >= rules.PassingAt) continue; // o que já passou não vai na frente (quem percebe joga fora)
                        var look = LookOf(world, rules, npc, lot, wear);
                        if (look == Look.Refused) continue;
                        long take = Math.Min(left, lot.Units);
                        lot.Units -= take;
                        left -= take;
                        limit = Math.Max(0, Math.Min(limit - take, left));
                        freshTaken += take;
                        costMilli += take * lot.UnitCostMilli;
                        nourish?.Add(item, lot.Kind, take);
                        cookedKind ??= lot.Kind;
                        if (look > worst) { worst = look; worstName = item.Name; }
                        if (look != Look.Fresh && wear > worstWear) worstWear = wear;
                    }

                for (int thaw = 0; thaw < 2 && limit > 0; thaw++) // #298: do mais velho ao mais novo, a geladeira e a despensa antes; o congelado só quando elas acabam (descongela o que falta)
                    foreach (var lot in house.Lots)
                    {
                        if (limit == 0) break;
                        if (lot.Resource != item.Resource || lot.Units <= 0 || (PlaceOf(house, lot) == SpoilStorage.Freezer) != (thaw == 1)) continue;
                        double wear = WearAt(rules, house, lot, nowMs);
                        var look = LookOf(world, rules, npc, lot, wear);
                        if ((look == Look.Refused || Off(lot)) != (pass == 2)) continue;
                        long take = Math.Min(limit, lot.Units);
                        lot.Units -= take;
                        left -= take;
                        limit -= take;
                        freshTaken += take;
                        costMilli += take * lot.UnitCostMilli;
                        nourish?.Add(item, lot.Kind, take);
                        cookedKind ??= lot.Kind;
                        if (look > worst) { worst = look; worstName = item.Name; }
                        if (look != Look.Fresh && wear > worstWear) worstWear = wear;
                    }

                if (pass == 0 && left > 0)
                {
                    long fromStaples = Math.Min(left, staples);
                    left -= fromStaples;
                    nourish?.Add(item, null, fromStaples); // o mantimento seco (o arroz, o feijão, a massa): a base da dieta
                    costMilli += fromStaples * PriceMilli(world, item.Resource);
                }
            }

            if (mix) house.FreshDue = Math.Max(0, house.FreshDue - freshTaken);
            if (eating) house.Eaten += c.Quantity;
            house.Lots.RemoveAll(l => l.Units <= 0);
        }

        if (house is null) return;
        world.FoodChanged();
        if (!eating)
        {
            if (use.Produces is { Count: > 0 }) // o fogão: a refeição que sair dele herda o desgaste do pior ingrediente estragado e o custo do que foi gasto
            {
                house.PendingBy = npc.Id.Value;
                house.PendingWear = worst >= Look.Spoiled ? Math.Max(rules.TaintWear, Math.Min(worstWear, rules.ObviousAt)) : 0;
                house.PendingCostMilli = costMilli;
                house.PendingKind = cookedKind;
            }

            return;
        }

        if (ateKind is not null) Cravings.Ate(world, npc, house, ateKind, nowMs);
        nourish?.Done(npc, use, nowMs);

        house.EatenMilli += costMilli; // o custo do que se comeu: o lote pelo preço que custou (a refeição, pelo dos ingredientes), os mantimentos pelo da banca
        if (worst == Look.Refused) Tell(world, rules, npc, nowMs, "ateAnyway", worstName!, 0);
        double chance = worst switch // o risco sobe com o quanto passou: logo depois da validade é quase o do passando; no claramente estragado, o do dado
        {
            Look.Passing => rules.SickPassing,
            Look.Spoiled or Look.Refused => rules.SickPassing + (rules.SickSpoiled - rules.SickPassing) * Math.Clamp((worstWear - rules.SpoiledAt) / (rules.ObviousAt - rules.SpoiledAt), 0, 1),
            _ => 0,
        };
        if (chance <= 0 || rules.SickCause is not { } cause) return;
        string roll = $"spoil-sick-{npc.Id.Value}-{nowMs}";
        var rng = ctx is null ? world.Rng.OneShot(roll) : ctx.OneShot(roll);
        if (rng.NextDouble() >= chance) return;
        long onset = (rules.OnsetMin + (long)(rng.NextDouble() * (rules.OnsetMaxMin - rules.OnsetMin))) * 60_000L;
        if (!BodySymptoms.Start(world, npc, cause, nowMs + onset)) return;
        house.Sick++;
        Tell(world, rules, npc, nowMs, "sick", worstName!, 0);
    }

    /// <summary>O que o uso produziu (a refeição do fogão) entra como lote fresco, com o desgaste e o custo que o preparo herdou.</summary>
    public static void Produced(WorldState world, Npc npc, int resource, long quantity, long nowMs)
    {
        if (quantity <= 0 || RulesOf(world) is not { } rules || rules.Item(resource) is not { } item || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return;
        var house = Ensure(world, rules, household, nowMs);
        bool mine = house.PendingBy == npc.Id.Value;
        long units = item.Share >= 1 ? quantity : (long)Math.Round(quantity * item.Share, MidpointRounding.AwayFromZero);
        Reconcile(world, house, household, item, nowMs); // a refeição pronta que entrou agora já virou lote (parte inteira); a fresca de parte, abaixo
        if (item.Share < 1 && units > 0) AddLot(world.FoodLedger(), house, resource, units, mine ? house.PendingWear : 0, nowMs, mine ? house.PendingCostMilli / quantity : 0, kind: mine ? house.PendingKind : null);
        else if (item.Share >= 1 && house.Lots.LastOrDefault(l => l.Resource == resource && l.AtMs == nowMs) is { } fresh)
        {
            fresh.Wear = mine ? house.PendingWear : 0;
            fresh.UnitCostMilli = mine ? house.PendingCostMilli / quantity : 0;
            fresh.Kind = mine ? house.PendingKind : null; // #420: a refeição é do que foi cozido (o peixe que ele comprou para ela)
        }

        if (mine) { house.PendingBy = null; house.PendingWear = 0; house.PendingCostMilli = 0; house.PendingKind = null; }
        world.FoodChanged();
    }

    /// <summary>A compra do mercado chegou à despensa: entra na conta (unidades e moeda) e a parte fresca vira lote novo.</summary>
    public static void Bought(WorldState world, Npc buyer, ResourceType resource, long quantity, long value)
    {
        if (quantity <= 0 || RulesOf(world) is not { } rules || rules.Item(resource.Id) is not { } item || buyer.Household is not { } hid || world.FindHousehold(hid) is not { } household) return;
        long now = world.CurrentDate.TotalMilliseconds;
        bool existed = world.Food?.Of(hid.Value) is not null;
        var house = Ensure(world, rules, household, now);
        house.Bought += quantity;
        house.BoughtCoins += value;
        long units = item.Share >= 1 ? quantity : (long)Math.Round(quantity * item.Share, MidpointRounding.AwayFromZero);
        if (existed && units > 0) AddSplit(world.FoodLedger(), house, item, units, now, value * 1000 / quantity, null, FoodBasket.Weights(world, household, item, 0));
        world.FoodChanged();
    }

    /// <summary>#298: a compra do mercado chegou em casa: entra na despensa e na conta (unidades e moeda) e a parte fresca vai para onde guarda. A geladeira recebe o que a casa come antes de passar
    /// (os dias de <c>passingAt</c> da validade na geladeira, pelo que a casa come por dia, descontado o que já está nela); o resto vai ao freezer (se gela e cabe), depois ao que sobra da geladeira e,
    /// sem lugar, fica fora. <paramref name="freshOnly"/>: a ida rápida trouxe só o perecível. Só dentro do tick.</summary>
    /// <param name="kind">#420: a compra é toda deste tipo de comida (o desejo); nulo: a compra comum, dividida pelos tipos do dado.</param>
    /// <param name="wear">#349: a fração da validade que o fresco já viveu na prateleira da loja (a feira vende mais fresco que o mercado).</param>
    /// <param name="tight">#505: o aperto do balcão (<see cref="GroceryTrip.Tight"/>): a cesta guardada é a que foi comprada (o gosto da casa e, no aperto, o barato).</param>
    internal static void Stash(WorldState world, Household household, int resource, long units, long coins, bool freshOnly, double freshPerDay, long nowMs, string? kind = null, double tight = 0, double wear = 0)
    {
        if (units <= 0) return;
        if (RulesOf(world) is not { } rules || rules.Item(resource) is not { } item)
        {
            household.Deposit(new ResourceType(resource), units);
            return;
        }

        var house = Ensure(world, rules, household, nowMs);
        household.Deposit(new ResourceType(resource), units);
        house.Bought += units;
        house.BoughtCoins += coins;
        long cost = coins * 1000 / units;
        long fresh = freshOnly || item.Share >= 1 ? units : (long)Math.Round(units * item.Share, MidpointRounding.AwayFromZero);
        if (fresh <= 0) { world.FoodChanged(); return; }
        var ledger = world.FoodLedger();
        var weights = kind is null ? FoodBasket.Weights(world, household, item, tight) : null; // #505: a cesta da casa (o gosto e, no aperto, o preço)
        long mixCost = weights is null ? cost : (long)Math.Round(cost / FoodBasket.PriceFactor(item, weights)); // o custo da unidade na média do dado (o lote leva o fator do tipo)
        void Put(long n, string? place)
        {
            if (kind is not null) AddLot(ledger, house, resource, n, wear, nowMs, cost, place, kind);
            else AddSplit(ledger, house, item, n, nowMs, mixCost, place, weights, wear);
        }

        if (house.Storage == SpoilageRules.Room) { Put(fresh, null); world.FoodChanged(); return; }
        long inFridge = 0, inFreezer = 0, mineInFridge = 0;
        foreach (var lot in house.Lots)
        {
            if (lot.Place == SpoilStorage.Freezer) inFreezer += lot.Units;
            else if (lot.Place is null) { inFridge += lot.Units; if (lot.Resource == resource) mineInFridge += lot.Units; }
        }

        long fridgeFree = Math.Max(0, Sat(CapacityOf(world, rules, household, house, house.Storage)) - inFridge);
        long freezerFree = house.Freezer ? Math.Max(0, Sat(CapacityOf(world, rules, household, house, SpoilStorage.Freezer)) - inFreezer) : 0;
        if (kind is null && item.KindLives && house.Freezer && Split(ledger, item, fresh, weights) is { } byKind)
        {
            StashByKind(world, rules, house, item, byKind, weights, freshPerDay, fridgeFree, freezerFree, mixCost, nowMs, wear);
            world.FoodChanged();
            return;
        }

        long window = Math.Max(0, (long)Math.Ceiling(freshPerDay * rules.PassingAt * item.LifeIn(house.Storage) / 24.0) - mineInFridge);
        long toFridge = Math.Min(fresh, Math.Min(window, fridgeFree));
        long rest = fresh - toFridge;
        long toFreezer = Math.Min(rest, freezerFree);
        rest -= toFreezer;
        long more = Math.Min(rest, fridgeFree - toFridge); // sem freezer (ou cheio), o resto vai à geladeira mesmo assim: passa antes de ser comido
        toFridge += more;
        rest -= more;
        if (toFridge > 0) Put(toFridge, null);
        if (toFreezer > 0) Put(toFreezer, SpoilStorage.Freezer);
        if (rest > 0) Put(rest, SpoilageRules.Room);
        world.FoodChanged();
    }

    /// <summary>#505 (AD-365): com validade por tipo e freezer, cada tipo vai à geladeira só o que se come dele antes de passar (a janela pela validade dele) e o resto ao freezer, o que passa antes
    /// primeiro (o peixe e o frango da compra da semana congelam; o ovo e o pão ficam). O que não cabe vai à geladeira mesmo assim e, sem lugar, fica fora.</summary>
    private static void StashByKind(WorldState world, SpoilageRules rules, HouseFood house, SpoilItem item, long[] byKind, double[]? weights, double freshPerDay, long fridgeFree, long freezerFree, long mixCost, long nowMs, double wear)
    {
        var kinds = item.Kinds!;
        int n = kinds.Count;
        var ledger = world.FoodLedger();
        double total = 0;
        for (int i = 0; i < n; i++) total += Share(i);
        var fridge = new long[n];
        var rest = new long[n];
        for (int i = 0; i < n; i++)
        {
            long mine = 0;
            foreach (var lot in house.Lots) if (lot.Place is null && lot.Resource == item.Resource && lot.Kind == kinds[i].Id) mine += lot.Units;
            double perDay = total > 0 ? freshPerDay * Share(i) / total : 0;
            long window = Math.Max(0, (long)Math.Ceiling(perDay * rules.PassingAt * item.LifeIn(house.Storage, kinds[i].Id) / 24.0) - mine);
            fridge[i] = Math.Min(byKind[i], Math.Min(window, fridgeFree));
            fridgeFree -= fridge[i];
            rest[i] = byKind[i] - fridge[i];
        }

        var frozen = new long[n];
        var order = Enumerable.Range(0, n).OrderBy(i => kinds[i].Life ?? 1).ThenBy(i => i).ToArray(); // o que passa antes congela primeiro
        foreach (int i in order)
        {
            frozen[i] = Math.Min(rest[i], freezerFree);
            freezerFree -= frozen[i];
            rest[i] -= frozen[i];
            long more = Math.Min(rest[i], fridgeFree);
            fridge[i] += more;
            fridgeFree -= more;
            rest[i] -= more;
        }

        double mix = item.MixPrice();
        for (int i = 0; i < n; i++)
        {
            long cost = (long)Math.Round(mixCost * kinds[i].Price / mix);
            if (fridge[i] > 0) AddLot(ledger, house, item.Resource, fridge[i], wear, nowMs, cost, null, kinds[i].Id);
            if (frozen[i] > 0) AddLot(ledger, house, item.Resource, frozen[i], wear, nowMs, cost, SpoilStorage.Freezer, kinds[i].Id);
            if (rest[i] > 0) AddLot(ledger, house, item.Resource, rest[i], wear, nowMs, cost, SpoilageRules.Room, kinds[i].Id);
        }

        double Share(int i) => weights is not null && i < weights.Length ? weights[i] : kinds[i].Share;
    }

    private static long Sat(long capacity) => capacity == long.MaxValue ? long.MaxValue / 4 : capacity;

    /// <summary>#298: as unidades frescas (que não estragaram) do recurso na casa, para a ida rápida (acabou a verdura, o leite); <paramref name="frozen"/>: conta também o congelado. Só lê o mundo.</summary>
    public static long FreshStock(WorldState world, Household household, int resource, long ms, bool frozen = true)
    {
        if (RulesOf(world) is not { } rules || rules.Item(resource) is null || world.Food?.Of(household.Id.Value) is not { } house) return 0;
        long fresh = 0;
        foreach (var (lot, units) in Present(house, household, resource))
            if ((frozen || PlaceOf(house, lot) != SpoilStorage.Freezer) && WearAt(rules, house, lot, ms) < rules.SpoiledAt) fresh += units;
        return fresh;
    }

    /// <summary>#298: a geladeira e o freezer gastam luz (horas medidas por hora na conta que corta o serviço deles); o conserto que chegou (o prazo do dado, pago pela casa à loja que vende a peça)
    /// tira a peça da lista. #428: a quebra é a do desgaste pelas horas ligada (<see cref="FurnitureWear"/>, <c>run: on</c>), não mais um sorteio do dia. Uma vez por hora.</summary>
    private static void Appliances(WorldState world, SpoilageRules rules, Household household, HouseFood house, long nowMs)
    {
        if (PiecesOf(world, household) is not { } pieces) return;
        bool changed = false;
        if (house.Broken is { Count: > 0 } broken)
            for (int i = broken.Count - 1; i >= 0; i--)
                if (!HomeRepair.ByPerson(world, broken[i]) && nowMs >= broken[i].UntilMs && PayRepair(world, household, broken[i])) // #427: quem tem uma pessoa para consertar (o morador que sabe, o ofício chamado) não espera o prazo
                {
                    if (broken[i].Piece is null) Notice(world, household, nowMs, "fixed", broken[i].Object, broken[i].Cost);
                    else FurnitureWear.Fixed(world, household, house, broken[i], nowMs); // #424: o móvel quebrado pelo uso: o desgaste volta ao do dado
                    broken.RemoveAt(i);
                    changed = true;
                }

        if (house.Broken is { Count: 0 }) house.Broken = null;
        foreach (var s in rules.Storage)
        {
            if (!Works(world, s, household, house, pieces)) continue;
            if (s.MeterPerHour > 0 && s.Power is { } power && world.Careers is { Bills.Count: > 0 } books && CareerWork.CatalogOf(world) is { } careers)
                foreach (var bill in books.Bills)
                    if (bill.Household == household.Id.Value && careers.FindBill(bill.Bill) is { } def && def.Blocks.Contains(power)) { bill.Usage += s.MeterPerHour; world.CareersChanged(); }
        }

        if (changed) { world.FoodChanged(); Restorage(world, household.Id.Value, nowMs); }
    }

    /// <summary>#299: quanto custa o conserto da peça <paramref name="obj"/> quebrada da casa, ou nulo se ela não está quebrada (a falta que pede uma nova, <see cref="FurnitureLack"/>).</summary>
    public static long? RepairCostOf(WorldState world, long household, string obj)
    {
        if (world.Food?.Of(household)?.Broken is not { } broken) return null;
        foreach (var b in broken) if (b.Object == obj) return b.Cost;
        return null;
    }

    /// <summary>#299: a peça quebrada saiu de casa (descartada pelo jogador ou trocada por uma nova pelo plano): o técnico não vem mais, nada se paga, e a comida volta para a peça que ficou. Falso se ela não estava quebrada.</summary>
    public static bool Retired(WorldState world, long household, string obj, long nowMs)
    {
        if (world.Food?.Of(household) is not { Broken: { } broken } house || broken.RemoveAll(b => b.Object == obj) == 0) return false;
        if (broken.Count == 0) house.Broken = null;
        world.FoodChanged();
        Restorage(world, household, nowMs);
        return true;
    }

    /// <summary>O conserto: a casa paga (as carteiras em ordem de id) ao caixa da loja que tem a peça à venda (sem ela, ao tesouro da cidade). Falso se não há com que pagar (espera).</summary>
    private static bool PayRepair(WorldState world, Household household, BrokenStorage b)
    {
        if (b.Cost <= 0) return true;
        var members = household.Members.OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>().Where(n => n is { IsAlive: true, Service: null }).ToList(); // #192: o criado não paga o conserto
        if (members.Sum(n => n.Wallet.Amount) < b.Cost) return false;
        long left = b.Cost;
        foreach (var n in members)
        {
            long take = Math.Min(left, n.Wallet.Amount);
            if (take > 0 && n.TryDebitWallet(new LivingWorld.Domain.Shared.Money(take)).IsSuccess) left -= take;
            if (left == 0) break;
        }

        CreditSeller(world, household, b.Object, b.Cost);
        return true;
    }

    /// <summary>#427: as moedas da peça vão ao caixa da loja que tem o objeto <paramref name="obj"/> à venda (sem ela, ao tesouro da cidade).</summary>
    internal static void CreditSeller(WorldState world, Household household, string obj, long coins)
    {
        if (coins <= 0) return;
        int? resource = world.ObjectCatalog?.Home?.Item(obj) is { } sale ? sale.Resource : null;
        var shop = resource is { } r ? world.Workplaces.OrderBy(w => w.Id.Value).FirstOrDefault(w => !w.Closed && w.Stock.ContainsKey(new ResourceType(r))) : null;
        if (shop is not null) shop.CreditTreasury(new LivingWorld.Domain.Shared.Money(coins));
        else if (world.FindCity(household.City) is { } city) city.CreditTreasury(new LivingWorld.Domain.Shared.Money(coins));
    }

    /// <summary>#427: uma pessoa consertou a peça <paramref name="b"/> (o morador que sabe, o ofício chamado): ela sai da lista, o móvel volta ao desgaste do dado e a casa é avisada com
    /// <paramref name="text"/> (quem consertou e quanto custou; <paramref name="coins"/> o que a casa pagou), e a comida volta para a geladeira consertada.</summary>
    internal static void Repaired(WorldState world, Household household, HouseFood house, BrokenStorage b, long coins, string text, long nowMs)
    {
        if (house.Broken is not { } broken || !broken.Remove(b)) return;
        if (broken.Count == 0) house.Broken = null;
        if (b.Piece is null) NoticeText(world, household, nowMs, "fixed", text, coins);
        else FurnitureWear.Fixed(world, household, house, b, nowMs, text, coins);
        world.FoodChanged();
        Restorage(world, household.Id.Value, nowMs);
    }

    private static void Notice(WorldState world, Household household, long nowMs, string kind, string obj, long coins)
    {
        if (Groceries.RulesOf(world)?.Texts?.GetValueOrDefault(kind) is not { } text || CareerWork.CatalogOf(world) is not { } careers) return;
        var who = household.Members.OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>().FirstOrDefault(n => n.IsAlive);
        if (who is null) return;
        string name = world.ObjectCatalog?.Find(obj)?.Name ?? obj;
        world.CareersLedger().Notify(nowMs, who.Id.Value, household.Id.Value, "food-" + kind,
            text.Replace("{who}", who.Name).Replace("{item}", name).Replace("{coins}", coins.ToString(System.Globalization.CultureInfo.InvariantCulture)), coins, null, careers.Rules.NoticeKeep);
        world.CareersChanged();
    }

    /// <summary>#427: o aviso <c>food-<paramref name="kind"/></c> com o texto já pronto (quem consertou a geladeira e quanto custou).</summary>
    private static void NoticeText(WorldState world, Household household, long nowMs, string kind, string text, long coins)
    {
        if (CareerWork.CatalogOf(world) is not { } careers || household.Members.OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>().FirstOrDefault(n => n.IsAlive) is not { } who) return;
        world.CareersLedger().Notify(nowMs, who.Id.Value, household.Id.Value, "food-" + kind, text, coins, null, careers.Rules.NoticeKeep);
        world.CareersChanged();
    }

    /// <summary>De hora em hora (no <c>NeedsDecaySystem</c>): abre a conta das casas, acerta o estoque que caiu por fora, confere a geladeira e, com alguém acordado em casa, o que ele vê
    /// estragado (abrindo a geladeira, o cheiro) vai ao lixo, a não ser que coma mesmo assim. Sem o bloco no catálogo, nada.</summary>
    public static void Hourly(WorldState world, long nowMs)
    {
        if (RulesOf(world) is not { } rules) return;
        if (rules.Nourishes) FoodNutrition.Hourly(world, rules, nowMs); // #505: a reserva da saciedade, o dia da dieta e o cansaço da dieta pobre
        foreach (var household in world.Households)
        {
            if (household.IsEmpty || household.Dwelling is not { } dwelling) continue;
            Npc? awake = null;
            bool alive = false;
            foreach (var m in household.Members)
            {
                if (world.FindNpc(m) is not { IsAlive: true } n) continue;
                alive = true;
                if (n.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep && PlayerGround.InsideBuilding(world, n) == dwelling.Value && (awake is null || n.Id.Value < awake.Id.Value)) awake = n;
            }

            if (!alive) continue;
            var house = Ensure(world, rules, household, nowMs);
            Appliances(world, rules, household, house, nowMs); // #298: a luz da geladeira, a quebra e o conserto
            FurnitureWear.Hourly(world, household, house, nowMs); // #424: a noite na cama gasta, a torneira quebrada pinga na conta
            Restorage(world, household.Id.Value, nowMs);
            foreach (var item in rules.Items) Reconcile(world, house, household, item, nowMs);
            if (awake is null) continue;
            foreach (var item in rules.Items)
            {
                long thrown = 0;
                bool keep = EatsAnyway(world, rules, awake, house, household, item.Resource, nowMs);
                foreach (var lot in house.Lots)
                    if (!keep && lot.Resource == item.Resource && LookOf(world, rules, awake, lot, WearAt(rules, house, lot, nowMs)) == Look.Refused)
                        thrown += Discard(world, house, household, lot);
                if (thrown == 0) continue;
                house.Lots.RemoveAll(l => l.Units <= 0);
                world.FoodChanged();
                Tell(world, rules, awake, nowMs, "threw", item.Name, thrown);
            }
        }
    }

    /// <summary>A despensa e a conta da comida da casa da pessoa, para o cliente; nula sem o bloco ou antes de a conta abrir.</summary>
    public static FoodView? ViewOf(WorldState world, Npc npc)
    {
        if (RulesOf(world) is not { } rules || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household || world.Food?.Of(hid.Value) is not { } house) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        var items = new List<FoodItemView>();
        foreach (var item in rules.Items)
        {
            long fresh = 0, passing = 0, spoiled = 0, frozen = 0;
            long? next = null;
            foreach (var (lot, units) in Present(house, household, item.Resource))
            {
                double wear = WearAt(rules, house, lot, now);
                if (PlaceOf(house, lot) == SpoilStorage.Freezer) frozen += units; // #298: o congelado (conta também como fresco)
                if (wear < rules.PassingAt) fresh += units;
                else if (wear < rules.SpoiledAt) passing += units;
                else spoiled += units;
                if (wear < rules.SpoiledAt)
                {
                    long at = now + (long)((rules.SpoiledAt - wear) * item.LifeIn(PlaceOf(house, lot), lot.Kind) * HourMs);
                    if (next is null || at < next) next = at;
                }
            }

            items.Add(new FoodItemView(item.Resource, item.Name, household.Stock.GetValueOrDefault(new ResourceType(item.Resource)), fresh, passing, spoiled, next, frozen));
        }

        return new FoodView(items, new FoodAccountView(house.SinceMs, house.Bought, house.BoughtCoins, house.Eaten, house.EatenMilli / 1000, house.Wasted, house.WastedMilli / 1000, house.Sick, house.Storage,
            house.BigRuns, house.TopUps, house.Freezer, house.Broken?.Select(b => b.Object).ToList(), house.Trip?.Npc, FurnitureWear.ViewOf(world, household, house),
            house.FairRuns, house.MealsOut, house.MealsOutCoins, house.Lunchboxes, house.LunchesBought), FoodNutrition.ViewOf(world, npc));
    }

    /// <summary>O aviso no livro da casa (o diário do jogador), com o texto do dado; sem texto, nada.</summary>
    private static void Tell(WorldState world, SpoilageRules rules, Npc npc, long now, string kind, string item, long units)
    {
        if (rules.Texts?.GetValueOrDefault(kind) is not { } text || CareerWork.CatalogOf(world) is not { } catalog) return;
        world.CareersLedger().Notify(now, npc.Id.Value, npc.Household?.Value ?? 0, "food-" + kind,
            text.Replace("{who}", npc.Name).Replace("{item}", item).Replace("{n}", units.ToString(System.Globalization.CultureInfo.InvariantCulture)), 0, null, catalog.Rules.NoticeKeep);
        world.CareersChanged();
    }
}
