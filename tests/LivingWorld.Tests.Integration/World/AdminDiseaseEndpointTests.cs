using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using LivingWorld.Domain.History;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Integration.Visual;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#166: <c>POST /admin/diseases</c> solta uma doença no mundo e <c>/admin/diseases/what-if</c> a corre numa cópia.</summary>
public class AdminDiseaseEndpointTests : IClassFixture<LivingWorldApiFactory>
{
    private const string Profile = "\"Profile\":{\"ContagionPerContactDay\":0.3,\"Lethality\":0.2,\"DurationDays\":8,\"ImmunityDays\":300,\"Route\":\"Respiratory\"}";

    private readonly LivingWorldApiFactory _factory;

    public AdminDiseaseEndpointTests(LivingWorldApiFactory factory)
    {
        _factory = factory;
        _factory.ResetCanonicalWorld();
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");
    private WorldState World => _factory.Services.GetRequiredService<WorldHost>().Current;
    private string Hash() => WorldSnapshot.CanonicalHash(World);

    [Fact]
    public async Task Without_the_token_both_routes_answer_403_and_a_bad_body_400_and_the_world_stays_as_it_was()
    {
        string before = Hash();
        var anyone = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await anyone.PostAsync("/admin/diseases", Json($"{{{Profile}}}"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anyone.PostAsync("/admin/diseases/what-if", Json($"{{{Profile}}}"))).StatusCode);

        var admin = _factory.CreateAdminClient();
        foreach (string body in new[] { "{}", "{\"DiseaseId\":99999}", "{\"Profile\":{\"Lethality\":0.2}}", $"{{{Profile},\"City\":\"lugar nenhum\"}}" })
        {
            var refused = await admin.PostAsync("/admin/diseases", Json(body));
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.NotNull(JsonNode.Parse(await refused.Content.ReadAsStringAsync())!["error"]);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/admin/diseases/what-if", Json($"{{{Profile},\"days\":9999}}"))).StatusCode);
        Assert.Equal(before, Hash());
    }

    [Fact]
    public async Task A_disease_released_by_the_admin_enters_the_world_the_history_and_the_audit()
    {
        var admin = _factory.CreateAdminClient();
        long person = World.AliveNpcIndex.Alive[0].Id.Value;
        var response = await admin.PostAsync("/admin/diseases", Json($"{{{Profile},\"NpcId\":{person}}}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.StartsWith("tosse", body["name"]!.GetValue<string>());
        int disease = body["diseaseId"]!.GetValue<int>();
        Assert.True(World.IsInfected(new LivingWorld.Domain.Shared.NpcId(person), disease));
        var events = _factory.Services.GetRequiredService<BufferingWorldEventSink>().DrainAll();
        var introduced = Assert.Single(events, e => e.Kind == WorldEventKind.DiseaseIntroduced);
        var city = World.FindNpc(new LivingWorld.Domain.Shared.NpcId(person))!.City;
        Assert.Equal(city.Value.ToString(), LivingWorld.Api.Visual.Observable.EventInvolvementReader.Read(World, introduced).CityId); // o evento diz onde
        Assert.Contains("disease.introduce", await admin.GetStringAsync("/admin/audit"));
        ApiContractTests.AssertMatchesContract("shape.admin-disease.json", ApiContractTests.ShapeOf(body));
    }

    [Fact]
    public async Task The_what_if_answers_both_futures_and_leaves_the_hash_alone()
    {
        var admin = _factory.CreateAdminClient();
        string before = Hash();
        var response = await admin.PostAsync("/admin/diseases/what-if", Json($"{{{Profile},\"Cases\":3,\"days\":6}}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Equal(0, body["without"]!["cases"]!.GetValue<int>());
        Assert.True(body["with"]!["cases"]!.GetValue<int>() >= 3);
        Assert.Equal(before, Hash());
        ApiContractTests.AssertMatchesContract("shape.admin-disease-what-if.json", ApiContractTests.ShapeOf(body));
    }
}
