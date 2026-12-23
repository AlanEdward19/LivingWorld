extends Control
## #695: a tela da viagem no tempo: a régua com os fatos marcantes, o que se acha no instante escolhido, o custo e o risco, e a confirmação.
## Só mostra e pede: quem atravessa é o `multiverse_gate.gd`.

signal closed()
signal travel_asked(trip: Dictionary) ## {kind: jump|enter, atMs, universeId, asPlayer, title}

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const Ruler := preload("res://Scenes/multiverse/timeline_ruler.gd")
const RiskBar := preload("res://Scenes/multiverse/risk_bar.gd")
const SETTLE_S := 0.18 ## a prévia espera a mão parar na régua

var data ## MultiverseData já lido
var calendar := {}
var player_id := "" ## vazio = ninguém conduzido: só a câmera vai
var traveler := ""
var creator := false ## tem o token de quem criou o mundo
var ruler: Ruler
var heading: Label
var instant_box: VBoxContainer
var passage_box: VBoxContainer
var go_button: Button
var home_button: Button
var own_means: CheckButton ## ir com o próprio poder (paga e arrisca) em vez de por ordem de quem criou o mundo
var confirm_panel: Control
var confirm_yes: Button
var preview := {} ## a prévia do instante escolhido ({} = ainda não chegou)
var _asks := 0
var _trip := {}
var _home := {}


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_STOP
	var dim := ColorRect.new()
	dim.color = Color(0.015, 0.02, 0.05, 0.82)
	dim.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	add_child(dim)
	var box := Kit.screen(self, minf(1160.0, get_viewport_rect().size.x - 120.0))
	Kit.title("Viajar no tempo", 34, box, Kit.GOLD)
	heading = Kit.title("", 16, box, Kit.SOFT)
	ruler = Ruler.new()
	ruler.picked.connect(func(_ms): _ask_preview())
	box.add_child(ruler)
	var cards := Kit.row(box, 18)
	instant_box = _card(cards)
	passage_box = _card(cards)
	var buttons := Kit.row(box)
	buttons.alignment = BoxContainer.ALIGNMENT_CENTER
	Kit.button("Fechar (Esc)", buttons, close)
	home_button = Kit.button("", buttons, _ask_home)
	go_button = Kit.button("Voltar para este dia", buttons, _ask_jump)
	go_button.add_theme_color_override("font_color", Kit.GOLD)
	_build_confirm()
	_show_line()
	Kit.fade_in(self)
	ruler.grab_focus()


func _card(parent: Control) -> VBoxContainer:
	var frame := PanelContainer.new()
	frame.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	frame.custom_minimum_size.y = 230
	parent.add_child(frame)
	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", 6)
	frame.add_child(box)
	return box


func _show_line() -> void:
	var line: Dictionary = data.timeline
	var here: Dictionary = data.current()
	heading.text = "%s · hoje é %s\nA história já vivida não muda: voltar abre uma linha nova, e esta espera por você." % [line.name, Words.date(int(line.nowMs), calendar)]
	var branches: Array = line.branches.map(func(b): return {"atMs": b.atMs, "name": data.universe(String(b.universeId)).get("name", "")})
	ruler.show_line(line.instants.map(func(i): return i.atMs), line.facts, branches, int(line.nowMs), calendar)
	_home = data.root() if player_id == "" and not here.is_empty() and here.get("parentId") != null else {}
	home_button.visible = false
	_show_home()
	if ruler.instants.is_empty():
		go_button.disabled = true
		Kit.text("Ainda não há um dia gravado nesta linha. Deixe o mundo viver um dia e volte aqui.", instant_box, 17, Color.WHITE)


func _show_home() -> void:
	home_button.visible = not _home.is_empty()
	if not _home.is_empty():
		home_button.text = "◀ Voltar para casa (%s)" % String(_home.name)


