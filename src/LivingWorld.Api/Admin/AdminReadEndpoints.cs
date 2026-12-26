using LivingWorld.Api.Multiverse;
using LivingWorld.Api.Realtime;
using LivingWorld.Api.World;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Narrative;

namespace LivingWorld.Api.Admin;

/// <summary>Leituras do console sobre o mundo inteiro (#62): entidades, eventos marcantes com documentos e a Verdade. Passam todas
/// por <see cref="Read"/>, que exige o token, lê com o relógio parado entre dois ticks e registra a leitura na auditoria.</summary>
public static partial class AdminEndpoints
{
    private static void MapReads(RouteGroupBuilder admin, WorldHost host, ChronicleGenerationSystem chronicles)
    {
        admin.MapGet("/entities", (HttpContext http, IConfiguration config, AdminAuditStore audit, SavedWorldLibrary library, string? q, string? kind, int? take, string? after) =>
            Read(http, config, audit, library, host, "entities", kind ?? "*", $"q={q?.Trim()}{After(after)}",
                (world, _) => AdminEntityIndex.Find(world, KindOf(kind), q, take, after), page => page.Items.Count));

        admin.MapGet("/events", (HttpContext http, IConfiguration config, AdminAuditStore audit, SavedWorldLibrary library, double? minSignificance, long? fromMs, int? take, string? after) =>
            Read(http, config, audit, library, host, "events", "*", FormattableString.Invariant($"minSignificance={minSignificance ?? 0};fromTick={From(fromMs)}{After(after)}"),
                (world, access) => AdminHistory.Notable(world, access, minSignificance ?? 0, From(fromMs), take, after), page => page.Items.Count));

        admin.MapGet("/events/{factId:long}", (HttpContext http, IConfiguration config, AdminAuditStore audit, SavedWorldLibrary library, long factId) =>
            Read(http, config, audit, library, host, "event", FormattableString.Invariant($"{factId}"), "",
                (world, access) => AdminHistory.Event(world, access, new FactId(factId), chronicles), detail => detail.Documents.Count,
                StatusCodes.Status404NotFound));

        admin.MapGet("/history/truth", (HttpContext http, IConfiguration config, AdminAuditStore audit, SavedWorldLibrary library, long? fromMs, int? take, string? after) =>
            Read(http, config, audit, library, host, "history.truth", "*", FormattableString.Invariant($"fromTick={From(fromMs)}{After(after)}"),
                (world, access) => AdminHistory.Truth(world, access, From(fromMs), take, after), page => page.Items.Count));

        // #615: onde o motor tem o corpo de cada um agora (a mesma conta do alcance do golpe), para conferir com o que a tela desenha
        admin.MapGet("/bodies", (HttpContext http, IConfiguration config, AdminAuditStore audit, SavedWorldLibrary library) =>
            Read(http, config, audit, library, host, "bodies", "*", "", (world, _) => Result<AdminBodies>.Ok(AdminBodies.Of(world)), found => found.Bodies.Count));
    }

    /// <summary>Reescrever um fato (#62, fatia D): a intervenção abre uma linha nova e deixa a gênese nela; a auditoria só diz que houve o pedido. E comparar
    /// duas linhas (fatia E), para ver no que deu.</summary>
    private static void MapRewrites(RouteGroupBuilder admin, WorldHost host, MultiverseService multiverse)
    {
        admin.MapPost("/events/{factId:long}/rewrite", (HttpContext http, IConfiguration config, AdminAuditStore audit, long factId, AdminRewriteRequest? request) =>
        {
            if (Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);
            long tick = host.Current.CurrentDate.TotalHours;
            var done = multiverse.Rewrite(new FactId(factId), access.Actor, request?.Name, request?.Enter ?? false);
            if (!done.Ok) return Results.Json(new { error = done.Error }, statusCode: done.Status);
            audit.Append(BranchId.Root, tick, access.Actor, "event.rewrite", FormattableString.Invariant($"{factId}"), $"universeId={done.Value!.Universe.Id}");
            return Results.Ok(done.Value);
        });

        admin.MapGet("/rewrites", (HttpContext http, IConfiguration config, AdminAuditStore audit, SavedWorldLibrary library) =>
            Read(http, config, audit, library, host, "rewrites", "*", "", (_, _) => Result<IReadOnlyList<RewriteView>>.Ok(multiverse.Rewrites()), lines => lines.Count));

        admin.MapGet("/diff", (HttpContext http, IConfiguration config, AdminAuditStore audit, Guid? a, Guid? b, long? atMs, int? take) =>
        {
            if (Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (b is not { } other) return Results.BadRequest(new { error = "b: diga com que universo comparar" }); // obrigatório aqui, depois do token
            int limit = take ?? AdminHistory.DefaultTake;
            if (limit < 1 || limit > AdminHistory.MaxTake) return Results.BadRequest(new { error = $"take: entre 1 e {AdminHistory.MaxTake}" });
            long tick = host.Current.CurrentDate.TotalHours;
            var found = multiverse.DiffWithFacts(a, other, atMs, limit); // monta os mundos fora do portão: o tick não espera
            if (!found.Ok) return Results.Json(new { error = found.Error }, statusCode: found.Status);
            audit.Append(BranchId.Root, tick, access.Actor, "diff", $"{found.Value!.Lines.A}|{other}", $"atMs={atMs};hits={found.Value.InA.Items.Count + found.Value.InB.Items.Count}");
            return Results.Ok(found.Value);
        });
    }

    /// <summary>A issue chama de <c>technology</c> o que o índice chama de técnica: os dois nomes valem.</summary>
    private static string? KindOf(string? kind) => string.Equals(kind?.Trim(), "technology", StringComparison.OrdinalIgnoreCase) ? "technique" : kind;

    private static string After(string? after) => string.IsNullOrEmpty(after) ? "" : $";after={after}";

    private static long From(long? fromMs) => WireMillis.HoursFrom(fromMs ?? 0);

    /// <summary>Uma leitura de admin: 403 sem token, o status de falha se a consulta recusar, e uma linha na auditoria se responder.</summary>
    private static IResult Read<T>(
        HttpContext http, IConfiguration config, AdminAuditStore audit, SavedWorldLibrary library, WorldHost host, string action, string target,
        string detail, Func<WorldState, AdminAccess, Result<T>> query, Func<T, int> hits, int onFailure = StatusCodes.Status400BadRequest)
    {
        if (Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);

        Result<T> found;
        long tick;
        lock (library.Gate) // o tick muda as listas do mundo enquanto se lê
        {
            tick = host.Current.CurrentDate.TotalHours;
            found = query(host.Current, access);
        }
        if (!found.IsSuccess) return Results.Json(new { error = found.Error }, statusCode: onFailure);

        audit.Append(BranchId.Root, tick, access.Actor, action, target, $"{detail};hits={hits(found.Value!)}".TrimStart(';'));
        return Results.Ok(found.Value);
    }
}
