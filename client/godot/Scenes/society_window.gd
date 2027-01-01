extends PanelContainer
## História de uma cidade (`GET /cities/{id}/trajectory`, #125). Abre no que os moradores contam. A verdade do motor só aparece
## quando o servidor aceita a credencial (LW_ENGINE_SCOPE_TOKEN): a linha do tempo de marcos, cada um com "por que isso
## aconteceu?" e os números antes e depois, e o legado de uma cidade extinta. As duas visões nunca se misturam na tela.
const WorldTime := preload("res://Contract/world_time.gd")
const NumText := preload("res://Scenes/num_text.gd")

signal closed()
signal warning(text: String)

## Marco do motor → como a tela o chama. Um marco novo aparece com o próprio id até ganhar nome aqui.
const MILESTONES := {
	"founded": "Fundação", "daughter_founded": "Fundou outra cidade", "merged_into": "Foi absorvida", "absorbed": "Absorveu outra cidade",
	"famine": "Fome", "thirst": "Sede", "emigration": "Partidas", "arrival": "Chegadas",
	"outbreak_started": "Começo de um surto", "outbreak_ended": "Fim de um surto",
	"technology_discovered": "Técnica descoberta", "technology_adopted": "Técnica adotada",
	"sky_impact": "Impacto do céu", "grid_failure": "Queda de energia", "world_ended": "Fim do mundo"}
const EPISODES := {"famine": ["morte", "mortes"], "thirst": ["morte", "mortes"], "emigration": ["pessoa", "pessoas"], "arrival": ["pessoa", "pessoas"]}
const SLICE_US := 6000 ## quanto de um quadro a montagem da lista pode tomar: uma cidade de séculos tem centenas de marcos
const INDICATORS := {"population": "habitantes", "food": "comida guardada"} ## número inteiro
const SHARES := {"unemployment_rate": "sem trabalho"} ## parte de 0 a 1, dita em porcento

var api
var date_of: Callable = func(tick: int) -> String: return "tick %d" % tick
var city_name_of: Callable = func(_id: String) -> String: return "outra cidade"
var actor_of: Callable = func() -> String: return "admin" ## quem lê a verdade (o nome dado no console)
var truth_enabled := OS.get_environment("LW_ENGINE_SCOPE_TOKEN") != "" ## sem a credencial, a escolha nem aparece
var watching: Callable = func() -> bool: return false ## só assiste: sem credencial, o servidor decide se mostra a verdade (#1196)
var is_open := false
var city_id := ""
var view := "belief"
var rows: Array = [] ## [{title, detail, why: Array, why_box}]
var legacy_lines: Array = []
var empty_text := ""
var truth_check: CheckButton
var _title: Label
var _empty: Label
var _list: VBoxContainer
var _request := 0
var _names := {} ## id → nome das cidades que a resposta cita: a já absorvida não está na lista do cliente


func _init() -> void:
	visible = false
	var box := VBoxContainer.new()
	add_child(box)
	var header := HBoxContainer.new()
	box.add_child(header)
	_title = Label.new()
	_title.add_theme_font_size_override("font_size", 20)
	_title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	header.add_child(_title)
	truth_check = CheckButton.new()
	truth_check.text = "Como aconteceu de verdade"
	truth_check.toggled.connect(func(on: bool): set_view("truth" if on else "belief"))
	header.add_child(truth_check)
	var close_button := Button.new()
	close_button.text = "Fechar (Esc)"
	close_button.pressed.connect(func(): close())
	header.add_child(close_button)
	_empty = Label.new()
	_empty.modulate = Color(1, 1, 1, 0.8)
	_empty.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_empty.custom_minimum_size.x = 560
	box.add_child(_empty)
	var scroll := ScrollContainer.new()
	scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	box.add_child(scroll)
	_list = VBoxContainer.new()
	_list.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_list.add_theme_constant_override("separation", 8)
	scroll.add_child(_list)


func show_city(id: String, name: String) -> void:
	city_id = id
	is_open = true
	visible = true
	view = "belief"
	truth_check.visible = truth_enabled or watching.call()
	truth_check.set_pressed_no_signal(false)
	_title.text = "História de %s" % name
	await refresh()


func set_view(to: String) -> void:
	view = to
	if is_open:
		await refresh()


func close() -> void:
	if not is_open:
		return
	is_open = false
	visible = false
	_request += 1
	closed.emit()


func refresh() -> void:
	_clear()
	_request += 1
	var mine := _request
	var response: Dictionary = await api.trajectory(city_id, view, actor_of.call())
	if mine == _request and is_open:
		await _render(response, mine)


func _clear() -> void:
	rows = []
	legacy_lines = []
	empty_text = ""
	_empty.text = ""
	for child in _list.get_children():
		_list.remove_child(child)
		child.queue_free()


func _render(response: Dictionary, mine: int) -> void:
	if response.status == 403:
		_say("O servidor não aceitou a credencial para ver a verdade." if truth_enabled
			else "A verdade só se abre a quem assiste um mundo que ninguém joga: há alguém conduzindo uma pessoa, ou houve há pouco.")
		return
	if not response.ok:
		var why := "resposta fora do formato esperado" if response.status == 200 else "erro %d" % response.status
		_say("Não foi possível carregar (%s)." % why)
		warning.emit("Não foi possível carregar a história da cidade (%s)." % why)
		return
	if view == "belief":
		await _render_tales(response.body.tales, mine)
	else:
		_names = {}
		for city in response.body.cities:
			_names[String(city.id)] = String(city.name)
		_render_legacy(response.body.get("legacy"))
		await _render_milestones(response.body.milestones, mine)


