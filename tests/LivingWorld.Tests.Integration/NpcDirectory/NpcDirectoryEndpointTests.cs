using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.NpcDirectory;

/// <summary>godot-api-readiness C7–C10: <c>GET /npcs</c> — lista paginada de NPCs vivos.</summary>
public class NpcDirectoryEndpointTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public NpcDirectoryEndpointTests(LivingWorldApiFactory factory) => _factory = factory;

    private CityId SeedCity(params string[] names) => SeedCity(deadNames: [], names);

    private CityId SeedCity(string[] deadNames, string[] names)
    {
        using var scope = _factory.Services.CreateScope();
        var world = scope.ServiceProvider.GetRequiredService<WorldState>();
        var city = new City(world.NextCityId(), new CellCoord(0, 0), 0, null, AggregatePopulationPool.Empty);
        world.AddCity(city);
        foreach (var name in names)
        {
            var npc = new Npc(
                world.NextNpcIdAndAdvance(), name, Sex.Female, WorldDate.Epoch(new WorldCalendar(24, 30, 12)), new CultureId(1),
                new CellCoord(0, 0), motherId: null, fatherId: null, household: null, health: 100,
                personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!,
                profession: new ProfessionType(1), currentLocation: new CellCoord(0, 0), city: city.Id);
            world.AddNpc(npc);
        }
        foreach (var name in deadNames)
        {
            var dead = new Npc(
                world.NextNpcIdAndAdvance(), name, Sex.Male, WorldDate.Epoch(new WorldCalendar(24, 30, 12)), new CultureId(1),
                new CellCoord(0, 0), motherId: null, fatherId: null, household: null, health: 100,
                personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!,
                profession: new ProfessionType(1), currentLocation: new CellCoord(0, 0), city: city.Id);
            world.AddNpc(dead);
            dead.Die(WorldDate.Epoch(new WorldCalendar(24, 30, 12)));
        }
        return city.Id;
    }

    private async Task<JsonElement> GetPage(string query)
    {
        var response = await _factory.CreateClient().GetAsync($"/npcs?{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task City_filter_returns_living_sorted()
    {
        var city = SeedCity("Caio", "Ana", "Bia");
        var empty = SeedCity();

        var page = await GetPage($"cityId={city.Value}");
        var names = page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()).ToArray();
        var emptyPage = await GetPage($"cityId={empty.Value}");

        Assert.Equal(new[] { "Ana", "Bia", "Caio" }, names);
        Assert.Equal(3, page.GetProperty("total").GetInt32());
        Assert.Equal(0, emptyPage.GetProperty("items").GetArrayLength());
        Assert.Equal(0, emptyPage.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Dead_npcs_are_excluded_and_name_ties_break_by_id()
    {
        var city = SeedCity(deadNames: ["Zed"], names: ["Bia"]);
        // Dois "Ana": o de id MAIOR entra primeiro na lista do mundo, então só o desempate por id os ordena.
        long highId, lowId;
        using (var scope = _factory.Services.CreateScope())
        {
            var world = scope.ServiceProvider.GetRequiredService<WorldState>();
            var low = world.NextNpcIdAndAdvance();
            var high = world.NextNpcIdAndAdvance();
            lowId = low.Value;
            highId = high.Value;
            foreach (var id in new[] { high, low })
                world.AddNpc(new Npc(
                    id, "Ana", Sex.Female, WorldDate.Epoch(new WorldCalendar(24, 30, 12)), new CultureId(1),
                    new CellCoord(0, 0), motherId: null, fatherId: null, household: null, health: 100,
                    personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!,
                    profession: new ProfessionType(1), currentLocation: new CellCoord(0, 0), city: city));
        }

        var page = await GetPage($"cityId={city.Value}");
        var items = page.GetProperty("items").EnumerateArray().ToArray();

        Assert.Equal(3, page.GetProperty("total").GetInt32());
        Assert.DoesNotContain(items, i => i.GetProperty("name").GetString() == "Zed");
        Assert.Equal(
            new[] { lowId, highId },
            items.Where(i => i.GetProperty("name").GetString() == "Ana")
                .Select(i => i.GetProperty("id").GetProperty("value").GetInt64()).ToArray());
        Assert.Equal(city.Value.ToString(), items[0].GetProperty("cityId").GetProperty("value").GetString());
    }

    [Fact]
    public async Task Query_is_case_insensitive()
    {
        var city = SeedCity("Ana", "ANA", "Bia");

        var page = await GetPage($"cityId={city.Value}&q=ana");

        Assert.Equal(2, page.GetProperty("total").GetInt32());
        Assert.All(page.GetProperty("items").EnumerateArray(),
            i => Assert.Equal("ana", i.GetProperty("name").GetString()!.ToLowerInvariant()));
    }

    [Theory]
    [InlineData("take=201")]
    [InlineData("skip=-1")]
    [InlineData("take=0")]
    public async Task Invalid_paging_returns_400(string query)
    {
        var response = await _factory.CreateClient().GetAsync($"/npcs?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>#225: a lista do observador filtra por ofício, pelo que a pessoa faz e por onde está, e cada linha traz ofício e
    /// idade para distinguir nomes parecidos.</summary>
    [Fact]
    public async Task Filters_by_profession_action_and_place_and_tells_age_and_profession()
    {
        var city = SeedCity("Alina", "Alkara", "Bebel"); // nascidos agora: crianças
        using (var scope = _factory.Services.CreateScope())
        {
            var world = scope.ServiceProvider.GetRequiredService<WorldState>();
            world.AddNpc(new Npc( // um adulto artesão (nasceu 30 anos antes do começo)
                world.NextNpcIdAndAdvance(), "Alor", Sex.Male, world.CurrentDate.AddYears(-30), new CultureId(1),
                new CellCoord(0, 0), motherId: null, fatherId: null, household: null, health: 100,
                personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!,
                profession: new ProfessionType(2), currentLocation: new CellCoord(0, 0), city: city));
            var people = world.Npcs.Where(n => n.City == city).ToDictionary(n => n.Name);
            people["Bebel"].SwitchProfession(new ProfessionType(2)); // a criança com o ofício guardado não conta como artesã
            people["Alina"].SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Sleep, 0);
            people["Alkara"].SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Work, 0);
        }

        var crafters = await GetPage($"cityId={city.Value}&professionId=2");
        var sleeping = await GetPage($"cityId={city.Value}&action=1");
        var all = await GetPage($"cityId={city.Value}");
        string where = all.GetProperty("items")[0].GetProperty("place").GetString()!; // todos na mesma célula: o mesmo lugar
        var same = await GetPage($"cityId={city.Value}&place={where}");

        Assert.Equal(new[] { "Alor" }, crafters.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()));
        Assert.Equal(new[] { "Alina" }, sleeping.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()));
        Assert.Equal(4, same.GetProperty("total").GetInt32());
        Assert.Contains(where, new[] { "street", "elsewhere" }); // sem casa nem emprego: rua ou prédio de outro
        var items = all.GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("name").GetString()!);
        Assert.Equal(30, items["Alor"].GetProperty("ageYears").GetInt32());
        Assert.Equal(2, items["Alor"].GetProperty("professionId").GetInt32());
        Assert.False(items["Bebel"].TryGetProperty("profession", out var childJob) && childJob.ValueKind == JsonValueKind.String,
            "a criança não aparece com ofício na lista");
        var bad = await _factory.CreateClient().GetAsync($"/npcs?place=lua");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    /// <summary>#96: a lista filtrada por um ofício traz também quem exerce um que nasceu dele.</summary>
    [Fact]
    public async Task Filter_by_profession_also_finds_who_practises_a_trade_born_of_it()
    {
        const int born = 1_000_000;
        var city = SeedCity();
        using (var scope = _factory.Services.CreateScope())
        {
            var world = scope.ServiceProvider.GetRequiredService<WorldState>();
            world.TradesToWrite().Trades.Add(new() { ProfessionId = born, SkillId = born, FromProfessionId = 2, LocationTypeId = 2, Key = "place:2|skills:0+7" });
            foreach (var (name, profession) in new[] { ("Alor", 2), ("Beno", born), ("Caio", 1) })
                world.AddNpc(new Npc(
                    world.NextNpcIdAndAdvance(), name, Sex.Male, world.CurrentDate.AddYears(-30), new CultureId(1),
                    new CellCoord(0, 0), motherId: null, fatherId: null, household: null, health: 100,
                    personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!,
                    profession: new ProfessionType(profession), currentLocation: new CellCoord(0, 0), city: city));
        }
        async Task<string[]> Names(int id) =>
            [.. (await GetPage($"cityId={city.Value}&professionId={id}")).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()!)];

        Assert.Equal(["Alor", "Beno"], await Names(2));
        Assert.Equal(["Beno"], await Names(born));
    }

    /// <summary>#532 (AD-375): quem o motor deixa sem ofício (a criança abaixo da idade de ofício) chega à lista sem id de ofício.</summary>
    [Fact]
    public async Task A_person_without_a_trade_has_no_profession_id()
    {
        var city = SeedCity("Dora"); // com o ofício 1 que o SeedCity dá
        using (var scope = _factory.Services.CreateScope())
        {
            var world = scope.ServiceProvider.GetRequiredService<WorldState>();
            world.AddNpc(new Npc(
                world.NextNpcIdAndAdvance(), "Cora", Sex.Female, world.CurrentDate.AddYears(-2), new CultureId(1),
                new CellCoord(0, 0), motherId: null, fatherId: null, household: null, health: 100,
                personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!,
                profession: ProfessionType.None, currentLocation: new CellCoord(0, 0), city: city));
        }

        var items = (await GetPage($"cityId={city.Value}")).GetProperty("items").EnumerateArray()
            .ToDictionary(i => i.GetProperty("name").GetString()!);

        Assert.False(items["Cora"].TryGetProperty("professionId", out var id) && id.ValueKind == JsonValueKind.Number,
            "a criança de 2 anos sem ofício não leva professionId: " + items["Cora"]);
        Assert.Equal(1, items["Dora"].GetProperty("professionId").GetInt32());

        // #1424: o cliente confere a página contra a forma gravada; a que não previa o nulo derrubava a lista inteira
        var shape = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(Visual.ApiContractTests.FindRepoRoot(), "tests", "contracts", "shape.npc-directory.json")))!;
        var page = System.Text.Json.Nodes.JsonNode.Parse(await _factory.CreateClient().GetStringAsync($"/npcs?cityId={city.Value}"));
        Assert.Empty(Visual.ContractShapes.Divergences(page, shape));
    }

    [Fact]
    public async Task Total_ignores_paging()
    {
        var city = SeedCity(Enumerable.Range(0, 8).Select(i => $"N{i}").ToArray());

        var first = await GetPage($"cityId={city.Value}&skip=0&take=1");
        var later = await GetPage($"cityId={city.Value}&skip=5&take=50");

        Assert.Equal(8, first.GetProperty("total").GetInt32());
        Assert.Equal(8, later.GetProperty("total").GetInt32());
        Assert.Equal(1, first.GetProperty("items").GetArrayLength());
        Assert.Equal(3, later.GetProperty("items").GetArrayLength());
    }
}
