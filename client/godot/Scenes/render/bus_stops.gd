extends Node3D
## #1367: as placas das paradas de ônibus (`livingState.transitStops`), na calçada, e quem vai sentado nos bancos do ônibus (`trip.riders`). Uma malha só para todas as placas, sem conta por quadro; o nome da linha, o sentido e a
## tabela aparecem de perto. Quem anda de ônibus é o motor que diz; aqui só se põe o corpo no banco.

const Grid := preload("res://Scenes/grid.gd")
const VehicleModels := preload("res://Scenes/render/vehicle_models.gd")

const POLE_M := 2.3 ## a altura do poste (m)
const PLATE_M := Vector3(0.05, 0.42, 0.5)
const READ_M := 9.0 ## até onde se lê a placa (m)
const METAL := Color("6f767c")
const PAPER := Color("eef0ec")

static var all: Array = [] ## as paradas do último retrato (`CarBook.load_snapshot`)

var _drawn := ""
var _seated: Dictionary = {} ## id da pessoa -> figura no banco


## Refaz as placas quando a lista muda.
func sync(stops: Array) -> void:
	var key := JSON.stringify(stops)
	if key == _drawn:
		return
	_drawn = key
	for child in get_children():
		child.queue_free()
	for stop: Dictionary in stops:
		var node := MeshInstance3D.new()
		node.mesh = _sign(Color(String(stop.get("color", "5b7fa6"))))
		node.scale = Vector3.ONE * Grid.units(1.0)
		node.position = Grid.to_world(Vector2i(int(stop.get("x", 0)), int(stop.get("y", 0))))
		if Grid.hilly():
			node.position.y = Grid.lift_at(node.position.x, node.position.z)
		add_child(node)
		var label := Label3D.new()
		label.text = text_of(stop)
		label.billboard = BaseMaterial3D.BILLBOARD_ENABLED
		label.font_size = 40
		label.pixel_size = 0.0035
		label.outline_size = 10
		label.position.y = POLE_M + 0.45
		label.visibility_range_end = Grid.units(READ_M)
		node.add_child(label)


## O que a placa diz: a linha, aonde vai, o número da parada e a tabela.
static func text_of(stop: Dictionary) -> String:
	return "%s · %s\nParada %d · %d moedas\n%s a %s, a cada %d min" % [stop.get("name", ""), stop.get("toward", ""), int(stop.get("stop", 0)) + 1, int(stop.get("price", 0)), _clock(int(stop.get("fromMin", 0))), _clock(int(stop.get("toMin", 0))), int(stop.get("everyMin", 60))]


static func _clock(minute: int) -> String:
	return "%02d:%02d" % [(minute / 60) % 24, minute % 60]


static func _sign(color: Color) -> ArrayMesh:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	_box(tool, Vector3(0.06, POLE_M, 0.06), Vector3(0, POLE_M * 0.5, 0), METAL)
	_box(tool, PLATE_M, Vector3(0, POLE_M - 0.25, 0), color)
	_box(tool, Vector3(0.06, 0.3, 0.24), Vector3(0, 1.35, 0), PAPER)
	_box(tool, Vector3(0.3, 0.05, 0.3), Vector3(0, 0.025, 0), METAL)
	tool.set_material(_paint())
	return tool.commit()


static func _paint() -> StandardMaterial3D:
	var skin := StandardMaterial3D.new()
	skin.vertex_color_use_as_albedo = true
	skin.vertex_color_is_srgb = true
	skin.roughness = 0.7
	return skin


static func _box(tool: SurfaceTool, size: Vector3, at: Vector3, color: Color) -> void:
	var box := BoxMesh.new()
	box.size = size
	var arrays := box.get_mesh_arrays()
	for index: int in arrays[Mesh.ARRAY_INDEX]:
		tool.set_color(color)
		tool.set_normal(arrays[Mesh.ARRAY_NORMAL][index])
		tool.add_vertex(arrays[Mesh.ARRAY_VERTEX][index] + at)


## Os lugares dos passageiros, no dado do modelo (`usePoints` de nome `ride`).
static func seats_of(model: Dictionary) -> Array:
	var seats := []
	for point in model.get("usePoints", []) if model.get("usePoints") is Array else []:
		if String(point.get("name", "")) == "ride":
			var raw: Array = point.get("offset", [0, 0, 0])
			seats.append(Vector3(float(raw[0]), float(raw[1]), float(raw[2])))
	return seats


## Um quadro: quem vai nos ônibus à vista senta no banco dele; quem desceu volta a andar. `buses`: [{node, seats, riders}].
func seat(buses: Array, people: Dictionary) -> void:
	if buses.is_empty() and _seated.is_empty():
		return
	var now := {}
	for bus: Dictionary in buses:
		var node: Node3D = bus.node
		for i in mini(bus.riders.size(), bus.seats.size()):
			var who = people.get(int(bus.riders[i]))
			if who == null or not is_instance_valid(who):
				continue
			now[int(bus.riders[i])] = who
			who.sit_in(node.transform * (bus.seats[i] as Vector3), node.rotation.y + PI / 2.0, -node.rotation.z)
	for id in _seated:
		if not now.has(id) and is_instance_valid(_seated[id]):
			_seated[id].leave_seat()
	_seated = now
