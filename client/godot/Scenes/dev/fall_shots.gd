extends SceneTree
## #1192: os vídeos de quem é derrubado: golpe forte, explosão com cinco pessoas, batida de carro, queda de telhado e vendaval. Grava os quadros de cada
## cena e uma tira com seis momentos. Precisa de placa.
## Uso: bash scripts/godot-dev.sh --path client/godot --script res://Scenes/dev/fall_shots.gd -- <pasta de saída>

const Fall := preload("res://Scenes/dev/fall_scene.gd")
const Grid := preload("res://Scenes/grid.gd")
const MOMENTS: Array[float] = [0.12, 0.35, 0.7, 1.6, 3.2, 4.0]


func _init() -> void:
	await process_frame
	var args := OS.get_cmdline_user_args()
	var out: String = args[0] if not args.is_empty() else "user://queda"
	DirAccess.make_dir_recursive_absolute(out)
	root.size = Vector2i(960, 540)
	var sun := DirectionalLight3D.new()
	sun.rotation = Vector3(-0.85, 0.7, 0)
	sun.shadow_enabled = true
	root.add_child(sun)
	var sky := WorldEnvironment.new()
	sky.environment = Environment.new()
	sky.environment.background_mode = Environment.BG_COLOR
	sky.environment.background_color = Color("9fc3dd")
	sky.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	sky.environment.ambient_light_color = Color("c9d6e2")
	sky.environment.ambient_light_energy = 0.7
	root.add_child(sky)
	var ground := MeshInstance3D.new()
	ground.mesh = PlaneMesh.new()
	ground.mesh.size = Vector2(80, 80)
	var grass := StandardMaterial3D.new()
	grass.albedo_color = Color("7d9a5e")
	ground.material_override = grass
	root.add_child(ground)
	var camera := Camera3D.new()
	camera.fov = 45
	root.add_child(camera)
	camera.make_current()
	for name in ["golpe", "explosao", "carro", "telhado", "vendaval"]:
		var scene := Fall.new()
		scene.build(self)
		var from := Vector3(1.0, 2.0, 5.5)
		var center := Vector3(6.0, 0.4, 5.0)
		var hits: Array = []
		match name:
			"golpe":
				scene.add(1, Vector2(5.0, 5.0), 175, {}, -PI / 2.0)
				hits = [[1, Vector2(1, 0), 5.5, {}]]
			"explosao":
				from = Vector3(0.5, 4.0, 8.0)
				for i in 5:
					var way := Vector2.from_angle(TAU * i / 5.0 + 0.3)
					scene.add(i + 1, Vector2(6, 5) + way * (1.0 + 0.35 * i), 175 - 12 * i, {}, i * 1.7)
					hits.append([i + 1, way, 8.0 - 1.5 * i, {"how": "throw" if i < 3 else ("fall" if i == 3 else "stagger"), "cause": "estouro"}])
			"carro":
				from = Vector3(0.5, 2.0, 6.5)
				scene.add(1, Vector2(4.0, 5.0))
				_box(scene, AABB(Vector3(8.2, 0, 3), Vector3(0.4, 1.6, 4)))
				hits = [[1, Vector2(1, 0), 9.0, {"cause": "veiculo", "wall_at": 3.8}]]
			"telhado":
				from = Vector3(0.5, 1.5, 7.0)
				center.y = 1.0
				scene.add(1, Vector2(5.0, 5.0), 175, {}, 0.8)
				hits = [[1, Vector2(1, 0.1), 2.8, {"height": 3.0, "how": "fall"}]]
			"vendaval":
				for i in 3:
					scene.add(i + 1, Vector2(4.5 + i * 1.3, 4.6 + 0.5 * (i % 2)), 175 - i * 25, {}, 1.0 + i)
					hits.append([i + 1, Vector2(1, 0.15), 2.9 + 0.8 * i, {"how": "fall" if i < 2 else "throw", "cause": "vento"}])
		camera.position = center + from
		camera.look_at(center)
		for hit in hits:
			scene.hit(hit[0], hit[1], hit[2], hit[3])
		var strip := Image.create(960 * 3 / 2, 540, false, Image.FORMAT_RGB8)
		var start := scene.clock
		var shot := 0
		var n := 0
		while scene.clock < start + 4600.0:
			scene.frame(1.0 / 30.0)
			await process_frame
			await RenderingServer.frame_post_draw
			var picture := root.get_texture().get_image()
			picture.convert(Image.FORMAT_RGB8)
			picture.save_jpg("%s/%s-%03d.jpg" % [out, name, n])
			n += 1
			if shot < MOMENTS.size() and scene.clock >= start + MOMENTS[shot] * 1000.0:
				picture.resize(480, 270)
				strip.blit_rect(picture, Rect2i(0, 0, 480, 270), Vector2i(480 * (shot % 3), 270 * (shot / 3)))
				shot += 1
		strip.save_png("%s/tira-%s.png" % [out, name])
		print("tira: ", name)
		scene.free_all()
		for box in get_nodes_in_group("fall_wall"):
			box.queue_free()
	quit()


func _box(scene, box: AABB) -> void:
	scene.walls.append(box)
	var node := MeshInstance3D.new()
	node.mesh = BoxMesh.new()
	node.mesh.size = box.size
	node.position = box.get_center()
	node.add_to_group("fall_wall")
	root.add_child(node)
