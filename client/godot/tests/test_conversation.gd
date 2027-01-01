extends "res://tests/test_base.gd"

const ConversationWindow := preload("res://Scenes/conversation_window.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const App := preload("res://Scenes/app.gd")
const Fx := preload("res://tests/fixtures.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")


func _api(transport) -> Object:
	var api := ApiClient.new(transport)
	api.validate_shapes = false
	return api


func _window(transport) -> Object:
	var window := ConversationWindow.new()
	window.api = _api(transport)
	return window


class SlowTransport extends "res://tests/fake_transport.gd":
	signal release()

	func request(method: String, path: String, body: Variant = null, extra_headers: Dictionary = {}) -> Dictionary:
		if path.begins_with("/conversations/send"):
			await release
		return await super.request(method, path, body, extra_headers)


func _accepting(slow: bool = false) -> Object:
	var transport := SlowTransport.new() if slow else FakeTransport.new()
	transport.on("POST /conversations/start", {"status": 200, "body": {"decision": "Accepted", "sessionId": 9}})
	transport.on("POST /conversations/send", {"status": 200, "body": {"dialogue": "Bom dia!", "emotion": "happy", "intent": "greet", "proposedActions": ["Eat"]}})
	transport.on("POST /conversations/end", {"status": 200, "body": {"result": "Ok"}})
	return transport


func test_start_posts_the_npc_and_only_accepted_opens_the_window() -> void:
	var transport := _accepting()
	var window := _window(transport)
	await window.start(7, "Ana")
	eq(transport.bodies["POST /conversations/start"], [{"npcId": 7}], "pede a conversa com o NPC")
	eq(window.is_open, true)
	eq(window.session_id, 9)
	window.free()

	var expected := {"RejectedBusy": "no meio de outra coisa", "RejectedHostile": "não quer falar", "RejectedUnavailable": "não está disponível"}
	for decision in expected:
		var refused := FakeTransport.new()
		refused.on("POST /conversations/start", {"status": 200, "body": {"decision": decision, "sessionId": null}})
		var other := _window(refused)
		var warnings: Array = []
		other.warning.connect(func(text: String): warnings.append(text))
		await other.start(7, "Ana")
		eq(other.is_open, false, decision + ": a janela não abre")
		check(warnings.size() == 1 and expected[decision] in warnings[0], "%s: motivo em português: %s" % [decision, str(warnings)])
		other.free()


func test_send_shows_dialogue_and_emotion_and_ignores_proposed_actions() -> void:
	var transport := _accepting()
	var window := _window(transport)
	await window.start(7, "Ana")

	await window.send("Olá")

	eq(transport.bodies["POST /conversations/send"], [{"sessionId": 9, "message": "Olá"}])
	eq(window.lines.size(), 2, "fala do jogador e resposta")
	eq(window.lines[1], {"who": "Ana", "text": "Bom dia!", "emotion": "happy"})
	eq(window.status_text, "", "acabou o 'pensando…'")
	var writes: Array = transport.calls.filter(func(c: String) -> bool: return c.begins_with("POST") and not c.begins_with("POST /conversations/"))
	eq(writes, [], "nenhuma rota de escrita além das três de conversa")
	window.free()


func test_thinking_state_then_timeout_drops_the_late_reply() -> void:
	var transport := _accepting(true)
	var window := _window(transport)
	tree.root.add_child(window)
	var warnings: Array = []
	window.warning.connect(func(text: String): warnings.append(text))
	await window.start(7, "Ana")
	window.send("Olá") # sem await: ainda esperando
	eq(window.waiting, true, "mostra 'pensando…' enquanto aguarda")
	check(not window._deadline.is_stopped() and window._deadline.time_left > 7.0, "o prazo de 8 s foi armado ao enviar")
	check("pensando" in window.status_text)
	window._deadline.timeout.emit()
	eq(window.waiting, false, "a espera acaba no prazo + margem")
	eq(warnings.size(), 1, "avisa que demorou")
	transport.release.emit()
	await tree.process_frame
	eq(window.lines.size(), 1, "a resposta tardia não entra no histórico")
	window.free()


func test_404_and_409_end_the_window_with_a_warning() -> void:
	for case in [[404, null, "não existe mais"], [409, "npc-dead", "morreu"], [409, "session-ended", "encerrada"]]:
		var transport := _accepting()
		transport.on("POST /conversations/send", {"status": case[0], "body": case[1]})
		var window := _window(transport)
		var warnings: Array = []
		window.warning.connect(func(text: String): warnings.append(text))
		await window.start(7, "Ana")
		await window.send("Olá")
		eq(window.is_open, false, "%d fecha a janela" % case[0])
		check(warnings.size() == 1 and case[2] in warnings[0], "%d avisa: %s" % [case[0], str(warnings)])
		window.free()


func test_closing_posts_end_with_the_session() -> void:
	var transport := _accepting()
	var window := _window(transport)
	await window.start(7, "Ana")
	await window.end_conversation()
	eq(transport.bodies["POST /conversations/end"], [{"sessionId": 9}])
	eq(window.is_open, false)
	await window.end_conversation()
	eq(transport.count_calls("POST /conversations/end"), 1, "fechar de novo não reenvia")
	window.free()


func test_shapes_are_frozen_and_checked() -> void:
	var start_shape = ApiClient.ShapeValidator.load_shape("conversation-start")
	var send_shape = ApiClient.ShapeValidator.load_shape("conversation-send")
	eq(ApiClient.ShapeValidator.validate({"decision": "RejectedBusy", "sessionId": null}, start_shape), [])
	check(not ApiClient.ShapeValidator.validate({"sessionId": 1}, start_shape).is_empty(), "sem decision reprova")
	check(not ApiClient.ShapeValidator.validate({"dialogue": "x", "emotion": "happy", "intent": 3, "proposedActions": []}, send_shape).is_empty(), "intent não-string reprova")
	eq(ApiClient.ShapeValidator.validate({"dialogue": "x", "emotion": "happy", "intent": "greet", "proposedActions": [], "source": "claude", "fallback": "none", "ended": false}, send_shape), [], "#303: fonte, reserva e fim")
	var spent := {"latencyMs": 800, "tokens": 1660, "conversationTurns": 1, "conversationTokens": 1660, "conversationLatencyMs": 800, "sessionTokens": 1660, "retryInSeconds": 0}
	eq(ApiClient.ShapeValidator.validate({"dialogue": "x", "emotion": "happy", "intent": "greet", "proposedActions": [], "source": "claude", "fallback": "none", "ended": false, "usage": spent}, send_shape), [], "#60: o gasto da conta")
	for note in [null, "Ana estranhou"]: # #707
		eq(ApiClient.ShapeValidator.validate({"dialogue": "x", "emotion": "happy", "intent": "greet", "proposedActions": [], "source": "rules", "fallback": "none", "ended": false, "note": note}, send_shape), [], "o que o motor ouviu")
	check(not ApiClient.ShapeValidator.validate({"dialogue": "x", "emotion": "happy", "intent": "greet", "proposedActions": [], "source": "claude", "fallback": "none", "ended": false, "usage": {"tokens": "muitos"}}, send_shape).is_empty(), "#60: gasto mal formado reprova")


## #303: a resposta que veio das regras (sem chave, tempo, orçamento) mostra o porquê; a do Claude não mostra nada.
func test_fallback_reply_says_why_and_the_engine_can_end_the_conversation() -> void:
	var transport := _accepting()
	transport.on("POST /conversations/send", {"status": 200, "body": {"dialogue": "Bom dia!", "emotion": "friendly", "intent": "greet", "proposedActions": [], "source": "rules", "fallback": "no-credential", "ended": false}})
	var window := _window(transport)
	await window.start(7, "Ana")
	await window.send("Oi")
	eq(window.lines[1].text, "Bom dia!", "a conversa segue com a regra")
	check("conta Claude" in window.status_text, "#329: aviso discreto do porquê: " + window.status_text)

	transport.on("POST /conversations/send", {"status": 200, "body": {"dialogue": "Oi, tudo bem?", "emotion": "friendly", "intent": "greet", "proposedActions": [], "source": "claude", "fallback": "none", "ended": false}})
	await window.send("Tudo")
	eq(window.status_text, "", "resposta da LLM sem aviso")

	var warnings: Array = []
	window.warning.connect(func(text: String): warnings.append(text))
	transport.on("POST /conversations/send", {"status": 200, "body": {"dialogue": "Preciso ir, até logo.", "emotion": "neutral", "intent": "farewell", "proposedActions": ["end_conversation"], "source": "claude", "fallback": "none", "ended": true}})
	await window.send("Fica mais?")
	eq(window.is_open, false, "o motor fechou a sessão: a janela fecha")
	check(warnings.size() == 1 and "Preciso ir" in warnings[0], "a última fala não some: " + str(warnings))
	eq(transport.count_calls("POST /conversations/end"), 0, "o motor já encerrou: o cliente não pede de novo")
	window.free()


## #237: o painel de conversa do modo jogador: histórico inteiro (rola até a última fala) e a dica de teclas fora do caminho.
func test_game_style_history_scrolls_to_the_last_line_and_keeps_its_height() -> void:
	var transport := _accepting()
	transport.on("POST /conversations/send", {"status": 200, "body": {"dialogue": "Bom dia, que bom te ver por aqui. Por aqui está tudo em ordem, como sempre.", "emotion": "friendly", "intent": "greet", "proposedActions": []}})
	var window := _window(transport)
	window.game_style = true
	window.set_anchors_preset(Control.PRESET_FULL_RECT)
	window.anchor_top = 1.0
	window.offset_left = 310
	window.offset_right = -430
	window.offset_top = -262
	window.offset_bottom = -34
	tree.root.add_child(window)
	await window.attach(7, "Coris", 9)
	for i in 6:
		await window.send("Bom dia! Como vai?")
		await tree.process_frame
	await tree.process_frame
	await tree.process_frame
	eq(window.lines.size(), 12)
	check(window._scroll.size.y >= window.HISTORY_MIN_HEIGHT, "o histórico não encolhe abaixo do mínimo: %s" % window._scroll.size.y)
	check(window.at_bottom(), "a rolagem acompanha a última fala")
	var viewport: Rect2 = window.get_viewport_rect()
	check(window.get_global_rect().end.y <= viewport.end.y + 1.0 and window.get_global_rect().position.y >= 0.0, "o painel cabe na tela: %s" % str(window.get_global_rect()))
	window.queue_free()


func test_the_covered_hint_is_hidden_while_the_conversation_is_open() -> void:
	var transport := _accepting()
	var window := _window(transport)
	var hint := Label.new()
	tree.root.add_child(hint)
	var modal = load("res://Scenes/modal.gd").new() # #240: o registro único cobre a dica e segue a janela
	modal.cover(hint)
	tree.root.add_child(window)
	modal.watch(window)
	await window.attach(7, "Coris", 9)
	eq(hint.visible, false, "a dica de teclas some com a conversa aberta")
	await window.end_conversation()
	eq(hint.visible, true, "e volta ao encerrar")
	hint.queue_free()
	window.queue_free()


func test_app_button_and_t_key_start_a_conversation_and_esc_ends_it() -> void:
	old_keys()
	var transport := FakeTransport.new()
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": []})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 0 * 3600000, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": Fx.snapshot(0, {
		"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")})
	transport.on("GET /npcs/7", Fx.npc_inspect([]))
	transport.on("POST /conversations/start", {"status": 200, "body": {"decision": "Accepted", "sessionId": 9}})
	transport.on("POST /conversations/end", {"status": 200, "body": {"result": "Ok"}})
	var app := App.new()
	tree.root.add_child(app)
	await app.start(transport, false)
	await app.select_npc(7)

	await app.inspector.choose("talk")
	await tree.process_frame
	eq(app.conversation.is_open, true, "Conversar abre")

	var esc := InputEventKey.new()
	esc.keycode = KEY_ESCAPE
	esc.pressed = true
	app._unhandled_input(esc)
	await tree.process_frame
	eq(app.conversation.is_open, false, "Esc encerra")
	eq(transport.count_calls("POST /conversations/end"), 1)

	var t := InputEventKey.new()
	t.keycode = KEY_T
	t.pressed = true
	app._unhandled_input(t)
	await tree.process_frame
	eq(app.conversation.is_open, true, "T conversa com o NPC selecionado")
	app.queue_free()