func _ask_preview() -> void:
	_asks += 1
	var mine := _asks
	preview = {}
	go_button.disabled = true
	_fill_instant()
	await get_tree().create_timer(SETTLE_S).timeout
	if mine != _asks:
		return
	var response: Dictionary = await data.preview_instant(ruler.at_ms(), player_id)
	if mine != _asks or not is_inside_tree():
		return
	if not response.ok:
		_clear(passage_box)
		Kit.text(data.refusal(response), passage_box, 16, Kit.ERROR)
		return
	preview = response.body
	if preview.get("homeId") != null:
		_home = data.universe(String(preview.homeId))
		_show_home()
	_fill_instant()
	_fill_passage()


func _clear(box: Control) -> void:
	for child in box.get_children():
		box.remove_child(child)
		child.queue_free()


func _fill_instant() -> void:
	var at := ruler.at_ms()
	_clear(instant_box)
	Kit.text(_upper(Words.date(at, calendar)), instant_box, 21, Color.WHITE)
	Kit.text("Há %s" % Words.span(ruler.now_ms - at, calendar), instant_box, 15)
	if preview.is_empty():
		Kit.text("Olhando para aquele dia…", instant_box, 15)
		return
	Kit.text("Viviam %s (hoje são %s)." % [Words.plural(int(preview.population), "pessoa", "pessoas"), int(preview.populationNow)], instant_box, 16, Color.WHITE)
	if int(preview.goneCount) > 0:
		Kit.text("Ainda estava com vida:" if int(preview.goneCount) == 1 else "Ainda estavam com vida:", instant_box, 15, Kit.GOLD)
		Kit.text(Words.people(preview.gone, int(preview.goneCount)), instant_box, 16, Color.WHITE)
	if int(preview.notBornCount) > 0:
		Kit.text("Ainda não havia nascido:" if int(preview.notBornCount) == 1 else "Ainda não haviam nascido:", instant_box, 15, Kit.GOLD)
		Kit.text(Words.people(preview.notBorn, int(preview.notBornCount)), instant_box, 16, Color.WHITE)
	if int(preview.goneCount) == 0 and int(preview.notBornCount) == 0:
		Kit.text("As mesmas pessoas de hoje.", instant_box, 15)


static func _upper(text: String) -> String:
	return text[0].to_upper() + text.substr(1)


## O corpo tem com que atravessar e nada o impede?
static func can_pay(passage: Variant) -> bool:
	return passage is Dictionary and String(passage.means) != "none" and passage.get("refusal") == null


func as_player() -> bool:
	return player_id != "" and (not creator or (own_means != null and is_instance_valid(own_means) and own_means.button_pressed))


func _fill_passage() -> void:
	_clear(passage_box)
	own_means = null
	var passage: Variant = preview.get("passage")
	Kit.text("A passagem", passage_box, 21, Color.WHITE)
	if creator and can_pay(passage):
		own_means = CheckButton.new()
		own_means.text = "Ir com %s" % _means(passage)
		own_means.tooltip_text = "Desligado, você vai como quem criou este mundo: sem custo e sem risco"
		own_means.button_pressed = true
		own_means.toggled.connect(func(_on): _fill_risk(passage))
		passage_box.add_child(own_means)
	_fill_risk(passage)


func _fill_risk(passage: Variant) -> void:
	for child in passage_box.get_children().slice(2 if own_means != null else 1):
		passage_box.remove_child(child)
		child.queue_free()
	go_button.disabled = false
	if player_id == "":
		Kit.text("Ninguém viaja: é a sua câmera que vai. Sem custo e sem risco.", passage_box, 16, Color.WHITE)
		if not creator:
			_refuse("Só quem criou o mundo muda de linha sem entrar em alguém.")
		return
	if not as_player():
		Kit.text("%s vai com o corpo de hoje: idade, lembranças, dinheiro e o que leva nas mãos." % traveler, passage_box, 16, Color.WHITE)
		Kit.text("Você criou este mundo: a passagem se abre sem custo e sem risco.", passage_box, 16, Kit.OK)
		return
	if own_means == null and String(passage.means) != "none":
		Kit.text("%s vai com %s." % [traveler, _means(passage)], passage_box, 16, Color.WHITE)
	if passage.get("refusal") != null:
		_refuse(String(passage.refusal))
		return
	var bar := RiskBar.new()
	bar.show_chances(passage)
	passage_box.add_child(bar)
	for line in Words.price(passage):
		Kit.text(line, passage_box, 15)