## Passou da fatia: o resto da lista fica para o próximo quadro. Falso = a janela fechou ou já mostra outra coisa.
func _breathe(slice: Array, mine: int) -> bool:
	if is_inside_tree() and Time.get_ticks_usec() - slice[0] > SLICE_US:
		await get_tree().process_frame
		slice[0] = Time.get_ticks_usec()
	return mine == _request and is_open


func _render_tales(tales: Array, mine: int) -> void:
	if tales.is_empty():
		_say("Ninguém aqui conta nada sobre o passado ainda.")
	var slice := [Time.get_ticks_usec()]
	for tale in tales:
		if not await _breathe(slice, mine):
			return
		_row("%s: %s" % [date_of.call(WorldTime.hours_of(tale, "toldAtMs")), String(tale.text)], "", [])


func _render_milestones(milestones: Array, mine: int) -> void:
	if milestones.is_empty():
		_say("Nenhum acontecimento marcou esta cidade até agora.")
	var slice := [Time.get_ticks_usec()]
	for m in milestones:
		if not await _breathe(slice, mine):
			return
		var first: String = date_of.call(WorldTime.hours_of(m, "firstAtMs"))
		var last: String = date_of.call(WorldTime.hours_of(m, "lastAtMs"))
		var title := "%s: %s" % [first if first == last else "%s a %s" % [first, last], MILESTONES.get(m.kind, String(m.kind))]
		var parts: Array = []
		if EPISODES.has(m.kind):
			parts.append("%d %s" % [int(m.count), EPISODES[m.kind][0 if int(m.count) == 1 else 1]])
		if m.otherCity != null:
			parts.append(_name_of(String(m.otherCity)))
		for key in INDICATORS:
			if m.before != null and m.after != null and m.before.has(key) and m.after.has(key):
				parts.append("%s: %s antes, %s depois" % [INDICATORS[key], NumText.decimal(float(m.before[key]), 0), NumText.decimal(float(m.after[key]), 0)])
		for key in SHARES:
			if m.before != null and m.after != null and m.before.has(key) and m.after.has(key):
				parts.append("%s: %d%% antes, %d%% depois" % [SHARES[key], roundi(100 * float(m.before[key])), roundi(100 * float(m.after[key]))])
		if m.before == null or m.after == null:
			parts.append("sem números guardados do ano %s" % ("anterior nem do seguinte" if m.before == null and m.after == null
				else "anterior" if m.before == null else "seguinte"))
		var why: Array = m.causes.map(func(c): return "%s: %s" % [date_of.call(WorldTime.hours_of(c, "atMs")), String(c.text)])
		if not m.chainComplete:
			why.append("O que veio antes disso não está registrado.")
		_row(title, " · ".join(parts), why)


func _render_legacy(legacy: Variant) -> void:
	if legacy == null:
		return
	legacy_lines.append("Esta cidade acabou." if legacy.heir == null else "Esta cidade continua em %s." % _name_of(String(legacy.heir)))
	if not legacy.daughters.is_empty():
		legacy_lines.append("Fundou: %s." % ", ".join(legacy.daughters.map(func(d): return _name_of(String(d.city)))))
	var alive: int = legacy.technologies.filter(func(t): return not t.usedBy.is_empty()).size()
	if alive > 0:
		legacy_lines.append("Técnicas dela ainda em uso: %d." % alive)
	if legacy.founderDescendants != null:
		legacy_lines.append("Descendentes vivos de quem a fundou: %d." % int(legacy.founderDescendants))
	for line in legacy_lines:
		_list.add_child(_label(line, 0.95))


func _name_of(id: String) -> String:
	return _names[id] if _names.get(id, "") != "" else String(city_name_of.call(id))


func _row(title: String, detail: String, why: Array) -> void:
	var box := VBoxContainer.new()
	var head := _label(title, 1.0)
	head.add_theme_color_override("font_color", Color("ffe9a6"))
	box.add_child(head)
	if detail != "":
		box.add_child(_label(detail, 0.85))
	var why_box: VBoxContainer = null
	if not why.is_empty():
		why_box = VBoxContainer.new()
		why_box.visible = false
		for line in why:
			why_box.add_child(_label("• " + line, 0.8))
		var button := Button.new()
		button.text = "Por que isso aconteceu?"
		button.size_flags_horizontal = Control.SIZE_SHRINK_BEGIN
		button.pressed.connect(func(): why_box.visible = not why_box.visible)
		box.add_child(button)
		box.add_child(why_box)
	_list.add_child(box)
	rows.append({"title": title, "detail": detail, "why": why, "why_box": why_box})


func _label(text: String, alpha: float) -> Label:
	var label := Label.new()
	label.text = text
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.custom_minimum_size.x = 560
	label.modulate = Color(1, 1, 1, alpha)
	return label


func _say(text: String) -> void:
	empty_text = text
	_empty.text = text
