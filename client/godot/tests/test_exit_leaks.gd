extends "res://tests/test_base.gd"
## #542 (AD-382): sair do jogo sem objetos vazados nem "resources still in use", e o cliente coerente com o servidor que reiniciou.
## Os vazamentos eram ciclos de referência: lambdas que citam o próprio objeto RefCounted guardadas no sinal de um canal que esse
## objeto guarda (o stream da assinatura, o cliente do jogador) e comandos do jogador mandados ao fechar sem resposta.

const CursorStream := preload("res://Contract/cursor_stream.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const HttpTransport := preload("res://Contract/http_transport.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Fx := preload("res://tests/fixtures.gd")


class ClosingTransport extends "res://tests/fake_transport.gd":
	var closing := false


## O stream com o canal aberto e a espera padrão (a do jogo, não a dos testes): ao largá-lo, nada mais o prende.
func _subscribed_stream(transport) -> WeakRef:
	var stream = CursorStream.new(transport, tree)
	stream.validate_shapes = false
	await stream.subscribe("World")
	eq(stream.state, "online", "a assinatura abriu o canal")
	return weakref(stream)


func test_a_subscribed_stream_is_freed_when_its_owner_lets_it_go() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /visual/subscribe", {"status": 200, "body": Fx.snapshot()})

	var stream_ref: WeakRef = await _subscribed_stream(transport)

	eq(stream_ref.get_ref(), null, "sem ciclo: o stream (e o canal que ele guarda) morre com o dono")


func _client_with_channel(transport) -> WeakRef:
	var api := ApiClient.new(transport)
	api.player_token = "t-1"
	api.open_player_channel()
	eq(transport.channels.size(), 1, "o canal do jogador abriu")
	return weakref(api)


func test_the_player_client_is_freed_with_its_channel_open() -> void:
	var transport := FakeTransport.new()

	var api_ref: WeakRef = _client_with_channel(transport)

	eq(api_ref.get_ref(), null, "sem ciclo: o cliente do jogador morre com o dono mesmo com o canal aberto")


## Ao sair da árvore (fechar o jogo, voltar ao menu) o transporte fecha cada canal avisando quem o guarda: o comando que esperava
## resposta (ex.: soltar a pausa de popup no fechar) é solto com status 0 em vez de prender o cliente para sempre.
func test_leaving_the_tree_drops_each_channel_and_releases_a_player_command_waiting_on_it() -> void:
	var transport := HttpTransport.new()
	tree.root.add_child(transport)
	var api := ApiClient.new(transport)
	api.player_token = "t-1"
	api.open_player_channel()
	var pending = api._Pending.new()
	api._player_pending[1] = pending
	var got: Array = []
	pending.done.connect(func(reply: Dictionary): got.append(int(reply.status)))
	var closed: Array = []
	api.player_channel.closed.connect(func(): closed.append(true))

	tree.root.remove_child(transport)

	eq(closed, [true], "o canal avisou a queda uma vez")
	eq(got, [0], "o comando sem resposta foi solto")
	eq([api.player_channel, api._player_pending.size(), transport._channels.size()], [null, 0, 0], "ninguém segura mais o canal")
	eq(transport.closing, true)
	transport.free()


func test_a_stream_whose_transport_is_closing_does_not_try_to_reconnect() -> void:
	var transport := ClosingTransport.new()
	transport.on("GET /visual/subscribe", {"status": 200, "body": Fx.snapshot()})
	var stream = CursorStream.new(transport, tree)
	stream.validate_shapes = false
	var waits: Array = []
	stream.sleeper = func(seconds: float): waits.append(seconds)
	await stream.subscribe("World")
	transport.closing = true

	transport.channels[0].drop()

	eq([stream.state, waits], ["idle", []], "o jogo fechando: nada de nova tentativa")


## A API reiniciou: a sessão do cliente não existe mais (401) e o corpo foi solto no servidor. O HUD deixa de conduzir e oferece a volta
## do mesmo corpo; a próxima entrada pede sessão nova com a mesma identidade.
func test_when_the_server_forgot_the_session_the_hud_stops_driving_and_offers_the_same_body_back() -> void:
	var transport := FakeTransport.new()
	transport.on("POST /sessions", {"status": 200, "body": {"sessionToken": "t-1", "playerId": "p-1"}})
	transport.channel_replier = func(command: Dictionary) -> Dictionary:
		return {"seq": command.seq, "ok": true, "status": 200, "body": {"npcId": 7, "playerId": "p-1"}}
	var api := ApiClient.new(transport)
	api.validate_shapes = false
	var hud := PlayerHud.new()
	hud.api = api
	hud.labels = ActionLabels.new()
	hud.player_id = "p-1"
	hud.session_enabled = true
	var asked: Array = []
	hud.return_requested.connect(func(id: int): asked.append(id))
	await hud.incarnate(7, "Ana")
	eq([hud.is_active, hud.has_session], [true, true])
	transport.on("GET /players/p-1/time", {"status": 401, "body": null})

	await hud.refresh_time()

	eq(hud.is_active, false, "não finge conduzir o corpo que o servidor soltou")
	eq([hud.has_session, api.player_token, api.player_channel], [false, "", null], "a sessão velha cai")
	check("reiniciou" in hud.status_text, hud.status_text)
	eq([hud.return_button.visible, hud.return_button.text], [true, "Voltar como Ana"])
	hud.return_button.pressed.emit()
	eq(asked, [7], "o botão traz o mesmo corpo")
	hud.free()
