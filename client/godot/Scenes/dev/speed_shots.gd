extends SceneTree
## #1164: os vídeos da corrida extrema. "chuva": anda, dispara com o mundo a 0,1×, freia. "rastro": outro corredor passa por quem está parado. Precisa de placa.
## Uso: bash scripts/godot-dev.sh --path client/godot --script res://Scenes/dev/speed_shots.gd -- <pasta de saída>

const Scene := preload("res://Scenes/dev/speed_scene.gd")
const Grid := preload("res://Scenes/grid.gd")
const DT := 1.0 / 30.0

var out := ""
var camera: Camera3D


func _init() -> void:
	await process_frame
	var args := OS.get_cmdline_user_args()
	out = args[0] if not args.is_empty() else "user://corrida"
	DirAccess.make_dir_recursive_absolute(out)
	root.size = Vector2i(960, 540)
	_stage()
	await _rain()
	await _streak()
	quit()


func _rain() -> void:
	var scene := Scene.new()
	scene.build(self)
	var runner = scene.add(1, Vector2(2, 8))
	for i in 5:
		var other = scene.add(i + 2, Vector2(9 + i * 6, 8.0 + (1.6 if i % 2 == 0 else -1.6)))
		other.rotation.y = i
	var frames: Array = []
	for i in 210:
		var t := i * DT
		var running := t >= 1.0 and t < 5.0
		scene.run(Vector2.RIGHT if t < 5.6 else Vector2.ZERO, 22.0 if running else 1.4, 0.1 if running else 1.0, DT)
		var near: float = scene.rig.speed_near
		camera.fov = 60.0 + scene.rig.speed_fov
		camera.position = runner.position + Vector3(-3.2 * (1.0 - 0.18 * near), 1.7, 0.5)
		camera.look_at(runner.position + Vector3(1.5, 0.8, 0))
		scene.world_view.weather.follow(runner.position, 6.0, 1.0)
		await _shot("chuva", i, frames, [20, 45, 75, 120, 152, 185])
	_strip("chuva", frames)
	scene.free_all()


func _streak() -> void:
	var scene := Scene.new()
	scene.build(self, "")
	scene.add(1, Vector2(9, 10))
	var other = scene.add(2, Vector2(1, 6))
	scene.add(3, Vector2(12, 4.5))
	scene.world_view.npcs.streaks_wanted.call()
	var streaks = scene.world_view.npcs.streaks
	var frames: Array = []
	for i in 60:
		var passing := i >= 10 and i < 40
		other.routed = passing
		other.stepping = passing
		streaks.observe(2, other, passing)
		if passing:
			other.position.x += Grid.units(20.0) * DT
			other.rotation.y = PI / 2.0
		scene.run(Vector2.ZERO, 0.0, 1.0, DT)
		streaks.step(i * DT)
		camera.fov = 60.0
		camera.position = Vector3(8.4, 2.2, 12.5) * Vector3(Grid.CELL, 1, Grid.CELL)
		camera.look_at(Vector3(9, 0.6, 6) * Vector3(Grid.CELL, 1, Grid.CELL))
		await _shot("rastro", i, frames, [5, 14, 18, 22, 28, 50])
	_strip("rastro", frames)
	scene.free_all()


func _shot(name: String, i: int, frames: Array, keep: Array) -> void:
	await process_frame
	await RenderingServer.frame_post_draw
	var picture := root.get_texture().get_image()
	picture.convert(Image.FORMAT_RGB8)
	picture.save_jpg("%s/%s-%03d.jpg" % [out, name, i])
	if i in keep:
		picture.resize(480, 270)
		frames.append(picture)


func _strip(name: String, frames: Array) -> void:
	var strip := Image.create(1440, 540, false, Image.FORMAT_RGB8)
	for i in frames.size():
		strip.blit_rect(frames[i], Rect2i(0, 0, 480, 270), Vector2i(480 * (i % 3), 270 * (i / 3)))
	strip.save_png("%s/tira-%s.png" % [out, name])
	print("tira: ", name)


func _stage() -> void:
	var sun := DirectionalLight3D.new()
	sun.rotation = Vector3(-0.85, 0.7, 0)
	sun.shadow_enabled = true
	root.add_child(sun)
	var sky := WorldEnvironment.new()
	sky.environment = Environment.new()
	sky.environment.background_mode = Environment.BG_COLOR
	sky.environment.background_color = Color("8fa3b3")
	sky.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	sky.environment.ambient_light_color = Color("c9d6e2")
	sky.environment.ambient_light_energy = 0.7
	root.add_child(sky)
	_block(Vector3(400, 0.02, 400), Vector3(0, -0.01, 0), Color("6f8a55"))
	for i in 24:
		_block(Vector3(0.12, 1.1, 0.12), Vector3(i * 3.0, 0.55, 14.5 * Grid.CELL), Color("7a5a3a"))
		if i % 4 == 0:
			_block(Vector3(3, 2.6, 2), Vector3(i * 3.0, 1.3, 2.0 * Grid.CELL), Color("c8b48c"))
	camera = Camera3D.new()
	root.add_child(camera)
	camera.make_current()


func _block(size: Vector3, at: Vector3, color: Color) -> void:
	var node := MeshInstance3D.new()
	node.mesh = BoxMesh.new()
	node.mesh.size = size
	node.mesh.material = StandardMaterial3D.new()
	node.mesh.material.albedo_color = color
	node.position = at
	root.add_child(node)
