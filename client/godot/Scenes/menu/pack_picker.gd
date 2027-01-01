extends VBoxContainer
## #106 (ADR-0070): os pacotes de dado que o servidor tem (`GET /packs`), no passo Começo do Novo mundo. Escolher um traz junto os que ele exige;
## soltar um solta os que dependem dele. Servidor sem pacotes (ou antigo, sem a rota): a fileira nem aparece. Um pacote com erro fica à vista,
## desligado, com o motivo que o servidor deu. #812: um período pode já vir com pacotes; eles começam marcados e dá para tirar.
## #1435: o que vem com o jogo não é pergunta: aqui só aparecem os pacotes que o jogador instalou (e os que o lugar escolhido traz). O pacote que é
## uma época (`menu: "era"`) vira uma escolha só, "Época", ao lado da época do próprio lugar.

signal changed()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const FLOW_HEIGHT := 96.0 ## duas fileiras de pacotes; com mais, rola por dentro (o rodapé do assistente nunca sai da tela)
const NOTE_LINES := 3 ## o texto inteiro está na dica de cada pacote
const HINT := "Pacotes instalados (opcional): marque o que entra neste mundo."
const ERA_OWN := "Do próprio lugar"

var available: Array = [] ## o que o servidor tem
var asked: Array[String] = [] ## #812: os do período escolhido, na ordem que ele deu
var packs: Array = [] ## os da tela: os do servidor e, no fim, os que o período pede e o servidor não tem
var chosen: Dictionary = {} ## id -> true
var boxes: Dictionary = {} ## id -> CheckBox
var flow: HFlowContainer
var shelf: ScrollContainer
var era_row: HBoxContainer ## um botão por época; a primeira é a do lugar
var era_note: Label
var own_era := {"name": ERA_OWN, "text": ""} ## a época do lugar escolhido
var note: Label


func _init() -> void:
	visible = false
	add_theme_constant_override("separation", 6)
	era_row = HBoxContainer.new()
	era_row.alignment = BoxContainer.ALIGNMENT_CENTER
	era_row.add_theme_constant_override("separation", 10)
	add_child(era_row)
	era_note = Kit.text("", self, 15)
	era_note.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	flow = HFlowContainer.new()
	flow.alignment = FlowContainer.ALIGNMENT_CENTER
	flow.add_theme_constant_override("h_separation", 18)
	flow.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	var scroll := ScrollContainer.new()
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.follow_focus = true
	scroll.add_child(flow)
	add_child(scroll)
	shelf = scroll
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
		box.visible = not is_era(pack) and (not bool(pack.get("builtIn", false)) or id in asked)
		box.toggled.connect(func(on: bool): toggle(id, on))
		flow.add_child(box)
		if not boxes.has(id) or boxes[id].disabled: # um aviso de erro com o id de outro pacote não toma o lugar dele
			boxes[id] = box
	for id in chosen.keys():
		if not boxes.has(id) or boxes[id].disabled:
			chosen.erase(id)
	_build_eras()
	_show()


static func is_era(pack: Dictionary) -> bool:
	return pack.get("menu") != null and String(pack.menu) == "era"


## A época do lugar escolhido, dita pelo cartão dele.
func set_own_era(era: String, text: String) -> void:
	own_era = {"name": era if era != "" else ERA_OWN, "text": text}
	_build_eras()
	_show()


func _build_eras() -> void:
	for child in era_row.get_children():
		era_row.remove_child(child)
		child.queue_free()
	var eras: Array = packs.filter(func(p): return is_era(p) and p.get("error") == null)
	if eras.is_empty():
		return
	Kit.text("Época", era_row, 17, Color.WHITE).autowrap_mode = TextServer.AUTOWRAP_OFF
	for era in [{"id": "", "name": own_era.name}] + eras:
		var id := String(era.id)
		var b := Kit.button(String(era.name), era_row, func(): pick_era(id))
		b.toggle_mode = true
		b.name = "era_" + id


## O pacote da época escolhida; "" = a do lugar.
func era() -> String:
	for id in chosen:
		if is_era(_pack(id)):
			return id
	return ""


func era_name() -> String:
	return String(own_era.name) if era() == "" else String(_pack(era()).name)


func pick_era(id: String) -> void:
	if id == era():
		_show() # apertar a escolhida não a solta
		return
	if id == "":
		toggle(era(), false)
	else:
		toggle(id, true)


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


## Os escolhidos sem a época, que o resumo diz à parte.
func names() -> String:
	var out: PackedStringArray = []
	for id in ids():
		if not is_era(_pack(id)):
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
	if is_era(_pack(id)) and era() != "":
		_drop(era()) # uma época só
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
		if boxes[id].visible:
			lines.append("%s: %s" % [_pack(id).name, _pack(id).get("description", "")])
	for pack in packs:
		if pack.get("error") != null:
			lines.append(String(pack.error))
	note.text = "\n".join(lines) if not lines.is_empty() else HINT
	shelf.visible = flow.get_children().any(func(box): return box.visible)
	note.visible = shelf.visible
	era_row.visible = era_row.get_child_count() > 0
	era_note.visible = era_row.visible
	era_note.text = String(own_era.text) if era() == "" else String(_pack(era()).get("description", ""))
	for button in era_row.get_children():
		if button is Button:
			button.set_pressed_no_signal(button.name == "era_" + era())
	visible = shelf.visible or era_row.visible
