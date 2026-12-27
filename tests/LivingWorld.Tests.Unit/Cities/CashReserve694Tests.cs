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

    private static (int Jobs, int ShortPaid) Office(bool rule)
    {
        var run = Couple(body: false, 7, 275, With(1, 1_200, rule));
        Live(run, 4, _ => { });
        return (run.World.Careers!.Jobs.Count(j => j.Employer == 1), run.World.Careers.Notices.Count(n => n.Kind == "wage-short"));
    }
}
