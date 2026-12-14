extends PanelContainer
## Janela de conversa com um NPC (`/conversations/start|send|end`). O servidor decide se o NPC aceita e o que
## ele responde (Claude com orçamento de tempo e reserva nas regras, #303); aqui só se mostra o diálogo, a emoção,
## o "pensando…" e, quando a resposta veio da reserva, um aviso discreto do porquê. `proposedActions` é ignorado de
## propósito: o motor valida e aplica, nunca o cliente (llm-boundary); `ended` é o motor dizendo que fechou a conversa.
## #455: no modo jogador as falas prontas são do motor (nenhuma lista fixa aqui): a que dispara algo vai antes pelo interact de sempre.

signal closed()
signal warning(text: String)

const HISTORY_MIN_HEIGHT := 110.0 ## #237: o histórico nunca encolhe a ponto de cortar linhas (cabem as últimas falas)
const REPLY_TIMEOUT := 10.0 ## orçamento do servidor (até 7 s com o Claude) + margem
## #303: por que a resposta veio das regras e não da LLM (o código vem do servidor em `fallback`). #329: `no-credential` e
## `auth-expired` dizem que a conta Claude do servidor não está ligada ou expirou ("no-key" é o código dos servidores antigos).
const FALLBACKS := {
	"no-credential": "o servidor não tem conta Claude ligada", "auth-expired": "a conta Claude do servidor expirou",
	"no-key": "sem chave do Claude", "budget": "orçamento da LLM esgotado", "timeout": "a LLM demorou",
	"error": "a LLM falhou", "invalid": "a LLM propôs algo que o mundo não aceita", "unconscious": "desacordado",
}
const REFUSALS := {
	"RejectedBusy": "%s está ocupado e não pode conversar agora.",
	"RejectedHostile": "%s não quer falar com você.",
	"RejectedUnavailable": "%s não está disponível para conversar.",
}
## #455: as falas que o jogador escolhe vêm do motor (`GET /players/{id}/dialogue/{npc}`): texto, a interação do catálogo que disparam, se valem e o motivo.
const MAX_KEYS := 9 ## as teclas 1–9
const DIM := Color(1, 1, 1, 0.45) ## a fala que não vale agora
const EMOTIONS := {
	"neutral": ["neutro", "c7ced9"], "concerned": ["preocupado", "e6c36a"], "happy": ["feliz", "7ccf88"],
	"annoyed": ["irritado", "e0955a"], "curious": ["curioso", "6ab7e6"], "afraid": ["com medo", "b48ee0"],
	"friendly": ["amigável", "8fd9b0"], "angry": ["furioso", "e07a74"], "sad": ["triste", "7f9bd0"],
	"suspicious": ["desconfiado", "c9a07a"],
}

var api
var npc_id := -1
var npc_name := ""
var session_id := -1
var is_open := false
var waiting := false
var lines: Array = [] ## [{who, text, emotion}] em ordem
var status_text := ""
var fallback_text := "" ## #303: o aviso da última resposta que veio das regras ("" quando veio de quem foi pedido)
var input: LineEdit
var game_style := false ## #233: modo jogador: a fala do NPC em destaque, escolhas numeradas (1–9) e texto livre com Enter
var player_id := "" ## #455: quem joga (as falas são do corpo dele); vazio = sem falas prontas, só o texto livre
var choices: Array = [] ## #455: [{id, text, interaction, available, reason, effect, end}] na ordem do motor
var choices_row: HFlowContainer
var spoken: Label ## a última fala do NPC, grande
var _title: Label
var _history: VBoxContainer
var _status: Label
var _send_button: Button
var _scroll: ScrollContainer
var _deadline: Timer
var _request := 0


func _init() -> void:
	visible = false
	grow_vertical = Control.GROW_DIRECTION_BEGIN # #237: se o conteúdo pedir mais altura, o painel cresce para cima (nunca para baixo da tela)
	var box := VBoxContainer.new()
	add_child(box)
	var header := HBoxContainer.new()
	box.add_child(header)
	_title = Label.new()
	_title.add_theme_font_size_override("font_size", 18)
	_title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	header.add_child(_title)
	var end_button := Button.new()
	end_button.text = "Encerrar (Esc)"
	end_button.pressed.connect(func(): end_conversation())
	header.add_child(end_button)
	_scroll = ScrollContainer.new()
	_scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	_scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	_scroll.custom_minimum_size.y = HISTORY_MIN_HEIGHT
	box.add_child(_scroll)
	_history = VBoxContainer.new()
	_history.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_scroll.add_child(_history)
	spoken = Label.new()
	spoken.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	spoken.add_theme_font_size_override("font_size", 17)
	spoken.visible = false
	box.add_child(spoken)
	_status = Label.new()
	_status.modulate = Color(1, 1, 1, 0.7)
	box.add_child(_status)
	choices_row = HFlowContainer.new()
	choices_row.visible = false
	box.add_child(choices_row)
	var row := HBoxContainer.new()
	box.add_child(row)
	input = LineEdit.new()
	input.placeholder_text = "diga algo…"
	input.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	input.text_submitted.connect(func(text: String): send(text))
	input.gui_input.connect(func(event: InputEvent):
		if event is InputEventKey and event.pressed and event.keycode == KEY_ESCAPE:
			input.accept_event()
			end_conversation())
	row.add_child(input)
	_send_button = Button.new()
	_send_button.text = "Enviar"
	_send_button.pressed.connect(func(): send(input.text))
	row.add_child(_send_button)
	_deadline = Timer.new()
	_deadline.one_shot = true
	_deadline.wait_time = REPLY_TIMEOUT
	_deadline.timeout.connect(_on_deadline)
	add_child(_deadline)


