extends Control
## #46: criar poderes para o mundo novo: nome, de onde vem, o que faz, o que custa, como aparece e se passa de pais a filhos. As peças (efeitos,
## custos e os campos da genética) vêm do servidor (`GET /authoring/extraordinary/primitives`); quem aceita ou recusa também é ele, dizendo o motivo.

signal done(powers: Array)
signal cancelled()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const WorldEditor := preload("res://Scenes/world_editor.gd")
const PowerToken := preload("res://Scenes/creator/power_token.gd")
const TemplateShelf := preload("res://Scenes/creator/template_shelf.gd")
const CHECK_WAIT := 0.25

## Só o que o motor executa: nada dispara um poder "Triggered", e o "Conditional" age igual ao "Active". A condição só é lida no que age sozinho.
const MODES := [["Active", "Quando a pessoa quer usar"], ["Passive", "Age sozinho, de hora em hora"]]
const CONDITIONS := [["", "O tempo todo"], ["world:is-night", "Só à noite"], ["world:hour-range:6-17", "Só de dia"], ["carrier:action:Sleep", "Enquanto a pessoa dorme"],
	["carrier:action:Work", "Enquanto a pessoa trabalha"]]
const OTHER := {"Triggered": "Dispara por um acontecimento (nunca age)", "Conditional": "Só quando manifestado"} ## de um cenário escrito à mão
const RELIABILITY := [["Guaranteed", "Sempre dá certo"], ["ResolutionCheck", "Pode falhar"]]
const GENETIC_TEXT := {"Mode": "Como passa aos filhos", "AlleleFrequency": "Fração de quem carrega o gene (0 a 1)", "Penetrance": "Chance de quem herdou manifestar (0 a 1)",
	"OnsetAgeMeanYears": "Idade em que aparece", "OnsetAgeStdDevYears": "Variação da idade (anos)", "ExpressivityStdDev": "Variação da força", "MutationRate": "Chance de surgir do nada",
	"HungerMultiplier": "Fome a mais (×)", "ThirstMultiplier": "Sede a mais (×)", "FertilityMultiplier": "Filhos (×)", "HazardMultiplier": "Risco de morte (×)",
	"TriggerRequiresGenotype": "O acontecimento só desperta quem tem o gene", "PolygenicLoci": "Quantos genes somam", "PolygenicThreshold": "Quantas cópias para manifestar", "PolygenicEnvironmentStdDev": "Peso da vida da pessoa"}
const CHOICE_TEXT := {"Dominant": "Basta um dos pais (dominante)", "Recessive": "Precisa dos dois lados (recessivo)", "XLinkedRecessive": "Pela mãe, mais nos homens (X recessivo)",
	"XLinkedDominant": "Pelo cromossomo X (dominante)", "Polygenic": "Soma de vários genes"}

var api
var powers: Array = []
var index := 0
var primitives: Array = []
var genetics: Array = []
var error := ""
var others := "" ## de onde mais vêm poderes neste mundo: os de fábrica e os dos pacotes escolhidos (`WorldEditor.powers_from`)
var taken: Array = [] ## os nomes dos poderes de fábrica, que não se mexem aqui

var list: ItemList
var form: VBoxContainer
var status: Label
var done_button: Button
var remove_button: Button
var shelf: TemplateShelf
var _check_at := 0.0
var _generation := 0


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var shade := ColorRect.new()
	shade.color = Color("0b1020")
	shade.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	add_child(shade)
	var box := Kit.screen(self, 1040)
	box.add_theme_constant_override("separation", 8)
	Kit.title("Criar poderes", 26, box)
	var row := Kit.row(box, 16)
	var left := VBoxContainer.new()
	left.custom_minimum_size.x = 250
	row.add_child(left)
	list = ItemList.new()
	list.custom_minimum_size = Vector2(250, 360)
	list.item_selected.connect(select)
	left.add_child(list)
	Kit.button("+ Poder", left, add_power)
	remove_button = Kit.button("Tirar este poder", left, remove_power)
	var scroll := ScrollContainer.new()
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.follow_focus = true
	scroll.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	scroll.custom_minimum_size.y = 440
	row.add_child(scroll)
	form = VBoxContainer.new()
	form.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	form.add_theme_constant_override("separation", 6)
	scroll.add_child(form)
	status = Kit.text("", box, 16)
	status.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	status.custom_minimum_size.y = 24
	shelf = TemplateShelf.new()
	shelf.kind = "power"
	shelf.current = func() -> String: return "" if powers.is_empty() or error != "" else WorldEditor.emit(powers[index])
	shelf.used.connect(use_template)
	shelf.said.connect(func(text: String, good: bool): _say(text, Kit.OK if good else Kit.ERROR))
	box.add_child(shelf)
	var actions := Kit.row(box)
	Kit.big_button("Cancelar", actions, func(): cancelled.emit(), 46).size_flags_horizontal = Control.SIZE_EXPAND_FILL
	done_button = Kit.big_button("Usar estes poderes", actions, finish, 46)
	done_button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	set_process(false)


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
	else:
		_say("Não deu para ler do servidor o que um poder pode fazer.", Kit.ERROR)
	if powers.is_empty():
		add_power()
	else:
		select(0)


