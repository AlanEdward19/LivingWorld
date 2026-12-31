using System.Reflection;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Health;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Observation;

namespace LivingWorld.Tests.Unit.Periods;

/// <summary>#112 fatia D: o mundo carregado por JSON recebe as mesmas regras de <c>ScenarioRunner.Create</c> (antes caía em
/// <c>FamilyRules.Disabled</c> e sem ecologia), e os blocos <c>Disease</c>/<c>Climate</c>/<c>Theft</c> (ADR-0043) carregam.</summary>
public class WorldRulesWiringTests
{
    private static JsonObject Default() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(ObservatoryFixture.RepoRoot(), "scenarios", "default.json")))!.AsObject();

    private static WorldState Load(JsonObject root) => ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;

    /// <summary>Propriedades de regra que o <c>Create</c> deixa no padrão e o JSON precisa igualar. As que o JSON declara
    /// (população, economia, necessidades, cidades, etc.) ou que são estado de execução ficam fora, por nome.</summary>
    private static readonly HashSet<string> DeclaredByScenarioOrState =
    [
        "PopulationRules", "NeedsRules", "ActionCatalog", "LifeStageRules", "EconomyRules", "EconomyCatalog", "CityRules",
        "CityCatalog", "RestPlaceCatalog", "HistoryRules", "Extraordinary", "PavingRules", "OntogenyRules", "AppearanceRules",
        "ObjectCatalog", "PopulationCatalog", "Map", "Calendar", "ResourceCatalog", "ProcessRecipes", "DiseaseRules",
        "ClimateRules", "TheftRules", "HearthRules", // #189: o bloco Hearth é opcional; ausente = mundo sem ela
    ];

    [Fact]
    public void Json_world_gets_the_same_default_rules_as_ScenarioRunner_Create_rule_by_rule()
    {
        var root = Default();
        Assert.True(root.Remove("Invention")); // o cenário padrão declara Invention.Cargo (#176); sem o bloco, a regra é a do código
        var json = Load(root);
        var created = ScenarioRunner.Create(1, wildlifeRules: LivingWorld.Domain.Ecology.WildlifeRules.Disabled,
            agricultureRules: LivingWorld.Domain.Economy.AgricultureRules.Default).World; // #167: o JSON não traz os blocos Wildlife e Granary
        Assert.Null(created.PlayerRules); // #1383: a vila de código é o sensor dos hashes e fica sem a regra do corpo; o mundo de cenário nasce com ela, e só com ela a mais
        created.UsePlayers(LivingWorld.Domain.Population.PlayerRules.ForNewWorld(created.PlayerRules));

        var rules = typeof(WorldState).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => (p.Name.EndsWith("Rules") || p.Name.EndsWith("Catalog")) && !DeclaredByScenarioOrState.Contains(p.Name))
            .ToList();
        Assert.Contains(rules, p => p.Name == "FamilyRules");
        Assert.Contains(rules, p => p.Name == "PerfRules");
        Assert.Contains(rules, p => p.Name == "AnimalSpeciesRules");

        foreach (var property in rules)
            Assert.True(RuleEquals(property.GetValue(json), property.GetValue(created)), $"{property.Name} difere entre LoadWorld e Create");
    }

    [Fact]
    public void Default_scenario_turns_on_only_the_cargo_the_haul_and_the_air_of_the_invention_rules()
    {
        var expected = new LivingWorld.Domain.Invention.CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules) with { Haul = new LivingWorld.Domain.Invention.HaulRules(), Air = new LivingWorld.Domain.Invention.AirRules() };
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(expected), System.Text.Json.JsonSerializer.Serialize(Load(Default()).InventionRules));
    }

    private static bool RuleEquals(object? a, object? b)
    {
        if (a is System.Collections.IEnumerable ea && b is System.Collections.IEnumerable eb && a is not string)
            return ea.Cast<object?>().SequenceEqual(eb.Cast<object?>());
        return Equals(a, b);
    }

    [Fact]
    public void Json_world_has_real_family_rules_not_the_disabled_placeholder()
    {
        var family = Load(Default()).FamilyRules;
        Assert.NotEqual(0.0, family.CourtshipThreshold);
        Assert.NotEmpty(family.ConceptionResourceFloor);
        Assert.True(family.MaternalDeathRisk > 0);
    }

    [Fact]
    public void Absent_blocks_leave_disease_and_climate_disabled_and_theft_on_by_default()
    {
        var world = Load(Default());
        Assert.False(world.DiseaseRules.Enabled);
        Assert.False(world.ClimateRules.Enabled);
        Assert.True(world.TheftRules.Enabled); // AD-150: o furto existe sem o cenário declarar
        Assert.Equal(DiseaseRules.Disabled, world.DiseaseRules);
        Assert.Equal(ClimateRules.Disabled, world.ClimateRules);
        Assert.Equal(TheftRules.Default, world.TheftRules);
    }

    [Fact]
    public void Blocks_load_with_their_values()
    {
        var root = Default();
        root["Disease"] = JsonNode.Parse("""{"Enabled":true,"OutbreakPopulationThreshold":20,"OutbreakDailyChance":0.02,"Diseases":[{"Id":3,"ContagionPerContactDay":0.08,"Lethality":0.15,"DurationDays":6,"ImmunityDays":180}]}""");
        root["Climate"] = JsonNode.Parse("""{"Enabled":true,"MinMilli":300,"MaxMilli":1500}""");
        root["Theft"] = JsonNode.Parse("""{"Enabled":true,"DesperateBelow":90,"BaseSuccess":0.7,"GuardProfessionId":4,"GuardEffect":0.3}""");

        var world = Load(root);

        Assert.True(world.DiseaseRules.Enabled);
        Assert.Equal(20, world.DiseaseRules.OutbreakPopulationThreshold);
        Assert.Equal(0.02, world.DiseaseRules.OutbreakDailyChance);
        Assert.Equal(new DiseaseProfile(3, 0.08, 0.15, 6, 180), Assert.Single(world.DiseaseRules.Diseases));
        // AD-180: o clima ligado traz o tempo diário padrão (o sub-bloco Weather é opcional)
        Assert.Equal(new ClimateRules(true, 300, 1500, Weather: WeatherRules.Default), world.ClimateRules);
        Assert.True(world.TheftRules.Enabled);
        Assert.Equal(90, world.TheftRules.DesperateBelow);
        Assert.Equal(0.7, world.TheftRules.BaseSuccess);
        Assert.Equal(4, world.TheftRules.GuardProfessionId);
        Assert.Equal(0.3, world.TheftRules.GuardEffect);
        Assert.Equal(TheftRules.Default.DiscoveryChance, world.TheftRules.DiscoveryChance); // campo ausente usa o padrão
    }

    [Fact]
    public void Climate_weather_block_sets_the_place_and_can_turn_the_daily_weather_off()
    {
        var root = Default();
        root["Climate"] = JsonNode.Parse("""{"Enabled":true,"MinMilli":300,"MaxMilli":1500,"Weather":{"LatitudeDeg":-33.9}}""");
        Assert.Equal(-33.9, Load(root).ClimateRules.Weather!.LatitudeDeg);

        root["Climate"] = JsonNode.Parse("""{"Enabled":true,"MinMilli":300,"MaxMilli":1500,"Weather":{"Enabled":false}}""");
        Assert.False(Load(root).ClimateRules.WeatherOn());
    }

    /// <summary>#309: o planeta declarado no cenário chega ao mundo e impõe o calendário (dia solar, lunações no ano); sem ele, o
    /// calendário de sempre.</summary>
    [Fact]
    public void Climate_weather_planet_reaches_the_world_and_sets_the_calendar()
    {
        var root = Default();
        Assert.Equal(ScenarioRunner.DefaultCalendar, Load(root).Calendar);
        root["Climate"] = JsonNode.Parse("""{"Enabled":true,"Weather":{"Planet":{"YearDays":400,"AxialTiltDeg":30,"Moon":{"SynodicPeriodDays":20}}}}""");
        // AD-293: a semana desse planeta tem 5 dias (um quarto do mês de 20) e o carregador recusa a folga fora dela (a forja folga no
        // índice 6, o da semana de 7): o teste mede o calendário, então a folga vai para o último dia da semana dele
        foreach (var shift in root["Rhythm"]!["Shifts"]!.AsArray().Append(root["Rhythm"]!["DayLabour"]))
            if (shift?["RestWeekdays"] is JsonArray { Count: > 0 }) shift["RestWeekdays"] = new JsonArray(4);
        var world = Load(root);
        Assert.Equal(30, world.ClimateRules.Weather!.Planet!.AxialTiltDeg);
        Assert.Equal(new LivingWorld.Domain.Shared.WorldCalendar(24, 20, 20), world.Calendar);
        Assert.Equal(5, world.Calendar.DaysPerWeek);
    }

    /// <summary>AD-190: o ano de safra do cenário JSON lê média, desvio, persistência e parte comum (antes só a faixa, lida como
    /// uniforme), e os mundos do menu declaram os da vila de código.</summary>
    [Fact]
    public void Climate_block_reads_the_crop_year_distribution_and_the_menu_uses_the_code_village_one()
    {
        var root = Default();
        root["Climate"] = JsonNode.Parse("""{"Enabled":true,"MinMilli":250,"MaxMilli":1500,"MeanMilli":1000,"StdDevMilli":200,"Persistence":0.3,"SharedShare":0.7}""");
        var rules = Load(root).ClimateRules;
        Assert.Equal((1000, 200, 0.3, 0.7), (rules.MeanMilli, rules.StdDevMilli, rules.Persistence, rules.SharedShare));

        var d = ClimateRules.Default;
        foreach (var period in LivingWorld.Api.Periods.DefaultPeriodSeeder.PresetIds)
        {
            var menu = ScenarioLoaderV2.LoadWorld(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor(period)).Value.World.ClimateRules;
            Assert.Equal((d.MinMilli, d.MaxMilli, d.MeanMilli, d.StdDevMilli, d.Persistence, d.SharedShare),
                (menu.MinMilli, menu.MaxMilli, menu.MeanMilli, menu.StdDevMilli, menu.Persistence, menu.SharedShare));
        }
    }

    [Theory]
    [InlineData("Climate", """{"Enabled":true,"StdDevMilli":-1}""", "StdDevMilli")]
    [InlineData("Climate", """{"Enabled":true,"Persistence":1.0}""", "Persistence")]
    [InlineData("Climate", """{"Enabled":true,"Weather":{"MeanTempC":[1,2,3]}}""", "MeanTempC")]
    [InlineData("Climate", """{"Enabled":true,"Weather":{"LatitudeDeg":120}}""", "LatitudeDeg")]
    [InlineData("Climate", """{"Enabled":true,"Weather":{"Planet":{"AxialTiltDeg":120}}}""", "Planet.AxialTiltDeg")]
    [InlineData("Climate", """{"Enabled":true,"Weather":{"Planet":{"Moon":{"SynodicPeriodDays":0}}}}""", "Planet.Moon.SynodicPeriodDays")]
    [InlineData("Disease", """{"Diseases":[]}""", "Disease.Enabled")]
    [InlineData("Disease", """{"Enabled":true,"Diseases":[]}""", "ao menos uma doença")]
    [InlineData("Disease", """{"Enabled":false,"OutbreakDailyChance":2}""", "OutbreakDailyChance")]
    [InlineData("Disease", """{"Enabled":true,"Diseases":[{"Id":1,"ContagionPerContactDay":0.1,"Lethality":0.1,"DurationDays":0,"ImmunityDays":1}]}""", "DurationDays")]
    [InlineData("Disease", """{"Enabled":true,"Diseases":[{"Id":1,"ContagionPerContactDay":0.1,"Lethality":0.1,"DurationDays":2,"ImmunityDays":1},{"Id":1,"ContagionPerContactDay":0.1,"Lethality":0.1,"DurationDays":2,"ImmunityDays":1}]}""", "duplicado")]
    [InlineData("Climate", """{"MinMilli":1}""", "Climate.Enabled")]
    [InlineData("Climate", """{"Enabled":true,"MinMilli":900,"MaxMilli":500}""", "MaxMilli")]
    [InlineData("Disease", """{"Enabled":true,"OutbreakPopulationThreshold":0,"Diseases":[{"Id":1,"ContagionPerContactDay":0.1,"Lethality":0.1,"DurationDays":2,"ImmunityDays":1}]}""", "OutbreakPopulationThreshold")]
    [InlineData("Disease", """{"Enabled":true,"Diseases":[{"Id":1,"ContagionPerContactDay":1.5,"Lethality":0.1,"DurationDays":2,"ImmunityDays":1}]}""", "ContagionPerContactDay")]
    [InlineData("Disease", """{"Enabled":true,"Diseases":[{"Id":1,"ContagionPerContactDay":-0.1,"Lethality":0.1,"DurationDays":2,"ImmunityDays":1}]}""", "ContagionPerContactDay")]
    [InlineData("Disease", """{"Enabled":true,"Diseases":[{"Id":1,"ContagionPerContactDay":0.1,"Lethality":1.5,"DurationDays":2,"ImmunityDays":1}]}""", "Lethality")]
    [InlineData("Disease", """{"Enabled":true,"Diseases":[{"Id":1,"ContagionPerContactDay":0.1,"Lethality":-0.1,"DurationDays":2,"ImmunityDays":1}]}""", "Lethality")]
    [InlineData("Disease", """{"Enabled":true,"Diseases":[{"Id":1,"ContagionPerContactDay":0.1,"Lethality":0.1,"DurationDays":2,"ImmunityDays":-1}]}""", "ImmunityDays")]
    [InlineData("Climate", """{"Enabled":true,"MinMilli":-1,"MaxMilli":900}""", "MinMilli")]
    [InlineData("Theft", """{"Enabled":true,"BaseSuccess":1.5}""", "BaseSuccess")]
    [InlineData("Theft", """{"Enabled":true,"DesperateBelow":101}""", "DesperateBelow")]
    [InlineData("Theft", """{"Enabled":"sim"}""", "Theft.Enabled")]
    public void Invalid_blocks_fail_pointing_at_the_field(string block, string body, string expected)
    {
        var root = Default();
        root[block] = JsonNode.Parse(body);
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(result.IsSuccess);
        Assert.Contains(expected, result.Error);
    }

    [Fact]
    public void Disease_off_block_matches_no_block_hash()
    {
        var plain = Default();
        var off = Default();
        off["Disease"] = JsonNode.Parse("""{"Enabled":false}""");
        off["Climate"] = JsonNode.Parse("""{"Enabled":false}""");
        off["Theft"] = JsonNode.Parse("""{"Enabled":true}"""); // AD-150: sem bloco, o furto é o padrão (ligado)
        var (a, clockA) = ScenarioLoaderV2.LoadWorld(plain.ToJsonString()).Value;
        var (b, clockB) = ScenarioLoaderV2.LoadWorld(off.ToJsonString()).Value;
        clockA.Run(a, 24 * 30);
        clockB.Run(b, 24 * 30);
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(b));
    }
}