## Pede a conversa; só `Accepted` abre a janela, os demais mostram o motivo em português.
func start(id: int, name: String) -> void:
	if is_open:
		await end_conversation()
	var response: Dictionary = await api.conversation_start(id)
	if not response.ok or not (response.body is Dictionary):
		warning.emit("Não foi possível iniciar a conversa com %s (erro %d)." % [name, response.status])
		return
	var decision := String(response.body.get("decision", ""))
	if decision != "Accepted" or response.body.get("sessionId") == null:
		warning.emit(String(REFUSALS.get(decision, "%s não pode conversar agora.")) % name)
		return
	await _open(id, name, int(response.body.sessionId))


## AD-197d: a conversa que o motor já abriu (interação "conversar" do jogador, tecla E): só a janela, sem novo pedido.
func attach(id: int, name: String, session: int) -> void:
	if is_open:
		await end_conversation()
	await _open(id, name, session)


func _open(id: int, name: String, session: int) -> void:
	npc_id = id
	npc_name = name
	session_id = session
	lines = []
	waiting = false
	is_open = true
	visible = true
	_title.text = "Conversando com %s" % name
	_rebuild()
	_set_status("")
	choices = []
	_show_choices()
	choices_row.visible = game_style
	spoken.visible = false
	spoken.text = ""
	input.placeholder_text = "Enter para escrever…" if game_style else "diga algo…"
	if is_inside_tree() and not game_style:
		input.grab_focus()
	if game_style:
		await refresh_choices()


## #455: relê do motor as falas de agora (a relação, as metas, a hora mudam a cada fala); sem resposta válida, nenhuma fala pronta (o texto livre continua).
func refresh_choices() -> void:
	if not (is_open and game_style) or player_id == "" or api == null:
		return
	var asked := session_id
	var response: Dictionary = await api.player_dialogue(player_id, npc_id)
	if not is_open or session_id != asked:
		return
	choices = (response.body.get("choices", []) as Array).slice(0, MAX_KEYS) if response.ok and response.body is Dictionary and response.body.get("choices") is Array else []
	_show_choices()


func _show_choices() -> void:
	for child in choices_row.get_children():
		choices_row.remove_child(child)
		child.queue_free()
	for i in choices.size():
		var choice: Dictionary = choices[i]
		var ok := bool(choice.get("available", false))
		var button := Button.new()
		var reason := String(choice.get("reason", "")) if choice.get("reason") != null else ""
		button.text = "%d  %s" % [i + 1, String(choice.get("text", ""))] + ("  (%s)" % reason if not ok and reason != "" else "")
		button.tooltip_text = reason
		button.modulate = Color.WHITE if ok else DIM # a que não vale agora fica esmaecida, com o motivo do motor
		button.focus_mode = Control.FOCUS_NONE
		button.pressed.connect(func(): pick(i))
		choices_row.add_child(button)


func send(text: String) -> void:
	var message := text.strip_edges()
	if not is_open or waiting or message == "":
		return
	input.text = ""
	if game_style and input.is_inside_tree():
		input.release_focus()
	_add_line("Você", message, "")
	waiting = true
	_request += 1
	var mine := _request
	_set_status("%s está pensando…" % npc_name)
	if _deadline.is_inside_tree():
		_deadline.start()
	var response: Dictionary = await api.conversation_send(session_id, message)
	if mine != _request or not waiting:
		return # a espera estourou ou a conversa acabou: resposta tardia é descartada
	_deadline.stop()
	waiting = false
	_set_status("")
	if response.ok and response.body is Dictionary:
		_add_line(npc_name, String(response.body.get("dialogue", "")), String(response.body.get("emotion", "")))
		var reason := String(response.body.get("fallback", "none"))
		fallback_text = "" if reason == "none" or reason == "" else "(resposta sem LLM: %s)" % FALLBACKS.get(reason, reason)
		_set_status(fallback_text)
		if response.body.get("ended", false) == true:
			_finish("%s: %s (encerrou a conversa)" % [npc_name, String(response.body.get("dialogue", ""))]) # a última fala não some com a janela
		elif game_style:
			await refresh_choices()
	elif response.status == 404:
		_finish("A conversa não existe mais.")
	elif response.status == 409:
		_finish("%s morreu." % npc_name if "npc-dead" in str(response.body) else "A conversa foi encerrada.")
	else:
		warning.emit("%s não respondeu (erro %d). Tente de novo." % [npc_name, response.status])


