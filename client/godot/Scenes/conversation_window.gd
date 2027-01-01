extends PanelContainer
## Janela de conversa com um NPC (`/conversations/start|send|end`). O servidor decide se o NPC aceita e o que
## ele responde (Claude com orçamento de tempo e reserva nas regras, #303); aqui só se mostra o diálogo, a emoção,
## o "pensando…" e, quando a resposta veio da reserva, um aviso discreto do porquê. `proposedActions` é ignorado de
## propósito: o motor valida e aplica, nunca o cliente (llm-boundary); `ended` é o motor dizendo que fechou a conversa.
## #455: no modo jogador as falas prontas são do motor (nenhuma lista fixa aqui): a que dispara algo vai antes pelo interact de sempre.

signal closed()
signal warning(text: String)
signal stayed() ## #1450: parou de andar ainda perto: a conversa segue, e a janela volta a segurar o mundo
signal walked() ## #1450: o jogador apertou para andar: a janela larga o mundo e o corpo; quem encerra é o motor, ao se afastar

const SuspicionView := preload("res://Scenes/suspicion_view.gd")
const BodyBusy := preload("res://Scenes/body_busy.gd")
const HISTORY_MIN_HEIGHT := 110.0 ## #237: o histórico nunca encolhe a ponto de cortar linhas (cabem as últimas falas)
const REPLY_TIMEOUT := 10.0 ## orçamento do servidor (até 7 s com o Claude) + margem
## #303: por que a resposta veio das regras e não da LLM (o código vem do servidor em `fallback`; só com a conta do jogador ligada: sem
## conta, #1458, as regras respondem e nada avisa).
## #60: a conta é do jogador: limite de pedidos, sem crédito, sem conexão e API sobrecarregada têm nome; `HINTS` diz o que fazer.
const FALLBACKS := {
	"no-credential": "nenhuma conta Claude ligada", "auth-expired": "a Anthropic recusou a sua chave", "budget": "o seu teto de gasto de hoje acabou", "timeout": "o Claude demorou demais",
	"error": "o Claude falhou", "invalid": "o Claude propôs algo que o mundo não aceita", "unconscious": "a pessoa está sem sentidos",
	"rate-limited": "a conta Claude bateu o limite de pedidos", "no-credit": "a conta Claude está sem crédito",
	"offline": "sem conexão com o Claude", "overloaded": "o Claude está sobrecarregado",
}
const HINTS := {
	"auth-expired": "ligue outra em Conta Claude, aqui em cima", "budget": "mude o teto em Conta Claude ou espere amanhã",
	"no-credit": "adicione crédito no Console da Anthropic", "offline": "confira a internet",
}
const WARN := Color(0.95, 0.78, 0.42) ## #60: o aviso da reserva em âmbar: visível sem gritar
## #455: as falas que o jogador escolhe vêm do motor (`GET /players/{id}/dialogue/{npc}`): texto, a interação do catálogo que disparam, se valem e o motivo.
const MAX_KEYS := 9 ## as teclas 1–9
const DIM := Color(1, 1, 1, 0.45) ## a fala que não vale agora
## #534: o tom da fala sem gênero ("com preocupação", não "preocupado" ao lado do nome da Marina)
const EMOTIONS := {
	"neutral": ["em tom neutro", "c7ced9"], "concerned": ["com preocupação", "e6c36a"], "happy": ["feliz", "7ccf88"],
	"annoyed": ["com irritação", "e0955a"], "curious": ["com curiosidade", "6ab7e6"], "afraid": ["com medo", "b48ee0"],
	"friendly": ["amigável", "8fd9b0"], "angry": ["com fúria", "e07a74"], "sad": ["triste", "7f9bd0"],
	"suspicious": ["com desconfiança", "c9a07a"],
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
var usage_text := "" ## #60: o que a conta Claude do jogador gastou (turno, conversa, sessão); "" quando o servidor conversa sem o Claude
var input: LineEdit
var game_style := false ## #233: modo jogador: a fala do NPC em destaque, escolhas numeradas (1–9) e texto livre com Enter
var player_id := "" ## #455: quem joga (as falas são do corpo dele); vazio = sem falas prontas, só o texto livre
var choices: Array = [] ## #455: [{id, text, interaction, available, reason, effect, end}] na ordem do motor; #1462: só as que estão na tela
var _all: Array = [] ## #1462: todas as do motor; as `more` ficam em "Mais"
var _told := {} ## #1462: as falas de só conversa já ditas nesta conversa: não se repetem
var _expanded := false
var top_room := -1.0 ## #1462: até que altura da tela a janela cresce; negativo: a faixa fixa do observador
var _gap: Label ## #1462: a lembrança que falta ("Você ainda não alcança esta lembrança...")
var choices_row: VBoxContainer ## #631: as falas numa lista (uma por linha, quebrando), como cabe na coluna da direita do modo jogador
var _said: Label ## #543: a última fala do NPC no histórico, em destaque (antes uma segunda cópia dela ficava embaixo: a fala aparecia duas vezes)
const SAID_SIZE := 17 ## px da fala em destaque
const PlayPrefs := preload("res://Scenes/play_prefs.gd") ## #574: o tamanho das legendas (as falas) das Opções
var _title: Label
var _history: VBoxContainer
var _status: Label
var _usage: Label
var _send_button: Button
var _scroll: ScrollContainer
var _deadline: Timer
var _request := 0
const WATCH_S := 0.5 ## #1450: s entre perguntas ao motor se os dois ainda conversam
var walking := false ## #1450: saiu andando com a conversa aberta
var _stick := {} ## eixo do analógico esquerdo → ainda empurrado
var _watch: Timer
var _known := false ## o motor já disse que esta conversa existe (servidor antigo não diz nada)


func _init() -> void:
	visible = false
	grow_vertical = Control.GROW_DIRECTION_BEGIN # #237: se o conteúdo pedir mais altura, o painel cresce para cima (nunca para baixo da tela)
	grow_horizontal = Control.GROW_DIRECTION_BEGIN # #631: na coluna da direita, se algo pedir mais largura, cresce para dentro da tela
	add_theme_stylebox_override("panel", _panel_style()) # #631: quase opaco: o mundo atrás (o realce do corpo, o anel) não vaza pelo painel
	var box := VBoxContainer.new()
	add_child(box)
	var header := HBoxContainer.new()
	box.add_child(header)
	_title = Label.new()
	_title.add_theme_font_size_override("font_size", 18)
	_title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_title.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART # #631: nome comprido quebra a linha em vez de alargar a coluna
	header.add_child(_title)
	var account_button := Button.new() # #1458: ligar a conta sem sair da conversa; discreto, e nunca um aviso para quem não quer
	account_button.text = "Conta Claude"
	account_button.tooltip_text = "Ligar ou desligar as respostas pelo Claude, com a sua conta"
	account_button.focus_mode = Control.FOCUS_NONE
	account_button.modulate = Color(1, 1, 1, 0.6)
	account_button.pressed.connect(open_account)
	header.add_child(account_button)
	var end_button := Button.new()
	end_button.text = "Encerrar (Esc)"
	end_button.pressed.connect(func(): end_conversation())
	header.add_child(end_button)
	_gap = Label.new()
	_gap.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_gap.add_theme_font_size_override("font_size", 14)
	_gap.add_theme_color_override("font_color", Color("c9b6f2"))
	_gap.visible = false
	box.add_child(_gap)
	_scroll = ScrollContainer.new()
	_scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	_scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	_scroll.custom_minimum_size.y = HISTORY_MIN_HEIGHT
	box.add_child(_scroll)
	_history = VBoxContainer.new()
	_history.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_history.size_flags_vertical = Control.SIZE_EXPAND_FILL
	_history.alignment = BoxContainer.ALIGNMENT_END # #631: as falas assentam embaixo, junto das escolhas (a coluna alta não deixa um vão entre elas)
	_scroll.add_child(_history)
	_history.minimum_size_changed.connect(func(): fit.call_deferred())
	box.minimum_size_changed.connect(func(): fit.call_deferred())
	_status = Label.new()
	_status.modulate = Color(1, 1, 1, 0.7)
	_status.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	box.add_child(_status)
	_usage = Label.new() # #60: discreto: pequeno, apagado, numa linha só
	_usage.add_theme_font_size_override("font_size", 12)
	_usage.modulate = Color(1, 1, 1, 0.45)
	_usage.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	_usage.visible = false
	box.add_child(_usage)
	choices_row = VBoxContainer.new()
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
	_watch = Timer.new()
	_watch.wait_time = WATCH_S
	_watch.timeout.connect(check_talk)
	add_child(_watch)


const UiTheme := preload("res://Scenes/ui_theme.gd")
const ACCOUNT_LAYER := 100 ## acima do HUD e dos outros popups

var account: Control ## a tela da conta aberta por cima, ou nulo


## #1458: a mesma tela do menu, por cima da conversa, que continua aberta atrás. Carregada aqui e não no topo: ela usa as frases desta janela.
func open_account() -> void:
	if account != null:
		return
	var layer := CanvasLayer.new()
	layer.layer = ACCOUNT_LAYER
	var shade := ColorRect.new()
	shade.color = Color(0, 0, 0, 0.6)
	shade.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	layer.add_child(shade)
	account = load("res://Scenes/menu/claude_account_screen.gd").new()
	account.api = api
	layer.add_child(account)
	add_child(layer)
	account.closed.connect(_close_account)
	if is_inside_tree():
		account.focus_default()
	await account.refresh()


func _close_account() -> void:
	if account == null:
		return
	account.get_parent().queue_free()
	account = null
	if is_inside_tree() and is_open and not game_style:
		input.grab_focus()


## #631: o painel do tema (mesma cor, borda e cantos), só que quase opaco.
static func _panel_style() -> StyleBoxFlat:
	return UiTheme._box(Color(0.07, 0.09, 0.13, 0.96), 10)


## #1462: a altura do histórico é a do que foi dito, até o que a tela dá; além disso, rola. Sem fala nenhuma, não ocupa nada.
func fit() -> void:
	if top_room < 0.0:
		_scroll.visible = true
		_scroll.custom_minimum_size.y = HISTORY_MIN_HEIGHT
		return
	if not is_inside_tree():
		return
	_scroll.visible = not lines.is_empty()
	var others := get_combined_minimum_size().y - (_scroll.get_combined_minimum_size().y if _scroll.visible else 0.0)
	var room := maxf(get_viewport_rect().size.y - top_room + offset_bottom - others, HISTORY_MIN_HEIGHT)
	var wanted := minf(_history.get_combined_minimum_size().y, room)
	if not is_equal_approx(_scroll.custom_minimum_size.y, wanted):
		_scroll.custom_minimum_size.y = wanted
		_scroll_down()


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
		warning.emit(BodyBusy.talk_refusal(decision, name, String(response.body.get("why", ""))))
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
	walking = false
	_stick.clear()
	_known = false
	visible = true
	_title.text = "Conversando com %s" % name
	_rebuild()
	fallback_text = ""
	_set_status("")
	_show_usage(null)
	_all = []
	_told = {}
	_expanded = false
	_gap.visible = false
	_show_choices()
	choices_row.visible = game_style
	_said = null
	input.placeholder_text = "Enter para escrever…" if game_style else "diga algo…"
	if is_inside_tree() and not game_style:
		input.grab_focus()
	if game_style:
		if player_id != "" and _watch.is_inside_tree():
			_watch.start()
		await refresh_choices()


## #1450: a conversa é do motor: se um dos dois foi embora, a janela fecha e diz como acabou.
func check_talk() -> void:
	if not is_open or player_id == "":
		return
	var asked := session_id
	var response: Dictionary = await api.player_pose(player_id)
	if not is_open or session_id != asked or not response.ok or not response.body is Dictionary:
		return
	var talk: Variant = response.body.get("talk")
	var on: bool = talk is Dictionary and int(talk.get("with", -1)) == npc_id and not bool(talk.get("ended", false))
	if on:
		_known = true
		if walking and not bool(talk.get("apart", false)) and not _stick.values().has(true) and not PlayPrefs.step_keys().keys().any(PlayPrefs.is_down):
			walking = false
			stayed.emit()
	elif _known or talk is Dictionary and int(talk.get("with", -1)) == npc_id:
		var words: Variant = talk.get("words") if talk is Dictionary else null
		_finish("%s." % words if words != null else "A conversa acabou.")
		await api.conversation_end(asked)


## #455: relê do motor as falas de agora (a relação, as metas, a hora mudam a cada fala); sem resposta válida, nenhuma fala pronta (o texto livre continua).
func refresh_choices() -> void:
	if not (is_open and game_style) or player_id == "" or api == null:
		return
	var asked := session_id
	var response: Dictionary = await api.player_dialogue(player_id, npc_id)
	if not is_open or session_id != asked:
		return
	var known := String(response.body.get("name", "")) if response.ok and response.body is Dictionary and response.body.get("name") is String else ""
	if known != "" and known != npc_name: # #209: quem possui não sabia o nome (ou acaba de aprender): o título segue o que o motor diz que se sabe
		npc_name = known
		_title.text = "Conversando com %s" % known
	_all = response.body.get("choices", []) if response.ok and response.body is Dictionary and response.body.get("choices") is Array else []
	var missing: Variant = response.body.get("unreached") if response.ok and response.body is Dictionary else null
	_gap.text = String(missing) if missing != null else ""
	_gap.visible = _gap.text != ""
	_show_choices()


## #1462: as falas da tela: as que o motor pôs na frente, menos as já ditas, com as seguintes no lugar destas; "Mais" mostra o resto.
func _arrange() -> bool:
	var fresh: Array = _all.filter(func(c: Dictionary) -> bool: return not _told.has(c.get("id")))
	var front: int = _all.filter(func(c: Dictionary) -> bool: return not c.get("more", false)).size()
	var room: int = front - fresh.filter(func(c: Dictionary) -> bool: return not c.get("more", false)).size()
	var hidden := false
	choices = []
	for choice: Dictionary in fresh:
		if choice.get("more", false) and not _expanded:
			if room <= 0:
				hidden = true
				continue
			room -= 1
		choices.append(choice)
	choices = choices.slice(0, MAX_KEYS)
	return hidden


func _show_more() -> void:
	_expanded = true
	_show_choices()


func _show_choices() -> void:
	var hidden := _arrange()
	for child in choices_row.get_children():
		choices_row.remove_child(child)
		child.queue_free()
	for i in choices.size():
		var choice: Dictionary = choices[i]
		var ok := bool(choice.get("available", false))
		var button := Button.new()
		var reason := String(choice.get("reason", "")) if choice.get("reason") != null else ""
		button.text = "%d  %s" % [i + 1, String(choice.get("text", ""))] + ("  (%s)" % reason if not ok and reason != "" else "")
		if choice.get("odd") != null: # #1462: foge do jeito da pessoa possuída: dito antes de escolher
			button.text = SuspicionView.marked(button.text, choice.odd)
			button.add_theme_color_override("font_color", SuspicionView.AMBER)
		button.tooltip_text = reason
		button.modulate = Color.WHITE if ok else DIM # a que não vale agora fica esmaecida, com o motivo do motor
		button.focus_mode = Control.FOCUS_NONE
		button.alignment = HORIZONTAL_ALIGNMENT_LEFT
		button.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART # #631: a fala longa quebra dentro da coluna
		button.pressed.connect(func(): pick(i))
		choices_row.add_child(button)
	if hidden:
		var more := Button.new()
		more.text = "%d  Mais" % (choices.size() + 1)
		more.focus_mode = Control.FOCUS_NONE
		more.alignment = HORIZONTAL_ALIGNMENT_LEFT
		more.pressed.connect(_show_more)
		choices_row.add_child(more)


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
	var response: Dictionary = await api.conversation_send(session_id, message, player_id)
	if mine != _request or not waiting:
		return # a espera estourou ou a conversa acabou: resposta tardia é descartada
	_deadline.stop()
	waiting = false
	_set_status("")
	if response.ok and response.body is Dictionary:
		if response.body.get("note") != null: # #707: o motor ouviu o nome por que a pessoa foi chamada
			_add_line("", String(response.body.note), "")
		_add_line(npc_name, String(response.body.get("dialogue", "")), String(response.body.get("emotion", "")))
		var reason := String(response.body.get("fallback", "none"))
		var usage: Variant = response.body.get("usage")
		fallback_text = fallback_message(reason, int(usage.get("retryInSeconds", 0)) if usage is Dictionary else 0)
		_set_status(fallback_text)
		_show_usage(usage)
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
	if choice.get("effect") in [null, "talk"] and not bool(choice.get("end", false)):
		_told[choice.get("id")] = true
	await send(String(choice.get("text", "")))
	if bool(choice.get("end", false)) and is_open:
		await end_conversation()


func _unhandled_input(event: InputEvent) -> void:
	if event is InputEventJoypadMotion and event.axis in [JOY_AXIS_LEFT_X, JOY_AXIS_LEFT_Y]:
		_stick[event.axis] = absf(event.axis_value) > 0.25
	if account == null and is_open and game_style and not walking and not input.has_focus() and _walks(event):
		walking = true
		walked.emit() # #1450: a tecla segue para o corpo
		return
	if walking: # as teclas são do corpo
		return
	if account != null or not (is_open and game_style and event is InputEventKey and event.pressed and not event.echo) or input.has_focus():
		return
	if event.keycode >= KEY_1 and event.keycode < KEY_1 + choices.size():
		get_viewport().set_input_as_handled()
		pick(event.keycode - KEY_1)
	elif event.keycode == KEY_1 + choices.size() and choices_row.get_child_count() > choices.size():
		get_viewport().set_input_as_handled()
		_show_more()
	elif event.keycode == KEY_ENTER or event.keycode == KEY_KP_ENTER:
		get_viewport().set_input_as_handled()
		input.grab_focus()


static func _walks(event: InputEvent) -> bool:
	if event is InputEventKey:
		return event.pressed and not event.echo and PlayPrefs.step_keys().keys().any(func(code): return event.keycode == code or event.physical_keycode == code)
	return event is InputEventJoypadMotion and event.axis in [JOY_AXIS_LEFT_X, JOY_AXIS_LEFT_Y] and absf(event.axis_value) > 0.5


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
	_close_account()
	waiting = false
	walking = false
	_watch.stop()
	_request += 1
	visible = false
	session_id = -1
	closed.emit()


func _add_line(who: String, text: String, emotion: String) -> void:
	lines.append({"who": who, "text": text, "emotion": emotion})
	var node := _line_node(lines.back())
	if game_style and who != "Você" and who != "": # #543: a fala do NPC em destaque no próprio histórico, uma vez só
		if _said != null and is_instance_valid(_said):
			_size_line(_said, false)
		_said = node
		_size_line(_said, true)
	_history.add_child(node)
	fit.call_deferred() # #1462: escondido, o histórico não avisa que cresceu
	_scroll_down.call_deferred()


## O rótulo novo só ganha altura depois do layout; sem esperar um quadro a rolagem pára na penúltima linha. Sem `await`: a
## ligação de uma vez some com a janela, então fechar a conversa antes do quadro não deixa função retomada em nó liberado.
func _scroll_down() -> void:
	if is_inside_tree() and not get_tree().process_frame.is_connected(_scroll_to_end):
		get_tree().process_frame.connect(_scroll_to_end, CONNECT_ONE_SHOT)


func _scroll_to_end() -> void:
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


## #574: a fala no tamanho de legenda das Opções (a em destaque, SAID_SIZE; as outras, a do tema), ambas multiplicadas.
func _size_line(label: Label, highlight: bool) -> void:
	if highlight or PlayPrefs.subtitle_scale != 1.0:
		var base := SAID_SIZE if highlight else get_theme_default_font_size()
		label.add_theme_font_size_override("font_size", roundi(base * PlayPrefs.subtitle_scale))
	else:
		label.remove_theme_font_size_override("font_size")


func _line_node(line: Dictionary) -> Control:
	var label := Label.new()
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.custom_minimum_size.x = 380
	_size_line(label, false)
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
	label.text = "%s%s: %s" % [line.who, tag, preload("res://lang/lang.gd").speech(line.text)] # #1373: a fala digitada fica como foi dita
	return label


func _set_status(text: String) -> void:
	status_text = text
	_status.text = text
	_status.add_theme_color_override("font_color", WARN if text != "" and text == fallback_text else Color.WHITE)


## #60: o aviso da reserva: o porquê, quando o Claude volta a ser chamado e o que fazer. "" quando respondeu quem foi pedido.
static func fallback_message(reason: String, retry_in: int) -> String:
	if reason == "none" or reason == "":
		return ""
	var text := "Resposta sem o Claude: %s" % FALLBACKS.get(reason, reason)
	if retry_in > 0:
		text += " · volta em %s" % _duration(retry_in)
	if HINTS.has(reason):
		text += " · %s" % HINTS[reason]
	return text + "."


## #60: o gasto da conta do jogador, discreto: latência e tokens deste turno, da conversa e da sessão. Sem `usage` (servidor sem o
## Claude) ou sem nada gasto ainda, some.
func _show_usage(usage: Variant) -> void:
	usage_text = usage_line(usage)
	_usage.text = usage_text
	_usage.visible = usage_text != ""


static func usage_line(usage: Variant) -> String:
	if not (usage is Dictionary) or (int(usage.get("sessionTokens", 0)) == 0 and int(usage.get("latencyMs", 0)) == 0):
		return ""
	var turn := "Claude %s · %s tokens" % [_seconds(int(usage.get("latencyMs", 0))), tokens(int(usage.get("tokens", 0)))]
	return "%s · conversa %s · sessão %s" % [turn, tokens(int(usage.get("conversationTokens", 0))), tokens(int(usage.get("sessionTokens", 0)))]


## 12345 -> "12.345" (milhar com ponto, como se lê no Brasil).
static func tokens(value: int) -> String:
	var digits := str(absi(value))
	var out := ""
	while digits.length() > 3:
		out = "." + digits.substr(digits.length() - 3) + out
		digits = digits.substr(0, digits.length() - 3)
	return ("-" if value < 0 else "") + digits + out


## Décimos de segundo por conta inteira (meio para cima): "%.1f" num float arredonda 1450 ms diferente no Windows e no Linux.
static func _seconds(ms: int) -> String:
	var tenths := (maxi(ms, 0) + 50) / 100
	return "%d,%d s" % [tenths / 10, tenths % 10]


static func _duration(seconds: int) -> String:
	return "%d s" % seconds if seconds < 60 else "%d min" % ceili(seconds / 60.0)
