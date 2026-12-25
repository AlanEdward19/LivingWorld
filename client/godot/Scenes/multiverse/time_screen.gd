extends Control
## #695: a tela da viagem no tempo: a régua com os fatos marcantes, o que se acha no instante escolhido, o custo e o risco, e a confirmação.
## Só mostra e pede: quem atravessa é o `multiverse_gate.gd`.

signal closed()
signal travel_asked(trip: Dictionary) ## {kind: jump|enter, atMs, name, universeId, asPlayer, title, onFoot: abre na rua e atravessa-se andando}

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const Ruler := preload("res://Scenes/multiverse/timeline_ruler.gd")
const RiskBar := preload("res://Scenes/multiverse/risk_bar.gd")
const LinesPanel := preload("res://Scenes/multiverse/lines_panel.gd")
const IncursionPanel := preload("res://Scenes/multiverse/incursion_panel.gd")
const SETTLE_S := 0.18 ## a prévia espera a mão parar na régua

var data ## MultiverseData já lido
var calendar := {}
var player_id := "" ## vazio = ninguém conduzido: só a câmera vai
var traveler := ""
var creator := false ## tem o token de quem criou o mundo
var ruler: Ruler
var time_box: VBoxContainer ## a aba da régua
var lines: LinesPanel ## a aba das linhas
var incursion: IncursionPanel ## a aba da colisão (null = o servidor não conhece colisões)
var tabs: Array[Button] = []
var heading: Label
var instant_box: VBoxContainer
var passage_box: VBoxContainer
var go_button: Button
var home_button: Button
var own_means: CheckButton ## ir com o próprio poder (paga e arrisca) em vez de por ordem de quem criou o mundo
var confirm_panel: Control
var confirm_yes: Button
var confirm_walk: Button ## só para quem tem corpo: a passagem se abre na rua
var line_name: LineEdit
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
	var top := Kit.row(box, 12)
	top.alignment = BoxContainer.ALIGNMENT_CENTER
	for i in (3 if data.collides else 2):
		tabs.append(Kit.button(["Viajar no tempo", "As linhas do tempo", "Colisão"][i], top, show_tab.bind(i)))
		tabs[i].add_theme_font_size_override("font_size", 24)
	heading = Kit.title("", 16, box, Kit.SOFT)
	time_box = VBoxContainer.new()
	time_box.add_theme_constant_override("separation", 14)
	box.add_child(time_box)
	ruler = Ruler.new()
	ruler.picked.connect(func(_ms): _ask_preview())
	time_box.add_child(ruler)
	var cards := Kit.row(time_box, 18)
	instant_box = _card(cards)
	passage_box = _card(cards)
	lines = LinesPanel.new()
	lines.data = data
	lines.calendar = calendar
	lines.creator = creator
	lines.player_id = player_id
	lines.enter_asked.connect(_ask_enter)
	lines.delete_asked.connect(_ask_delete)
	box.add_child(lines)
	if data.collides:
		incursion = IncursionPanel.new()
		incursion.data = data
		incursion.calendar = calendar
		incursion.creator = creator
		incursion.has_body = player_id != ""
		incursion.start_asked.connect(_ask_start)
		incursion.mend_asked.connect(_ask_mend)
		box.add_child(incursion)
	var buttons := Kit.row(box)
	buttons.alignment = BoxContainer.ALIGNMENT_CENTER
	Kit.button("Fechar (Esc)", buttons, close)
	home_button = Kit.button("", buttons, func(): _ask_enter(_home))
	go_button = Kit.button("Voltar para este dia", buttons, _ask_jump)
	go_button.add_theme_color_override("font_color", Kit.GOLD)
	_build_confirm()
	_show_line()
	Kit.fade_in(self)
	show_tab(2 if not data.collision().is_empty() else 0)


## 0 = a régua; 1 = as linhas; 2 = a colisão (a primeira que se vê quando há uma em curso).
func show_tab(index: int) -> void:
	for i in tabs.size():
		tabs[i].add_theme_color_override("font_color", Kit.GOLD if i == index else Kit.SOFT)
	time_box.visible = index == 0
	go_button.visible = index == 0
	lines.visible = index == 1
	if incursion != null:
		incursion.visible = index == 2
	if index == 1:
		lines.tree._keep_in_view.call_deferred()
	_focus()


