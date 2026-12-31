extends "res://Scenes/multiverse/time_screen.gd"
## #1167: o destino escolhido por quem se concentra no próprio poder (ou no objeto que leva): a régua com só o que esse meio alcança, ou as
## linhas que o personagem conhece. Segurar abre a passagem; soltar desiste. Custo, risco e o tempo de cada etapa estão sempre à vista, e não
## há pergunta de confirmação: quem segura, vai.

signal began(trip: Dictionary, key: int) ## `key`: a tecla que segura (0 = o botão do mouse, como em `CrossingStage`)

const CrossingStage := preload("res://Scenes/multiverse/crossing_stage.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")

var means := {} ## {id, name, jump, cross}
var places: Array = [] ## as linhas conhecidas para onde o meio leva
var dated := true ## falso = ele ainda não sabe que dia é, e a régua não conta
var place := {}
var place_box: HFlowContainer
var _reached := false ## a régua já mostra só o alcance


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_STOP
	var dim := ColorRect.new()
	dim.color = Color(0.015, 0.02, 0.05, 0.62)
	dim.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	add_child(dim)
	var box := Kit.screen(self, minf(1060.0, get_viewport_rect().size.x - 120.0))
	Kit.title(String(means.name), 28, box, Kit.GOLD)
	heading = Kit.title("", 16, box, Kit.SOFT)
	var here: Dictionary = data.current()
	# #1463: o meio que só volta no tempo também leva de volta para casa, e só para lá: quem diz se pode é o motor
	places = places.filter(func(line): return not bool(line.isCurrent) and (means.cross or bool(line.isHome)))
	if means.jump and (means.cross or not places.is_empty()):
		var top := Kit.row(box)
		top.alignment = BoxContainer.ALIGNMENT_CENTER
		for i in 2:
			tabs.append(Kit.button(["Voltar no tempo", "Ir a uma linha que conhece" if means.cross else "Voltar para casa"][i], top, show_tab.bind(i)))
	time_box = VBoxContainer.new()
	box.add_child(time_box)
	ruler = Ruler.new()
	ruler.picked.connect(func(_ms): if time_box.visible: _ask_preview())
	time_box.add_child(ruler)
	place_box = HFlowContainer.new()
	place_box.alignment = FlowContainer.ALIGNMENT_CENTER
	place_box.add_theme_constant_override("h_separation", 12)
	box.add_child(place_box)
	var cards := Kit.row(box, 18)
	instant_box = _card(cards)
	passage_box = _card(cards)
	var buttons := Kit.row(box)
	buttons.alignment = BoxContainer.ALIGNMENT_CENTER
	Kit.button("Ainda não (%s)" % ("B" if PlayPrefs.on_pad else "Esc"), buttons, close)
	go_button = Kit.button("Segure para abrir a passagem (%s)" % ("A" if PlayPrefs.on_pad else "Enter"), buttons, func(): pass)
	go_button.add_theme_color_override("font_color", Kit.GOLD)
	go_button.button_down.connect(func(): hold(CrossingStage.pressing()))
	for line in places:
		Kit.button(("Para casa: %s" if bool(line.isHome) else "%s") % String(line.name), place_box, _pick_place.bind(line))
	heading.text = "Você está em %s. A história já vivida não muda: voltar abre uma linha nova, e esta espera por você." % String(here.get("name", "seu mundo"))
	_show_ruler(-1)
	Kit.fade_in(self)
	show_tab(0 if means.jump else 1)


func show_tab(index: int) -> void:
	for i in tabs.size():
		tabs[i].add_theme_color_override("font_color", Kit.GOLD if i == index else Kit.SOFT)
	time_box.visible = index == 0
	place_box.visible = index == 1
	preview = {}
	if index == 0:
		_nothing("Ainda não há um dia gravado que este meio alcance." if ruler.instants.is_empty() else "")
		if not ruler.instants.is_empty():
			_ask_preview()
	elif places.is_empty():
		_nothing("%s ainda não conhece outra linha." % traveler)
	else:
		_pick_place(place if not place.is_empty() else places[0])
	_focus()


func _nothing(why: String) -> void:
	_asks += 1
	_clear(instant_box)
	_clear(passage_box)
	go_button.disabled = true
	if why != "":
		Kit.text(why, instant_box, 17, Color.WHITE)


func _focus() -> void:
	if time_box.visible:
		ruler.grab_focus()
	elif place_box.get_child_count() > 0:
		place_box.get_child(maxi(places.find(place), 0)).grab_focus()


