using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

/// <summary>Usar um poder do corpo: em si (só <c>PowerId</c>), numa pessoa (<c>NpcId</c>) ou numa célula (<c>X</c>, <c>Y</c>). <c>Z</c>: altura do voo em metros (0 pousa).
/// <c>SeenDeathPercent</c> (#1158, opcional): o <c>price.deathPercent</c> que o jogador leu; se o risco já subiu, a recusa é 409.
/// <c>Aloft</c> (#1308, opcional): só vale para quem já voa por este poder; sem <c>Z</c>, fica na altura de agora.
/// <c>Held</c> (#1452, opcional): no poder que age segurando, <c>true</c> começa e, repetido, continua na mira de agora, e <c>false</c> para; no que carrega, <c>true</c> carrega e <c>false</c> solta.
/// <c>Pitch</c> (#1361, opcional): com <c>X</c> e <c>Y</c>, quantos graus a mira sobe (negativo: desce); o feixe segue essa inclinação.
/// <c>Cancel</c> (#1452, opcional): desiste do que segurava; a carga acaba sem sair.</summary>
public sealed record PlayerPowerUseRequest(string PowerId, long? NpcId = null, int? X = null, int? Y = null, double? Z = null, double? SeenDeathPercent = null, bool Aloft = false, bool? Held = null, bool Cancel = false, double? Pitch = null);

/// <summary>Começar (<c>On</c> verdadeiro) ou parar de carregar a energia; em <c>powers/focus</c>, ligar ou desligar a câmera lenta.</summary>
public sealed record PlayerPowerChargeRequest(bool On);

/// <summary>Assumir uma forma; <c>FormId</c> nulo volta ao corpo de sempre. <c>SeenDeathPercent</c> como no uso.</summary>
public sealed record PlayerPowerFormRequest(string? FormId = null, double? SeenDeathPercent = null);

/// <summary>ADR-0073 (#693): listar, usar, carregar e trocar de forma. No canal persistente os comandos são <c>power</c>, <c>charge</c> e
/// <c>form</c>, com os mesmos campos.</summary>
public static class PlayerPowerEndpoints
{
    public static void MapPlayerPowerEndpoints(this WebApplication app, PlayerCommandGateway gateway, PlayerSessionTokens tokens, PlayerAuthPolicy policy)
    {
        app.MapGet("/players/{playerId}/powers", (HttpContext http, string playerId) =>
        {
            if (PlayerEndpoints.Identify(http, tokens, policy.Required, playerId) is { } refused) return refused;
            return gateway.Powers(playerId) is { } powers ? Results.Ok(powers) : Results.NotFound(new { error = "not_found: jogador não controla nenhum NPC" });
        });
        app.MapPost("/players/{playerId}/powers/use", (HttpContext http, string playerId, PlayerPowerUseRequest request) =>
            PlayerEndpoints.Run(http, tokens, policy.Required, playerId, gateway,
                new PlayerCommandRequest(PlayerCommandKind.UsePower, NpcId: request.NpcId, PowerId: request.PowerId, X: request.X, Y: request.Y, Z: request.Z, SeenDeathPercent: request.SeenDeathPercent, Aloft: request.Aloft, Held: request.Held, Cancel: request.Cancel, Pitch: request.Pitch)));
        app.MapPost("/players/{playerId}/powers/charge", (HttpContext http, string playerId, PlayerPowerChargeRequest request) =>
            PlayerEndpoints.Run(http, tokens, policy.Required, playerId, gateway, new PlayerCommandRequest(PlayerCommandKind.Charge, On: request.On)));
        app.MapPost("/players/{playerId}/powers/focus", (HttpContext http, string playerId, PlayerPowerChargeRequest request) => // #1369
            PlayerEndpoints.Run(http, tokens, policy.Required, playerId, gateway, new PlayerCommandRequest(PlayerCommandKind.Charge, On: request.On, Label: "focus")));
        app.MapPost("/players/{playerId}/powers/form", (HttpContext http, string playerId, PlayerPowerFormRequest request) =>
            PlayerEndpoints.Run(http, tokens, policy.Required, playerId, gateway, new PlayerCommandRequest(PlayerCommandKind.Form, Label: request.FormId, SeenDeathPercent: request.SeenDeathPercent)));
    }
}