func _focus() -> void:
	(ruler if time_box.visible else lines.tree if lines.visible else tabs[2]).grab_focus()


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
	Kit.text(Words.upper(Words.date(at, calendar)), instant_box, 21, Color.WHITE)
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


## O corpo tem com que atravessar e nada o impede?
const NO_BODY := "O mundo não achou o corpo de quem você conduz." ## morreu, ou outra pessoa o assumiu: a prévia vem sem custo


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
	if preview.get("full") != null:
		_refuse(data.refusal({"status": 409, "body": {"error": preview.full}}) + " Veja em \"As linhas do tempo\".")
		return
	if player_id == "":
		Kit.text("Ninguém viaja: é a sua câmera que vai. Sem custo e sem risco.", passage_box, 16, Color.WHITE)
		if not creator:
			_refuse("Só quem criou o mundo muda de linha sem entrar em alguém.")
		return
	if not as_player():
		Kit.text("%s vai com o corpo de hoje: idade, lembranças, dinheiro e o que leva nas mãos." % traveler, passage_box, 16, Color.WHITE)
		Kit.text("Você criou este mundo: a passagem se abre sem custo e sem risco.", passage_box, 16, Kit.OK)
		return
	if passage == null:
		_refuse(NO_BODY)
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


## Ir para uma linha que já existe: a de casa, ou a escolhida na árvore.
func _ask_enter(goal: Dictionary) -> void:
	if goal.get("ended") != null:
		_tell("A passagem não se abre", "%s acabou: não há para onde ir." % String(goal.name))
		return
	var id := String(goal.id)
	var response: Dictionary = await data.preview_universe(id, player_id)
	if not is_inside_tree():
		return
	var passage: Variant = response.body.get("passage") if response.ok else null
	var pays := player_id != "" and (not creator or can_pay(passage))
	if pays and not can_pay(passage):
		_tell("A passagem não se abre", String(passage.refusal) if passage is Dictionary else (NO_BODY if response.ok else data.refusal(response)))
		return
	var home := id == String(_home.get("id", ""))
	var behind := int(goal.nowMs) - int(goal.simulatedToMs)
	var detail := "Esta linha fica guardada e você pode voltar a ela."
	if behind >= int(calendar.hours) * 3600000:
		detail += "\n" + ("Você esteve fora %s: o mundo vive esse tempo antes de você chegar." if home else "Faz %s que ninguém visita: o mundo de lá vive esse tempo antes de você chegar.") % Words.span(behind, calendar)
	_ask({"kind": "enter", "universeId": id, "asPlayer": pays, "title": "Voltando para casa" if home else "Indo para %s" % String(goal.name)},
		("Voltar para %s?" if home else "Ir para %s?") % String(goal.name), detail, passage if pays else null)


func _ask_delete(goal: Dictionary) -> void:
	var pinned := Words.only_pinned(goal)
	_ask({"kind": "delete", "universeId": String(goal.id), "pinned": pinned}, "Apagar %s?" % String(goal.name),
		("Ela foi marcada para ficar. " if pinned else "") + "Tudo o que foi vivido só nessa linha se perde, e não há como desfazer. As outras linhas não mudam.", null)


func _delete(id: String, pinned: bool) -> void:
	confirm_yes.disabled = true
	var why: String = await data.remove(id, pinned)
	if not is_inside_tree():
		return
	if why != "":
		_tell("A linha não foi apagada", why)
	elif await data.load_all() and is_inside_tree():
		close_confirm()
		_show_line()
		lines.refresh()


func _ask_start(goal: Dictionary) -> void:
	if goal.is_empty():
		_ask({"kind": "tear"}, "Rasgar a fronteira?", "%s usa o que tem para trazer outro universo para cima deste. Quem se fere e o que se gasta é seu." % traveler, null)
	else:
		_ask({"kind": "collide", "universeId": String(goal.id)}, "Fazer %s colidir com este mundo?" % String(goal.name),
			"Casas caem, gente se fere e, sem ninguém para impedir, um dos dois pode acabar para sempre.", null)