func of_kind(kind: String) -> Array:
	return primitives.filter(func(p): return String(p.kind) == kind)


func add_power() -> void:
	var effect: Array = of_kind("effect").filter(func(p): return String(p.prefix).trim_suffix(":") == "npc.health")
	powers.append({"Id": _free_name("Poder"), "Source": "dom de nascença", "Effects": [PowerToken.build(effect[0], ["+5"])] if not effect.is_empty() else [],
		"Mode": "Active", "Costs": [], "Reliability": "Guaranteed"})
	select(powers.size() - 1)


func _free_name(base: String) -> String:
	var names: Array = powers.map(func(p): return String(p.Id))
	var number := 1
	while "%s %d" % [base, number] in names + taken:
		number += 1
	return "%s %d" % [base, number]


func remove_power() -> void:
	if powers.is_empty():
		return
	powers.remove_at(index)
	select(clampi(index, 0, maxi(powers.size() - 1, 0)))


func use_template(block: String) -> void:
	var power = JSON.parse_string(block)
	if not (power is Dictionary):
		return
	if String(power.get("Id", "")) in taken or powers.any(func(p): return String(p.Id) == String(power.get("Id", ""))):
		_say("Este mundo já tem um poder chamado “%s”." % String(power.Id), Kit.ERROR)
		return
	powers.append(power)
	select(powers.size() - 1)


func select(at: int) -> void:
	index = at
	list.clear()
	for power in powers:
		list.add_item(String(power.Id))
	if not powers.is_empty():
		list.select(index)
	remove_button.disabled = powers.is_empty()
	rebuild()
	changed()


## Refaz o formulário do poder escolhido.
func rebuild() -> void:
	var held := Kit.focusables(form).find(get_viewport().gui_get_focus_owner()) if is_inside_tree() else -1
	_rebuild()
	var now := Kit.focusables(form) if held >= 0 else []
	if not now.is_empty(): # quem mudou uma escolha pelo teclado continua nela
		now[mini(held, now.size() - 1)].grab_focus()


func _rebuild() -> void:
	for child in form.get_children():
		form.remove_child(child)
		child.queue_free()
	if powers.is_empty():
		Kit.text(_none_text(), form)
		return
	var power: Dictionary = powers[index]
	_text("Nome", String(power.Id), "Mão que cura", func(text: String): power.Id = text; list.set_item_text(index, text))
	_text("De onde vem", String(power.get("Source", "")), "dom de nascença, magia, máquina…", func(text: String): power.Source = text)
	var mode := String(power.get("Mode", "Active"))
	_pick("Quando age", _with_own(MODES, mode, OTHER), mode, func(id: String):
		power.Mode = id
		if id == "Active":
			power.erase("ManifestationCondition")
		rebuild())
	if mode == "Passive":
		var condition := String(power.get("ManifestationCondition", ""))
		_pick("Em que hora", _with_own(CONDITIONS, condition, {}), condition, func(id: String):
			if id == "":
				power.erase("ManifestationCondition")
			else:
				power["ManifestationCondition"] = id)
	_pick("Dá certo?", RELIABILITY, String(power.get("Reliability", "Guaranteed")), func(id: String):
		power.Reliability = id
		if id == "Guaranteed":
			power.erase("FailureModes"))
	_token_rows(power, "Effects", "effect", "O que faz", "+ Efeito")
	_token_rows(power, "Costs", "cost", "O que custa a quem usa", "+ Custo")
	_text("O que se vê", ", ".join(PackedStringArray(power.get("Manifestations", []))), "luz âmbar na pele, cheiro de chuva", func(text: String):
		var marks: Array = Array(text.split(",", false)).map(func(m): return String(m).strip_edges()).filter(func(m): return m != "")
		if marks.is_empty():
			power.erase("Manifestations")
		else:
			power["Manifestations"] = marks)
	_text("Fraco perto de", ", ".join(PackedStringArray(power.get("IntrinsicVulnerabilities", []))), "caco-do-poente, prata (o que um pacote do mundo emana)", func(text: String): # #1369
		var weak: Array = Array(text.split(",", false)).map(func(m): return String(m).strip_edges()).filter(func(m): return m != "")
		if weak.is_empty():
			power.erase("IntrinsicVulnerabilities")
		else:
			power["IntrinsicVulnerabilities"] = weak)
	_genetics(power)


