extends "res://Scenes/cosmos/cosmos_layer.gd"
## #689: as luzes das cidades DE VERDADE do mundo, no lugar delas no planeta e só no lado da noite; e os pontos de contato da incursão.

const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const LIGHTS := preload("res://shaders/cosmos/lights.gdshader")
const MAX := 96

var cities: Array = [] ## [{id, name, east, south (m, do lugar do mapa), half (m), people}]
var contacts: Array = [] ## [{lat, lon}]
var seen := {} ## cidade -> {at, px, depth, show}
var shown := 0
var _node: GeometryInstance3D


func build() -> void:
	_node = part(crowd(quad(), MAX, true, true), LIGHTS, 20)


func update(model, camera, screen: Vector2, clock: float, map_light: float) -> void:
	seen.clear()
	shown = 0
	var u: float = camera.level
	var show := smoothstep(0.03, 0.14, u) * (1.0 - smoothstep(1.32, 1.52, u))
	if not model.on_home_body() or show <= 0.003:
		_node.visible = false
		return
	var id: String = model.body_id
	var radius: float = model.body(id).radius
	var place: Vector2 = model.site()
	var axes: Basis = model.bases[id]
	var to_map: Basis = axes * M.ground_basis(place.x, place.y)
	var at: PackedFloat64Array = model.positions[id]
	var sun := M.to3(at, -1.0 / maxf(M.length(at), 1.0))
	var site := M.add(at, M.from3(to_map.y, radius))
	var multi: MultiMesh = _node.multimesh
	var half := tan(deg_to_rad(camera.fov) * 0.5)
	var dusk := smoothstep(0.10, -0.12, to_map.y.dot(sun))
	var dark := lerpf(1.0 - smoothstep(0.15, 0.6, map_light), dusk, smoothstep(0.10, 0.42, u))
	for city in cities.slice(0, MAX):
		var spot: Vector3 = camera.seen(M.add(site, M.from3(to_map.x * city.east + to_map.z * city.south, 1.0)))
		var local: Vector3 = spot * camera.basis
		if local.z < -1e-6:
			var k := screen.y * 0.5 / half / -local.z
			var facing := to_map.y.dot(-spot.normalized())
			if facing > 0.02:
				seen[city.id] = {"at": screen * 0.5 + Vector2(local.x, -local.y) * k, "px": maxf(city.half * camera.unit * k, 4.0), "depth": -local.z, "show": show}
		if dark <= 0.01:
			continue
		var many := clampf(log(maxf(city.people, 1.0) + 1.0) / 7.0, 0.25, 1.2)
		multi.set_instance_transform(shown, Transform3D(Basis.IDENTITY, spot))
		multi.set_instance_color(shown, Color(1.0, 0.50, 0.17))
		multi.set_instance_custom_data(shown, Color(city.half * 1.25 * camera.unit, 7.0 + 6.0 * many, 0.0, dark * show * many * 1.15))
		shown += 1
	for c in contacts:
		if shown >= MAX:
			break
		var up: Vector3 = axes * M.to3(M.surface_dir(c.lat, c.lon))
		var spot: Vector3 = camera.seen(M.add(at, M.from3(up, radius * 1.002)))
		multi.set_instance_transform(shown, Transform3D(Basis.IDENTITY, spot))
		multi.set_instance_color(shown, Color(1.0, 0.18, 0.60))
		multi.set_instance_custom_data(shown, Color(radius * 0.05 * camera.unit, 8.0, 1.0, 0.6 * show * smoothstep(0.45, 0.8, u) * (0.75 + 0.25 * sin(clock * 2.0))))
		shown += 1
	multi.visible_instance_count = shown
	_node.visible = shown > 0
	put(_node, {"unit_px": 2.0 * half / screen.y, "clock": clock})
