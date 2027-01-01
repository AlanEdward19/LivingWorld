using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Authoring;
using LivingWorld.Api.World;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.Creator;

/// <summary>Um poder pronto para copiar: <see cref="Block"/> é ele em JSON, com a aparência junto.</summary>
public sealed record ReadyPowerResponse(string Id, string Name, string Description, string From, string Type, string Icon, string Block);

/// <summary>Tudo de que a tela precisa para montar um poder, e os prontos para copiar. <see cref="Skipped"/>: o que um pacote trouxe com defeito e ficou de fora.</summary>
public sealed record PowerMakerResponse(PowerMaker Maker, IReadOnlyList<ReadyPowerResponse> Ready, IReadOnlyList<string> Skipped);

public sealed record WeighPowerRequest(string Block);

/// <summary>#1440: o criador de poderes. <c>GET /creator/power-maker</c> dá os cartões, as matérias e os prontos; <c>POST /creator/power-maker/weigh</c> diz o que o poder
/// em construção faz e custa. Nenhum dos dois guarda nada.</summary>
public static class PowerMakerEndpoints
{
    public static void MapPowerMakerEndpoints(this WebApplication app, PowerCatalogService catalog)
    {
        app.MapGet("/creator/power-maker", (WorldHost host, SavedWorldLibrary library) =>
        {
            var skipped = new List<string>();
            var maker = catalog.Maker(skipped);
            lock (library.Gate)
                return Results.Ok(new PowerMakerResponse(maker,
                    [.. catalog.List(host.Current).Select(e => (Entry: e, Block: PowerMaker.Copyable(e))).Where(e => e.Block is not null)
                        .Select(e => new ReadyPowerResponse(e.Entry.Id, e.Entry.Name, e.Entry.Description, e.Entry.From, e.Entry.Type, e.Entry.Icon, e.Block!.ToJsonString()))], skipped));
        }).Produces<PowerMakerResponse>();

        app.MapPost("/creator/power-maker/weigh", (WeighPowerRequest request, WorldHost host) =>
        {
            JsonObject? block;
            try { block = JsonNode.Parse(request.Block ?? "") as JsonObject; }
            catch (JsonException) { block = null; }
            if (block is null) return Results.BadRequest(new { error = "Block: precisa ser um poder em JSON" });
            return Results.Ok(catalog.KnownMaker().Weigh(block, host.Current.Players.StrikeReachM, CreatorBlocks.ErrorOf(CreatorBlocks.Power, request.Block)));
        }).Produces<MakerVerdict>();
    }
}
