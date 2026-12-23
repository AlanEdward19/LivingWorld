extends VBoxContainer
## #106 (ADR-0070): os pacotes de dado que o servidor tem (`GET /packs`), no passo Começo do Novo mundo. Escolher um traz junto os que ele exige;
## soltar um solta os que dependem dele. Servidor sem pacotes (ou antigo, sem a rota): a fileira nem aparece. Um pacote com erro fica à vista,
## desligado, com o motivo que o servidor deu. #812: um período pode já vir com pacotes; eles começam marcados e dá para tirar.

signal changed()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const FLOW_HEIGHT := 96.0 ## duas fileiras de pacotes; com mais, rola por dentro (o rodapé do assistente nunca sai da tela)
const NOTE_LINES := 3 ## o texto inteiro está na dica de cada pacote
const HINT := "Pacotes (opcional): conteúdo a mais para este mundo."

var available: Array = [] ## o que o servidor tem
var asked: Array[String] = [] ## #812: os do período escolhido, na ordem que ele deu
var packs: Array = [] ## os da tela: os do servidor e, no fim, os que o período pede e o servidor não tem
var chosen: Dictionary = {} ## id -> true
var boxes: Dictionary = {} ## id -> CheckBox
var flow: HFlowContainer
var note: Label


func _init() -> void:
	visible = false
	add_theme_constant_override("separation", 6)
	flow = HFlowContainer.new()
	flow.alignment = FlowContainer.ALIGNMENT_CENTER
	flow.add_theme_constant_override("h_separation", 18)
	flow.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	var scroll := ScrollContainer.new()
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.follow_focus = true
	scroll.add_child(flow)
	add_child(scroll)
	flow.minimum_size_changed.connect(func(): scroll.custom_minimum_size.y = minf(flow.get_combined_minimum_size().y, FLOW_HEIGHT))
	note = Kit.text(HINT, self, 15)
	note.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	note.max_lines_visible = NOTE_LINES
	note.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS


func fill(list: Array) -> void:
	available = list
	_build(list)


## #812: outro período: saem os pacotes do anterior e entram os deste; o que o jogador escolheu à mão fica. Um que o servidor não tem (ou que está com
## erro) aparece marcado mesmo assim: criar com ele é recusado com o nome dele, e o jogador pode tirá-lo.
func open_with(period_packs: Array[String]) -> void:
	for id in asked:
		_drop(id)
	asked = period_packs.duplicate()
	var usable := {}
	for pack in available:
		if pack.get("error") == null:
			usable[String(pack.id)] = true
	var absent: Array = []
	for id in asked:
		if not usable.has(id):
			absent.append({"id": id, "name": id, "description": "este lugar pede este pacote, e o servidor não o tem pronto."})
	_build(available + absent)
	for id in asked:
		_choose(id)
	_show()


func _build(list: Array) -> void:
	packs = list
	boxes.clear()
	for child in flow.get_children():
		flow.remove_child(child)
		child.queue_free()
	for pack in packs:
		var id := String(pack.id)
		var box := CheckBox.new()
		box.name = "pack_" + id
		box.text = String(pack.name)
		box.tooltip_text = String(pack.get("description", ""))
		box.add_theme_font_size_override("font_size", 17)
		box.custom_minimum_size.y = 40
		box.focus_mode = Control.FOCUS_ALL
		if pack.get("error") != null:
			box.disabled = true
			box.text += " (com erro)"
			box.tooltip_text = String(pack.error)
		box.toggled.connect(func(on: bool): toggle(id, on))
		flow.add_child(box)
		if not boxes.has(id) or boxes[id].disabled: # um aviso de erro com o id de outro pacote não toma o lugar dele
			boxes[id] = box
	for id in chosen.keys():
		if not boxes.has(id) or boxes[id].disabled:
			chosen.erase(id)
	visible = not packs.is_empty()
	_show()


func toggle(id: String, on: bool) -> void:
	if on == chosen.has(id):
		return
	if on:
		_choose(id)
	else:
		_drop(id)
	_show()
	changed.emit()


func clear() -> void:
	chosen.clear()
	_show()


## Na ordem em que o servidor aplica: os do período como ele os deu, depois a da lista, com o que um pacote exige sempre antes dele.
func ids() -> Array[String]:
	var out: Array[String] = []
	for id in asked:
		_append(id, out)
	for pack in packs:
		if chosen.has(String(pack.id)):
			_append(String(pack.id), out)
	return out


func names() -> String:
	var out: PackedStringArray = []
	for id in ids():
		out.append(String(_pack(id).name))
	return ", ".join(out)


## Os nomes dos escolhidos que mexem no bloco `block` do cenário (o rascunho não o mostra: quem junta é o servidor, ao criar).
func names_with(block: String) -> String:
	return ", ".join(PackedStringArray(ids().filter(func(id): return block in _pack(id).get("blocks", [])).map(func(id): return String(_pack(id).name))))


func _append(id: String, out: Array[String]) -> void:
	if id in out or not chosen.has(id):
		return
	for need in _pack(id).get("requires", []):
		if String(need) != id and not _needs(String(need), id):
			_append(String(need), out)
	if not id in out:
		out.append(id)


## Dois pacotes que se exigem: a ordem não tem como agradar aos dois; o servidor recusa e diz por quê.
func _needs(id: String, other: String) -> bool:
	return other in _pack(id).get("requires", [])


func _choose(id: String) -> void:
	if chosen.has(id) or not boxes.has(id) or boxes[id].disabled:
		return
	chosen[id] = true
	for need in _pack(id).get("requires", []):
		_choose(String(need))


func _drop(id: String) -> void:
	if not chosen.erase(id):
		return
	for pack in packs:
		if id in pack.get("requires", []):
			_drop(String(pack.id))


func _pack(id: String) -> Dictionary:
	for pack in packs:
		if String(pack.id) == id and pack.get("error") == null:
			return pack
	return {}


func _show() -> void:
	for id in boxes:
		boxes[id].set_pressed_no_signal(chosen.has(id))
	var lines: PackedStringArray = []
	for id in ids():
		lines.append("%s: %s" % [_pack(id).name, _pack(id).get("description", "")])
	for pack in packs:
		if pack.get("error") != null:
			lines.append(String(pack.error))
	note.text = "\n".join(lines) if not lines.is_empty() else HINT
