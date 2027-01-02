namespace LivingWorld.Api.Players;

/// <summary>#1566: <c>GET /players/{playerId}/press</c>: os jornais que esta pessoa pode ler agora, as edições guardadas e as decisões que esperam por ela. 200, 401, 403, 404. Só leitura.</summary>
public static class PlayerPressEndpoints
{
    public static void MapPlayerPressEndpoints(this WebApplication app, PlayerCommandGateway gateway, PlayerSessionTokens tokens, PlayerAuthPolicy policy) =>
        app.MapGet("/players/{playerId}/press", (HttpContext http, string playerId) =>
        {
            if (PlayerEndpoints.Identify(http, tokens, policy.Required, playerId) is { } refused) return refused;
            var reply = gateway.PressState(playerId);
            return reply.Ok ? Results.Ok(reply.Body) : Results.Json(new { error = reply.Error }, statusCode: reply.Status);
        });
}
