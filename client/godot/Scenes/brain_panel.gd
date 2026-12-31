extends PanelContainer
## Painel "Cérebro": as decisões recentes de um NPC (`cognitionTrace` de GET /npcs/{id}) em linha do tempo e,
## ao escolher uma, o fluxo Estímulo → Ponderação → Decisão. Só mostra o que o servidor gravou: nada é
## recalculado aqui. O rastro existe só para NPC em cidade/interior observados (ver ScopeObserver) ou vigiado.
const WorldTime := preload("res://Contract/world_time.gd")
const NumText := preload("res://Scenes/num_text.gd") ## #534: vírgula decimal, ponto de milhar e plural, num lugar só

signal closed()
signal warning(text: String)

const WAKE := {0: "motivo desconhecido", 1: "necessidade urgente", 2: "ação concluída", 3: "evento", 4: "agendado"}
const EMPTY_NO_TRACE := "Sem rastro: este NPC não está numa cidade/interior observado agora. Aproxime a câmera da cidade dele ou marque-o como vigiado."
const EMPTY_GONE := "Este NPC morreu ou foi arquivado: não há mais decisões a mostrar."
const EMPTY_ERROR := "Não foi possível carregar o cérebro deste NPC."
const NEEDS := {"hunger": "Fome", "thirst": "Sede", "sleep": "Sono", "social": "Social"}
const TRAITS := {"extroversion": "Extroversão", "agreeableness": "Amabilidade", "conscientiousness": "Disciplina",
	"emotionalStability": "Estabilidade", "openness": "Abertura", "ambition": "Ambição", "loyalty": "Lealdade",
	"altruism": "Altruísmo", "impulsivity": "Impulsividade", "riskAversion": "Cautela"}
const SANDBOX_NOTE := "E se…? Mostra o que este NPC decidiria com estes estímulos. Nada muda no mundo."
const BAR_FLOOR := 100.0 ## escala mínima das barras; cresce se o servidor mandar valor maior
const GOOD := Color("7ccf88")
const BAD := Color("e07a74")
const BLOCK := Color("f0b64a")

var api
var labels
var date_of: Callable = func(tick: int) -> String: return "tick %d" % tick
var npc_id := -1
var npc_name := ""
var is_open := false
var watching := false
var watched: Dictionary = {} ## ids que ESTA sessão do cliente vigiou (o servidor não informa o estado)
var entries: Array = [] ## [{tick, trace}], mais recente primeiro
var selected := -1
var empty_text := "" ## != "" quando não há fluxo para mostrar
var timeline: ItemList
var pressure_nodes: Array = []
var opportunity_nodes: Array = []
var alternative_nodes: Array = []
var winner_node: Control
var watch_button: Button
var sandbox_button: Button
var sandbox_mode := false
var sandbox_trace: Dictionary = {} ## última simulação ("E se…?"); vazio = fluxo real
var need_sliders: Dictionary = {} ## "hunger" -> HSlider
var trait_sliders: Dictionary = {} ## "ambition" -> HSlider
var simulate_button: Button
var _baseline: Dictionary = {} ## {needs: {...}, personality: {...}} do NPC agora
var _touched: Dictionary = {} ## sliders que o usuário mexeu ("hunger", "ambition"…): o resto acompanha o NPC
var _sandbox_column: ScrollContainer
var _sandbox_note: Label
var _title: Label
var _brain_label: Label ## AD-160b: o valor do estado e o que o NPC aprendeu a valorizar (GET /npcs/{id}/brain)
var name_of: Callable = func(id: int) -> String: return "pessoa nº %d" % id ## o app liga aos nomes do escopo
var _empty: Label
var _flow_root: Control
var _columns: HBoxContainer
var _lines: FlowLines
var _last_tick := -1
var _follow_latest := true


