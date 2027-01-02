using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

/// <summary>Canal persistente do jogador (AD-197a, pedido do dono: "manter conexão após conectado, sem demora para interagir"):
/// <c>GET /players/ws</c> com <c>Authorization: Bearer {token}</c> (401 sem sessão válida) abre um WebSocket do próprio ASP.NET Core.
/// Cada mensagem do cliente é um comando com número de sequência — <c>{"seq":1,"command":"incarnate","npcId":7}</c>,
/// <c>{"seq":2,"command":"action","action":"Eat","powerId":null}</c>, <c>{"seq":3,"command":"move","dx":1,"dy":0}</c> (AD-197e), <c>{"seq":4,"command":"strike","npcId":9}</c>,
/// <c>{"seq":5,"command":"logout"}</c>, <c>{"seq":6,"command":"ping"}</c>, AD-197d: <c>{"seq":7,"command":"reach"}</c> e
/// <c>{"seq":8,"command":"interact","kind":"stall","id":3,"verb":"buy","resourceId":1,"quantity":2}</c>
/// — e a resposta vem pelo mesmo canal: <c>{"seq":1,"ok":true,"status":200,"body":{...}}</c> ou
/// <c>{"seq":2,"ok":false,"status":409,"error":"..."}</c>. Os comandos passam pela mesma fila das rotas HTTP
/// (<see cref="PlayerCommandGateway"/>), com os mesmos status (pausa do admin = 409). #240: <c>{"seq":9,"command":"hold","on":true}</c> pede a pausa de popup. As rotas HTTP continuam valendo.
/// #207: <c>{"seq":10,"command":"mind","npcId":7}</c> entra na mente de quem se possui e <c>{"seq":11,"command":"mindSay","text":"..."}</c> fala
/// com ela; o que ela diz e pensa chega sem <c>seq</c>, como <c>{"push":"mind","kind":"thought",...}</c>, só aqui (não há rota HTTP).
/// #783: o fantasma que o corpo vê ou ouve chega do mesmo jeito, como <c>{"push":"ghost","how":"saw",...}</c>.</summary>
public static class PlayerChannelEndpoints
{
    private static readonly JsonSerializerOptions Wire = LivingWorld.Api.Realtime.WireMillis.Apply(new(JsonSerializerDefaults.Web));

    public static void MapPlayerChannelEndpoints(this WebApplication app, PlayerCommandGateway gateway, PlayerSessionTokens tokens, LivingWorld.AI.ClaudeAccount? account = null)
    {
        app.MapGet("/players/ws", async (HttpContext http, IConfiguration config) =>
        {
            if (tokens.PlayerOf(PlayerEndpoints.BearerOf(http)) is not { } playerId)
            {
                http.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            if (!http.WebSockets.IsWebSocketRequest)
            {
                http.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using var socket = await http.WebSockets.AcceptWebSocketAsync();
            gateway.Hold.Connected(playerId);
            gateway.Presence.Connected(playerId);
            using var one = new SemaphoreSlim(1, 1); // um envio por vez: a resposta do comando e o que a mente presa diz (#207) vêm de tarefas diferentes
            async Task Send(JsonObject message)
            {
                await one.WaitAsync(http.RequestAborted);
                try { await socket.SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), WebSocketMessageType.Text, true, http.RequestAborted); }
                finally { one.Release(); }
            }
            using var mind = gateway.Mind.Listen(playerId, said => _ = Push("mind", said));
            using var ghosts = gateway.Ghosts.Listen(playerId, seen => _ = Push("ghost", seen));
            async Task Push<T>(string kind, T said)
            {
                if (socket.State != WebSocketState.Open || tokens.PlayerOf(PlayerEndpoints.BearerOf(http)) is null) return;
                var message = JsonSerializer.SerializeToNode(said, Wire)!.AsObject();
                message["push"] = kind; // sem "seq": não responde a comando nenhum
                try { await Send(message); }
                catch (Exception e) when (e is OperationCanceledException or WebSocketException or ObjectDisposedException) { } // o canal caiu: a linha fica na conversa
            }
            // #1458: a mente responde pela conta Claude só a quem a ligou neste computador; lida a cada fala: ligar e desligar valem na hora
            bool owner = Conversation.AccountOwner.Is(http, config);
            MindVoice? Own() => owner && account?.Voice is { } claude
                ? new(claude, LivingWorld.AI.AnthropicLlmProvider.ProviderName, Conversation.ConversationEndpoints.VoiceBudget(claude)) : null;
            try { await Serve(socket, http, config, gateway, tokens, playerId, Send, Own); }
            finally { gateway.Hold.Disconnected(playerId); gateway.Presence.Disconnected(playerId); } // desconectar solta o hold: o mundo nunca fica parado sem ninguém
        });
    }

