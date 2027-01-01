using System.Text.Json.Nodes;
using LivingWorld.Api.Admin;
using LivingWorld.Api.Players;
using LivingWorld.Api.World;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Authoring;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.Authoring;

public sealed record PowerCommandRequest(string PowerId, string? Origin = null, string? Mastery = null);

/// <summary>#1368: o catálogo inteiro, com as origens possíveis e se quem pergunta pode dar poderes neste servidor.
/// <see cref="Has"/>: com <c>?npc=</c>, os poderes que essa pessoa já tem. <see cref="Types"/>: os grupos da lista, em ordem. <see cref="Skipped"/>: o que um
/// pacote ou modelo trouxe e não deu para ler, com o motivo. #1435: <see cref="MayArrive"/>: se quem pergunta pode criar um personagem com poderes;
/// <see cref="MasteryMax"/>: até que domínio (vazio: não se escolhe).</summary>
public sealed record PowerCatalogResponse(bool MayGive, IReadOnlyList<PowerOriginView> Origins, IReadOnlyList<PowerCatalogEntry> Powers, IReadOnlyList<string> Has,
    IReadOnlyList<PowerType> Types, IReadOnlyList<string> Skipped, IReadOnlyList<PowerMasteryLevel> Mastery,
    bool MayArrive, string MasteryMax); // Mastery (#1444): os níveis de domínio, do mais baixo ao mais alto

/// <summary><see cref="Mastery"/> (#1435): o nível com que o motor começa quem ganha um poder assim; vazio num mundo sem níveis.</summary>
public sealed record PowerOriginView(string Id, string Name, string Description, string Mastery);

public sealed record InvokePowerRequest(
    string PowerId, long? TargetNpcId = null, CellCoord? TargetCell = null,
    ResolutionResult? Resolution = null);
public sealed record BreakRelationshipsRequest(long OtherNpcId);
public sealed record ForceActionRequest(ActionType Action);

public static class AuthoringEndpoints
{
    public static void MapAuthoringEndpoints(this WebApplication app, PowerCatalogService catalog)
    {
        app.MapGet("/authoring/extraordinary/catalog", (WorldHost host) =>
            Results.Ok(host.Current.Extraordinary.Descriptors));

        // #1368: todos os poderes que se pode dar aqui, venham do mundo, dos pacotes ou do jogador
        app.MapGet("/powers/catalog", (HttpContext http, IConfiguration config, long? npc, WorldHost host, SavedWorldLibrary library) =>
        {
            var skipped = new List<string>();
            lock (library.Gate)
                return Results.Ok(new PowerCatalogResponse(catalog.MayGive(http, config),
                    [.. PowerCatalogData.Embedded.Origins.Select(o => new PowerOriginView(o.Id, o.Name, o.Description, PowerMastery.StartFor(host.Current, o.Born)))], catalog.List(host.Current, skipped),
                    npc is { } id && host.Current.CarrierOf(new NpcId(id)) is { } carrier ? carrier.PowerIds : [], PowerCatalogData.Embedded.Types, skipped, PowerMastery.Shown(host.Current).Levels,
                    catalog.MayArrive(http, config, host.Current), catalog.MasteryMax(http, config, host.Current)));
        }).Produces<PowerCatalogResponse>();

        // Sem origem é o comando antigo do operador, sobre um poder que o mundo já tem; com ela, o poder pode vir do catálogo e vira fato na vida da pessoa.
        app.MapPost("/authoring/npcs/{id:long}/extraordinary/grant",
            (HttpContext http, IConfiguration config, long id, PowerCommandRequest request, WorldHost host, SimulationHost simulation, SavedWorldLibrary library,
                WorldAuthoringService commands, PlayerCommandGateway gateway, AdminAuditStore audit) =>
                request is { Mastery: not null, Origin: null } && catalog.MayGive(http, config)
                    ? Results.BadRequest(new { error = "mastery: só vale com origin; sem ela o poder chega como o mundo o dá" })
                    : Conduct(http, config, simulation, host, library, catalog, audit, "power.give", $"{id}|{request.PowerId}", () => request.Origin is { } origin
                    ? gateway.GivePower(Actor(http), new NpcId(id), request.PowerId, origin, catalog.ParcelOf(host.Current, request.PowerId), request.Mastery)
                    : commands.Grant(host.Current, new NpcId(id), request.PowerId)));

        app.MapPost("/authoring/npcs/{id:long}/extraordinary/revoke",
            (HttpContext http, IConfiguration config, long id, PowerCommandRequest request, WorldHost host, SimulationHost simulation, SavedWorldLibrary library,
                PlayerCommandGateway gateway, AdminAuditStore audit) =>
                Conduct(http, config, simulation, host, library, catalog, audit, "power.take", $"{id}|{request.PowerId}",
                    () => gateway.TakePower(Actor(http), new NpcId(id), request.PowerId)));

        app.MapPost("/authoring/npcs/{id:long}/extraordinary/invoke",
            (long id, InvokePowerRequest request, WorldHost host, WorldAuthoringService commands) =>
                ResultOf(commands.Invoke(
                    host.Current, new NpcId(id), request.PowerId,
                    new NpcId(request.TargetNpcId ?? id), request.TargetCell, request.Resolution)));

        app.MapPut("/authoring/npcs/{id:long}/personality",
            (long id, PersonalityValues request, WorldHost host, WorldAuthoringService commands) =>
                ResultOf(commands.RewritePersonality(host.Current, new NpcId(id), request)));

        app.MapPost("/authoring/npcs/{id:long}/relationships/break",
            (long id, BreakRelationshipsRequest request, WorldHost host, WorldAuthoringService commands) =>
                ResultOf(commands.BreakRelationships(host.Current, new NpcId(id), new NpcId(request.OtherNpcId))));

        app.MapPost("/authoring/npcs/{id:long}/action",
            (long id, ForceActionRequest request, WorldHost host, WorldAuthoringService commands) =>
                ResultOf(commands.ForceAction(host.Current, new NpcId(id), request.Action)));

        // Criação ao vivo (ADR-0033): corpo = item do cenário; só com X-Admin-Token, auditada, recusada em pausa de admin.
        app.MapPost("/authoring/households", (
            HttpContext http, IConfiguration config, JsonObject body, WorldHost host, SimulationHost simulation,
            WorldAuthoringService commands, AdminAuditStore audit) =>
            LiveCreate(http, config, simulation, host, audit, "authoring.household",
                () => commands.CreateHousehold(host.Current, body)));

        app.MapPost("/authoring/workplaces", (
            HttpContext http, IConfiguration config, JsonObject body, WorldHost host, SimulationHost simulation,
            WorldAuthoringService commands, AdminAuditStore audit) =>
            LiveCreate(http, config, simulation, host, audit, "authoring.workplace",
                () => commands.CreateWorkplace(host.Current, body)));
    }

