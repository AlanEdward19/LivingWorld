using System.Net;
using LivingWorld.Api.Admin;

namespace LivingWorld.Api.Conversation;

/// <summary>#1458: se quem pede é o jogador que abriu este servidor, no mesmo computador: só ele mexe na conta Claude e só a fala dele a gasta.
/// Pede as duas coisas: o token de admin da sessão (que o jogo dele criou) e a conexão local, sem página da web nem repasse no meio. Quem entra
/// de outro computador conversa pelas regras, mesmo com o token.</summary>
public static class AccountOwner
{
    private static readonly string[] Forwarded = ["Forwarded", "X-Forwarded-For", "X-Forwarded-Host", "X-Real-IP", "Via"];

    public static bool Is(HttpContext http, IConfiguration config) =>
        http.Connection.RemoteIpAddress is { } from && IPAddress.IsLoopback(from)
        && LocalHost(http.Request.Host.Host)
        && !http.Request.Headers.ContainsKey("Origin") && !Forwarded.Any(http.Request.Headers.ContainsKey)
        && AdminEndpoints.Authorize(http, config) is not null;

    private static bool LocalHost(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip));
}
