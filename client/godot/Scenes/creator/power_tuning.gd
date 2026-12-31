extends VBoxContainer
## #1440: o segundo passo do criador de poderes: aparência, força, preço, origem e risco, cada um numa aba, e o "Avançado" com o poder inteiro. Cada controle troca só o
## pedaço dele no bloco; o que os números querem dizer vem do motor (`MakerVerdict`).

signal touched(key: String) ## antes de mexer: é a hora de guardar o "desfazer"; a mesma chave seguida é uma mexida só
signal changed(reprice: bool)
signal more ## somar outro efeito
signal opened(tab: String)

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Model := preload("res://Scenes/creator/power_model.gd")
const Glyph := preload("res://Scenes/creator/power_glyph.gd")
const TABS := [["aparencia", "Aparência"], ["forca", "Força"], ["preco", "Preço"], ["origem", "Origem e risco"], ["avancado", "Avançado"]]
## Em que aba está o controle do campo que o motor recusou.
const WHERE := {"Look": "aparencia", "Cast": "forca", "Costs": "preco", "Energy": "preco", "Source": "origem", "IntrinsicVulnerabilities": "origem", "FailureModes": "origem",
	"Reliability": "origem", "Genetics": "origem"}

var maker: Dictionary = {}
var power: Dictionary = {}
var parts: Array = []
var tab := "aparencia"
var buttons := {}
var pages := {}
var advanced: VBoxContainer ## quem hospeda põe o formulário completo aqui
var sliders := {} ## "<pedaço>/<controle>" -> {slider, number, says, control, part}
var price_text: Label
var _errors := {}


func _init() -> void:
	add_theme_constant_override("separation", 8)
	var row := Kit.row(self, 6)
	for item in TABS:
		var button := Kit.button(item[1], row, func(): open(item[0]))
		button.toggle_mode = true
		button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		buttons[item[0]] = button
		var scroll := ScrollContainer.new()
		scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
		scroll.follow_focus = true
		scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
		var page := VBoxContainer.new()
		page.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		page.add_theme_constant_override("separation", 7)
		scroll.add_child(page)
		pages[item[0]] = scroll
		if item[0] == "avancado":
			advanced = page
	for item in TABS:
		add_child(pages[item[0]])
	open(tab)


func open(id: String) -> void:
	tab = id
	for key in pages:
		pages[key].visible = key == id
		buttons[key].set_pressed_no_signal(key == id)
	opened.emit(id)


## A aba ao lado (LB e RB no controle).
func turn(step: int) -> void:
	var ids: Array = TABS.map(func(t): return t[0]).filter(func(id): return buttons[id].visible)
	open(ids[wrapi(ids.find(tab) + step, 0, ids.size())])
	buttons[tab].grab_focus()


func _page(id: String) -> VBoxContainer:
	return pages[id].get_child(0)


func show_power(p_power: Dictionary) -> void:
	power = p_power
	sliders = {}
	_errors = {}
	var held := get_viewport().gui_get_focus_owner() if is_inside_tree() else null
	var held_key := String(held.get_meta("key", "")) if held != null and is_ancestor_of(held) else ""
	for id in pages:
		if id != "avancado":
			for child in _page(id).get_children():
				_page(id).remove_child(child)
				child.queue_free()
			_errors[id] = Kit.text("", _page(id), 15, Kit.ERROR)
			_errors[id].visible = false
	if maker.is_empty():
		return
	parts = Model.parts(maker, power)
	_look_page()
	_force_page()
	_price_page()
	_origin_page()
	if held_key != "":
		for control in Kit.focusables(self):
			if control.get_meta("key", "") == held_key:
				control.grab_focus()
				break


## O pedaço que tem desenho: é a ele que a aparência pertence.
func dressed() -> Dictionary:
	for part in parts:
		if part.card.get("shapes") is Array and not part.card.shapes.is_empty():
			return part
	return {}


func _change(key: String, reprice: bool, what: Callable, rebuild := true) -> void:
	touched.emit(key)
	what.call()
	if rebuild:
		show_power(power)
	changed.emit(reprice)


# --- aparência -----------------------------------------------------------------------

