extends PanelContainer
## #1466: «Avançar até»: pedir um período, uma data ou um acontecimento; acompanhar (barra, tempo que falta, pausar, desistir); e o resumo do que se passou.
## Só mostra e pede: quem conduz o tempo, para e conta é o motor (`/simulation/advance`). Andando, a tela encolhe para o alto e o mundo segue à vista.
## Vale também para quem não pediu: o relógio diz a fase (`status.advance`) e a tela abre sozinha para acompanhar ou para responder ao pedido.

const NumText := preload("res://Scenes/num_text.gd")
const Chart := preload("res://Scenes/advance_chart.gd")
const Grid := preload("res://Scenes/grid.gd")
const WIDTH := 640.0
const BAR_WIDTH := 460.0
const MS_PER_HOUR := 3600000.0

signal closed()

var app
var is_open := false
var phase := "" ## "" (fechada), form, waiting, running, paused, done
var view: Dictionary = {} ## o avanço, como o motor o diz
var offer: Dictionary = {} ## o que o motor oferece neste mundo
var poll_s := 1.0
var body_id := -1 ## o corpo que este jogador conduzia quando o avanço começou
var fields: Dictionary = {} ## nome -> controle do pedido
var _box: VBoxContainer
var _chart: Control
var _bar: ProgressBar
var _lines: Label
var _note: Label
var _wait := 0.0
var _asking := false
var _dismissed := false ## fechou o resumo: não abre de novo enquanto o motor não o solta
var _built := "" ## a tela montada agora


func _init(p_app) -> void:
	app = p_app
	visible = false
	_box = VBoxContainer.new()
	_box.add_theme_constant_override("separation", 8)
	add_child(_box)


## Abre o pedido. Com um avanço em curso, mostra o avanço.
func open() -> void:
	if phase not in ["", "form"]:
		return
	var answer: Dictionary = await app.api.advance_options()
	if not answer.ok:
		app.toasts.push("Não deu para avançar o tempo: o servidor não respondeu.")
		return
	offer = answer.body
	_show("form")


func close() -> void:
	if phase == "waiting" or phase == "running" or phase == "paused":
		return # quem sai de um avanço em curso desiste ou recusa; a tela não some com o tempo andando
	if phase == "done":
		_dismissed = true
		_order("close")
	_hide()


func _hide() -> void:
	is_open = false
	phase = ""
	_built = ""
	visible = false
	app.modal.close(self)
	closed.emit()


## O relógio disse a fase do avanço (nulo sem nenhum): é por aqui que a tela abre para quem não pediu.
func heard(said: Variant) -> void:
	if said == null:
		_dismissed = false
		if phase == "waiting":
			app.toasts.push("O pedido de avançar o tempo foi recusado ou venceu.")
			_hide()
	elif phase in ["", "form"] and not _dismissed:
		refresh()


func _process(delta: float) -> void:
	if phase not in ["waiting", "running", "paused"]:
		return
	_wait += delta
	if _wait >= poll_s:
		_wait = 0.0
		refresh()


func refresh() -> void:
	if _asking:
		return
	_asking = true
	var answer: Dictionary = await app.api.advance()
	_asking = false
	if answer.ok:
		_apply(answer.body)


func _apply(body: Dictionary) -> void:
	var now := String(body.get("phase", "none"))
	if now == "none":
		if phase in ["waiting", "running", "paused"]:
			app.toasts.push("O avanço do tempo acabou.")
			_hide()
			_take_back()
		return
	if now == "done" and _dismissed:
		return
	view = body
	if now in ["running", "paused"]:
		_let_go()
	var was := phase
	_show(now)
	if now == "done" and was != "done":
		_take_back()


## O corpo segue vivendo no mundo: a tela o larga já, sem esperar o motor recusar uma ordem.
func _let_go() -> void:
	var hud = app.player_hud
	if hud.is_active and int(_seat().get("npcId", -1)) == hud.npc_id: # quem encarnou outra pessoa no meio do avanço segue nela
		body_id = hud.npc_id
		hud._lost("%s segue vivendo sozinho enquanto o tempo avança." % hud.npc_name)


func _take_back() -> void:
	var mine := _seat()
	if body_id < 0:
		return
	var id := body_id
	body_id = -1
	if mine.get("back") == true and int(mine.get("npcId", -1)) == id and not app.player_hud.is_active:
		await app.incarnate(id)


