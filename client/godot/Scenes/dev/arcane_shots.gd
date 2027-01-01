extends SceneTree
## #1371: as fotos dos lugares do mundo escondido (`render/arcane_*.gd`), para escolher o estilo. Precisa de placa (ou do Vulkan por software).
## Uso: bash scripts/godot-dev.sh --path client/godot --script res://Scenes/dev/arcane_shots.gd -- <pasta> <castle|street|village|prison|council|forest|pitch> [sementes, ex.: 1,2,3] [vistas, ex.: frente,cais]

const Castle := preload("res://Scenes/render/arcane_castle.gd")
const Solid := preload("res://Scenes/render/solid_material.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")
const Places := preload("res://Scenes/render/arcane_places.gd")
const Wilds := preload("res://Scenes/render/arcane_wilds.gd")

## Cada vista: de onde, para onde, campo de visão e a hora (day, dusk, night, storm).
const VIEWS := {
	"castle": {"frente": [Vector3(130, 7, 300), Vector3(4, 80, 0), 42.0, "dusk"], "noite": [Vector3(-170, 9, 280), Vector3(0, 80, 0), 42.0, "night"],
		"alto": [Vector3(-230, 175, 250), Vector3(0, 72, 0), 42.0, "day"], "cais": [Vector3(120, 4, 200), Vector3(0, 92, 0), 50.0, "dusk"]},
	"street": {"dentro": [Vector3(0, 1.8, 0), Vector3(1.0, 9.0, -40), 62.0, "lane"], "noite": [Vector3(0, 1.8, -14), Vector3(1.0, 9, -60), 60.0, "night"],
		"cofre": [Vector3(0, 1.8, -70), Vector3(0, 13.0, -112), 70.0, "lane"]},
	"village": {"rua": [Vector3(0, 2.6, 12), Vector3(0, 8, -40), 56.0, "night"], "alto": [Vector3(-40, 44, 84), Vector3(10, 26, -80), 48.0, "dusk"]},
	"prison": {"mar": [Vector3(110, 5, 210), Vector3(0, 66, 0), 50.0, "storm"], "dentro": [Vector3(14, 12, 40), Vector3(-4, 62, -14), 78.0, "storm"]},
	"council": {"chao": [Vector3(0, 2.2, 27), Vector3(0, 21, 0), 74.0, "inside"], "alto": [Vector3(19, 37, 19), Vector3(-3, 10, -3), 70.0, "inside"]},
	"forest": {"trilha": [Vector3(0, 2.0, 24), Vector3(0, 8.5, -20), 62.0, "mist"]},
	"pitch": {"campo": [Vector3(-58, 34, 74), Vector3(6, 17, -6), 58.0, "day"], "chao": [Vector3(0, 2.4, 44), Vector3(0, 24, -20), 66.0, "dusk"]},
}
const HOURS := { # sol, cor do sol, alto do céu, horizonte, luz de volta, neblina, vidro
	"day": [Vector3(-0.72, 0.9, 0), 1.35, "fff0d6", "4f86b8", "c9dbe2", "b9cad8", 0.55, 0.00028, 0.7],
	"dusk": [Vector3(-0.2, 0.95, 0), 1.5, "ffb06a", "39508a", "f0b48a", "8f93b8", 0.6, 0.00045, 1.15],
	"night": [Vector3(-0.6, -0.7, 0), 0.32, "9db4e0", "060c22", "24345e", "3f5688", 0.55, 0.0006, 1.1],
	"storm": [Vector3(-0.55, 2.3, 0), 1.0, "c3d6da", "161c23", "9fb0b0", "7f929c", 0.8, 0.0007, 1.6],
	"lane": [Vector3(-0.9, 0.6, 0), 0.5, "ffb98a", "39508a", "c98f7c", "8d8fae", 0.75, 0.0012, 0.95],
	"inside": [Vector3(-1.2, 0.4, 0), 0.55, "ffe2b8", "1a1512", "2a211a", "c0a184", 0.75, 0.0022, 1.1],
	"mist": [Vector3(-0.65, 2.7, 0), 1.5, "bfd8ff", "131c2a", "4d6a7a", "4d6a7c", 0.55, 0.019, 1.4],
}

var camera := Camera3D.new()
var sun := DirectionalLight3D.new()
var env := Environment.new()
var glass := StandardMaterial3D.new()
var lamps: Array[OmniLight3D] = []


func _init() -> void:
	await process_frame
	var args := OS.get_cmdline_user_args()
	var out: String = args[0] if not args.is_empty() else "user://arcano"
	var what: String = args[1] if args.size() > 1 else "castle"
	var seeds := (args[2] if args.size() > 2 else "1").split(",")
	var wanted: Array = Array(args[3].split(",")) if args.size() > 3 else (VIEWS[what] as Dictionary).keys()
	DirAccess.make_dir_recursive_absolute(out)
	root.size = Vector2i(1600, 900)
	root.msaa_3d = Viewport.MSAA_4X
	_stage()
	var stone := Solid.make()
	for _i in 200: # o relevo das paredes é pintado em outro fio
		if Detail.ready():
			break
		await create_timer(0.05).timeout
	if what == "village":
		Detail.weather(0.0, 0.85)
	for word: String in seeds:
		var from := Time.get_ticks_msec()
		var meshes: Dictionary = Castle.castle_school(int(word)) if what == "castle" else _place(what, int(word))
		print("%s %s: triângulos %d + %d, %d ms" % [what, word, (meshes.body as ArrayMesh).surface_get_array_len(0) / 3, (meshes.glow as ArrayMesh).surface_get_array_len(0) / 3, Time.get_ticks_msec() - from])
		_bend = meshes.get("bend", 0.0)
		var node := Node3D.new()
		var body := MeshInstance3D.new()
		body.mesh = meshes.body
		body.material_override = stone
		node.add_child(body)
		var glow := MeshInstance3D.new()
		glow.mesh = meshes.glow
		glow.material_override = glass
		glow.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		node.add_child(glow)
		for at: Vector3 in meshes.lights:
			var lamp := OmniLight3D.new()
			lamp.position = at
			lamp.omni_range = 60.0 if what == "prison" and at.y > 60.0 else 12.0
			lamp.light_color = Color("a9d6d2") if what in ["prison", "forest"] else Color("ffb765")
			node.add_child(lamp)
			lamps.append(lamp)
		if what == "village": # a escola, ao longe, no monte dela
			var school: Dictionary = Castle.castle_school(int(word), false)
			for part: Array in [[school.body, stone], [school.glow, glass]]:
				var piece := MeshInstance3D.new()
				piece.mesh = part[0]
				piece.material_override = part[1]
				piece.position = Vector3(20, 14, -420)
				node.add_child(piece)
		root.add_child(node)
		for view: String in wanted:
			await _shoot("%s/%s-%s-%s.png" % [out, what, word, view], VIEWS[what][view], what)
		lamps.clear()
		node.free()
	quit()