func _ask_mend(by_order: bool) -> void:
	_ask({"kind": "close" if by_order else "mend"}, "Fechar a fenda de vez?" if by_order else "Remendar a fenda?",
		"A força da colisão acaba já. O que já caiu continua caído." if by_order else "%s usa o poder ou o remédio que tem, no ponto em que os dois se tocam." % traveler, null)


## Manda o pedido da colisão e relê o que o motor diz dela.
func _collide() -> void:
	confirm_yes.disabled = true
	var kind := String(_trip.kind)
	var why := ""
	if kind in ["collide", "tear"]:
		why = await data.start_incursion(String(_trip.get("universeId", "")), player_id)
	else:
		why = await data.mend_incursion(String(data.collision().get("id", "")), player_id if kind == "mend" else "")
	if not is_inside_tree():
		return
	await data.load_incursions()
	if not is_inside_tree():
		return
	incursion.refresh()
	if why != "":
		_tell("Não deu certo", why)
	else:
		close_confirm()


func _build_confirm() -> void:
	confirm_panel = Control.new()
	confirm_panel.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	confirm_panel.visible = false
	add_child(confirm_panel)


func _ask(trip: Dictionary, question: String, detail: String, passage: Variant) -> void:
	_trip = trip
	var box := _dialog(question, detail)
	if passage is Dictionary:
		var bar := RiskBar.new()
		bar.show_chances(passage)
		box.add_child(bar)
		for line in Words.price(passage):
			Kit.text(line, box, 15)
	line_name = null
	if trip.kind == "jump":
		line_name = LineEdit.new()
		line_name.placeholder_text = "Nome da linha nova (se quiser)"
		line_name.max_length = 40
		box.add_child(line_name)
	var buttons := Kit.row(box)
	buttons.alignment = BoxContainer.ALIGNMENT_CENTER
	Kit.button("Ainda não", buttons, close_confirm)
	confirm_walk = null
	if trip.kind == "delete":
		confirm_yes = Kit.button("Apagar para sempre", buttons, func(): _delete(String(trip.universeId), bool(trip.pinned)))
		confirm_yes.add_theme_color_override("font_color", Kit.ERROR)
		return
	if String(trip.kind) in ["collide", "tear", "mend", "close"]:
		confirm_yes = Kit.button({"collide": "Fazer colidir", "tear": "Rasgar", "mend": "Remendar", "close": "Fechar a fenda"}[trip.kind], buttons, _collide)
		confirm_yes.add_theme_color_override("font_color", Kit.ERROR if trip.kind in ["collide", "tear"] else Kit.GOLD)
		return
	if player_id != "":
		confirm_walk = Kit.button("Abrir à minha frente", buttons, _go.bind(true))
		confirm_walk.tooltip_text = "A passagem se abre na rua e você atravessa andando"
	confirm_yes = Kit.button("Abrir a passagem", buttons, _go.bind(false))
	confirm_yes.add_theme_color_override("font_color", Kit.GOLD)
	confirm_yes.grab_focus()


func _go(on_foot: bool) -> void:
	_trip["onFoot"] = on_foot
	if line_name != null:
		_trip["name"] = line_name.text.strip_edges()
	travel_asked.emit(_trip)


func _tell(title: String, why: String) -> void:
	var box := _dialog(title, why)
	Kit.button("Entendi", box, close_confirm).grab_focus()


func _dialog(title: String, detail: String) -> VBoxContainer:
	_clear(confirm_panel)
	var dim := ColorRect.new()
	dim.color = Color(0, 0, 0, 0.55)
	dim.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	confirm_panel.add_child(dim)
	var box := Kit.screen(confirm_panel, 600)
	Kit.title(title, 24, box)
	Kit.title(detail, 16, box, Kit.SOFT)
	confirm_panel.visible = true
	Kit.fade_in(confirm_panel)
	return box


func close_confirm() -> void:
	confirm_panel.visible = false
	_focus()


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
	elif event is InputEventKey and event.pressed and event.keycode in [KEY_ENTER, KEY_KP_ENTER] and not confirm_panel.visible and time_box.visible:
		_ask_jump()
	elif not event is InputEventKey:
		return
	get_viewport().set_input_as_handled() # com a tela aberta nenhuma tecla é do jogo
