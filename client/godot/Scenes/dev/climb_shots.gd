extends SceneTree
## #953: as fotos da escalada: casa térrea e sobrado, de dia e de noite: agarrado e subindo (de lado, de perto e de longe), a quina do beiral na ida e
## na volta, parado e andando no telhado de duas águas. Precisa de placa.
## Uso: bash scripts/godot-dev.sh --path client/godot --script res://Scenes/dev/climb_shots.gd -- <pasta de saída>

const ClimbScene := preload("res://Scenes/dev/climb_scene.gd")
const HOUSES := {"terrea": ["gable", 1], "sobrado": ["gable", 2]}
const WANT := {"agarrado": [2, 0.8], "subindo": [3, 0.3], "beiral": [4, 0.12], "andando": [5, 0.4], "parado": [6, 0.5], "voltando": [8, 0.45]} ## momento -> [trecho de `ClimbScene.play`, segundos nele]
const VIEWS := {"lado": Vector3(2.4, 0.2, 0.25), "perto": Vector3(1.5, 0.5, 1.9), "longe": Vector3(6.0, 2.5, 7.5)} ## a câmera, a partir do corpo


func _init() -> void:
	await process_frame
	var args := OS.get_cmdline_user_args()
	var out: String = args[0] if not args.is_empty() else "user://escalada"
	DirAccess.make_dir_recursive_absolute(out)
	root.size = Vector2i(1280, 720)
	var sun := DirectionalLight3D.new()
	sun.rotation = Vector3(-0.85, 0.7, 0)
	sun.shadow_enabled = true
	root.add_child(sun)
	var sky := WorldEnvironment.new()
	sky.environment = Environment.new()
	sky.environment.background_mode = Environment.BG_COLOR
	sky.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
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
			scene.play(Vector2(13.0, 14.0), Vector2(0, 1), Vector2(13.0, 10.8), func(_name: String, i: int, k: int) -> bool: return k == want[0] and i >= int(want[1] * 60.0))
			var body: Vector3 = scene.actor.power.drawn_at() + Vector3(0, 0.6, 0)
			for night in [false, true]:
				sun.light_energy = 0.12 if night else 1.1
				sun.light_color = Color("9db4e0") if night else Color("fff1dc")
				sky.environment.background_color = Color("0d1526") if night else Color("9fc3dd")
				sky.environment.ambient_light_color = Color("5f78ad") if night else Color("c9d6e2")
				sky.environment.ambient_light_energy = 0.45 if night else 0.7
				for view in VIEWS:
					camera.position = body + VIEWS[view]
					camera.look_at(body)
					for _i in 3:
						await process_frame
					await RenderingServer.frame_post_draw
					var path := "%s/%s-%s-%s-%s.png" % [out, house, moment, view, "noite" if night else "dia"]
					root.get_texture().get_image().save_png(path)
					print("foto: ", path)
			scene.free_all()
	quit()
