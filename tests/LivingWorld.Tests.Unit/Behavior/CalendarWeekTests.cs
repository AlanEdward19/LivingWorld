using System.Text.Json.Nodes;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior;

/// <summary>#282 (AD-293): o dia da semana é regra do calendário, que sai do planeta (#309), não um <c>dia % WeekDays</c> do ritmo. A semana é
/// um quarto do mês (as fases da lua); a folga do lugar, os dias das carreiras e o que acontece "uma vez por semana" leem a mesma semana.</summary>
public class CalendarWeekTests
{
    /// <summary>Planeta de dia de 24 h, ano de 500 dias e lua de 40: 13 meses de 38 dias, semana de 9.</summary>
    private static readonly JsonNode NineDayPlanet = JsonNode.Parse("""{"Enabled":true,"Weather":{"Planet":{"YearDays":500,"Moon":{"SynodicPeriodDays":40}}}}""")!;

    [Fact]
    public void The_week_is_a_quarter_of_the_month_and_comes_from_the_planet()
    {
        Assert.Equal(7, ScenarioRunner.DefaultCalendar.DaysPerWeek);
        Assert.Equal(7, PlanetAstronomy.Calendar(PlanetRules.Earth).DaysPerWeek);
        var nine = PlanetAstronomy.Calendar(PlanetRules.Earth with { YearDays = 500, Moon = new MoonRules { SynodicPeriodDays = 40 } });
        Assert.Equal((38, 9), (nine.DaysPerMonth, nine.DaysPerWeek));
        Assert.Equal(5, PlanetAstronomy.Calendar(PlanetRules.Earth with { YearDays = 400, Moon = new MoonRules { SynodicPeriodDays = 20 } }).DaysPerWeek);
        Assert.Equal((0, 8, 0, 8), (nine.WeekdayOf(0), nine.WeekdayOf(8), nine.WeekdayOf(9), nine.WeekdayOf(-1)));
        Assert.Equal(Enumerable.Range(0, 30).Select(d => d % 7), Enumerable.Range(0, 30).Select(d => ScenarioRunner.DefaultCalendar.WeekdayOf(d))); // a Terra: a semana de sempre
    }

    /// <summary>A forja folga no 7º dia (índice 6) da semana. Na semana de 9 dias do planeta ela folga nos dias 6, 15, 24… e trabalha no 13
    /// (que seria folga numa semana de 7). Controle (a base, <c>dia % 7</c> do ritmo): folgava no 13 e trabalhava no 15.</summary>
    [Fact]
    public void On_a_nine_day_week_the_forge_rests_on_its_own_weekday()
    {
        var root = JsonNode.Parse(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor("vila-pequena"))!.AsObject();
        root["Climate"]!["Weather"]!["Planet"] = NineDayPlanet["Weather"]!["Planet"]!.DeepClone();
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        Assert.Equal(9, world.Calendar.DaysPerWeek);
        int hpd = world.Calendar.HoursPerDay;
        world.CurrentDate = WorldDate.FromHours(world.Calendar, 0);
        var city = world.ActiveCities().First();
        var smith = new Npc(new NpcId(90_001), "Ferreira Galmor", Sex.Female, world.CurrentDate.AddYears(-30), ScenarioRunner.DefaultCulture, city.Location,
            motherId: null, fatherId: null, household: null, health: 100, personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!,
            profession: new ProfessionType(2), currentLocation: city.Location, city: city.Id);
        world.AddNpc(smith);
        smith.Hire(world.Workplaces.First(w => w.LocationType.Id == 2).Id);

        int WorkHours(long day)
        {
            var stage = world.LifeStageRules.LifeStageOf(smith.AgeYears(world.CurrentDate));
            int n = 0;
            for (int h = 0; h < hpd; h++)
                if (CareerRoutine.At(world, smith, world.ActionCatalog, smith.Profession, stage, day * hpd + h) == ActionType.Work) n++;
            return n;
        }

        Assert.Equal(0, WorkHours(6));
        Assert.Equal(0, WorkHours(15));
        Assert.True(WorkHours(13) > 0, "o dia 13 é o 5º da semana de 9: dia de forja");
        Assert.True(WorkHours(14) > 0);
    }

    [Fact]
    public void The_loader_refuses_a_week_in_the_rhythm_and_rest_days_outside_the_calendar_week()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(LivingWorld.Tests.Unit.Observation.ObservatoryFixture.RepoRoot(), "scenarios", "default.json")))!.AsObject();
        Assert.True(ScenarioLoaderV2.LoadWorld(root.ToJsonString()).IsSuccess); // controle: o cenário como está

        var withWeek = root.DeepClone().AsObject();
        withWeek["Rhythm"]!["WeekDays"] = 7;
        var refused = ScenarioLoaderV2.LoadWorld(withWeek.ToJsonString());
        Assert.False(refused.IsSuccess);
        Assert.Contains("Rhythm.WeekDays", refused.Error);

        var fiveDays = root.DeepClone().AsObject(); // lua de 20 dias: meses de 20, semana de 5; a forja folga no índice 6
        fiveDays["Climate"] = JsonNode.Parse("""{"Enabled":true,"Weather":{"Planet":{"YearDays":400,"Moon":{"SynodicPeriodDays":20}}}}""");
        var outside = ScenarioLoaderV2.LoadWorld(fiveDays.ToJsonString());
        Assert.False(outside.IsSuccess);
        Assert.Contains("RestWeekdays", outside.Error);
        foreach (var shift in fiveDays["Rhythm"]!["Shifts"]!.AsArray().Append(fiveDays["Rhythm"]!["DayLabour"]))
            if (shift?["RestWeekdays"] is JsonArray { Count: > 0 }) shift["RestWeekdays"] = new JsonArray(4);
        Assert.True(ScenarioLoaderV2.LoadWorld(fiveDays.ToJsonString()).IsSuccess); // a folga no último dia da semana de 5

        var careers = new CareerCatalog(new CareerRules(WeekDays: 7), [], []);
        Assert.Null(ScenarioLoaderV2.WeekCheck(ScenarioRunner.DefaultCalendar, null, careers));
        Assert.Contains("Careers.rules.weekDays", ScenarioLoaderV2.WeekCheck(new WorldCalendar(24, 38, 13), null, careers));
    }
}