func _look_page() -> void:
	var page := _page("aparencia")
	var part := dressed()
	if part.is_empty():
		var typed: Array = parts.filter(func(p): return p.type != "")
		Kit.text("Este poder não tem desenho: ninguém o vê de fora, só o efeito dele.", page)
		if not typed.is_empty():
			_matter_row(page, typed[0], {"matter": Model.chosen(maker, power, typed[0]).matter}, true)
		return
	var now := Model.chosen(maker, power, part)
	_matter_row(page, part, now, false)
	if part.card.shapes.size() > 1:
		_choice(page, "Que forma tem?", part.card.shapes.map(func(s): return [s.id, s.name]), now.shape, func(id): _dress(part, now, "shape", id))
	if part.card.get("from") is Array:
		_choice(page, "De onde sai?", maker.sockets.map(func(s): return [s.id, s.name]), now.from, func(id): _dress(part, now, "from", id))
	Kit.text("De que cor?", page, 16, Kit.GOLD)
	var colors := HFlowContainer.new()
	colors.add_theme_constant_override("h_separation", 6)
	page.add_child(colors)
	var own := _chip(colors, "A da matéria", now.color == "", func(): _dress(part, now, "color", ""))
	own.set_meta("key", "color/")
	for hex in maker.colors:
		var dot := _chip(colors, "", now.color == hex, func(): _dress(part, now, "color", hex))
		dot.icon = Glyph.dot(Model.shades(hex))
		dot.tooltip_text = "Esta cor"
		dot.set_meta("key", "color/" + String(hex))
	if part.card.shapes[0].get("run") == null:
		_choice(page, "Que som faz?", maker.tones.map(func(t): return [t.id, t.name]), now.tone, func(id): _dress(part, now, "tone", id))


func _matter_row(page: Control, part: Dictionary, now: Dictionary, any: bool) -> void:
	Kit.text("Protege contra o quê?" if any else "Feito de quê?", page, 16, Kit.GOLD)
	var flow := HFlowContainer.new()
	flow.add_theme_constant_override("h_separation", 6)
	flow.add_theme_constant_override("v_separation", 6)
	page.add_child(flow)
	var seen := {}
	for matter in ([maker.any] if any else []) + maker.matters:
		if any and seen.has(matter.type): # pedra, teia e seda batem igual
			continue
		seen[matter.type] = true
		var title := "Pancada" if any and matter.type == "impact" else String(matter.name)
		var chip := _chip(flow, title, now.matter == matter.id or any and part.type == matter.type, func(): _pick_matter(part, now, matter, any))
		chip.set_meta("key", "matter/" + String(matter.id))
		if matter.get("colors") != null:
			chip.icon = Glyph.dot(matter.colors)


func _pick_matter(part: Dictionary, now: Dictionary, matter: Dictionary, any: bool) -> void:
	_change("matter", false, func():
		var own := _auto_name(part, now.matter)
		if part.type != "":
			Model.set_type(power, part, String(matter.type))
		if not any:
			var next := now.duplicate()
			next.matter = String(matter.id)
			next.color = ""
			Model.dress(maker, power, part.card, next)
		if own:
			power.Id = free_name.call(Model.name_for(maker, part.card, String(matter.id))))


var free_name := func(base: String) -> String: return base ## quem hospeda sabe os nomes já usados


## O nome ainda é o sugerido? Então acompanha a matéria.
func _auto_name(part: Dictionary, matter: String) -> bool:
	var base := Model.name_for(maker, part.card, matter)
	var name := String(power.Id)
	return name == base or name.begins_with(base + " ") and name.trim_prefix(base + " ").is_valid_int()


func _dress(part: Dictionary, now: Dictionary, key: String, value: String) -> void:
	_change("look/" + key, false, func():
		var next := now.duplicate()
		next[key] = value
		Model.dress(maker, power, part.card, next))


func _choice(page: Control, title: String, options: Array, value: String, on_pick: Callable) -> void:
	Kit.text(title, page, 16, Kit.GOLD)
	var flow := HFlowContainer.new()
	flow.add_theme_constant_override("h_separation", 6)
	flow.add_theme_constant_override("v_separation", 6)
	page.add_child(flow)
	for option in options:
		var id := String(option[0])
		_chip(flow, String(option[1]), id == value, func(): on_pick.call(id)).set_meta("key", title + "/" + id)


