using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#360 (AD-306): o aperto de dinheiro. Antes, com a despensa curta (5 por pessoa), a aposentadora que mora só (Dona Lúcia) ficava sem comida e sem moeda dias antes da aposentadoria e passava
/// fome. Agora, pelo dado <c>Shopping.shortfall</c>: o básico barato (arroz e feijão), o fiado na caderneta da venda (pago no dia da renda) e o pedido de ajuda a parente ou a quem tem laço (a dívida é
/// lembrada e paga na renda, com a confiança e o favor nos eixos da relação). A mesma regra para o NPC e para o corpo do jogador.</summary>
public class Shortfall360Tests
{
    private static readonly ResourceType Fresh = new(1), Meal = new(3), Basic = new(4), Water = new(2);

    internal sealed record Crunch(int HungryBroke, int BrokeEmpty, double LuciaMin, int Tabs, int Loans, long Repaid, bool BasicBought, bool AnyDebt);

    private static JsonNode Catalog() => JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;

    /// <summary>O bloco <c>Shopping</c> do catálogo com o <c>shortfall</c> editado por <paramref name="edit"/>.</summary>
    internal static Action<JsonObject> WithShortfall(Action<JsonObject> edit) => root =>
    {
        var shopping = Catalog()["Shopping"]!.DeepClone();
        edit(shopping["shortfall"]!.AsObject());
        root["Shopping"] = shopping;
    };

