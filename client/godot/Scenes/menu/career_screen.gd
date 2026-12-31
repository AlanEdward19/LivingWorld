extends Control
## #1435: Modo carreira: viver a vida de alguém que já tem história. Um cartão por mundo que o servidor marca para cá (`PeriodArt.is_career`),
## com a foto, quem você é, o que dá para fazer e os dados do lugar. Jogar entra direto no corpo da pessoa; com um mundo já salvo, continua
## nele ou começa outro. Nenhum mundo é conhecido pelo nome: um arquivo novo aparece sozinho.

signal cancelled()
signal play_pressed(period_id: String, fresh: bool, life: String)

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const PeriodArt := preload("res://Scenes/menu/period_art.gd")
const CalendarText := preload("res://Scenes/calendar_text.gd")
const SHELF_HEIGHT := 440.0 ## duas fileiras; com mais, rola por dentro
const LIVES_ROOM := 104.0 ## o que a prateleira cede às vidas do lugar escolhido, para o rodapé não sair da tela

var api
var places: Array = [] ## os períodos de carreira
var saved: Dictionary = {} ## id do período -> o mundo salvo do jogador
var selected := ""
var saved_of: Callable = func(_list: Array, _id: String) -> Dictionary: return {} ## quem sabe qual mundo salvo é deste período (o menu)
var cards: GridContainer
var shelf: ScrollContainer
var lives_row: HFlowContainer ## as vidas do lugar escolhido (`card.lives`), quando há mais de uma
var life := "" ## a vida escolhida; vazio = a primeira
var info: Label
var message_label: Label
var back_button: Button
var fresh_button: Button
var play_button: Button
var _busy := false


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var box := Kit.screen(self, 1120)
	box.add_theme_constant_override("separation", 10)
	Kit.title("Quem você quer ser?", 28, box)
	var hint := Kit.text("Você já começa no corpo da pessoa.", box, 16)
	hint.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	shelf = ScrollContainer.new()
	shelf.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	shelf.follow_focus = true
	shelf.custom_minimum_size.y = SHELF_HEIGHT
	box.add_child(shelf)
	cards = GridContainer.new()
	cards.columns = 2
	cards.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	cards.add_theme_constant_override("h_separation", 14)
	cards.add_theme_constant_override("v_separation", 14)
	shelf.add_child(cards)
	lives_row = HFlowContainer.new()
	lives_row.alignment = FlowContainer.ALIGNMENT_CENTER
	lives_row.add_theme_constant_override("h_separation", 10)
	box.add_child(lives_row)
	info = Kit.text("", box, 15)
	info.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	info.custom_minimum_size.y = 22
	message_label = Kit.text("", box, 15, Kit.ERROR)
	message_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	message_label.visible = false
	var footer := Kit.row(box)
	back_button = Kit.big_button("◀ Voltar ao menu", footer, func(): cancelled.emit())
	fresh_button = Kit.big_button("Começar do zero", footer, func(): _play(true))
	play_button = Kit.big_button("Jogar ▶", footer, func(): _play(false))
	for b in [back_button, fresh_button, play_button]:
		b.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_sync()


func open() -> void:
	say("")
	info.text = "Carregando…" if places.is_empty() else info.text
	var response: Dictionary = await api.periods()
	var list: Dictionary = await api.saved_worlds()
	if not is_instance_valid(cards):
		return
	places = response.body.filter(PeriodArt.is_career) if response.ok and response.body is Array else []
	saved.clear()
	for place in places:
		var world: Dictionary = saved_of.call(list.body if list.ok and list.body is Array else [], String(place.periodId))
		if not world.is_empty():
			saved[String(place.periodId)] = world
	_fill()
	if not response.ok:
		say("Não deu para ver as histórias. O mundo está ligado?")
	focus_default()


