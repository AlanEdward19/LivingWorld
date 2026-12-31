extends "res://Scenes/multiverse/time_screen.gd"
## #1167/#1453: a escolha de quem viaja pelo próprio poder (ou pelo objeto que leva), em três passos à vista: escolher quando, ver o risco e o preço, ir. A
## linha do tempo só tem o que esse meio alcança. Ir não acontece aqui: a tela sai da frente e o corpo se concentra no mundo (`crossing_stage.gd`).

signal began(trip: Dictionary)
signal guide_read()

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const CostIcon := preload("res://Scenes/multiverse/cost_icon.gd")
const STEPS := ["Escolha quando", "Veja o risco e o preço", "Vá"]
const GUIDE := ["Escolha um momento que você já viveu. O seu corpo volta para lá do jeito que está hoje.",
	"O presente fica guardado. O que você mudar lá não muda o que já aconteceu aqui.",
	"Toda viagem cansa e pode dar errado. Você vê o risco antes, e pode desistir no caminho."]
const MOST_SHORTCUTS := 6
const HOUR_MS := 3600000

var means := {} ## {id, name, jump, cross}
var places: Array = [] ## as versões do mundo que ele conhece e aonde o meio leva
var dated := true ## falso = ele ainda não sabe que dia é, e a linha do tempo não conta
var npc_id := -1
var guide := false ## a primeira vez: explica antes
var place := {} ## o lugar escolhido ({} = um momento desta história)
var page := -1 ## 0 escolher, 1 risco; −1 = ainda na explicação
var marks: Array[Label] = [] ## os três passos no alto
var guide_box: VBoxContainer
var when_box: VBoxContainer
var risk_box: VBoxContainer
var shortcut_box: HFlowContainer
var place_box: HFlowContainer
var what_box: VBoxContainer
var back_button: Button
var next_button: Button
var _reached := false ## a linha do tempo já mostra só o alcance


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_STOP
	var dim := ColorRect.new()
	dim.color = Color(0.015, 0.02, 0.05, 0.62)
	dim.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	add_child(dim)
	var box := Kit.screen(self, minf(980.0, get_viewport_rect().size.x - 120.0))
	box.add_theme_constant_override("separation", 12)
	var strip := Kit.row(box, 10)
	strip.alignment = BoxContainer.ALIGNMENT_CENTER
	for i in STEPS.size():
		var mark := Kit.title("%d  %s" % [i + 1, STEPS[i]], 18, strip)
		mark.autowrap_mode = TextServer.AUTOWRAP_OFF
		marks.append(mark)
		if i < STEPS.size() - 1:
			Kit.title("›", 18, strip, Color(1, 1, 1, 0.35)).autowrap_mode = TextServer.AUTOWRAP_OFF
	heading = Kit.title("", 21, box)
	guide_box = _page(box)
	for i in GUIDE.size():
		Kit.title(GUIDE[i], 19, guide_box, Color.WHITE)
	when_box = _page(box)
	time_box = when_box
	place_box = _choices(when_box)
	shortcut_box = _choices(when_box)
	ruler = Ruler.new()
	ruler.picked.connect(func(_ms): _pick_time())
	when_box.add_child(ruler)
	instant_box = VBoxContainer.new()
	instant_box.custom_minimum_size.y = 92
	when_box.add_child(instant_box)
	risk_box = _page(box)
	var cards := Kit.row(risk_box, 18)
	what_box = _card(cards)
	passage_box = _card(cards)
	var buttons := Kit.row(box)
	buttons.alignment = BoxContainer.ALIGNMENT_CENTER
	back_button = Kit.button("", buttons, back)
	next_button = Kit.button("", buttons, next)
	next_button.add_theme_color_override("font_color", Kit.GOLD)
	go_button = Kit.button("Ir (%s)" % ("A" if PlayPrefs.on_pad else "Enter"), buttons, go)
	go_button.add_theme_color_override("font_color", Kit.GOLD)
	# #1463: o meio que só volta no tempo também leva para casa, e só para lá: quem diz se pode é o motor
	places = places.filter(func(line): return not bool(line.isCurrent) and (bool(means.cross) or bool(line.isHome)))
	places.sort_custom(func(a, b): return bool(a.isHome) and not bool(b.isHome))
	for line in places:
		var way := Kit.button("Voltar ao presente" if bool(line.isHome) else "Ir para %s" % String(line.name), place_box, _pick_place.bind(line))
		if bool(line.isHome):
			way.add_theme_color_override("font_color", Kit.OK)
	place_box.visible = not places.is_empty()
	Kit.fade_in(self)
	if means.jump:
		_show_ruler(-1)
	else:
		ruler.visible = false
	if means.jump and not ruler.instants.is_empty():
		_pick_time()
	elif not places.is_empty():
		_pick_place(places[0])
	else:
		_nothing("Ainda não há para onde ir. Cada dia que você vive fica guardado: durma, volte aqui amanhã e escolha hoje." if means.jump else "%s ainda não conhece outro lugar no tempo." % traveler)
	show_page(-1 if guide else 0)


