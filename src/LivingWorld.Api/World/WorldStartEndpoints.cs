using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Periods;

namespace LivingWorld.Api.World;

public sealed record StartWorldRequest(string PeriodId, ulong Seed);

public sealed record StartWorldResponse(string PeriodId, ulong Seed, int NpcCount);

/// <summary><c>POST /worlds/start</c> inicializa um
/// mundo a partir de um template já cadastrado (<see cref="IPeriodTemplateRepository"/>) pelo
/// mesmo pipeline de <see cref="WorldStartService"/> — nenhuma regra de bootstrap nova aqui, só
/// tradução request/response e o 404 quando o <c>PeriodId</c> não está registrado.</summary>
public static class WorldStartEndpoints
{
    public static void MapWorldStartEndpoints(this WebApplication app, LivingWorld.Api.Packs.PackLibrary packs)
    {
        app.MapPost("/worlds/start", (StartWorldRequest request, IPeriodTemplateRepository repository) =>
        {
            var payload = repository.FindLatestVersion(request.PeriodId)?.PayloadJson;
            if (payload is not null)
            {
                var opened = packs.Open(payload); // #812: o período com os pacotes que ele pede
                if (!opened.IsSuccess) return Results.BadRequest(opened.Error);
                payload = opened.Value;
            }
            var result = WorldStartService.Start(_ => payload, request.PeriodId, request.Seed);

            if (!result.IsSuccess)
                return Results.NotFound(result.Error);

            var (world, _) = result.Value;
            return Results.Ok(new StartWorldResponse(request.PeriodId, request.Seed, world.Npcs.Count));
        });
    }
}