    private static string Actor(HttpContext http) => http.Request.Headers[AdminEndpoints.ActorHeader].FirstOrDefault() is { Length: > 0 } actor ? actor : "local";

    /// <summary>#1368: o que só quem conduz o mundo faz, sob a trava dele e na auditoria; a pausa de admin segura o de todos.</summary>
    private static IResult Conduct<T>(
        HttpContext http, IConfiguration config, SimulationHost simulation, WorldHost host, SavedWorldLibrary library, PowerCatalogService catalog, AdminAuditStore audit,
        string action, string what, Func<Result<T>> command)
    {
        if (catalog.Refusal(http, config) is { } refused) return refused;
        if (simulation.AdminPause is not null)
            return Results.Json(new { error = "o mundo está em pausa de admin" }, statusCode: StatusCodes.Status409Conflict);
        lock (library.Gate)
        {
            var result = command();
            audit.Append(BranchId.Root, host.Current.CurrentDate.TotalHours, Actor(http), action, what, result.IsSuccess ? "ok" : $"rejected: {result.Error}");
            return ResultOf(result);
        }
    }

    private static IResult LiveCreate<T>(
        HttpContext http, IConfiguration config, SimulationHost simulation, WorldHost host, AdminAuditStore audit,
        string action, Func<Result<T>> create)
    {
        if (AdminEndpoints.Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (simulation.AdminPause is not null)
            return Results.Json(new { error = "o mundo está em pausa de admin" }, statusCode: StatusCodes.Status409Conflict);

        var result = create();
        long tick = host.Current.CurrentDate.TotalHours;
        audit.Append(BranchId.Root, tick, access.Actor, action, "world", result.IsSuccess ? "ok" : $"rejected: {result.Error}");
        return ResultOf(result);
    }

    private static IResult ResultOf<T>(Result<T> result) => result.IsSuccess
        ? Results.Ok(result.Value)
        : Results.BadRequest(new { error = result.Error });
}
