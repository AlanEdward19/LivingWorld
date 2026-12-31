namespace LivingWorld.Api.Players;

/// <summary>#235: <c>GET /players/{playerId}/goals</c> (metas do corpo e progresso das habilidades) e <c>GET /players/{playerId}/diary</c>
/// (o que aconteceu com ele e marcos de vida). 200, 401, 403, 404 (jogador não controla nenhum NPC). Só leitura: a mesma identificação
/// de <c>/reach</c> e <c>/time</c>; nenhuma entra na fila de comandos nem no registro.</summary>
public static class PlayerGoalsEndpoints
{
    public static void MapPlayerGoalsEndpoints(this WebApplication app, PlayerCommandGateway gateway, PlayerSessionTokens tokens, PlayerAuthPolicy policy)
    {
        app.MapGet("/players/{playerId}/goals", (HttpContext http, string playerId, bool? start) =>
            PlayerEndpoints.Identify(http, tokens, policy.Required, playerId) is { } refused ? refused : Reply(gateway.Goals(playerId, start == true))); // #238: ?start=true acrescenta o ponto de partida
        app.MapGet("/players/{playerId}/diary", (HttpContext http, string playerId, bool? news) => // #1465: ?news=true acrescenta o que ele viu e lhe contaram
            PlayerEndpoints.Identify(http, tokens, policy.Required, playerId) is { } refused ? refused : Reply(news == true ? gateway.DiaryWithNews(playerId) : gateway.Diary(playerId)));
        app.MapGet("/players/{playerId}/campaign", (HttpContext http, string playerId) => // #1435: a vida em capítulos; corpo sem história: lista vazia
            PlayerEndpoints.Identify(http, tokens, policy.Required, playerId) is { } refused ? refused : Reply(gateway.Campaign(playerId)));
        // #455: as falas da conversa com a pessoa, do motor; escolher uma é o interact de sempre com kind "dialogue" (id: a pessoa, verb: a fala)
        app.MapGet("/players/{playerId}/dialogue/{npcId:long}", (HttpContext http, string playerId, long npcId) =>
            PlayerEndpoints.Identify(http, tokens, policy.Required, playerId) is { } refused ? refused : Reply(gateway.Dialogue(playerId, npcId)));
    }

    private static IResult Reply(PlayerReply reply) =>
        reply.Ok ? Results.Ok(reply.Body) : Results.Json(new { error = reply.Error }, statusCode: reply.Status);
}
