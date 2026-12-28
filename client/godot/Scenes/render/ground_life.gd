extends Node3D
## #1320: a vida do chão: junta o que cresce (`ground_cover.gd`), o que fica do passo (`footprints.gd`) e o que o vento leva
## (`drifting.gd`) e os liga ao que o motor já disse do terreno, das ruas, do tempo e de quem anda perto.

const Cover := preload("res://Scenes/render/ground_cover.gd")
const Footprints := preload("res://Scenes/render/footprints.gd")
const Drifting := preload("res://Scenes/render/drifting.gd")
const Look := preload("res://Scenes/render/weather_look.gd")
const Grid := preload("res://Scenes/grid.gd")

const NEAR := 12.0 ## da vista: quem deixa pegada

var cover := Cover.new()
var steps := Footprints.new()
var drift := Drifting.new()
var world ## `world_view.gd`
var _taken_revision := 0
var _taken_key := ""


func _init() -> void:
	name = "GroundLife"
	add_child(cover)
	add_child(steps)
	add_child(drift)


func built(cell: Vector2i) -> bool:
	return world.ground.drawn_roads.has(cell) or world.ground.lot_cells.has(cell) or world._house_cells().has(cell)


## O chão sob um ponto, como `Footprints.kind_of` o lê: a rua diz o dela; fora dela, o tempo do lugar.
func ground_kind(at: Vector3) -> String:
	var cell := Vector2i(floori(at.x), floori(at.z))
	if world._house_cells().has(cell):
		return ""
	var road: Dictionary = world.ground.drawn_roads.get(cell, {})
	var said := Look.road_ground(road)
	return Footprints.kind_of(said if said != "" else String(world.weather.weather.get("ground", "")), int(road.get("surface", -1)),
		int(world.store.terrain.get(cell, -1)))


func walkers(at: Vector3) -> Array:
	var out: Array = []
	for actor in world.npcs.nodes.values():
		if is_instance_valid(actor) and actor.near_detail and actor.visible and actor.position.distance_squared_to(at) < NEAR * NEAR:
			out.append(actor)
	return out


## `outside`: ao ar livre na cidade; `light`: a luz do dia (0–1).
func step(delta: float, at: Vector3, zoom: float, outside: bool, light: float) -> void:
	if visible != outside:
		visible = outside
		if not outside:
			cover.clear()
	if not outside:
		return
	var now: Dictionary = world.weather.weather
	var push := Look.wind_push(now)
	if cover.terrain == null:
		cover.terrain = world.terrain
		cover.taken = built
	var key := "%d|%d|%d" % [world.ground.drawn_roads.size(), world.ground.lot_cells.size(), world.buildings.revision]
	if key != _taken_key:
		_taken_key = key
		_taken_revision += 1
	cover.step(at, zoom, push, world.store.climate, _taken_revision)
	steps.step(delta, walkers(at) if zoom < Cover.ZOOM_FAR.y else [], ground_kind, light)
	var what := Drifting.carried(float(now.get("wind", 0.0)), String(now.get("ground", "")), Look.falling(now).kind != "", world.store.climate)
	drift.step(delta, at, Grid.lift_at(at.x, at.z), push * 6.0, what if zoom < Cover.ZOOM_FAR.y else "")
