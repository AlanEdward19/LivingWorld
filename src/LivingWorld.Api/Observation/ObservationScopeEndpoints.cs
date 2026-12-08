using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Observation;

namespace LivingWorld.Api.Observation;

/// <summary>Espelha <c>SpaceId</c> do cliente — mesmo vocabulário, sem tradução.</summary>
public sealed record ObservationScopeDto(string Kind, string? CityId = null, string? BuildingId = null);

public sealed record ObservationScopeRequest(string SourceId, ObservationScopeDto? Scope);

/// <summary>Traduz <c>POST /observation/scope</c> para
/// <see cref="ObservationRegistry.SetScope"/>/<see cref="ObservationRegistry.ClearScope"/> —
/// validação de borda na API; heartbeat com timeout configurável remove fontes stale.</summary>
public static class ObservationScopeEndpoints
{
    public static void MapObservationScopeEndpoints(this WebApplication app, WorldHost worldHost)
    {
        var heartbeat = app.Services.GetRequiredService<ObservationHeartbeat>();
        heartbeat.StartPurging(() => worldHost.Current.ObservationRegistry);
        app.Lifetime.ApplicationStopping.Register(heartbeat.Dispose);

        app.MapPost("/observation/scope", (ObservationScopeRequest request) =>
        {
            if (string.IsNullOrWhiteSpace(request.SourceId))
                return Results.BadRequest("sourceId: campo obrigatório ausente ou inválido");

            var world = worldHost.Current;
            var registry = world.ObservationRegistry;

            if (request.Scope is null)
            {
                heartbeat.Apply(registry, request.SourceId, scope: null);
                return Results.Ok();
            }

            var parsed = ParseScope(request.Scope, world);
            if (!parsed.IsSuccess)
            {
                heartbeat.PurgeStale(registry);
                return Results.BadRequest(parsed.Error);
            }

            heartbeat.Apply(registry, request.SourceId, parsed.Value);
            return Results.Ok();
        });
    }

    internal static Result<SpaceScope> ParseScope(ObservationScopeDto dto, WorldState world)
    {
        if (string.IsNullOrWhiteSpace(dto.Kind))
            return Result<SpaceScope>.Fail("scope.kind: campo obrigatório ausente ou inválido");

        return dto.Kind switch
        {
            "World" => Result<SpaceScope>.Ok(SpaceScope.World()),
            "City" => ParseCityScope(dto, world),
            "Building" => ParseBuildingScope(dto, world),
            _ => Result<SpaceScope>.Fail($"scope.kind: valor '{dto.Kind}' inválido"),
        };
    }

    private static Result<SpaceScope> ParseCityScope(ObservationScopeDto dto, WorldState world)
    {
        if (string.IsNullOrWhiteSpace(dto.CityId))
            return Result<SpaceScope>.Fail("scope.cityId: campo obrigatório ausente ou inválido");

        if (!Guid.TryParse(dto.CityId, out var cityGuid))
            return Result<SpaceScope>.Fail($"scope.cityId: valor '{dto.CityId}' inválido");

        var cityId = new CityId(cityGuid);
        var city = world.FindCity(cityId);
        if (city is null || city.MergedIntoCityId is not null)
            return Result<SpaceScope>.Fail($"scope.cityId: cidade {cityId} não encontrada");

        return Result<SpaceScope>.Ok(SpaceScope.City(cityId));
    }

    private static Result<SpaceScope> ParseBuildingScope(ObservationScopeDto dto, WorldState world)
    {
        if (string.IsNullOrWhiteSpace(dto.CityId))
            return Result<SpaceScope>.Fail("scope.cityId: campo obrigatório ausente ou inválido");
        if (string.IsNullOrWhiteSpace(dto.BuildingId))
            return Result<SpaceScope>.Fail("scope.buildingId: campo obrigatório ausente ou inválido");

        if (!Guid.TryParse(dto.CityId, out var cityGuid))
            return Result<SpaceScope>.Fail($"scope.cityId: valor '{dto.CityId}' inválido");
        if (!long.TryParse(dto.BuildingId, out var buildingValue))
            return Result<SpaceScope>.Fail($"scope.buildingId: valor '{dto.BuildingId}' inválido");

        var cityId = new CityId(cityGuid);
        var buildingId = new BuildingId(buildingValue);

        var building = world.FindBuilding(buildingId);
        if (building is null)
            return Result<SpaceScope>.Fail($"scope.buildingId: prédio {buildingId} não encontrado");
        if (building.City != cityId)
            return Result<SpaceScope>.Fail($"scope.buildingId: prédio {buildingId} não pertence à cidade {cityId}");

        return Result<SpaceScope>.Ok(SpaceScope.Building(cityId, buildingId));
    }
}
