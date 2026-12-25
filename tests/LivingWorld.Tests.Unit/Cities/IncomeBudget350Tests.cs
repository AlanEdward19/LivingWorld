using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#350 (AD-309): o orçamento de quem vive de renda fixa. Antes, a aposentada que mora só (Dona Lúcia, 150 a cada 7 dias) guardava para os desejos e para a roupa nova só as contas da semana e
/// uma folga, e no balcão, sem dinheiro para a lista inteira do fresco, trazia só arroz e feijão (19 de básico e nada fresco, em toda semente). Agora a reserva conta a comida até a próxima renda e a
/// poupança da renda fixa (traços e idade), e no aperto a sacola leva a comida só até a renda, em fresco até onde o dinheiro dá e o resto no básico.</summary>
public class IncomeBudget350Tests
{
    private static readonly ResourceType Fresh = new(1), Basic = new(4);

    internal sealed record Month(int Short14, int Short30, int Debts, int LateLight, long MinWallet, long At14, long At30, int LuciaGoals, int OtherGoals, Others? Others = null, double MinHunger = 100);

    /// <summary>#297: o único canal da regra para as outras casas, medido a cada hora no mundo com a regra. <c>Samples</c>: as olhadas (adulto de outra casa, hora); <c>Over</c>: as em que a reserva dos
    /// desejos dele passou da de antes (<see cref="HomePlan.ReserveOf"/>) por mais que a comida do próximo dia de salário e da linha da compra grande; <c>Held</c>: as em que passou dela por algo
    /// (a comida que a casa já ia comprar); <c>ShortTrips</c>: as idas delas ao mercado no aperto (o básico, o fiado).</summary>
    internal sealed record Others(int Samples, int Over, int Held, int ShortTrips);

