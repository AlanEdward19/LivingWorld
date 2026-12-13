using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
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

    internal sealed record Month(int Short14, int Short30, int Debts, int LateLight, long MinWallet, long At14, long At30, int LuciaGoals, int OtherGoals);

    /// <summary>30 dias do sandbox; da Dona Lúcia: as idas ao mercado em que o dinheiro não pagou a comida em fresco (o básico, o fiado) até o dia 14 e até o 30, as dívidas do aperto, a conta de luz
    /// atrasada ou cortada, a carteira mínima e nos dias 14 e 30, e os dias de compra de meta dela e das outras casas. <paramref name="emptyCity"/> (#382): a cidade sem caixa, o mundo em que o
    /// orçamento foi medido (a aposentadoria do dia 1 não caía e a primeira vinha no dia 8).</summary>
    internal static Month Measure(ulong seed, bool budget, long extra = 0, bool emptyCity = false)
    {
        var run = Couple(body: false, 7, seed, root =>
        {
            if (!budget) SandboxFixtures.WithoutIncomeBudget(root);
            if (emptyCity) SandboxFixtures.WithoutCityTreasury(root);
        });
        var world = run.World;
        var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        long home = lucia.Household!.Value.Value;
        if (extra > 0) lucia.CreditWallet(new Money(extra));
        long start = world.CurrentDate.TotalMilliseconds, dayMs = 24L * WorldMillis.PerHour;
        var shortTrips = new Dictionary<long, long>(); // a ida (chegada) e o dia
        var debts = new HashSet<FoodDebt>(ReferenceEqualityComparer.Instance);
        var goals = new HashSet<(long House, long Day)>();
        long min = long.MaxValue, at14 = -1;
        int late = 0;
        Live(run, 30, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            min = Math.Min(min, lucia.Wallet.Amount);
            if (at14 < 0 && now - start >= 14 * dayMs) at14 = lucia.Wallet.Amount;
            if (w.Food?.Of(home) is { Trip: { Done: true } t } && t.Basic + t.OnTab > 0) shortTrips[t.AtMs] = (t.AtMs - start) / dayMs;
            if (w.Food?.Debts is { } open) foreach (var d in open) if (d.Borrower == lucia.Id.Value) debts.Add(d);
            if (w.Careers?.BillOf(home, "luz") is { } luz && (luz.Fee > 0 || luz.Cut)) late++;
            if (w.Careers?.GoalsBought is { } bought) foreach (var g in bought) goals.Add((g.Household, g.Day));
        });
        return new Month(shortTrips.Values.Count(d => d < 14), shortTrips.Count, debts.Count, late, min, at14, lucia.Wallet.Amount,
            goals.Count(g => g.House == home), goals.Count(g => g.House != home));
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void In_fourteen_and_thirty_days_the_pensioner_always_has_money_for_the_market_and_the_light_and_the_other_houses_keep_their_goals()
    {
        ulong[] seeds = [275, 11, 280, 5];
        var before = seeds.Select(s => Measure(s, budget: false, emptyCity: true)).ToList();
        var after = seeds.Select(s => Measure(s, budget: true, emptyCity: true)).ToList();

        Assert.True(before.Sum(m => m.Short30) >= 3, $"o controle quase não foi ao mercado sem dinheiro para o fresco ({string.Join(",", before.Select(m => m.Short30))})");
        // #297 (#380: soma de sementes): a regra não tira metas das outras casas, com a mesma comparação (a soma com a regra não fica abaixo da do controle), agora em 12 sementes: as quatro de cima
        // e mais oito, só para esta guarda. Por semente, a 275 oscilava com um passatempo: a ida da aposentada que espera a renda (waitCovered) muda uns 7 minutos o dia do vendedor, o sorteio do
        // passatempo cai em outro intervalo e ele caminha em vez de olhar a loja (a planta do impulso, uma meta a menos, com mais dinheiro na carteira). Em 4 sementes essa moeda decidia o teste
        // (56 contra 55); em 12 a guarda mede o efeito da regra, não o sorteio de um passatempo: 163 com a regra contra 159 no controle.
        ulong[] more = [6, 7, 8, 9, 10, 12, 13, 14];
        var otherBefore = before.Select(m => m.OtherGoals).Concat(more.Select(s => Measure(s, budget: false, emptyCity: true).OtherGoals)).ToList();
        var otherAfter = after.Select(m => m.OtherGoals).Concat(more.Select(s => Measure(s, budget: true, emptyCity: true).OtherGoals)).ToList();
        Assert.True(otherAfter.Sum() >= otherBefore.Sum(), $"as outras casas compraram {string.Join(",", otherAfter)} metas (antes {string.Join(",", otherBefore)})");
        for (int i = 0; i < seeds.Length; i++)
        {
            var (b, a) = (before[i], after[i]);
            Assert.True(a.Short14 == 0 && a.Short30 == 0, $"semente {seeds[i]}: {a.Short14}/{a.Short30} idas no aperto em 14/30 dias (antes {b.Short14}/{b.Short30})");
            Assert.Equal(0, a.Debts); // nem fiado nem empréstimo
            Assert.Equal(0, a.LateLight); // a luz sempre paga em dia
            Assert.True(a.MinWallet > 0 && a.At14 > 0 && a.At30 > 0, $"semente {seeds[i]}: carteira mínima {a.MinWallet}, dia 14 {a.At14}, dia 30 {a.At30}");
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
    private static Counter AtTheCounter(long money, bool budget = true)
    {
        var b = Shortfall360Tests.Penniless(budget ? null : root => SandboxFixtures.WithoutIncomeBudget(root));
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
        var c = AtTheCounter(0);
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

    [Fact]
    public void The_trip_brings_home_the_fresh_and_the_basic_the_money_pays()
    {
        var c = AtTheCounter(0);
        long money = c.Need * c.BasicPrice + 3 * (c.Price - c.BasicPrice);
        c.Lucia.CreditWallet(new Money(money));
        c.Lucia.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, c.Now);
        c.Lucia.SetBuiltinNeedAtMs("hunger", 60, c.Now);
        var run = Shortfall360Tests.Ctx(c.World);
        Assert.True(Groceries.Shop(c.World, run, c.Lucia, c.Now));
        var house = c.World.Food!.Of(c.Home.Id.Value)!;
        var trip = house.Trip!;
        Assert.Equal(c.Lucia.Id.Value, trip.Npc);
        Groceries.TripEvent(c.World, run, c.Lucia, trip.AtMs, "ga"); // no balcão
        Assert.Equal(3, trip.Carried);
        Assert.Equal(c.Need - 3, trip.Basic);
        Assert.Equal(0, trip.OnTab);
        Assert.Equal(0, c.Lucia.Wallet.Amount);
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
