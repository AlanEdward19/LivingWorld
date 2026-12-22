extends "res://tests/test_base.gd"
## #537: a primeira tela depois de criar o mundo. A água pequena do motor (olho-d'água) com borda definida e sem mancha, só onde o motor
## diz e sumindo no mapa-múndi; o mapa-múndi sem as cápsulas inventadas e com o marco forte da vila; o Criar mundo abre dentro da vila,
## na manhã do mundo (1×).

const TerrainRenderer := preload("res://Scenes/render/terrain_renderer.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")
const CityRenderer := preload("res://Scenes/render/city_renderer.gd")
const WorldStore := preload("res://Store/world_store.gd")
const T := preload("res://tests/test_inspector.gd")
const O := preload("res://tests/observable_fixtures.gd")
const Menu := preload("res://tests/test_main_menu.gd")
const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")
const Grid := preload("res://Scenes/grid.gd")


func _terrain(rivers: Dictionary) -> TerrainRenderer:
	var cells := {}
	for x in 20:
		for y in 20:
			cells[Vector2i(x, y)] = 1
	var renderer := TerrainRenderer.new()
	tree.root.add_child(renderer)
	renderer.rebuild({"terrain": cells, "rivers": rivers, "cities": {}, "terrain_rev": 1, "map_size": Vector2i(20, 20), "climate": {}})
	return renderer


func _river_and_spring() -> Dictionary:
	var rivers := {}
	for i in range(2, 14):
		rivers[Vector2i(i, i)] = true # rio em diagonal (12 células): lago/rio, com leito
	rivers[Vector2i(16, 3)] = true # olho-d'água sozinho
	return rivers


func test_small_engine_water_is_split_from_rivers_by_connected_size() -> void:
	var parts := Water.split(_river_and_spring())
	eq(parts.bodies.size(), 12, "o rio (12 células ligadas) é corpo d'água")
	eq(parts.springs.keys(), [Vector2i(16, 3)], "a célula sozinha é fonte")
	var four := {Vector2i(0, 0): true, Vector2i(1, 1): true, Vector2i(2, 1): true, Vector2i(3, 0): true}
	eq(Water.split(four).springs.size(), Water.SPRING_MAX, "até SPRING_MAX células ligadas (diagonal conta) ainda é fonte")
	four[Vector2i(4, 0)] = true
	eq(Water.split(four).bodies.size(), Water.SPRING_MAX + 1, "uma a mais vira corpo d'água")


func test_a_spring_has_a_defined_rim_and_leaves_no_dark_stain_around_it() -> void:
	var renderer := _terrain(_river_and_spring())
	var water = renderer.water
	check(water.mesh_instance != null and water.spring_mesh != null and water.rim_mesh != null, "rio, fonte e margem desenhados")
	var pool: AABB = water.spring_mesh.mesh.get_aabb()
	var rim: AABB = water.rim_mesh.mesh.get_aabb()
	check(rim.size.x > pool.size.x + 0.08 and rim.size.z > pool.size.z + 0.08, "a margem contorna a água (%s em volta de %s)" % [rim.size, pool.size])
	check(pool.position.x >= 16.0 and pool.end.x <= 17.0 and pool.position.z >= 3.0 and pool.end.z <= 4.0, "a água só na célula do motor: %s" % pool)
	check(pool.position.y + water.spring_mesh.position.y > 0.0, "a fonte fica rente ao chão, à vista (o chão não desce em volta dela)")
	var plain := renderer.corner_color(Vector2i(17, 10))
	for corner in [Vector2i(16, 3), Vector2i(17, 3), Vector2i(16, 4), Vector2i(17, 4), Vector2i(15, 2)]:
		eq(renderer.corner_color(corner), plain, "sem leito nem mancha escura em volta da fonte (%s)" % corner)
	check(renderer.corner_color(Vector2i(7, 7)).a < 1.0, "o rio continua com leito e margem molhada")
	renderer.queue_free()


## #637 (AD-411): quem o motor põe na célula da fonte (buscar água, beber) fica na beira seca, fora da água desenhada, um ao lado do outro.
func test_who_stands_at_a_spring_stands_on_its_dry_bank_not_in_the_water() -> void:
	var store := WorldStore.new()
	store.rivers = _river_and_spring()
	store.terrain_rev = 1
	var npcs := NpcRenderer.new()
	npcs.store = store
	eq(npcs.spring_bank(Vector2i(5, 5)), null, "no rio (trecho grande) nada muda")
	eq(npcs.spring_bank(Vector2i(16, 3)), Vector2i(0, 1), "a fonte sozinha: a beira do sul (a primeira vizinha seca)")
	var water := Water.build({Vector2i(16, 3): true}, true, 1.0, Water.SPRING_SUB)
	var reach := 0.0 # o ponto da água desenhada mais longe do centro da célula
	for v: Vector3 in water.vertices:
		reach = maxf(reach, Vector2(v.x, v.z).distance_to(Grid.to_world(Vector2i(16, 3)).x * Vector2.RIGHT + Grid.to_world(Vector2i(16, 3)).z * Vector2.DOWN))
	var placed := NpcRenderer.bank_offsets([9, 4, 7], Vector2i(0, 1))
	for id in placed:
		var off: Vector3 = placed[id]
		check(Vector2(off.x, off.z).length() > reach + 0.1, "a pessoa %d fica fora da água (%.2f do centro; a água vai a %.2f)" % [id, Vector2(off.x, off.z).length(), reach])
		check(off.z > 0.0, "do lado seco (sul)")
	check(absf(placed[4].x - placed[7].x) >= NpcRenderer.personal() - 0.001, "um ao lado do outro, com a folga de uma pessoa")
	npcs.free()


