using LivingWorld.Api.Admin;
using LivingWorld.Api.Players;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.Multiverse;

/// <summary>Rotas <c>/multiverse/*</c> (#690, contrato no épico #687). Leitura é livre; escrita pede o token de admin ou o poder ou
/// artefato de quem joga. Sem o bloco <c>Multiverse</c> a leitura mostra só o mundo aberto e a escrita responde 409.</summary>
public static class MultiverseEndpoints
{
    public const int DefaultFacts = 100, MaxFacts = 1000;

    public static void MapMultiverseEndpoints(this WebApplication app, MultiverseService multiverse, WorldHost host, PlayerSessionTokens tokens, PlayerAuthPolicy players)
    {
        var group = app.MapGroup("/multiverse");

        group.MapGet("/universes", () => Results.Ok(multiverse.Universes()));

        group.MapGet("/timeline", (Guid? universeId, int? limit, string? playerId, HttpContext http) =>
            playerId is not null && PlayerEndpoints.Identify(http, tokens, players.Required, playerId) is { } refused ? refused // diz de quem ele sabe
            : limit is < 1 or > MaxFacts ? Results.BadRequest(new { error = $"limit: de 1 a {MaxFacts}" })
            : multiverse.Timeline(universeId, limit ?? DefaultFacts, playerId) is { } timeline ? Results.Ok(timeline)
            : Results.NotFound(new { error = "universeId: universo desconhecido" }));

        // #1064: quem não se conhece só vai com nome a quem administra; a quem joga, os conhecidos; a quem não diz quem é, os números
        group.MapGet("/diff", (Guid? a, Guid b, long? atMs, int? limit, string? playerId, HttpContext http, IConfiguration config) =>
            playerId is not null && PlayerEndpoints.Identify(http, tokens, players.Required, playerId) is { } refused ? refused // diz quem ele conhece
            : limit is < 1 or > MaxFacts ? Results.BadRequest(new { error = $"limit: de 1 a {MaxFacts}" })
            : Reply(multiverse.Diff(a, b, atMs, limit ?? DefaultFacts, playerId, strangers: SeesAll(http, config, playerId)), _ => false));

        group.MapGet("/preview", (long? toMs, Guid? universeId, string? playerId, string? powerId, HttpContext http, IConfiguration config) =>
            playerId is not null && PlayerEndpoints.Identify(http, tokens, players.Required, playerId) is { } refused ? refused // diz quem ele conhece e o que o corpo dele pode
            : Reply(multiverse.Preview(toMs, universeId, playerId, powerId, strangers: SeesAll(http, config, playerId)), _ => false));

        // #1166: a travessia em etapas de quem joga, e as que ele percebe
        group.MapGet("/crossing", (string? playerId, HttpContext http) => PlayerOf(http, tokens, players, playerId, out string player)
            ?? (multiverse.Passages(player) is { } passages ? Results.Ok(passages) : Results.NotFound(new { error = "Este mundo não tem linhas do tempo, ou você não conduz ninguém." })));

        // #1167: as linhas que o personagem de quem joga conhece
        group.MapGet("/known", (string? playerId, HttpContext http) => PlayerOf(http, tokens, players, playerId, out string player)
            ?? (multiverse.KnownLines(player) is { } lines ? Results.Ok(lines) : Results.NotFound(new { error = "Este mundo não tem linhas do tempo, ou você não conduz ninguém." })));

        group.MapDelete("/crossing", (string? playerId, HttpContext http) => PlayerOf(http, tokens, players, playerId, out string player)
            ?? Reply(multiverse.GiveUp(player), _ => false));

        // #1174: a resposta de quem joga ao guardião
        group.MapPost("/guardian/answer", (GuardianAnswerRequest request, HttpContext http) => PlayerOf(http, tokens, players, request.PlayerId, out string player)
            ?? Reply(multiverse.AnswerGuardian(player, request.Answer), _ => false));

        group.MapGet("/jobs/current", () => multiverse.CurrentJob is { } job ? Results.Ok(job) : Results.NotFound());

        group.MapGet("/jobs/{jobId:guid}", (Guid jobId) => multiverse.Job(jobId) is { } job ? Results.Ok(job) : Results.NotFound());

        group.MapDelete("/jobs/{jobId:guid}", (Guid jobId, string? playerId, HttpContext http, IConfiguration config, AdminAuditStore audit) =>
        {
            if (AdminEndpoints.Authorize(http, config) is not null)
                return Write(http, config, audit, host, "multiverse.cancel", $"jobId={jobId}", () => Reply(multiverse.Cancel(jobId, null), _ => true));
            return PlayerOf(http, tokens, players, playerId, out string player) ?? Reply(multiverse.Cancel(jobId, player), _ => true);
        });

        group.MapPost("/jump", (JumpRequest request, HttpContext http, IConfiguration config, AdminAuditStore audit) =>
            Travel(http, config, audit, host, tokens, players, multiverse, request.NpcId, request.PlayerId, request.AsPlayer, "multiverse.jump", $"toMs={request.ToMs};enter={request.Enter}",
                (source, voyager) => Reply(multiverse.Jump(request.ToMs, request.Enter, request.Name, source, With(voyager, request.PowerId, request.SeenDeathPercent, request.LookX, request.LookY)), r => r.Job is not null)));

        group.MapPost("/enter", (EnterRequest request, HttpContext http, IConfiguration config, AdminAuditStore audit) =>
            Travel(http, config, audit, host, tokens, players, multiverse, request.NpcId, request.PlayerId, request.AsPlayer, "multiverse.enter", $"universeId={request.UniverseId}",
                (_, voyager) => voyager is { ByOrder: false, PlayerId: { } player } && multiverse.KnownLines(player)?.Any(l => l.Id == request.UniverseId) == false
                    ? Results.Json(new { error = "Seu personagem não conhece essa linha." }, statusCode: StatusCodes.Status409Conflict)
                    : Reply(multiverse.Enter(request.UniverseId, With(voyager, request.PowerId, request.SeenDeathPercent, request.LookX, request.LookY)), job => !job.Done)));

        group.MapPost("/universes", (CreateUniverseRequest request, HttpContext http, IConfiguration config, AdminAuditStore audit) =>
            Write(http, config, audit, host, "multiverse.create", $"name={request.Name}", () => Reply(multiverse.CreateForeign(request), _ => false)));

        group.MapDelete("/universes/{id:guid}", (Guid id, HttpContext http, IConfiguration config, AdminAuditStore audit, bool pinned = false) =>
            Write(http, config, audit, host, "multiverse.delete", $"universeId={id};pinned={pinned}", () => Reply(multiverse.Remove(id, evenPinned: pinned), _ => false)));

        group.MapPost("/collect", (HttpContext http, IConfiguration config, AdminAuditStore audit) =>
            Write(http, config, audit, host, "multiverse.collect", "", () => Reply(multiverse.Collect(), _ => false)));

        group.MapGet("/incursions", () => Results.Ok(multiverse.Incursions()));

        group.MapPost("/incursions", (StartIncursionRequest request, HttpContext http, IConfiguration config, AdminAuditStore audit) =>
            Travel(http, config, audit, host, tokens, players, multiverse, null, request.PlayerId, request.AsPlayer, "multiverse.incursion.start", $"universeId={request.UniverseId};causeId={request.CauseId};force={request.Force}",
                (_, voyager) => Reply(multiverse.StartIncursion(request, voyager), _ => false)));

        group.MapPost("/incursions/{id}/mend", (string id, MendIncursionRequest request, HttpContext http, IConfiguration config, AdminAuditStore audit) =>
            Travel(http, config, audit, host, tokens, players, multiverse, null, request.PlayerId, request.AsPlayer, "multiverse.incursion.mend", $"id={id};amount={request.Amount}",
                (_, voyager) => Reply(multiverse.MendIncursion(id, request.Amount, voyager), _ => false)));

        group.MapPost("/incursions/{id}/end", (string id, EndIncursionRequest request, HttpContext http, IConfiguration config, AdminAuditStore audit) =>
            Write(http, config, audit, host, "multiverse.incursion.end", $"id={id};outcomeId={request.OutcomeId}", () => Reply(multiverse.EndIncursion(id, request.OutcomeId), view => view.EndedMs is null)));

        group.MapPost("/universes/{id:guid}/pin", (Guid id, PinRequest request, HttpContext http, IConfiguration config, AdminAuditStore audit) =>
            Write(http, config, audit, host, "multiverse.pin", $"universeId={id};pinned={request.Pinned}", () => Reply(multiverse.Pin(id, request.Pinned), _ => false)));
    }