static func _chip(on: Control, title: String, chosen: bool, action: Callable) -> Button:
	var chip := Kit.button(title, on, action)
	chip.toggle_mode = true
	chip.set_pressed_no_signal(chosen)
	return chip


# --- força ---------------------------------------------------------------------------

func _force_page() -> void:
	var page := _page("forca")
	for i in parts.size():
		var part: Dictionary = parts[i]
		if parts.size() > 1:
			var row := Kit.row(page, 8)
			var title := Kit.text(String(part.card.name), row, 18, Kit.GOLD)
			title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
			Kit.button("Tirar", row, func(): _change("part", true, func():
				for _n in part.card.effects.size():
					power.Effects.remove_at(part.at)))
		for control in part.card.controls:
			if i > 0 and String(control.field) != "": # o preparo e a espera são do poder inteiro
				continue
			_slider(page, i, part, control)
	var loose: Array = _loose()
	if not loose.is_empty():
		Kit.text("Este poder também faz algo que só se mexe em “Avançado” (%d)." % loose.size(), page, 14)
	if parts.is_empty():
		Kit.text("Os números deste poder ficam em “Avançado”.", page)
	var add := Kit.button("+ Somar outro efeito", page, func(): more.emit())
	add.set_meta("key", "more")


func _loose() -> Array:
	var known := {}
	for part in parts:
		for i in part.card.effects.size():
			known[int(part.at) + i] = true
	return range(power.get("Effects", []).size()).filter(func(i): return not known.has(i))


func _slider(page: Control, i: int, part: Dictionary, control: Dictionary) -> void:
	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", 0)
	page.add_child(box)
	var top := Kit.row(box, 8)
	Kit.text(String(control.name), top, 16, Color.WHITE).size_flags_horizontal = Control.SIZE_EXPAND_FILL
	var number := Kit.text("", top, 16, Kit.GOLD)
	number.autowrap_mode = TextServer.AUTOWRAP_OFF
	var slider := HSlider.new()
	var value: float = part.values.get(control.id, control.start)
	slider.min_value = minf(control.min, value) # o de um poder antigo pode passar das pontas: a régua cresce, o número não muda
	slider.max_value = maxf(control.max, value)
	slider.step = control.step if is_equal_approx(snappedf(value, control.step), value) else 0.001
	slider.custom_minimum_size.y = 26
	slider.focus_mode = Control.FOCUS_ALL
	slider.set_value_no_signal(value)
	slider.set_meta("key", "slider/%d/%s" % [i, control.id])
	box.add_child(slider)
	var says := Kit.text("", box, 14)
	number.text = _amount(value, control)
	sliders["%d/%s" % [i, control.id]] = {"slider": slider, "number": number, "says": says, "control": control, "part": part}
	slider.value_changed.connect(func(v: float):
		if slider.step < control.step: # daqui em diante, de passo em passo
			slider.step = control.step
			v = slider.value
		_change("slider/%d/%s" % [i, control.id], float(control.weight) != 0.0, func(): Model.set_value(power, part, control, v), false)
		number.text = _amount(v, control))


static func _amount(value: float, control: Dictionary) -> String:
	return "%s %s" % [Model.number(value).replace(".", ","), control.unit]


# --- preço ---------------------------------------------------------------------------

func _price_page() -> void:
	var page := _page("preco")
	price_text = null
	if String(power.get("Mode", "")) == "Passive":
		Kit.text("Vale sempre, então não cobra nada a cada uso." if power.get("Breath") == null else "Quem corre cansa: o fôlego desce com a corrida e volta com o descanso.", page)
		return
	if parts.is_empty() or not _loose().is_empty():
		price_text = Kit.text("", page, 22, Color.WHITE)
		Kit.text("Este poder faz algo que a conta do jogo não conhece, então o preço dele fica como veio. Para mudar o preço, use “Avançado”.", page, 14)
		return
	var pay := Model.pay_of(maker, power)
	_choice(page, "O que gasta de quem usa?", maker.pays.map(func(p): return [p.id, p.name]), pay, func(id):
		_change("pay", true, func(): Model.set_price(maker, power, id, 1)))
	if pay == "":
		Kit.text("Este poder cobra mais de uma coisa: o preço dele se mexe em “Avançado”. Escolher uma aqui troca todas por ela.", page, 14)
	price_text = Kit.text("", page, 22, Color.WHITE)
	Kit.text("Quanto mais forte, mais longe e mais rápido, mais ele cobra. A conta é do jogo e muda sozinha quando você mexe na força.", page, 14)