func _page(parent: Control) -> VBoxContainer:
	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", 12)
	parent.add_child(box)
	return box


func _choices(parent: Control) -> HFlowContainer:
	var box := HFlowContainer.new()
	box.alignment = FlowContainer.ALIGNMENT_CENTER
	box.add_theme_constant_override("h_separation", 10)
	box.add_theme_constant_override("v_separation", 8)
	parent.add_child(box)
	return box


func show_page(index: int) -> void:
	page = index
	guide_box.visible = page == -1
	when_box.visible = page == 0
	risk_box.visible = page == 1
	go_button.visible = page == 1
	next_button.visible = page < 1
	next_button.text = "Entendi" if page == -1 else "Ver o risco e o preço"
	back_button.text = ("Voltar (%s)" if page == 1 else "Fechar (%s)") % ("B" if PlayPrefs.on_pad else "Esc")
	for i in marks.size():
		marks[i].add_theme_color_override("font_color", Kit.GOLD if i == page else (Kit.OK if i < page else Color(1, 1, 1, 0.45)))
	_say_heading()
	_enable()
	_focus()


func _say_heading() -> void:
	match page:
		-1: heading.text = "Viajar no tempo"
		0: heading.text = "Para quando você quer ir?" if ruler.visible or not places.is_empty() else "Por enquanto só há um momento para onde voltar." if not ruler.instants.is_empty() else "Viajar no tempo"
		1: heading.text = _goal_text()


func _goal_text() -> String:
	if not place.is_empty():
		return "Voltar ao presente" if bool(place.isHome) else "Ir para %s" % String(place.name)
	return "Voltar ao tempo de %s" % Words.ago(ruler.now_ms - ruler.at_ms(), calendar)


func _enable() -> void:
	next_button.disabled = page == 0 and (preview.is_empty() or go_button.disabled)


func back() -> void:
	if page == 1:
		show_page(0)
	else:
		close()


func next() -> void:
	if page == -1:
		guide_read.emit()
		show_page(0)
	elif page == 0 and not next_button.disabled:
		show_page(1)
	elif page == 1:
		go()


func _nothing(why: String) -> void:
	_asks += 1
	_clear(instant_box)
	go_button.disabled = true
	ruler.visible = false
	Kit.title(why, 18, instant_box, Color.WHITE)
	_enable()


func _focus() -> void:
	if page == 1:
		(go_button if not go_button.disabled else back_button).grab_focus()
	elif page == -1:
		next_button.grab_focus()
	elif ruler.visible and place.is_empty():
		ruler.grab_focus()
	elif not place.is_empty():
		(place_box.get_child(maxi(places.find(place), 0)) as Button).grab_focus()
	elif next_button.disabled:
		back_button.grab_focus()
	else:
		next_button.grab_focus()


## Só o que o meio alcança (`reach_ms` < 0 = ainda não se sabe, ou não tem limite).
func _show_ruler(reach_ms: int) -> void:
	var line: Dictionary = data.timeline
	var now := int(line.nowMs)
	var inside := func(entry): return reach_ms < 0 or now - int(entry.atMs) <= reach_ms
	ruler.dated = dated
	ruler.show_line(line.instants.filter(inside).map(func(i): return i.atMs), line.facts.filter(inside), [], now, calendar)
	ruler.visible = ruler.instants.size() > 1
	_clear(shortcut_box)
	var ways := shortcuts(ruler.instants, ruler.facts, now, calendar, npc_id) if ruler.visible else []
	for way in ways:
		Kit.button(way.text, shortcut_box, func():
			ruler.select(way.index)
			_pick_time())
	shortcut_box.visible = not ways.is_empty()


