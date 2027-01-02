using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#298 (e #328, AD-279): as compras da casa. A despensa de partida dura poucos dias; a casa vê a lista (o que falta para a meta, o que cabe na geladeira e no freezer) e alguém vai ao
/// mercado fora do mapa (a grande da semana, a rápida do fresco), paga do bolso ao caixa e guarda certo (o congelado no freezer). O fornecedor repõe as lojas pelo dado, toda casa tem conta de
/// luz e quem tem idade recebe a aposentadoria. O jogador ordena "ir ao mercado" e "ir ao posto" pelo mesmo caminho. Antes: em 14 dias ninguém comprava comida (bought = 0 nas três sementes).</summary>
public class Groceries298Tests
{
    private static readonly ResourceType Food = new(1), Water = new(2), Basic = new(4), Clothes = new(47), Medicine = new(60);

    private sealed record Measure(WorldState World, Dictionary<long, long> EmptyTicks, long MinFood, long MinClothes, long MinMedicine, long Till0, long Stock0, HashSet<long> Pensioned, double MinHunger, int TillRose, int TillFell);

    private static Action<JsonObject> NoFreezer => root =>
    {
        var catalog = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        var spoilage = catalog["Spoilage"]!.DeepClone();
        var storage = spoilage["storage"]!.AsArray();
        for (int i = storage.Count - 1; i >= 0; i--) if ((string)storage[i]!["kind"]! == "freezer") storage.RemoveAt(i);
        root["Spoilage"] = spoilage;
        var wear = catalog["Wear"]!.DeepClone(); // #428: o freezer gasta pelas horas gelando; sem a guarda dele, o desgaste dele sai junto
        var items = wear["items"]!.AsArray();
        foreach (var item in items.Where(i => (string)i!["object"]! == "freezer").ToList()) items.Remove(item);
        root["Wear"] = wear;
    };

    /// <summary>O mundo da base: sem o bloco de compras (sem lista, sem torneira, sem fornecedor), só a despensa pequena de partida.</summary>
    private static Action<JsonObject> NoShopping => root => root["Shopping"] = JsonNode.Parse("""{"supply": []}""");

    /// <summary>#355: sem o aluguel do #263 (<c>Tenancies</c>), o mundo em que a cadência foi medida. A casa de Helena paga 280 no começo do mês e fica com a carteira junto da reserva
    /// das contas: a ida traz 2 a 6 unidades e ela volta ao mercado no dia seguinte (semente 11: 7 idas em 14 dias, sem o aluguel 6). O aperto de quem paga aluguel é de verdade; o que este teste mede é a
    /// cadência da casa que tem como comprar, e o aluguel é medido em <c>CareerGaps263Tests</c>.</summary>
    private static Action<JsonObject> NoRent => root => root.Remove("Tenancies");

