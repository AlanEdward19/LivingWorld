extends PanelContainer
## #1467: a faixa de quem segue alguém: quem é, onde está, o que faz e como parar. O texto vem do que o motor manda (a ficha, o rótulo da ação,
## os ocupantes da casa); aqui só se escolhe o que mostrar.

const Registry := preload("res://Store/entity_registry.gd")

const READ_S := 2.0 ## de quanto em quanto tempo a ficha é relida
const FROM_BOTTOM := 84.0
const STOP := "Parar de seguir (Esc)"

var app
var who: Label
var what: Label
var stop: Button
var lost := false ## o motor não tem mais a pessoa entre os vivos
var _detail: Dictionary = {}
var _of := -1
var _clock := 0.0


func _init(p_app) -> void:
	app = p_app
	visible = false
	set_anchors_and_offsets_preset(Control.PRESET_CENTER_BOTTOM)
	grow_horizontal = Control.GROW_DIRECTION_BOTH
	grow_vertical = Control.GROW_DIRECTION_BEGIN
	offset_top = -FROM_BOTTOM
	offset_bottom = -FROM_BOTTOM
	var margin := MarginContainer.new()
	for side in ["left", "right"]:
		margin.add_theme_constant_override("margin_" + side, 14)
	for side in ["top", "bottom"]:
		margin.add_theme_constant_override("margin_" + side, 6)
	add_child(margin)
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 18)
	margin.add_child(row)
	var lines := VBoxContainer.new()
	lines.add_theme_constant_override("separation", 0)
	row.add_child(lines)
	who = Label.new()
	who.add_theme_font_size_override("font_size", 18)
	who.add_theme_color_override("font_color", Color("9fe0a8"))
	lines.add_child(who)
	what = Label.new()
	what.add_theme_font_size_override("font_size", 15)
	lines.add_child(what)
	stop = Button.new()
	stop.text = STOP
	stop.focus_mode = Control.FOCUS_NONE # a tecla é o Esc; o botão não toma o espaço nem o Enter
	stop.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	stop.pressed.connect(func(): app.unfollow())
	row.add_child(stop)


## `id` -1 = ninguém seguido.
func step(id: int, delta: float) -> void:
	visible = id >= 0
	if id != _of:
		_of = id
		_detail = {}
		lost = false
		_clock = READ_S
	if id < 0:
		return
	_clock += delta
	if _clock >= READ_S:
		_clock = 0.0
		_read(id)
	var line := "Seguindo %s" % app.registry.title_of(Registry.ref(Registry.PERSON, id))
	if who.text != line:
		who.text = line
	line = ending(id) if lost else " · ".join([place(id), doing(id)].filter(func(part): return part != ""))
	if what.text != line:
		what.text = line
		reset_size()


func _read(id: int) -> void:
	var response: Dictionary = await app.api.npc_detail(id)
	if id != _of:
		return
	if response.ok and response.body is Dictionary:
		_detail = response.body
		lost = false
	elif int(response.status) == 404:
		lost = true


func place(id: int) -> String:
	var here: Dictionary = app.indoors.occupant(id)
	var city := String(app.store.city.get("name", "")) if app.store.kind == "City" else ""
	if not here.is_empty():
		var building := int(app.store.interior.get("building", -1))
		var home = _detail.get("householdBuildingId")
		var name: String = "em casa" if home is Dictionary and int(home.value) == building else app.registry.building_name(building)
		return "%s, %s" % [name, floor_text(app.indoors.level_of(here))]
	if app.director.person_node(id) == null and not app.store.npcs.has(id):
		return "fora da vista"
	return "na rua, em %s" % city if city != "" else "fora da cidade"


static func floor_text(level: int) -> String:
	return "no térreo" if level == 0 else ("no subsolo" if level < 0 else "no %dº andar" % level)


func doing(id: int) -> String:
	if String(_detail.get("thought", "")) != "":
		return String(_detail.thought)
	var here: Dictionary = app.indoors.occupant(id)
	var action = here.get("action") if not here.is_empty() else app.store.npcs.get(id, {}).get("action", _detail.get("currentAction"))
	return app.labels.label_for(int(action)).to_lower() if action != null else ""


## A pessoa saiu do mundo: o último acontecimento dela diz por quê, se já chegou aqui.
func ending(id: int) -> String:
	for i in range(app.registry.event_order.size() - 1, -1, -1):
		var event: Dictionary = app.registry.events.get(app.registry.event_order[i], {})
		if app.registry.event_people(event).has(id):
			return "Não está mais entre os vivos daqui. Último acontecimento: %s." % app.registry.event_title(event).to_lower()
	return "Não está mais entre os vivos daqui."
