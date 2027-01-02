extends SceneTree
## #1371: as vestes do mundo mágico no corpo das pessoas, lado a lado (frente, costas e de longe). Precisa de placa (ou do Vulkan por software).
## Uso: bash scripts/godot-dev.sh --path client/godot --script res://Scenes/dev/garb_shots.gd -- <pasta>

const Actor := preload("res://Scenes/npc_actor.gd")
const Body := preload("res://Scenes/people/person_skin.gd")
const Garb := preload("res://Scenes/people/mage_garb.gd")
const ROBES := [ # nome, pano, enfeite, chapéu, capa, cachecol, idade, mulher
	["4b3f8f", "e6c25a", "pointed", true, "", 72, false], ["1d1b24", "a8321f", "pointed", true, "e8a23a", 11, false], ["1d1b24", "2f6b3a", "pointed", true, "d8c48a", 14, true],
	["1d1b24", "2a5fa0", "", true, "cfe0ee", 16, true], ["0d0d12", "5c6470", "hood", true, "", 40, false], ["2f5a3a", "c9d48a", "wide", true, "", 53, true], ["8a4b2a", "e8c26b", "pointed", false, "", 35, false], ["3a1b2a", "c8a24a", "wide", true, "", 46, false]]


func _init() -> void:
	await process_frame
	var args := OS.get_cmdline_user_args()
	var out: String = args[0] if not args.is_empty() else "user://vestes"
	DirAccess.make_dir_recursive_absolute(out)
	root.size = Vector2i(1600, 800)
	root.msaa_3d = Viewport.MSAA_4X
	var world := Environment.new()
	world.background_mode = Environment.BG_COLOR
	world.background_color = Color("8fa0a8")
	world.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	world.ambient_light_color = Color("c9d4dc")
	world.ambient_light_energy = 0.8
	var air := WorldEnvironment.new(); air.environment = world; root.add_child(air)
	var sun := DirectionalLight3D.new(); sun.rotation = Vector3(-0.8, 0.5, 0); sun.shadow_enabled = true; root.add_child(sun)
	var camera := Camera3D.new(); camera.fov = 30.0; root.add_child(camera)
	var people := []
	for i in ROBES.size():
		var r: Array = ROBES[i]
		var actor := Actor.new()
		root.add_child(actor)
		actor.setup(i + 20, Vector2i.ZERO, 5, null, {})
		actor.apply_observable({"stage": "Child" if r[5] < 15 else ("Elder" if r[5] > 64 else "Adult"), "age": r[5], "sex": "Female" if r[6] else "Male", "height_cm": 148 if r[5] < 15 else 172, "profession_name": "Lavrador"})
		actor.set_detail(true)
		actor.position = Vector3((i - ROBES.size() * 0.5 + 0.5) * 0.85, 0, 0)
		Garb.tell(actor, {"garb": Garb.read({"cloth": r[0], "trim": r[1], "hat": r[2], "cape": r[3], "scarf": r[4]})})
		people.append(actor)
	for _i in 5:
		await process_frame
	for actor in people:
		Body.put_on(actor)
	for view: Array in [["frente", Vector3(0, 1.1, 6.0), 0], ["lado", Vector3(5.4, 1.5, 4.0), 0], ["costas", Vector3(0, 1.3, -6.0), 0], ["medio", Vector3(0, 1.3, 8.0), 1], ["longe", Vector3(0, 1.3, 8.0), 2]]:
		for actor in people:
			actor.skin.refit(view[2], true)
			actor.skin.pinned = true
		camera.position = view[1]
		camera.look_at(Vector3(0, 0.75, 0))
		for _i in 4:
			await process_frame
		root.get_texture().get_image().save_png("%s/%s.png" % [out, view[0]])
	quit()
