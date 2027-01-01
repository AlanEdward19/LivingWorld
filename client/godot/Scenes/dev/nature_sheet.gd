extends SceneTree
## #1427: a prancha dos bichos do catálogo (`scenarios/catalog/nature.json`), para olhar a forma sem abrir um mundo:
## godot --path client/godot --script res://Scenes/dev/nature_sheet.gd -- CATALOGO.json SAIDA.png

const AnimalMesh := preload("res://Scenes/render/animal_mesh.gd")
const Grid := preload("res://Scenes/grid.gd")


func _initialize() -> void:
	_run.call_deferred()


static func camel(raw: Dictionary) -> Dictionary:
	var out := {}
	for key: String in raw:
		out[key.left(1).to_lower() + key.substr(1)] = raw[key]
	return out


func _run() -> void:
	var args := OS.get_cmdline_user_args()
	var data: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(args[0]))
	var stage := Node3D.new()
	root.add_child(stage)
	var sun := DirectionalLight3D.new()
	sun.rotation = Vector3(-0.9, 0.6, 0)
	sun.shadow_enabled = true
	stage.add_child(sun)
	var world := WorldEnvironment.new()
	world.environment = Environment.new()
	world.environment.background_mode = Environment.BG_COLOR
	world.environment.background_color = Color("9fb6c2")
	world.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	world.environment.ambient_light_color = Color("c8d2dc")
	world.environment.ambient_light_energy = 0.6
	stage.add_child(world)
	var across := 6
	var k := 0
	for known: Dictionary in data.Wildlife.Looks:
		var look := AnimalMesh.whole(camel(known.Look))
		var multi := MultiMesh.new()
		multi.transform_format = MultiMesh.TRANSFORM_3D
		multi.use_custom_data = true
		multi.use_colors = true
		multi.mesh = AnimalMesh.build(look)
		var poses := [Color(0.9, 0.2, 0, 0.1), Color(1.0, 0.3, 0, -1.0) if look.body == "bird" else Color(0, 0, 1, 0)] # andando; no ar ou deitado
		multi.instance_count = poses.size()
		var fit := 1.0 / maxf(Grid.units(float(look.lengthM)), Grid.units(float(look.wingspanM)) * 0.55)
		for i in poses.size():
			var at := Vector3((k % across) * 2.6 + i * 1.15, 0.45 * i if look.body == "bird" else 0.0, float(k / across) * 2.3)
			multi.set_instance_transform(i, Transform3D(Basis(Vector3.UP, 1.1).scaled(Vector3.ONE * fit), at))
			multi.set_instance_custom_data(i, poses[i])
			multi.set_instance_color(i, Color(0, 0, 1, 0))
		var shown := MultiMeshInstance3D.new()
		shown.multimesh = multi
		shown.material_override = AnimalMesh.material(look)
		stage.add_child(shown)
		k += 1
	var floor_mesh := MeshInstance3D.new()
	var plane := PlaneMesh.new()
	plane.size = Vector2(60, 60)
	floor_mesh.mesh = plane
	var paint := StandardMaterial3D.new()
	paint.albedo_color = Color("8f9a6a")
	floor_mesh.material_override = paint
	stage.add_child(floor_mesh)
	var camera := Camera3D.new()
	camera.fov = 40
	stage.add_child(camera)
	camera.look_at_from_position(Vector3(7.2, 8.5, 15.5), Vector3(7.2, 0.0, 3.6))
	for frame in 20:
		await process_frame
	root.get_texture().get_image().save_png(args[1])
	quit()