func _find_button(node: Node, text: String) -> Button:
	for child in node.get_children():
		if child is Button and child.text == text:
			return child
		var found := _find_button(child, text)
		if found != null:
			return found
	return null


func test_emotion_is_shown_with_portuguese_name_and_colour() -> void:
	var window := _window(_accepting())
	await window.start(7, "Ana")
	await window.send("Olá")

	var label: Label = window._line_node(window.lines[1])

	check("(feliz)" in label.text and "Bom dia!" in label.text, "nome da emoção em português: " + label.text)
	eq(label.get_theme_color("font_color"), Color("7ccf88"), "cor da emoção")
	check(not (window._line_node(window.lines[0]) as Label).has_theme_color_override("font_color"), "fala do jogador sem cor de emoção")
	window.free()


func test_reply_deadline_is_the_server_budget_plus_margin() -> void:
	var window := _window(_accepting())
	eq(window._deadline.wait_time, 10.0, "#303: até 7 s do servidor com o Claude (6 s de chamada + 1 s de reserva) + margem")
	check(window._deadline.one_shot, "prazo único")
	window.free()


func test_a_malformed_start_reply_is_rejected_by_the_frozen_shape() -> void:
	var transport := FakeTransport.new()
	transport.on("POST /conversations/start", {"status": 200, "body": {"sessionId": 3}})
	var window := ConversationWindow.new()
	window.api = ApiClient.new(transport) # validate_shapes ligado
	var warnings: Array = []
	window.warning.connect(func(text: String): warnings.append(text))

	await window.start(7, "Ana")

	eq(window.is_open, false, "resposta fora do contrato não abre a janela")
	eq(warnings.size(), 1)
	window.free()