class FlowLines extends Control:
	var links: Array = [] ## [[from, to, weight]]

	func _init() -> void:
		mouse_filter = Control.MOUSE_FILTER_IGNORE

	func _draw() -> void:
		var origin := global_position
		for link in links:
			if not is_instance_valid(link[0]) or not is_instance_valid(link[1]):
				continue
			var from_rect: Rect2 = (link[0] as Control).get_global_rect()
			var to_rect: Rect2 = (link[1] as Control).get_global_rect()
			var start := Vector2(from_rect.end.x, from_rect.position.y + from_rect.size.y / 2.0) - origin
			var end := Vector2(to_rect.position.x, to_rect.position.y + to_rect.size.y / 2.0) - origin
			var color := Color(0.75, 0.85, 1.0, float(link[2]))
			draw_line(start, end, color, 2.0, true)
			var dir := (end - start).normalized()
			var side := Vector2(-dir.y, dir.x) * 4.0
			draw_colored_polygon(PackedVector2Array([end, end - dir * 9.0 + side, end - dir * 9.0 - side]), color)


func _init() -> void:
	visible = false
	custom_minimum_size = Vector2(560, 0)
	var box := VBoxContainer.new()
	add_child(box)
	var header := HBoxContainer.new()
	box.add_child(header)
	_title = Label.new()
	_title.add_theme_font_size_override("font_size", 20)
	_title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	header.add_child(_title)
	watch_button = Button.new()
	watch_button.pressed.connect(func(): toggle_watch())
	header.add_child(watch_button)
	sandbox_button = Button.new()
	sandbox_button.text = "E se…?"
	sandbox_button.toggle_mode = true
	sandbox_button.toggled.connect(func(on: bool): set_sandbox_mode(on))
	header.add_child(sandbox_button)
	var close_button := Button.new()
	close_button.text = "Fechar (Esc)"
	close_button.pressed.connect(func(): close())
	header.add_child(close_button)
	_brain_label = Label.new()
	_brain_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_brain_label.visible = false
	box.add_child(_brain_label)
	var body := HBoxContainer.new()
	body.size_flags_vertical = Control.SIZE_EXPAND_FILL
	box.add_child(body)
	timeline = ItemList.new()
	timeline.custom_minimum_size = Vector2(300, 0)
	timeline.item_selected.connect(func(index: int): select_entry(index))
	body.add_child(timeline)
	_sandbox_column = _build_sandbox_column()
	_sandbox_column.visible = false
	body.add_child(_sandbox_column)
	var right := VBoxContainer.new()
	right.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	body.add_child(right)
	_empty = Label.new()
	_empty.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_empty.custom_minimum_size.x = 300
	_empty.modulate = Color(1, 1, 1, 0.85)
	right.add_child(_empty)
	_flow_root = MarginContainer.new()
	_flow_root.size_flags_vertical = Control.SIZE_EXPAND_FILL
	right.add_child(_flow_root)
	_columns = HBoxContainer.new()
	_columns.add_theme_constant_override("separation", 16)
	_columns.sort_children.connect(func(): _redraw_lines())
	_flow_root.add_child(_columns)
	_lines = FlowLines.new()
	_flow_root.add_child(_lines)
	_refresh_labels()


# --- abrir, fechar, atualizar -------------------------------------------------

func open(id: int) -> void:
	npc_id = id
	watching = watched.has(id)
	is_open = true
	visible = true
	entries = []
	_last_tick = -1
	_follow_latest = true
	_touched = {}
	sandbox_trace = {}
	_brain_label.visible = false
	await refresh(true)
	await load_brain()


const GROUPS := ["impulso", "conforto", "temperamento", "contexto", "humor", "pressão", "antevisão", "hábito"]

## AD-160b: lê o cérebro uma vez ao abrir (a linha do tempo segue pelo GET /npcs/{id} de cada hora). Desligado ou sem
## leitura, a linha some.
func load_brain() -> void:
	var id := npc_id
	var response: Dictionary = await api.npc_brain(id)
	if id != npc_id or not is_open:
		return
	var body = response.body
	if not response.ok or not (body is Dictionary) or not body.has("synapses") or not bool(body.get("enabled", false)):
		_brain_label.visible = false
		return
	_brain_label.text = brain_summary(body)
	_brain_label.visible = true