func _seat() -> Dictionary:
	for seat in view.get("players", []) if view.get("players") != null else []:
		if String(seat.playerId) == app.player_hud.player_id:
			return seat
	return {}


func _can_order() -> bool:
	return app.clock_panel.can_control or not _seat().is_empty() or app.player_hud.is_active # quem entrou num corpo no meio também para


func _show(next: String) -> void:
	phase = next
	is_open = true
	visible = true
	var screen := "going" if next in ["running", "paused"] else next
	if screen != _built:
		_built = screen
		for child in _box.get_children():
			_box.remove_child(child)
			child.queue_free()
		fields = {}
		call("_build_" + screen)
		_place(screen == "going")
		app.modal.set_open(self, screen != "going") # andando, o mundo fica à vista e a câmera é de quem olha
	if screen == "going":
		_fill_going()
	elif screen == "waiting":
		_lines.text = _waiting_text()


func _place(small: bool) -> void:
	var wide := BAR_WIDTH if small else WIDTH
	custom_minimum_size = Vector2(wide, 0)
	z_index = 0 if small else app.modal.POPUP_Z
	set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP if small else Control.PRESET_CENTER, Control.PRESET_MODE_MINSIZE, 64)
	grow_horizontal = Control.GROW_DIRECTION_BOTH
	grow_vertical = Control.GROW_DIRECTION_END if small else Control.GROW_DIRECTION_BOTH
	reset_size()


# --- o pedido -----------------------------------------------------------------

func _build_form() -> void:
	_header("Avançar o tempo até…", "Cancelar", close)
	var until := OptionButton.new()
	for years in offer.years:
		_choice(until, "1 ano" if int(years) == 1 else "%d anos" % int(years), {"years": int(years)})
	_choice(until, "Uma data", {"date": true})
	var person := _person()
	for h in offer.happenings:
		var why := String(h.why) if h.get("why") != null else ""
		var label := String(h.label)
		if h.get("needsPerson") == true:
			if person.is_empty():
				why = "Selecione antes de quem é."
			else:
				label += " (%s)" % person.name
		_choice(until, label, {"happening": String(h.id), "personId": person.get("id") if h.get("needsPerson") == true else null}, why, String(h.tip) if h.get("tip") != null else "")
	_row("Até", until)
	fields["until"] = until
	var date := HBoxContainer.new()
	var parts: Dictionary = app.day_cycle.date_parts(float(offer.nowMs) / MS_PER_HOUR)
	for part in [["year", "Ano", int(parts.year) + 1, 1, int(parts.year) + int(offer.maxYears)], ["month", "Mês", int(parts.month), 1, app.day_cycle.months_per_year],
			["day", "Dia", int(parts.day), 1, app.day_cycle.days_per_month]]:
		var name := Label.new()
		name.text = part[1]
		date.add_child(name)
		var spin := SpinBox.new()
		spin.min_value = part[3]
		spin.max_value = part[4]
		spin.value = part[2]
		date.add_child(spin)
		fields[part[0]] = spin
	date.visible = false
	fields["date"] = date
	_box.add_child(date)
	_note = _say_label("") # a explicação da escolha
	until.item_selected.connect(func(_index: int): _chosen())

	_say_label("Parar antes se")
	for stop in offer.stops:
		var check := CheckBox.new()
		check.text = String(stop.label)
		check.button_pressed = stop.get("on") == true
		fields["stop_" + String(stop.id)] = check
		_box.add_child(check)

	if app.player_hud.is_active:
		_say_label("%s, enquanto isso" % app.player_hud.npc_name)
		var group := ButtonGroup.new()
		for choice in offer.bodies:
			var radio := CheckBox.new()
			radio.text = String(choice.label)
			radio.tooltip_text = String(choice.tip)
			radio.button_group = group
			radio.button_pressed = group.get_pressed_button() == null
			fields["body_" + String(choice.id)] = radio
			_box.add_child(radio)
		_say_label(String(offer.bodies[0].tip), Color("ffcf7a"))
	if int(offer.playersPresent) > (1 if app.player_hud.is_active else 0):
		_say_label("Há outras pessoas jogando. " + ("Como você administra o mundo, o tempo anda sem esperar por elas." if app.clock_panel.can_control else "O tempo só anda quando todas concordarem."), Color("ffcf7a"))
	_say_label("O mundo é salvo antes de começar, e dá para voltar a este momento." if offer.canReturn else "O mundo é salvo antes de começar, mas este mundo não tem linhas do tempo: não dá para voltar a este momento.")
	_say_label("Cidade grande demora: a barra mostra o tempo que falta, e dá para parar quando quiser.")
	var go := Button.new()
	go.text = "Avançar"
	go.pressed.connect(ask)
	fields["go"] = go
	_box.add_child(go)
	(func(): if is_instance_valid(until) and until.is_inside_tree(): until.grab_focus()).call_deferred()
	_chosen()


