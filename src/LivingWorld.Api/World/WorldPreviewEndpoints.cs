using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using LivingWorld.Api.Packs;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Geography;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Api.World;

public sealed record PreviewWorldRequest(string ScenarioJson, IReadOnlyList<string>? PackIds = null);

public sealed record PreviewCell(int X, int Y, int Terrain, int Biome, int Altitude, bool HasWater, IReadOnlyList<int> Resources);

public sealed record PreviewSettlement(string Name, int X, int Y);

/// <summary>#539 (AD-390): um local de trabalho onde a criação o põe (lote do <c>WorkplacePlacer</c>) e as células que o prédio cobre.</summary>
public sealed record PreviewWorkplace(int LocationTypeId, int X, int Y, IReadOnlyList<PreviewSpot> Footprint);

public sealed record PreviewSpot(int X, int Y);

/// <summary><see cref="Workplaces"/> (#539): vazio quando o rascunho só tem o mapa (o cenário inteiro não valida ainda).</summary>
public sealed record PreviewWorldResponse(
    int Width, int Height, IReadOnlyList<PreviewCell> Cells, IReadOnlyList<PreviewSettlement> Settlements, string SpatialHash,
    IReadOnlyList<PreviewWorkplace> Workplaces);

/// <summary>Preview canônico de cenário: usa o mesmo
/// <see cref="MapScenarioLoader"/> que <c>ScenarioLoaderV2.LoadWorld</c> (via
/// <c>PeriodDefinitionValidator</c>) consome no create — sem isso o World Creator mostra uma
/// aproximação client-side (<c>creatorWorldVisuals.ts</c>) desconectada do mapa real que
/// <c>POST /worlds/create</c> vai produzir para a mesma seed. Read-only: não toca <see cref="WorldHost"/> nem persiste nada
/// (#539: os locais de trabalho saem de um <see cref="WorldState"/> descartável, montado só até eles).</summary>
public static class WorldPreviewEndpoints
{
    public static void MapWorldPreviewEndpoints(this WebApplication app, PackLibrary packs)
    {
        app.MapPost("/worlds/preview", (PreviewWorldRequest request, CancellationToken cancel) =>
        {
            var packed = packs.Apply(request.ScenarioJson, request.PackIds, cancel); // #106: a recusa do pacote já aparece na prévia
            if (!packed.IsSuccess) return Results.BadRequest(packed.Error);
            var whole = packs.Guard(packed.Value!, () => LivingWorld.Simulation.Packs.Arcana.ArcanaGenesis.Expand(packed.Value!.Json)); // #1371: a prévia já mostra o mundo mágico
            if (!whole.IsSuccess) return Results.BadRequest(whole.Error);
            string scenario = whole.Value!;
            var result = packs.Guard(packed.Value!, () => MapScenarioLoader.Load(scenario));
            if (!result.IsSuccess) return Results.BadRequest(result.Error);

            cancel.ThrowIfCancellationRequested();
            var placed = packs.Guard(packed.Value!, () => PlacedWorkplaces(scenario, draft: packed.Value!.Packs.Count == 0, cancel));
            if (!placed.IsSuccess) return Results.BadRequest(placed.Error);

            var map = result.Value!;
            var cells = map.Cells
                .Select(c => new PreviewCell(
                    c.Coord.X, c.Coord.Y, c.Terrain.Id, c.Biome.Id, c.Altitude, c.HasWater,
                    c.Resources.Select(r => r.Id).ToArray()))
                .ToArray();
            var settlements = map.Settlements
                .Select(s => new PreviewSettlement(s.Name, s.Cell.X, s.Cell.Y))
                .ToArray();

            return Results.Ok(new PreviewWorldResponse(map.Width, map.Height, cells, settlements, MapSpatialHash.Compute(map),
                placed.Value!));
        });
    }

    /// <summary>#539 (AD-390): os locais de trabalho como a criação os põe (<see cref="ScenarioLoaderV2.LoadPlan"/>): o ponto autorado é
    /// só o pedido (duas forjas pedidas no miolo saem em dois lotes). Antes a planta desenhava o pedido e as duas caíam na mesma célula.</summary>
    /// <remarks>Pôr os lotes custa o mesmo que na criação (a metrópole ~1 s); a planta é função só do texto do rascunho, então o mesmo
    /// rascunho (Planta → Resumo, Voltar e Avançar) sai da memória. Poucos rascunhos guardados: o assistente só olha um por vez.</remarks>
    public static Result<IReadOnlyList<PreviewWorkplace>> PlacedWorkplaces(string scenarioJson, bool draft, CancellationToken cancel)
    {
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((draft ? "rascunho\n" : "") + scenarioJson)));
        if (PlanCache.TryGetValue(key, out var known)) return Result<IReadOnlyList<PreviewWorkplace>>.Ok(known);
        var plan = draft ? Plan(scenarioJson) : Whole(scenarioJson, cancel);
        // rascunho que o mapa aceita e o cenário inteiro ainda não: a prévia do mapa segue valendo. Com pacote (#106) o cenário já tem de estar inteiro, e o mundo
        // é montado até o fim (~1 s no maior do menu): o que só falha quando as pessoas nascem aparece aqui, não depois do botão Criar
        if (!draft && !plan.IsSuccess) return Result<IReadOnlyList<PreviewWorkplace>>.Fail(plan.Error!);
        var placed = plan.IsSuccess ? Placed(plan.Value!) : [];
        if (PlanCache.Count >= PlanCacheSize) PlanCache.Clear();
        PlanCache[key] = placed;
        return Result<IReadOnlyList<PreviewWorkplace>>.Ok(placed);
    }

    private const int PlanCacheSize = 16;
    private static readonly ConcurrentDictionary<string, IReadOnlyList<PreviewWorkplace>> PlanCache = new();

    /// <summary>O mundo inteiro, uma vez só: os locais de trabalho dele são os da planta. Quem desistiu do pedido para a conta na etapa seguinte.</summary>
    private static Result<WorldState> Whole(string scenarioJson, CancellationToken cancel)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(scenarioJson, progress: _ => cancel.ThrowIfCancellationRequested());
        return loaded.IsSuccess ? Result<WorldState>.Ok(loaded.Value.World) : Result<WorldState>.Fail(loaded.Error!);
    }

    private static Result<WorldState> Plan(string scenarioJson)
    {
        try
        {
            return ScenarioLoaderV2.LoadPlan(scenarioJson);
        }
        catch (Exception e) when (e is InvalidOperationException or System.Text.Json.JsonException or FormatException)
        {
            return Result<WorldState>.Fail(e.Message);
        }
    }

    private static IReadOnlyList<PreviewWorkplace> Placed(WorldState world) =>
        world.Workplaces
            .OrderBy(w => w.Id.Value)
            .Select(w =>
            {
                var building = w.Building is { } id ? world.FindBuilding(id) : null;
                var footprint = building?.Position is { } at
                    ? BuildingFootprintGenerator.Generate(building).Select(c => new PreviewSpot(at.X + c.Cell.X, at.Y + c.Cell.Y)).Distinct().ToArray()
                    : [new PreviewSpot(w.Location.X, w.Location.Y)];
                return new PreviewWorkplace(w.LocationType.Id, w.Location.X, w.Location.Y, footprint);
            })
            .ToArray();
}
