extends SceneTree
## #953: as fotos da escalada: casa térrea e sobrado, quatro momentos (agarrado, subindo, passando o beiral, em pé no telhado), de perto e de longe.
## Precisa de placa. Uso: bash scripts/godot-dev.sh --path client/godot --script res://Scenes/dev/climb_shots.gd -- <pasta de saída>

const ClimbScene := preload("res://Scenes/dev/climb_scene.gd")
const HOUSES := {"terrea": ["cottage", 1], "sobrado": ["gable", 2]}
const WANT := {"subindo": ["subindo", 1, 0.55], "agarrado": ["agarrado", 2, 0.8], "beiral": ["beiral", 4, 0.12], "telhado": ["em pé", 6, 0.8]} ## momento -> [nome, trecho, segundos nele]


func _init() -> void:
	await process_frame
	var out: String = OS.get_cmdline_user_args()[0] if not OS.get_cmdline_user_args().is_empty() else "user://escalada"
	DirAccess.make_dir_recursive_absolute(out)
	root.size = Vector2i(1280, 720)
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
	ground.position = Vector3(13, 0, 13)
	var grass := StandardMaterial3D.new()
	grass.albedo_color = Color("7d9a5e")
	ground.material_override = grass
	root.add_child(ground)
	var camera := Camera3D.new()
	camera.fov = 45
	root.add_child(camera)
	camera.make_current()
	for house in HOUSES:
		for moment in WANT:
			var scene := ClimbScene.new()
			scene.build(self, HOUSES[house][0], HOUSES[house][1], Vector2i(6, 4))
			var want: Array = WANT[moment]
			var foot := Vector2(13.0, 14.0)
			scene.play(foot, Vector2(0, 1), Vector2(13.0, 12.6), func(_name: String, i: int, k: int) -> bool: return k == want[1] and i >= int(want[2] * 60.0))
			var body: Vector3 = scene.actor.power.drawn_at() + Vector3(0, 0.6, 0)
			for far in [false, true]:
				camera.position = body + (Vector3(2.0, 0.5, 1.5) if not far else Vector3(6.0, 2.5, 7.5))
				camera.look_at(body)
				for _i in 4:
					await process_frame
				await RenderingServer.frame_post_draw
				var path := "%s/%s-%s-%s.png" % [out, house, moment, "longe" if far else "perto"]
				root.get_texture().get_image().save_png(path)
				print("foto: ", path)
			scene.free_all()
	quit()
