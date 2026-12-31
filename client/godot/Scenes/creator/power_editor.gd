extends Control
## #46, #1440: criar poderes. Primeiro se escolhe o que ele faz, num cartão ou copiando um pronto; depois se ajusta com a prévia viva ao lado; por fim o nome, a frase do que
## ele faz e salvar. As peças, os números e a conta do preço vêm do motor (`GET /creator/power-maker` e `POST .../weigh`); quem aceita ou recusa também é ele, dizendo o motivo.
## Num servidor sem essas rotas, só o "Avançado" aparece.

signal done(powers: Array)
signal cancelled()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const WorldEditor := preload("res://Scenes/world_editor.gd")
const PowerToken := preload("res://Scenes/creator/power_token.gd")
const PowerForm := preload("res://Scenes/creator/power_form.gd")
const Model := preload("res://Scenes/creator/power_model.gd")
const Cards := preload("res://Scenes/creator/power_cards.gd")
const Tuning := preload("res://Scenes/creator/power_tuning.gd")
const Preview := preload("res://Scenes/creator/power_preview.gd")
const TemplateShelf := preload("res://Scenes/creator/template_shelf.gd")
const MODES := PowerForm.MODES
const CHECK_WAIT := 0.15
const UNDO_MAX := 60
const SAME_MOVE_MS := 900 ## mexidas seguidas no mesmo controle se desfazem de uma vez

var api
var powers: Array = []
var index := 0
var primitives: Array = []
var genetics: Array = []
var maker: Dictionary = {}
var verdict: Dictionary = {}
var error := ""
var others := "" ## de onde mais vêm poderes neste mundo: os de fábrica e os dos pacotes escolhidos (`WorldEditor.powers_from`)
var taken: Array = [] ## os nomes dos poderes de fábrica, que não se mexem aqui

var list: HFlowContainer
var form: PowerForm
var status: Label
var done_button: Button
var remove_button: Button
var copy_button: Button
var undo_button: Button
var back_button: Button
var shelf: TemplateShelf
var cards: Cards
var tuning: Tuning
var preview: Preview
var name_edit: LineEdit
var try_button: Button
var name_error: Label
var summary: Label
var _joining := false ## o próximo cartão se soma ao poder em vez de trocá-lo
var _reprice := false
var _undo: Array = []
var _settled: Array = [] ## os poderes na última conferência: o "Avançado" só avisa depois de mexer, e é a isto que o "Desfazer" dele volta
var _last_move := ["", 0]
var _leaving := false
var _check_at := 0.0
var _generation := 0
var _skipped := "" ## o que um pacote trouxe com defeito para o criador


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var shade := ColorRect.new()
	shade.color = Color("0b1020")
	shade.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	add_child(shade)
	var margin := MarginContainer.new()
	margin.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	for side in ["left", "right", "top", "bottom"]:
		margin.add_theme_constant_override("margin_" + side, Kit.SCREEN_MARGIN)
	add_child(margin)
	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", 10)
	margin.add_child(box)
	_top(box)
	var body := Kit.row(box, 20)
	body.size_flags_vertical = Control.SIZE_EXPAND_FILL
	var left := VBoxContainer.new()
	left.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	left.size_flags_stretch_ratio = 1.15
	body.add_child(left)
	cards = Cards.new()
	cards.size_flags_vertical = Control.SIZE_EXPAND_FILL
	cards.hovered.connect(func(power, _card): preview.show_power(power, _seen(power)))
	cards.picked.connect(_pick_card)
	cards.copied.connect(_copy_ready)
	cards.visible = false
	left.add_child(cards)
	tuning = Tuning.new()
	tuning.size_flags_vertical = Control.SIZE_EXPAND_FILL
	tuning.touched.connect(remember)
	tuning.changed.connect(_tuned)
	tuning.more.connect(join)
	tuning.opened.connect(func(tab: String):
		if powers.is_empty():
			return
		if tab == "avancado":
			rebuild()
		else: # o "Avançado" pode ter mexido em tudo
			tuning.show_power(powers[index])
			tuning.hear(verdict))
	tuning.free_name = _free_name
	left.add_child(tuning)
	form = PowerForm.new()
	form.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	form.add_theme_constant_override("separation", 6)
	form.changed.connect(func():
		remember("form")
		if name_edit.text != _title(powers[index]):
			name_edit.text = _title(powers[index])
		preview.show_power(powers[index], _seen(powers[index]))
		changed())
	form.rebuilt.connect(rebuild)
	form.name_typed.connect(func(_name): _fill_list())
	tuning.advanced.add_child(form)
	Kit.text("Modelos guardados, para usar em outros mundos", tuning.advanced, 15, Kit.GOLD)
	shelf = TemplateShelf.new()
	shelf.kind = "power"
	shelf.current = func() -> String: return "" if powers.is_empty() or error != "" else WorldEditor.emit(powers[index])
	shelf.used.connect(use_template)
	shelf.said.connect(func(text: String, good: bool): _say(text, Kit.OK if good else Kit.ERROR))
	tuning.advanced.add_child(shelf)
	_right(body)
	_bottom(box)
	set_process(false)