# --- origem e risco ------------------------------------------------------------------

func _origin_page() -> void:
	var page := _page("origem")
	var source := String(power.get("Source", ""))
	var origins: Array = maker.sources.map(func(s): return [s, s])
	if not source in maker.sources:
		origins.append([source, source])
	_choice(page, "Como a pessoa ganhou este poder?", origins, source, func(id): _change("source", false, func(): power["Source"] = id))
	var weak: Array = power.get("IntrinsicVulnerabilities", []) if power.get("IntrinsicVulnerabilities") != null else []
	Kit.text("O que machuca mais quem o tem?", page, 16, Kit.GOLD)
	var flow := HFlowContainer.new()
	flow.add_theme_constant_override("h_separation", 6)
	page.add_child(flow)
	for one in maker.weaknesses:
		var has: Array = weak.filter(func(w): return String(w).get_slice(":", 0) == one.id)
		_chip(flow, String(one.name), not has.is_empty(), func(): _change("weak", false, func():
			var next: Array = weak.duplicate()
			if has.is_empty():
				next.append("%s:%d" % [one.id, maker.weakFactor])
			else:
				next = next.filter(func(w): return not w in has)
			if next.is_empty():
				power.erase("IntrinsicVulnerabilities")
			else:
				power["IntrinsicVulnerabilities"] = next)).set_meta("key", "weak/" + String(one.id))
	var risk := ""
	for one in maker.risks:
		if one.reliability == power.get("Reliability", "Guaranteed") and one.failures == power.get("FailureModes", []):
			risk = String(one.id)
	_choice(page, "Dá sempre certo?", maker.risks.map(func(r): return [r.id, r.name]), risk, func(id): _change("risk", false, func():
		var one := Model.by_id(maker.risks, id)
		power["Reliability"] = one.reliability
		if one.failures.is_empty():
			power.erase("FailureModes")
		else:
			power["FailureModes"] = one.failures.duplicate()))
	var heir := ""
	for one in maker.heirs:
		if one.get("genetics") == power.get("Genetics"):
			heir = String(one.id)
	_choice(page, "Passa para os filhos?", maker.heirs.map(func(h): return [h.id, h.name]), heir, func(id): _change("heir", false, func():
		var one := Model.by_id(maker.heirs, id)
		if one.get("genetics") == null:
			power.erase("Genetics")
		else:
			power["Genetics"] = one.genetics.duplicate(true)))
	if heir == "":
		Kit.text("A herança deste poder foi feita à mão: está inteira em “Avançado”.", page, 14)


# --- o que o motor respondeu -----------------------------------------------------------

func hear(verdict: Dictionary) -> void:
	var said: Array = verdict.get("parts", [])
	for key in sliders:
		var row: Dictionary = sliders[key]
		var i := int(String(key).get_slice("/", 0))
		row.says.text = String(said[i].says.get(row.control.id, "")) if i < said.size() else ""
	if price_text != null and is_instance_valid(price_text):
		var costs: Array = verdict.get("costs", [])
		var uses = verdict.get("uses")
		price_text.text = "Não cobra nada." if costs.is_empty() else "%s%s" % [", ".join(PackedStringArray(costs)), "" if uses == null else ": dá para usar %d %s seguidas" % [int(uses), "vez" if int(uses) == 1 else "vezes"]]
		if int(uses if uses != null else 2) == 1:
			price_text.text = price_text.text.replace("seguidas", "e descansar")


## A recusa do motor, na aba do controle que a causou; vazia, apaga.
func refuse(at: String, why: String) -> void:
	var home := String(WHERE.get(at, "avancado" if parts.is_empty() or not at in ["Effects", "Cast"] else "forca")) if why != "" else ""
	for id in _errors:
		if is_instance_valid(_errors[id]):
			_errors[id].text = why if id == home else ""
			_errors[id].visible = id == home
	for item in TABS:
		buttons[item[0]].text = item[1] + (" (!)" if item[0] == home else "")