func test_open_window_makes_no_requests_while_frames_pass() -> void:
	var transport := _accepting()
	var window := _window(transport)
	tree.root.add_child(window)
	await window.start(7, "Ana")
	var before: int = transport.calls.size()
	for i in 5:
		await tree.process_frame
	eq(transport.calls.size(), before, "nenhuma requisição por frame")
	window.free()


func test_returning_to_the_menu_ends_the_open_conversation_once() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": []})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 0 * 3600000, "tickDeltaMs": 3600000, "year": 0}})
	# Sem o snapshot do mundo o `start` tenta assinar de novo para sempre (pendurava o teste).
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": Fx.snapshot(0, {
		"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")})
	transport.on("POST /conversations/start", {"status": 200, "body": {"decision": "Accepted", "sessionId": 4}})
	transport.on("POST /conversations/end", {"status": 200, "body": {"result": "Ok"}})
	var app := App.new()
	tree.root.add_child(app)
	await app.start(transport, false)
	await app.talk_to(7)

	await app.release_observation()

	eq(transport.count_calls("POST /conversations/end"), 1, "voltar ao menu encerra a conversa uma vez")
	app.queue_free()


func test_esc_inside_the_text_field_ends_the_conversation_once() -> void:
	var transport := _accepting()
	var window := _window(transport)
	await window.start(7, "Ana")
	var esc := InputEventKey.new()
	esc.keycode = KEY_ESCAPE
	esc.pressed = true

	window.input.gui_input.emit(esc)
	await tree.process_frame

	eq(window.is_open, false, "Esc com o foco no campo encerra")
	eq(transport.count_calls("POST /conversations/end"), 1)
	window.free()


