using System.Text.Json.Nodes;
using LivingWorld.Simulation.Careers;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#694: o empregador guarda uma folga da folha (<c>Careers.rules.cashReserveDays</c>): o mercado que vende para três ou quatro salários não contrata oito, e quem vê o caixa acabar encolhe um por
/// vez, em vez de gastar na folha a moeda que repõe a prateleira e parar de uma vez.</summary>
public class CashReserve694Tests
{
    /// <summary>O sandbox com o caixa do local <paramref name="place"/> em <paramref name="coins"/> e, com <paramref name="rule"/>, a folga de quatro semanas.</summary>
    private static Action<JsonObject> With(int place, long coins, bool rule) => root =>
    {
        root["Workplaces"]![place]!["Treasury"] = coins;
        if (rule) root["Careers"] = new JsonObject { ["rules"] = new JsonObject { ["fragment"] = true, ["cashReserveDays"] = 28 } };
    };

    [Fact]
    public void The_period_changes_one_rule_and_keeps_the_others_of_the_catalog()
    {
        var plain = CareerWork.CatalogOf(Couple(body: false, 7, 275, With(1, 20_000, rule: false)).World)!;
        var own = CareerWork.CatalogOf(Couple(body: false, 7, 275, With(1, 20_000, rule: true)).World)!;
        Assert.Equal((0, 28), (plain.Rules.CashReserveDays, own.Rules.CashReserveDays));
        Assert.Equal((plain.Rules.UnpaidShiftsToLeave, plain.Rules.MinWorkAgeYears, plain.Rules.AlarmLeadHours), (own.Rules.UnpaidShiftsToLeave, own.Rules.MinWorkAgeYears, own.Rules.AlarmLeadHours));
        Assert.Equal(plain.Careers.Select(c => c.Id), own.Careers.Select(c => c.Id));
    }