func _top(box: Control) -> void:
	var row := Kit.row(box, 10)
	Kit.title("Criar poderes", 26, row).autowrap_mode = TextServer.AUTOWRAP_OFF
	list = HFlowContainer.new()
	list.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	list.add_theme_constant_override("h_separation", 6)
	row.add_child(list)
	Kit.button("+ Poder", row, func(): remember("add"); add_power()).tooltip_text = "Começa outro poder"
	copy_button = Kit.button("Duplicar", row, duplicate_power)
	copy_button.tooltip_text = "Faz uma cópia deste poder"
	remove_button = Kit.button("Tirar", row, func(): remember("remove"); remove_power())
	remove_button.tooltip_text = "Tira este poder"
	undo_button = Kit.button("Desfazer", row, undo)
	undo_button.tooltip_text = "Volta a última mexida (Ctrl+Z)"


func _right(body: Control) -> void:
	var right := VBoxContainer.new()
	right.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	right.add_theme_constant_override("separation", 8)
	body.add_child(right)
	preview = Preview.new()
	right.add_child(preview)
	var row := Kit.row(right, 10)
	Kit.text("Nome", row, 16, Kit.GOLD).autowrap_mode = TextServer.AUTOWRAP_OFF
	name_edit = LineEdit.new()
	name_edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	name_edit.max_length = 40
	name_edit.placeholder_text = "Bola de gelo"
	name_edit.add_theme_font_size_override("font_size", 20)
	name_edit.text_changed.connect(_rename)
	row.add_child(name_edit)
	try_button = Kit.button("Experimentar", row, func(): preview.take_hands())
	try_button.tooltip_text = "O poder fica nas suas mãos, no campo ao lado"
	preview.left_hands.connect(func():
		var at := get_viewport().gui_get_focus_owner()
		if try_button.is_inside_tree() and (at == null or at == preview):
			try_button.grab_focus())
	name_error = Kit.text("", right, 15, Kit.ERROR)
	name_error.visible = false
	summary = Kit.text("", right, 17, Color.WHITE)
	summary.custom_minimum_size.y = 76


func _bottom(box: Control) -> void:
	status = Kit.text("", box, 16)
	status.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	status.custom_minimum_size.y = 24
	var actions := Kit.row(box)
	back_button = Kit.big_button("Trocar o efeito", actions, _back, 46)
	for button in [back_button, Kit.big_button("Cancelar", actions, func(): cancelled.emit(), 46)]:
		button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	done_button = Kit.big_button("Salvar", actions, finish, 46)
	done_button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	done_button.size_flags_stretch_ratio = 1.6


func setup(p_api, p_powers: Array) -> void:
	api = p_api
	powers = p_powers.duplicate(true)
	shelf.api = api
	shelf.load_list()
	var response: Dictionary = await api.power_primitives()
	if not is_instance_valid(status):
		return
	if response.ok:
		primitives = response.body.get("primitives", [])
		genetics = response.body.get("genetics", [])
		form.primitives = primitives
		form.genetics = genetics
	else:
		_say("Não deu para ler do servidor o que um poder pode fazer.", Kit.ERROR)
	var made: Dictionary = await api.power_maker()
	if not is_instance_valid(status):
		return
	if made.ok and made.body is Dictionary and made.body.get("maker") is Dictionary:
		maker = made.body.maker
		tuning.maker = maker
		cards.setup(maker, made.body.get("ready", []))
		var bad: Array = made.body.get("skipped", [])
		_skipped = "" if bad.is_empty() else "Ficou de fora: %s" % bad[0]
	for id in tuning.buttons:
		tuning.buttons[id].visible = id == "avancado" or not maker.is_empty()
	back_button.visible = not maker.is_empty()
	if maker.is_empty():
		tuning.open("avancado")
	if powers.is_empty():
		add_power()
	else:
		select(0)
		_focus()