func _fill() -> void:
	for child in cards.get_children():
		cards.remove_child(child)
		child.queue_free()
	for place in places:
		var id := String(place.periodId)
		var card := Kit.wide_card(PeriodArt.name_for(place), PeriodArt.description_for(place), PeriodArt.data_for(place, true), PeriodArt.photo(place), cards,
			func(): pick(id))
		card.name = "career_" + id
		card.focus_entered.connect(func(): select(id)) # o foco e a escolha andam juntos, como no Mundo livre
	if not places.any(func(p): return String(p.periodId) == selected):
		selected = String(places[0].periodId) if not places.is_empty() else ""
	_fill_lives()
	_sync()


## Escolhe; apertar de novo o já escolhido joga.
func pick(id: String) -> void:
	if id == selected and _picked == id:
		_play(false)
		return
	select(id)
	_picked = id


var _picked := "" ## o cartão já apertado uma vez


func select(id: String) -> void:
	if id != selected:
		_picked = ""
	if id != selected:
		life = ""
	selected = id
	_fill_lives()
	_sync()


func _sync() -> void:
	for i in cards.get_child_count():
		(cards.get_child(i) as Button).set_pressed_no_signal(String(places[i].periodId) == selected)
	var world: Dictionary = saved.get(selected, {})
	fresh_button.visible = not world.is_empty()
	play_button.text = "Jogar ▶" if world.is_empty() else "Continuar de onde parei ▶"
	play_button.disabled = selected == "" or _busy
	fresh_button.disabled = play_button.disabled
	var place := _place()
	var starts := PeriodArt.starts_with(place)
	info.text = "Nenhuma história neste servidor." if places.is_empty() else (_life_text() if _life_text() != "" else starts) if world.is_empty() else "Você já tem este mundo salvo: %s." % CalendarText.year_text(int(world.get("year", 0)), false)


func _place() -> Dictionary:
	for p in places:
		if String(p.periodId) == selected:
			return p
	return {}


## As vidas que o servidor diz que se pode jogar no lugar escolhido.
func _lives() -> Array:
	var card = _place().get("card")
	return card.lives if card is Dictionary and card.get("lives") is Array else []


func _life() -> Dictionary:
	for l in _lives():
		if String(l.id) == life:
			return l
	return _lives()[0] if not _lives().is_empty() else {}


func _fill_lives() -> void:
	for child in lives_row.get_children():
		lives_row.remove_child(child)
		child.queue_free()
	var all := _lives()
	lives_row.visible = all.size() > 1
	for l in all if lives_row.visible else []:
		var id := String(l.id)
		var b := Kit.button("%s · %s" % [l.person, l.phase] if String(l.phase) != "" else String(l.person), lives_row, func(): pick_life(id))
		b.toggle_mode = true
		b.name = "life_" + id
		b.set_pressed_no_signal(id == String(_life().id))
	shelf.custom_minimum_size.y = SHELF_HEIGHT - (LIVES_ROOM if not all.is_empty() else 0.0)


func pick_life(id: String) -> void:
	life = id
	for b: Button in lives_row.get_children():
		b.set_pressed_no_signal(b.name == "life_" + id)
	_sync()


## Quem é, o que só ela sabe e o que pesa sobre ela.
func _life_text() -> String:
	var l := _life()
	if l.is_empty():
		return ""
	var lines: PackedStringArray = []
	if String(l.text) != "":
		lines.append(String(l.text))
	if String(l.secret) != "":
		lines.append("Só você sabe: " + String(l.secret))
	if not l.dilemmas.is_empty():
		lines.append("O que pesa: " + " ".join(PackedStringArray(l.dilemmas)))
	return "\n".join(lines)


func set_busy(busy: bool) -> void:
	_busy = busy
	_sync()


func say(text: String) -> void:
	message_label.text = text
	message_label.visible = text != ""


func _play(fresh: bool) -> void:
	if selected != "" and not _busy:
		play_pressed.emit(selected, fresh, life)


func focus_default() -> void:
	if not is_inside_tree():
		return
	for i in cards.get_child_count():
		if String(places[i].periodId) == selected:
			(cards.get_child(i) as Control).grab_focus()
			return
	back_button.grab_focus()


func _unhandled_input(event: InputEvent) -> void:
	if is_visible_in_tree() and event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		cancelled.emit()
