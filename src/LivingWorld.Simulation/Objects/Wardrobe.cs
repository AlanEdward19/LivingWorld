using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>A roupa vestida como o cliente a desenha (#316): o tipo (casa, trabalho, dormir...), o nome e a cor do dado, a sujeira (0 limpa, 100 suja, passa disso) e a conservação (100 nova).</summary>
public sealed record OutfitView(string Kind, string Name, string? Color, int Dirt, int Condition);

/// <summary>#316 (ADR-0058): a roupa como estado. Cada pessoa tem um guarda-roupa (<see cref="WardrobeState"/>: peças de um tipo, com conservação e o tempo vestidas) e troca de roupa por um
/// motivo (acordar, o turno pelo código do cargo, deitar, o banho, o frio), pelo uso do guarda-roupa: a troca toma minutos como qualquer uso. A peça tirada volta ao guarda-roupa ou vai ao cesto;
/// lavar (a máquina, o tanque) leva o cesto da casa ao varal, que seca e devolve ao guarda-roupa; cada lavagem gasta a peça, a gasta se desfaz e a falta leva a comprar na loja do bairro (a moeda e o
/// estoque só mudam de mão). Tudo vem do dado (<see cref="ClothesRules"/>); a sujeira é preguiçosa (o tempo vestida e o relógio, na leitura): nada por tick. Sem o bloco <c>Clothes</c>, nada roda.</summary>
public static class Wardrobe
{
    private const long MinuteMs = 60_000L;

    public static ClothesRules? Rules(WorldState world) => HomeLife.Catalog(world)?.Clothes;

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;

    // ------------------------------------------------------------------------------------------------ leitura (preguiçosa)

    /// <summary>A sujeira da peça em <paramref name="nowMs"/>: horas vestida desde a lavagem ÷ <c>CleanHours</c> do tipo (1 = suja). A vestida soma a vez em curso.</summary>
    public static double Dirt(ClothesRules rules, WardrobeState state, Garment g, long nowMs)
    {
        double clean = (rules.Find(g.Kind)?.CleanHours ?? 12) * WorldMillis.PerHour;
        long worn = g.WornMs + (g.Id == state.Worn && state.WornSinceMs >= 0 ? Math.Max(0, nowMs - state.WornSinceMs) : 0);
        return worn / clean;
    }

    private static bool Available(Garment g, long nowMs) => g.Place == GarmentPlace.Closet || g.Place == GarmentPlace.Drying && g.ReadyMs <= nowMs;

    private static bool Fits(ClothesRules rules, Garment g, int age) => age >= rules.AdultAgeYears || age - g.BoughtAgeYears < rules.OutgrowYears;

    private static bool Usable(ClothesRules rules, Garment g, int age) => g.Condition >= rules.WornOutBelow && Fits(rules, g, age);

    /// <summary>A peça do tipo <paramref name="kind"/> que a pessoa veste agora: das guardadas e limpas, a que já foi vestida e ainda não vai ao cesto (como quem veste de novo o pijama de ontem), senão a mais limpa.</summary>
    private static Garment? Pick(ClothesRules rules, WardrobeState state, string kind, long nowMs, int age)
    {
        Garment? reuse = null, fresh = null;
        double reuseDirt = -1, freshDirt = double.MaxValue;
        foreach (var g in state.Items)
        {
            if (g.Kind != kind || !Available(g, nowMs) || !Usable(rules, g, age)) continue;
            double d = Dirt(rules, state, g, nowMs);
            if (d >= 1) continue;
            if (d > 0 && d < rules.HamperAt && d > reuseDirt) { reuse = g; reuseDirt = d; }
            if (d < freshDirt) { fresh = g; freshDirt = d; }
        }

        return reuse ?? fresh;
    }

    /// <summary>O que vestir para <paramref name="want"/>: uma peça dele ou, faltando, do que o dado manda no lugar (<c>fallback</c>), na ordem.</summary>
    private static Garment? Choice(ClothesRules rules, WardrobeState state, string want, long nowMs, int age)
    {
        if (Pick(rules, state, want, nowMs, age) is { } g) return g;
        if (rules.Fallback is { } fb && fb.TryGetValue(want, out var others))
            foreach (var other in others)
                if (Pick(rules, state, other, nowMs, age) is { } alt) return alt;
        return null;
    }

    /// <summary>O tipo de roupa do cargo (o código do cargo no dado; sem ele, o de trabalho).</summary>
    private static string WorkKind(WorldState world, Npc npc, ClothesRules rules) =>
        world.Careers?.JobOf(npc.Id.Value) is { } job && rules.Moments.Careers is { } map && map.TryGetValue(job.Career, out var kind) ? kind : rules.Moments.Work;

    /// <summary>No turno agora (fora, no empregador, ou no posto do bairro).</summary>
    private static bool AtWork(WorldState world, Npc npc, long nowMs) =>
        CareerWork.IsAway(world, npc) || world.Careers?.JobOf(npc.Id.Value) is { ArriveMs: > 0, ReturnMs: 0 } onSite && onSite.WorkEndMs > nowMs;

    /// <summary>O motivo de agora (#316): dormindo ou na hora de deitar, o pijama; no turno e nos <c>shiftLeadMin</c> antes de sair, a roupa do cargo; com frio, o agasalho; senão a de casa.</summary>
    public static string Wanted(WorldState world, Npc npc, ClothesRules rules, long nowMs)
    {
        var m = rules.Moments;
        if (npc.CurrentAction == ActionType.Sleep) return m.Sleep;
        if (AtWork(world, npc, nowMs)) return WorkKind(world, npc, rules);
        if (HomePlan.NextCommitment(world, npc, nowMs) is { } next && next.Leave - nowMs <= m.ShiftLeadMin * MinuteMs) return WorkKind(world, npc, rules);
        if (Rhythm.WantsBed(world, npc, nowMs) || RestedWake.StaysInBed(world, npc, nowMs)) return m.Sleep;
        if (m.Cold is { } cold && Cold(world, npc, m.ColdBelowC + (npc.Wardrobe?.WornGarment?.Kind == cold ? m.ColdMarginC : 0))) return cold; // quem já pôs o agasalho só o tira quando esquenta de fato
        return m.Home;
    }

    private static bool Cold(WorldState world, Npc npc, double below)
    {
        if (world.Weather is null || WeatherNow.RowAt(world, npc.CurrentLocation) is not { } row) return false;
        return WeatherNow.ApparentC(WeatherNow.TemperatureAt(world, npc.CurrentLocation, world.CurrentDate.TotalHours), row) < below;
    }

    /// <summary>A pessoa quer trocar de roupa agora (e tem o que vestir)? O motivo mudou, a roupa vestida sujou e há outra limpa, ou saiu do banho.</summary>
    public static bool NeedsChange(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { } state) return false;
        string want = Wanted(world, npc, rules, nowMs);
        var worn = state.WornGarment;
        if (!state.Fresh && worn is not null && worn.Kind == want && Dirt(rules, state, worn, nowMs) < 1) return false;
        int age = npc.AgeYears(world.CurrentDate);
        if (Choice(rules, state, want, nowMs, age) is not { } choice) return false;
        if (worn is null || state.Fresh) return true;
        double dirt = Dirt(rules, state, worn, nowMs);
        if (worn.Kind == want || choice.Kind == worn.Kind) return dirt >= 1; // o que serve já está no corpo: só troca se sujou
        if (choice.Kind != want && rules.Fallback?.GetValueOrDefault(want)?.Contains(worn.Kind) == true) return dirt >= 1; // já veste um substituto aceito e a peça certa não voltou: não troca um substituto por outro
        return true;
    }

    // ------------------------------------------------------------------------------------------------ partida

    /// <summary>Dá à pessoa o guarda-roupa de partida (o <c>keep</c> de cada tipo, conservação e uso sorteados pelo RNG do mundo; parte já no cesto) e a veste com a roupa de casa (ou o pijama, dormindo). Idempotente.</summary>
    public static void Seed(WorldState world, Npc npc)
    {
        if (npc.Wardrobe is not null || Rules(world) is not { } rules) return;
        long now = world.CurrentDate.TotalMilliseconds;
        int age = npc.AgeYears(world.CurrentDate);
        double lo = rules.StartCondition is { Count: 2 } sc ? sc[0] : 100, hi = rules.StartCondition is { Count: 2 } sc2 ? sc2[1] : 100;
        var items = new List<Garment>();
        int id = 0;
        foreach (var kind in rules.Kinds)
        {
            if (kind.Issued) continue; // o uniforme vem do empregador
            for (int i = 0; i < kind.Keep; i++)
            {
                var rng = world.Rng.OneShot($"clothes-{npc.Id.Value}-{kind.Id}-{i}");
                double condition = Math.Round(lo + (hi - lo) * rng.NextDouble(), 1);
                bool dirty = rng.NextDouble() < 0.25; // a casa começa com roupa no cesto, não toda lavada no mesmo dia
                long wornMs = (long)((dirty ? 1.0 : rng.NextDouble() * rules.HamperAt) * kind.CleanHours * WorldMillis.PerHour);
                items.Add(new Garment(id++, kind.Id, condition, wornMs, dirty ? GarmentPlace.Hamper : GarmentPlace.Closet, BoughtAgeYears: age));
            }
        }

        var state = new WardrobeState(items, -1, -1, id);
        string want = npc.CurrentAction == ActionType.Sleep ? rules.Moments.Sleep : rules.Moments.Home;
        if (Choice(rules, state, want, now, age) is { } first) state = PutOn(state, first, now);
        npc.SetWardrobe(state);
    }

    private static WardrobeState PutOn(WardrobeState state, Garment g, long nowMs)
    {
        var items = state.Items.ToList();
        int at = items.FindIndex(x => x.Id == g.Id);
        items[at] = g with { Place = GarmentPlace.Worn, ReadyMs = 0 };
        return state with { Items = items, Worn = g.Id, WornSinceMs = nowMs, Fresh = false };
    }

    // ------------------------------------------------------------------------------------------------ trocar de roupa (o uso do guarda-roupa)

    /// <summary>A peça da casa com o uso de trocar de roupa (o guarda-roupa), no lugar; -1 se a casa não tem.</summary>
    private static int DressPiece(WorldState world, ClothesRules rules, LivingWorld.Domain.Cities.Buildings.Building home)
    {
        if (world.ObjectCatalog is not { } catalog) return -1;
        var pieces = HomeFurniture.Of(home, catalog);
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Spot is not null && catalog.Find(pieces[i].Id)?.Uses is { } uses && uses.Any(u => u.Id == rules.DressUse)) return i;
        return -1;
    }

    /// <summary>Em casa, com motivo para trocar de roupa e o que vestir, a pessoa vai ao guarda-roupa (o uso do dado). <paramref name="queue"/> põe no fim da fila. Devolve o nome do uso, ou nulo.</summary>
    public static string? TryDress(WorldState world, TickContext ctx, Npc npc, long nowMs, bool queue = false)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is null || HomeLife.HomeOf(world, npc) is not { } home || !CriticalNeeds.AtHomeNow(world, npc) || CareerWork.IsAway(world, npc)) return null;
        if (!NeedsChange(world, npc, nowMs)) return null;
        int piece = DressPiece(world, rules, home);
        if (piece < 0) return null;
        var started = queue ? ObjectUsage.Enqueue(world, ctx, npc, home.Id.Value, piece, rules.DressUse) : ObjectUsage.Begin(world, ctx, npc, home.Id.Value, piece, rules.DressUse);
        if (!started.IsSuccess) return null;
        if (!queue && npc.BodyTask is { Action: ObjectUsage.Action } task) npc.SetBodyTask(task with { Auto = true }); // por vontade dela: a campainha, a conversa e o comando do jogador a interrompem (ela tenta de novo depois)
        return world.ObjectCatalog!.Find(HomeFurniture.Of(home, world.ObjectCatalog).ElementAt(piece).Id)?.Uses?.FirstOrDefault(u => u.Id == rules.DressUse)?.Name ?? rules.DressUse;
    }

    /// <summary>O fim natural de um uso (<c>ObjectUsage</c>): trocar de roupa veste a peça do motivo de agora; lavar leva o cesto ao varal; depois do banho (<c>freshAfter</c>) a pessoa quer uma peça limpa e a troca entra
    /// na frente da fila de quem decide sozinho.</summary>
    public static void OnUseDone(WorldState world, TickContext ctx, Npc npc, string useId, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is null) return;
        if (useId == rules.DressUse) { Dress(world, npc, rules, nowMs); return; }
        if (rules.Laundry.Loads.TryGetValue(useId, out int load)) { Wash(world, npc, rules, load, nowMs); return; }
        if (rules.Moments.FreshAfter is { } after && after.Contains(useId))
        {
            npc.SetWardrobe(npc.Wardrobe with { Fresh = true });
            if ((npc.ControllerId is null || CriticalNeeds.FreeBody(world, npc)) && HomeLife.HomeOf(world, npc) is { } home && DressPiece(world, rules, home) is var piece and >= 0
                && npc.UseQueue is not { Count: >= Npc.MaxUseQueue } && ObjectUsage.Resolve(world, home.Id.Value, piece, rules.DressUse).IsSuccess)
                npc.SetUseQueue([new QueuedUse(home.Id.Value, piece, rules.DressUse), .. npc.UseQueue ?? []]); // saiu do banho: veste-se antes do que vinha na fila (a cama, o turno)
        }
    }

    /// <summary>Veste a peça do motivo de agora: a que estava no corpo volta ao guarda-roupa (ou ao cesto, se já passou de <c>hamperAt</c>, ou depois do banho); a criança deixa o que não serve mais; o empregador dá o uniforme a quem não tem.</summary>
    public static void Dress(WorldState world, Npc npc, ClothesRules rules, long nowMs, string? wanted = null)
    {
        if (npc.Wardrobe is not { } state) return;
        int age = npc.AgeYears(world.CurrentDate);
        string want = wanted ?? Wanted(world, npc, rules, nowMs);
        state = Issue(world, npc, rules, state, want, nowMs);
        var items = state.Items.ToList();
        // a criança cresceu: o que não serve sai do guarda-roupa (menos o que está no corpo, que sai na troca)
        int outgrown = items.RemoveAll(g => g.Id != state.Worn && !Fits(rules, g, age) && g.Place != GarmentPlace.Worn);
        if (outgrown > 0) Say(world, npc, rules, nowMs, "outgrown", npc.GivenName, null);
        state = state with { Items = items };
        if (Choice(rules, state, want, nowMs, age) is not { } choice) { npc.SetWardrobe(state with { Fresh = false }); return; } // nada para vestir: fica com o que tem
        if (state.WornGarment is { } worn)
        {
            double dirt = Dirt(rules, state, worn, nowMs);
            long wornMs = worn.WornMs + Math.Max(0, nowMs - state.WornSinceMs);
            int at = items.FindIndex(g => g.Id == worn.Id);
            items[at] = worn with { WornMs = wornMs, Place = dirt >= rules.HamperAt || state.Fresh && dirt > 0.25 ? GarmentPlace.Hamper : GarmentPlace.Closet };
            if (!Fits(rules, worn, age)) items.RemoveAt(at);
        }

        state = PutOn(state with { Items = items, Worn = -1, WornSinceMs = -1 }, choice, nowMs);
        npc.SetWardrobe(state);
        Sweat(world, npc, nowMs);
    }

    /// <summary>O uniforme (tipo <c>issued</c>) do cargo que a pessoa ainda não tem: o empregador o dá (o <c>keep</c> do tipo), sem passar pela loja.</summary>
    private static WardrobeState Issue(WorldState world, Npc npc, ClothesRules rules, WardrobeState state, string want, long nowMs)
    {
        if (rules.Find(want) is not { Issued: true, Keep: > 0 } kind || world.Careers?.JobOf(npc.Id.Value) is null || state.Items.Any(g => g.Kind == want)) return state;
        var items = state.Items.ToList();
        int id = state.NextId, age = npc.AgeYears(world.CurrentDate);
        for (int i = 0; i < kind.Keep; i++) items.Add(new Garment(id++, kind.Id, 100, 0, GarmentPlace.Closet, BoughtMs: nowMs, BoughtAgeYears: age));
        Say(world, npc, rules, nowMs, "issued", npc.GivenName, kind.Name);
        return state with { Items = items, NextId = id };
    }

    /// <summary>A partida para o turno com a roupa errada (a antecipação ocupou o tempo todo): a pessoa se troca às pressas antes de sair, sem o tempo do uso. Conta no livro como pressa.</summary>
    public static void Hurry(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { } state || !CriticalNeeds.AtHomeNow(world, npc)) return;
        string work = WorkKind(world, npc, rules);
        if (state.WornGarment is { } worn && (worn.Kind == work || rules.Fallback?.GetValueOrDefault(work)?.Contains(worn.Kind) == true && Pick(rules, state, work, nowMs, npc.AgeYears(world.CurrentDate)) is null)) return;
        if (Choice(rules, state, work, nowMs, npc.AgeYears(world.CurrentDate)) is null) return;
        var before = state.Worn;
        Dress(world, npc, rules, nowMs, work);
        if (npc.Wardrobe!.Worn != before) Say(world, npc, rules, nowMs, "hurried", npc.GivenName, null);
    }

    // ------------------------------------------------------------------------------------------------ lavar e secar

    /// <summary>Quantas peças estão no cesto da casa da pessoa (todos os moradores).</summary>
    public static int HamperCount(WorldState world, Npc npc)
    {
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return 0;
        int n = 0;
        foreach (var member in household.Members)
            if (world.FindNpc(member) is { IsAlive: true, Wardrobe: { } w })
                foreach (var g in w.Items)
                    if (g.Place == GarmentPlace.Hamper) n++;
        return n;
    }

    /// <summary>Lava até <paramref name="load"/> peças do cesto da casa (de todos os moradores, pela ordem do id): cada uma perde conservação; a gasta se desfaz, as outras vão ao varal e voltam ao guarda-roupa secas.</summary>
    private static void Wash(WorldState world, Npc npc, ClothesRules rules, int load, long nowMs)
    {
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return;
        bool rain = WeatherNow.RowAt(world, npc.CurrentLocation) is { Kind: Precipitation.Rain };
        long ready = nowMs + (long)(rules.Laundry.DryHours * (rain ? rules.Laundry.RainFactor : 1) * WorldMillis.PerHour);
        var rng = world.Rng.OneShot($"wash-{npc.Id.Value}-{nowMs}");
        int washed = 0;
        foreach (var member in household.Members.OrderBy(m => m.Value))
        {
            if (washed >= load || world.FindNpc(member) is not { IsAlive: true, Wardrobe: { } w } owner) continue;
            var items = w.Items.ToList();
            bool changed = false;
            for (int i = 0; i < items.Count && washed < load; i++)
            {
                if (items[i].Place != GarmentPlace.Hamper) continue;
                washed++;
                changed = true;
                double condition = Math.Round(items[i].Condition - rules.Laundry.WearPerWash * (0.75 + 0.5 * rng.NextDouble()), 1);
                if (condition < rules.WornOutBelow)
                {
                    Say(world, owner, rules, nowMs, "wornOut", owner.GivenName, rules.Find(items[i].Kind)?.Name ?? items[i].Kind);
                    items.RemoveAt(i--);
                    continue;
                }

                items[i] = items[i] with { Condition = condition, WornMs = 0, Place = GarmentPlace.Drying, ReadyMs = ready };
            }

            if (changed) owner.SetWardrobe(w with { Items = items });
        }

        if (washed > 0) Say(world, npc, rules, nowMs, "washed", npc.GivenName, washed.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    // ------------------------------------------------------------------------------------------------ comprar

    /// <summary>A peça que falta: para a pessoa ou para uma criança da casa, o primeiro tipo (comprável) com menos peças usáveis que o <c>keep</c>.</summary>
    private static (Npc For, ClothesKind Kind)? Missing(WorldState world, Npc npc, ClothesRules rules, ClothesShop shop)
    {
        IEnumerable<Npc> people = [npc];
        if (npc.Household is { } hid && world.FindHousehold(hid) is { } household)
            people = people.Concat(household.Members.OrderBy(m => m.Value).Select(m => world.FindNpc(m)).OfType<Npc>().Where(c => c.IsAlive && c.Id != npc.Id && c.AgeYears(world.CurrentDate) < shop.MinAgeYears));
        foreach (var person in people)
        {
            if (person.Wardrobe is not { } w) continue;
            int age = person.AgeYears(world.CurrentDate);
            foreach (var kind in rules.Kinds)
            {
                if (kind.Issued || kind.Keep <= 0) continue;
                int have = 0;
                foreach (var g in w.Items)
                    if (g.Kind == kind.Id && Usable(rules, g, age)) have++;
                if (have < kind.Keep) return (person, kind);
            }
        }

        return null;
    }

    /// <summary>A loja do bairro aberta que tem a roupa no estoque (a primeira pelo id), ou nula.</summary>
    private static Workplace? Store(WorldState world, ClothesShop shop, long nowMs)
    {
        var resource = new ResourceType(shop.Resource);
        foreach (var w in world.Workplaces.OrderBy(w => w.Id.Value))
        {
            if (w.Closed || w.LocationType.Id != shop.LocationType || w.Stock.GetValueOrDefault(resource) < 1) continue;
            if (CareerWork.CatalogOf(world) is { } careers && !CareerWork.PlaceIsOpen(world, careers, shop.LocationType, nowMs)) continue;
            return w;
        }

        return null;
    }

    /// <summary>A roupa que gastou (ou a criança que cresceu) leva a comprar: em casa, adulto, com dinheiro acima da reserva e a loja aberta com estoque, a pessoa compra uma peça do tipo que falta (uma por dia),
    /// pagando ao caixa da loja (a moeda e o estoque só mudam de mão). Verdadeiro se comprou.</summary>
    public static bool Shop(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { Shop: { } shop } rules || npc.Wardrobe is not { } mine || npc.AgeYears(world.CurrentDate) < shop.MinAgeYears || !CriticalNeeds.AtHomeNow(world, npc)) return false;
        long day = nowMs / DayMs(world);
        if (mine.LastBuyDay == day || Missing(world, npc, rules, shop) is not { } missing || Store(world, shop, nowMs) is not { } store) return false;
        var (person, kind) = missing;
        long reserve = HomePlan.Of(world)?.Goals is { } goals ? HomePlan.ReserveOf(world, npc, goals, nowMs) : shop.Reserve;
        var resource = new ResourceType(shop.Resource);
        long price = store.Prices.TryGetValue(resource, out long listed) && listed > 0 ? listed : shop.Price; // o preço da loja; sem ele, o do dado
        if (npc.Wallet.Amount < price + reserve || !npc.TryDebitWallet(new Money(price)).IsSuccess) return false;
        store.CreditTreasury(new Money(price));
        store.Withdraw(resource, 1);
        world.RecordTrade(store.Id, resource, day, 1, price);
        var w = person.Wardrobe!;
        person.SetWardrobe(w with { Items = [.. w.Items, new Garment(w.NextId, kind.Id, 100, 0, GarmentPlace.Closet, BoughtMs: nowMs, BoughtAgeYears: person.AgeYears(world.CurrentDate))], NextId = w.NextId + 1 });
        npc.SetWardrobe(npc.Wardrobe! with { LastBuyDay = day });
        if (person == npc) Say(world, npc, rules, nowMs, "bought", npc.GivenName, kind.Name);
        else Say(world, npc, rules, nowMs, "boughtFor", npc.GivenName, kind.Name, person.GivenName);
        return true;
    }

    // ------------------------------------------------------------------------------------------------ despertar

    /// <summary>Quando olhar de novo por causa da roupa: a abertura da janela da roupa do cargo antes do turno e, em casa e acordada com motivo de troca, daqui a <c>retryMin</c> (o guarda-roupa estava ocupado).
    /// <c>long.MaxValue</c>: nada.</summary>
    public static long NextWakeMs(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is null || npc.CurrentAction == ActionType.Sleep) return long.MaxValue;
        long next = long.MaxValue;
        if (HomePlan.NextCommitment(world, npc, nowMs) is { } c && c.Leave - rules.Moments.ShiftLeadMin * MinuteMs is var open && open > nowMs) next = open;
        if (!ObjectUsage.Active(npc) && !CareerWork.IsAway(world, npc) && CriticalNeeds.AtHomeNow(world, npc) && HomeLife.HomeOf(world, npc) is { } home && DressPiece(world, rules, home) >= 0 && NeedsChange(world, npc, nowMs))
            next = Math.Min(next, nowMs + rules.RetryMin * MinuteMs);
        return next;
    }

    // ------------------------------------------------------------------------------------------------ consumidores

    /// <summary>A roupa vestida suja: a higiene cai <c>dirtyHygieneFactor</c> vezes mais rápido (a taxa da pessoa, refeita na troca e de hora em hora).</summary>
    public static void Sweat(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { Effects.HygieneNeed: { } need } rules || npc.Wardrobe is not { } state || npc.ExtraNeeds is not { } extra || !extra.TryGetValue(need, out var lazy)
            || HomeLife.Catalog(world)?.Find(need) is not { } def) return;
        bool dirty = state.WornGarment is { } worn && Dirt(rules, state, worn, nowMs) >= 1;
        double rate = HomeLife.BaseRate(npc, def) * (dirty ? rules.Effects.DirtyHygieneFactor : 1);
        if (Math.Abs(rate - lazy.DecayRatePerHour) > 1e-9) npc.SetExtraNeed(need, lazy.WithDecayRateAtMs(rate, nowMs));
    }

    /// <summary>O peso da roupa no laço de quem conversa com a pessoa (soma: suja, surrada); 0 sem roupa.</summary>
    public static double BondPenalty(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { WornGarment: { } worn } state) return 0;
        double sum = 0;
        if (Dirt(rules, state, worn, nowMs) >= 1) sum += rules.Effects.DirtyBond;
        if (worn.Condition < rules.Effects.ShabbyBelow) sum += rules.Effects.ShabbyBond;
        return sum;
    }

    /// <summary>O quanto a roupa pesa na chance da entrevista de emprego (1 = nada; a suja e a surrada tiram).</summary>
    public static double InterviewFactor(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { WornGarment: { } worn } state) return 1;
        double f = 1;
        if (Dirt(rules, state, worn, nowMs) >= 1) f *= 1 - rules.Effects.DirtyInterview;
        if (worn.Condition < rules.Effects.ShabbyBelow) f *= 1 - rules.Effects.ShabbyInterview;
        return f;
    }

    /// <summary>A medida da roupa vestida para o humor (<c>dirt</c>: 0 limpa, 100 suja; <c>condition</c>: conservação); nula sem roupa vestida.</summary>
    public static double? Measure(WorldState world, Npc npc, string what, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { WornGarment: { } worn } state) return null;
        return what == "dirt" ? Dirt(rules, state, worn, nowMs) * 100 : worn.Condition;
    }

    /// <summary>A roupa vestida para o cliente (interior), ou nula.</summary>
    public static OutfitView? View(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { WornGarment: { } worn } state) return null;
        var kind = rules.Find(worn.Kind);
        return new OutfitView(worn.Kind, kind?.Name ?? worn.Kind, kind?.Color, (int)Math.Round(Math.Min(999, Dirt(rules, state, worn, nowMs) * 100)), (int)Math.Round(worn.Condition));
    }

    private static void Say(WorldState world, Npc npc, ClothesRules rules, long nowMs, string key, string who, string? item, string? whom = null)
    {
        if (rules.Texts?.GetValueOrDefault(key) is not { } text) return;
        HomePlan.Note(world, npc, nowMs, text.Replace("{who}", who).Replace("{item}", item ?? "").Replace("{whom}", whom ?? ""));
    }
}
