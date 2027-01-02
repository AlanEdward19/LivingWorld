extends SceneTree
## #1361: fotos dos raios de quem joga, de lado: correndo, 0,5 s depois de parar e voando, com o mundo a 7%. Uso: -- <pasta>
const Scene := preload("res://Scenes/dev/speed_scene.gd")
const Look := preload("res://Scenes/speed/speed_look.gd")
const Shots := preload("res://Scenes/dev/speed_shots.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const SCALE := 0.07


func _init() -> void:
	await process_frame
	var out: String = OS.get_cmdline_user_args()[0]
	DirAccess.make_dir_recursive_absolute(out)
	root.size = Vector2i(960, 540)
	var camera := Camera3D.new()
	root.add_child(camera)
	camera.make_current()
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-50, 30, 0)
	root.add_child(sun)
	var env := WorldEnvironment.new()
	env.environment = Environment.new()
	env.environment.background_mode = Environment.BG_COLOR
	env.environment.background_color = Color("56646f")
	env.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.environment.ambient_light_color = Color("c9d6e2")
	root.add_child(env)
	var floor_ := MeshInstance3D.new()
	floor_.mesh = PlaneMesh.new()
	floor_.mesh.size = Vector2(300, 60)
	floor_.material_override = StandardMaterial3D.new()
	floor_.material_override.albedo_color = Color("6d7f52")
	root.add_child(floor_)
	for name: String in ["corre", "para", "voa"]:
		var scene := Scene.new()
		scene.look = Look.parse(Shots.ARC)
		scene.build(self, "")
		var actor = scene.add(1, Vector2(2, 8))
		actor.apply_observable({"stage": "Child", "age": 8, "sex": "Male", "height_cm": 125})
		if name == "voa":
			actor.power = PowerBody.new(actor)
		var stop := name == "para"
		for i in (150 if stop else 120):
			scene.run(Vector2.RIGHT if not stop or i < 120 else Vector2.ZERO, 260.0 if not stop or i < 120 else 0.0, SCALE)
			if name == "voa":
				actor.power.lift = 3.0
			camera.position = actor.position + Vector3(-1.2, 1.0 + (3.0 * actor.scale.y if name == "voa" else 0.0), 3.6)
			camera.look_at(camera.position + Vector3(0, -0.1, -1))
			await process_frame
		await RenderingServer.frame_post_draw
		root.get_texture().get_image().save_png("%s/%s.png" % [out, name])
		scene.free_all()
		await process_frame
	quit()