    private static async Task Serve(WebSocket socket, HttpContext http, IConfiguration config, PlayerCommandGateway gateway, PlayerSessionTokens tokens, string playerId, Func<JsonObject, Task> send, Func<MindVoice?> own)
    {
        {
            var buffer = new byte[16 * 1024];
            var message = new MemoryStream();
            while (socket.State == WebSocketState.Open && !http.RequestAborted.IsCancellationRequested)
            {
                WebSocketReceiveResult received;
                try { received = await socket.ReceiveAsync(buffer, http.RequestAborted); }
                catch (Exception e) when (e is OperationCanceledException or WebSocketException) { break; }
                if (received.MessageType == WebSocketMessageType.Close) break;
                message.Write(buffer, 0, received.Count);
                if (!received.EndOfMessage) continue;

                string text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
                message.SetLength(0);
                // a sessão pode vencer com o canal aberto: cada comando confere o token de novo
                var reply = tokens.PlayerOf(PlayerEndpoints.BearerOf(http)) is null
                    ? new JsonObject { ["seq"] = SeqOf(text), ["ok"] = false, ["status"] = 401, ["error"] = "sessão vencida" }
                    : Handle(gateway, playerId, text, own, http, config);
                await send(reply);
            }

            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        }
    }

    private static long? SeqOf(string text)
    {
        try { return JsonNode.Parse(text)?["seq"]?.GetValue<long>(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    public static JsonObject Handle(PlayerCommandGateway gateway, string playerId, string text, Func<MindVoice?>? own = null, HttpContext? http = null, IConfiguration? config = null)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(text); }
        catch (JsonException) { node = null; }
        long? seq = null;
        try { seq = node?["seq"]?.GetValue<long>(); }
        catch (Exception e) when (e is InvalidOperationException or FormatException) { }
        string command;
        PlayerCommandRequest? request;
        try
        {
            command = node?["command"]?.GetValue<string>() ?? "";
            request = command switch
            {
                "incarnate" when node?["npcId"] is { } id => new PlayerCommandRequest(PlayerCommandKind.Incarnate, id.GetValue<long>()),
                "action" when PlayerEndpoints.TryParseAction(node?["action"]?.GetValue<string>(), out var action) =>
                    new PlayerCommandRequest(PlayerCommandKind.Act, Action: action, PowerId: node?["powerId"]?.GetValue<string>()),
                "switch" when node?["npcId"] is { } target => new PlayerCommandRequest(PlayerCommandKind.Switch, target.GetValue<long>()), // #252
                "logout" => new PlayerCommandRequest(PlayerCommandKind.Logout),
                "persuade" => new PlayerCommandRequest(PlayerCommandKind.Persuade),
                // AD-197k: o rumo do passo solto, em milésimos (0, 0 para)
                // AD-197u: "run": true corre (só com fôlego e saúde); "jump" pula
                "walk" => new PlayerCommandRequest(PlayerCommandKind.Walk, Dx: node?["dx"]?.GetValue<int>() ?? 0, Dy: node?["dy"]?.GetValue<int>() ?? 0,
                    Run: node?["run"]?.GetValue<bool>() ?? false, Seq: node?["wseq"]?.GetValue<int>() ?? 0, Pace: node?["pace"]?.GetValue<int>(), Push: node?["push"]?.GetValue<bool>() ?? false),
                "jump" => new PlayerCommandRequest(PlayerCommandKind.Jump),
                // ADR-0073: usar um poder, carregar energia e trocar de forma ("formId" ausente volta ao corpo de sempre)
                "power" when node?["powerId"] is { } powerId => new PlayerCommandRequest(PlayerCommandKind.UsePower, NpcId: node?["npcId"]?.GetValue<long>(),
                    PowerId: powerId.GetValue<string>(), X: node?["x"]?.GetValue<int>(), Y: node?["y"]?.GetValue<int>(), Z: node?["z"]?.GetValue<double>(),
                    SeenDeathPercent: node?["seenDeathPercent"]?.GetValue<double>(), Aloft: node?["aloft"]?.GetValue<bool>() ?? false, Held: node?["held"]?.GetValue<bool>(), Cancel: node?["cancel"]?.GetValue<bool>() ?? false),
                "charge" => new PlayerCommandRequest(PlayerCommandKind.Charge, On: node?["on"]?.GetValue<bool>() ?? true),
                "focus" => new PlayerCommandRequest(PlayerCommandKind.Charge, On: node?["on"]?.GetValue<bool>() ?? true, Label: "focus"), // #1369
                "form" => new PlayerCommandRequest(PlayerCommandKind.Form, Label: node?["formId"]?.GetValue<string>(), SeenDeathPercent: node?["seenDeathPercent"]?.GetValue<double>()),
                // #1452: a barra de atalhos e a mão do corpo
                "hotbar" => new PlayerCommandRequest(PlayerCommandKind.Hotbar, Slots: node?["slots"]?.AsArray().Select(s => s?.GetValue<string>()).ToArray()),
                "hand" => new PlayerCommandRequest(PlayerCommandKind.Hand, Verb: node?["verb"]?.GetValue<string>(), ResourceId: node?["resourceId"]?.GetValue<int>()),
                "go" => new PlayerCommandRequest(PlayerCommandKind.Go, NpcId: node?["npcId"]?.GetValue<long>(), X: node?["x"]?.GetValue<int>(), Y: node?["y"]?.GetValue<int>(),
                    BuildingId: node?["buildingId"]?.GetValue<long>(), Label: node?["label"]?.GetValue<string>()), // #267: ir até
                "interrupt" => new PlayerCommandRequest(PlayerCommandKind.Interrupt), // #241: para a ação em andamento
                "dodge" => new PlayerCommandRequest(PlayerCommandKind.Dodge), // #234: esquiva e bloqueio (janela curta)
                "block" => new PlayerCommandRequest(PlayerCommandKind.Block, Held: node?["held"]?.GetValue<bool>()), // #1446: true = segurando, false = soltou
                "move" => new PlayerCommandRequest(PlayerCommandKind.Move, Dx: node?["dx"]?.GetValue<int>() ?? 0, Dy: node?["dy"]?.GetValue<int>() ?? 0),
                "strike" when node?["npcId"] is { } target => new PlayerCommandRequest(PlayerCommandKind.Strike, target.GetValue<long>()),
                // AD-197c: dormir (até a hora do dia "untilHour", ou acelerando), acelerar parado e acordar: só quem joga sozinho
                "sleep" => new PlayerCommandRequest(PlayerCommandKind.Sleep, UntilHour: node?["untilHour"]?.GetValue<int>()),
                "accelerate" => new PlayerCommandRequest(PlayerCommandKind.Accelerate, UntilReturn: node?["untilReturn"]?.GetValue<bool>() ?? false), // #267: até a volta do turno
                "wake" => new PlayerCommandRequest(PlayerCommandKind.Wake),
                "grow" => new PlayerCommandRequest(PlayerCommandKind.Grow, Label: node?["until"]?.GetValue<string>() ?? PlayerBody.GrowToBirthday), // #220
                "speed" => new PlayerCommandRequest(PlayerCommandKind.Speed, Speed: node?["speed"]?.GetValue<int>()), // #260: 0 pausa, 1, 2, 3
                // AD-197d: interagir com o que está perto, pela oferta do motor ("reach" lista o que se alcança)
                "interact" when node?["kind"] is { } kind && node?["id"] is { } id && node?["verb"] is { } verb =>
                    new PlayerCommandRequest(PlayerCommandKind.Interact, Interaction: kind.GetValue<string>(), TargetId: id.GetValue<long>(),
                        Verb: verb.GetValue<string>(), ResourceId: node?["resourceId"]?.GetValue<int>(), Quantity: node?["quantity"]?.GetValue<long>()),
                // AD-197q: criador de personagem — amostra do agregado (registrada) e entrar como um dos candidatos
                "candidates" when node?["cityId"] is { } city && PlayerEndpoints.TryParseFilter(node?["sex"]?.GetValue<string>(),
                        node?["minAge"]?.GetValue<int>(), node?["maxAge"]?.GetValue<int>(), node?["professionId"]?.GetValue<int>(), out var filter) =>
                    new PlayerCommandRequest(PlayerCommandKind.Sample, CityId: Guid.Parse(city.GetValue<string>()), Filter: filter,
                        Count: node?["count"]?.GetValue<int>()),
                "create" when node?["cityId"] is { } city && node?["npcId"] is { } id && node?["sample"] is { } sample =>
                    new PlayerCommandRequest(PlayerCommandKind.Create, id.GetValue<long>(), CityId: Guid.Parse(city.GetValue<string>()),
                        SampleNumber: sample.GetValue<long>()),
                // AD-197t: criador de personagem de verdade — a escolha inteira em "spec" (a mesma forma da rota)
                "character" when PlayerEndpoints.TryParseSpec(node?["spec"], out var spec, out _) =>
                    new PlayerCommandRequest(PlayerCommandKind.Character, Spec: spec),
                _ => null,
            };
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException)
        {
            return new JsonObject { ["seq"] = seq, ["ok"] = false, ["status"] = 400, ["error"] = "campo com tipo errado" };
        }
        // #240: pausa de popup ({"command":"hold","on":true}, renovada pelo cliente): honrada só para o único conectado; vence em 30 s sem renovar
        if (command == "hold")
        {
            bool held = gateway.SetHold(playerId, node?["on"]?.GetValue<bool>() ?? false);
            return new JsonObject
            {
                ["seq"] = seq,
                ["ok"] = true,
                ["status"] = 200,
                ["body"] = new JsonObject { ["held"] = held, ["leaseMs"] = (int)PopupHold.Lease.TotalMilliseconds }
            };
        }
        if (command == "ping") return new JsonObject { ["seq"] = seq, ["ok"] = true, ["status"] = 200, ["body"] = "pong" };
        if (command == "reach")
            return gateway.Reach(playerId) is { } offers
                ? new JsonObject { ["seq"] = seq, ["ok"] = true, ["status"] = 200, ["body"] = JsonSerializer.SerializeToNode(new { offers }, Wire) }
                : new JsonObject { ["seq"] = seq, ["ok"] = false, ["status"] = 404, ["error"] = $"{PlayerCommands.NotFound} jogador não controla nenhum NPC" };
        if (command == "pose") // #956: a pose sem comando
            return gateway.Pose(playerId) is { } pose
                ? new JsonObject { ["seq"] = seq, ["ok"] = true, ["status"] = 200, ["body"] = JsonSerializer.SerializeToNode(pose, Wire) }
                : new JsonObject { ["seq"] = seq, ["ok"] = false, ["status"] = 404, ["error"] = $"{PlayerCommands.NotFound} jogador não controla nenhum NPC" };
        if (command == "ground") // #248: a máscara de passos ao redor do corpo
            return gateway.Ground(playerId, node?["r"]?.GetValue<int>() ?? 8) is { } ground
                ? new JsonObject { ["seq"] = seq, ["ok"] = true, ["status"] = 200, ["body"] = JsonSerializer.SerializeToNode(ground, Wire) }
                : new JsonObject { ["seq"] = seq, ["ok"] = false, ["status"] = 404, ["error"] = $"{PlayerCommands.NotFound} jogador não controla nenhum NPC" };
        if (command is "mind" or "mindSay") // #207: entrar na mente da pessoa possuída e falar com ela; a resposta e os pensamentos vêm sem seq ("push":"mind")
        {
            PlayerReply mind;
            try
            {
                mind = command == "mind"
                    ? gateway.EnterMind(playerId, node?["npcId"]?.GetValue<long>())
                    : gateway.SayToMind(playerId, node?["npcId"]?.GetValue<long>(), node?["text"]?.GetValue<string>(), own?.Invoke(), rulesOnly: LivingWorld.Domain.Llm.SpeechLanguage.Of(node?["language"]?.GetValue<string>()) is not null);
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException) { mind = new(StatusCodes.Status400BadRequest, null, "campo com tipo errado"); }
            var answer = new JsonObject { ["seq"] = seq, ["ok"] = mind.Ok, ["status"] = mind.Status };
            if (mind.Ok) answer["body"] = JsonSerializer.SerializeToNode(mind.Body, Wire);
            else answer["error"] = mind.Error;
            return answer;
        }
        if (request is null) return new JsonObject { ["seq"] = seq, ["ok"] = false, ["status"] = 400, ["error"] = "comando desconhecido ou incompleto" };

        if (request is { Kind: PlayerCommandKind.Character, Spec: { } chosen })
        {
            // #1435: a mesma regra da rota. Aqui a sessão vale, e 401 é só dela: quem não administra leva 403
            if (gateway.Arrive(http, config, ref chosen) is { } no)
                return new JsonObject { ["seq"] = seq, ["ok"] = false, ["status"] = no.Status == StatusCodes.Status401Unauthorized ? StatusCodes.Status403Forbidden : no.Status, ["error"] = no.Error };
            request = request with { Spec = chosen };
        }

        var reply = gateway.Execute(playerId, request);
        var result = new JsonObject { ["seq"] = seq, ["ok"] = reply.Ok, ["status"] = reply.Status };
        if (reply.Ok) result["body"] = JsonSerializer.SerializeToNode(reply.Body, Wire);
        else result["error"] = reply.Error;
        return result;
    }
}