    /// <summary>O período que muda o bloco <c>Careers</c> ou <c>Shopping</c> herda do catálogo toda chave que não declara, a de hoje e a que vier: sem <c>places</c> o comércio atendia de madrugada e a feira
    /// sumia.</summary>
    [Theory]
    [InlineData("vale-da-brasa")]
    [InlineData("bairro-das-horas")]
    [InlineData("altos-do-varal")]
    [InlineData("campina-do-poente")]
    public void A_period_block_inherits_every_catalog_key_it_does_not_change(string period)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "AGENTS.md"))) dir = dir.Parent;
        string text = File.ReadAllText(Path.Combine(dir.FullName, "scenarios", "periods", period + ".json"));
        var own = JsonNode.Parse(text)!.AsObject();
        var root = JsonNode.Parse(text)!.AsObject();
        Assert.True(LivingWorld.Simulation.Objects.HomeLifeLoader.Extend(root).IsSuccess);
        var plain = JsonNode.Parse(text)!.AsObject(); // o mesmo período sem os blocos dele: o catálogo inteiro
        foreach (string block in new[] { "Careers", "Shopping" }) plain.Remove(block);
        Assert.True(LivingWorld.Simulation.Objects.HomeLifeLoader.Extend(plain).IsSuccess);
        Same("Careers", "rules");
        Same("Shopping", "groceries");
        root = JsonNode.Parse(text)!.AsObject();
        root.Remove("Packs");
        var world = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
        var catalog = CareerWork.CatalogOf(world)!;
        var market = Assert.Single(catalog.Places!, p => p.Name == "Mercado");
        Assert.False(CareerWork.PlaceIsOpen(world, catalog, market.LocationType, 3 * 3_600_000L));
        Assert.True(CareerWork.PlaceIsOpen(world, catalog, market.LocationType, 10 * 3_600_000L));

        void Same(string block, string rules)
        {
            var theirs = plain[block]!.AsObject();
            Assert.True(theirs.Count > 2);
            foreach (var (key, value) in theirs)
            {
                if (key != rules && own[block]![key] is not null) continue;
                if (key != rules) { Assert.True(JsonNode.DeepEquals(value, root[block]![key]), $"{block}.{key}"); continue; }
                foreach (var (rule, set) in value!.AsObject())
                    if (own[block]![rules]![rule] is null) Assert.True(JsonNode.DeepEquals(set, root[block]![rules]![rule]), $"{block}.{rules}.{rule}");
            }
        }
    }

    /// <summary>Quem está no posto quando o caixa não segura a folha termina o turno, recebe as horas e só então sai.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void The_newest_on_shift_is_paid_before_he_goes(int newest)
    {
        var run = Couple(body: false, 7, 275, With(1, 1_200, rule: true));
        var staff = run.World.Careers!.Jobs.Where(j => j.Employer == 1).OrderBy(j => j.Npc).ToList();
        var (goes, stays) = (staff[newest], staff[1 - newest]);
        goes.HiredMs = stays.HiredMs + 1;
        Live(run, 4, w =>
        {
            if (stays.ArriveMs <= 0 || goes.ArriveMs > 0 || !w.Careers!.Jobs.Contains(goes)) return;
            goes.ArriveMs = goes.AwayAppliedMs = w.CurrentDate.TotalMilliseconds; // os dois juntos no posto, e o dele acaba depois
            goes.WorkEndMs = stays.WorkEndMs + 2 * 3_600_000;
        });
        Assert.DoesNotContain(goes, run.World.Careers.Jobs);
        Assert.Equal(0, goes.ArriveMs); // o turno foi fechado, e não cortado
    }

    /// <summary>O mercado já paga o comerciante (6 × 8 × 6 = 288 por semana); com o caixa da tarde (7 × 8 × 6 = 336) a folga de quatro semanas é 2.496.</summary>
    [Theory]
    [InlineData(2_495, true, false)]
    [InlineData(2_496, true, true)]
    [InlineData(2_495, false, true)]
    public void A_market_opens_a_job_only_with_cash_for_the_whole_payroll(long coins, bool rule, bool open)
    {
        var run = Couple(body: false, 7, 275, With(0, coins, rule));
        Assert.Equal(open, CareerWork.Vacancies(run.World, run.Marina).Any(v => v.Career.Id == "caixa"));
    }

    /// <summary>O escritório paga 640 por semana a dois; com 1.200 no caixa (menos de duas semanas) sai um só, e o outro segue pago por inteiro.</summary>
    [Fact]
    public void An_employer_running_out_of_cash_lets_the_newest_go_and_pays_the_other()
    {
        var (left, shortPaid) = Office(rule: true);
        var (control, _) = Office(rule: false);
        Assert.Equal(2, control);
        Assert.Equal(1, left);
        Assert.Equal(0, shortPaid);
    }

    /// <summary>Quem sai é quem foi contratado por último, e não quem contou menos turnos: com a contagem empatada ninguém era o mais novo na hora em que o próprio turno acabava, e o mercado secava com os quatro.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_one_who_goes_is_the_last_one_hired_whatever_the_shift_count(bool lowerIdIsNewer)
    {
        var run = Couple(body: false, 7, 275, With(1, 1_200, rule: true));
        var staff = run.World.Careers!.Jobs.Where(j => j.Employer == 1).OrderBy(j => j.Npc).ToList();
        var (newer, older) = lowerIdIsNewer ? (staff[0], staff[1]) : (staff[1], staff[0]);
        newer.HiredMs = older.HiredMs + 1;
        newer.Shifts = older.Shifts + 50;
        Live(run, 4, _ => { });
        Assert.Equal(older, Assert.Single(run.World.Careers.Jobs, j => j.Employer == 1));
    }

    /// <summary>O último assalariado sai antes de o caixa zerar: a semana seguinte dele não cabe mais, e ninguém trabalha de graça para descobrir isso.</summary>
    [Fact]
    public void The_last_one_goes_when_the_next_week_does_not_fit_in_the_cash()
    {
        var run = Couple(body: false, 7, 275, With(1, 700, rule: true));
        Live(run, 8, _ => { });
        Assert.DoesNotContain(run.World.Careers!.Jobs, j => j.Employer == 1);
        Assert.DoesNotContain(run.World.Careers.Notices, n => n.Kind == "wage-short");
        Assert.True(run.World.Workplaces[1].Treasury.Amount > 0);
    }

    /// <summary>A loja com caixa para duas semanas do marceneiro chama o marceneiro (a encomenda paga as horas dele), e não o vendedor.</summary>
    [Fact]
    public void A_shop_short_of_cash_still_calls_the_one_whose_work_pays_for_itself()
    {
        var run = Couple(body: false, 7, 275, With(3, 1_000, rule: true));
        run.World.Careers!.Jobs.RemoveAll(j => j.Career == "marcenaria");
        run.Marina.GainSkill(new LivingWorld.Domain.Population.Skills.SkillType(CareerWork.CatalogOf(run.World)!.Find("marcenaria")!.SkillId!.Value), 90, 100);
        var open = CareerWork.Vacancies(run.World, run.Marina).Where(v => v.Employer.Id.Value == 3).Select(v => v.Career.Id).ToList();
        Assert.Contains("marcenaria", open);
        Assert.DoesNotContain("vendas", open);
    }

    /// <summary>O último contratado que não aparece no posto (doente, de folga) sai no fim do turno do colega: esperar o turno dele deixava a escola pagar oito até o caixa zerar.</summary>
    [Fact]
    public void The_newest_goes_even_when_he_is_not_working_that_day()
    {
        var run = Couple(body: false, 7, 275, With(1, 1_200, rule: true));
        var staff = run.World.Careers!.Jobs.Where(j => j.Employer == 1).OrderBy(j => j.Npc).ToList();
        staff[1].HiredMs = staff[0].HiredMs + 1;
        Live(run, 2, w => staff[1].ShiftDay = w.CurrentDate.TotalMilliseconds / (24 * 3_600_000L)); // o dia dele já passou: não sai de casa
        Assert.Equal(staff[0], Assert.Single(run.World.Careers.Jobs, j => j.Employer == 1));
    }

    /// <summary>A loja não põe em estoque as duas semanas de salário do marceneiro (2 × 7 × 8 × 6 = 672); sem a regra, o fornecedor leva quase tudo.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_shop_does_not_spend_the_craftsmans_wage_on_stock(bool rule)
    {
        var run = Couple(body: false, 7, 275, With(3, 700, rule));
        var shop = run.World.Workplaces[3];
        run.World.Careers!.Jobs.RemoveAll(j => j.Employer == 3);
        foreach (var (kind, had) in shop.Stock.ToList()) if (had > 0) shop.Withdraw(kind, had);
        long day = 24 * 3_600_000L;
        LivingWorld.Simulation.Objects.Groceries.Hourly(run.World, 420 * day + 6 * 3_600_000L); // às 6h de um dia em que todo fornecedor entrega
        Assert.Equal(rule, shop.Treasury.Amount >= 672);
    }

    private static (int Jobs, int ShortPaid) Office(bool rule)
    {
        var run = Couple(body: false, 7, 275, With(1, 1_200, rule));
        Live(run, 4, _ => { });
        return (run.World.Careers!.Jobs.Count(j => j.Employer == 1), run.World.Careers.Notices.Count(n => n.Kind == "wage-short"));
    }
}