func test_springs_hide_on_the_world_map_and_rivers_stay() -> void:
	var renderer := _terrain(_river_and_spring())
	renderer.set_far(true)
	eq([renderer.water.spring_mesh.visible, renderer.water.rim_mesh.visible, renderer.water.mesh_instance.visible], [false, false, true],
		"no mapa-múndi a fonte some, o rio fica")
	renderer.rebuild({"terrain": {Vector2i(0, 0): 1, Vector2i(1, 0): 1}, "rivers": {Vector2i(1, 0): true}, "cities": {}, "terrain_rev": 2,
		"map_size": Vector2i(2, 1), "climate": {}})
	eq(renderer.water.spring_mesh.visible, false, "o terreno refeito no mapa-múndi já nasce sem a fonte")
	renderer.set_far(false)
	eq(renderer.water.spring_mesh.visible, true, "na cidade a fonte aparece")
	renderer.queue_free()


func test_spring_freezes_with_the_engine_ground() -> void:
	var renderer := _terrain({Vector2i(4, 4): true})
	renderer.apply_season({"season_key": "winter", "temperature": 5.0})
	eq(renderer.water.spring_material.get_shader_parameter("ice_amount"), 0.0, "inverno de 5 °C sem chão congelado do motor: água")
	renderer.apply_season({"season_key": "winter", "temperature": -6.0, "weather": {"ground": "frozen"}})
	eq(renderer.water.spring_material.get_shader_parameter("ice_amount"), 1.0, "o motor diz congelado: a fonte vira gelo")
	renderer.queue_free()


## #561: cada tipo de material novo compila um programa (~50 ms) no 1º quadro em que aparece. A fonte usa o shader do lago, a margem o
## mesmo tipo da cor lisa dos prédios e o marco o mesmo do "sem luz" das figuras, os três já aquecidos (`Prewarm.steps`).
func test_spring_and_mark_materials_add_no_new_shader_program() -> void:
	var renderer := _terrain(_river_and_spring())
	var water = renderer.water
	eq(water.spring_material.shader, water.material.shader, "a fonte usa o mesmo programa do lago (só os uniformes mudam)")
	var flat: StandardMaterial3D = preload("res://Scenes/render/building_renderer.gd")._shared_flat(Color("8a6a43"))
	var rim: StandardMaterial3D = water.rim_mesh.material_override
	eq([rim.shading_mode, rim.transparency, rim.vertex_color_use_as_albedo, rim.texture_filter], [flat.shading_mode, flat.transparency,
		flat.vertex_color_use_as_albedo, flat.texture_filter], "a margem é do tipo da cor lisa (aquecida)")
	var other := _terrain({Vector2i(4, 4): true})
	check(other.water.rim_mesh.material_override == rim, "uma margem só para todos os pedaços")
	var unlit: StandardMaterial3D = preload("res://Scenes/npc_props.gd").material(Color.WHITE, true)
	var cities := CityRenderer.new()
	var mark: StandardMaterial3D = cities._material()
	eq([mark.shading_mode, mark.transparency], [unlit.shading_mode, unlit.transparency], "o marco é do tipo sem luz (aquecido)")
	cities.free()
	renderer.queue_free()
	other.queue_free()


func test_world_map_city_has_a_strong_mark_and_no_invented_pills() -> void:
	var cities := CityRenderer.new()
	tree.root.add_child(cities)
	var store := WorldStore.new()
	store.kind = "World"
	store.cities = {"c": {"id": "c", "name": "Holrenon", "population": 40, "location": Vector2i(5, 5), "bounds": Rect2i(0, 0, 10, 8),
		"density": {"inside": 40, "outdoors": 3, "pooled": 0, "temperature": 3.0, "actions": [{"action": -1, "count": 40}]}}}
	cities.rebuild(store)
	var pills := cities.find_children("*", "MultiMeshInstance3D", true, false)
	eq(pills.size(), 0, "nenhum ponto da multidão em lugar inventado")
	var root: Node3D = cities.nodes["c"]
	eq(root.get_node("CityOutline").get_child_count(), 4, "contorno dos limites da vila")
	check(root.get_node_or_null("CityMark") != null, "o marco (casinha) no lugar da vila")
	var label: Label3D = root.get_node("CityLabel")
	cities.set_zoom(22.0)
	var near_size := label.pixel_size
	cities.set_zoom(44.0)
	check(is_equal_approx(label.pixel_size, near_size * 2.0), "a placa mantém o tamanho na tela com o zoom (%.4f -> %.4f)" % [near_size, label.pixel_size])
	cities.queue_free()


func test_a_fresh_world_opens_inside_the_first_village() -> void:
	var fake = O.transport()
	fake.on("GET /visual/subscribe?scope=World", {"status": 200, "body": O.world_with_density()})
	var app = await T.make_app(tree, fake)
	eq(app.store.kind, "World", "o mundo chegou")
	app.fresh_world = true
	await app.on_world_shown()
	eq([app.store.kind, String(app.store.city.get("id", ""))], ["City", "city-a"], "a primeira tela é a vila por dentro, não o mapa-múndi")
	eq(app.fresh_world, false, "só na primeira tela")
	app.queue_free()


func test_create_world_asks_real_time_so_the_first_screen_is_the_world_morning() -> void:
	var menu = Menu.new()
	menu.tree = tree
	var transport = menu._transport()
	var screen: Control = menu._menu(transport)
	screen.can_run_clock = true
	await screen.show_new_world()
	screen.wizard.poll_seconds = 0.0
	await screen.wizard.create()
	eq(transport.bodies.get("POST /simulation/observer-speed", []).map(func(b): return int(b.speed)), [1], "1× pedido ao criar")
	check(screen.is_fresh_world(), "a entrada é de mundo novo: abre na vila")
	menu._done(screen)
