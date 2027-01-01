namespace LivingWorld.Api.Players;

/// <summary>#1366: <c>GET /players/{playerId}/phone</c>: contatos, mensagens, banco, vagas e imóveis que esta pessoa pode ver. 200, 401, 403, 404. Só leitura.</summary>
public static class PlayerPhoneEndpoints
{
    public static void MapPlayerPhoneEndpoints(this WebApplication app, PlayerCommandGateway gateway, PlayerSessionTokens tokens, PlayerAuthPolicy policy) =>
        app.MapGet("/players/{playerId}/phone", (HttpContext http, string playerId) =>
        {
            if (PlayerEndpoints.Identify(http, tokens, policy.Required, playerId) is { } refused) return refused;
            var reply = gateway.PhoneState(playerId);
            return reply.Ok ? Results.Ok(reply.Body) : Results.Json(new { error = reply.Error }, statusCode: reply.Status);
        });
}
