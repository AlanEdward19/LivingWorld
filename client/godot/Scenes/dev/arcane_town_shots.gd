extends SceneTree
## #1371: as fotos do mundo mágico COMO ELE FICA NO JOGO: os prédios do `building_renderer` com a casca, os móveis do catálogo e o trem. Precisa de placa (ou do Vulkan por software).
## Uso: bash scripts/godot-dev.sh --path client/godot --script res://Scenes/dev/arcane_town_shots.gd -- <pasta> <town|castle|train|furniture> [semente] [day|dusk|night]

const Look := preload("res://Scenes/render/arcane_look.gd")
const Rails := preload("res://Scenes/render/arcane_rails.gd")
const Renderer := preload("res://Scenes/render/building_renderer.gd")
const Models := preload("res://Scenes/render/furniture_models.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")
const Merge := preload("res://Scenes/render/building_mesh.gd")
const Grid := preload("res://Scenes/grid.gd")
const Cost := preload("res://Contract/frame_cost.gd")

const HOURS := {"day": [Vector3(-0.8, 0.7, 0), 1.3, "fff0d6", "4f86b8", "c9dbe2", 0.6], "dusk": [Vector3(-0.25, 0.8, 0), 1.3, "ffb06a", "39508a", "f0b48a", 0.55],
	"night": [Vector3(-0.7, -0.6, 0), 0.3, "9db4e0", "060c22", "24345e", 0.4]}
const VIEWS := {"castle": [[Vector3(38, 4, 44), Vector3(12, 14, 6), 52.0], [Vector3(46, 10, 6), Vector3(24, 6, 8), 50.0]], "town": [[Vector3(7, 1.4, 21), Vector3(17, 6.4, 7.5), 74.0], [Vector3(20, 11, 42), Vector3(20, 5.5, 6), 52.0]],
	"train": [[Vector3(16.5, 2.4, -5.0), Vector3(5, 1.6, 0.4), 60.0], [Vector3(7.4, 1.2, 2.6), Vector3(-4, 1.7, 1.2), 70.0], [Vector3(3, 1.2, 9), Vector3(0, 1.4, 3), 60.0]], "furniture": [[Vector3(5.2, 3.6, 8.0), Vector3(5.2, 0.5, 2.2), 58.0]]}

var camera := Camera3D.new()


func _init() -> void:
	await process_frame
	var args := OS.get_cmdline_user_args()
	var what: String = args[1]
	var word := int(args[2]) if args.size() > 2 else 1
	Cost.unbounded_slices = true
	Grid.floor_meters = 3.0
	Grid.door_meters = 2.1
	Grid.door_width_meters = 1.0
	Grid.window_meters = 1.1
	Grid.window_sill_meters = 0.9
	DirAccess.make_dir_recursive_absolute(args[0])
	root.size = Vector2i(1600, 900)
	root.msaa_3d = Viewport.MSAA_4X
	_stage(HOURS[args[3] if args.size() > 3 else "dusk"])
	Merge.body_material()
	for _i in 200:
		if Detail.ready():
			break
		await create_timer(0.05).timeout
	var recipe: Dictionary = (JSON.parse_string(FileAccess.get_file_as_string("res://../../scenarios/catalog/arcana.json")) as Dictionary).Arcana
	var places: Array = recipe.Places.map(func(p: Dictionary) -> Dictionary: return {"type": p.type, "kind": p.look, "sign": p.get("sign", "")})
	if what == "castle":
		for place: Dictionary in places:
			if place.kind == "castle":
				place.fall = [29, 8]
	Look.learn({"places": places})
	match what:
		"castle":
			_raise(11, Vector2i(0, 0), Vector2i(26, 16), 2, word)
			_pond(Vector3(30, 0.02, 8), Vector2(6, 26))
		"town":
			var x := 0
			for type: int in [10, 17, 12, 21, 23]:
				var size: Array = recipe.Places.filter(func(p: Dictionary) -> bool: return int(p.type) == type)[0].shape
				_raise(type, Vector2i(x, 0), Vector2i(int(size[0]), int(size[1])), int(size[2]), word)
				x += int(size[0]) + 1
		"train":
			var line := {"name": "Expresso", "platform": str(recipe.Names.platform[0]), "from": [0, 1], "to": [60, 1], "start": [-30, 0], "end": [70, 0], "everyMinutes": 3, "rideSeconds": 18}
			line.name = str(recipe.Names.line[0])
			var rails := Rails.new()
			rails.setup(line)
			rails.school_here = func() -> bool: return true
			root.add_child(rails)
			rails._draw_pieces()
			rails.finish()
			rails.move(0.0)
			rails.visible = true
		"furniture":
			var i := 0
			for piece: Dictionary in recipe.Objects:
				var node := Models.build(piece, word)
				node.position = Vector3((i % 9) * 1.35 - 0.4, 0, int(i / 9.0) * 1.9)
				root.add_child(node)
				i += 1
	for i in (VIEWS[what] as Array).size():
		var view: Array = VIEWS[what][i]
		camera.position = view[0]
		camera.fov = view[2]
		camera.look_at(view[1])
		for _k in 12:
			await process_frame
		await RenderingServer.frame_post_draw
		root.get_texture().get_image().save_png("%s/jogo-%s-%d-%d.png" % [args[0], what, word, i])
		print("%s %d: %d triângulos, %d chamadas de desenho" % [what, i, RenderingServer.get_rendering_info(RenderingServer.RENDERING_INFO_TOTAL_PRIMITIVES_IN_FRAME), RenderingServer.get_rendering_info(RenderingServer.RENDERING_INFO_TOTAL_DRAW_CALLS_IN_FRAME)])
	quit()