func test_a_5xx_on_send_warns_and_leaves_the_window_usable() -> void:
	var transport := _accepting()
	transport.on("POST /conversations/send", {"status": 500, "body": null})
	var window := _window(transport)
	var warnings: Array = []
	window.warning.connect(func(text: String): warnings.append(text))
	await window.start(7, "Ana")

	await window.send("Olá")

	eq(warnings.size(), 1, "avisa o erro")
	check("erro 500" in warnings[0], warnings[0])
	eq(window.is_open, true, "a janela segue aberta")
	eq(window.waiting, false, "pode tentar de novo")
	window.free()


func test_api_rejects_start_and_send_bodies_that_break_the_frozen_shape() -> void:
	var transport := FakeTransport.new()
	transport.on("POST /conversations/start", {"status": 200, "body": {"sessionId": 3}})
	transport.on("POST /conversations/send", {"status": 200, "body": {"dialogue": "oi", "intent": "greet", "proposedActions": []}})
	var api := ApiClient.new(transport) # validate_shapes ligado
	var errors: Array = []
	api.contract_error.connect(func(route: String, _e: Array): errors.append(route))

	var started: Dictionary = await api.conversation_start(7)
	var sent: Dictionary = await api.conversation_send(3, "oi")

	eq(started.ok, false, "start sem 'decision' reprova")
	eq(sent.ok, false, "send sem 'emotion' reprova")
	eq(errors, ["/conversations/start", "/conversations/send"])


func test_end_button_ends_the_conversation_once() -> void:
	var transport := _accepting()
	var window := _window(transport)
	await window.start(7, "Ana")

	_find_button(window, "Encerrar (Esc)").pressed.emit()
	await tree.process_frame

	eq(window.is_open, false)
	eq(transport.count_calls("POST /conversations/end"), 1, "o botão envia /end uma vez")
	window.free()


func test_full_cycle_only_calls_the_three_conversation_routes() -> void:
	var transport := _accepting()
	var window := _window(transport)
	await window.start(7, "Ana")
	await window.send("Olá")
	await window.end_conversation()

	eq(transport.calls, ["POST /conversations/start", "POST /conversations/send", "POST /conversations/end"], "início, envio e fim: nada além")
	window.free()


## #455: as falas do motor (sem lista fixa no cliente): o que o jogador diz, a interação que dispara, se vale e o motivo.
const OFFER := {"playerId": "p1", "npcId": 7, "choices": [
	{"id": "greet-morning", "text": "Bom dia, Ana! Como vai?", "interaction": null, "available": true, "reason": null, "effect": null, "end": false},
	{"id": "compliment", "text": "Você está com uma cara ótima hoje!", "interaction": "compliment", "available": true, "reason": null, "effect": "social", "end": false},
	{"id": "hug", "text": "Vem cá, me dá um abraço!", "interaction": "hug", "available": false, "reason": "Ana está dormindo", "effect": "social", "end": false},
	{"id": "bye", "text": "Até logo, Ana!", "interaction": null, "available": true, "reason": null, "effect": null, "end": true}]}