func _chosen() -> void:
	var until: OptionButton = fields.until
	var picked: Dictionary = until.get_item_metadata(until.selected)
	fields.date.visible = picked.has("date")
	_note.text = until.get_item_tooltip(until.selected)
	_note.visible = _note.text != ""


## De quem é o acontecimento: o corpo de quem joga ou a pessoa selecionada.
func _person() -> Dictionary:
	if app.player_hud.is_active:
		return {"id": app.player_hud.npc_id, "name": app.player_hud.npc_name}
	return {"id": app.selected_npc, "name": app.registry.person_name(app.selected_npc)} if app.selected_npc >= 0 else {}


func request_body() -> Dictionary:
	var until: OptionButton = fields.until
	var picked: Dictionary = until.get_item_metadata(until.selected)
	var body := {"stops": offer.stops.map(func(s: Dictionary) -> String: return String(s.id)).filter(func(id: String) -> bool: return fields["stop_" + id].button_pressed)}
	if picked.has("years"):
		body["years"] = picked.years
	elif picked.has("happening"):
		body["happening"] = picked.happening
	else:
		body["untilMs"] = date_ms(int(fields.year.value), int(fields.month.value), int(fields.day.value))
	var person := _person()
	if picked.get("personId") != null:
		body["personId"] = picked.personId
	elif not person.is_empty() and not app.player_hud.is_active:
		body["personId"] = person.id # a morte de quem se observa também importa
	if app.player_hud.is_active:
		body["playerId"] = app.player_hud.player_id
		for choice in offer.bodies:
			if fields["body_" + String(choice.id)].button_pressed:
				body["body"] = String(choice.id)
	return body


## O primeiro instante do dia escolhido, no calendário do mundo (o ano da tela começa em 1).
func date_ms(year: int, month: int, day: int) -> int:
	var cycle = app.day_cycle
	var days: int = ((year - 1) * cycle.months_per_year + month - 1) * cycle.days_per_month + day - 1
	return int(days * float(cycle.hours_per_day) * MS_PER_HOUR)


func ask() -> void:
	if fields.go.disabled:
		return
	fields.go.disabled = true
	var answer: Dictionary = await app.api.advance_ask(request_body())
	if answer.ok:
		_dismissed = false
		_apply(answer.body)
		return
	if fields.has("go"):
		fields.go.disabled = false
	app.toasts.push(_why(answer))


static func _why(answer: Dictionary) -> String:
	if answer.body is Dictionary and answer.body.get("error") != null:
		return String(answer.body.error)
	return "O servidor não respondeu." if int(answer.status) == 0 else "O servidor não aceitou o pedido."


# --- o acordo -----------------------------------------------------------------

func _build_waiting() -> void:
	_header("Avançar o tempo", "", Callable())
	_lines = _say_label("")
	var mine := _seat()
	if not mine.is_empty() and not bool(mine.agreed):
		_say_label(String("%s envelhece e decide a própria vida enquanto o tempo passa. Pode morrer, e não há como evitar." % mine.name), Color("ffcf7a"))
		_button("back", "Concordo, e volto ao corpo no fim", func(): _answer(true, "live"))
		_button("watch", "Concordo, e fico só observando", func(): _answer(true, "watch"))
		_button("no", "Não concordo", func(): _answer(false, ""))
	elif _can_order():
		_button("no", "Desistir do pedido", func(): _order("stop"))


