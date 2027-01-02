using System.Text.Json.Nodes;
using LivingWorld.Simulation.Packs.Presentation;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#1504: a cara de um bairro é dado (<c>Presentation.districts</c>); errado, recusa com o caminho; sem ele, nada muda.</summary>
public class Districts1504Tests
{
    private static string? Refused(string list) => PresentationLoader.Load(new JsonObject { ["Presentation"] = new JsonObject { ["districts"] = JsonNode.Parse(list) } }) is { IsSuccess: false } no ? no.Error : null;

    [Theory]
    [InlineData("""[{"id":"a","walls":[]}]""", "districts[0].walls")]
    [InlineData("""[{"id":"a","walls":["preto"]}]""", "districts[0].walls[0]")]
    [InlineData("""[{"id":"a","walls":["101010"],"grime":2}]""", "districts[0].grime")]
    [InlineData("""[{"id":"a","walls":["101010"],"gargoyles":1}]""", "districts[0].gargoyles")]
    [InlineData("""[{"id":"a","walls":["101010"]},{"id":"a","walls":["101010"]}]""", "districts")]
    public void A_broken_district_is_refused_with_the_path(string list, string path) => Assert.Contains(path, Refused(list));

    [Fact]
    public void Every_world_can_have_one() => Assert.Null(Refused("""[{"id":"a","x":3,"y":4,"width":20,"depth":30,"walls":["101010","#202020"],"glass":"303030","grime":0.5,"gargoyles":true}]"""));
}