    /// <summary>14 dias com a despensa curta; por pessoa e por dia: sem comida em casa (o fresco, a refeição, o básico) e sem moeda para uma unidade do fresco (<c>BrokeEmpty</c>), e assim com fome abaixo de
    /// 30 (<c>HungryBroke</c>); a fome mínima da Dona Lúcia; as contas abertas (fiado, empréstimo) e o quanto delas foi pago.</summary>
    internal static Crunch Measure(ulong seed, bool shortfall, Action<Run>? setup = null, bool today = false)
    {
        var run = Couple(body: false, 7, seed, root =>
        {
            root["InitialPantryPerMember"] = 4; // #410 (AD-328): sem a refeição da despensa por fora do uso (a Dona Lúcia comia duas vezes), 5 por pessoa chegavam ao fim da tarde do dia 7 e a aposentadoria vinha antes da fome; 4 é o aperto de antes (controle 1/1/1/1)
            LightSwitch322Tests.WithoutGoOn(root); // AD-322: a agenda em que o controle foi achado (o gesto da luz gastando o despertar muda a noite e quem passa fome sem dinheiro)
            SandboxFixtures.WithoutHaulChoice(root); // #422: as duas pontas sem a busca do móvel (a taxa de entrega poupada dá à casa a moeda que o controle não tinha); a busca é medida na NpcFetchesFurniture422Tests
            SandboxFixtures.WithoutFoodKinds505(root); // #505 (AD-365): as duas pontas sem a comida por tipo: a cesta barata do aperto estica o dinheiro (na 99 ela chega à aposentadoria sem fiar) e a reserva da proteína segura a fome (o controle passava 0 a 2 dias com fome sem dinheiro nas seis sementes); o aperto da cesta é medido em FoodKinds505Tests
            SandboxFixtures.WithoutCityTreasury(root); // #382: o aperto é o da cidade sem caixa (a aposentadoria só no dia 8); com o caixa do período ela não chega a fiar (CityTreasury382Tests)
            if (!today) SandboxFixtures.WithoutFaith(root); // #305: a agenda em que o aperto foi achado; o mundo de hoje se mede com ela
            if (!today) SandboxFixtures.WithoutMealsOut349(root); // #349: o aperto (o fiado, o básico) é o de um mercado só: com o supermercado barato ninguém fica sem dinheiro para comer; o mundo de hoje se mede à parte
            if (!today) SandboxFixtures.WithoutDailyCar(root); // #296: a agenda em que o aperto foi achado; o mundo de hoje se mede com o carro
            if (!shortfall) SandboxFixtures.WithoutShortfall(SandboxFixtures.WithoutIncomeBudget(root)); // #350: o controle é o mundo de antes do aperto e do orçamento até a renda (a reserva da roupa e dos desejos com a comida até a renda já poupa a casa do aperto)
        });
        setup?.Invoke(run);
        var world = run.World;
        var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        var days = new Dictionary<(long Npc, long Day), (bool Broke, bool Hungry)>();
        var debts = new HashSet<FoodDebt>(ReferenceEqualityComparer.Instance);
        double luciaMin = 100;
        bool basic = false;
        Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            long day = now / (24L * WorldMillis.PerHour);
            long price = w.Workplaces.OrderBy(x => x.Id.Value).First().Prices.GetValueOrDefault(Fresh);
            if (w.Food?.Debts is { } open) debts.UnionWith(open);
            foreach (var h in w.Households) basic |= h.Stock.GetValueOrDefault(Basic) > 0;
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.Household is not { } hid || w.FindHousehold(hid) is not { } h) continue;
                double hunger = HomeLife.Value(w, n, "hunger", now) ?? 100;
                if (n.Id == lucia.Id) luciaMin = Math.Min(luciaMin, hunger);
                bool broke = h.Stock.GetValueOrDefault(Fresh) + h.Stock.GetValueOrDefault(Meal) + h.Stock.GetValueOrDefault(Basic) == 0 && HomePlan.HouseMoney(w, n) < price;
                var cur = days.GetValueOrDefault((n.Id.Value, day));
                days[(n.Id.Value, day)] = (cur.Broke || broke, cur.Hungry || broke && hunger < 30);
            }
        });
        return new Crunch(days.Values.Count(d => d.Hungry), days.Values.Count(d => d.Broke), luciaMin, debts.Count(d => d.Tab), debts.Count(d => !d.Tab),
            debts.Sum(d => d.Lent - d.Owed), basic, debts.Count > 0);
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void With_the_short_pantry_nobody_goes_hungry_for_lack_of_money_and_the_control_does()
    {
        ulong[] seeds = [280, 11, 5, 99];
        var before = seeds.Select(s => Measure(s, shortfall: false)).ToList();
        var after = seeds.Select(s => Measure(s, shortfall: true)).ToList();

        // #297 (#380: soma de sementes, como Layers361): depois da #415/#416 a agenda da semente 280 mudou e o controle passa 2 dias com fome sem dinheiro nela (abaixo do limite das quatro); o controle soma
        // também as vizinhas 279 e 281, com o mesmo limite. Os passatempos novos não mexem nisso (sem eles, os mesmos números)
        // #468: nas mesmas catorze sementes, 6 dias com fome sem dinheiro no bairro de hoje e 3 no antigo: raro nos dois, então o controle soma as catorze, com o mesmo limite
        var pooled = before.Concat(new ulong[] { 279, 281, 275, 276, 277, 278, 282, 283, 284, 285 }.Select(s => Measure(s, shortfall: false))).ToList();
        Assert.True(pooled.Sum(c => c.HungryBroke) >= 3, $"o controle quase não passou fome sem dinheiro ({string.Join(",", pooled.Select(c => c.HungryBroke))})");
        Assert.All(pooled, c => Assert.False(c.AnyDebt || c.BasicBought)); // sem o bloco ninguém compra o básico nem fica devendo
        foreach (var c in seeds.Select(s => Measure(s, shortfall: true, today: true))) // #349: no mundo de hoje também ninguém passa fome por falta de dinheiro
            Assert.True(c.HungryBroke == 0 && c.BrokeEmpty == 0 && c.LuciaMin > 40, $"hoje: {c}");
        for (int i = 0; i < seeds.Length; i++)
        {
            var c = after[i];
            Assert.True(c.HungryBroke == 0 && c.BrokeEmpty == 0, $"semente {seeds[i]}: {c.HungryBroke} dias com fome sem dinheiro, {c.BrokeEmpty} sem comida e sem moeda");
            Assert.True(c.LuciaMin > 40, $"semente {seeds[i]}: fome mínima da Dona Lúcia {c.LuciaMin:F0} (antes {before[i].LuciaMin:F0})");
            Assert.True(c.Tabs >= 1 && c.Repaid > 0, $"semente {seeds[i]}: fiado {c.Tabs}, pago {c.Repaid}"); // levou fiado e a aposentadoria do dia 8 pagou
        }
    }

    [Fact]
    public void Who_has_money_neither_buys_on_credit_nor_asks_for_help_nor_settles_for_the_basic()
    {
        var c = Measure(280, shortfall: true, run => run.World.Npcs.Single(n => n.Name == "Dona Lúcia").CreditWallet(new Money(500)));
        Assert.False(c.AnyDebt);
        Assert.False(c.BasicBought);
        Assert.Equal(0, c.HungryBroke);
    }

    // ---------------- montados: a Dona Lúcia sem dinheiro e sem comida ----------------

    internal static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static void Until(Run run, Func<bool> done, int max = 4000)
    {
        for (int i = 0; i < max && !done(); i++) run.Host.Cycle(run.Service);
        Assert.True(done());
    }

    internal sealed record Broke(Run Run, Npc Lucia, Household Home, HouseFood House, LivingWorld.Domain.Economy.Workplace Store);

    /// <summary>A Dona Lúcia (às 10h), freguesa da venda (já comprou comida), sem moeda e com a despensa vazia (nem fresco, nem refeição, nem básico).</summary>
    internal static Broke Penniless(Action<JsonObject>? edit = null, bool body = false, int hour = 10, ulong seed = 280)
    {
        var run = Couple(body, hour, seed, edit);
        var world = run.World;
        var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        var home = world.FindHousehold(lucia.Household!.Value)!;
        for (int i = 0; i < 200 && world.Food?.Of(home.Id.Value) is null; i++) run.Host.Cycle(run.Service);
        var house = world.Food!.Of(home.Id.Value)!;
        foreach (var r in new[] { Fresh, Meal, Basic }) if (home.Stock.GetValueOrDefault(r) > 0) home.Withdraw(r, home.Stock[r]);
        house.Lots.Clear();
        house.Bought = Math.Max(house.Bought, 10);
        if (lucia.Wallet.Amount > 0) Assert.True(lucia.TryDebitWallet(new Money(lucia.Wallet.Amount)).IsSuccess);
        world.FoodChanged();
        return new Broke(run, lucia, home, house, world.Workplaces.OrderBy(w => w.Id.Value).First());
    }

    [Fact]
    public void Broke_with_nothing_at_home_she_takes_the_basic_on_the_tab_within_the_limit_and_the_income_pays_it_into_the_till()
    {
        var b = Penniless();
        var (world, lucia) = (b.Run.World, b.Lucia);
        long now = world.CurrentDate.TotalMilliseconds;
        var sf = Shortfall.RulesOf(world)!;
        long bp = b.Store.Prices.GetValueOrDefault(Basic);
        Assert.Equal(sf.Tab!.Limit, Shortfall.TabRoom(world, sf, lucia, b.Store, now));
        lucia.SetCurrentActionAtMs(ActionType.Idle, now);
        lucia.SetBuiltinNeedAtMs("hunger", 60, now);

        Assert.True(Groceries.Shop(world, Ctx(world), lucia, now), "sem moeda ela não saiu, nem para o fiado");
        Until(b.Run, () => b.House.Trip is null && b.Home.Stock.GetValueOrDefault(Basic) > 0);
        var tab = Assert.Single(world.Food!.Debts!);
        Assert.True(tab.Tab && tab.Borrower == lucia.Id.Value && tab.Store == b.Store.Id.Value);
        Assert.InRange(tab.Owed, bp, sf.Tab.Limit); // o limite da caderneta segura
        Assert.Equal(tab.Owed / bp, b.Home.Stock.GetValueOrDefault(Basic)); // trouxe só o arroz e feijão, todo no fiado
        Assert.Equal(0, b.Home.Stock.GetValueOrDefault(Fresh));

        // no limite, ou passada a carência, a venda não fia mais
        long owed = tab.Owed;
        tab.Owed = sf.Tab.Limit;
        Assert.Equal(0, Shortfall.TabRoom(world, sf, lucia, b.Store, now));
        tab.Owed = owed;
        Assert.Equal(0, Shortfall.TabRoom(world, sf, lucia, b.Store, tab.SinceMs + (long)((sf.Tab.GraceDays + 1) * 24 * WorldMillis.PerHour)));

        // a renda chega: o fiado vai ao caixa da venda, guardando a reserva e o básico de alguns dias
        long till = b.Store.Treasury.Amount;
        lucia.CreditWallet(new Money(500));
        Shortfall.OnIncome(world, lucia, world.CurrentDate.TotalMilliseconds);
        Assert.Null(world.Food.Debts);
        Assert.Equal(till + owed, b.Store.Treasury.Amount);
    }

    [Fact]
    public void Who_never_bought_food_there_is_not_a_customer_and_gets_no_tab()
    {
        var b = Penniless();
        b.House.Bought = 0;
        Assert.Equal(0, Shortfall.TabRoom(b.Run.World, Shortfall.RulesOf(b.Run.World)!, b.Lucia, b.Store, b.Run.World.CurrentDate.TotalMilliseconds));
    }

    /// <summary>Sem a caderneta no dado: o pedido de ajuda. Os laços da Dona Lúcia são postos à mão (sem outros, só o vizinho escolhido é chamado) e o vizinho tem sobra acima da reserva.</summary>
    private static (Broke B, Npc Lender) AskSetup(Action<JsonObject> accept, double affection = 50, double favor = 0)
    {
        var b = Penniless(WithShortfall(s =>
        {
            s.Remove("tab");
            var acc = s["ask"]!["accept"]!.AsObject();
            foreach (var k in acc.Select(p => p.Key).ToList()) acc[k] = 0;
            accept(acc);
        }));
        var world = b.Run.World;
        world.RemoveRelationshipsOf(b.Lucia.Id);
        var lender = world.Npcs.Single(n => n.Name == "Helena");
        lender.CreditWallet(new Money(1000));
        lender.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        var rel = world.GetOrCreateRelationship(new RelationshipKey(lender.Id, b.Lucia.Id), world.CurrentDate.TotalHours);
        rel.Shift(RelationshipAxis.Affection, affection);
        rel.Shift(RelationshipAxis.Debt, favor);
        return (b, lender);
    }

    [Fact]
    public void Without_the_tab_a_bonded_neighbor_lends_and_the_debt_is_remembered_and_repaid_with_trust()
    {
        var (b, helena) = AskSetup(acc => acc["base"] = 1);
        var (world, lucia) = (b.Run.World, b.Lucia);
        long now = world.CurrentDate.TotalMilliseconds;
        long hers = helena.Wallet.Amount;

        var lent = Shortfall.Ask(world, Ctx(world), lucia, b.Home, 30, now);
        Assert.Equal((helena.Id, 30L), (lent!.Value.Lender.Id, lent.Value.Amount));
        Assert.Equal((hers - 30, 30L), (helena.Wallet.Amount, lucia.Wallet.Amount));
        var loan = Assert.Single(world.Food!.Debts!);
        Assert.True(!loan.Tab && loan.Lender == helena.Id.Value && loan.Owed == 30);
        var mine = world.Relationships[new RelationshipKey(lucia.Id, helena.Id)];
        Assert.Equal((4.0, 10.0), (mine.Affection, mine.Debt)); // a gratidão e o favor devido

        Assert.Null(Shortfall.Ask(world, Ctx(world), lucia, b.Home, 30, now + WorldMillis.PerHour)); // não liga de novo antes de everyHours
        Assert.Null(Shortfall.Ask(world, Ctx(world), lucia, b.Home, 30, now + 13 * WorldMillis.PerHour)); // e não pede outra vez a quem ainda deve

        lucia.CreditWallet(new Money(500)); // a renda
        Shortfall.OnIncome(world, lucia, now + 14 * WorldMillis.PerHour);
        Assert.Null(world.Food.Debts);
        Assert.Equal(hers, helena.Wallet.Amount);
        Assert.Equal(5.0, world.Relationships[new RelationshipKey(helena.Id, lucia.Id)].Trust); // pagou: ela confia mais
        Assert.Equal(0.0, mine.Debt); // e o favor está pago
    }

    [Theory]
    [InlineData(100.0, true)] // quem deve um favor a ela empresta (a reciprocidade)
    [InlineData(0.0, false)] // controle: o mesmo afeto, sem favor devido, recusa
    public void The_favor_owed_to_her_decides_the_loan(double favor, bool lends)
    {
        var (b, helena) = AskSetup(acc => acc["favor"] = 1, favor: favor);
        var world = b.Run.World;
        var lent = Shortfall.Ask(world, Ctx(world), b.Lucia, b.Home, 30, world.CurrentDate.TotalMilliseconds);
        Assert.Equal(lends, lent is not null);
        Assert.Equal(lends, world.Food!.Debts is { Count: 1 });
    }

    [Fact]
    public void Without_a_bond_nobody_is_asked_and_a_late_loan_costs_the_lender_trust()
    {
        var (b, helena) = AskSetup(acc => acc["base"] = 1, affection: 10); // abaixo de minAffection: não é a quem ela liga
        var world = b.Run.World;
        long now = world.CurrentDate.TotalMilliseconds;
        Assert.Null(Shortfall.Ask(world, Ctx(world), b.Lucia, b.Home, 30, now));

        world.Relationships[new RelationshipKey(helena.Id, b.Lucia.Id)].Shift(RelationshipAxis.Affection, 40);
        world.Relationships[new RelationshipKey(helena.Id, b.Lucia.Id)].Shift(RelationshipAxis.Trust, 30);
        Assert.NotNull(Shortfall.Ask(world, Ctx(world), b.Lucia, b.Home, 30, now + 13 * WorldMillis.PerHour));
        var ask = Shortfall.RulesOf(world)!.Ask!;
        Shortfall.Hourly(world, now + (long)((ask.GraceDays + 1) * 24 * WorldMillis.PerHour)); // a carência passou sem a renda pagar
        Assert.True(world.Food!.Debts!.Single().Late);
        Assert.Equal(30 + ask.LateTrust, world.Relationships[new RelationshipKey(helena.Id, b.Lucia.Id)].Trust);
    }

    [Fact]
    public void The_basic_is_other_food_the_broke_and_hungry_do_not_eat_the_spoiled_meal_with_rice_at_home()
    {
        var b = Penniless();
        var (world, lucia) = (b.Run.World, b.Lucia);
        long now = world.CurrentDate.TotalMilliseconds;
        b.Home.Deposit(Meal, 2);
        b.House.Lots.Add(new FoodLot { Seq = world.Food!.NextSeq++, Resource = Meal.Id, Units = 2, Wear = 2.0, AtMs = now, UnitCostMilli = 5000 });
        world.FoodChanged();
        lucia.SetBuiltinNeedAtMs("hunger", 5, now);
        Assert.Equal(2, FoodSpoilage.Usable(world, lucia, b.Home, Meal.Id, now)); // controle: sem mais nada, come mesmo assim
        b.Home.Deposit(Basic, 6);
        Assert.Equal(0, FoodSpoilage.Usable(world, lucia, b.Home, Meal.Id, now)); // com o arroz e feijão, recusa o estragado
    }

    [Fact]
    public void With_only_the_basic_at_home_she_eats_it_and_with_fresh_food_the_basic_waits()
    {
        var b = Penniless(r => SandboxFixtures.WithoutTradesman(r)); // #431: o elenco medido (o Paulo renumera as ids e a agenda de cada um)
        var (world, lucia) = (b.Run.World, b.Lucia);
        b.Home.Deposit(Basic, 6);
        lucia.CreditWallet(new Money(5000)); // não sai para o aperto: só come
        Live(b.Run, 1);
        Assert.True(b.Home.Stock.GetValueOrDefault(Basic) < 6, "sem outra comida ela não comeu o arroz e feijão");
        Assert.True(world.Food!.Of(b.Home.Id.Value)!.Eaten > 0);

        var c = Penniless(r => SandboxFixtures.WithoutTradesman(r));
        c.Home.Deposit(Basic, 6);
        c.Home.Deposit(Fresh, 30);
        c.Lucia.CreditWallet(new Money(5000));
        Live(c.Run, 1);
        Assert.Equal(6, c.Home.Stock.GetValueOrDefault(Basic)); // o fresco da lista vai antes; o seco espera
    }

    [Fact]
    public void The_village_aid_counts_the_rice_as_food()
    {
        long Given(bool rice)
        {
            var b = Penniless();
            var world = b.Run.World;
            b.Home.Deposit(Water, 30);
            if (rice) b.Home.Deposit(Basic, 20);
            long before = b.Lucia.Wallet.Amount + b.Home.Stock.GetValueOrDefault(Fresh);
            new MutualAidSystem().Tick(world, Ctx(world));
            return b.Lucia.Wallet.Amount + b.Home.Stock.GetValueOrDefault(Fresh) - before;
        }

        Assert.True(Given(rice: false) > 0, "sem comida e sem moeda a vila não socorreu (o controle)");
        Assert.Equal(0, Given(rice: true));
    }

    [Fact]
    public void The_player_sees_the_help_order_only_in_the_crunch_and_it_follows_the_same_rule()
    {
        var b = Penniless(WithShortfall(s => s["ask"]!["accept"]!["base"] = 1), body: true, hour: 15, seed: 275);
        var (world, marina) = (b.Run.World, b.Run.Marina);
        var home = world.FindHousehold(marina.Household!.Value)!;
        Until(b.Run, () => CriticalNeeds.AtHomeNow(world, marina) && PlayerGround.InsideBuilding(world, marina) == home.Dwelling!.Value.Value);
        bool Offered() => PlayerInteractions.Offers(world, marina).Single(o => o.Kind == PlayerInteractions.ErrandsKind).Verbs.Contains(PlayerInteractions.HelpVerb);
        Assert.False(Offered()); // com dinheiro em casa, nada de pedir

        foreach (var r in new[] { Fresh, Meal, Basic }) if (home.Stock.GetValueOrDefault(r) > 0) home.Withdraw(r, home.Stock[r]);
        world.Food!.Of(home.Id.Value)!.Lots.Clear();
        foreach (var n in new[] { marina, b.Run.Rafael }) if (n.Wallet.Amount > 0) Assert.True(n.TryDebitWallet(new Money(n.Wallet.Amount)).IsSuccess);
        world.FoodChanged();
        var helena = world.Npcs.Single(n => n.Name == "Helena");
        helena.CreditWallet(new Money(1000));
        helena.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        world.GetOrCreateRelationship(new RelationshipKey(helena.Id, marina.Id), world.CurrentDate.TotalHours).Shift(RelationshipAxis.Affection, 60);
        Assert.True(Offered());

        var offer = PlayerInteractions.Offers(world, marina).Single(o => o.Kind == PlayerInteractions.ErrandsKind);
        var asked = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.ErrandsKind, offer.Id, PlayerInteractions.HelpVerb, null, null);
        Assert.True(asked.IsSuccess, asked.Error);
        Assert.True(marina.Wallet.Amount > 0);
        Assert.Contains(world.Food.Debts!, d => d.Borrower == marina.Id.Value && !d.Tab && d.Lender != marina.Id.Value);
        var again = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.ErrandsKind, offer.Id, PlayerInteractions.HelpVerb, null, null);
        Assert.False(again.IsSuccess); // já pediu há pouco (e já tem com o que comprar)
    }

    [Fact]
    public void The_player_at_the_counter_without_money_takes_the_basic_on_the_tab_like_the_npc()
    {
        var b = Penniless(body: true, hour: 18, seed: 275);
        var (world, marina) = (b.Run.World, b.Run.Marina);
        var home = world.FindHousehold(marina.Household!.Value)!;
        Until(b.Run, () => world.Food?.Of(home.Id.Value) is not null && CriticalNeeds.AtHomeNow(world, marina) && PlayerGround.InsideBuilding(world, marina) == home.Dwelling!.Value.Value);
        var house = world.Food!.Of(home.Id.Value)!;
        foreach (var r in new[] { Fresh, Meal, Basic }) if (home.Stock.GetValueOrDefault(r) > 0) home.Withdraw(r, home.Stock[r]);
        house.Lots.Clear();
        house.Bought = Math.Max(house.Bought, 10);
        foreach (var n in new[] { marina, b.Run.Rafael }) if (n.Wallet.Amount > 0) Assert.True(n.TryDebitWallet(new Money(n.Wallet.Amount)).IsSuccess);
        world.FoodChanged();

        Assert.Null(Groceries.PlayerGo(world, Ctx(world), marina, 12, world.CurrentDate.TotalMilliseconds));
        Until(b.Run, () => !Groceries.IsAway(world, marina));
        Assert.True(home.Stock.GetValueOrDefault(Basic) > 0, "o jogador voltou sem nada");
        Assert.Contains(world.Food.Debts!, d => d.Tab && d.Borrower == marina.Id.Value);
    }

    [Fact]
    public void A_bad_shortfall_block_fails_the_load_with_its_path()
    {
        var root = SandboxFixtures.Parse();
        WithShortfall(s => s["basic"] = 1)(root); // o próprio fresco da lista não é o básico
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("Shopping.shortfall.basic", loaded.Error);

        root = SandboxFixtures.Parse();
        WithShortfall(s => s["tab"]!["limit"] = 0)(root);
        Assert.Contains("Shopping.shortfall.tab", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    [Fact]
    public void Open_debts_survive_the_snapshot_byte_for_byte()
    {
        var (b, _) = AskSetup(acc => acc["base"] = 1);
        var world = b.Run.World;
        Assert.NotNull(Shortfall.Ask(world, Ctx(world), b.Lucia, b.Home, 30, world.CurrentDate.TotalMilliseconds));
        Shortfall.ChargeTab(world, b.Lucia, b.Store, 12, world.CurrentDate.TotalMilliseconds);
        var loaded = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(2, loaded.Food!.Debts!.Count);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(loaded));
    }

    [Fact]
    public void The_same_seed_gives_the_same_crunch()
    {
        string Hash()
        {
            var run = Couple(body: false, 7, 280, root => root["InitialPantryPerMember"] = 5);
            Live(run, 9);
            Assert.NotNull(run.World.Food);
            return WorldSnapshot.CanonicalHash(run.World);
        }

        Assert.Equal(Hash(), Hash());
    }
}
