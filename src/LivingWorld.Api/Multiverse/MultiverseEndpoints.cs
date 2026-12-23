using LivingWorld.Api.Admin;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.Multiverse;

/// <summary>Rotas <c>/multiverse/*</c> (#690, contrato no épico #687). Leitura é livre; escrita pede o token de admin ou o poder ou
/// artefato de quem joga. Sem o bloco <c>Multiverse</c> a leitura mostra só o mundo aberto e a escrita responde 409.</summary>
public static class MultiverseEndpoints
{
    public const int DefaultFacts = 100, MaxFacts = 1000;

    public static void MapMultiverseEndpoints(this WebApplication app, MultiverseService multiverse, WorldHost host)
    {
        var group = app.MapGroup("/multiverse");

        group.MapGet("/universes", () => Results.Ok(multiverse.Universes()));

        group.MapGet("/timeline", (Guid? universeId, int? limit) =>
            limit is < 1 or > MaxFacts ? Results.BadRequest(new { error = $"limit: de 1 a {MaxFacts}" })
            : multiverse.Timeline(universeId, limit ?? DefaultFacts) is { } timeline ? Results.Ok(timeline)
            : Results.NotFound(new { error = "universeId: universo desconhecido" }));

        group.MapGet("/jobs/{jobId:guid}", (Guid jobId) => multiverse.Job(jobId) is { } job ? Results.Ok(job) : Results.NotFound());

        group.MapPost("/jump", (JumpRequest request, HttpContext http, IConfiguration config, AdminAuditStore audit) =>
            Write(http, config, audit, host, "multiverse.jump", $"toMs={request.ToMs};enter={request.Enter}",
                () => Reply(multiverse.Jump(request.ToMs, request.Enter, request.Name, "admin"), r => r.Job is not null)));

        group.MapPost("/enter", (EnterRequest request, HttpContext http, IConfiguration config, AdminAuditStore audit) =>
            Write(http, config, audit, host, "multiverse.enter", $"universeId={request.UniverseId}",
                () => Reply(multiverse.Enter(request.UniverseId), job => !job.Done)));

        group.MapPost("/universes", (CreateUniverseRequest request, HttpContext http, IConfiguration config, AdminAuditStore audit) =>
            Write(http, config, audit, host, "multiverse.create", $"name={request.Name}", () => Reply(multiverse.CreateForeign(request), _ => false)));

        group.MapPost("/universes/{id:guid}/pin", (Guid id, PinRequest request, HttpContext http, IConfiguration config, AdminAuditStore audit) =>
            Write(http, config, audit, host, "multiverse.pin", $"universeId={id};pinned={request.Pinned}", () => Reply(multiverse.Pin(id, request.Pinned), _ => false)));
    }

    private static IResult Write(HttpContext http, IConfiguration config, AdminAuditStore audit, WorldHost host, string action, string detail, Func<IResult> run)
    {
        if (AdminEndpoints.Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);
        audit.Append(BranchId.Root, host.Current.CurrentDate.TotalHours, access.Actor, action, "multiverse", detail);
        return run();
    }

    private static IResult Reply<T>(Outcome<T> outcome, Func<T, bool> pending) where T : class =>
        !outcome.Ok ? Results.Json(new { error = outcome.Error }, statusCode: outcome.Status)
        : pending(outcome.Value!) ? Results.Json(outcome.Value, statusCode: StatusCodes.Status202Accepted) : Results.Ok(outcome.Value);
}