func _place(what: String, word: int) -> Dictionary:
	match what:
		"street": return Places.street(word)
		"village": return Places.village(word)
		"council": return Wilds.council(word)
		"forest": return Wilds.forest(word)
		"pitch": return Wilds.pitch(word)
	return Places.prison(word)


func _stage() -> void:
	sun.shadow_enabled = true
	sun.directional_shadow_max_distance = 700.0
	root.add_child(sun)
	env.background_mode = Environment.BG_SKY
	env.sky = Sky.new()
	env.sky.sky_material = ProceduralSkyMaterial.new()
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.tonemap_mode = Environment.TONE_MAPPER_ACES
	env.glow_enabled = true
	env.glow_intensity = 0.7
	env.ssao_enabled = true
	env.ssao_radius = 3.0
	env.ssr_enabled = true
	env.fog_enabled = true
	env.fog_aerial_perspective = 0.4
	env.fog_sky_affect = 0.25
	env.fog_sun_scatter = 0.25
	var sky := WorldEnvironment.new()
	sky.environment = env
	root.add_child(sky)
	glass.vertex_color_use_as_albedo = true
	glass.vertex_color_is_srgb = true
	glass.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	var stars := Image.create(2048, 1024, false, Image.FORMAT_RGB8)
	var dice := RandomNumberGenerator.new()
	dice.seed = 5
	for _i in 2600:
		var far := dice.randf()
		stars.set_pixel(dice.randi() % 2048, int(pow(dice.randf(), 1.3) * 560.0), Color(0.8, 0.86, 1.0) * (0.25 + 0.75 * far * far))
	_stars = ImageTexture.create_from_image(stars)
	root.add_child(camera)
	camera.far = 4000.0
	camera.make_current()


var _water: MeshInstance3D
var _stars: ImageTexture
var _bend := 0.0


func _shoot(path: String, view: Array, what: String) -> void:
	if _water == null and what in ["castle", "prison"]:
		_water = MeshInstance3D.new()
		var plane := PlaneMesh.new()
		plane.size = Vector2(5000, 5000)
		_water.mesh = plane
		var wet := StandardMaterial3D.new()
		wet.albedo_color = Color("16262e")
		wet.metallic = 0.55
		wet.roughness = 0.1
		var waves := NoiseTexture2D.new()
		waves.noise = FastNoiseLite.new()
		(waves.noise as FastNoiseLite).frequency = 0.02
		waves.seamless = true
		waves.as_normal_map = true
		waves.bump_strength = 5.0
		wet.normal_enabled = true
		wet.normal_texture = waves
		wet.normal_scale = 0.35 if what == "castle" else 1.0
		wet.uv1_scale = Vector3(130, 130, 1)
		_water.material_override = wet
		root.add_child(_water)
		await waves.changed
	camera.position = view[0]
	camera.fov = view[2]
	var target: Vector3 = view[1]
	if what == "street" and camera.position.z < -40.0: # a rua faz curva: a foto do fim dela sai de cima do calçamento
		camera.position.x += Places._path(camera.position.z, 92.0, _bend)
		target.x += Places._path(-92.0, 92.0, _bend)
	camera.look_at(target)
	var hour: Array = HOURS[view[3]]
	sun.rotation = hour[0]
	sun.light_energy = hour[1]
	sun.light_color = Color(hour[2] as String)
	var paint := env.sky.sky_material as ProceduralSkyMaterial
	paint.sky_top_color = Color(hour[3] as String)
	paint.sky_horizon_color = Color(hour[4] as String)
	paint.sky_curve = 0.22
	paint.ground_horizon_color = paint.sky_horizon_color
	paint.ground_bottom_color = paint.sky_horizon_color.darkened(0.4)
	env.ambient_light_color = Color(hour[5] as String)
	env.ambient_light_energy = hour[6]
	env.fog_light_color = Color(hour[4] as String).lerp(Color(hour[3] as String), 0.25)
	env.fog_density = hour[7]
	glass.albedo_color = Color(hour[8], hour[8], hour[8]) if hour[8] <= 1.0 else Color.WHITE * float(hour[8])
	var night: bool = view[3] == "night"
	paint.sky_cover = _stars if night else null
	env.ssao_intensity = 2.6
	for lamp in lamps:
		lamp.light_energy = 2.0 if view[3] in ["night", "inside", "mist"] else 1.0
	for _i in 14: # o reflexo do céu leva alguns quadros para trocar
		await process_frame
	await RenderingServer.frame_post_draw
	root.get_texture().get_image().save_png(path)