## Os momentos que se escolhem com um toque: [{text, index}], sem dois para o mesmo dia.
static func shortcuts(instants: Array[int], facts: Array, now: int, calendar: Dictionary, me: int) -> Array:
	var day: int = int(calendar.hours) * HOUR_MS
	var month: int = day * int(calendar.days)
	var out: Array = []
	var add := func(text: String, index: int) -> void:
		if index >= 0 and out.size() < MOST_SHORTCUTS and not out.any(func(w): return w.index == index):
			out.append({"text": text, "index": index})
	for goal in [["Ontem", day, day / 2], ["Há uma semana", day * 7, day], ["Há um mês", month, day * 3], ["Há um ano", month * int(calendar.months), day * 15]]:
		var best := -1
		for i in instants.size():
			var off := absi(now - goal[1] - instants[i])
			if off <= goal[2] and (best < 0 or off < absi(now - goal[1] - instants[best])):
				best = i
		add.call(goal[0], best)
	var before := func(entry: Dictionary) -> int: return instants.bsearch(int(entry.atMs), true) - 1 # o último guardado antes dele: voltar é para poder mudá-lo
	for entry in facts:
		if String(entry.get("kind", "")) == "Birth" and not (entry.get("participants", []) as Array).is_empty() and int((entry.participants as Array).max()) == me:
			add.call("O dia em que você nasceu", before.call(entry))
	var heavy := facts.duplicate()
	heavy.sort_custom(func(a, b): return float(a.significance) > float(b.significance))
	for entry in heavy.slice(0, 2):
		add.call("Antes de: %s" % Words.short_fact(entry), before.call(entry))
	add.call("O mais longe que dá", 0)
	return out


func _pick_time() -> void:
	place = {}
	_mark_places()
	_ask_preview()


func _pick_place(line: Dictionary) -> void:
	place = line
	_mark_places()
	_ask_preview()


func _mark_places() -> void:
	for i in places.size():
		(place_box.get_child(i) as Button).add_theme_color_override("font_color", Kit.GOLD if places[i] == place else (Kit.OK if bool(places[i].isHome) else Kit.SOFT))


func _ask_preview() -> void:
	_asks += 1
	var mine := _asks
	preview = {}
	go_button.disabled = true
	_enable()
	_fill_instant()
	await get_tree().create_timer(SETTLE_S).timeout
	if mine != _asks or not is_inside_tree():
		return
	var request: Callable = data.preview_instant.bind(ruler.at_ms(), player_id, String(means.id)) if place.is_empty() else data.preview_universe.bind(String(place.id), player_id, String(means.id))
	var response: Dictionary = await request.call()
	if mine != _asks or not is_inside_tree():
		return
	if not response.ok:
		Kit.title(data.refusal(response), 16, instant_box, Kit.ERROR)
		return
	preview = response.body
	var passage: Variant = preview.get("passage")
	if not _reached and place.is_empty() and passage is Dictionary and passage.get("reachMs") != null: # o alcance é do motor e vem com a primeira prévia
		_reached = true
		var before := ruler.instants.size()
		var at := ruler.at_ms()
		_show_ruler(int(passage.reachMs))
		_say_heading()
		if ruler.instants.is_empty():
			_nothing("O seu poder ainda não alcança nenhum dia guardado.")
			return
		if ruler.instants.size() != before and ruler.at_ms() != at:
			return # a linha nova já pediu a prévia do dia que escolheu
	go_button.disabled = false
	_fill_risk(passage)
	_fill_instant()
	_enable()
	if page == 0 and not ruler.visible and place.is_empty():
		_focus()


func _fill_instant() -> void:
	_clear(instant_box)
	if place.is_empty():
		var at := ruler.at_ms()
		Kit.title(Words.upper(Words.ago(ruler.now_ms - at, calendar)), 24, instant_box)
		if dated:
			Kit.title("%s, %s" % [Words.upper(Words.date(at, calendar)), Words.hour(at, calendar)], 16, instant_box, Kit.SOFT)
		if ruler.instants.size() == 1:
			Kit.title("Cada dia que você vive fica guardado. Durma, e amanhã haverá mais um para escolher.", 16, instant_box, Kit.SOFT)
		var alive: Array = (preview.get("gone", []) as Array).filter(func(p): return bool(p.get("known", false)))
		if not alive.is_empty():
			Kit.title(("Ainda vive: %s" if alive.size() == 1 else "Ainda vivem: %s") % Words.people(alive, alive.size(), 3), 16, instant_box, Kit.GOLD)
	else:
		Kit.title("O presente, de onde você saiu" if bool(place.isHome) else String(place.name), 24, instant_box)
		for memory in (place.memories as Array).slice(0, 2):
			Kit.title("Há %s: %s" % [Words.span(int(memory.agoMs), calendar), String(memory.text)], 16, instant_box, Kit.SOFT)
	if preview.get("diedIn") != null:
		Kit.title(Words.other_self(traveler, String(preview.diedIn), preview.get("passage") is Dictionary and can_pay(preview.passage) and preview.get("full") == null), 16, instant_box, Kit.GOLD)
	var passage: Variant = preview.get("passage")
	if passage is Dictionary:
		if can_pay(passage) and preview.get("full") == null:
			Kit.title("%d%% de chance de dar certo" % roundi(float(passage.success) * 100.0), 17, instant_box, Kit.OK)
		else:
			Kit.title(_why(passage), 17, instant_box, Kit.ERROR)


