using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Behavior;

/// <summary>#606: a cama acompanha o pôr do sol dentro de limites do dado (<c>Rhythm.Light</c>), por fase da vida, e na noite longa se levanta com a luz.
/// Controle de cada um: o mesmo ritmo sem o bloco.</summary>
public class BedBySunset606Tests
{
    private static LivingRhythmRules Rhythm(double sunrise, double sunset, RhythmLight? light) =>
        ScenarioRunner.DefaultLivingRhythm with { FallbackSunriseHour = sunrise, FallbackSunsetHour = sunset, Light = light, DayLabour = null }; // como nos mundos do menu

    /// <summary>Quando a pessoa de traços médios deita e levanta (horas do dia, no passo fino), sem tempo no mundo: a luz é a do dado.</summary>
    private static (double Bed, double Wake) Night(int age, LivingRhythmRules rhythm)
    {
        var world = ScenarioRunner.Create(1, initialPopulation: 0, actionCatalog: ScenarioRunner.DefaultActionCatalog with { Rhythm = rhythm }).World;
        world.CurrentDate = world.CurrentDate.AddHours((24 - world.CurrentDate.Hour) % 24);
        world.TickDeltaMs = 1000;
        var city = world.ActiveCities().First();
        var npc = new Npc(new NpcId(1001), "p1 Galmor", Sex.Female, world.CurrentDate.AddYears(-age), ScenarioRunner.DefaultCulture, city.Location,
            motherId: null, fatherId: null, household: null, health: 100, personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!,
            profession: ProfessionType.None, currentLocation: city.Location, city: city.Id);
        world.AddNpc(npc);
        var stage = world.LifeStageRules.LifeStageOf(age);
        long noon = (world.CurrentDate.TotalHours + 12) * WorldMillis.PerHour, step = WorldMillis.PerHour / 12;
        ActionType At(long ms) => PersonalRhythm.AtMs(world, npc, rhythm, null, stage, ms);
        long bed = noon;
        while (At(bed) != ActionType.Sleep) bed += step;
        long wake = bed;
        while (At(wake) == ActionType.Sleep) wake += step;
        return ((bed - noon) / (double)WorldMillis.PerHour + 12, (wake - noon) / (double)WorldMillis.PerHour - 12);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(30)]
    [InlineData(75)]
    public void In_the_clear_night_of_summer_everyone_stays_up_later_but_keeps_the_least_sleep(int age)
    {
        var (bed, wake) = Night(age, Rhythm(4, 21, ScenarioRunner.DefaultLight));
        var (bedBlind, wakeBlind) = Night(age, Rhythm(4, 21, null));
        Assert.True(bed > bedBlind + 0.5, $"deita {bed:F2}, sem o bloco {bedBlind:F2}");
        Assert.True(wake >= wakeBlind - 0.1, $"levanta {wake:F2}, sem o bloco {wakeBlind:F2}"); // nunca perde o sono da manhã por ter ficado de pé
        var rule = ScenarioRunner.DefaultLight.Stages.Single(s => s.Stage == ScenarioRunner.DefaultLifeStageRules.LifeStageOf(age));
        Assert.True(24 - bed + wake >= rule.MinSleepHours - 0.2, $"dorme {24 - bed + wake:F2}");
    }

    /// <summary>A noite curta do verão descansa: em julho a vila levanta com o sono de quem não segue a luz (controle: o mesmo mundo sem o bloco), quase ninguém exausto, e
    /// chega ao turno na mesma hora. Sem o acerto das horas dormidas, quem levantava antes do fim da ação não recuperava nada.</summary>
    [Theory]
    [InlineData(21)]
    [InlineData(22)]
    public void The_short_night_of_summer_still_rests(int seed)
    {
        SleepWatch July(bool light)
        {
            var (world, clock) = MenuWorlds.Load("cidade-media", (ulong)seed, root => { if (!light) root["Rhythm"]!.AsObject().Remove("Light"); });
            clock.Run(world, 180 * 24);
            return new SleepWatch(world, clock).Watch(5);
        }

        var lit = July(true);
        var blind = July(false);
        Assert.True(lit.SleepOnWaking >= blind.SleepOnWaking - 3, $"sono ao acordar {lit.SleepOnWaking:F1}, sem o bloco {blind.SleepOnWaking:F1}");
        Assert.True(lit.Tired <= 0.03 * lit.Wakes, $"{lit.Tired} de {lit.Wakes} levantaram com menos de 50");
        Assert.True(lit.HoursPerDay is > 5 and < 8, $"dorme {lit.HoursPerDay:F2} h");
        Assert.True(Math.Abs(lit.Arrival - blind.Arrival) < 0.5, $"chega ao turno às {lit.Arrival:F2}, sem o bloco {blind.Arrival:F2}");
        Assert.True(lit.Health >= blind.Health - 1, $"saúde {lit.Health:F1}, sem o bloco {blind.Health:F1}");
    }

    [Fact]
    public void The_bed_follows_the_sunset_through_the_year()
    {
        double Bed(double sunset) => Night(30, Rhythm(24 - sunset, sunset, ScenarioRunner.DefaultLight)).Bed;
        Assert.True(Bed(20) < Bed(20.5) && Bed(20.5) < Bed(21), $"{Bed(20):F2} {Bed(20.5):F2} {Bed(21):F2}");
    }

    [Fact]
    public void In_the_long_night_of_winter_a_child_is_up_with_the_light()
    {
        var (_, wake) = Night(8, Rhythm(8.2, 15.8, ScenarioRunner.DefaultLight));
        var (_, blind) = Night(8, Rhythm(8.2, 15.8, null));
        Assert.True(wake < blind - 0.4, $"levanta {wake:F2}, sem o bloco {blind:F2}");
    }

    [Theory]
    [InlineData(0.0, 6.0, "LongNightHours")]
    [InlineData(8.0, 9.0, "MinSleepHours")]
    public void Bad_light_data_names_the_field(double longNight, double minSleep, string field)
    {
        var rules = ScenarioRunner.DefaultLivingRhythm with { Light = new RhythmLight([new(LifeStage.Adult, 1, minSleep)], longNight) };
        Assert.Contains($"Rhythm.Light", rules.Validate().Error);
        Assert.Contains(field, rules.Validate().Error);
    }

    [Fact]
    public void The_menu_worlds_carry_the_light_and_the_code_scenario_stays_as_it_was()
    {
        Assert.Null(ScenarioRunner.DefaultLivingRhythm.Light);
        Assert.False(JsonSerializer.SerializeToNode(ScenarioRunner.DefaultLivingRhythm)!.AsObject().ContainsKey("Light"));
        foreach (var id in LivingWorld.Api.Periods.DefaultPeriodSeeder.PresetIds)
            Assert.True(JsonNode.Parse(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor(id))!["Rhythm"]?["Light"]?["Stages"] is JsonArray { Count: 3 }, id);
    }
}