## #455: a escolha `index` (tecla 1–9 ou clique), do motor. A que não vale agora não envia nada e diz o motivo. A que tem efeito (a interação social do catálogo, a
## candidatura, o acerto da dívida) vai antes ao motor pelo interact de sempre (kind "dialogue"): o resultado é dele, e a recusa de validação não diz a fala. Depois a fala vai
## pela conversa (o provedor responde pelo estado, a LLM só fala) e a despedida encerra.
func pick(index: int) -> void:
	if not is_open or waiting or index < 0 or index >= choices.size():
		return
	var choice: Dictionary = choices[index]
	if not bool(choice.get("available", false)):
		var why := String(choice.get("reason", "")) if choice.get("reason") != null else ""
		_set_status("Não dá agora: %s" % (why if why != "" else "o motor não deixa"))
		return
	if choice.get("effect") != null and player_id != "":
		waiting = true
		var done: Dictionary = await api.player_interact(player_id, "dialogue", npc_id, String(choice.id))
		waiting = false
		if not is_open:
			return
		if not done.ok:
			var error := String(done.body.get("error", "")) if done.body is Dictionary else ""
			_set_status("Não deu: %s" % (error.get_slice(": ", error.get_slice_count(": ") - 1) if error != "" else "erro %d" % done.status))
			await refresh_choices()
			return
		if done.body is Dictionary and done.body.get("note") != null:
			_add_line("", String(done.body.note), "") # o que aconteceu, com as palavras do motor
	await send(String(choice.get("text", "")))
	if bool(choice.get("end", false)) and is_open:
		await end_conversation()


func _unhandled_input(event: InputEvent) -> void:
	if not (is_open and game_style and event is InputEventKey and event.pressed and not event.echo) or input.has_focus():
		return
	if event.keycode >= KEY_1 and event.keycode < KEY_1 + choices.size():
		get_viewport().set_input_as_handled()
		pick(event.keycode - KEY_1)
	elif event.keycode == KEY_ENTER or event.keycode == KEY_KP_ENTER:
		get_viewport().set_input_as_handled()
		input.grab_focus()


func end_conversation() -> void:
	if not is_open:
		return
	var id := session_id
	_close()
	await api.conversation_end(id)


func _on_deadline() -> void:
	if waiting:
		waiting = false
		_request += 1
		_set_status("")
		warning.emit("%s demorou demais para responder. Tente de novo." % npc_name)


func _finish(reason: String) -> void:
	_close()
	warning.emit(reason)


func _close() -> void:
	is_open = false
	waiting = false
	_request += 1
	visible = false
	session_id = -1
	closed.emit()


func _add_line(who: String, text: String, emotion: String) -> void:
	lines.append({"who": who, "text": text, "emotion": emotion})
	if game_style and who != "Você" and who != "":
		spoken.text = "%s: %s" % [who, text]
		spoken.visible = true
	_history.add_child(_line_node(lines.back()))
	_scroll_down.call_deferred()


func _scroll_down() -> void:
	if not is_inside_tree():
		return
	await get_tree().process_frame # o rótulo novo só ganha altura depois do layout; sem isto a rolagem pára na penúltima linha
	if is_inside_tree():
		_scroll.scroll_vertical = int(_scroll.get_v_scroll_bar().max_value)


## Verdadeiro quando a rolagem está no fim (a última fala inteira à vista).
func at_bottom() -> bool:
	var bar := _scroll.get_v_scroll_bar()
	return bar.max_value - bar.page - _scroll.scroll_vertical <= 1.0


func _rebuild() -> void:
	for child in _history.get_children():
		_history.remove_child(child)
		child.queue_free()


func _line_node(line: Dictionary) -> Control:
	var label := Label.new()
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.custom_minimum_size.x = 380
	if String(line.who) == "": # #455: o fato do motor (a interação aceita ou recusada), sem falante
		label.text = "· %s" % line.text
		label.modulate = Color(1, 1, 1, 0.75)
		return label
	var tag := ""
	if line.emotion != "":
		var known = EMOTIONS.get(line.emotion)
		tag = " (%s)" % (known[0] if known != null else line.emotion)
		if known != null:
			label.add_theme_color_override("font_color", Color(known[1]))
	label.text = "%s%s: %s" % [line.who, tag, line.text]
	return label


func _set_status(text: String) -> void:
	status_text = text
	_status.text = text