func as_player() -> bool:
	return true


## Por que não dá agora, nas palavras do motor (que já dizem o que falta).
func _why(passage: Variant) -> String:
	if preview.get("full") != null:
		return data.refusal({"status": 409, "body": {"error": preview.full}})
	return data.refusal({"status": 409, "body": {"error": String(passage.refusal)}}) if passage is Dictionary and passage.get("refusal") != null else NO_BODY


func _fill_risk(passage: Variant) -> void:
	_clear(what_box)
	_clear(passage_box)
	Kit.text("O que acontece", what_box, 19, Color.WHITE)
	Kit.text("Você vai com o corpo de hoje: a mesma idade, as lembranças e o que leva nas mãos.", what_box)
	if place.is_empty():
		Kit.text("O presente fica guardado como está. O que você mudar lá não muda o que já aconteceu aqui.", what_box)
		Kit.text("Para voltar ao presente, use %s outra vez." % String(means.name) if not (passage is Dictionary and bool(passage.get("consumed", false)))
			else "Atenção: este meio não traz você de volta ao presente.", what_box, 16, Kit.SOFT if not (passage is Dictionary and bool(passage.get("consumed", false))) else Kit.GOLD)
	elif bool(place.isHome):
		Kit.text("O mundo de lá viveu o tempo em que você esteve fora.", what_box)
	Kit.text("O risco e o preço", passage_box, 19, Color.WHITE)
	if not passage is Dictionary or not can_pay(passage) or preview.get("full") != null:
		Kit.text(_why(passage), passage_box, 17, Kit.ERROR)
		go_button.disabled = true
		return
	Kit.text("%d%% de chance de dar certo" % roundi(float(passage.success) * 100.0), passage_box, 22, Kit.OK)
	var bar := RiskBar.new()
	bar.show_chances(passage)
	passage_box.add_child(bar)
	_show_costs(passage)
	for line in Words.price(passage.merged({"costs": []}, true)):
		Kit.text(line, passage_box, 15)
	var whole: float = (passage.get("steps", []) as Array).reduce(func(sum, step): return sum + (float(step.ms) if String(step.step) != "arrive" else 0.0), 0.0)
	if whole > 0.0:
		Kit.text("Leva uns %d segundos. Você pode desistir no meio." % ceili(whole / 1000.0), passage_box, 15)
	Kit.text("Para arriscar menos, escolha um dia mais perto. Descansado, você paga menos." if place.is_empty() else "Descansado, você paga menos.", passage_box, 15, Kit.GOLD)


## Cada preço com o seu desenho e o número escrito.
func _show_costs(passage: Dictionary) -> void:
	var row := HFlowContainer.new()
	row.add_theme_constant_override("h_separation", 16)
	var said := {}
	for token in passage.get("costs", []):
		var text := Words.cost(String(token))
		if said.has(text):
			continue
		said[text] = true
		var pair := HBoxContainer.new()
		row.add_child(pair)
		pair.add_child(CostIcon.new(String(token).get_slice(":", 0).get_slice(".", 1)))
		var label := Kit.text(text, pair, 16, Color.WHITE)
		label.autowrap_mode = TextServer.AUTOWRAP_OFF
	if said.is_empty():
		row.free()
		return
	Kit.text("Custa:", passage_box, 15)
	passage_box.add_child(row)


## Ir: a tela sai da frente e o corpo se concentra no mundo.
func go() -> void:
	if go_button.disabled or preview.is_empty():
		return
	var trip := {"kind": "jump", "atMs": int(preview.atMs), "spanMs": ruler.now_ms - int(preview.atMs), "gone": preview.get("gone", []), "notBorn": preview.get("notBorn", []),
		"unbuilt": preview.unbuilt if preview.get("unbuilt") is Array else []} if place.is_empty() else {"kind": "enter", "universeId": String(place.id), "home": bool(place.isHome)}
	trip.merge({"asPlayer": true, "powerId": String(means.id), "meansName": String(means.name), "cross": bool(means.cross), "passage": preview.passage})
	began.emit(trip)


func _unhandled_input(event: InputEvent) -> void:
	if not is_visible_in_tree() or not (event is InputEventKey or event is InputEventJoypadButton):
		return
	if event.is_action_pressed("ui_cancel"):
		back()
	elif event.is_pressed() and not event.is_echo() and (event.is_action("ui_accept") or PlayPrefs.is_key(event, "power")):
		next()
	get_viewport().set_input_as_handled()
