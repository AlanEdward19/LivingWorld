extends SceneTree
## #1426: o pátio: todos os modelos do catálogo lado a lado, para olhar a forma (só desenho; o jogo nunca chama).
## `godot --path client/godot -s res://Scenes/dev/vehicle_yard.gd -- <pasta das fotos> [modelo]`

const VehicleShape := preload("res://Scenes/render/vehicle_shape.gd")
const VehicleRider := preload("res://Scenes/render/vehicle_rider.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Grid := preload("res://Scenes/grid.gd")

var _models: Array = []
var _eye := Camera3D.new()


func _initialize() -> void:
	var args := OS.get_cmdline_user_args()
	var file := FileAccess.open("res://../../scenarios/catalog/home-build.json", FileAccess.READ)
	_models = JSON.parse_string(file.get_as_text()).Home.haul.vehicles
	Grid.cell_meters = 1.0 # o pátio é em metros
	var stage := Node3D.new()
	root.add_child(stage)
	var sky := WorldEnvironment.new()
	sky.environment = Environment.new()
	sky.environment.background_mode = Environment.BG_COLOR
	sky.environment.background_color = Color("a9c3d6")
	sky.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	sky.environment.ambient_light_color = Color("c4d2e0")
	sky.environment.ambient_light_energy = 0.45
	sky.environment.tonemap_mode = Environment.TONE_MAPPER_FILMIC
	stage.add_child(sky)
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-48, 145, 0)
	sun.light_energy = 1.0
	sun.shadow_enabled = true
	stage.add_child(sun)
	var ground := MeshInstance3D.new()
	ground.mesh = PlaneMesh.new()
	ground.mesh.size = Vector2(120, 120)
	ground.material_override = StandardMaterial3D.new()
	ground.material_override.albedo_color = Color("8d8a80")
	stage.add_child(ground)
	stage.add_child(_eye)
	var z := 0.0
	var spots := {}
	var alone := {}
	var rest := []
	for i in _models.size():
		var data: Dictionary = _models[i]
		var colors: Array = data.get("colors", [data.color])
		z += float(data.sizeM[1]) * 0.5
		for n in 3: # novo, usado e velho, cada um de uma cor
			var node := MeshInstance3D.new()
			node.mesh = VehicleShape.mesh_of(data)
			node.position = Vector3(-8.5 * n, 0, z)
			stage.add_child(node)
			if n == 0:
				alone[data.id] = node
			else:
				rest.append(node)
			VehicleShape.dress(node, String(colors[n % colors.size()]), [0.0, 0.45, 0.95][n])
			VehicleShape.roll(node, 0.4 * n)
		spots[data.id] = z
		z += float(data.sizeM[1]) * 0.5 + 1.0
		var tris := 0
		for s in (VehicleShape.mesh_of(data) as ArrayMesh).get_surface_count():
			tris += VehicleShape.mesh_of(data).surface_get_array_len(s) / 3
		print("vehicle_yard: %s %d triângulos, %s" % [data.id, tris, VehicleShape.mesh_of(data).get_aabb()])
	await _shot(Vector3(15, 9, z * 0.5), Vector3(-3, 0, z * 0.5), args[0] + "/patio.png")
	await _shot(Vector3(38, 26, z * 0.5 + 12), Vector3(-6, 0, z * 0.5), args[0] + "/patio-longe.png")
	for node in rest:
		node.visible = false
	var who := NpcActor.new() # quem dirige, para ver o corpo no banco
	stage.add_child(who)
	who.setup(7, Vector2i.ZERO, -1, ActionLabels.new(), {"skin_tone": 45, "hair_tone": 70, "hair_curl": 30, "build": 50})
	who.set_detail(true)
	who.scale = Vector3.ONE * 1.5 # a figura é feita em células de 1,5 m
	for i in 60: # o corpo chega em segundo plano
		who.animate(0.05)
		await process_frame
	for id in spots:
		for other in alone:
			alone[other].visible = other == id
		if args.size() < 2 or args[1] == id:
			var ride := VehicleRider.ride_of(_models.filter(func(m): return m.id == id)[0])
			ride.roll = 0.6
			for i in 40:
				VehicleShape.roll(alone[id], 0.6)
				who.sit_in(VehicleRider.spot(alone[id], ride), alone[id].rotation.y + PI / 2.0, 0.0, ride)
				who.animate(0.05)
				await process_frame
			var far := maxf(alone[id].get_aabb().size.x, 2.4) * 0.95
			await _shot(Vector3(far * 0.75, 0.9 + far * 0.3, spots[id] + far * 0.85), Vector3(0, 0.7, spots[id]), args[0] + "/%s.png" % id)
			await _shot(Vector3(ride.at.x, 1.4, spots[id] + 3.6), Vector3(ride.at.x, 1.0, spots[id]), args[0] + "/%s-lado.png" % id)
	quit()


func _shot(from: Vector3, to: Vector3, path: String) -> void:
	_eye.look_at_from_position(from, to)
	_eye.fov = 48
	for i in 4:
		await process_frame
	await RenderingServer.frame_post_draw
	root.get_texture().get_image().save_png(path)
