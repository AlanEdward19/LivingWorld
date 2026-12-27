using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Infrastructure.Records;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Periods;

/// <summary>Fase 13, T5 (PERIOD-07..10): <c>POST/GET /periods</c>, <c>GET /periods/{id}</c>.
/// Factory própria: registra períodos no catálogo singleton do host — não pode compartilhar
/// a collection de endpoints de leitura.</summary>
public class PeriodsEndpointTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public PeriodsEndpointTests(LivingWorldApiFactory factory) => _factory = factory;

    private static JsonObject FullValidPeriodDefinition()
    {
        string defaultJson = File.ReadAllText(Path.Combine(FindRepoRoot(), "scenarios", "default.json"));
        var root = JsonNode.Parse(defaultJson)!.AsObject();

        root["EconomyEnabled"] = false;
        root["FoodResourceId"] = 1;
        root["WaterResourceId"] = 2;
        root["PriceSensitivity"] = 0.1;
        root["CapacityByResourceLocation"] = new JsonObject();
        root["SpoilagePerDayByResource"] = new JsonObject();
        root["WageByProfession"] = new JsonObject();
        root["PriceFloor"] = new JsonObject();
        root["PriceCeiling"] = new JsonObject();
        root["DemandBaselinePerNpc"] = new JsonObject();
        root["Recipes"] = new JsonObject();
        root["MarketLocationTypeIds"] = new JsonArray();
        root["LocationTypeByProfession"] = new JsonObject();
        root["Workplaces"] = new JsonArray();

        root["CitiesEnabled"] = false;
        root["FoodShortageThreshold"] = 0.1;
        root["HousingShortageThreshold"] = 0.1;
        root["SecurityShortageThreshold"] = 0.1;
        root["EmigrationRatePerDeficitUnit"] = 0.1;
        root["MigrationEmploymentWeight"] = 0.1;
        root["MigrationFoodWeight"] = 0.1;
        root["MigrationSecurityWeight"] = 0.1;
        root["MigrationFamilyTiesWeight"] = 0.1;
        root["FoundingConcentrationThreshold"] = 0.1;
        root["FoundingResourceThreshold"] = 0.1;
        root["FoundingRouteThreshold"] = 0.1;
        root["FoundingDefensibilityThreshold"] = 0.1;
        root["FoundingLeadershipThreshold"] = 0.1;
        root["OrganizationTicks"] = 1;
        root["MaterializationIdleTicksBeforeEligible"] = 1;
        root["BuildingRecipes"] = new JsonObject();
        root["Cities"] = new JsonArray();

        return root;
    }

    private static JsonObject Envelope(string periodId, int version, JsonObject definition, string source = "external-ai") => new()
    {
        ["PeriodId"] = periodId,
        ["Version"] = version,
        ["PeriodDefinition"] = definition,
        ["Source"] = source,
    };

    private static StringContent JsonBody(JsonObject body) =>
        new(body.ToJsonString(), Encoding.UTF8, "application/json");

    [Fact]
    public async Task Post_periods_returns_201_and_registers_a_valid_period()
    {
        var client = _factory.CreateClient();
        // Id único por execução — evita 409 se ConnectionStrings__World apontar pra um db de
        // sessão anterior (run.cmd); o ModuleInitializer limpa isso, mas o id efêmero é cinto.
        string periodId = $"period-{Guid.NewGuid():N}";

        var response = await client.PostAsync("/periods", JsonBody(Envelope(periodId, 1, FullValidPeriodDefinition())));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(periodId, body);
    }

    [Fact]
    public async Task Post_periods_returns_400_with_field_path_for_an_invalid_definition()
    {
        var client = _factory.CreateClient();
        var definition = FullValidPeriodDefinition();
        definition.Remove("Width");

        var response = await client.PostAsync("/periods", JsonBody(Envelope("broken-period", 1, definition)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Width:", body);
    }

    [Fact]
    public async Task Post_periods_returns_409_for_a_duplicate_PeriodId_and_version()
    {
        var client = _factory.CreateClient();
        await client.PostAsync("/periods", JsonBody(Envelope("dup-period", 1, FullValidPeriodDefinition())));

        var response = await client.PostAsync("/periods", JsonBody(Envelope("dup-period", 1, FullValidPeriodDefinition())));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Get_periods_lists_a_registered_period()
    {
        var client = _factory.CreateClient();
        await client.PostAsync("/periods", JsonBody(Envelope("catalog-period", 1, FullValidPeriodDefinition())));

        var response = await client.GetAsync("/periods");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("catalog-period", body);
    }

    // T44b: World Creator precisa saber o tamanho do mapa de um template antes de escolhê-lo, sem
    // baixar o `PeriodDefinition` inteiro primeiro (GET /periods/{id}).

    [Fact]
    public async Task Get_periods_includes_the_map_width_and_height_of_each_template()
    {
        var client = _factory.CreateClient();
        var definition = FullValidPeriodDefinition();
        definition["Width"] = 117; // #468: a vila do default.json fica na célula 60,60: o mapa tem de contê-la
        definition["Height"] = 123;
        await client.PostAsync("/periods", JsonBody(Envelope("sized-period", 1, definition)));

        var response = await client.GetAsync("/periods");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<List<PeriodSummaryResponse>>();
        var summary = Assert.Single(body!, p => p.PeriodId == "sized-period");
        Assert.Equal(117, summary.Width);
        Assert.Equal(123, summary.Height);
    }

    [Fact]
    public async Task Get_periods_by_id_returns_200_with_the_registered_definition()
    {
        var client = _factory.CreateClient();
        await client.PostAsync("/periods", JsonBody(Envelope("detail-period", 1, FullValidPeriodDefinition())));

        var response = await client.GetAsync("/periods/detail-period");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("detail-period", body);
    }

    [Fact]
    public async Task Get_periods_by_id_returns_404_for_an_unregistered_id()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/periods/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // Fase 16 (#64): template salvo antes da validação de tokens não derruba o endpoint.

    [Fact]
    public async Task Get_periods_catalog_of_a_stored_template_that_no_longer_validates_returns_400()
    {
        var definition = FullValidPeriodDefinition();
        definition["Extraordinary"] = JsonNode.Parse("""
            {"Enabled":true,"Descriptors":[{"Id":"velho","Source":"s","Effects":["npc.mana:+5"],
            "Mode":"Active","Reliability":"Guaranteed"}]}
            """);
        using (var scope = _factory.Services.CreateScope())
        {
            var saved = scope.ServiceProvider.GetRequiredService<IPeriodTemplateRepository>().Save(
                new PeriodTemplateRecord
                {
                    PeriodId = "stale-period",
                    Version = 1,
                    PayloadJson = definition.ToJsonString(),
                    CreatedAtUtc = DateTime.UtcNow,
                    Source = "test",
                });
            Assert.True(saved.IsSuccess, saved.Error);
        }

        var response = await _factory.CreateClient().GetAsync("/periods/stale-period/catalog");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("npc.mana:+5", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    // Fase 13, T12 (PERIOD-22..23): catálogo ativo de ids de um período registrado.

    [Fact]
    public async Task Get_periods_catalog_returns_200_with_profession_and_skill_ids()
    {
        var client = _factory.CreateClient();
        var definition = FullValidPeriodDefinition();
        definition["Dynamics"] = new JsonObject
        {
            ["SkillBiases"] = new JsonArray(new JsonObject { ["SkillId"] = 7, ["Weight"] = 1.0 }),
        };
        await client.PostAsync("/periods", JsonBody(Envelope("catalog-endpoint-period", 1, definition)));

        var response = await client.GetAsync("/periods/catalog-endpoint-period/catalog");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<PeriodCatalogResponse>();
        Assert.NotNull(body);
        Assert.Equal("catalog-endpoint-period", body!.PeriodId);
        Assert.Equal([1, 2, 3, 4], body.ProfessionIds); // scenarios/default.json declara ProfessionIds = [1, 2, 3, 4]
        Assert.Equal([7], body.SkillIds);
    }

    /// <summary>#225: o resolvedor de nomes perguntado antes de o período existir não guarda o "sem nomes": gravado o template, o
    /// próximo pedido já diz o ofício (antes o criador seguia com "ofício nº 1" até reiniciar a API).</summary>
    [Fact]
    public async Task Name_resolver_does_not_keep_the_empty_answer_of_a_period_not_yet_saved()
    {
        var resolver = _factory.Services.GetRequiredService<LivingWorld.Api.Visual.Observable.PresentationNameResolver>();
        Assert.Null(resolver.For("late-named-period").Profession(1));

        var definition = FullValidPeriodDefinition();
        definition["Dynamics"] = new JsonObject
        {
            ["ProfessionBiases"] = new JsonArray(new JsonObject { ["ProfessionId"] = 1, ["Weight"] = 1.0, ["Name"] = "Lavrador" }),
        };
        await _factory.CreateClient().PostAsync("/periods", JsonBody(Envelope("late-named-period", 1, definition)));

        Assert.Equal("Lavrador", resolver.For("late-named-period").Profession(1));
    }

    // Fase 13, T14 (PERIOD-19, PERIOD-22..23): nome opcional de profissão/habilidade no catálogo.

    [Fact]
    public async Task Get_periods_catalog_returns_declared_names_and_omits_undeclared_ones()
    {
        var client = _factory.CreateClient();
        var definition = FullValidPeriodDefinition();
        definition["Dynamics"] = new JsonObject
        {
            ["ProfessionBiases"] = new JsonArray(new JsonObject { ["ProfessionId"] = 1, ["Weight"] = 1.0, ["Name"] = "Ferreiro" }),
            ["SkillBiases"] = new JsonArray(new JsonObject { ["SkillId"] = 7, ["Weight"] = 1.0, ["Name"] = "Culinaria" }),
        };
        await client.PostAsync("/periods", JsonBody(Envelope("catalog-named-period", 1, definition)));

        var response = await client.GetAsync("/periods/catalog-named-period/catalog");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<PeriodCatalogResponse>();
        Assert.NotNull(body);
        Assert.Equal("Ferreiro", body!.ProfessionNames[1]);
        Assert.False(body.ProfessionNames.ContainsKey(2)); // ProfessionId 2 existe no catálogo mas não tem Name declarado
        Assert.Equal("Ferreira", body.ProfessionNamesFemale![1]); // #534: sem NameFemale no período do operador, a concordância cobre
        Assert.False(body.ProfessionNamesFemale.ContainsKey(2));
        Assert.Equal("Culinaria", body.SkillNames[7]);
    }

    /// <summary>#534: o período que escreve a forma feminina do ofício a entrega no catálogo (aditivo: o resto do contrato igual) e a ficha a usa.</summary>
    [Fact]
    public async Task Get_periods_catalog_returns_the_feminine_trade_name_the_period_declares()
    {
        var client = _factory.CreateClient();
        var definition = FullValidPeriodDefinition();
        definition["Dynamics"] = new JsonObject
        {
            ["ProfessionBiases"] = new JsonArray(new JsonObject { ["ProfessionId"] = 1, ["Weight"] = 1.0, ["Name"] = "Lavrador", ["NameFemale"] = "Lavradora" }),
        };
        await client.PostAsync("/periods", JsonBody(Envelope("catalog-female-period", 1, definition)));

        var json = System.Text.Json.Nodes.JsonNode.Parse(await client.GetStringAsync("/periods/catalog-female-period/catalog"))!;

        Assert.Equal("Lavrador", (string?)json["professionNames"]!["1"]);
        Assert.Equal("Lavradora", (string?)json["professionNamesFemale"]!["1"]);
        var resolver = _factory.Services.GetRequiredService<LivingWorld.Api.Visual.Observable.PresentationNameResolver>();
        Assert.Equal("Lavradora", resolver.For("catalog-female-period").Profession(1, LivingWorld.Domain.Population.Sex.Female));
        Assert.Equal("Lavrador", resolver.For("catalog-female-period").Profession(1, LivingWorld.Domain.Population.Sex.Male));
    }

    // Fase 15.1, T48 (backend-gaps.md G8): descritores legíveis por categoria no catálogo.

    [Fact]
    public async Task Get_periods_catalog_returns_declared_descriptors()
    {
        var client = _factory.CreateClient();
        var definition = FullValidPeriodDefinition();
        definition["Descriptors"] = new JsonObject
        {
            ["Terrain"] = new JsonArray(new JsonObject
            {
                ["Id"] = 1,
                ["Name"] = "Grama",
                ["Explanation"] = "Terreno fértil comum",
            }),
        };
        await client.PostAsync("/periods", JsonBody(Envelope("catalog-descriptors-period", 1, definition)));

        var response = await client.GetAsync("/periods/catalog-descriptors-period/catalog");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<PeriodCatalogResponse>();
        Assert.NotNull(body);
        var terrain = Assert.Single(body!.Descriptors.Terrain);
        Assert.Equal("Grama", terrain.Name);
        Assert.Equal("Terreno fértil comum", terrain.Explanation);
        Assert.Empty(body.Descriptors.Biome); // não declarado, não inventado
    }

    [Fact]
    public async Task Get_periods_catalog_returns_404_for_an_unregistered_id()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/periods/does-not-exist/catalog");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static string FindRepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln")))
            dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("LivingWorld.sln não encontrado a partir de " + AppContext.BaseDirectory);
    }
}
