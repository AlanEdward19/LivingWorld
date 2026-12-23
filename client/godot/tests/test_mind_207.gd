extends "res://tests/test_base.gd"
## #207: a mente da pessoa possuída no cliente: painel próprio, pensamento distinto da fala, tudo pelo canal do jogador.

const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const MindWindow := preload("res://Scenes/mind_window.gd")
const Toasts := preload("res://Scenes/toasts.gd")

const ENTERED := {"npcId": 7, "name": "Ana", "emotion": "afraid", "facts": ["Estou com medo.", "Quero o meu corpo de volta."],
	"lines": [{"kind": "thought", "npcId": 7, "text": "Eu não faria isso.", "about": "Bateu em Bia"}]}


func _setup(status: int = 200) -> Dictionary:
	var transport := FakeTransport.new()
	transport.channel_replier = func(command: Dictionary) -> Dictionary:
		var reply := {"seq": command.seq, "ok": status == 200, "status": status}
		if status == 200:
			reply["body"] = ENTERED if command.command == "mind" else {"npcId": 7, "accepted": true}
		else:
			reply["error"] = "recusado"
		return reply
	var api := ApiClient.new(transport)
	api.validate_shapes = false
	api.player_token = "tok"
	api.open_player_channel()
	var window := MindWindow.new()
	window.api = api
	api.mind_said.connect(window.receive)
	return {"transport": transport, "api": api, "window": window}


func _push(api, kind: String, text: String, npc: int = 7) -> void:
	api.player_channel.push({"push": "mind", "kind": kind, "npcId": npc, "text": text, "emotion": "sad", "source": "engine", "fallback": "none", "about": "Comeu"})


func test_entering_talking_and_hearing_go_only_through_the_players_channel() -> void:
	var s := _setup()
	var window: Object = s.window
	await window.open()
	eq([window.is_open, window.visible, window.npc_name, window.lines.size()], [true, true, "Ana", 1], "abre com o que já foi dito")
	check("Estou com medo." in window._facts.text, "mostra o que ela sente")
	await window.send("Como você está?")
	eq(window.waiting, true, "a resposta vem depois, pelo canal")
	_push(s.api, "reply", "Estou com medo.")
	eq([window.waiting, window.lines[-1].kind], [false, "reply"])
	eq(s.api.player_channel.sent.map(func(c): return c.command), ["mind", "mindSay"], "comandos pelo canal")
	eq(s.transport.calls, ["WS /players/ws"], "nenhum pedido HTTP: o que ela diz não tem rota")
	window.free()


func test_a_thought_looks_unlike_a_reply_and_says_which_order() -> void:
	var s := _setup()
	var window: Object = s.window
	await window.open()
	_push(s.api, "reply", "Quero o meu corpo de volta.")
	_push(s.api, "thought", "Pelo menos isso eu precisava.")
	var rows: Array = window._history.get_children()
	var thought: Label = rows[-1].get_child(0)
	var reply: Label = rows[-2]
	check(rows[-1] is MarginContainer, "recuado")
	check(thought.get_theme_color("font_color") != reply.get_theme_color("font_color"), "cor própria")
	eq(thought.text, "Ana pensa (comeu): “Pelo menos isso eu precisava.”")
	eq(reply.text, "Ana: Quero o meu corpo de volta.")
	window.free()


func test_closed_the_thought_becomes_a_notice_and_stays_in_the_history() -> void:
	var s := _setup()
	var window: Object = s.window
	var heard: Array = []
	window.thought.connect(func(_name: String, text: String): heard.append(text))
	_push(s.api, "thought", "Eu faria outra coisa.")
	eq(heard, ["Eu faria outra coisa."], "sem a janela aberta ainda se ouve")
	eq(window._history.get_child_count(), 0, "fechada não cria nós")
	await window.open()
	_push(s.api, "thought", "De novo não.")
	eq(heard.size(), 1, "aberta, o pensamento fica no chat e não repete em aviso")
	var toasts := Toasts.new()
	toasts.push("Ana pensa: “x”", false, 0.0, MindWindow.THOUGHT)
	eq((toasts._items[-1].label as Label).get_theme_color("font_color"), MindWindow.THOUGHT, "o aviso tem a cor do pensamento")
	toasts.free()
	window.free()


func test_the_history_keeps_a_fixed_number_of_nodes() -> void:
	var s := _setup()
	var window: Object = s.window
	await window.open()
	for i in 200:
		_push(s.api, "thought", "pensamento %d" % i)
	eq([window.lines.size(), window._history.get_child_count()], [MindWindow.KEEP, MindWindow.KEEP], "nós contados")
	window.free()


func test_a_refusal_and_the_end_of_the_possession_leave_nothing_open() -> void:
	var s := _setup(403)
	var window: Object = s.window
	var warnings: Array = []
	window.warning.connect(func(text: String): warnings.append(text))
	await window.open()
	eq([window.is_open, warnings], [false, ["Só quem possui a pessoa entra na mente dela."]])
	window.free()
	s = _setup()
	window = s.window
	await window.open()
	window.forget()
	eq([window.is_open, window.lines.size(), window.npc_id], [false, 0, -1], "solto o corpo, a conversa some")
	window.free()


func test_the_thought_of_another_body_never_carries_the_previous_name() -> void:
	var s := _setup()
	var window: Object = s.window
	var heard: Array = []
	window.thought.connect(func(name: String, _text: String): heard.append(name))
	await window.open()
	await window.close()
	window.forget() # trocou de Ana para outra pessoa
	_push(s.api, "thought", "Eu não quis isto.", 8)
	await window.open()
	await window.close()
	_push(s.api, "thought", "Nem isto.", 9) # sem aviso de troca, o id basta
	eq(heard, ["", ""], "sem nome próprio o aviso usa o do corpo atual, nunca \"Ana\"")
	window.free()


func test_the_order_keeps_the_proper_name_and_has_no_nested_brackets() -> void:
	eq(MindWindow._order("Golpeou (com Bia Lima)"), "golpeou com Bia Lima")
	eq(MindWindow._order("Foi até Bia"), "foi até Bia")
