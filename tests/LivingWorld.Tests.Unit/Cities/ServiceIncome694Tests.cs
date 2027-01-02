using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#694 (ADR-0090): o escritório vende para fora do mapa as horas que alguém cumpriu, e a escola recebe da bolsa da cidade por aluno. A moeda só muda de mão.</summary>
public class ServiceIncome694Tests
{
    private const int Office = 1, School = 2;

    private static Action<JsonObject> With(bool sales = false, bool school = false, int fromAge = 0, double share = 1) => root =>
    {
        var careers = new JsonObject { ["rules"] = new JsonObject { ["fragment"] = true } };
        if (sales) careers["outsideSales"] = new JsonArray(new JsonObject { ["career"] = "escritorio", ["markup"] = 1.5, ["fundsShare"] = share });
        if (school) careers["publicServices"] = new JsonArray(new JsonObject { ["employerType"] = 3, ["perPerson"] = 40, ["everyDays"] = 7, ["firstDay"] = 1, ["minAgeYears"] = fromAge, ["maxAgeYears"] = 150 });
        root["Careers"] = careers;
    };

    /// <summary>Quatro dias com a bolsa da cidade em <paramref name="purse"/>; devolve quanto o caixa do local andou e o que ele pagou de salário (o que o pessoal dele ganhou).</summary>
    private static (long Till, long Wages, WorldState World) Days(int place, long purse, Action<JsonObject> edit, bool nobody = false)
    {
        var run = Couple(body: false, 7, 275, edit);
        var world = run.World;
        world.ActiveCities().First().CreditTreasury(new Money(purse));
        if (nobody) world.Careers!.Jobs.RemoveAll(j => j.Employer == place);
        long till = world.Workplaces[place].Treasury.Amount, earned = Earned(world, place);
        if (nobody) for (int hour = 0; hour < 96; hour++) { run.Clock.Tick(world); world.Careers!.Jobs.RemoveAll(j => j.Employer == place); }
        else Live(run, 4, _ => { });
        return (world.Workplaces[place].Treasury.Amount - till, Earned(world, place) - earned, world);
    }

    private static long Earned(WorldState world, int place) => world.Careers!.Jobs.Where(j => j.Employer == place).Sum(j => j.Earned);

    [Fact]
    public void The_office_is_paid_from_outside_for_the_hours_somebody_worked()
    {
        var (without, wages, _) = Days(Office, 50_000, With());
        Assert.True(wages > 0, "ninguém trabalhou: o teste não mediu nada");
        Assert.Equal(-wages, without); // sem a regra, só sai
        var (with, sameWages, world) = Days(Office, 50_000, With(sales: true));
        long billed = with + sameWages, clerk = world.Careers!.Jobs.Where(j => j is { Employer: Office, Career: "escritorio" }).Sum(j => j.Earned);
        Assert.True(clerk > 0 && clerk < sameWages, "o vigia ganha e não vende serviço");
        Assert.InRange(billed, clerk * 3 / 2 - 4, clerk * 3 / 2); // 1,5 vez o salário de quem vende, e só dele
    }

    [Fact]
    public void An_empty_office_or_an_outside_without_coins_pays_nothing()
    {
        Assert.Equal(0, Days(Office, 50_000, With(sales: true), nobody: true).Till);
        var (till, wages, _) = Days(Office, 0, With(sales: true, share: 0.000001)); // a economia de fora não tem o que pagar
        Assert.Equal(-wages, till);
    }

    [Fact]
    public void The_city_pays_the_school_for_each_enrolled_person_and_nothing_without_them()
    {
        var (without, wages, _) = Days(School, 50_000, With());
        Assert.Equal(-wages, without);
        var (with, paid, world) = Days(School, 50_000, With(school: true));
        Assert.Equal(40L * world.AliveNpcIndex.Alive.Count, with + paid); // um dia de repasse
        var (none, spent, _) = Days(School, 50_000, With(school: true, fromAge: 149));
        Assert.Equal(-spent, none);
    }

    /// <summary>A bolsa paga a aposentadoria e o serviço público antes de gastar com os de fora: o que está guardado para eles não entra em <c>OutsideFunds</c>.</summary>
    [Fact]
    public void The_outside_spends_only_what_the_city_does_not_owe()
    {
        var plain = Couple(body: false, 7, 275, With()).World;
        var school = Couple(body: false, 7, 275, With(school: true)).World;
        foreach (var world in new[] { plain, school }) world.ActiveCities().First().CreditTreasury(new Money(50_000));
        long due = 40L * school.AliveNpcIndex.Alive.Count;
        Assert.Equal(CareerWork.OutsideFunds(plain, plain.ActiveCities().First()) - due, CareerWork.OutsideFunds(school, school.ActiveCities().First()));
    }

    [Theory]
    [InlineData("outsideSales", """[{"career":"nenhum","markup":1.5,"fundsShare":1}]""")]
    [InlineData("outsideSales", """[{"career":"escritorio","markup":0,"fundsShare":1}]""")]
    [InlineData("publicServices", """[{"employerType":3,"perPerson":0,"everyDays":7,"minAgeYears":6,"maxAgeYears":17}]""")]
    [InlineData("publicServices", """[{"employerType":3,"perPerson":40,"everyDays":7,"minAgeYears":18,"maxAgeYears":17}]""")]
    [InlineData("publicServices", """[{"employerType":3,"perPerson":40,"everyDays":7,"minAgeYears":6,"maxAgeYears":17,"consults":"sim"}]""")]
    public void Bad_data_is_refused_with_the_field_that_is_wrong(string block, string json)
    {
        var root = SandboxFixtures.Parse();
        root["Careers"] = new JsonObject { ["rules"] = new JsonObject { ["fragment"] = true }, [block] = JsonNode.Parse(json) };
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains($"Careers.{block}[0]", loaded.Error);
    }
}
