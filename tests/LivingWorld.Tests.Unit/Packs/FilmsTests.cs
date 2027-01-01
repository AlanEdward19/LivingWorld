using System.Text.Json.Nodes;
using LivingWorld.Simulation.Packs.Presentation;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#1369: os filmes de abertura são dado do cenário (<c>Presentation.films</c>): o que está fora do formato é recusado pelo caminho do campo, e o que passa chega
/// ao cliente como foi escrito.</summary>
public class FilmsTests
{
    private static JsonObject With(string films) => new() { ["Presentation"] = new JsonObject { ["films"] = JsonNode.Parse(films) } };

    private static JsonObject Shot(string fields) => With("[{\"id\": \"a\", \"shots\": [{" + fields + "}]}]");

    [Fact]
    public void A_film_reaches_the_client_as_it_was_written()
    {
        var film = Assert.Single(PresentationLoader.Load(Shot("\"seconds\": 4, \"text\": \"era uma vez\", \"pieces\": [{\"shape\": \"sphere\", \"skin\": \"planet\"}]")).Value!.Films!);
        Assert.Equal("era uma vez", film["shots"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("planet", film["shots"]![0]!["pieces"]![0]!["skin"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("\"seconds\": 90", "seconds")]
    [InlineData("\"musica\": 1", "musica")]
    [InlineData("\"pieces\": [{\"shape\": \"piramide\"}]", "shape")]
    [InlineData("\"pieces\": [{\"color\": \"azul\"}]", "color")]
    [InlineData("\"pieces\": [{\"copies\": {\"count\": 9000}}]", "count")]
    [InlineData("\"people\": [{\"pose\": \"danca\"}]", "pose")]
    [InlineData("\"camera\": {\"from\": [1, 2]}", "from")]
    [InlineData("\"camera\": {\"blur\": 3}", "blur")]
    [InlineData("\"fx\": [{\"effect\": \"nao-existe\"}]", "nao-existe")]
    public void What_does_not_fit_is_refused_by_its_path(string fields, string named)
    {
        var loaded = PresentationLoader.Load(Shot(fields));
        Assert.False(loaded.IsSuccess);
        Assert.Contains("films[0]", loaded.Error);
        Assert.Contains(named, loaded.Error);
    }

    [Theory]
    [InlineData("cradle")]
    [InlineData("carried")]
    [InlineData("beside")]
    [InlineData("ground")]
    public void The_family_poses_are_part_of_the_format(string pose) =>
        Assert.True(PresentationLoader.Load(Shot("\"camera\": {\"blur\": 0.5}, \"people\": [{\"pose\": \"" + pose + "\"}]")).IsSuccess);

    [Fact]
    public void A_film_needs_a_shot_and_its_own_id()
    {
        Assert.False(PresentationLoader.Load(With("""[{"id": "a", "shots": []}]""")).IsSuccess);
        Assert.False(PresentationLoader.Load(With("""[{"id": "a", "shots": [{}]}, {"id": "a", "shots": [{}]}]""")).IsSuccess);
    }

    /// <summary>O herói leva a origem dele para todo mundo que o use; o mundo dele soma o que veio depois.</summary>
    [Fact]
    public void The_origin_travels_with_the_hero()
    {
        var pack = HeroPacksTests.Read("filho-do-poente");
        var alone = PresentationLoader.Load(new JsonObject { ["Presentation"] = pack.Blocks["Presentation"]!.DeepClone() });
        Assert.Equal(["o-fim-do-poente"], alone.Value!.Films!.Select(f => f["id"]!.GetValue<string>()));
        var home = PresentationLoader.Load(JsonNode.Parse(PackFixtures.Read("periods", "campina-do-poente.json"))!.AsObject());
        Assert.Equal(["dezoito-anos-depois"], home.Value!.Films!.Select(f => f["id"]!.GetValue<string>()));
    }
}