func _game_window(transport) -> Object:
	transport.on("GET /players/p1/dialogue/7", {"status": 200, "body": OFFER})
	transport.on("POST /players/p1/interact", {"status": 200, "body": {"kind": "dialogue", "id": 7, "verb": "compliment", "quantity": 0, "value": 0, "outcome": "done", "note": "Ana gostou do elogio (+5)", "pose": {"npcId": 1, "playerId": "p1", "x": 0, "y": 0}}})
	var window := _window(transport)
	window.game_style = true
	window.player_id = "p1"
	return window


func test_game_style_choices_come_from_the_engine_and_not_from_a_fixed_list() -> void:
	var transport := _accepting()
	var window := _game_window(transport)
	await window.attach(7, "Ana", 9)
	eq(window.get("CHOICES"), null, "nenhuma lista fixa de falas no cliente")
	eq(transport.count_calls("GET /players/p1/dialogue/7"), 1, "as falas são pedidas ao motor ao abrir")
	eq(window.choices_row.get_child_count(), 4, "uma tecla por fala do motor")
	eq((window.choices_row.get_child(0) as Button).text, "1  Bom dia, Ana! Como vai?")
	var dimmed: Button = window.choices_row.get_child(2)
	check(dimmed.modulate.a < 1.0 and "dormindo" in dimmed.text, "a que não vale vem esmaecida com o motivo: " + dimmed.text)
	await window.pick(0)
	eq(transport.bodies["POST /conversations/send"].back().message, "Bom dia, Ana! Como vai?", "a fala do motor vai como texto")
	eq(transport.count_calls("POST /players/p1/interact"), 0, "só conversa: nada além da fala")
	eq(transport.count_calls("GET /players/p1/dialogue/7"), 2, "depois da resposta, relê as falas de agora")
	window.free()


func test_free_text_says_whose_body_speaks_and_shows_what_the_engine_heard() -> void: # #707
	var transport := _accepting()
	transport.on("POST /conversations/send", {"status": 200, "body": {"dialogue": "Oi.", "emotion": "neutral", "intent": "greet", "proposedActions": [], "note": "Ana estranhou ser chamado de Bia"}})
	var window := _game_window(transport)
	await window.attach(7, "Ana", 9)
	await window.send("Oi Bia!")
	eq(transport.bodies["POST /conversations/send"].back(), {"sessionId": 9, "message": "Oi Bia!", "playerId": "p1"}, "diz de quem é o corpo que fala")
	var said: Array = window.lines.map(func(l): return l.text)
	check(said.find("Ana estranhou ser chamado de Bia") == said.find("Oi.") - 1 and said.find("Oi.") > 0, "o que o motor ouviu vem antes da resposta: " + str(said))
	window.free()


func test_number_keys_pick_and_an_effect_goes_through_the_engine_before_the_line() -> void:
	var transport := _accepting()
	var window := _game_window(transport)
	tree.root.add_child(window)
	await window.attach(7, "Ana", 9)
	var two := InputEventKey.new()
	two.keycode = KEY_2
	two.pressed = true
	window._unhandled_input(two)
	for i in 4:
		await tree.process_frame
	eq(transport.bodies["POST /players/p1/interact"], [{"kind": "dialogue", "id": 7, "verb": "compliment"}], "a tecla 2 escolhe o elogio: o motor faz a interação do catálogo")
	eq(transport.bodies["POST /conversations/send"].back().message, "Você está com uma cara ótima hoje!", "e a fala vai pela conversa")
	check(window.lines.any(func(l): return l.who == "" and "gostou do elogio" in l.text), "o resultado do motor entra no histórico: " + str(window.lines))
	window.queue_free()


