using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#382 (AD-313): o caixa da cidade do sandbox. Antes, a "Jardim das Acácias" começava sem moeda (o tesouro só recebia os impostos e as contas a partir do dia 2), a aposentadoria do dia 1 não
/// caía e a primeira só vinha no dia 8; a Dona Lúcia, que conta com a do dia 1 (<c>Shortfall.IncomeInDays</c>), comprava a semana em fresco e, com a despensa curta (5), levava fiado. Agora o período
/// declara o caixa acumulado de antes do dia 0 (<c>Cities[].Treasury</c>, dado): a aposentadoria paga no dia dela, inteira, e ninguém fia. Com a renda em dia, a aposentada em casa o dia todo ia ao
/// mercado pelo fresco a cada dia e meio: a ida rápida só pelo fresco espera <c>topUp.minGapDays</c> desde a última.</summary>
public class CityTreasury382Tests
{
    internal sealed record Fortnight(int Tabs, int Loans, long FirstPensionDay, long FirstPension, long MinTreasury);

    /// <summary>14 dias do sandbox com a despensa curta; <paramref name="treasury"/> nulo = o caixa do período, senão o valor dado. Da Dona Lúcia: o fiado e os empréstimos do aperto, o dia e o valor da
    /// primeira aposentadoria; da cidade: o caixa mínimo.</summary>
    internal static Fortnight Measure(ulong seed, long? treasury, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, root =>
        {
            root["InitialPantryPerMember"] = 5;
            if (treasury is { } t) root["Cities"]![0]!["Treasury"] = t;
            edit?.Invoke(root);
        });
        var world = run.World;
        var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        var city = world.Cities.Single();
        long start = world.CurrentDate.TotalMilliseconds, dayMs = 24L * WorldMillis.PerHour;
        var debts = new HashSet<FoodDebt>(ReferenceEqualityComparer.Instance);
        long firstDay = -1, first = 0, minTreasury = city.Treasury.Amount, seen = -1;
        Live(run, 14, w =>
        {
            minTreasury = Math.Min(minTreasury, city.Treasury.Amount);
            if (w.Food?.Debts is { } open) foreach (var d in open) if (d.Borrower == lucia.Id.Value) debts.Add(d);
            if (w.Careers is { Notices.Count: > 0 } books && books.Notices[^1].Id > seen)
            {
                foreach (var n in books.Notices)
                    if (n.Id > seen && n.Kind == "pension" && n.Npc == lucia.Id.Value && firstDay < 0) (firstDay, first) = ((n.Ms - start) / dayMs, n.Amount);
                seen = books.Notices[^1].Id;
            }
        });
        return new Fortnight(debts.Count(d => d.Tab), debts.Count(d => !d.Tab), firstDay, first, minTreasury);
    }

    [Trait("Speed", "Slow")]
    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void With_the_city_savings_the_first_pension_falls_on_day_one_and_the_short_pantry_needs_no_tab(ulong seed)
    {
        // #349: o caixa vazio sem os lugares novos: o imposto da venda deles já põe 3 moedas no caixa no dia 1 e a aposentadoria "cai" com 3 ou 4 moedas (o braço com o caixa do período é o de hoje)
        var before = Measure(seed, treasury: 0, root => SandboxFixtures.WithoutMealsOut349(root));
        var after = Measure(seed, treasury: null);

        Assert.True(before.FirstPensionDay > 1, $"semente {seed}: o controle (caixa vazio) não atrasou: {before}");
        // #443 (AD-347): na 275, com a fome antes do cuidado, a segunda ida dela cai no dia 6 às 11:10 (antes, no dia 5 às 19:40), com 9 na carteira e 1,7 dia de comida, e a
        // aposentadoria do dia 8 chega antes de a despensa acabar, sem fiado. O fiado do caixa vazio se mede na 11 e na 280 no mundo de hoje e, na 275, no de antes da #443 (o controle a mais)
        // #505 (AD-365): o fiado se mede sem a cesta barata do aperto (com ela, na 11, a pensionista estica o dinheiro até a aposentadoria do dia 8 sem fiar; o aperto é medido em FoodKinds505Tests)
        // #305: na 275, também sem a fé (a hora da reza muda o dia da segunda ida dela, como a #443); na 11 e na 280 o controle fia com ela
        var tab = Measure(seed, treasury: 0, root => { if (seed == 275) { EatBeforeCare443Tests.Pre443(root); SandboxFixtures.WithoutFaith(root); } SandboxFixtures.WithoutThrift505(SandboxFixtures.WithoutMealsOut349(root)); });
        Assert.True(tab.Tabs >= 1, $"semente {seed}: o controle (caixa vazio) não fiou: {tab}");
        Assert.True(after.FirstPensionDay == 1 && after.FirstPension == 150, $"semente {seed}: a primeira aposentadoria {after} (antes {before})");
        Assert.True(after.Tabs == 0 && after.Loans == 0, $"semente {seed}: fiado {after.Tabs}, empréstimo {after.Loans} (antes {before.Tabs}/{before.Loans})");
        Assert.True(after.MinTreasury > 0, $"semente {seed}: o caixa da cidade zerou ({after.MinTreasury})");
    }

    [Fact]
    public void The_period_declares_a_month_of_pensions_in_the_city_savings()
    {
        long treasury = SandboxFixtures.Parse()["Cities"]![0]!["Treasury"]!.GetValue<long>();
        Assert.True(treasury >= 4 * 150, $"o caixa inicial ({treasury}) não cobre um mês da aposentadoria");
    }

    /// <summary>As idas às compras da Dona Lúcia em 14 dias (despensa normal, sem o aluguel como em <c>Groceries298Tests</c>; o mercado, o supermercado e a feira), quantas delas foram só pelo fresco (a
    /// rápida, a feira) com menos de <c>minGapDays</c> da volta da anterior, e a fome mínima de todos.</summary>
    private static (long Runs, int Soon, double MinHunger) Trips(ulong seed, bool gap)
    {
        var run = Couple(body: false, 7, seed, root =>
        {
            root.Remove("Tenancies");
            SandboxFixtures.WithoutHaulChoice(root); // #422: as duas pontas na agenda em que a cadência foi achada (a ida à loja de móveis muda o dia de quem compra); a busca é medida na NpcFetchesFurniture422Tests
            SandboxFixtures.WithoutFaith(root); // #305: a agenda em que a cadência foi achada; em 48 sementes a fé não muda a fome (menor de cada mundo 26,7 sem, 26,6 com)
            SandboxFixtures.WithoutFairSellers(root); // #1027: a feira de sábado na abertura, em que o controle foi achado (a hora de cada casa já afasta a ida da anterior)
            if (!gap) SandboxFixtures.WithoutFreshRunGap(root);
        });
        var world = run.World;
        var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        double minHunger = 100;
        long back = 0;
        int soon = 0;
        Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (w.Food?.Of(lucia.Household!.Value.Value)?.Trip is { Meal: null } t && t.BackMs != back)
            {
                if (back > 0 && !t.Big && t.AtMs - back < 2 * 24L * WorldMillis.PerHour) soon++;
                back = t.BackMs;
            }

            foreach (var n in w.Npcs) if (n.IsAlive && n.Household is not null) minHunger = Math.Min(minHunger, HomeLife.Value(w, n, "hunger", now) ?? 100);
        });
        var a = world.Food!.Of(lucia.Household!.Value.Value)!;
        return (a.BigRuns + a.TopUps + a.FairRuns + a.Deliveries, soon, minHunger); // #349: a ida à feira também é uma ida
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void With_the_pension_on_time_the_pensioner_at_home_does_not_run_to_the_market_every_day_and_a_half_for_fresh_food()
    {
        // #410 (#380: soma de sementes, como Layers361): o controle das sementes do teste acima juntas, com o mesmo limite (mais de 6 idas em 14 dias, em média). Sem a refeição dobrada da despensa a
        // comida dura mais e o controle da semente 11 caiu de 7 para 6 idas; nas três, 6/5/8 sem a espera e 5/5/5 com ela
        // #495 (AD-355): com o mercado na escolha do tempo livre de casa vazia o controle das três ficou 5/6/6 (nenhuma passa de 6) e a espera 5/5/5; a semente 7 (a das medidas do sandbox) entra na
        // soma: 7 sem a espera, 5 com ela. Mais uma semente é mais um braço "com a espera" entre 2 e 6 idas
        // #349: com o supermercado e a feira na conta, a compra grande dura mais e o total de idas do controle já fica em 5 ou 6; o que a espera tira é a ida só pelo fresco logo depois de outra (a rápida na
        // quinta e a feira no sábado, a rápida dois dias depois da feira). É ela que se conta agora, no mundo de hoje: em 12 sementes e todas as casas, 98 idas antes de 2 dias sem a espera e 45 com ela
        ulong[] seeds = [11, 275, 280, 7];
        var before = seeds.Select(s => Trips(s, gap: false)).ToList();
        var after = seeds.Select(s => Trips(s, gap: true)).ToList();
        string table = string.Join(", ", seeds.Select((s, i) => $"{s}: {before[i].Runs} -> {after[i].Runs} idas ({before[i].Soon} -> {after[i].Soon} cedo demais), fome mínima {before[i].MinHunger:F0} -> {after[i].MinHunger:F0}"));

        Assert.True(before.Sum(b => b.Soon) >= 3, $"o controle (sem a espera) não voltou cedo demais pelo fresco: {table}");
        Assert.True(after.All(a => a.Soon == 0), $"com a espera, ninguém volta só pelo fresco antes do prazo: {table}");
        Assert.All(after, a => Assert.InRange(a.Runs, 2L, 6L)); // de 1 a 3 idas por semana (a #328)
        Assert.True(after.Min(a => a.MinHunger) >= before.Min(b => b.MinHunger), $"fome mínima: {table}");
    }

    [Fact]
    public void A_bad_fresh_run_gap_fails_the_load()
    {
        var root = SandboxFixtures.Parse();
        var shopping = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Shopping"]!.DeepClone();
        shopping["groceries"]!["topUp"]!["minGapDays"] = -1;
        root["Shopping"] = shopping;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("topUp.minGapDays", loaded.Error);
    }
}
