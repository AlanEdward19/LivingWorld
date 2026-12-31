extends SceneTree
## #1371: as fotos do castelo-escola e da rua escondida (`render/arcane_forms.gd`), de dia e de noite, para escolher o estilo. Precisa de placa.
## Uso: bash scripts/godot-dev.sh --path client/godot --script res://Scenes/dev/arcane_shots.gd -- <pasta> [castle|street|all] [sementes, ex.: 1,2,3]

const Arcane := preload("res://Scenes/render/arcane_forms.gd")
const Solid := preload("res://Scenes/render/solid_material.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")

var camera := Camera3D.new()
var sun := DirectionalLight3D.new()
var sky := WorldEnvironment.new()


func _init() -> void:
	await process_frame
	var args := OS.get_cmdline_user_args()
	var out: String = args[0] if not args.is_empty() else "user://arcano"
	var what: String = args[1] if args.size() > 1 else "all"
	var seeds: Array = Array((args[2] if args.size() > 2 else "1").split(","))
	DirAccess.make_dir_recursive_absolute(out)
	root.size = Vector2i(1600, 900)
	root.msaa_3d = Viewport.MSAA_4X
	sun.shadow_enabled = true
	sun.directional_shadow_max_distance = 220.0
	root.add_child(sun)
	var env := Environment.new()
	env.background_mode = Environment.BG_SKY
	env.sky = Sky.new()
	env.sky.sky_material = ProceduralSkyMaterial.new()
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.tonemap_mode = Environment.TONE_MAPPER_FILMIC
	env.glow_enabled = true
	sky.environment = env
	root.add_child(sky)
	var ground := MeshInstance3D.new()
	ground.mesh = PlaneMesh.new()
	ground.mesh.size = Vector2(900, 900)
	ground.position.y = -0.6
	ground.material_override = Solid.make(Detail.GRASS, Color("86a35f"))
	root.add_child(ground)
	camera.fov = 48
	root.add_child(camera)
	camera.make_current()
	for _i in 200: # o relevo das paredes é pintado em outro fio
		if Detail.ready():
			break
		await create_timer(0.05).timeout
	for word: String in seeds:
		if what != "street":
			var made := _show(Arcane.castle(int(word)))
			await _shoot(out, "castelo-%s-frente" % word, Vector3(40, 24, 104), Vector3(0, 24, 0))
			if seeds.size() == 1:
				await _shoot(out, "castelo-%s-alto" % word, Vector3(-74, 56, 62), Vector3(0, 21, 0))
				await _shoot(out, "castelo-%s-chegada" % word, Vector3(6, 2.2, 74), Vector3(0, 24, 0))
			made.free()
		if what != "castle":
			var made := _show(Arcane.street(int(word)))
			await _shoot(out, "rua-%s-dentro" % word, Vector3(-0.6, 3.2, -1.0), Vector3(2.4, 5.4, -24))
			if seeds.size() == 1:
				await _shoot(out, "rua-%s-entrada" % word, Vector3(0.5, 2.4, 15), Vector3(0.5, 6.0, -10))
				await _shoot(out, "rua-%s-alto" % word, Vector3(-1, 30, 22), Vector3(1, 3, -24))
			made.free()
	quit()


func _show(meshes: Dictionary) -> Node3D:
	var node := Node3D.new()
	var body := MeshInstance3D.new()
	body.mesh = meshes.body
	body.material_override = Solid.make()
	node.add_child(body)
	var glow := MeshInstance3D.new()
	glow.name = "Glow"
	glow.mesh = meshes.glow
	var lit := StandardMaterial3D.new()
	lit.vertex_color_use_as_albedo = true
	lit.vertex_color_is_srgb = true
	lit.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	glow.material_override = lit
	glow.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.add_child(glow)
	root.add_child(node)
	print("triângulos: ", (meshes.body as ArrayMesh).get_faces().size() / 3, " + ", (meshes.glow as ArrayMesh).get_faces().size() / 3)
	return node


func _shoot(out: String, name: String, from: Vector3, to: Vector3) -> void:
	camera.position = from
	camera.look_at(to)
	for night: bool in [false, true]:
		var paint := sky.environment.sky.sky_material as ProceduralSkyMaterial
		sun.rotation = Vector3(-0.7, 0.75, 0)
		sun.light_energy = 0.3 if night else 0.95
		sun.light_color = Color("9db4e0") if night else Color("fff0d6")
		paint.sky_top_color = Color("0b1330") if night else Color("4f8fc4")
		paint.sky_horizon_color = Color("2b3560") if night else Color("cfe3ea")
		paint.ground_horizon_color = paint.sky_horizon_color
		paint.ground_bottom_color = paint.sky_horizon_color
		sky.environment.ambient_light_color = Color("5f78ad") if night else Color("cbd9e6")
		sky.environment.ambient_light_energy = 0.6 if night else 0.42
		for node in root.find_children("Glow", "MeshInstance3D", true, false):
			((node as MeshInstance3D).material_override as StandardMaterial3D).albedo_color = Color.WHITE if night else Color(0.62, 0.62, 0.62)
		for _i in 4:
			await process_frame
		await RenderingServer.frame_post_draw
		root.get_texture().get_image().save_png("%s/%s-%s.png" % [out, name, "noite" if night else "dia"])