## #1462: sem alcançar o nome, a janela chama a pessoa como o motor a descreve, diz o que falta e como alcançar; perguntado, o nome entra no título.
func test_an_unreached_name_says_so_and_the_title_learns_it_when_asked() -> void:
	var transport := _accepting()
	var window := _game_window(transport)
	var missing := "Você ainda não alcança esta lembrança. Precisa de Memória quase toda: fique mais tempo no corpo."
	var unsure := {"playerId": "p1", "npcId": 7, "name": "A padeira", "unreached": missing, "choices": [
		{"id": "ask-name", "text": "Como é mesmo o seu nome?", "interaction": null, "available": true, "reason": null, "effect": "ask-name", "end": false}]}
	transport.on("GET /players/p1/dialogue/7", {"status": 200, "body": unsure})
	await window.attach(7, "Ana", 9)
	eq(window._title.text, "Conversando com A padeira", "o título não entrega o nome")
	eq([window._gap.visible, window._gap.text], [true, missing], "diz que falta alcançar, e como")
	eq(ApiClient.ShapeValidator.validate(unsure, ApiClient.ShapeValidator.load_shape("player-dialogue")), [], "a forma aceita o que falta")
	transport.on("POST /players/p1/interact", {"status": 200, "body": {"kind": "dialogue", "id": 7, "verb": "ask-name", "quantity": 0, "value": 0, "outcome": "done",
		"note": "Ana achou graça e disse o nome", "pose": {"npcId": 1, "playerId": "p1", "x": 0, "y": 0}}})
	transport.on("GET /players/p1/dialogue/7", {"status": 200, "body": OFFER.merged({"name": "Ana"})})
	await window.pick(0)
	eq(transport.bodies["POST /players/p1/interact"], [{"kind": "dialogue", "id": 7, "verb": "ask-name"}], "o motor decide")
	eq([window._title.text, window._gap.visible], ["Conversando com Ana", false], "aprendido, o nome aparece e o aviso sai")
	window.free()


## #1462: poucas falas na frente, as outras em "Mais", e a que já foi dita não volta.
func test_front_lines_more_and_no_repeats() -> void:
	var transport := _accepting()
	var window := _game_window(transport)
	var list: Array = ["greet", "news", "work", "help"].map(func(id: String) -> Dictionary:
		return {"id": id, "text": id, "interaction": null, "available": true, "reason": null, "effect": "talk" if id == "greet" else null, "end": false, "more": id in ["work", "help"]})
	list.append({"id": "bye", "text": "bye", "interaction": null, "available": true, "reason": null, "effect": null, "end": true})
	transport.on("GET /players/p1/dialogue/7", {"status": 200, "body": {"playerId": "p1", "npcId": 7, "choices": list}})
	var texts := func() -> Array: return window.choices_row.get_children().map(func(b: Button) -> String: return b.text)
	await window.attach(7, "Ana", 9)
	eq(texts.call(), ["1  greet", "2  news", "3  bye", "4  Mais"], "três na frente e o resto em Mais")
	await window.pick(0)
	eq(texts.call(), ["1  news", "2  work", "3  bye", "4  Mais"], "a dita sai e a seguinte entra no lugar")
	window._show_more()
	eq(texts.call(), ["1  news", "2  work", "3  help", "4  bye"], "Mais abre o resto")
	window.free()


## #1462: a janela tem a altura do que foi dito, sem vão, e nunca passa do alto que lhe cabe.
func test_the_player_window_is_as_tall_as_what_was_said() -> void:
	var window := _game_window(_accepting())
	window.anchor_top = 1.0
	window.anchor_bottom = 1.0
	window.offset_right = 440
	window.offset_bottom = -12
	window.offset_top = -12
	window.top_room = 64.0
	tree.root.add_child(window)
	await window.attach(7, "Ana", 9)
	for i in 4:
		await tree.process_frame
	check(not window._scroll.visible, "sem fala nenhuma, o histórico não ocupa a janela")
	var empty: float = window.size.y
	for i in 40:
		window._add_line("Ana", "Uma fala qualquer, comprida o bastante para quebrar em mais de uma linha na coluna da conversa.", "")
	for i in 4:
		await tree.process_frame
	check(window.size.y > empty, "cresce com a conversa")
	check(window.get_global_rect().position.y >= 63.0, "até o alto que lhe cabe: %s" % window.get_global_rect())
	check(window.at_bottom(), "a última fala à vista")
	window.free()


func test_an_unavailable_choice_sends_nothing_and_says_why() -> void:
	var transport := _accepting()
	var window := _game_window(transport)
	await window.attach(7, "Ana", 9)
	await window.pick(2)
	eq(transport.count_calls("POST /players/p1/interact"), 0, "não pede a interação")
	eq(transport.count_calls("POST /conversations/send"), 0, "nem diz a fala")
	check("dormindo" in window.status_text, "mostra o motivo do motor: " + window.status_text)
	eq(window.is_open, true)
	window.free()


func test_the_engine_farewell_ends_and_a_refused_effect_does_not_say_the_line() -> void:
	var transport := _accepting()
	var window := _game_window(transport)
	await window.attach(7, "Ana", 9)
	transport.on("POST /players/p1/interact", {"status": 409, "body": {"error": "409 fala: Ana está ocupada"}})
	await window.pick(1)
	eq(transport.count_calls("POST /conversations/send"), 0, "o motor recusou: a fala não vai")
	check("ocupada" in window.status_text, window.status_text)
	await window.pick(3)
	eq(window.is_open, false, "a despedida do motor encerra a conversa")
	window.free()