## As opções da tela e, se o poder já veio com outra (de um cenário escrito à mão), ela também: abrir o editor não troca nada calado.
static func _with_own(options: Array, value: String, names: Dictionary) -> Array:
	return options if options.any(func(o): return o[0] == value) else options + [[value, String(names.get(value, value))]]


func _line(label_text: String, parent: Control = form) -> HBoxContainer:
	var row := Kit.row(parent, 8)
	var label := Kit.text(label_text, row, 15)
	label.custom_minimum_size.x = 190
	label.autowrap_mode = TextServer.AUTOWRAP_OFF
	return row


func _text(label_text: String, value: String, example: String, on_change: Callable) -> LineEdit:
	var edit := LineEdit.new()
	edit.text = value
	edit.placeholder_text = example
	edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	edit.text_changed.connect(func(text: String): on_change.call(text.strip_edges()); changed())
	_line(label_text).add_child(edit)
	return edit


func _pick(label_text: String, options: Array, value: String, on_change: Callable) -> OptionButton:
	var pick := OptionButton.new()
	pick.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	for i in options.size():
		pick.add_item(options[i][1])
		pick.set_item_metadata(i, options[i][0])
		if options[i][0] == value:
			pick.select(i)
	pick.item_selected.connect(func(at: int): on_change.call(String(pick.get_item_metadata(at))); changed())
	_line(label_text).add_child(pick)
	return pick


func _token_rows(power: Dictionary, key: String, kind: String, heading: String, add_label: String) -> void:
	Kit.text(heading, form, 15, Kit.GOLD)
	var options := of_kind(kind)
	var tokens: Array = power.get(key, [])
	power[key] = tokens
	for at in tokens.size():
		_token_row(tokens, at, options, kind)
	if not options.is_empty():
		Kit.button(add_label, form, func():
			tokens.append(_starting_token(options[0]))
			rebuild()
			changed())


## Uma peça nova já nasce com valores que o servidor costuma aceitar: o primeiro nome da lista, "impact" para o tipo do dano (nome livre) ou 1.
static func _starting_token(primitive: Dictionary) -> String:
	return PowerToken.build(primitive, PowerToken.fields(primitive).map(func(f):
		if f.optional > 0:
			return ""
		if not f.values.is_empty():
			return String(f.values[0])
		return "impact" if String(f.get("field", "")).begins_with("tipo") else "1"))


func _token_row(tokens: Array, at: int, options: Array, kind: String) -> void:
	var row := Kit.row(form, 6)
	var known: Dictionary = PowerToken.read(String(tokens[at]), options, kind)
	var pick := OptionButton.new()
	pick.custom_minimum_size.x = 250
	pick.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	for i in options.size():
		pick.add_item(PowerToken.label(options[i]))
		pick.set_item_tooltip(i, String(options[i].format))
		if not known.is_empty() and options[i] == known.primitive:
			pick.select(i)
	if known.is_empty(): # um token que este servidor não lista: fica à vista, como está
		pick.add_item(String(tokens[at]))
		pick.select(pick.item_count - 1)
	pick.item_selected.connect(func(chosen: int):
		if chosen < options.size():
			tokens[at] = _starting_token(options[chosen])
			rebuild()
			changed())
	row.add_child(pick)
	if not known.is_empty():
		var values: Array = known.values
		var fields: Array = PowerToken.fields(known.primitive)
		var line: Control = row
		if fields.size() > 1: # vários números: numa linha própria, cada um com o seu nome
			line = HFlowContainer.new()
			form.add_child(line)
		for i in fields.size():
			if fields.size() > 1 and not fields[i].has("switch"):
				Kit.text(PowerToken.value_text(String(fields[i].field)), line, 13).autowrap_mode = TextServer.AUTOWRAP_OFF
			line.add_child(_field(fields[i], String(values[i]), func(text: String):
				values[i] = text
				tokens[at] = PowerToken.build(known.primitive, values)
				changed()))
	var remove := Button.new()
	remove.text = "✕"
	remove.pressed.connect(func(): tokens.remove_at(at); rebuild(); changed())
	row.add_child(remove)