var _renderer: Node3D


## Um prédio como o motor o manda: planta e a porta no meio da fachada de baixo.
func _raise(type: int, at: Vector2i, size: Vector2i, floors: int, word: int) -> void:
	if _renderer == null:
		_renderer = Renderer.new()
		root.add_child(_renderer)
	var cells := []
	for x in size.x:
		for y in size.y:
			var edge := x == 0 or y == 0 or x == size.x - 1 or y == size.y - 1
			cells.append({"cell": Vector2i(x, y), "material": 2 if x == size.x / 2 and y == size.y - 1 else 0 if edge else 3})
	_renderer.upsert({"id": type + word * 100, "type": type, "cell": at, "orientation": 0, "floors": floors, "footprint": cells, "value": 0, "lodging": null, "walls": [], "doors": []}, {"lit": true})


func _pond(at: Vector3, size: Vector2) -> void:
	var water := MeshInstance3D.new()
	water.mesh = PlaneMesh.new()
	(water.mesh as PlaneMesh).size = size
	var wet := StandardMaterial3D.new()
	wet.albedo_color = Color("1f3f4a")
	wet.roughness = 0.08
	wet.metallic = 0.3
	water.material_override = wet
	water.position = at
	root.add_child(water)


func _stage(hour: Array) -> void:
	var sun := DirectionalLight3D.new()
	sun.shadow_enabled = true
	sun.directional_shadow_max_distance = 120.0
	sun.rotation = hour[0]
	sun.light_energy = hour[1]
	sun.light_color = Color(str(hour[2]))
	root.add_child(sun)
	var env := Environment.new()
	env.background_mode = Environment.BG_SKY
	env.sky = Sky.new()
	var sky := ProceduralSkyMaterial.new()
	sky.sky_top_color = Color(str(hour[3]))
	sky.sky_horizon_color = Color(str(hour[4]))
	sky.ground_horizon_color = sky.sky_horizon_color
	env.sky.sky_material = sky
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.ambient_light_color = Color(str(hour[4]))
	env.ambient_light_energy = hour[5]
	env.tonemap_mode = Environment.TONE_MAPPER_ACES
	env.glow_enabled = true
	env.ssao_enabled = true
	var world := WorldEnvironment.new()
	world.environment = env
	root.add_child(world)
	var ground := MeshInstance3D.new()
	ground.mesh = PlaneMesh.new()
	(ground.mesh as PlaneMesh).size = Vector2(400, 400)
	var grass := StandardMaterial3D.new()
	grass.albedo_color = Color("5c6b45")
	ground.material_override = grass
	root.add_child(ground)
	root.add_child(camera)
	camera.make_current()