## Só o que o meio alcança (`reach_ms` < 0 = ainda não se sabe, ou não tem limite).
func _show_ruler(reach_ms: int) -> void:
	var line: Dictionary = data.timeline
	var now := int(line.nowMs)
	var inside := func(entry): return reach_ms < 0 or now - int(entry.atMs) <= reach_ms
	ruler.dated = dated
	ruler.show_line(line.instants.filter(inside).map(func(i): return i.atMs), line.facts.filter(inside), [], now, calendar)


func _pick_place(line: Dictionary) -> void:
	place = line
	for i in places.size():
		(place_box.get_child(i) as Button).add_theme_color_override("font_color", Kit.GOLD if places[i] == line else Kit.SOFT)
	_ask_preview()


func _ask_preview() -> void:
	_asks += 1
	var mine := _asks
	preview = {}
	go_button.disabled = true
	_fill_instant()
	await get_tree().create_timer(SETTLE_S).timeout
	if mine != _asks or not is_inside_tree():
		return
	var request: Callable = data.preview_instant.bind(ruler.at_ms(), player_id, String(means.id)) if time_box.visible else data.preview_universe.bind(String(place.id), player_id, String(means.id))
	var response: Dictionary = await request.call()
	if mine != _asks or not is_inside_tree():
		return
	if not response.ok:
		_clear(passage_box)
		Kit.text(data.refusal(response), passage_box, 16, Kit.ERROR)
		return
	preview = response.body
	var passage: Variant = preview.get("passage")
	if not _reached and time_box.visible and passage is Dictionary and passage.get("reachMs") != null: # o alcance é do motor e vem com a primeira prévia
		_reached = true
		_show_ruler(int(passage.reachMs))
		if ruler.instants.is_empty():
			_nothing("Não há um dia gravado que este meio alcance.")
		return # a régua nova já pediu a prévia do dia que escolheu
	_fill_instant()
	_clear(passage_box) # senão a frase do destino anterior fica em cima da deste
	_fill_risk(passage)
	if place_box.visible and not go_button.disabled and get_viewport().gui_get_focus_owner() is Button:
		go_button.grab_focus() # escolhida a linha, Enter já segura


func _fill_instant() -> void:
	_clear(instant_box)
	if time_box.visible:
		var at := ruler.at_ms()
		Kit.text("Há %s" % Words.span(ruler.now_ms - at, calendar), instant_box, 21, Color.WHITE)
		if ruler.dated:
			Kit.text(Words.upper(Words.date(at, calendar)), instant_box, 15)
		var gone: Array = (preview.get("gone", []) as Array).filter(func(p): return bool(p.get("known", false)))
		if not gone.is_empty():
			Kit.text("Ainda estava com vida:" if gone.size() == 1 else "Ainda estavam com vida:", instant_box, 15, Kit.GOLD)
			Kit.text(Words.people(gone, gone.size()), instant_box, 16, Color.WHITE)
		return
	Kit.text(String(place.name), instant_box, 21, Color.WHITE)
	if bool(place.isHome):
		Kit.text("A linha de onde %s saiu." % traveler, instant_box, 15)
	if preview.get("diedIn") != null:
		Kit.text(Words.other_self(traveler, String(preview.diedIn)), instant_box, 15, Kit.GOLD)
	for memory in (place.memories as Array).slice(0, 3):
		Kit.text("Há %s: %s" % [Words.span(int(memory.agoMs), calendar), String(memory.text)], instant_box, 15)


func as_player() -> bool:
	return true


func _fill_risk(passage: Variant) -> void:
	super(passage)
	if passage is Dictionary and not (passage.get("steps", []) as Array).is_empty() and can_pay(passage):
		for line in Words.stages(passage.steps):
			Kit.text(line, passage_box, 15)


## Começa a segurar: a tela sai da frente e o corpo se prepara no mundo.
func hold(key: int) -> void:
	if go_button.disabled or preview.is_empty():
		return
	var trip := {"kind": "jump", "atMs": int(preview.atMs), "title": "Voltando no tempo"} if time_box.visible else {"kind": "enter", "universeId": String(place.id),
		"title": "Voltando para casa" if bool(place.isHome) else "Indo para %s" % String(place.name)}
	trip.merge({"asPlayer": true, "powerId": String(means.id), "passage": preview.passage})
	began.emit(trip, key)


func _unhandled_input(event: InputEvent) -> void:
	if not is_visible_in_tree() or not event is InputEventKey:
		return
	if event.is_action_pressed("ui_cancel"):
		close()
	elif event.pressed and not event.echo and (event.keycode in [KEY_ENTER, KEY_KP_ENTER] or PlayPrefs.is_key(event, "power")):
		hold(event.keycode)
	get_viewport().set_input_as_handled()
