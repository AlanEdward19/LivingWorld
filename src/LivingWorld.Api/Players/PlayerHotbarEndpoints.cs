using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

/// <summary>Os 9 espaços na ordem das teclas: <c>power:id</c>, <c>form:id</c>, <c>item:recurso</c> ou nulo.</summary>
public sealed record PlayerHotbarRequest(IReadOnlyList<string?> Slots);

/// <summary><c>Verb</c>: <c>hold</c> (com <c>ResourceId</c>) leva na mão, <c>stow</c> guarda na mochila, <c>use</c> come ou bebe uma unidade.</summary>
public sealed record PlayerHandRequest(string Verb, int? ResourceId = null);

/// <summary>#1452: a barra de atalhos do personagem, guardada no mundo (<c>slots</c> nulo = ainda não arrumou a sua), e o que ele leva na mão.
/// No canal persistente os comandos são <c>hotbar</c> e <c>hand</c> (<c>hold</c> é a pausa da janela aberta), com os mesmos campos.</summary>
public static class PlayerHotbarEndpoints
{
    public static void MapPlayerHotbarEndpoints(this WebApplication app, PlayerCommandGateway gateway, PlayerSessionTokens tokens, PlayerAuthPolicy policy)
    {
        app.MapGet("/players/{playerId}/hotbar", (HttpContext http, string playerId) =>
            PlayerEndpoints.Identify(http, tokens, policy.Required, playerId) is { } refused ? refused : Results.Ok(new { playerId, slots = gateway.Hotbar(playerId) }));
        app.MapPost("/players/{playerId}/hotbar", (HttpContext http, string playerId, PlayerHotbarRequest request) =>
            PlayerEndpoints.Run(http, tokens, policy.Required, playerId, gateway, new PlayerCommandRequest(PlayerCommandKind.Hotbar, Slots: request.Slots)));
        app.MapPost("/players/{playerId}/hand", (HttpContext http, string playerId, PlayerHandRequest request) =>
            PlayerEndpoints.Run(http, tokens, policy.Required, playerId, gateway, new PlayerCommandRequest(PlayerCommandKind.Hand, Verb: request.Verb, ResourceId: request.ResourceId)));
    }
}
