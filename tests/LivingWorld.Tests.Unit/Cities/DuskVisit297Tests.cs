using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#297 (AD-327): o escuro pesa na visita pela hora e pela distância, não anula a visita curta do começo da noite de quem está só e sentindo falta de gente (o dado <c>custom.duskHours</c>/<c>nearM</c>).
/// Por construção, no mundo do sandbox: logo depois do pôr do sol, perto, a visita de quem está só vale quase a de dia; quem não está só, quem vai longe e quem sai tarde seguem com o <c>darkFactor</c>.</summary>
public class DuskVisit297Tests
{
    [Fact]
    public void Dark_weighs_by_hour_and_distance_for_the_lonely_visit_and_stays_the_custom_otherwise()
    {
        var run = Couple(body: false, 7, 275);
        var world = run.World;
        var custom = new VisitCustom(0.3, 120, 2.5, 30);
        long day = world.CurrentDate.TotalMilliseconds / (world.Calendar.HoursPerDay * WorldMillis.PerHour) * world.Calendar.HoursPerDay * WorldMillis.PerHour;
        long dusk = day + 12 * WorldMillis.PerHour;
        while (!HomeTending.IsDarkAt(world, dusk)) dusk += 60_000L; // o pôr do sol de hoje, pela luz do motor
        long early = dusk + 30 * 60_000L, late = dusk + 3 * WorldMillis.PerHour;

        double near = Visits.DarkFactorOf(world, custom, lonely: true, 20, early);
        Assert.InRange(near, 0.8, 0.95); // meia hora depois do pôr do sol, 20 m: 1 − 0,7 × 0,5/2,5 = 0,86
        Assert.Equal(0.3, Visits.DarkFactorOf(world, custom, lonely: false, 20, early)); // quem não está só: o costume
        Assert.Equal(0.3, Visits.DarkFactorOf(world, custom, lonely: true, 35, early)); // longe: o costume
        Assert.Equal(0.3, Visits.DarkFactorOf(world, custom, lonely: true, 20, late)); // tarde: o costume
        Assert.Equal(0.3, Visits.DarkFactorOf(world, custom with { DuskHours = 0 }, lonely: true, 20, early)); // sem o dado: como antes
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("1", false)]
    public void After_meal_is_a_yes_or_no_in_the_visit_custom(string value, bool loads)
    {
        var root = SandboxFixtures.Parse();
        var social = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!.AsObject();
        social["rules"]!["visits"]!["custom"]!["afterMeal"] = JsonNode.Parse(value);
        root["Social"] = social.DeepClone();
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.Equal(loads, result.IsSuccess);
        if (loads) Assert.True(Visits.RulesOf(result.Value.World)!.Custom!.AfterMeal);
        else Assert.Contains("custom.afterMeal", result.Error);
    }
}