## Texto da leitura: as parcelas do valor do estado e os três ganhos aprendidos mais fortes (ação · grupo ±%).
func brain_summary(body: Dictionary) -> String:
	var text := ""
	var value = body.get("value")
	if value is Dictionary:
		text = "Vale para %s agora: corpo %d · despensa %d · moeda %d · humor %d" % [preload("res://Scenes/gender_text.gd").pick(body.get("sex"), "ele", "ela"), # #593
			int(value.get("body", 0)), int(value.get("pantry", 0)), int(value.get("money", 0)), int(value.get("mood", 0))]
	var seen := {}
	var gains: Array = []
	for synapse in body.get("synapses", []):
		var gain := int(synapse.get("gainMilli", 0))
		var key := "%d/%d" % [int(synapse.get("action", 0)), int(synapse.get("group", 0))]
		if gain == 0 or seen.has(key):
			continue
		seen[key] = true
		gains.append([absi(gain), gain, int(synapse.get("action", 0)), int(synapse.get("group", 0))])
	gains.sort_custom(func(a, b): return a[0] > b[0])
	var learned: PackedStringArray = []
	for g in gains.slice(0, 3):
		var group: String = GROUPS[g[3]] if g[3] < GROUPS.size() else str(g[3])
		learned.append("%s · %s %+d%%" % [labels.label_for(g[2]) if labels != null else str(g[2]), group, int(round(g[1] / 10.0))])
	if not learned.is_empty():
		text += ("\n" if text != "" else "") + "Aprendeu a pesar: " + ", ".join(learned)
	var why := motives_text(body.get("motives", []))
	if why != "":
		text += ("\n" if text != "" else "") + "Por quê: " + why
	return text


## AD-183/186: o nome por trás de um termo (`motives[]{term, motive, otherId}`): luto pelo xará, quem ele procura para
## conversar (−1 = vai ao largo) e a criança acolhida. Motivo que o cliente não conhece vai como veio.
func motives_text(motives: Variant) -> String:
	var parts: PackedStringArray = []
	for entry in motives if motives is Array else []:
		if not entry is Dictionary:
			continue
		var other := int(entry.get("otherId", -1)) if entry.get("otherId") != null else -1
		match String(entry.get("motive", "")):
			"xara":
				parts.append("luto por %s, de quem leva o nome" % name_of.call(other))
			"procurar-companhia":
				parts.append("está só e sai atrás de companhia: %s" % ("vai ao largo" if other < 0 else name_of.call(other)))
			"acolher-crianca":
				parts.append("a casa sustenta criança acolhida (%s)" % name_of.call(other))
			var other_motive:
				parts.append(other_motive.replace("-", " ") + ((" (%s)" % name_of.call(other)) if other >= 0 else ""))
	return "; ".join(parts)


func close() -> void:
	if not is_open:
		return
	is_open = false
	visible = false
	closed.emit()


## Chamado a cada mudança de hora do mundo; fechado, não faz nada (nenhuma requisição).
func on_world_tick(tick: int) -> void:
	if not is_open or tick == _last_tick:
		return
	_last_tick = tick
	await refresh()


func refresh(force: bool = false) -> void:
	var id := npc_id
	var response: Dictionary = await api.npc_detail(id)
	if id != npc_id or not is_open:
		return # trocou de NPC ou fechou durante a espera
	if response.status == 404:
		_show_empty(EMPTY_GONE)
		return
	if not response.ok or not (response.body is Dictionary):
		_show_empty(EMPTY_ERROR)
		return
	var npc: Dictionary = response.body
	npc_name = String(npc.get("name", ""))
	_load_baseline(npc)
	_refresh_labels()
	if int(npc.get("lod", 0)) == 1:
		_show_empty(EMPTY_GONE)
		return
	var trace: Array = npc.get("cognitionTrace", [])
	var latest := -1 if trace.is_empty() else WorldTime.hours_of(trace.back(), "atMs")
	var current := -1 if entries.is_empty() else WorldTime.hours_of(entries[0], "atMs")
	if not force and latest == current and trace.size() == entries.size():
		return # nada novo: não redesenha
	var kept_tick := -1 if selected < 0 or selected >= entries.size() else WorldTime.hours_of(entries[selected], "atMs")
	entries = trace.duplicate()
	entries.reverse()
	_rebuild_timeline()
	if not sandbox_trace.is_empty():
		return # uma simulação está na tela: a linha do tempo atualiza, o fluxo não muda sob o usuário
	if entries.is_empty():
		_show_empty(EMPTY_NO_TRACE)
		return
	var index := 0
	if not _follow_latest:
		for i in entries.size():
			if WorldTime.hours_of(entries[i], "atMs") == kept_tick:
				index = i
	select_entry(index, false)


