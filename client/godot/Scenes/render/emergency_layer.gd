extends Node3D
## #1369: o que se vê das emergências (`store.emergencies`): o avião que cruza o céu, em pane ou nas mãos de quem o segura, e, sobre quem precisa de ajuda, um sinal de luz que some de perto.
## O motor diz de onde, até onde e quando; aqui só se anda no caminho. Sem cena nenhuma, custa uma pergunta ao dicionário por quadro.

const Grid := preload("res://Scenes/grid.gd")
const Airplane := preload("res://Scenes/render/airplane.gd")
const Airship := preload("res://Scenes/render/airship.gd")
const TONES := {"holdup": Color("ff6b5a"), "robbery": Color("ff6b5a"), "ledge": Color("ffd27a"), "fall": Color("ff6b5a")}
const NEAR_M := 9.0 ## mais perto que isto o sinal já não ajuda

var app
var _made := {} ## id -> nó


static func open(owner) -> void:
	if owner.world_view.has_node("Emergencies"):
		return
	var layer: Node3D = new()
	layer.name = "Emergencies"
	layer.app = owner
	owner.world_view.add_child(layer)


func _process(_delta: float) -> void:
	var scenes: Dictionary = app.store.emergencies
	if scenes.is_empty() and _made.is_empty():
		return
	for id in _made.keys():
		if not scenes.has(id) or (scenes[id].kind in ["plane", "flight"]) != (_made[id] is Airplane):
			_made[id].queue_free()
			_made.erase(id)
	var now: float = app.world_view.npcs.clock.tick * 3600000.0
	for id in scenes:
		var scene: Dictionary = scenes[id]
		if scene.kind in ["plane", "flight"]:
			_plane(id, scene, now)
		else:
			_sign(id, scene, now)


## Onde o avião está em `now` (ms do mundo): {at (x, z), height (m), way, k}. A mesma conta do motor (`EmergencyScene.At`).
static func pose(scene: Dictionary, now: float) -> Dictionary:
	var long: float = scene.end - scene.start
	var k := 1.0 if long <= 0.0 else clampf((now - scene.start) / long, 0.0, 1.0)
	var way: Vector2 = scene.at - scene.from
	return {"at": scene.from.lerp(scene.at, k), "height": scene.height if scene.kind == "flight" else scene.height * (1.0 - k * k), "way": way.normalized() if way.length() > 0.5 else Vector2(0, 1), "k": k}


func _plane(id: int, scene: Dictionary, now: float) -> void:
	var node: Airplane = _made.get(id)
	if node == null:
		node = Airship.new() if scene.craft == "airship" else Airplane.new()
		_made[id] = node
		add_child(node)
	var falling: bool = scene.kind == "plane"
	node.burn(falling)
	var held = app.world_view.npcs.nodes.get(int(scene.held_by)) if scene.held_by >= 0 else null
	if held != null and is_instance_valid(held): # nas mãos de quem voa: vai para onde ele for, com o corpo dele sob a barriga
		var ahead: Vector2 = Vector2(sin(held.rotation.y), cos(held.rotation.y))
		node.fly(held.position + Vector3(0, Grid.units(3.3), 0), ahead, 0.0, 0.0)
		return
	var here := pose(scene, now)
	var spot := Vector3(here.at.x, 0, here.at.y)
	var ground: float = app.world_view.ground_at(spot)
	spot.y = (0.0 if is_nan(ground) else ground) + Grid.units(here.height + 1.6)
	var t := now / 1000.0
	node.fly(spot, here.way, 0.32 * sin(t * 0.55) + 0.12 if falling else 0.0, 0.10 + 0.16 * here.k if falling else 0.0)


## Um facho fino e baixo sobre a cabeça, na cor do perigo; dentro de casa, sobre a porta.
func _sign(id: int, scene: Dictionary, now: float) -> void:
	var node: MeshInstance3D = _made.get(id)
	if node == null:
		node = MeshInstance3D.new()
		var beam := CylinderMesh.new()
		beam.top_radius = 0.0
		beam.bottom_radius = Grid.units(0.22)
		beam.height = Grid.units(0.6)
		beam.radial_segments = 4
		beam.rings = 0
		node.mesh = beam
		var paint := StandardMaterial3D.new()
		paint.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		paint.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		paint.no_depth_test = true
		node.material_override = paint
		node.rotation.x = PI # a ponta para baixo
		_made[id] = node
		add_child(node)
	var body = app.world_view.npcs.nodes.get(scene.npc)
	var spot := Vector3(scene.at.x, 0, scene.at.y)
	if body != null and is_instance_valid(body) and body.visible and scene.kind != "robbery":
		spot = body.position
	else:
		var ground: float = app.world_view.ground_at(spot)
		spot.y = (0.0 if is_nan(ground) else ground) + Grid.units(scene.height)
	node.position = spot + Vector3(0, Grid.units(2.6 + 0.12 * sin(now / 260.0)), 0)
	var eye := get_viewport().get_camera_3d()
	var far := eye.global_position.distance_to(node.global_position) / Grid.units(1.0) if eye != null else 30.0
	node.scale = Vector3.ONE * clampf(far / 22.0, 1.0, 9.0)
	var tone: Color = TONES.get(scene.kind, TONES.ledge)
	tone.a = 0.85 * smoothstep(NEAR_M * 0.6, NEAR_M, far)
	(node.material_override as StandardMaterial3D).albedo_color = tone