func _waiting_text() -> String:
	var missing: Array = view.players.filter(func(s: Dictionary) -> bool: return not bool(s.agreed)).map(func(s: Dictionary) -> String: return String(s.name))
	return "Pedido: %s. Falta a resposta de %s." % [String(view.goal), ", ".join(missing)]


func _answer(agree: bool, body: String) -> void:
	var answer: Dictionary = await app.api.advance_answer(app.player_hud.player_id, agree, body)
	if not answer.ok:
		app.toasts.push(_why(answer))
		return
	if not agree:
		_hide()
		return
	_built = "" # os botões da resposta saem
	_apply(answer.body)


# --- andando ------------------------------------------------------------------

func _build_going() -> void:
	_header("", "", Callable())
	_bar = ProgressBar.new()
	_bar.max_value = 1.0
	_bar.step = 0.001
	_bar.custom_minimum_size.y = 18
	_box.add_child(_bar)
	_lines = _say_label("")
	if _can_order():
		var row := HBoxContainer.new()
		_box.add_child(row)
		_button("pause", "Pausar", func(): _order("resume" if phase == "paused" else "pause"), row)
		_button("stop", "Parar aqui", func(): _order("stop"), row)


func _fill_going() -> void:
	_bar.visible = view.get("progress") != null
	_bar.value = float(view.progress) if view.get("progress") != null else 0.0
	_lines.text = going_text(view, app.day_cycle, phase == "paused")
	if fields.has("pause"):
		fields.pause.text = "Continuar" if phase == "paused" else "Pausar"


static func going_text(now: Dictionary, cycle, paused: bool) -> String:
	var lines: Array = ["%s · %s" % [String(now.goal), date_text(cycle, float(now.nowMs))]]
	if paused:
		lines.append("Em pausa.")
	elif now.get("leftSeconds") != null:
		lines.append("Faltam cerca de %s." % left_text(float(now.leftSeconds)))
	elif now.get("progress") == null:
		var years: float = (float(now.nowMs) - float(now.fromMs)) / MS_PER_HOUR / (cycle.hours_per_day * cycle.days_per_month * cycle.months_per_year)
		lines.append("Passaram %s anos. Sem acontecer, o avanço para em %s." % [NumText.decimal(years), date_text(cycle, float(now.untilMs))])
	else:
		lines.append("Medindo quanto falta…")
	lines.append("%s pessoas no mundo. Nasceram %s e morreram %s." % [NumText.integer(int(now.people)), NumText.integer(int(now.births)), NumText.integer(int(now.deaths))])
	return "\n".join(lines)


static func date_text(cycle, ms: float) -> String:
	var date: Dictionary = cycle.date_parts(ms / MS_PER_HOUR)
	return "dia %d do mês %d do ano %d" % [date.day, date.month, date.year]


static func left_text(seconds: float) -> String:
	if seconds < 60.0:
		return "%d s" % maxi(1, ceili(seconds))
	if seconds < 3600.0:
		return "%d min" % ceili(seconds / 60.0)
	return "%s h" % NumText.decimal(seconds / 3600.0)


func _order(order: String) -> void:
	var answer: Dictionary = await app.api.advance_order(order, app.player_hud.player_id if not _seat().is_empty() or app.player_hud.is_active else "")
	if answer.ok and order != "close":
		_apply(answer.body)
	elif not answer.ok and order != "close": # ao fechar, quem só assistia não manda no mundo: a tela dele fecha do mesmo jeito
		app.toasts.push(_why(answer))


# --- o resumo -----------------------------------------------------------------