    private static Measure Run(ulong seed, int days, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var world = run.World;
        var market = world.Workplaces.OrderBy(w => w.Id.Value).First();
        var shops = world.Workplaces.Where(w => w.Id == market.Id || Fashion.Rules(world)?.StoreOf(w.LocationType.Id) is not null).ToList(); // #1534: a roupa que o mercado vendia agora sai também da loja de roupa
        long till0 = shops.Sum(s => s.Treasury.Amount), stock0 = market.Stock.GetValueOrDefault(Food);
        var empty = world.Households.ToDictionary(h => h.Id.Value, _ => 0L);
        long minFood = long.MaxValue, minClothes = long.MaxValue, minMedicine = long.MaxValue;
        var pensioned = new HashSet<long>();
        long seen = -1, till = till0;
        int rose = 0, fell = 0;
        double minHunger = 100;
        Live(run, days, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            foreach (var n in w.Npcs)
                if (n.IsAlive && n.Household is not null) minHunger = Math.Min(minHunger, HomeLife.Value(w, n, "hunger", now) ?? 100);
            if (w.Careers is { Notices.Count: > 0 } books && books.Notices[^1].Id > seen)
            {
                foreach (var n in books.Notices) if (n.Id > seen && n.Kind == "pension") pensioned.Add(n.Npc);
                seen = books.Notices[^1].Id;
            }

            foreach (var h in w.Households) // #360: o arroz e feijão do aperto (o básico seco) também é comida em casa
                if (h.Members.Any(m => w.FindNpc(m) is { IsAlive: true }) && h.Stock.GetValueOrDefault(Food) + h.Stock.GetValueOrDefault(new ResourceType(3)) + h.Stock.GetValueOrDefault(Basic) == 0) empty[h.Id.Value]++;
            long tills = shops.Sum(s => s.Treasury.Amount);
            if (tills > till) rose++;
            else if (tills < till) fell++;
            till = tills;
            minFood = Math.Min(minFood, market.Stock.GetValueOrDefault(Food));
            minClothes = Math.Min(minClothes, market.Stock.GetValueOrDefault(Clothes));
            minMedicine = Math.Min(minMedicine, market.Stock.GetValueOrDefault(Medicine));
        });
        return new Measure(world, empty, minFood, minClothes, minMedicine, till0, stock0, pensioned, minHunger, rose, fell);
    }

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void In_fourteen_days_every_house_shops_one_to_three_times_a_week_and_never_runs_out_of_food(ulong seed)
    {
        var m = Run(seed, 14, NoRent);
        var world = m.World;
        foreach (var h in world.Households)
        {
            var account = world.Food!.Of(h.Id.Value)!;
            long runs = account.BigRuns + account.TopUps + account.Deliveries;
            Assert.InRange(runs, 2L, 6L); // de 1 a 3 idas por semana (a #328)
            Assert.True(account.BigRuns >= 1, $"casa {h.Id.Value}: nenhuma compra grande");
            Assert.True(account.Bought > 0 && account.BoughtCoins >= account.Bought, $"casa {h.Id.Value}: a conta não mostra o gasto com comida");
            Assert.Equal(0, m.EmptyTicks[h.Id.Value]); // ninguém fica sem comida em casa
            Assert.True(h.Stock.GetValueOrDefault(Water) > 0);
        }

        var market = world.Workplaces.OrderBy(w => w.Id.Value).First();
        Assert.True(m.TillRose >= 14 && m.TillFell > 0, $"caixa: de {m.Till0} a {market.Treasury.Amount}, subiu {m.TillRose} vezes, desceu {m.TillFell}"); // as vendas de todo dia e a entrega do fornecedor passam pelo caixa (o saldo final pode coincidir com o do começo)
        Assert.True(m.MinFood > 0);
        Assert.True(m.MinHunger > 5, $"fome mínima {m.MinHunger:F0}"); // com comida em casa ninguém chega à fome zero
        // a conta de luz chega a toda casa, a da Dona Lúcia também (sem emprego), e a aposentadoria dela cai do tesouro
        var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        Assert.True(world.Careers!.BillOf(lucia.Household!.Value.Value, "luz") is { Paid: > 0 });
        Assert.Contains(lucia.Id.Value, m.Pensioned);
        Assert.True(lucia.Wallet.Amount > 0);
    }

    [Fact]
    public void Without_the_shopping_block_the_houses_go_hungry_and_run_out_of_water()
    {
        // a despensa curta sem a lista: a casa vive da ida à banca da vila quando a fome aperta (AD-148), e alguém chega à fome zero.
        // #325: a despensa curta é posta explicitamente (5 por pessoa em vez de 10). Com 10, a água acaba no dia 11 e a fome zero caía só nas últimas horas
        // dos 14 dias, à mercê de quando cada um belisca (com o bloco de privacidade das portas a mínima ficou em 1,4). Com 5, a falta chega antes e a fome
        // zero acontece com e sem privacidade, e também nas sementes 275 e 11.
        var m = Run(280, 14, root => { NoShopping(root); root["InitialPantryPerMember"] = 5; });
        Assert.True(m.MinHunger < 1, $"na base a fome mínima foi {m.MinHunger:F0}");
        Assert.Contains(m.World.Households, h => h.Stock.GetValueOrDefault(Water) == 0);
    }

    [Fact]
    public void The_freezer_cuts_the_waste_against_the_same_house_without_one()
    {
        long Wasted(Measure m) => m.World.Food!.Houses.Sum(h => h.Wasted);
        long Sick(Measure m) => m.World.Food!.Houses.Sum(h => h.Sick);
        ulong[] seeds = [275, 11, 280];
        // #420: o teste mede o freezer, então os dois braços vêm sem os tipos de comida (o desejo e a aversão da gestante dependem deles): com os tipos, a única
        // intoxicação de 3 casas × 14 dias muda de braço pela trajetória (280: 1 com freezer, 0 sem; sem os tipos, 0 e 1). Os tipos medidos à parte: 60 dias × 8 sementes,
        // intoxicações 3 → 3 e lixo 65 → 63 (Cravings420Tests.Measure_sixty_days_eight_seeds, AD-361).
        static Action<JsonObject> Plain(Action<JsonObject>? edit) => root =>
        {
            root["Spoilage"] = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Spoilage"]!.DeepClone();
            edit?.Invoke(root);
            Cravings420Tests.Before420(root);
            SandboxFixtures.WithoutMealsOut349(root); // #349: nem a marmita e a feira, que mexem no que sobra na geladeira (sem freezer, 4 perdidos em vez de 5)
            foreach (var store in root["Spoilage"]!["storage"]!.AsArray().ToList())
                if (edit is not null && (string)store!["kind"]! == "freezer") root["Spoilage"]!["storage"]!.AsArray().Remove(store);
        };
        var withRuns = seeds.Select(seed => Run(seed, 14, Plain(null))).ToList();
        var withoutRuns = seeds.Select(seed => Run(seed, 14, Plain(NoFreezer))).ToList();
        Assert.True(withRuns.All(m => m.World.Food!.Houses.All(h => h.Freezer)));
        Assert.True(withoutRuns.All(m => m.World.Food!.Houses.All(h => !h.Freezer)));
        var with = withRuns.Sum(Wasted);
        var without = withoutRuns.Sum(Wasted);
        // sem freezer o fresco da compra grande passa na geladeira: parte vai ao lixo, parte é comida passando (e alguém passa mal); com ele, quase nada
        Assert.True(without >= 5, $"sem freezer perdeu só {without}");
        Assert.True(with * 4 <= without, $"com freezer {with}, sem {without}");
        Assert.True(withRuns.Sum(Sick) <= withoutRuns.Sum(Sick), $"com freezer {withRuns.Sum(Sick)} intoxicações, sem {withoutRuns.Sum(Sick)}");
    }

    /// <summary>A loja começa quase vazia de comida, roupa e remédio; com o fornecedor ela nunca zera em 30 dias; sem ele, zera.</summary>
    [Fact]
    public void The_supplier_keeps_the_store_stocked_for_thirty_days_and_without_it_the_store_runs_dry()
    {
        static Action<JsonObject> Lean(bool supply) => root =>
        {
            var stock = root["Workplaces"]![0]!["Stock"]!.AsObject();
            stock["47"] = 2; stock["60"] = 3; // a comida fica como está (o mercado vende a semana de cinco casas no primeiro dia)
            if (!supply)
            {
                var block = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Shopping"]!.DeepClone().AsObject();
                block["supply"] = new JsonArray();
                root["Shopping"] = block;
            }
        };

        var fed = Run(275, 30, Lean(supply: true));
        Assert.True(fed.MinFood > 0 && fed.MinMedicine > 0 && fed.MinClothes > 0, $"comida {fed.MinFood}, roupa {fed.MinClothes}, remédio {fed.MinMedicine}");
        Assert.Equal(0, fed.EmptyTicks.Values.Sum());
        var dry = Run(275, 30, Lean(supply: false));
        Assert.True(dry.MinFood == 0 || dry.MinMedicine == 0 || dry.MinClothes == 0, $"sem fornecedor: comida {dry.MinFood}, roupa {dry.MinClothes}, remédio {dry.MinMedicine}");
    }

    /// <summary>Com a compra do mercado a casa junta mais devagar para a meta grande (a cama de 140); a estante de 20, desejada com a diversão baixa, esperava a cama e o desejo do dia se perdia
    /// (semente 11: o sorteio acertou num dos 5 dias de diversão baixa e a carteira de 298 não passava de reserva 178 + cama 140 + estante 20). Com <c>smallShare</c> a compra pequena sai do que passa da reserva.
    /// Por construção (#355): toda casa já guarda para a cama boa desde o primeiro dia, e a cama custa nesta medida mais do que qualquer casa junta em 14 dias. Antes a medida dependia de a casa 1 começar a
    /// guardar dias depois; com a revisão dos desejos na volta do turno (#263), Seu Joaquim e Seu Tomás compram a estante no dia 0, antes de guardar para meta nenhuma, e o controle deixava de isolar o
    /// <c>smallShare</c>. Agora a meta grande existe antes do desejo pequeno em todas as casas, e só o <c>smallShare</c> separa os dois braços.</summary>
    [Fact]
    public void A_small_wish_does_not_wait_for_the_big_saving_goal()
    {
        const long BigBed = 3000; // fora do alcance de qualquer carteira do sandbox em 14 dias: a meta grande segue guardada a medida inteira (#289: com menos desejo sem falta, o casal junta 1400 no dia 11)
        static bool Shelf(Action<JsonObject>? more)
        {
            var run = Couple(body: false, 7, 11, root =>
            {
                Wardrobe316Tests.NoClothes(root);
                var home = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-build.json")))!["Home"]!.DeepClone();
                home["items"]!.AsArray().Single(i => i!["object"]!.ToString() == "bed-deluxe")!["price"] = BigBed;
                root["Home"] = home;
                more?.Invoke(root);
            });
            var w = run.World;
            long day = w.CurrentDate.TotalMilliseconds / (w.Calendar.HoursPerDay * (long)WorldMillis.PerHour);
            var ledger = w.CareersLedger();
            foreach (var household in w.Npcs.Where(n => n.IsAlive && n.Household is not null).Select(n => n.Household!.Value.Value).Distinct())
                ledger.SetSaving(household, "better-bed", BigBed, day); // a casa já guarda para a cama boa antes de qualquer desejo pequeno
            w.CareersChanged();
            Live(run, 14, _ => { });
            Assert.All(w.Npcs.Where(n => n.IsAlive && n.Household is not null).Select(n => n.Household!.Value.Value).Distinct(), h => Assert.Equal("better-bed", ledger.SavingOf(h)?.Goal)); // a meta grande durou a medida inteira
            return w.Buildings.Any(b => HomeFurniture.Of(b, w.ObjectCatalog!).Any(p => p.Id == "bookshelf"));
        }

        Assert.True(Shelf(null));
        Assert.False(Shelf(root =>
        {
            var plan = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.DeepClone();
            plan["goals"]!["smallShare"] = 0;
            root["DayPlan"] = plan;
        }));
    }

    [Fact]
    public void A_trip_in_progress_survives_the_snapshot_byte_for_byte()
    {
        var run = Couple(body: false, 7, 275);
        var world = run.World;
        for (int i = 0; i < 20000 && world.Food is not { Out: > 0 }; i++) run.Host.Cycle(run.Service);
        Assert.True(world.Food is { Out: > 0 }, "alguém saiu para o mercado");
        var loaded = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(1, loaded.Food!.Out);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(loaded));
    }

    /// <summary>Dona Lúcia de cama com gripe e a casa sem comida: não sai, pede a entrega do mercado (paga a lista e a taxa do dado) e a compra chega em casa horas depois.</summary>
    [Fact]
    public void Someone_in_bed_with_the_flu_and_no_food_at_home_orders_the_delivery()
    {
        var run = Couple(body: false, 10, 275);
        var world = run.World;
        var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        var home = world.FindHousehold(lucia.Household!.Value)!;
        for (int i = 0; i < 200 && world.Food?.Of(home.Id.Value) is null; i++) run.Host.Cycle(run.Service);
        long now = world.CurrentDate.TotalMilliseconds;
        Assert.True(BodySymptoms.Start(world, lucia, "ill-flu", now - 6 * WorldMillis.PerHour));
        foreach (var r in new[] { Food, new ResourceType(3) }) if (home.Stock.GetValueOrDefault(r) > 0) home.Withdraw(r, home.Stock[r]);
        world.Food!.Of(home.Id.Value)!.Lots.Clear();
        long wallet = lucia.Wallet.Amount;
        bool left = false;
        Until(run, () =>
        {
            left |= Groceries.IsAway(world, lucia);
            return world.Food!.Of(home.Id.Value)!.Deliveries >= 1;
        }, 2000);
        Assert.False(left); // de cama, não foi ao mercado
        Assert.True(home.Stock.GetValueOrDefault(Food) > 0, "a entrega chegou e foi guardada");
        Assert.True(lucia.Wallet.Amount < wallet - 8 + 1, "pagou a lista e a taxa");
    }

    /// <summary>#362: a reserva da casa (as contas, a meta) é guardada uma vez, não uma em cada carteira. Montado: a geladeira sem fresco (a ida rápida devida), a despensa com mantimentos, Marina com
    /// a reserva mais 5 na carteira. Com Rafael tendo o resto do dinheiro da casa, ela traz a lista inteira; o controle, com a casa sem outro dinheiro, traz o que os 5 pagam (antes: sempre esse).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_couple_keeps_the_bills_money_once_and_the_shopper_brings_the_whole_list(bool partnerHasMoney)
    {
        var run = Couple(body: false, 15, 275);
        var world = run.World;
        var (marina, rafael) = (run.Marina, run.Rafael);
        var home = world.FindHousehold(marina.Household!.Value)!;
        for (int i = 0; i < 200 && world.Food?.Of(home.Id.Value) is null; i++) run.Host.Cycle(run.Service);
        var house = world.Food!.Of(home.Id.Value)!;
        long now = world.CurrentDate.TotalMilliseconds;
        if (home.Stock.GetValueOrDefault(new ResourceType(3)) > 0) home.Withdraw(new ResourceType(3), home.Stock[new ResourceType(3)]);
        home.Withdraw(Food, home.Stock.GetValueOrDefault(Food));
        home.Deposit(Food, 20); // três dias de mantimentos: a grande não é devida
        house.Lots.Clear(); // nada fresco: a rápida é
        world.FoodChanged();
        long reserve = HomePlan.ReserveOf(world, marina, HomePlan.Of(world)!.Goals!, now);
        void Wallet(LivingWorld.Domain.Population.Npc n, long amount)
        {
            if (n.Wallet.Amount > 0) Assert.True(n.TryDebitWallet(new Money(n.Wallet.Amount)).IsSuccess);
            if (amount > 0) n.CreditWallet(new Money(amount));
        }

        Wallet(marina, reserve + 5);
        Wallet(rafael, partnerHasMoney ? reserve + 100 : 0);
        marina.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, now);
        marina.SetBuiltinNeedAtMs("hunger", 90, now);
        long bought = house.Bought;

        Assert.True(Groceries.Shop(world, Ctx(world), marina, now), "a ida rápida não saiu");
        Until(run, () => house.TopUps >= 1);
        if (partnerHasMoney) Assert.True(house.Bought - bought >= 7, $"trouxe só {house.Bought - bought}"); // a lista da rápida (2,5 dias do fresco da casa)
        else Assert.InRange(house.Bought - bought, 1, 2); // só a carteira acima da reserva paga
    }

    private static Action<JsonObject> NoWaitRain => root =>
    {
        var shopping = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Shopping"]!.DeepClone();
        shopping["groceries"]!.AsObject().Remove("waitRain");
        root["Shopping"] = shopping;
    };

    /// <summary>#362: três dias de mantimentos e <paramref name="fresh"/> unidades frescas na geladeira (2 = dois terços de um dia do casal: a rápida é devida), chovendo ou não na porta.</summary>
    private static (HouseFood House, long Now) RainyDay(Run run, bool rain, long fresh)
    {
        var world = run.World;
        var home = world.FindHousehold(run.Marina.Household!.Value)!;
        for (int i = 0; i < 200 && world.Food?.Of(home.Id.Value) is null; i++) run.Host.Cycle(run.Service);
        var house = world.Food!.Of(home.Id.Value)!;
        long now = world.CurrentDate.TotalMilliseconds;
        if (home.Stock.GetValueOrDefault(new ResourceType(3)) > 0) home.Withdraw(new ResourceType(3), home.Stock[new ResourceType(3)]);
        home.Withdraw(Food, home.Stock.GetValueOrDefault(Food));
        home.Deposit(Food, 20);
        house.Lots.Clear();
        if (fresh > 0) house.Lots.Add(new FoodLot { Seq = world.Food.NextSeq++, Resource = Food.Id, Units = fresh, AtMs = now, UnitCostMilli = 1000 });
        world.FoodChanged();
        var row = LivingWorld.Simulation.Climate.WeatherNow.RowAt(world, run.Marina.CurrentLocation)!;
        (row.Kind, row.Wet, row.PrecipTenths) = rain ? (LivingWorld.Simulation.Climate.Precipitation.Rain, true, 120) : (LivingWorld.Simulation.Climate.Precipitation.None, false, 0);
        return (house, now);
    }

    [Theory]
    [InlineData(true, true, 2L, false)] // chove e a casa tem comida e algum fresco: espera
    [InlineData(false, true, 2L, true)] // controle: sem chuva, vai
    [InlineData(true, false, 2L, true)] // controle: sem o dado, vai na chuva como antes
    [InlineData(true, true, 0L, true)] // o fresco acabou de verdade: vai mesmo na chuva
    public void In_the_rain_the_house_with_food_waits_to_go_to_the_market(bool rain, bool data, long fresh, bool leaves)
    {
        var run = Couple(body: false, 15, 275, data ? null : NoWaitRain);
        var (house, now) = RainyDay(run, rain, fresh);
        var marina = run.Marina;
        marina.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, now);
        marina.SetBuiltinNeedAtMs("hunger", 90, now);

        Assert.Equal(leaves, Groceries.Shop(run.World, Ctx(run.World), marina, now));
        Assert.Equal(leaves, house.Trip is not null);
        if (!leaves) Assert.True(Groceries.NextWakeMs(run.World, marina, now) < long.MaxValue, "a ida devida olha de novo depois"); // espera, não desiste
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // controle: sem chuva, a sugestão é a de sempre
    public void The_player_sees_the_same_rain_rule_in_the_suggestion_and_can_still_go(bool rain)
    {
        var run = Couple(body: true, 15, 275);
        var (world, marina) = (run.World, run.Marina);
        var home = world.FindHousehold(marina.Household!.Value)!;
        Until(run, () => world.Food?.Of(home.Id.Value) is not null && CriticalNeeds.AtHomeNow(world, marina) && PlayerGround.InsideBuilding(world, marina) == home.Dwelling!.Value.Value);
        RainyDay(run, rain, fresh: 2);
        var offer = PlayerInteractions.Offers(world, marina).Single(o => o.Kind == PlayerInteractions.ErrandsKind);
        string label = offer.Uses!.Single(u => u.Id == PlayerInteractions.MarketVerb).Name;
        Assert.Equal(rain, label.Contains("chove", StringComparison.Ordinal));

        var went = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.ErrandsKind, offer.Id, PlayerInteractions.MarketVerb, null, 6);
        Assert.True(went.IsSuccess, went.Error); // a chuva é conselho: o jogador ainda vai
    }

    // ---------------- a ordem do jogador ----------------

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static void Until(Run run, Func<bool> done, int max = 4000)
    {
        for (int i = 0; i < max && !done(); i++) run.Host.Cycle(run.Service);
        Assert.True(done());
    }

    [Fact]
    public void The_player_orders_go_to_the_market_with_a_list_and_comes_back_with_the_shopping()
    {
        var run = Couple(body: true, 18, 275);
        var (world, marina) = (run.World, run.Marina);
        var home = world.FindHousehold(marina.Household!.Value)!;
        Until(run, () => world.Food?.Of(home.Id.Value) is not null && CriticalNeeds.AtHomeNow(world, marina) && PlayerGround.InsideBuilding(world, marina) == home.Dwelling!.Value.Value);
        var market = world.Workplaces.OrderBy(w => w.Id.Value).First();
        var account = world.Food!.Of(home.Id.Value)!;
        long wallet = marina.Wallet.Amount, bought = account.Bought, coins = account.BoughtCoins;
        var offer = PlayerInteractions.Offers(world, marina).Single(o => o.Kind == PlayerInteractions.ErrandsKind);
        Assert.Contains(PlayerInteractions.MarketVerb, offer.Verbs);
        // o cliente monta a lista do jogador do que a casa precisa (a lista da casa) e do que o mercado tem (estoque e preço)
        Assert.Equal(Groceries.ListUnits(world, marina, world.CurrentDate.TotalMilliseconds), offer.Uses!.Single(u => u.Id == PlayerInteractions.MarketVerb).Quantity);
        var shelf = offer.Resources.Single();
        Assert.Equal((Food.Id, market.Stock.GetValueOrDefault(Food), market.Prices.GetValueOrDefault(Food)), (shelf.ResourceId, shelf.Quantity, shelf.Price));

        var went = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.ErrandsKind, offer.Id, PlayerInteractions.MarketVerb, null, 12);
        Assert.True(went.IsSuccess, went.Error);
        Assert.True(Groceries.IsAway(world, marina));
        var again = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.ErrandsKind, offer.Id, PlayerInteractions.MarketVerb, null, 12);
        Assert.False(again.IsSuccess); // fora de casa, a ordem não está na oferta
        // fora do mapa o HUD sabe onde o corpo está e quando volta; o corpo não anda (a volta é do motor); o "Pular para a volta" acaba nela
        var errand = LivingWorld.Simulation.Careers.CareerViews.Of(world, marina)!.Errand!;
        Assert.Equal(("market", account.Trip!.BackMs), (errand.Kind, errand.BackMs));
        Assert.Equal(account.Trip.BackMs, LivingWorld.Simulation.Careers.CareerWork.NextReturnMs(world, marina));
        var mate = LivingWorld.Simulation.Careers.CareerViews.Of(world, run.Rafael)?.Mates?.Single(m => m.Id == marina.Id.Value);
        Assert.True(mate is { Away: true } && mate.ReturnMs == account.Trip.BackMs); // para quem ficou em casa, ela está fora até a volta
        var moved = run.Service.Move(world, "alan", 1, 0);
        Assert.False(moved.IsSuccess);
        Assert.Contains("mercado", moved.Error);
        Until(run, () => !Groceries.IsAway(world, marina));
        Assert.Null(LivingWorld.Simulation.Careers.CareerViews.Of(world, marina)!.Errand);
        // o aviso da compra é da Marina; quem joga com o Rafael também o lê, no bloco da casa (não nos avisos dele)
        var rafaelView = LivingWorld.Simulation.Careers.CareerViews.Of(world, run.Rafael)!;
        Assert.Contains(rafaelView.House!, n => n.Kind == HomePlan.NoticeKind && n.Text.Contains("mercado"));
        Assert.DoesNotContain(rafaelView.Notices, n => n.Kind == HomePlan.NoticeKind && n.Text.Contains(marina.Name));

        long price = market.Prices.GetValueOrDefault(Food);
        Assert.Equal(bought + 12, account.Bought); // a lista do jogador, comprada no balcão
        Assert.True(account.BoughtCoins - coins >= 12 * Math.Min(price, 3));
        Assert.True(marina.Wallet.Amount <= wallet - (account.BoughtCoins - coins)); // pagou do bolso
        Assert.True(CriticalNeeds.AtHomeNow(world, marina)); // voltou para casa
    }

    [Fact]
    public void The_player_goes_to_the_health_post_pays_the_fee_and_is_refused_when_it_is_closed()
    {
        var run = Couple(body: true, 21, 275);
        var (world, marina) = (run.World, run.Marina);
        var home = world.FindHousehold(marina.Household!.Value)!;
        Until(run, () => CriticalNeeds.AtHomeNow(world, marina));
        var offer = PlayerInteractions.Offers(world, marina).Single(o => o.Kind == PlayerInteractions.ErrandsKind);
        var closed = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.ErrandsKind, offer.Id, PlayerInteractions.DoctorVerb);
        Assert.False(closed.IsSuccess);
        Assert.Contains("fechado", closed.Error);

        Until(run, () => world.CurrentDate.TotalMilliseconds / WorldMillis.PerHour % 24 == 16 && CriticalNeeds.AtHomeNow(world, marina), 40000);
        if (world.CurrentDate.TotalMilliseconds / WorldMillis.PerHour / 24 % 7 == 0) Until(run, () => world.CurrentDate.TotalMilliseconds / WorldMillis.PerHour % 24 == 16 && world.CurrentDate.TotalMilliseconds / WorldMillis.PerHour / 24 % 7 != 0, 40000);
        long wallet = marina.Wallet.Amount, visits = world.Illness?.Tally.GetValueOrDefault("doctor") ?? 0;
        var went = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.ErrandsKind, home.Id.Value, PlayerInteractions.DoctorVerb);
        Assert.True(went.IsSuccess, went.Error);
        Assert.True(LivingWorld.Simulation.Careers.CareerWork.IsAway(world, marina));
        Until(run, () => !LivingWorld.Simulation.Careers.CareerWork.IsAway(world, marina));
        Assert.Equal(visits + 1, world.Illness!.Tally.GetValueOrDefault("doctor"));
        Assert.True(marina.Wallet.Amount <= wallet - 50);
    }

    // ---------------- o dado ----------------

    [Theory]
    [InlineData("""{"groceries": {"resource": 1, "mealResource": 3, "perMemberPerDay": 3, "locationType": 1, "big": {"belowDays": 2, "targetDays": 8, "stayMin": 40}, "topUp": {"belowDays": 1, "targetDays": 2, "stayMin": 15}, "delivery": {"fee": 8, "hours": 0, "belowDays": 1}}, "supply": []}""", "delivery")]
    [InlineData("""{"supply": [{"locationType": 1, "resource": 1, "keep": -1, "everyDays": 2, "unitCost": 1}]}""", "supply")]
    public void A_bad_shopping_block_fails_the_load(string block, string where)
    {
        var root = SandboxFixtures.Parse();
        root["Shopping"] = JsonNode.Parse(block);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(where, loaded.Error);
    }
}