func of_kind(kind: String) -> Array:
	return form.of_kind(kind)


# --- os poderes ----------------------------------------------------------------------

func add_power() -> void:
	if maker.is_empty():
		var effect: Array = of_kind("effect").filter(func(p): return String(p.prefix).trim_suffix(":") == "npc.health")
		powers.append({"Id": _free_name("Poder"), "Source": "dom de nascença", "Effects": [PowerToken.build(effect[0], ["+5"])] if not effect.is_empty() else [],
			"Mode": "Active", "Costs": [], "Reliability": "Guaranteed"})
		select(powers.size() - 1)
		return
	index = powers.size()
	powers.append(_fresh(maker.cards[0]))
	_reprice = true
	select(powers.size() - 1)
	show_cards(false)


func _fresh(card: Dictionary) -> Dictionary:
	var matter := String(card.matter) if card.get("matter") != null else ""
	var power := Model.make(maker, card, _free_name(Model.name_for(maker, card, matter)))
	if card.mode == "Active":
		Model.set_price(maker, power, String(maker.pays[0].id), 1) # o motor diz quanto logo em seguida
	return power


func _free_name(base: String) -> String:
	var names: Array = taken.duplicate()
	for i in powers.size():
		if i != index:
			names.append(String(powers[i].Id))
	if not maker.is_empty() and not base in names:
		return base
	if maker.is_empty():
		names = powers.map(func(p): return String(p.Id)) + taken
	var number := 1 if maker.is_empty() else 2
	while "%s %d" % [base, number] in names:
		number += 1
	return "%s %d" % [base, number]


func remove_power() -> void:
	if powers.is_empty():
		return
	powers.remove_at(index)
	select(clampi(index, 0, maxi(powers.size() - 1, 0)))


func duplicate_power() -> void:
	if powers.is_empty():
		return
	remember("copy")
	var copy: Dictionary = powers[index].duplicate(true)
	index = powers.size()
	copy.Id = _free_name(String(copy.Id))
	copy.erase("Name")
	powers.append(copy)
	select(powers.size() - 1)


func use_template(block: String) -> void:
	var power = JSON.parse_string(block)
	if not (power is Dictionary):
		return
	if String(power.get("Id", "")) in taken or powers.any(func(p): return String(p.Id) == String(power.get("Id", ""))):
		_say("Este mundo já tem um poder chamado “%s”." % String(power.Id), Kit.ERROR)
		return
	remember("template")
	powers.append(power)
	select(powers.size() - 1)


func select(at: int) -> void:
	index = at
	show_tuning()
	_fill_list()
	_refresh()
	changed()


func _fill_list() -> void:
	for child in list.get_children():
		list.remove_child(child)
		child.queue_free()
	for i in powers.size():
		var chip := Kit.button(_title(powers[i]), list, func(): select(i))
		chip.toggle_mode = true
		chip.set_pressed_no_signal(i == index)
	list.modulate.a = 1.0 if powers.size() > 1 else 0.0 # um só: o nome dele já está ao lado da prévia
	for button in [remove_button, copy_button]:
		button.disabled = powers.is_empty()


static func _title(power: Dictionary) -> String:
	return String(power.Name) if power.get("Name") is String and power.Name != "" else String(power.get("Id", ""))


## Tudo o que mostra o poder escolhido, de novo.
func _refresh() -> void:
	rebuild()
	var none := powers.is_empty()
	for control in [preview, name_edit.get_parent(), summary]:
		control.visible = not none
	undo_button.disabled = _undo.is_empty()
	done_button.text = "Salvar" if powers.size() < 2 else "Salvar os %d poderes" % powers.size()
	if none:
		return
	if name_edit.text != _title(powers[index]):
		name_edit.text = _title(powers[index])
	tuning.show_power(powers[index])
	preview.show_power(powers[index], _seen(powers[index]))
	try_button.disabled = preview.part.is_empty()


## O pedaço que a prévia encena.
func _seen(power: Variant) -> Dictionary:
	if maker.is_empty() or not power is Dictionary:
		return {}
	var parts := Model.parts(maker, power)
	return parts[0] if not parts.is_empty() else {}


