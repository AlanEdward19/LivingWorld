using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using LivingWorld.Api.Visual.Layers;
using LivingWorld.Api.Visual.Projection;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Api.World;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace LivingWorld.Api.Realtime;

/// <summary>WebSocket primário (<c>/visual/ws</c>) + SSE fallback de
/// leitura (<c>/visual/sse</c>) para subscribe, mais <c>/visual/replay</c> HTTP para reconexão por
/// cursor (spec.md edge case: reidratar sem escrita de mundo). Autorização (<see
/// cref="RealtimeGateway.Authorize"/>) roda antes de qualquer upgrade/stream — escopo negado nunca
/// vaza payload (spec.md edge case: subscribe sem permissão).</summary>
public static class RealtimeEndpoints
{
    public static void MapRealtimeEndpoints(this WebApplication app)
    {
        app.UseWebSockets();

        app.MapGet("/visual/subscribe", (VisualScopeKind scope, string? refId, ViewerMode mode, long? playerNpcId, string? map, RealtimeGateway gateway, WorldHost host, SavedWorldLibrary library, LivingWorld.Api.Visual.Observable.PresentationNameResolver names,
            IOptions<JsonOptions> json) =>
        {
            var visualScope = new VisualScope(scope, refId ?? "");
            if (!gateway.Authorize(visualScope, mode).IsSuccess) return Results.StatusCode(StatusCodes.Status403Forbidden);

            var (projected, _) = Projected(gateway, host, library, names, visualScope, mode, playerNpcId, map);
            // #237: escopo que não resolve (cidade/prédio inexistente ou refId inválido) não é um snapshot: 404, nunca payload nulo
            if (projected.Payload is null) return Results.NotFound();
            // #548: o mesmo JSON de Results.Ok, mas inteiro com Content-Length. Escrito aos poucos ele saía em pedaços de ~4 KB
            // (Transfer-Encoding: chunked) e o cliente lia um pedaço por volta: o mundo da metrópole (4 MB) são ~1000 pedaços.
            var body = JsonSerializer.SerializeToUtf8Bytes(projected, projected.GetType(), json.Value.SerializerOptions);
            return Results.Bytes(body, "application/json; charset=utf-8");
        });

        app.MapGet("/visual/replay", (VisualScopeKind scope, string? refId, ViewerMode mode, long sinceMs, long sinceSequence, long? playerNpcId, RealtimeGateway gateway, WorldHost host, SavedWorldLibrary library) =>
        {
            // #1371: o replay é o de todos; para quem não pode saber de um lugar deste mundo, a cena coberta vem num retrato novo
            lock (library.Gate)
                if (ScopeVeil.PlacesFor(host.Current, playerNpcId).Count > 0) return Results.StatusCode(StatusCodes.Status409Conflict);
            var visualScope = new VisualScope(scope, refId ?? "");
            var since = new VisualCursor(WireMillis.HoursFrom(sinceMs), visualScope.ScopeKey, sinceSequence);
            var result = gateway.Replay(visualScope, mode, since);
            // AD-172: o replay sai como o delta ao vivo (nulos omitidos), mesma leitura no cliente
            return result.IsSuccess ? Results.Json(result.Value, VisualWire.For(result.Value)) : Results.StatusCode(StatusCodes.Status403Forbidden);
        });

        app.MapGet("/visual/sse", async (HttpContext http, VisualScopeKind scope, string? refId, ViewerMode mode, long? playerNpcId, string? map, RealtimeGateway gateway, WorldHost host, SavedWorldLibrary library, LivingWorld.Api.Visual.Observable.PresentationNameResolver names) =>
        {
            var visualScope = new VisualScope(scope, refId ?? "");
            if (!gateway.Authorize(visualScope, mode).IsSuccess)
            {
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            var (reader, unsubscribe) = gateway.SubscribeChannel(visualScope); // antes da cena: o que sair depois dela já espera na fila
            using var leaving = new Leave(unsubscribe);
            var (projected, veil) = Projected(gateway, host, library, names, visualScope, mode, playerNpcId, map);
            if (projected.Payload is null)
            {
                http.Response.StatusCode = StatusCodes.Status404NotFound; // #237: escopo que não resolve não é snapshot
                return;
            }

            http.Response.Headers.ContentType = "text/event-stream";
            await WriteEventAsync(http.Response, projected);

            try
            {
                while (await reader.WaitToReadAsync(http.RequestAborted))
                    while (reader.TryRead(out var delta))
                        if (Seen(gateway, host, library, names, veil, projected, delta) is { } seen) await WriteEventAsync(http.Response, seen);
            }
            finally
            {
                unsubscribe();
            }
        });

        // MapGet (não Map genérico) — o handshake de WebSocket é uma requisição GET
        // com header Upgrade; MapGet é o verbo correto E o único que o gerador de OpenAPI
        // consegue documentar (Map genérico fica sem verbo, invisível pro doc).
        app.MapGet("/visual/ws", async (HttpContext http, VisualScopeKind scope, string? refId, ViewerMode mode, long? playerNpcId, string? map, RealtimeGateway gateway, WorldHost host, SavedWorldLibrary library, LivingWorld.Api.Visual.Observable.PresentationNameResolver names) =>
        {
            var visualScope = new VisualScope(scope, refId ?? "");
            if (!gateway.Authorize(visualScope, mode).IsSuccess)
            {
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            if (!http.WebSockets.IsWebSocketRequest)
            {
                http.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            var (reader, unsubscribe) = gateway.SubscribeChannel(visualScope); // antes da cena: o que sair depois dela já espera na fila
            using var leaving = new Leave(unsubscribe);
            var (projected, veil) = Projected(gateway, host, library, names, visualScope, mode, playerNpcId, map);
            if (projected.Payload is null)
            {
                http.Response.StatusCode = StatusCodes.Status404NotFound; // #237: escopo que não resolve não é snapshot
                return;
            }

            using var socket = await http.WebSockets.AcceptWebSocketAsync();
            await SendJsonAsync(socket, projected, http.RequestAborted);

            try
            {
                while (await reader.WaitToReadAsync(http.RequestAborted))
                    while (reader.TryRead(out var delta))
                        if (Seen(gateway, host, library, names, veil, projected, delta) is { } seen) await SendJsonAsync(socket, seen, http.RequestAborted);
            }
            finally
            {
                unsubscribe();
                if (socket.State == WebSocketState.Open)
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
            }
        });
    }

    /// <summary>#921: a leitura do escopo com o mundo parado (a mesma trava do laço de tick, como <c>/entities</c>): a projeção liga e lê índices que o motor mantém, e ver a
    /// tela não pode mudar o mundo. O cursor é tirado sob a mesma trava, então ele e a cena são do mesmo instante. Só para quem já foi autorizado.</summary>
    private static (VisualSnapshotEnvelope<object?> Scene, ScopeVeil? Veil) Projected(RealtimeGateway gateway, WorldHost host, SavedWorldLibrary library,
        LivingWorld.Api.Visual.Observable.PresentationNameResolver names, VisualScope scope, ViewerMode mode, long? playerNpcId, string? map)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            var whole = WithProjectedPayload(gateway.Snapshot(scope, mode).Value!, world, playerNpcId, names.For(world));
            var (payload, veil) = ScopeVeil.Open(world, playerNpcId, whole.Payload, whole.Cursor.Sequence);
            if (map == MapRows.Asked && payload is GlobalSnapshot seen) payload = seen with { Layers = MapRows.Of(world.Map, seen.Layers) }; // #1369
            return (whole with { Payload = payload }, veil);
        }
    }

    /// <summary>#1371: a atualização como esta conexão a vê. Sem lugar escondido dela, a de todos; a que a cena já contava não sai.</summary>
    private static VisualDeltaEnvelope<object?>? Seen(RealtimeGateway gateway, WorldHost host, SavedWorldLibrary library, LivingWorld.Api.Visual.Observable.PresentationNameResolver names,
        ScopeVeil? veil, VisualSnapshotEnvelope<object?> scene, VisualDeltaEnvelope<object?> delta)
    {
        if (veil is null) return delta.ToCursor.Sequence <= scene.Cursor.Sequence ? null : delta;
        lock (library.Gate) return veil.Next(delta, () => Projected(gateway, host, library, names, scene.Scope, scene.Mode, null, null).Scene is { } now && ScopeVeil.SceneOf(now.Payload) is { } living ? (living, now.Cursor.Sequence) : null);
    }

    private sealed class Leave(Action leave) : IDisposable
    {
        public void Dispose() => leave();
    }

    /// <summary>O snapshot inicial
    /// carrega a projeção do escopo — montada sob demanda no subscribe, mesmo padrão de
    /// materialização sob demanda de <c>NpcInspectionQuery</c>. RefId inválido/inexistente (parse
    /// falho, cidade/prédio não encontrado) deixa <c>Payload</c> nulo aqui e o endpoint responde 404 (#237):
    /// payload nulo nunca sai como snapshot. Escopo city em modo Player aplica FOW centrado em <paramref
    /// name="playerNpcId"/>; Spectator/admin sempre vê sem filtro.</summary>
    private static VisualSnapshotEnvelope<object?> WithProjectedPayload(
        VisualSnapshotEnvelope<object?> envelope, WorldState world, long? playerNpcId,
        LivingWorld.Api.Visual.Observable.PresentationNames names)
    {
        object? payload = envelope.Scope.Kind switch
        {
            VisualScopeKind.World => GlobalProjector.Build(world, names),
            VisualScopeKind.City when Guid.TryParse(envelope.Scope.RefId, out var cityGuid) =>
                BuildCityPayload(world, new CityId(cityGuid), envelope.Mode, playerNpcId, names),
            VisualScopeKind.Interior when long.TryParse(envelope.Scope.RefId, out var shut) && ScopeVeil.CoversBuilding(world, playerNpcId, shut) => null, // #1371
            VisualScopeKind.Interior when long.TryParse(envelope.Scope.RefId, out var buildingIdValue) =>
                InteriorProjector.Build(world, new BuildingId(buildingIdValue)) is { IsSuccess: true } result ? result.Value : null,
            _ => null,
        };

        return envelope with { Payload = payload };
    }

    /// <summary>Espectador/admin sempre recebe o snapshot completo
    /// (override). Personagem sem <paramref name="playerNpcId"/> identificado não recebe nenhum
    /// morador — "área não descoberta" por padrão é mais seguro do que vazar tudo por engano.</summary>
    private static object? BuildCityPayload(WorldState world, CityId cityId, ViewerMode mode, long? playerNpcId,
        LivingWorld.Api.Visual.Observable.PresentationNames names)
    {
        var result = CityProjector.Build(world, cityId, names);
        if (!result.IsSuccess) return null;
        if (mode != ViewerMode.Player) return result.Value;

        var player = playerNpcId is { } id ? world.Npcs.FirstOrDefault(n => n.Id == new NpcId(id)) : null;
        if (player is null) return result.Value! with { Residents = [] };

        return CityVisibilityFilter.ApplyFog(result.Value!, player.CurrentLocation, adminOverride: false);
    }

    // Mesma convenção de naming do HTTP /visual/subscribe (camelCase), via VisualWire; o delta de escopo omite nulos (AD-172).
    private static async Task WriteEventAsync(HttpResponse response, object payload)
    {
        await response.WriteAsync($"data: {VisualWire.Serialize(payload)}\n\n");
        await response.Body.FlushAsync();
    }

    private static Task SendJsonAsync(WebSocket socket, object payload, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(VisualWire.Serialize(payload));
        return socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
    }
}