func _build_done() -> void:
	var sum: Dictionary = view.summary
	_header("O que se passou", "Fechar", close)
	_say_label("%s\nDe %s a %s." % [String(view.endedText), date_text(app.day_cycle, float(sum.fromMs)), date_text(app.day_cycle, float(sum.toMs))])
	for seat in view.players:
		if seat.get("note") != null:
			_say_label(String(seat.note), Color("ffcf7a"))
	_say_label("Pessoas: de %s para %s. Casas com gente: de %s para %s." % [NumText.integer(int(sum.peopleBefore)), NumText.integer(int(sum.peopleAfter)),
		NumText.integer(int(sum.homesBefore)), NumText.integer(int(sum.homesAfter))])
	_chart = Chart.new()
	_chart.date_of = func(ms: float) -> String: return date_text(app.day_cycle, ms)
	_chart.show_points(sum.chart)
	_box.add_child(_chart)
	var scroll := ScrollContainer.new()
	scroll.custom_minimum_size.y = 240
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	_box.add_child(scroll)
	var list := VBoxContainer.new()
	list.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	scroll.add_child(list)
	fields["list"] = list
	if sum.sections.is_empty():
		_say_label("Nada de notável aconteceu.", Color("eef2f7"), list)
	for section in sum.sections:
		var shown: Array = section.entries
		var more := "" if int(section.count) <= shown.size() else " · aqui, %d dos que importam ou mais recentes" % shown.size()
		_say_label("%s: %s%s" % [String(section.label), NumText.integer(int(section.count)), more], Color("ffe9a6"), list)
		for entry in shown:
			var link := Button.new()
			link.alignment = HORIZONTAL_ALIGNMENT_LEFT
			link.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
			link.text = "%s%s · %s" % ["★ " if bool(entry.mine) else "", String(entry.text), date_text(app.day_cycle, float(entry.atMs))]
			link.tooltip_text = "Ir ver"
			link.disabled = entry.get("npcId") == null and entry.get("cityId") == null and entry.get("x") == null
			link.pressed.connect(func(): go_see(entry))
			list.add_child(link)
	if view.get("returnMs") != null and app.clock_panel.can_control and app.multiverse != null and app.multiverse.offered:
		_button("return", "Voltar para antes do avanço", go_back).tooltip_text = "O que se passou fica guardado em outra linha do tempo"


## O caminho para ver: o lugar da obra, a pessoa ou a cidade. O resumo encolhe para uma linha no alto, com o caminho de volta.
func go_see(entry: Dictionary) -> void:
	_fold()
	if entry.get("cityId") != null:
		await app.enter_scope("City", String(entry.cityId))
	if entry.get("x") != null:
		app.focus_point(Grid.to_world(Vector2i(int(entry.x), int(entry.y))))
	elif entry.get("npcId") != null:
		await app.select_npc(int(entry.npcId))
		app.follow_selected()


func _fold() -> void:
	for child in _box.get_children():
		_box.remove_child(child)
		child.queue_free()
	fields = {}
	var row := HBoxContainer.new()
	_box.add_child(row)
	_button("unfold", "Voltar ao resumo", func():
		_built = ""
		_show("done"), row)
	_button("close", "Fechar", close, row)
	_place(true)
	app.modal.set_open(self, false)


func go_back() -> void:
	var at := int(view.returnMs)
	var mine := _seat()
	close()
	await app.multiverse.travel({"kind": "jump", "title": "Voltando", "atMs": at, "asPlayer": false})
	if not mine.is_empty() and not app.player_hud.is_active: # naquele instante o corpo ainda era de quem jogava
		await app.incarnate(int(mine.npcId))


# --- peças --------------------------------------------------------------------

func _header(title: String, button: String, action: Callable) -> void:
	if title == "":
		return
	var row := HBoxContainer.new()
	_box.add_child(row)
	var label := Label.new()
	label.text = title
	label.add_theme_font_size_override("font_size", 20)
	label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	row.add_child(label)
	if button != "":
		_button("close", button, action, row)


func _button(key: String, text: String, action: Callable, into: Node = null) -> Button:
	var button := Button.new()
	button.text = text
	button.pressed.connect(action)
	(into if into != null else _box).add_child(button)
	fields[key] = button
	return button


func _row(text: String, control: Control) -> void:
	var row := HBoxContainer.new()
	var label := Label.new()
	label.text = text
	row.add_child(label)
	control.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	row.add_child(control)
	_box.add_child(row)


func _say_label(text: String, color := Color("eef2f7"), into: Node = null) -> Label:
	var label := Label.new()
	label.text = text
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.custom_minimum_size.x = BAR_WIDTH - 40.0
	label.add_theme_color_override("font_color", color)
	(into if into != null else _box).add_child(label)
	return label


func _choice(list: OptionButton, text: String, what: Dictionary, off := "", tip := "") -> void:
	list.add_item(text)
	var index := list.item_count - 1
	list.set_item_metadata(index, what)
	list.set_item_disabled(index, off != "")
	list.set_item_tooltip(index, off if off != "" else tip)