## Refaz o formulário do poder escolhido.
func rebuild() -> void:
	var held := Kit.focusables(form).find(get_viewport().gui_get_focus_owner()) if is_inside_tree() else -1
	if powers.is_empty():
		for child in form.get_children():
			form.remove_child(child)
			child.queue_free()
		Kit.text(_none_text(), form)
		tuning.open("avancado")
		return
	form.fill(powers[index])
	var now := Kit.focusables(form) if held >= 0 else []
	if not now.is_empty(): # quem mudou uma escolha pelo teclado continua nela
		now[mini(held, now.size() - 1)].grab_focus()


func _rename(text: String) -> void:
	remember("name")
	var power: Dictionary = powers[index]
	if power.get("Name") is String and power.Name != "": # veio com nome próprio: o id, que outros citam, fica
		power.Name = text.strip_edges()
	else:
		power.Id = text.strip_edges()
	_fill_list()
	changed()


# --- os passos -----------------------------------------------------------------------

## Somar outro efeito: o motor diz antes quais combinam com o poder como ele está agora.
func join() -> void:
	if error == "conferindo" and not await _weigh(_generation):
		return
	if verdict.get("error") != null:
		_say("Conserte este poder antes de somar outro efeito.", Kit.ERROR)
		return
	show_cards(true)


func show_cards(joining: bool) -> void:
	if maker.is_empty():
		return
	_joining = joining
	cards.visible = true
	tuning.visible = false
	cards.refresh(joining, verdict.get("blocked", {}) if joining else {})
	name_edit.editable = false
	back_button.text = "Voltar aos ajustes"


func show_tuning() -> void:
	cards.visible = false
	tuning.visible = true
	name_edit.editable = true
	back_button.text = "Trocar o efeito"


func _back() -> void:
	if tuning.visible:
		show_cards(false)
	else:
		show_tuning()
		_refresh()
		_focus()


func _pick_card(card: Dictionary) -> void:
	remember("card")
	if _joining:
		powers[index].Effects.append_array(Model.tokens(maker, card))
	else:
		powers[index] = _fresh(card)
	_reprice = Model.pay_of(maker, powers[index]) != ""
	select(index)
	tuning.open("forca" if _joining or card.get("shapes") == null else "aparencia")
	_focus()


func _copy_ready(ready: Dictionary) -> void:
	var power = JSON.parse_string(String(ready.block))
	if not power is Dictionary:
		return
	remember("ready")
	power.Id = _free_name(String(ready.name))
	power.erase("Name")
	powers[index] = power
	select(index)
	tuning.open("aparencia")
	_focus()


func _focus() -> void:
	if is_visible_in_tree():
		var first := Kit.first_focusable(tuning if tuning.visible else cards)
		if first != null:
			first.grab_focus()


func _tuned(reprice: bool) -> void:
	if reprice and Model.pay_of(maker, powers[index]) not in ["", "nada"]:
		_reprice = true
	if name_edit.text != _title(powers[index]):
		name_edit.text = _title(powers[index])
	_fill_list()
	preview.show_power(powers[index], _seen(powers[index]))
	changed()


# --- desfazer ------------------------------------------------------------------------

func remember(key: String) -> void:
	var now := Time.get_ticks_msec()
	var same: bool = key == _last_move[0] and now - int(_last_move[1]) < SAME_MOVE_MS
	_last_move = [key, now]
	_leaving = false
	if same:
		return
	_undo.append({"powers": (powers if key != "form" else _settled).duplicate(true), "index": index})
	if _undo.size() > UNDO_MAX:
		_undo.pop_front()
	undo_button.disabled = false


func undo() -> void:
	if _undo.is_empty():
		return
	var before: Dictionary = _undo.pop_back()
	_last_move = ["", 0]
	powers = before.powers
	_reprice = false
	select(clampi(int(before.index), 0, maxi(powers.size() - 1, 0)))


# --- conferência ---------------------------------------------------------------------

func changed() -> void:
	_generation += 1
	error = "conferindo"
	done_button.disabled = true
	_check_at = CHECK_WAIT
	set_process(true)


func _process(delta: float) -> void:
	_check_at -= delta
	if _check_at <= 0.0:
		set_process(false)
		check()


