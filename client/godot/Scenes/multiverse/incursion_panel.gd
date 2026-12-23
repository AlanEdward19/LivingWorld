extends VBoxContainer
## #695: "Colisão": o outro universo que vem vindo (etapas, prazo, quem causou, como acaba) e o que dá para fazer: começar uma e impedi-la.
## Só mostra e pede; causa, força e desfecho são do motor (#691). Com a tela aberta o mundo está parado: nada aqui anda sozinho.

signal start_asked(universe: Dictionary) ## {} = rasgar com o que o corpo tem
signal mend_asked(by_order: bool)

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Words := preload("res://Scenes/multiverse/incursion_text.gd")
const Track := preload("res://Scenes/multiverse/incursion_track.gd")

var data
var calendar := {}
var creator := false
var has_body := false
var track: Track
var story: VBoxContainer
var fate: VBoxContainer
var choice: OptionButton ## com quem colidir (só quem criou o mundo)
var start_button: Button
var tear_button: Button
var mend_button: Button
var close_button: Button
var goals: Array = [] ## os universos de `choice`, na mesma ordem


func _ready() -> void:
	add_theme_constant_override("separation", 12)
	track = Track.new()
	add_child(track)
	var cards := Kit.row(self, 18)
	var boxes: Array[VBoxContainer] = []
	for _i in 2:
		var frame := PanelContainer.new()
		frame.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		frame.custom_minimum_size.y = 250
		cards.add_child(frame)
		var box := VBoxContainer.new()
		box.add_theme_constant_override("separation", 6)
		frame.add_child(box)
		boxes.append(box)
	story = boxes[0]
	fate = boxes[1]
	var buttons := Kit.row(self)
	buttons.alignment = BoxContainer.ALIGNMENT_CENTER
	choice = OptionButton.new()
	buttons.add_child(choice)
	start_button = Kit.button("Fazer colidir", buttons, func(): start_asked.emit(goals[choice.selected]))
	tear_button = Kit.button("Rasgar a fronteira", buttons, func(): start_asked.emit({}))
	tear_button.tooltip_text = "Com o poder ou o objeto de quem você conduz"
	mend_button = Kit.button("Remendar a fenda", buttons, func(): mend_asked.emit(false))
	mend_button.tooltip_text = "Com o poder ou o remédio de quem você conduz"
	close_button = Kit.button("Fechar a fenda de vez", buttons, func(): mend_asked.emit(true))
	close_button.tooltip_text = "Você criou este mundo: a força da colisão acaba já"
	refresh()


func refresh() -> void:
	for box in [story, fate]:
		for child in box.get_children():
			box.remove_child(child)
			child.queue_free()
	var here := String(data.current().get("id", ""))
	var now: Dictionary = data.collision()
	track.visible = not now.is_empty()
	if now.is_empty():
		_show_calm(here)
	else:
		_show_collision(now, here)
	goals = data.universes.filter(func(u): return String(u.id) != here and u.get("ended") == null)
	choice.clear()
	for goal in goals:
		choice.add_item("Com %s" % goal.name)
	choice.visible = creator and now.is_empty() and not goals.is_empty()
	start_button.visible = choice.visible
	tear_button.visible = has_body and now.is_empty() and not goals.is_empty()
	mend_button.visible = has_body and not now.is_empty()
	close_button.visible = creator and not now.is_empty()


func _show_calm(here: String) -> void:
	Kit.text("Nenhum universo vem na direção deste", story, 21, Color.WHITE)
	Kit.text("Cada travessia gasta a fronteira entre os mundos, e o tempo a cura. Quando ela cede, o outro mundo aparece no céu e há um prazo para impedir o choque.", story, 16)
	if data.universes.size() < 2:
		Kit.text("Este ainda é o único universo: não há com quem colidir. Voltar no tempo abre outro.", story, 16, Kit.GOLD)
	Kit.text("O que já houve", fate, 21, Color.WHITE)
	var past: Array = data.incursions.filter(func(i): return i.get("endedMs") != null)
	if past.is_empty():
		Kit.text("Nenhuma colisão até hoje.", fate, 16)
	for incursion in past.slice(0, 5):
		var side := here if here in incursion.universes else String(incursion.universes[0]) # a de outra linha se conta do lado de lá
		var whose := "" if side == here else " (em %s)" % data.universe(side).get("name", "outra linha")
		Kit.text("%s%s: %s" % [Words.Span.short_date(int(incursion.endedMs), calendar), whose, Words.ended(incursion, Words.other(incursion, side, data.universes), side)], fate, 16)


func _show_collision(now: Dictionary, here: String) -> void:
	var other := Words.other(now, here, data.universes)
	track.show_stages(now, calendar)
	Kit.text("%s vem na direção deste mundo" % other, story, 21, Color.WHITE)
	Kit.text(Words.deadline(now, calendar), story, 16, Kit.GOLD)
	for line in Words.cause(now.cause):
		Kit.text(line, story, 16, Color.WHITE)
	Kit.text("Se nada mudar: %s" % Words.likely(now, other), fate, 19, Color.WHITE)
	Kit.text(Words.strength(now), fate, 16)
	Kit.text("Como impedir", fate, 16, Kit.GOLD)
	for line in Words.ways(now):
		Kit.text(line, fate, 16, Color.WHITE)