func toggle_watch() -> void:
	if npc_id < 0:
		return
	var response: Dictionary = await api.watch_npc(npc_id, not watching)
	if response.ok:
		watching = not watching
		if watching:
			watched[npc_id] = true
		else:
			watched.erase(npc_id)
		_refresh_labels()
	else:
		warning.emit("Não foi possível %s este NPC (erro %d)." % ["vigiar" if not watching else "parar de vigiar", response.status])


# --- desenho ---------------------------------------------------------------

func _refresh_labels() -> void:
	_title.text = "Cérebro de %s" % npc_name if npc_name != "" else "Cérebro"
	watch_button.text = "Parar de vigiar" if watching else "Vigiar"


func _show_empty(text: String) -> void:
	empty_text = text
	_empty.text = text
	_empty.visible = true
	_clear_flow()
	if text != EMPTY_NO_TRACE:
		entries = []
		_rebuild_timeline()


func _rebuild_timeline() -> void:
	timeline.clear()
	for entry in entries:
		var trace: Dictionary = entry.trace
		var action: String = labels.label_for(int(trace.winner)) if labels != null else str(trace.winner)
		timeline.add_item("%s · %s · %s" % [date_of.call(WorldTime.hours_of(entry, "atMs")), action + talk_with(entry), WAKE.get(int(trace.wakeReason), WAKE[0])])


## #144: " com Fulano" quando a decisão foi conversar e o motor anotou com quem (`with` da entrada do rastro).
func talk_with(entry: Dictionary) -> String:
	var other = entry.get("with")
	if other is Dictionary:
		other = other.get("value")
	return "" if other == null else " com %s" % name_of.call(int(other))


func select_entry(index: int, user_choice: bool = true) -> void:
	if index < 0 or index >= entries.size():
		return
	if user_choice:
		_follow_latest = index == 0
	selected = index
	sandbox_trace = {}
	if timeline.item_count > index:
		timeline.select(index)
	empty_text = ""
	_empty.visible = false
	_draw_flow(entries[index].trace, talk_with(entries[index]))


func _clear_flow() -> void:
	for child in _columns.get_children():
		_columns.remove_child(child)
		child.queue_free()
	pressure_nodes = []
	opportunity_nodes = []
	alternative_nodes = []
	winner_node = null
	_lines.links = []
	_redraw_lines()


func _draw_flow(trace: Dictionary, company: String = "") -> void:
	_clear_flow()
	var stimulus := _column("Estímulo — por que agir?")
	var weighing := _column("Ponderação — o que posso fazer?")
	var decision := _column("Decisão")
	var pressures: Array = trace.get("topPressures", [])
	var opportunities: Array = trace.get("knownOpportunities", [])
	var scale := BAR_FLOOR
	for p in pressures:
		scale = maxf(scale, float(p.intensity))
	for o in opportunities:
		scale = maxf(scale, float(o.attractiveness))
	for p in pressures:
		var node := _bar_node(String(p.kind), float(p.intensity), scale, ", ".join(p.get("factors", [])))
		stimulus.add_child(node)
		pressure_nodes.append(node)
	var factors := _factors_node(trace)
	weighing.add_child(factors)
	for o in opportunities:
		var node := _bar_node(String(o.kind), float(o.attractiveness), scale, str(o.get("detail") if o.get("detail") != null else ""))
		weighing.add_child(node)
		opportunity_nodes.append(node)
	winner_node = _winner_node(trace, company)
	decision.add_child(winner_node)
	var alternatives: Array = trace.get("knownAlternatives", [])
	if not alternatives.is_empty():
		var header := Label.new()
		header.text = "Descartadas"
		header.modulate = Color(1, 1, 1, 0.6)
		decision.add_child(header)
	for alternative in alternatives:
		var label := Label.new()
		label.text = labels.label_for(int(alternative)) if labels != null else str(alternative)
		label.modulate = Color(1, 1, 1, 0.45)
		decision.add_child(label)
		alternative_nodes.append(label)
	for node in pressure_nodes:
		_lines.links.append([node, factors, 0.55])
	_lines.links.append([factors, winner_node, 0.9])
	for node in opportunity_nodes:
		_lines.links.append([node, winner_node, 0.3])
	_redraw_lines()


