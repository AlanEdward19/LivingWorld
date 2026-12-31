extends Control
## #1447: o minimapa de quem joga, no canto de cima à esquerda: ruas, água e prédios em volta do corpo, com a casa, o trabalho, as lojas e quem ele segue.
## O que está fora do quadro vira seta na borda; embaixo, o nome e a distância a pé em linha reta. O chão é desenhado uma vez e depois só gira e anda: nada
## do mundo é refeito por quadro. M troca a distância (perto, médio, longe, escondido).
## Só mostra o que o personagem conhece: casa e trabalho sempre; as lojas, quem mora na cidade; quem é de fora, só as que já viu de perto.

const Grid := preload("res://Scenes/grid.gd")
const Registry := preload("res://Store/entity_registry.gd")
const Ground := preload("res://Scenes/minimap_ground.gd")
const Marks := preload("res://Scenes/minimap_marks.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const SIDE := 196.0
const EDGE := 10.0
const TOP := 10.0
const REACH_M: Array[float] = [60.0, 140.0, 320.0] ## metros do centro à borda
const KEY := KEY_M
const SEEN_M := 25.0 ## a esta distância se lê o que é um lugar
const LOOK_EVERY_S := 0.5
const NEAREST := 3 ## quantas lojas a lista diz
const FILE := "user://minimapa.cfg"

var app
var file := FILE ## o teste troca
var level := 0 ## índice de REACH_M; REACH_M.size() = escondido
var north_up := false ## falso = gira com a câmera
var body := Vector2.INF ## em células
var view_yaw := 0.0
var heading := 0.0 ## para onde o corpo olha
var seen := {} ## id do prédio -> true: o que quem é de fora já viu
var window: Control ## recorta o chão
var ground: Ground
var marks: Marks
var _rows: Array = []
var _look := LOOK_EVERY_S
var _who := ""


func _init() -> void:
	name = "PlayMinimap"
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	position = Vector2(EDGE, TOP)
	size = Vector2(SIDE, SIDE)
	window = Control.new()
	window.size = size
	window.clip_contents = true
	window.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(window)
	ground = Ground.new()
	window.add_child(ground)
	marks = Marks.new()
	marks.size = size
	add_child(marks)
	visible = false


func setup(p_app) -> void:
	app = p_app
	ground.store = app.store
	app.store.reloaded.connect(func(_kind): _changed())
	app.store.roads_changed.connect(ground.queue_redraw)
	app.store.buildings_changed.connect(func(_ids): _changed())
	app.store.building_removed.connect(func(_id): _changed())
	app.store.building_states_changed.connect(func(_ids): _look = LOOK_EVERY_S)
	var kept := ConfigFile.new()
	if kept.load(file) == OK:
		level = clampi(int(kept.get_value("map", "level", 0)), 0, REACH_M.size())
		north_up = bool(kept.get_value("map", "north_up", false))


func _changed() -> void:
	ground.queue_redraw()
	_look = LOOK_EVERY_S


## Uma vez por quadro, do App: onde está o corpo e para onde a câmera olha. Sem corpo na rua de uma cidade, some.
func follow(delta: float) -> void:
	var hud = app.player_hud
	var actor: Node3D = app.player_actor() if hud != null and hud.is_active else null
	visible = actor != null and level < REACH_M.size() and app.store.kind == "City" and not (app.modal != null and app.modal.active)
	if not visible:
		return
	place(Vector2(actor.global_position.x, actor.global_position.z) / Grid.CELL, app.rig.yaw, actor.rotation.y)
	_look += delta
	if _look >= LOOK_EVERY_S:
		_look = 0.0
		_meet()
		_rows = list()
		marks.show_marks(_rows, self)


func place(at: Vector2, yaw: float, facing: float) -> void:
	if at.distance_squared_to(body) < 0.0004 and is_equal_approx(yaw, view_yaw) and is_equal_approx(facing, heading):
		return
	body = at
	view_yaw = 0.0 if north_up else yaw
	heading = facing
	ground.transform = Transform2D(view_yaw, Vector2.ONE * scale_px(), 0.0, size / 2.0) * Transform2D(0.0, -body)
	marks.queue_redraw()


## Pixels por célula.
func scale_px() -> float:
	return SIDE / 2.0 * Grid.cell_meters / REACH_M[mini(level, REACH_M.size() - 1)]


## Um ponto do mundo (em células) no quadro do mapa.
func on_map(at: Vector2) -> Vector2:
	return size / 2.0 + (at - body).rotated(view_yaw) * scale_px()


## Troca a distância; depois da mais longe, esconde.
func turn_level() -> void:
	level = (level + 1) % (REACH_M.size() + 1)
	body = Vector2.INF
	_look = LOOK_EVERY_S
	_keep("map", "level", level)


func turn_north() -> void:
	north_up = not north_up
	body = Vector2.INF
	_keep("map", "north_up", north_up)


func _keep(section: String, key: String, value: Variant) -> void:
	var kept := ConfigFile.new()
	kept.load(file)
	kept.set_value(section, key, value)
	kept.save(file)


## Quem é de fora aprende o que é cada lugar chegando perto; fica guardado por mundo e por pessoa.
func _meet() -> void:
	var who := "%s:%d" % [String(app.store.city.get("id", "")), int(app.player_hud.npc_id)]
	if who != _who:
		_who = who
		seen = {}
		var kept := ConfigFile.new()
		if kept.load(file) == OK:
			for id in kept.get_value("seen", who, []):
				seen[int(id)] = true
	if lives_here():
		return
	var found := false
	for id in app.store.buildings:
		if not seen.has(id) and is_shop(id) and meters_to(Ground.middle(app.store.buildings[id])) <= SEEN_M:
			seen[id] = true
			found = true
	if found:
		_keep("seen", who, seen.keys())


func lives_here() -> bool:
	return app.store.buildings.has(home())


func home() -> int:
	var mine: int = app.player_hud.home_building
	return mine if mine >= 0 else _with("residents")


func work() -> int:
	return _with("workers")


## O prédio que tem o corpo nesta lista do motor (-1 = nenhum).
func _with(list_name: String) -> int:
	for id in app.store.building_states:
		if int(app.player_hud.npc_id) in app.store.building_states[id].get(list_name, []):
			return int(id)
	return -1


## Lugar aonde se vai buscar alguma coisa: tem ofício ou recebe gente, e o motor diz o que ele é. Obra e casa de família, não, nem a em que se trabalha
## portas adentro.
func is_shop(id: int) -> bool:
	var state: Dictionary = app.store.building_states.get(id, {})
	if state.is_empty() or not app.store.buildings.has(id) or not (app.store.buildings[id].get("work", {}) as Dictionary).is_empty():
		return false
	var use: Dictionary = state.get("use", {})
	var said := String(use.get("name", "")) + String(state.get("location_type_name", "")) + String(state.get("type_name", ""))
	return (state.get("workplace_id") != null or not use.is_empty()) and (said != "" or (state.get("residents", []) as Array).is_empty())


func meters_to(at: Vector2) -> float:
	return body.distance_to(at) * Grid.cell_meters


## O que se marca: [{kind: home|work|person|shop, name, at (células), meters, closed}], casa, trabalho e quem se segue primeiro, depois as lojas da mais perto.
func list() -> Array:
	var out: Array = []
	var home_id := home()
	var work_id := work()
	for entry in [["home", home_id], ["work", work_id]]:
		if app.store.buildings.has(entry[1]):
			var name_of: String = "Casa" if entry[0] == "home" else "Trabalho: %s" % app.registry.building_name(entry[1])
			out.append(_mark(entry[0], name_of, Ground.middle(app.store.buildings[entry[1]]), false))
	var target: Dictionary = app.director.target if app.director != null else {}
	if String(target.get("kind", "")) == Registry.PERSON and int(target.id) != int(app.player_hud.npc_id) and app.director.last_point != Vector3.INF:
		out.append(_mark("person", app.registry.person_name(int(target.id)), Vector2(app.director.last_point.x, app.director.last_point.z) / Grid.CELL, false))
	var known := lives_here()
	var shops: Array = []
	for id in app.store.building_states:
		if int(id) != home_id and int(id) != work_id and (known or seen.has(int(id))) and is_shop(int(id)):
			shops.append(_mark("shop", app.registry.building_name(int(id)), Ground.middle(app.store.buildings[int(id)]), bool(app.store.building_states[id].get("closed", false))))
	shops.sort_custom(func(a, b): return a.meters < b.meters)
	return out + shops


func _mark(kind: String, text: String, at: Vector2, closed: bool) -> Dictionary:
	return {"kind": kind, "name": text, "at": at, "meters": meters_to(at), "closed": closed}


## As linhas da lista: o que é dele e a loja mais perto de cada tipo.
static func shown_rows(all: Array) -> Array:
	var out: Array = []
	var kinds := {}
	for mark in all:
		if mark.kind == "shop":
			if kinds.has(mark.name) or kinds.size() >= NEAREST:
				continue
			kinds[mark.name] = true
		out.append(mark)
	return out


static func distance_text(meters: float) -> String:
	if meters >= 1000.0:
		return ("%.1f km" % (meters / 1000.0)).replace(".", ",")
	return "aqui" if meters < 8.0 else "%d m" % (roundi(meters / 5.0) * 5)


func _unhandled_key_input(event: InputEvent) -> void:
	if app == null or not event.pressed or event.is_echo() or not app.player_hud.is_active or app.modal != null and app.modal.active or taken():
		return
	if PlayPrefs.code_of(event) == KEY:
		if event.shift_pressed:
			turn_north()
		else:
			turn_level()
		get_viewport().set_input_as_handled()


## Quem pôs o M noutra ação fica com ela.
static func taken() -> bool:
	for action in PlayPrefs.ACTIONS:
		if action[3] != PlayPrefs.WATCH and PlayPrefs.code(action[0]) == KEY:
			return true
	return false