    /// <summary>Voltar no tempo ou mudar de universo. O admin manda (e pode mandar alguém: <c>npcId</c>, ou o corpo de <c>playerId</c>); o
    /// jogador vai com o corpo que conduz, e só se esse corpo tem com que atravessar.</summary>
    private static IResult Travel(HttpContext http, IConfiguration config, AdminAuditStore audit, WorldHost host, PlayerSessionTokens tokens, PlayerAuthPolicy policy,
        MultiverseService multiverse, long? npcId, string? playerId, bool asPlayer, string action, string detail, Func<string, Voyager?, IResult> run)
    {
        if (!asPlayer && AdminEndpoints.Authorize(http, config) is not null)
        {
            Voyager? sent = null;
            if (playerId is not null)
            {
                if (multiverse.VoyagerOf(playerId) is not { } body) return Results.Json(new { error = "playerId: não conduz ninguém" }, statusCode: StatusCodes.Status409Conflict);
                sent = body with { ByOrder = true };
            }
            else if (npcId is { } id) sent = new Voyager(new NpcId(id), ByOrder: true);
            return Write(http, config, audit, host, action, $"{detail};npcId={sent?.Npc.Value}", () => run("admin", sent));
        }
        if (PlayerOf(http, tokens, policy, playerId, out string player) is { } refused) return refused;
        if (npcId is not null) return Results.Json(new { error = "npcId: só o admin manda outra pessoa" }, statusCode: StatusCodes.Status403Forbidden);
        return multiverse.VoyagerOf(player) is { } voyager ? run(player, voyager)
            : Results.Json(new { error = "Só atravessa quem conduz alguém neste universo." }, statusCode: StatusCodes.Status409Conflict);
    }