func _column(title: String) -> VBoxContainer:
	var column := VBoxContainer.new()
	column.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	column.add_theme_constant_override("separation", 6)
	var header := Label.new()
	header.text = title
	header.add_theme_font_size_override("font_size", 16)
	header.add_theme_color_override("font_color", Color("ffe9a6"))
	column.add_child(header)
	_columns.add_child(column)
	return column


func _bar_node(kind: String, value: float, scale: float, detail: String) -> Control:
	var box := VBoxContainer.new()
	var title := Label.new()
	title.text = "%s  %s" % [kind, NumText.decimal(value)]
	box.add_child(title)
	var bar := ProgressBar.new()
	bar.max_value = scale
	bar.value = value
	bar.show_percentage = false
	bar.custom_minimum_size = Vector2(120, 12)
	box.add_child(bar)
	if detail != "":
		var small := Label.new()
		small.text = detail
		small.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		small.custom_minimum_size.x = 120
		small.modulate = Color(1, 1, 1, 0.7)
		small.add_theme_font_size_override("font_size", 12)
		box.add_child(small)
	return box


func _factors_node(trace: Dictionary) -> Control:
	var panel := PanelContainer.new()
	var box := VBoxContainer.new()
	panel.add_child(box)
	for spec in [["a favor", "topPositiveFactors", GOOD], ["contra", "topNegativeFactors", BAD], ["bloqueios", "blockingFactors", BLOCK]]:
		var items: Array = trace.get(spec[1], [])
		if items.is_empty():
			continue
		var label := Label.new()
		label.text = "%s: %s" % [spec[0], ", ".join(items)]
		label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		label.custom_minimum_size.x = 150
		label.add_theme_color_override("font_color", spec[2])
		label.add_theme_font_size_override("font_size", 13)
		box.add_child(label)
	return panel


func _winner_node(trace: Dictionary, company: String = "") -> Control:
	var panel := PanelContainer.new()
	var style := StyleBoxFlat.new()
	style.bg_color = Color(0.25, 0.4, 0.2, 0.9)
	style.set_border_width_all(2)
	style.border_color = Color("ffe9a6")
	style.set_corner_radius_all(8)
	style.set_content_margin_all(8)
	panel.add_theme_stylebox_override("panel", style)
	panel.set_meta("winner", true)
	var box := VBoxContainer.new()
	panel.add_child(box)
	var title := Label.new()
	title.text = (labels.label_for(int(trace.winner)) if labels != null else str(trace.winner)) + company
	title.add_theme_font_size_override("font_size", 18)
	box.add_child(title)
	var utility := Label.new()
	utility.text = "utilidade %s" % NumText.decimal(float(trace.winningUtility))
	box.add_child(utility)
	if trace.get("previousIntent") != null:
		var before := Label.new()
		before.text = "antes: %s" % (labels.label_for(int(trace.previousIntent)) if labels != null else str(trace.previousIntent))
		before.modulate = Color(1, 1, 1, 0.7)
		box.add_child(before)
	return panel


func _redraw_lines() -> void:
	if _lines != null:
		_lines.queue_redraw.call_deferred()


# --- "E se…?" (POST /npcs/{id}/decision-sandbox): o servidor roda o mesmo motor, nada é gravado ---------

func _build_sandbox_column() -> ScrollContainer:
	var scroll := ScrollContainer.new()
	scroll.custom_minimum_size = Vector2(240, 0)
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	var box := VBoxContainer.new()
	box.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	scroll.add_child(box)
	_sandbox_note = Label.new()
	_sandbox_note.text = SANDBOX_NOTE
	_sandbox_note.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_sandbox_note.custom_minimum_size.x = 220
	_sandbox_note.modulate = Color(1, 1, 1, 0.75)
	box.add_child(_sandbox_note)
	simulate_button = Button.new()
	simulate_button.text = "Simular"
	simulate_button.pressed.connect(func(): simulate())
	box.add_child(simulate_button)
	var reset := Button.new()
	reset.text = "Voltar aos valores do NPC"
	reset.pressed.connect(func(): _apply_baseline(true))
	box.add_child(reset)
	for key in NEEDS:
		box.add_child(_slider_row(NEEDS[key], key, need_sliders))
	for key in TRAITS:
		box.add_child(_slider_row(TRAITS[key], key, trait_sliders))
	return scroll


