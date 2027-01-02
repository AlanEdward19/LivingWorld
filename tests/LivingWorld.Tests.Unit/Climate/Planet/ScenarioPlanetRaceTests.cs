using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Climate;
using LivingWorld.Simulation.Climate;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Climate.Planet;

/// <summary>#1287: dois mundos criados ao mesmo tempo: quem termina solta o planeta guardado, e o outro, no meio da conta, não pode perder o dele.</summary>
public class ScenarioPlanetRaceTests
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    [Fact]
    public void A_world_that_finishes_does_not_take_the_planet_from_the_one_being_made()
    {
        var root = SandboxFixtures.Parse();
        root["Climate"]!["Weather"]!["Planet"] = JsonNode.Parse("""{ "Tectonics": {}, "Atmosphere": { "Settlement": {} }, "Ocean": {} }""");
        var weather = root["Climate"]!["Weather"]!.Deserialize<WeatherRules>(Json)!;
        var alone = ScenarioPlanet.Settle(root, weather, 11);
        Assert.True(alone.IsSuccess, alone.Error);
        bool done = false;
        var releaser = new Thread(() => { while (!Volatile.Read(ref done)) ScenarioPlanet.Release(); });
        releaser.Start();
        try
        {
            for (int i = 0; i < 20; i++)
            {
                var settled = ScenarioPlanet.Settle(root, weather, 11);
                Assert.True(settled.IsSuccess, settled.Error);
                Assert.Equal((alone.Value!.LatitudeDeg, alone.Value.LongitudeDeg), (settled.Value!.LatitudeDeg, settled.Value.LongitudeDeg));
            }
        }
        finally
        {
            Volatile.Write(ref done, true);
            releaser.Join();
        }
    }
}