func _means(passage: Dictionary) -> String:
	var name := String(passage.name) if passage.get("name") != null else ""
	if String(passage.means) == "object":
		return "o objeto que leva nas mãos" + (" (%s)" % name if name != "" else "")
	name = Words.power_name(name)
	return "o próprio poder" + (" (%s)" % name if name != "" else "")


func _refuse(why: String) -> void:
	Kit.text(why, passage_box, 16, Kit.ERROR)
	go_button.disabled = true


func _ask_jump() -> void:
	if preview.is_empty() or go_button.disabled:
		return
	var at := int(preview.atMs)
	_ask({"kind": "jump", "atMs": at, "asPlayer": as_player(), "title": "Voltando ao %s" % Words.date(at, calendar)},
		"Voltar %s, para o %s?" % [Words.span(ruler.now_ms - at, calendar), Words.date(at, calendar)],
		"Nasce uma linha nova a partir daquele dia. O que você mudar lá só vale lá.", preview.get("passage") if as_player() else null)


func _ask_home() -> void:
	var id := String(_home.id)
	var response: Dictionary = await data.preview_universe(id, player_id)
	if not is_inside_tree():
		return
	var passage: Variant = response.body.get("passage") if response.ok else null
	var pays := player_id != "" and (not creator or can_pay(passage))
	if pays and not can_pay(passage):
		_clear(passage_box)
		Kit.text(String(passage.refusal) if passage is Dictionary else data.refusal(response), passage_box, 16, Kit.ERROR)
		return
	var behind := int(_home.nowMs) - int(_home.simulatedToMs)
	_ask({"kind": "enter", "universeId": id, "asPlayer": pays, "title": "Voltando para casa"}, "Voltar para %s?" % String(_home.name),
		"Esta linha fica guardada e você pode voltar a ela." + ("\nVocê esteve fora %s: o mundo vive esse tempo antes de você chegar." % Words.span(behind, calendar) if behind >= int(calendar.hours) * 3600000 else ""),
		passage if pays else null)


func _build_confirm() -> void:
	confirm_panel = Control.new()
	confirm_panel.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	confirm_panel.visible = false
	add_child(confirm_panel)


func _ask(trip: Dictionary, question: String, detail: String, passage: Variant) -> void:
	_trip = trip
	_clear(confirm_panel)
	var dim := ColorRect.new()
	dim.color = Color(0, 0, 0, 0.55)
	dim.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	confirm_panel.add_child(dim)
	var box := Kit.screen(confirm_panel, 560)
	Kit.title(question, 24, box)
	Kit.title(detail, 16, box, Kit.SOFT)
	if passage is Dictionary:
		var bar := RiskBar.new()
		bar.show_chances(passage)
		box.add_child(bar)
		for line in Words.price(passage):
			Kit.text(line, box, 15)
	var buttons := Kit.row(box)
	buttons.alignment = BoxContainer.ALIGNMENT_CENTER
	Kit.button("Ainda não", buttons, close_confirm)
	confirm_yes = Kit.button("Abrir a passagem", buttons, func(): travel_asked.emit(_trip))
	confirm_yes.add_theme_color_override("font_color", Kit.GOLD)
	confirm_panel.visible = true
	Kit.fade_in(confirm_panel)
	confirm_yes.grab_focus()


func close_confirm() -> void:
	confirm_panel.visible = false
	ruler.grab_focus()


func close() -> void:
	closed.emit()


func _unhandled_input(event: InputEvent) -> void:
	if not is_visible_in_tree():
		return
	if event.is_action_pressed("ui_cancel"):
		if confirm_panel.visible:
			close_confirm()
		else:
			close()
	elif event is InputEventKey and event.pressed and event.keycode in [KEY_ENTER, KEY_KP_ENTER] and not confirm_panel.visible:
		_ask_jump()
	elif not event is InputEventKey:
		return
	get_viewport().set_input_as_handled() # com a tela aberta nenhuma tecla é do jogo