## O motor diz o que o poder à vista faz e custa, e confere todos, um por um: o primeiro que não serve é o que se mostra.
func check() -> void:
	var mine := _generation
	if not maker.is_empty() and not powers.is_empty() and not await _weigh(mine):
		return
	var why := ""
	var names := {}
	for power in powers:
		if names.has(String(power.Id)):
			why = "Dois poderes com o nome “%s”." % String(power.Id)
			break
		if String(power.Id) in taken:
			why = "Este mundo já tem um poder chamado “%s”." % String(power.Id)
			break
		names[String(power.Id)] = true
		var response: Dictionary = await api.check_creator_block("power", WorldEditor.emit(power))
		if mine != _generation or not is_instance_valid(status):
			return
		if not response.ok:
			why = "O mundo não respondeu à conferência do poder."
			break
		if response.body.get("error") != null:
			why = "%s: %s" % [String(power.Id), plain(String(response.body.error))]
			break
	error = why
	_settled = powers.duplicate(true)
	done_button.disabled = error != ""
	var named: bool = why.begins_with("Dois poderes") or why.begins_with("Este mundo já tem")
	name_error.text = why if named else name_error.text
	name_error.visible = name_error.text != ""
	var good := _none_text() if powers.is_empty() else "O servidor aceita." if maker.is_empty() else ""
	if good == "" and _skipped != "" and error == "":
		_say(_skipped, Kit.GOLD)
		return
	_say(good if error == "" else error, Kit.OK if error == "" else Kit.ERROR)


## Falso = outra mexida chegou no meio.
func _weigh(mine: int) -> bool:
	var power: Dictionary = powers[index]
	var response: Dictionary = await api.weigh_power(WorldEditor.emit(power))
	if mine != _generation or not is_instance_valid(status):
		return false
	if not response.ok or not response.body is Dictionary:
		return true # a conferência logo adiante diz o que houve
	verdict = response.body
	if _reprice and verdict.get("error") == null:
		_reprice = false
		var pay := Model.pay_of(maker, power)
		if not verdict.get("price", {}).has(pay): # o poder faz algo que a conta não conhece: o custo fica como veio
			pay = ""
		var price := int(verdict.get("price", {}).get(pay, 0))
		var before: String = WorldEditor.emit(power.get("Costs", []))
		if pay != "":
			Model.set_price(maker, power, pay, price)
		if WorldEditor.emit(power.get("Costs", [])) != before:
			return await _weigh(mine)
	var why := "" if verdict.get("error") == null else plain(String(verdict.error))
	var at := String(verdict.errorAt) if verdict.get("errorAt") != null else ""
	summary.text = String(verdict.get("summary", ""))
	name_error.text = why if at == "Id" or at == "Name" else ""
	tuning.hear(verdict)
	tuning.refuse(at, "" if name_error.text != "" else why)
	return true


## O motivo do servidor sem o caminho do bloco ("Extraordinary.Descriptors[x].Effects: …" → "Effects: …").
static func plain(why: String) -> String:
	var at := why.find("].")
	return why.substr(at + 2) if why.begins_with("Extraordinary.") and at >= 0 else why


func _say(text: String, color: Color) -> void:
	status.text = text
	status.add_theme_color_override("font_color", color)


func _none_text() -> String:
	return "Este mundo nasce sem poderes." if others == "" else "Nenhum poder seu; os de %s continuam." % others


## Esc fecha como "Cancelar"; com algo feito, pergunta uma vez. Ctrl+Z desfaz; LB e RB trocam de aba.
func _unhandled_input(event: InputEvent) -> void:
	if not is_visible_in_tree():
		return
	if event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		if cards.visible and not powers.is_empty() and not _undo.is_empty():
			_back()
		elif _undo.is_empty() or _leaving:
			cancelled.emit()
		else:
			_leaving = true
			_say("Sair sem salvar? Aperte de novo para sair.", Kit.GOLD)
	elif event.is_action_pressed("ui_undo"):
		get_viewport().set_input_as_handled()
		undo()
	elif event is InputEventJoypadButton and event.pressed and tuning.visible and event.button_index in [JOY_BUTTON_LEFT_SHOULDER, JOY_BUTTON_RIGHT_SHOULDER]:
		get_viewport().set_input_as_handled()
		tuning.turn(-1 if event.button_index == JOY_BUTTON_LEFT_SHOULDER else 1)


func finish() -> void:
	if error == "":
		done.emit(powers)
