using LivingWorld.Api.Players;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Api.World;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.Visual.Observable;

/// <summary><c>GET /entities/{kind}/{id}</c> (AD-170, ADR-0047 etapa 2): ficha genérica de pessoa, prédio, lavoura, animal, objeto,
/// espólio, cidade, casa e oficina (aceita também os nomes em português). Só leitura, sob o mesmo lock do laço de tick; 404 para tipo
/// ou id desconhecido. #179: <c>?playerId=</c> diz quem olha (com o token da sessão dele, 401 ou 403 se não for): a ficha de um objeto que o
/// corpo dele usa ou possui traz os números da peça.</summary>
public static class EntityEndpoints
{
    public static void MapEntityEndpoints(this WebApplication app, WorldHost host, PlayerSessionTokens tokens, PlayerAuthPolicy policy)
    {
        app.MapGet("/entities/{kind}/{id}", (HttpContext http, string kind, string id, PresentationNameResolver names, SavedWorldLibrary library,
            BufferingWorldEventSink sink, string? playerId) =>
        {
            if (playerId is { Length: > 0 } && PlayerEndpoints.Identify(http, tokens, policy.Required, playerId) is { } refused) return refused;
            lock (library.Gate)
            {
                var world = host.Current;
                if (playerId is { Length: > 0 } && LivingWorld.Simulation.Extraordinary.Study.StudyVeil.Any(world) && ScopeVeil.Shuts(world, playerId, kind, id)) return Results.NotFound(); // #1371
                var result = EntityInspectionQuery.Inspect(world, kind, id, names.For(world), sink, playerId);
                return result is null ? Results.NotFound() : Results.Ok(result);
            }
        });
    }
}