    /// <summary>30 dias do sandbox; da Dona Lúcia: as idas ao mercado em que o dinheiro não pagou a comida em fresco (o básico, o fiado) até o dia 14 e até o 30, as dívidas do aperto, a conta de luz
    /// atrasada ou cortada, a carteira mínima e nos dias 14 e 30, e os dias de compra de meta dela e das outras casas. <paramref name="emptyCity"/> (#382): a cidade sem caixa, o mundo em que o
    /// orçamento foi medido (a aposentadoria do dia 1 não caía e a primeira vinha no dia 8).</summary>
    internal static Month Measure(ulong seed, bool budget, long extra = 0, bool emptyCity = false, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, root =>
        {
            if (!budget) SandboxFixtures.WithoutIncomeBudget(root);
            if (emptyCity) SandboxFixtures.WithoutCityTreasury(root);
            edit?.Invoke(root);
        });
        var world = run.World;
        var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        long home = lucia.Household!.Value.Value;
        if (extra > 0) lucia.CreditWallet(new Money(extra));
        long start = world.CurrentDate.TotalMilliseconds, dayMs = 24L * WorldMillis.PerHour;
        var shortTrips = new Dictionary<long, long>(); // a ida (chegada) e o dia
        var debts = new HashSet<FoodDebt>(ReferenceEqualityComparer.Instance);
        var goals = new HashSet<(long House, long Day)>();
        long min = long.MaxValue, at14 = -1, lastHour = -1;
        int late = 0, samples = 0, over = 0, held = 0;
        double minHunger = 100;
        bool queasy = false;
        var otherShort = new HashSet<(long House, long At)>();
        Live(run, 30, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            min = Math.Min(min, lucia.Wallet.Amount);
            // #349: a fome de quem não tem o que comer ou com que pagar. Quem comeu algo estragado recusa a comida enquanto dura o enjoo (semente 11, dia 14: das 16h às 6h25, com 3,7 dias de comida em casa e 116 na
            // carteira): a doença é medida em FoodSickness322Tests; aqui a conta volta com a primeira refeição depois dela
            double level = HomeLife.Value(w, lucia, "hunger", now) ?? 100;
            queasy = BodySymptoms.Refusing(w, lucia, "hunger", now) is not null || queasy && level < 60 && Groceries.DaysOf(w, Groceries.RulesOf(w)!.Groceries!, w.FindHousehold(lucia.Household!.Value)!, now) >= 1;
            if (!queasy) minHunger = Math.Min(minHunger, level);
            if (budget && now / WorldMillis.PerHour != lastHour)
            {
                lastHour = now / WorldMillis.PerHour;
                var goals = HomePlan.Of(w)!.Goals!;
                var g = Groceries.RulesOf(w)!.Groceries!;
                long price = Groceries.FreshPrice(w, g);
                foreach (var h in w.Households)
                {
                    if (h.Id.Value == home || h.IsHomeless || IncomeBudget.FixedIncome(w, h) > 0) continue;
                    if (w.Food?.Of(h.Id.Value) is { Trip: { Done: true } ot } && ot.Basic + ot.OnTab > 0) otherShort.Add((h.Id.Value, ot.AtMs));
                    double perDay = Groceries.PerDay(g, h), food = Groceries.DaysOf(w, g, h, now);
                    long cap = (long)Math.Ceiling(goals.Income!.FoodShare * Math.Max(0, 1 + g.Big.BelowDays - food) * perDay * price - 1e-9); // a comida do dia até o salário e a linha, ao preço do fresco
                    foreach (var id in h.Members)
                    {
                        if (w.FindNpc(id) is not { IsAlive: true } m || m.AgeYears(w.CurrentDate) < goals.MinAgeYears) continue;
                        long extra = IncomeBudget.SpendingReserve(w, m, goals, now) - HomePlan.ReserveOf(w, m, goals, now);
                        samples++;
                        if (extra > cap) over++;
                        if (extra > 0) held++;
                    }
                }
            }
            if (at14 < 0 && now - start >= 14 * dayMs) at14 = lucia.Wallet.Amount;
            if (w.Food?.Of(home) is { Trip: { Done: true } t } && t.Basic + t.OnTab > 0) shortTrips[t.AtMs] = (t.AtMs - start) / dayMs;
            if (w.Food?.Debts is { } open) foreach (var d in open) if (d.Borrower == lucia.Id.Value) debts.Add(d);
            if (w.Careers?.BillOf(home, "luz") is { } luz && (luz.Fee > 0 || luz.Cut)) late++;
            if (w.Careers?.GoalsBought is { } bought) foreach (var g in bought) goals.Add((g.Household, g.Day));
        });
        return new Month(shortTrips.Values.Count(d => d < 14), shortTrips.Count, debts.Count, late, min, at14, lucia.Wallet.Amount,
            goals.Count(g => g.House == home), goals.Count(g => g.House != home), budget ? new Others(samples, over, held, otherShort.Count) : null, minHunger);
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void In_fourteen_and_thirty_days_the_pensioner_always_has_money_for_the_market_and_the_light_and_the_other_houses_keep_their_goals()
    {
        ulong[] seeds = [275, 11, 280, 5];
        var before = seeds.Select(s => Measure(s, budget: false, emptyCity: true, edit: root => SandboxFixtures.WithoutMealsOut349(root))).ToList(); // #349: o controle é o mundo de um mercado só (com o supermercado o dinheiro rende e a ida no aperto quase some: 1 em 4 sementes)
        var after = seeds.Select(s => Measure(s, budget: true, emptyCity: true)).ToList();

        Assert.True(before.Sum(m => m.Short30) >= 3, $"o controle quase não foi ao mercado sem dinheiro para o fresco ({string.Join(",", before.Select(m => m.Short30))})");
        // #297 (por construção, no lugar da soma das metas das outras casas, que era moeda de trajetória: 163 contra 159 em 12 sementes antes do #427, 159 contra 160 depois): a regra só chega às
        // outras casas pela reserva dos desejos (a do balcão é do aperto, e elas nunca ficam nele). Para quem vive de salário, essa reserva soma no máximo a comida do dia até o próximo turno e a linha
        // da compra grande, e só quando a despensa está abaixo disso (a comida que a casa já ia comprar): nunca a poupança nem as contas de quem vive de renda fixa. As metas que ela toma, se toma, são as
        // que comeriam o dinheiro da comida
        foreach (var (m, seed) in after.Zip(seeds))
        {
            var o = m.Others!;
            Assert.True(o.Samples > 0 && o.Over == 0, $"semente {seed}: {o.Over} de {o.Samples} olhadas com a reserva das outras casas acima da comida do próximo dia");
            Assert.True(o.ShortTrips == 0, $"semente {seed}: {o.ShortTrips} idas das outras casas no aperto");
        }

        for (int i = 0; i < seeds.Length; i++)
        {
            var (b, a) = (before[i], after[i]);
            Assert.True(a.Short14 == 0 && a.Short30 == 0, $"semente {seeds[i]}: {a.Short14}/{a.Short30} idas no aperto em 14/30 dias (antes {b.Short14}/{b.Short30})");
            Assert.Equal(0, a.Debts); // nem fiado nem empréstimo
            Assert.Equal(0, a.LateLight); // a luz sempre paga em dia
            Assert.True(a.MinWallet > 0 && a.At14 > 0 && a.At30 > 0, $"semente {seeds[i]}: carteira mínima {a.MinWallet}, dia 14 {a.At14}, dia 30 {a.At30}");
            // #296: a menor fome de cada semente nas semanas sem o carro: em 38 sementes ela passa da linha em uma com o carro (39,6) e em uma sem ele (39,5), e a média é 45,6 contra 46,0
            double hunger = Measure(seeds[i], budget: true, emptyCity: true, edit: root => SandboxFixtures.WithoutDailyCar(root)).MinHunger;
            Assert.True(hunger > 40 && a.MinHunger > 35, $"semente {seeds[i]}: a menor fome {hunger:F1}, com o carro {a.MinHunger:F1} (antes {b.MinHunger:F1})"); // #297: a sacola enxuta e a ida que espera a renda não passam fome (a linha do Shortfall360)
            var paid = Measure(seeds[i], budget: true); // #382: com o caixa da cidade a aposentadoria cai no dia 1, e o mesmo vale
            Assert.True(paid.Short30 == 0 && paid.Debts == 0 && paid.LateLight == 0 && paid.MinWallet > 0, $"semente {seeds[i]}, com o caixa da cidade: {paid}");
        }
    }

    [Trait("Speed", "Slow")]
    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void With_money_to_spare_the_pensioner_still_buys_a_goal_and_keeps_the_food_money(ulong seed)
    {
        var m = Measure(seed, budget: true, extra: 300);
        Assert.True(m.LuciaGoals >= 1, $"semente {seed}: nenhuma meta com 300 a mais");
        Assert.True(m.Short30 == 0 && m.Debts == 0 && m.LateLight == 0 && m.MinWallet > 0, $"semente {seed}: {m}");
    }

    // ---------------- montados: o balcão no aperto ----------------

    private sealed record Counter(WorldState World, Npc Lucia, Household Home, LivingWorld.Domain.Economy.Workplace Store, long Now, long Need, long Price, long BasicPrice);

    /// <summary>A Dona Lúcia às 10h do dia 0, sem comida em casa e com <paramref name="money"/> na carteira; a aposentadoria cai no dia seguinte. <c>Need</c>: a comida até ela (mais a linha da compra grande).</summary>
    private static Counter AtTheCounter(long money, bool budget = true, bool lean = true, bool thrift = true)
    {
        Action<JsonObject>? edit = !budget ? root => SandboxFixtures.WithoutIncomeBudget(root) : lean ? null : root => SandboxFixtures.WithoutLeanBag(root);
        if (!thrift) edit = edit is { } inner ? root => { inner(root); SandboxFixtures.WithoutThrift505(root); } : root => SandboxFixtures.WithoutThrift505(root);
        var b = Shortfall360Tests.Penniless(edit);
        var world = b.Run.World;
        if (money > 0) b.Lucia.CreditWallet(new Money(money));
        long now = world.CurrentDate.TotalMilliseconds;
        var g = Groceries.RulesOf(world)!.Groceries!;
        double days = Shortfall.IncomeInDays(world, b.Home, now)!.Value;
        Assert.InRange(days, 0.5, 1.5);
        long need = (long)Math.Ceiling(IncomeBudget.FoodUntil(world, g, b.Home, days, 0.5, now) - 1e-9);
        return new Counter(world, b.Lucia, b.Home, b.Store, now, need, b.Store.Prices.GetValueOrDefault(Fresh), b.Store.Prices.GetValueOrDefault(Basic));
    }

    private static Shortfall.CounterBuy? Bag(Counter c, long want, long money, bool listed = true) =>
        Shortfall.AtCounter(c.World, Groceries.RulesOf(c.World)!.Groceries!, c.Lucia, c.Home, c.Store, want, c.Price, money, delivery: false, listed, c.Now);

    [Fact]
    public void Without_money_for_the_whole_list_she_takes_fresh_as_far_as_the_money_goes_and_the_rest_in_basic()
    {
        // #297 (AD-327): sem `lean`. Com ele, a mistura é de quando o dinheiro não paga em fresco nem a comida até a renda sem a linha (a renda a dias de distância, quando a comida até ela pesa mais
        // que a linha); aqui a renda vem amanhã e esse dinheiro já paga a sacola enxuta (o teste abaixo)
        var c = AtTheCounter(0, lean: false);
        Assert.True(c.BasicPrice > 0 && c.BasicPrice < c.Price && c.Need is > 2 and < 19, $"preço {c.Price}, básico {c.BasicPrice}, até a renda {c.Need}");
        long money = c.Need * c.BasicPrice + 2 * (c.Price - c.BasicPrice);
        var bag = Bag(c, 19, money)!.Value;
        Assert.Equal(2, bag.Fresh); // o fresco até onde o dinheiro dá
        Assert.Equal(c.Need - 2, bag.Paid); // o resto da comida até a renda no básico
        Assert.Equal(0, bag.OnTab);
        Assert.Equal(money, bag.Coins);

        // com dinheiro para a comida até a renda em fresco, leva só ela, em fresco; o resto da lista espera a renda
        var enough = Bag(c, 19, c.Need * c.Price + 1)!.Value;
        Assert.True(enough.Fresh == c.Need && enough.Paid == 0 && enough.OnTab == 0, $"{enough}");

        // a lista do jogador vale como ele pediu: o mesmo dinheiro vai no fresco e no básico para as 19
        var player = Bag(c, 19, money, listed: false)!.Value;
        Assert.Equal(19, player.Fresh + player.Paid + player.OnTab);

        // controle: sem o dado, o dinheiro todo vai no básico (nada fresco), como antes
        var old = AtTheCounter(0, budget: false);
        var before = Bag(old, 19, money)!.Value;
        Assert.Equal(0, before.Fresh);
        Assert.Equal(money / old.BasicPrice, before.Paid);
    }

    /// <summary>#297 (AD-327, <c>untilIncome.lean</c>): o dinheiro não paga em fresco a comida até a renda com a linha da compra grande, mas paga a comida até a renda e a ida depois dela: a sacola leva
    /// essa em fresco e guarda o troco (semente 5: com 15 moedas e a aposentadoria em 1,8 dia ela levava 5 de básico e 4 no fiado). Sem o dado, a mistura de antes.</summary>
    [Fact]
    public void When_the_money_pays_the_food_until_the_pension_without_the_line_she_takes_that_in_fresh_and_keeps_the_change()
    {
        var c = AtTheCounter(0);
        var g = Groceries.RulesOf(c.World)!.Groceries!;
        double days = Shortfall.IncomeInDays(c.World, c.Home, c.Now)!.Value;
        long bare = (long)Math.Ceiling(IncomeBudget.FoodUntil(c.World, g, c.Home, days, 0.5, c.Now, line: false) - 1e-9);
        long money = bare * c.Price + 1;
        Assert.True(bare > 0 && money < c.Need * c.Price, $"até a renda {bare}, com a linha {c.Need}, preço {c.Price}");
        var bag = Bag(c, 19, money)!.Value;
        Assert.Equal((bare, 0L, 0L, bare * c.Price), (bag.Fresh, bag.Paid, bag.OnTab, bag.Coins)); // só a comida até a renda, em fresco; o troco fica

        var player = Bag(c, 19, money, listed: false)!.Value; // a lista do jogador vale como ele pediu
        Assert.Equal(19, player.Fresh + player.Paid + player.OnTab);

        var old = AtTheCounter(0, lean: false); // controle: sem o dado, o fresco até onde o dinheiro dá e o resto no básico
        var before = Bag(old, 19, money)!.Value;
        Assert.True(before.Paid + before.OnTab > 0 && before.Fresh < bare, $"{before}");
    }

    [Fact]
    public void The_trip_brings_home_the_fresh_and_the_basic_the_money_pays()
    {
        // #505 (AD-365): sem a cesta barata do aperto: com ela as 3 unidades frescas custam menos que o preço do balcão e sobra 1 moeda (o fator é medido em FoodKinds505Tests); aqui a conta exata do balcão
        var c = AtTheCounter(0, lean: false, thrift: false); // #297: a mistura sem `lean` (ver acima); a ida leva o que o balcão decide, com ou sem ele
        long money = c.Need * c.BasicPrice + 3 * (c.Price - c.BasicPrice);
        c.Lucia.CreditWallet(new Money(money));
        c.Lucia.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, c.Now);
        c.Lucia.SetBuiltinNeedAtMs("hunger", 60, c.Now);
        var run = Shortfall360Tests.Ctx(c.World);
        Assert.True(Groceries.Shop(c.World, run, c.Lucia, c.Now));
        var house = c.World.Food!.Of(c.Home.Id.Value)!;
        var trip = house.Trip!;
        Assert.Equal(c.Lucia.Id.Value, trip.Npc);
        // #349: com o mesmo dinheiro ela escolhe o supermercado, onde o fresco custa o que o básico custa no bairro: a comida até a aposentadoria vai toda em fresco e o troco fica (o resto da lista espera a renda)
        var store = c.World.FindWorkplace(new WorkplaceId(trip.Store))!;
        long price = store.Prices[Fresh];
        Assert.True(price < c.Price && money >= c.Need * price, $"{store.LocationType.Id} a {price}, no bairro a {c.Price}");
        Groceries.TripEvent(c.World, run, c.Lucia, trip.AtMs, "ga"); // no balcão
        Assert.Equal((c.Need, 0L, 0L), (trip.Carried, trip.Basic, trip.OnTab));
        Assert.Equal(money - c.Need * price, c.Lucia.Wallet.Amount);

        // a ida ao mercado do bairro (a ordem de antes): o fresco e o básico que o dinheiro paga
        var near = AtTheCounter(0, lean: false, thrift: false);
        near.Lucia.CreditWallet(new Money(money));
        near.Lucia.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, near.Now);
        near.Lucia.SetBuiltinNeedAtMs("hunger", 60, near.Now);
        var ctx = Shortfall360Tests.Ctx(near.World);
        Assert.True(Groceries.Shop(near.World, ctx, near.Lucia, near.Now));
        var walk = near.World.Food!.Of(near.Home.Id.Value)!.Trip!;
        walk.Store = near.Store.Id.Value;
        Groceries.TripEvent(near.World, ctx, near.Lucia, walk.AtMs, "ga");
        Assert.Equal((3L, near.Need - 3, 0L), (walk.Carried, walk.Basic, walk.OnTab));
        Assert.Equal(0, near.Lucia.Wallet.Amount);
    }

    /// <summary>#349: a conta do dinheiro vale em qualquer loja. A Dona Lúcia com 40 moedas e 20 de contas que vencem antes da aposentadoria: no supermercado (só o fresco, a 2) ela leva a comida até a renda
    /// e guarda o das contas. Antes, sem o básico na loja, a conta não era feita e a lista da semana levava tudo. Com menos que isso, a comida até a renda vem antes das contas.</summary>
    [Theory]
    [InlineData(40)]
    [InlineData(12)]
    public void The_supermarket_without_the_basic_keeps_the_money_for_the_bills_due_before_the_pension(long money)
    {
        var c = AtTheCounter(money);
        var super = c.World.Workplaces.Single(w => w.LocationType.Id == 6);
        long price = super.Prices[Fresh];
        Assert.True(super.Prices.GetValueOrDefault(Basic) == 0 && price > 0, "o supermercado só vende o fresco");
        var g = Groceries.RulesOf(c.World)!.Groceries!;
        double days = Shortfall.IncomeInDays(c.World, c.Home, c.Now)!.Value;
        var books = c.World.CareersLedger();
        books.Bills.RemoveAll(b => b.Household == c.Home.Id.Value);
        books.Bills.Add(new BillState { Household = c.Home.Id.Value, Bill = "luz", Open = 20, DueMs = c.Now + 6 * (long)WorldMillis.PerHour, NextIssueDay = 1000 });
        Assert.Equal(20, IncomeBudget.BillsBefore(c.World, c.Home, days, c.Now));

        var bag = Shortfall.AtCounter(c.World, g, c.Lucia, c.Home, super, 24, price, money, delivery: false, listed: true, c.Now)!.Value;
        long bare = (long)Math.Ceiling(IncomeBudget.FoodUntil(c.World, g, c.Home, days, 0.5, c.Now, line: false) - 1e-9);
        Assert.True(bag.Fresh > 0 && bag.Paid == 0 && bag.OnTab == 0 && bag.Coins == bag.Fresh * price, $"{bag}");
        if (money == 40) Assert.True(money - bag.Coins >= 20 && bag.Fresh >= bare, $"{bag}, até a renda {bare}"); // a conta fica paga
        else Assert.Equal(Math.Min(bare, money / price), bag.Fresh); // comer até a renda vem antes das contas; nada além disso
    }

    // ---------------- a reserva ----------------

    [Fact]
    public void The_pensioner_keeps_the_food_until_the_pension_and_her_savings_and_the_working_couple_keeps_no_savings()
    {
        var run = Couple(body: false, 10, 280);
        var world = run.World;
        long now = world.CurrentDate.TotalMilliseconds;
        var goals = HomePlan.Of(world)!.Goals!;
        var income = goals.Income!;
        var g = Groceries.RulesOf(world)!.Groceries!;
        var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        var home = world.FindHousehold(lucia.Household!.Value)!;
        var pension = LivingWorld.Simulation.Careers.CareerWork.CatalogOf(world)!.Pension!;
        Assert.Equal(pension.Amount, IncomeBudget.FixedIncome(world, home));
        Assert.Equal(0, IncomeBudget.FixedIncome(world, world.FindHousehold(run.Marina.Household!.Value)!)); // quem trabalha não vive de renda fixa

        double days = Shortfall.IncomeInDays(world, home, now)!.Value;
        double weight = 1;
        foreach (var (trait, w) in income.FixedTraits!) weight += w * (SocialInteractions.Trait(lucia.Personality, trait) - 50) / 50.0;
        weight += income.FixedPerYear * Math.Max(0, lucia.AgeYears(world.CurrentDate) - pension.MinAgeYears);
        double expected = HomePlan.ReserveOf(world, lucia, goals, now) + income.FoodShare * IncomeBudget.FoodUntil(world, g, home, days, 0, now) * Groceries.FreshPrice(world, g)
            + income.FixedKeep * pension.Amount * Math.Max(0, weight);
        Assert.Equal((long)Math.Ceiling(expected), IncomeBudget.SpendingReserve(world, lucia, goals, now));
        Assert.True(IncomeBudget.SpendingReserve(world, lucia, goals, now) > HomePlan.ReserveOf(world, lucia, goals, now));

        var marina = run.Marina; // o casal que trabalha: só a comida até o próximo turno, sem a poupança da renda fixa
        var couple = world.FindHousehold(marina.Household!.Value)!;
        double food = income.FoodShare * IncomeBudget.FoodUntil(world, g, couple, Shortfall.IncomeInDays(world, couple, now)!.Value, 0, now) * Groceries.FreshPrice(world, g);
        Assert.Equal((long)Math.Ceiling(HomePlan.ReserveOf(world, marina, goals, now) + food), IncomeBudget.SpendingReserve(world, marina, goals, now));
    }

    [Theory]
    [InlineData("DayPlan", """{"foodShare": -1}""", "goals.income.foodShare")]
    [InlineData("DayPlan", """{"fixedTraits": {"neuroticism": 0.3}}""", "goals.income.fixedTraits")]
    [InlineData("Shopping", """{"extraDays": 99}""", "shortfall.untilIncome")]
    [InlineData("Shopping", """{"extraDays": 0.5, "waitCovered": 1}""", "shortfall.untilIncome.waitCovered")]
    [InlineData("Shopping", """{"extraDays": 0.5, "lean": "sim"}""", "shortfall.untilIncome.lean")]
    public void A_bad_income_budget_block_fails_the_load(string block, string json, string where)
    {
        var root = SandboxFixtures.Parse();
        var catalog = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        var node = catalog[block]!.DeepClone();
        if (block == "DayPlan") node["goals"]!["income"] = JsonNode.Parse(json);
        else node["shortfall"]!["untilIncome"] = JsonNode.Parse(json);
        root[block] = node;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(where, loaded.Error);
    }
}