    /// <summary>#1064: vê também quem é estranho. Quem joga sozinho tem o token de quem administra (#1078): o pedido em nome de um personagem vale pelo que ele sabe.</summary>
    private static bool SeesAll(HttpContext http, IConfiguration config, string? playerId) => playerId is null && AdminEndpoints.Authorize(http, config) is not null;

    /// <summary>Quem vai por conta própria diz com qual poder; por ordem, não há meio a escolher.</summary>
    private static Voyager? With(Voyager? voyager, string? powerId, double? seen, int? lookX, int? lookY) => voyager is { ByOrder: false }
        ? voyager with { PowerId = powerId, SeenDeathPercent = seen, Look = lookX is { } x && lookY is { } y ? new CellCoord(x, y) : null } : voyager;

    /// <summary>O jogador do pedido (sessão ou, onde ela não é exigida, o id que ele diz ser); a recusa, se não dá para saber.</summary>
    private static IResult? PlayerOf(HttpContext http, PlayerSessionTokens tokens, PlayerAuthPolicy policy, string? playerId, out string player)
    {
        string? known = PlayerEndpoints.BearerOf(http) is { } token ? tokens.PlayerOf(token) ?? "" : playerId;
        player = known ?? "";
        if (known is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
        return known.Length == 0 ? Results.StatusCode(StatusCodes.Status401Unauthorized) : PlayerEndpoints.Identify(http, tokens, policy.Required, playerId ?? known);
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