func test_the_dialogue_shape_is_frozen_and_checked() -> void:
	var shape = ApiClient.ShapeValidator.load_shape("player-dialogue")
	check(shape != null, "a forma está gravada")
	eq(ApiClient.ShapeValidator.validate(OFFER, shape), [])
	check(not ApiClient.ShapeValidator.validate({"playerId": "p1", "npcId": 7, "choices": [{"id": "x", "text": "y"}]}, shape).is_empty(), "sem available reprova")


static func _send_body(fallback: String, usage: Variant = null) -> Dictionary:
	var body := {"dialogue": "Bom dia!", "emotion": "friendly", "intent": "greet", "proposedActions": [], "source": "claude" if fallback == "none" else "rules",
		"fallback": fallback, "ended": false}
	if usage != null:
		body["usage"] = usage
	return {"status": 200, "body": body}


static func _spent(latency: int, tokens: int, conversation: int, session: int, retry := 0) -> Dictionary:
	return {"latencyMs": latency, "tokens": tokens, "conversationTurns": 1, "conversationTokens": conversation, "conversationLatencyMs": latency,
		"sessionTokens": session, "retryInSeconds": retry}


## #60: a conta é do jogador: cada erro dela diz o porquê, quando o Claude volta e o que fazer, e a conversa segue (as regras respondem).
func test_each_account_error_says_why_when_it_comes_back_and_what_to_do() -> void:
	var transport := _accepting()
	var window := _window(transport)
	await window.start(7, "Ana")
	var cases := [
		["rate-limited", 20, "limite de pedidos", "volta em 20 s"],
		["no-credit", 120, "sem crédito", "adicione crédito"],
		["auth-expired", 60, "recusou a sua chave", "Conta Claude"],
		["budget", 0, "teto de gasto de hoje", "Conta Claude"],
		["offline", 10, "sem conexão", "internet"],
		["overloaded", 4, "sobrecarregado", "volta em 4 s"],
		["timeout", 0, "demorou demais", "Resposta sem o Claude"],
		["invalid", 0, "não aceita", "Resposta sem o Claude"],
	]
	for case in cases:
		transport.on("POST /conversations/send", _send_body(case[0], _spent(0, 0, 0, 1660, case[1])))
		await window.send("Oi")
		check(case[2] in window.status_text and case[3] in window.status_text, "%s: %s" % [case[0], window.status_text])
		eq(window.is_open, true, "%s: a janela segue usável" % case[0])
		eq(window.waiting, false, "%s: nada fica esperando" % case[0])
	check("10 min" in ConversationWindow.fallback_message("rate-limited", 600), "minutos acima de 1 min")
	window.free()


## #60: o gasto da conta, discreto: latência e tokens do turno, da conversa e da sessão; some num servidor sem o Claude.
func test_the_spend_line_shows_latency_and_tokens_and_hides_without_claude() -> void:
	var transport := _accepting()
	transport.on("POST /conversations/send", _send_body("none", _spent(820, 1660, 3320, 21300)))
	var window := _window(transport)
	await window.start(7, "Ana")
	await window.send("Oi")
	eq(window.usage_text, "Claude 0,8 s · 1.660 tokens · conversa 3.320 · sessão 21.300", "a linha do gasto")
	eq(window._usage.visible, true, "visível")
	eq(window.status_text, "", "pelo Claude: sem aviso")

	transport.on("POST /conversations/send", _send_body("none"))
	await window.send("E aí?")
	eq(window.usage_text, "", "servidor sem o Claude: sem linha de gasto")
	eq(window._usage.visible, false, "escondida")
	eq(ConversationWindow.tokens(1234567), "1.234.567", "milhar com ponto")
	eq(ConversationWindow.tokens(12), "12", "número pequeno")
	eq(ConversationWindow._seconds(1450), "1,5 s", "meio para cima, igual em todo sistema")
	eq(ConversationWindow._seconds(1449), "1,4 s", "abaixo do meio")
	eq(ConversationWindow._seconds(12345), "12,3 s", "acima de 10 s")
	eq(ConversationWindow._seconds(0), "0,0 s", "zero")
	window.free()


