using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Api.World;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Integration.Visual;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#308: o cliente recebe o relevo, as grutas, as minas e o corte do chão que o motor usa.</summary>
public class ReliefEndpointsTests : IClassFixture<LivingWorldApiFactory>
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private readonly LivingWorldApiFactory _factory;

    public ReliefEndpointsTests(LivingWorldApiFactory factory) => _factory = factory;

    [Fact]
    public async Task The_mountain_valley_period_creates_a_world_whose_relief_the_client_reads()
    {
        var client = _factory.CreateClient();
        var detail = (await client.GetFromJsonAsync<PeriodDetailResponse>("/periods/vale-da-serra", Web))!;
        Assert.Equal("Vale da serra", detail.Card.Name);
        var created = await client.PostAsJsonAsync("/worlds/create",
            new CreateWorldRequest(detail.PeriodDefinition.GetRawText(), "Vale da serra", "vale-da-serra"), Web);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var g = world.Map.Geology!;

        var relief = (await client.GetFromJsonAsync<ReliefEndpoints.ReliefView>("/world/relief", Web))!;
        Assert.Equal((g.Width, g.Height), (relief.Width, relief.Height));
        var corners = Convert.FromBase64String(relief.Corners);
        Assert.Equal((g.Width + 1) * (g.Height + 1) * 4, corners.Length);
        var peak = world.Map.Cells.Select(c => c.Coord).OrderByDescending(c => g.HeightM(c)).First();
        int corner = peak.Y * (g.Width + 1) + peak.X;
        double drawn = BinaryPrimitives.ReadSingleLittleEndian(corners.AsSpan(corner * 4));
        Assert.InRange(drawn, g.HeightM(peak) - 5, g.HeightM(peak)); // o canto é a média das células em volta do pico
        Assert.True(drawn > 20, $"o pico chega ao cliente com {drawn:F1} m");
        Assert.Equal(g.CaveMouths.Count, relief.CaveMouths.Count);
        Assert.NotEmpty(relief.CaveMouths);
        Assert.Equal(relief.CaveMouths.Count, relief.CaveBeds.Count); // os lugares de dormir, um grupo por boca
        Assert.Contains(relief.CaveBeds, beds => beds.Count > 0);
        var floors = Convert.FromBase64String(relief.CaveFloors);
        var mouth = relief.CaveMouths[0];
        Assert.NotEqual(short.MinValue, BinaryPrimitives.ReadInt16LittleEndian(floors.AsSpan((mouth.Y * g.Width + mouth.X) * 2)));

        var vein = world.Map.Cells.Select(c => c.Coord).First(c => g.VeinAt(c) is { DepthM: < 15 });
        var core = (await client.GetFromJsonAsync<ReliefEndpoints.GroundCoreView>($"/world/ground?x={vein.X}&y={vein.Y}", Web))!;
        Assert.Equal("soil", core.Layers[0].Kind);
        Assert.Contains(core.Layers, l => l is { Kind: "ore", ResourceId: 6 });
        Assert.Contains(core.Layers, l => l.Kind == "rock" && l.Rock is not null);
        for (int i = 1; i < core.Layers.Count; i++) Assert.Equal(core.Layers[i - 1].BottomMeters, core.Layers[i].TopMeters, 2);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/world/ground?x=-1&y=0")).StatusCode);

        var section = (await client.GetFromJsonAsync<ReliefEndpoints.SectionView>($"/world/section?y={vein.Y}", Web))!;
        Assert.Equal(g.Width, section.Columns.Count);
        Assert.Equal(core.Layers.Take(3), section.Columns[vein.X].Layers.Take(3)); // o corte vai mais fundo: só o fim das listas difere
        foreach (var column in section.Columns) Assert.Equal(section.BaseMeters, column.HeightMeters - column.Layers[^1].BottomMeters, 0.3); // todas até a mesma base
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/world/section?y=9999")).StatusCode);

        // a mina aberta aparece com o poço e a boca
        Assert.Empty((await client.GetFromJsonAsync<JsonObject>("/world/mines", Web))!["mines"]!.AsArray());
        var mine = world.Workplaces.Single(w => w.LocationType.Id == 3);
        world.RestoreMines(new LivingWorld.Simulation.Economy.Mining.MineLedger
        {
            Mines = [new() { Workplace = mine.Id.Value, Cuts = [new() { X = vein.X, Y = vein.Y, DepthCm = 400, Ore = 6, Left = 50, Work = 1000, WorkLeft = 250, Shaft = true, SpoilX = vein.X + 5, SpoilY = vein.Y, SpoilCells = 3, SpoilLitres = 6000 },
                // a segunda célula não tem monte: a forma tem de aceitá-la, senão o cliente recusa a resposta inteira e a mina some
                new() { X = vein.X + 1, Y = vein.Y, DepthCm = 400, Ore = 6, Left = 50, Work = 1000 }] },
                new() { Workplace = mine.Id.Value + 1000 }], // sem boca ainda
        });
        var open = (await client.GetFromJsonAsync<JsonObject>("/world/mines", Web))!["mines"]!.AsArray()[0]!;
        Assert.Equal(vein.X, (int)open["mouth"]!["x"]!);
        Assert.Equal(750, (int)open["cuts"]![0]!["dug"]!);
        Assert.Equal(vein.X + 5, (int)open["cuts"]![0]!["heap"]!["x"]!); // o monte onde o motor o pôs, do tamanho do que saiu
        Assert.InRange((double)open["cuts"]![0]!["heap"]!["radiusMeters"]!, 2.0, 2.5);

        // a forma que o cliente confere, tirada deste mundo (num mundo plano as listas vêm vazias)
        foreach (var (name, url) in new[] { ("world-relief", "/world/relief"), ("world-section", $"/world/section?y={vein.Y}"), ("world-ground", $"/world/ground?x={vein.X}&y={vein.Y}") })
            ApiContractTests.AssertMatchesContract($"shape.{name}.json", ApiContractTests.ShapeOf(JsonNode.Parse(await client.GetStringAsync(url))));
        Assert.Empty(ContractShapes.Divergences(JsonNode.Parse(await client.GetStringAsync("/world/mines")), RunningWorldContractTests.Recorded("shape.world-mines.json")));
    }

    [Fact]
    public async Task A_flat_world_answers_no_relief()
    {
        var client = _factory.CreateClient();
        var detail = (await client.GetFromJsonAsync<PeriodDetailResponse>("/periods/vila-pequena", Web))!;
        await client.PostAsJsonAsync("/worlds/create", new CreateWorldRequest(detail.PeriodDefinition.GetRawText(), "plano", "vila-pequena"), Web);
        var relief = (await client.GetFromJsonAsync<ReliefEndpoints.ReliefView>("/world/relief", Web))!;
        Assert.Equal(0, relief.Width);
        Assert.Equal("", relief.Corners);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/world/ground?x=1&y=1")).StatusCode);
    }
}