func _slider_row(title: String, key: String, group: Dictionary) -> Control:
	var row := HBoxContainer.new()
	var name := Label.new()
	name.text = title
	name.custom_minimum_size.x = 92
	row.add_child(name)
	var slider := HSlider.new()
	slider.min_value = 0
	slider.max_value = 100
	slider.step = 1
	slider.custom_minimum_size.x = 90
	slider.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	row.add_child(slider)
	var value := Label.new()
	value.custom_minimum_size.x = 28
	value.text = "0"
	row.add_child(value)
	slider.value_changed.connect(func(v: float):
		value.text = str(int(v))
		_touched[key] = true)
	group[key] = slider
	return row


func set_sandbox_mode(on: bool) -> void:
	sandbox_mode = on
	sandbox_button.set_pressed_no_signal(on)
	_sandbox_column.visible = on
	timeline.visible = not on


## Guarda os valores atuais do NPC e, se o usuário ainda não mexeu nos sliders, leva os sliders até eles.
func _load_baseline(npc: Dictionary) -> void:
	var personality: Dictionary = npc.get("personality", {})
	_baseline = {
		"needs": {"hunger": int(npc.get("hunger", 0)), "thirst": int(npc.get("thirst", 0)), "sleep": int(npc.get("sleep", 0)), "social": int(npc.get("social", 0))},
		"personality": {},
	}
	for key in TRAITS:
		_baseline.personality[key] = int(personality.get(key, 50))
	_apply_baseline(false)


## Leva os sliders ao NPC real: todos se `reset`, senão só os que o usuário ainda não mexeu.
func _apply_baseline(reset: bool) -> void:
	if _baseline.is_empty():
		return
	if reset:
		_touched = {}
	for key in need_sliders:
		if not _touched.has(key):
			need_sliders[key].set_value_no_signal(_baseline.needs[key])
			need_sliders[key].get_parent().get_child(2).text = str(_baseline.needs[key])
	for key in trait_sliders:
		if not _touched.has(key):
			trait_sliders[key].set_value_no_signal(_baseline.personality[key])
			trait_sliders[key].get_parent().get_child(2).text = str(_baseline.personality[key])


## Só envia o que difere do NPC real; sem diferença, corpo vazio (o servidor usa o contexto real).
func sandbox_body() -> Dictionary:
	var needs := {}
	for key in need_sliders:
		if int(need_sliders[key].value) != int(_baseline.get("needs", {}).get(key, -1)):
			needs[key] = int(need_sliders[key].value)
	var personality := {}
	for key in trait_sliders:
		if int(trait_sliders[key].value) != int(_baseline.get("personality", {}).get(key, -1)):
			personality[key] = int(trait_sliders[key].value)
	var body := {}
	if not needs.is_empty():
		body["needs"] = needs
	if not personality.is_empty():
		body["personality"] = personality
	return body


func simulate() -> void:
	if not is_open or npc_id < 0:
		return
	var id := npc_id
	var response: Dictionary = await api.decision_sandbox(id, sandbox_body())
	if id != npc_id or not is_open:
		return
	if response.ok and response.body is Dictionary:
		var trace: Dictionary = response.body.trace.duplicate()
		trace["winner"] = response.body.action
		sandbox_trace = trace
		selected = -1
		timeline.deselect_all()
		empty_text = ""
		_empty.text = "Simulação (E se…?): nada foi gravado no mundo."
		_empty.visible = true
		_draw_flow(trace)
	elif response.status == 404:
		_show_empty(EMPTY_GONE)
	elif response.status == 400:
		warning.emit("Valores inválidos para a simulação: %s" % str(response.body.get("error", "")) if response.body is Dictionary else "Valores inválidos para a simulação.")
	else:
		warning.emit("Não foi possível simular (erro %d)." % response.status)
