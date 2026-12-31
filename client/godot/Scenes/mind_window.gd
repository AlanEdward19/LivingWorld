extends PanelContainer
## #207: a mente da pessoa possuída (posse plena): o jogador fala com ela e lê o que ela pensa de cada ordem dada ao corpo. Tudo vem do motor
## pelo canal persistente de quem possui; aqui só se mostra. O pensamento tem cor, recuo e rótulo próprios: não é fala, é o que escapa dela.
## Não é popup: o corpo segue recebendo ordens com ela aberta, e cada pensamento entra na conversa (Enter escreve, enviar devolve as teclas ao corpo).
## Fechada, a janela segue guardando os pensamentos (o app mostra cada um num aviso da mesma cor).

signal closed()
signal warning(text: String)
signal thought(name: String, text: String) ## chegou um pensamento com a janela fechada

const UiTheme := preload("res://Scenes/ui_theme.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const THOUGHT := Color(0.78, 0.69, 0.98) ## lilás: só o pensamento usa
const VOICE := Color(0.96, 0.93, 0.86)
const OWN := Color(0.70, 0.78, 0.88)
const REPLY_TIMEOUT := 12.0 ## o servidor responde em até 8 s (LLM e reserva); depois disso o canal caiu
const KEEP := 60 ## linhas desenhadas: nós contados, a conversa não cresce sem fim

var api
var npc_id := -1
var npc_name := ""
var is_open := false
var waiting := false
var lines: Array = [] ## [{kind, text, about}] em ordem: "say", "reply" ou "thought"
var status_text := ""
var input: LineEdit
var _title: Label
var _facts: Label
var _history: VBoxContainer
var _scroll: ScrollContainer
var _status: Label
var _send_button: Button
var _deadline: Timer


func _init() -> void:
	visible = false
	add_theme_stylebox_override("panel", UiTheme._box(Color(0.09, 0.07, 0.14, 0.96), 10))
	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", 8)
	add_child(box)
	var header := HBoxContainer.new()
	box.add_child(header)
	_title = _label(18, Color.WHITE)
	_title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	header.add_child(_title)
	var leave := Button.new()
	leave.text = "Sair (Esc)"
	leave.focus_mode = Control.FOCUS_NONE
	leave.pressed.connect(close)
	header.add_child(leave)
	_facts = _label(14, Color(1, 1, 1, 0.72)) # o que ela sente agora, com as frases do motor
	box.add_child(_facts)
	_scroll = ScrollContainer.new()
	_scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	_scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	box.add_child(_scroll)
	_history = VBoxContainer.new()
	_history.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_history.size_flags_vertical = Control.SIZE_EXPAND_FILL
	_history.alignment = BoxContainer.ALIGNMENT_END
	_history.add_theme_constant_override("separation", 6)
	_scroll.add_child(_history)
	_status = _label(14, Color(1, 1, 1, 0.7))
	box.add_child(_status)
	var row := HBoxContainer.new()
	box.add_child(row)
	input = LineEdit.new()
	input.placeholder_text = "Enter para falar com ela por dentro…"
	input.max_length = 500
	input.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	input.text_submitted.connect(func(text: String): send(text))
	input.gui_input.connect(func(event: InputEvent):
		if event is InputEventKey and event.pressed and event.keycode == KEY_ESCAPE:
			input.accept_event()
			close())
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


static func _label(size: int, color: Color) -> Label:
	var label := Label.new()
	label.add_theme_font_size_override("font_size", size)
	label.add_theme_color_override("font_color", color)
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	return label


## Entra na mente da pessoa possuída: o motor diz quem é, o que ela sente e o que já foi dito. Sem posse plena, só o aviso.
func open() -> void:
	var response: Dictionary = await api.player_mind()
	if not response.ok:
		warning.emit(_refusal(response))
		return
	var body: Dictionary = response.body
	npc_id = int(body.get("npcId", -1))
	npc_name = String(body.get("name", ""))
	lines = (body.get("lines", []) as Array).map(func(line): return _line(line))
	is_open = true
	visible = true
	_title.text = "Na mente de %s" % npc_name
	_facts.text = " ".join(body.get("facts", []))
	_rebuild()
	_set_status("")
	if is_inside_tree():
		input.grab_focus()


func toggle() -> void:
	if is_open:
		close()
	else:
		await open()


func _unhandled_input(event: InputEvent) -> void:
	if is_open and event is InputEventKey and event.pressed and not event.echo and event.keycode in [KEY_ENTER, KEY_KP_ENTER] and not input.has_focus():
		get_viewport().set_input_as_handled()
		input.grab_focus()


func close() -> void:
	if not is_open:
		return
	is_open = false
	visible = false
	waiting = false
	_deadline.stop()
	closed.emit()
	await api.player_mind(false) # a LLM deixa de reescrever os pensamentos: ninguém está lendo


## A posse acabou ou o corpo é outro: nada desta conversa fica.
func forget() -> void:
	if is_open:
		is_open = false
		visible = false
		closed.emit()
	waiting = false
	_deadline.stop()
	npc_id = -1
	npc_name = ""
	lines = []
	_rebuild()


func send(text: String) -> void:
	var message := text.strip_edges()
	if not is_open or waiting or message == "":
		return
	input.text = ""
	if input.is_inside_tree():
		input.release_focus() # as teclas voltam ao corpo
	waiting = true
	_add({"kind": "say", "text": message, "about": ""})
	_set_status("%s ouve você…" % npc_name)
	if _deadline.is_inside_tree():
		_deadline.start()
	var response: Dictionary = await api.player_mind_say(message)
	if not response.ok and waiting:
		waiting = false
		_deadline.stop()
		_set_status(_refusal(response))


## Uma linha que o motor empurrou pelo canal: a resposta dela ou um pensamento.
func receive(message: Dictionary) -> void:
	var line := _line(message)
	if int(message.get("npcId", -1)) != npc_id:
		npc_id = int(message.get("npcId", -1))
		npc_name = "" # outra pessoa: o nome vem na próxima abertura; o aviso usa o do corpo
		lines = []
	_add(line)
	if line.kind == "reply":
		waiting = false
		_deadline.stop()
		_set_status("")
	elif line.kind == "thought" and not is_open:
		thought.emit(npc_name, String(line.text))


static func _line(message: Dictionary) -> Dictionary:
	return {"kind": String(message.get("kind", "")), "text": String(message.get("text", "")), "about": String(message.get("about", "")) if message.get("about") != null else ""}


func _add(line: Dictionary) -> void:
	lines.append(line)
	if lines.size() > KEEP:
		lines = lines.slice(-KEEP)
	if not is_open:
		return # fechada não desenha: a abertura refaz o histórico
	_draw_line(line)
	while _history.get_child_count() > KEEP:
		var old := _history.get_child(0)
		_history.remove_child(old)
		old.queue_free()
	_to_end()


func _rebuild() -> void:
	for child in _history.get_children():
		_history.remove_child(child)
		child.queue_free()
	if is_open:
		for line in lines.slice(-KEEP):
			_draw_line(line)
		_to_end()


func _draw_line(line: Dictionary) -> void:
	var size := int(16 * PlayPrefs.subtitle_scale)
	match String(line.kind):
		"thought":
			var margin := MarginContainer.new()
			margin.add_theme_constant_override("margin_left", 22)
			var label := _label(size, THOUGHT)
			label.text = "%s pensa%s: “%s”" % [npc_name, " (%s)" % _order(String(line.about)) if String(line.about) != "" else "", preload("res://lang/lang.gd").speech(line.text)] # #1373
			margin.add_child(label)
			_history.add_child(margin)
		"say":
			var own := _label(size, OWN)
			own.text = "Você: %s" % preload("res://lang/lang.gd").speech(line.text)
			_history.add_child(own)
		_:
			var said := _label(size, VOICE)
			said.text = "%s: %s" % [npc_name, preload("res://lang/lang.gd").speech(line.text)]
			_history.add_child(said)


## "Golpeou (com Bia)" vira "golpeou com Bia": minúscula só na primeira letra, sem parênteses dentro de parênteses.
static func _order(about: String) -> String:
	return about.left(1).to_lower() + about.substr(1).replace(" (", " ").replace(")", "")


func _to_end() -> void:
	if not is_inside_tree():
		return
	await get_tree().process_frame
	if is_instance_valid(_scroll):
		_scroll.scroll_vertical = int(_scroll.get_v_scroll_bar().max_value)


func _on_deadline() -> void:
	if waiting:
		waiting = false
		_set_status("%s não respondeu. Tente de novo." % npc_name)


func _set_status(text: String) -> void:
	status_text = text
	_status.text = text
	_status.visible = text != ""


static func _refusal(response: Dictionary) -> String:
	match int(response.status):
		0:
			return "Sem o canal do jogador não dá para ouvir a mente."
		403:
			return "Só quem possui a pessoa entra na mente dela."
		404:
			return "Só dá para entrar na mente de quem você possui por inteiro."
		409:
			return "Espere: ela ainda está respondendo."
	return "A mente não respondeu (erro %d)." % int(response.status)