func _field(field: Dictionary, value: String, on_change: Callable) -> Control:
	if field.has("switch"):
		var check := CheckBox.new()
		check.text = "tira do alvo" if "from-target" in String(field.field) else String(field.field).trim_prefix(":")
		check.set_pressed_no_signal(value != "")
		check.toggled.connect(func(on: bool): on_change.call("on" if on else ""))
		return check
	if not field.values.is_empty():
		var pick := OptionButton.new()
		if field.optional > 0:
			pick.add_item("(qualquer)")
			pick.set_item_metadata(0, "")
		for name in field.values:
			pick.add_item(PowerToken.value_text(String(name)))
			pick.set_item_metadata(pick.item_count - 1, String(name))
			if String(name) == value:
				pick.select(pick.item_count - 1)
		if value != "" and not field.values.any(func(name): return String(name) == value): # de um cenário escrito à mão: fica à vista, como está
			pick.add_item(value)
			pick.set_item_metadata(pick.item_count - 1, value)
			pick.select(pick.item_count - 1)
		pick.item_selected.connect(func(at: int): on_change.call(String(pick.get_item_metadata(at))))
		return pick
	var edit := LineEdit.new()
	edit.text = value
	edit.placeholder_text = PowerToken.value_text(String(field.field))
	edit.tooltip_text = edit.placeholder_text
	edit.custom_minimum_size.x = 90
	edit.text_changed.connect(on_change)
	return edit


# --- genética (AD-156) --------------------------------------------------------------

func _genetics(power: Dictionary) -> void:
	if genetics.is_empty():
		return
	Kit.text("Herança", form, 15, Kit.GOLD)
	var on := CheckButton.new()
	on.text = "Passa de pais a filhos"
	on.set_pressed_no_signal(power.get("Genetics") is Dictionary)
	on.toggled.connect(func(pressed: bool):
		if pressed:
			power["Genetics"] = {"Mode": "Dominant", "AlleleFrequency": 0.03}
		else:
			power.erase("Genetics")
		rebuild()
		changed())
	form.add_child(on)
	if not (power.get("Genetics") is Dictionary):
		return
	var chosen: Dictionary = power.Genetics
	for field in genetics:
		var name := String(field.name)
		var title := String(GENETIC_TEXT.get(name, name))
		match String(field.type):
			"choice":
				var options: Array = (field.get("values", []) as Array).map(func(v): return [String(v), String(CHOICE_TEXT.get(v, v))])
				_pick(title, options, String(chosen.get(name, field.default)), func(id: String): chosen[name] = id)
			"boolean":
				var check := CheckBox.new()
				check.set_pressed_no_signal(bool(chosen.get(name, field.default == true)))
				check.toggled.connect(func(pressed: bool): chosen[name] = pressed; changed())
				_line(title).add_child(check)
			_:
				var usual = field.get("default")
				_text(title, _number_text(chosen.get(name)), "padrão: %s" % (_number_text(usual) if usual != null else "o jogo escolhe"), func(text: String):
					var number := text.replace(",", ".")
					if number == "":
						chosen.erase(name)
					else:
						chosen[name] = number.to_float() if number.is_valid_float() else text) # texto que não é número: o servidor recusa dizendo o campo


static func _number_text(value: Variant) -> String:
	return "" if value == null else WorldEditor.emit(value).trim_prefix('"').trim_suffix('"').replace(".", ",")


# --- conferência --------------------------------------------------------------------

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


## Todos os poderes, um por um: o primeiro que não serve é o que se mostra.
func check() -> void:
	var mine := _generation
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
	done_button.disabled = error != ""
	var good := _none_text() if powers.is_empty() else "O servidor aceita."
	_say(good if error == "" else error, Kit.OK if error == "" else Kit.ERROR)


## O motivo do servidor sem o caminho do bloco ("Extraordinary.Descriptors[x].Effects: …" → "Effects: …").
static func plain(why: String) -> String:
	var at := why.find("].")
	return why.substr(at + 2) if why.begins_with("Extraordinary.") and at >= 0 else why


func _say(text: String, color: Color) -> void:
	status.text = text
	status.add_theme_color_override("font_color", color)


func _none_text() -> String:
	return "Este mundo nasce sem poderes." if others == "" else "Nenhum poder seu; os de %s continuam." % others


## Esc fecha como "Cancelar".
func _unhandled_input(event: InputEvent) -> void:
	if is_visible_in_tree() and event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		cancelled.emit()


func finish() -> void:
	if error == "":
		done.emit(powers)