## #1450: a janela do jogador larga o corpo ao andar, volta a segurar se ele parou perto, e fecha quando o motor diz que a conversa acabou.
func test_walking_away_closes_the_window_when_the_engine_says_so() -> void:
	var transport := _accepting()
	var pose := {"npcId": 1, "playerId": "p-1", "talk": {"with": 7, "ended": false}}
	transport.on("GET /players/p-1/pose", func(_path: String) -> Dictionary: return {"status": 200, "body": pose})
	var window := _window(transport)
	window.game_style = true
	window.player_id = "p-1"
	tree.root.add_child(window)
	var seen: Array = []
	window.walked.connect(func(): seen.append("andou"))
	window.stayed.connect(func(): seen.append("parou"))
	window.closed.connect(func(): seen.append("fechou"))
	window.warning.connect(func(text: String): seen.append(text))
	await window.attach(7, "Ana", 9)
	await window.check_talk()
	eq(window.is_open, true, "os dois ainda conversam")

	var key := InputEventKey.new()
	key.keycode = KEY_W
	key.physical_keycode = KEY_W
	key.pressed = true
	window._unhandled_input(key)
	eq([window.walking, window.is_open, seen], [true, true, ["andou"]], "andar larga o corpo, e a conversa segue até o motor encerrar")
	window.choices = [{"id": "x", "text": "Oi", "available": true}]
	var digit := InputEventKey.new()
	digit.keycode = KEY_1
	digit.pressed = true
	window._unhandled_input(digit)
	eq(transport.count_calls("POST /players/p-1/interact") + transport.count_calls("POST /conversations/send"), 0, "#1452: andando, os números são da barra de atalhos")
	await window.check_talk()
	eq([window.walking, seen], [false, ["andou", "parou"]], "parou perto: a janela volta a segurar")

	window._unhandled_input(key)
	pose.talk = {"with": 7, "ended": false, "apart": true}
	await window.check_talk()
	eq([window.walking, window.is_open], [true, true], "longe, mas ainda dentro do tempo")
	pose.talk = {"with": 7, "ended": true, "words": "Ana fica falando sozinha"}
	await window.check_talk()
	eq([window.is_open, window.visible, window.walking], [false, false, false], "o motor encerrou: a janela some")
	eq(seen.slice(-2), ["fechou", "Ana fica falando sozinha."], "e diz como acabou")
	eq(transport.bodies["POST /conversations/end"], [{"sessionId": 9}], "a sessão do servidor também")
	window.free()


## #1450: com o controle, o analógico empurrado é andar: perto ainda, a janela não volta a segurar até ele soltar.
func test_the_stick_held_keeps_the_body_walking() -> void:
	var transport := _accepting()
	transport.on("GET /players/p-1/pose", func(_path: String) -> Dictionary: return {"status": 200, "body": {"npcId": 1, "playerId": "p-1", "talk": {"with": 7, "ended": false}}})
	var window := _window(transport)
	window.game_style = true
	window.player_id = "p-1"
	tree.root.add_child(window)
	await window.attach(7, "Ana", 9)
	var push := InputEventJoypadMotion.new()
	push.axis = JOY_AXIS_LEFT_Y
	push.axis_value = -0.9
	window._unhandled_input(push)
	await window.check_talk()
	eq(window.walking, true, "analógico empurrado: segue andando")
	var loose: InputEventJoypadMotion = push.duplicate()
	loose.axis_value = 0.0
	window._unhandled_input(loose)
	await window.check_talk()
	eq(window.walking, false, "soltou perto: a janela volta a segurar")
	window.free()


## #1450: servidor que não fala de conversa (mais antigo) não fecha a janela sozinho.
func test_a_server_without_the_talk_never_closes_the_window() -> void:
	var transport := _accepting()
	transport.on("GET /players/p-1/pose", {"status": 200, "body": {"npcId": 1, "playerId": "p-1"}})
	var window := _window(transport)
	window.game_style = true
	window.player_id = "p-1"
	tree.root.add_child(window)
	await window.attach(7, "Ana", 9)
	await window.check_talk()
	eq(window.is_open, true)
	window.free()


## #1458: ligar a conta sem sair da conversa: a tela abre por cima, a conversa continua atrás e as teclas 1–9 não falam por engano.
func test_the_account_opens_over_the_conversation_and_closing_it_keeps_the_talk() -> void:
	var transport := _accepting()
	transport.on("GET /llm/status", preload("res://tests/test_claude_account.gd").status("not-linked"))
	var window := _window(transport)
	tree.root.add_child(window)
	await window.start(7, "Ana")
	eq(window.status_text, "", "sem conta, nada insiste")
	Kit.find_button(window, "Conta Claude").pressed.emit()
	await tree.process_frame
	await tree.process_frame
	check(window.account != null and window.account.state == "not-linked", "abriu e já leu o estado")
	window.game_style = true
	window.choices = [{"id": "x", "text": "Oi", "available": true}]
	var key := InputEventKey.new()
	key.keycode = KEY_1
	key.pressed = true
	window._unhandled_input(key)
	eq(transport.count_calls("POST /conversations/send"), 0, "a tecla não fala com a tela aberta")
	window.account.close()
	eq([window.account, window.is_open], [null, true], "a conversa continua")
	await window.open_account()
	await window.end_conversation()
	eq(window.account, null, "a conversa acabou: a tela não fica sozinha")
	window.free()
