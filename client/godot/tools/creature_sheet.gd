extends Node3D
## #1370: a folha das criaturas de um pacote, paradas, de frente e de lado, para quem desenha uma ver o que fez:
## godot --path . res://tools/creature_sheet.tscn -- pack=<arquivo do pacote> out=<png> [only=a,b]

const CreatureMesh := preload("res://Scenes/power/creature_mesh.gd")
const STEP := 2.7


func _ready() -> void:
	var args := {"pack": "", "out": "/tmp/creatures.png", "only": "", "turn": "0.5"}
	for arg in OS.get_cmdline_user_args():
		args[arg.get_slice("=", 0)] = arg.substr(arg.find("=") + 1)
	var raw: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(args.pack))
	var shown: Array = raw.get("blocks", {}).get("Presentation", raw).forms.filter(func(f) -> bool: return f.has("creature") and (args.only == "" or f.id in args.only.split(",")))
	var env := WorldEnvironment.new()
	env.environment = Environment.new()
	env.environment.background_mode = Environment.BG_COLOR
	env.environment.background_color = Color("8fb0cc")
	env.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.environment.ambient_light_color = Color("cfdcec")
	env.environment.ambient_light_energy = 0.45
	env.environment.tonemap_mode = Environment.TONE_MAPPER_FILMIC
	add_child(env)
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-42, 28, 0)
	sun.light_energy = 0.85
	sun.shadow_enabled = true
	add_child(sun)
	var floor_ := MeshInstance3D.new()
	floor_.mesh = PlaneMesh.new()
	floor_.mesh.size = Vector2(80, 80)
	var ground := StandardMaterial3D.new()
	ground.albedo_color = Color("5f7a55")
	floor_.material_override = ground
	add_child(floor_)
	var columns := ceili(sqrt(shown.size() * 1.6))
	for i in shown.size():
		var errors: Array = []
		var began := Time.get_ticks_msec()
		var data := CreatureMesh.read(shown[i].creature, shown[i].id, errors)
		var body := CreatureMesh.of(data, true)
		print("%s: %d vértices, %d ms, %.2f m %s" % [shown[i].id, body.mesh.surface_get_array_len(0), Time.get_ticks_msec() - began, body.tall, errors])
		var node := MeshInstance3D.new()
		node.mesh = body.mesh
		node.position = Vector3((i % columns - (columns - 1) * 0.5) * STEP, 0, (i / columns) * 4.6)
		node.rotation.y = float(args.turn)
		add_child(node)
		var skel := RenderingServer.skeleton_create()
		RenderingServer.skeleton_allocate_data(skel, body.bones.size())
		for b in body.bones.size():
			RenderingServer.skeleton_bone_set_transform(skel, b, Transform3D())
		RenderingServer.instance_attach_skeleton(node.get_instance(), skel)
	var rows := ceili(float(shown.size()) / columns)
	var cam := Camera3D.new()
	cam.projection = Camera3D.PROJECTION_ORTHOGONAL
	cam.size = maxf(rows * 2.75 + 0.4, columns * STEP * 0.62)
	add_child(cam)
	cam.position = Vector3(0, 0.9, (rows - 1) * 2.3) + Vector3(0, 0.5, 0.87) * 40.0
	cam.look_at(Vector3(0, 0.9, (rows - 1) * 2.3))
	for _i in 6:
		await get_tree().process_frame
	await RenderingServer.frame_post_draw
	get_viewport().get_texture().get_image().save_png(args.out)
	get_tree().quit()
