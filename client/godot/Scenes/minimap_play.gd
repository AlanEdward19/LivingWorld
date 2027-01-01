extends Control
## #1447: o minimapa de quem joga, no canto de cima à esquerda: ruas, água e prédios em volta do corpo, com a casa, o trabalho, os lugares que ele conhece e o
## destino marcado no mapa grande (`map_window.gd`). O que é dele e está fora do quadro vira seta na borda.
## O chão é feito de quadrados já pintados (`map_tiles.gd`); por quadro só se move e gira.

const Grid := preload("res://Scenes/grid.gd")
const Tiles := preload("res://Scenes/map_tiles.gd")
const Places := preload("res://Scenes/map_places.gd")
const Marks := preload("res://Scenes/minimap_marks.gd")
const Rows := preload("res://Scenes/minimap_rows.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const SIDE := 196.0
const EDGE := 10.0
const REACH_M: Array[float] = [60.0, 140.0, 320.0] ## metros do centro à borda
const HIDDEN := 3 ## o `level` que esconde
const LOOK_EVERY_S := 0.5
const PAINT_US := 1000
const ARRIVED_M := 10.0
const UNKNOWN := Color("2b2d33")
const FILE := "user://mapa.cfg"

var app
var file := FILE ## o teste troca
var level := 0 ## índice de REACH_M, ou HIDDEN
var north_up := false ## falso = gira com a câmera
var body := Vector2.INF ## em células
var view_yaw := 0.0
var heading := 0.0 ## para onde o corpo olha
var goal := {} ## {name, at}: o destino marcado
var _goal_where := "" ## a cidade em que ele foi marcado: noutra, sai
var tiles := Tiles.new()
var places := Places.new()
var ground := Node2D.new()
var marks := Marks.new()
var rows := Rows.new()
var _look := LOOK_EVERY_S
var _ground_block := Vector2i.MAX


func _init() -> void:
	name = "PlayMinimap"
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	position = Vector2(EDGE, EDGE)
	size = Vector2(SIDE, SIDE)
	var window := ColorRect.new()
	window.color = UNKNOWN
	window.size = size
	window.clip_contents = true
	window.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(window)
	ground.texture_filter = CanvasItem.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS
	ground.draw.connect(_draw_ground)
	window.add_child(ground)
	marks.size = size
	add_child(marks)
	rows.position.y = SIDE + 6.0
	rows.size = Vector2(SIDE, 0)
	add_child(rows)
	visible = false


func setup(p_app, p_file := FILE) -> void:
	app = p_app
	file = p_file
	tiles.setup(app.store)
	tiles.painted.connect(ground.queue_redraw)
	places.setup(app, tiles, file)
	app.store.building_states_changed.connect(func(_ids): _look = LOOK_EVERY_S)
	tree_exiting.connect(places.save)
	var kept := ConfigFile.new()
	if kept.load(file) == OK:
		level = clampi(int(kept.get_value("map", "level", 0)), 0, HIDDEN)
		north_up = bool(kept.get_value("map", "north_up", false))


## Uma vez por quadro, do App: onde está o corpo e para onde a câmera olha. Sem corpo na rua de uma cidade, some.
func follow(delta: float) -> void:
	var started := Time.get_ticks_usec()
	_follow(delta)
	FrameCost.add("minimap.follow", started)


func _follow(delta: float) -> void:
	var hud = app.player_hud
	var actor: Node3D = app.player_actor() if hud != null and hud.is_active and app.store.kind == "City" else null
	visible = actor != null and level < HIDDEN and not (app.modal != null and app.modal.active)
	if actor == null:
		return
	place(Vector2(actor.global_position.x, actor.global_position.z) / Grid.CELL, app.rig.yaw, actor.rotation.y)
	_look += delta
	if _look >= LOOK_EVERY_S:
		if places.learn(body, _look):
			ground.queue_redraw()
		_look = 0.0
		tiles.tick()
		if not goal.is_empty() and (places.where() != _goal_where or Places.meters(body, goal.at) <= ARRIVED_M):
			goal = {}
		if visible:
			var now := list()
			marks.show_marks(now, self)
			rows.show_rows(now, PlayPrefs.label("map"))
	if visible:
		marks.settle()
		tiles.step(PAINT_US)


func place(at: Vector2, yaw: float, facing: float) -> void:
	var turned := 0.0 if north_up else yaw
	if at.distance_squared_to(body) < 0.0004 and is_equal_approx(turned, view_yaw) and is_equal_approx(facing, heading):
		return
	body = at
	view_yaw = turned
	heading = facing
	ground.transform = Transform2D(view_yaw, Vector2.ONE * scale_px(), 0.0, size / 2.0) * Transform2D(0.0, -body)
	if Tiles.block_at(body) != _ground_block:
		_ground_block = Tiles.block_at(body)
		ground.queue_redraw()
	marks.moved = true


## Os quadrados que cabem no quadro, virado para onde for, com um de folga: só se refaz quando o corpo passa de um para outro.
func _draw_ground() -> void:
	var started := Time.get_ticks_usec()
	if app != null and app.store.kind == "City" and body.is_finite():
		tiles.draw_on(ground, Rect2(Tiles.middle_of(_ground_block), Vector2.ZERO).grow(reach() * sqrt(2.0) + Tiles.BLOCK * 0.5), places.knows_block, scale_px())
	FrameCost.add("minimap.ground", started)


## Do centro à borda, em células.
func reach() -> float:
	return REACH_M[mini(level, REACH_M.size() - 1)] / Grid.cell_meters


func scale_px() -> float:
	return SIDE / 2.0 / reach()


## Um ponto do mundo (em células) no quadro do mapa.
func on_map(at: Vector2) -> Vector2:
	return size / 2.0 + (at - body).rotated(view_yaw) * scale_px()


func list() -> Array:
	var out: Array = places.marks(body, places.shops_around(body, reach()))
	if not goal.is_empty():
		out.push_front({"kind": "goal", "name": goal.name, "at": goal.at, "meters": Places.meters(body, goal.at), "closed": false, "id": -1})
	return out


func set_level(to: int, keep := true) -> void:
	level = clampi(to, 0, HIDDEN)
	_again()
	if keep:
		_keep("level", level)


func set_north(on: bool) -> void:
	north_up = on
	_again()
	_keep("north_up", on)


func set_goal(to: Dictionary) -> void:
	goal = to
	_goal_where = places.where()
	_look = LOOK_EVERY_S


## Outra escala ou outro giro: tudo se posiciona de novo no próximo quadro.
func _again() -> void:
	view_yaw = INF
	_ground_block = Vector2i.MAX
	_look = LOOK_EVERY_S


func _keep(key: String, value: Variant) -> void:
	var kept := ConfigFile.new()
	kept.load(file)
	kept.set_value("map", key, value)
	kept.save(file)
