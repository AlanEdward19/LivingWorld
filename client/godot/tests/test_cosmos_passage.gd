extends "res://tests/test_base.gd"
## #689: a emenda entre o mapa e o planeta, medida dos dois lados da borda: cor do chão, luz, tamanho e quantidade de árvores, rios e estradas.
## Os testes correm sem placa: comparam os números que o jogo usa com os que o planeta recebe, e as contas repetidas em GLSL com as do jogo.

const Land := preload("res://Scenes/cosmos/cosmos_land.gd")
const Ground := preload("res://Scenes/cosmos/cosmos_ground.gd")
const Fringe := preload("res://Scenes/cosmos/cosmos_fringe.gd")
const Host := preload("res://Scenes/cosmos/cosmos_host.gd")
const Rig := preload("res://Scenes/camera_rig.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const Kit := preload("res://tests/cosmos_kit.gd")
const Gate := preload("res://tests/test_cosmos_gate.gd")

const COUNTRY := "res://shaders/cosmos/country.gdshaderinc"


func _map(size: Vector2i) -> Dictionary:
	var rivers := {}
	for y in size.y:
		for x in 3:
			rivers[Vector2i(size.x / 3 + x, y)] = true
	return rivers


func _app() -> Node:
	var made := Gate.new()
	made.tree = tree
	return await made._app()


## De dia, à noite e no inverno, do começo da subida até o mapa sair da tela: o chão junto da borda tem a mesma cor e a mesma luz dos dois lados.
func test_the_ground_has_one_colour_on_both_sides_of_the_border() -> void:
	var app = await _app()
	var paint := PackedColorArray()
	for i in 48 * 48:
		paint.append(Color(0.30, 0.42, 0.20) if i % 5 > 0 else Color(0.42, 0.40, 0.24))
	var backdrop = app.sky_life.backdrop
	backdrop.set_land(backdrop.land_of(paint, 48, 48), Rect2(0, 0, 48, 48))
	backdrop.set_season([Vector3(1.1, 0.96, 0.8), Vector3(0.02, 0.01, 0.0)], Vector3(0.2, 0.4, 0.55)) # um outono qualquer
	check(await app.cosmos.open(1.0))
	var view = app.cosmos.view
	check(await wait_until(func() -> bool: return view.ready_to_show and view.data.busy == 0))
	view.set_process(false)
	var id: String = view.data.universe.body
	var seen := []
	for sky in [["dia", 1.0], ["noite", 0.12]]:
		app._sun.light_energy = sky[1]
		app._environment.ambient_light_energy = 0.4 * sky[1]
		for u in [0.01, 0.03, 0.05, 0.07]:
			Kit.put(view, u)
			var m: ShaderMaterial = view.bodies.nodes[id].material_override
			var game: ShaderMaterial = app.sky_life.backdrop.material
			for name_of in ["edge_colors", "average", "tint_scale", "tint_offset"]:
				eq(m.get_shader_parameter(name_of), game.get_shader_parameter(name_of), "%s, nível %.2f: %s é o do horizonte do jogo" % [sky[0], u, name_of])
			var inside: Vector3 = Land.edge_color(view.host.land()) * view.host.surroundings().lit
			var outside: Vector3 = m.get_shader_parameter("map_ground") * m.get_shader_parameter("map_light")
			check(inside.distance_to(outside) < 1e-3, "%s, nível %.2f: %s dentro, %s fora" % [sky[0], u, inside, outside])
			seen.append(outside.length())
	check(seen[7] < seen[0] * 0.5, "e a noite escurece os dois lados juntos")
	app.queue_free()
	await tree.process_frame
	await tree.process_frame


## O ruído, o contraste e o teto de saturação do chão são contas repetidas em GLSL: mudou no jogo, muda no planeta.
func test_the_ground_noise_is_the_one_of_the_game() -> void:
	var here := FileAccess.get_file_as_string(COUNTRY)
	var game := FileAccess.get_file_as_string("res://Scenes/render/sky_backdrop.gd")
	for part in ["* 0.09) * 0.6", "* 0.37 + 17.0) * 0.4", "(n - 0.5) * 0.3", "vec3(1.08, 1.03, 0.80)", "0.55 / s"]:
		check(here.contains(part) and game.contains(part), "«%s» nos dois" % part)
	for part in ["8.0 * sin(s / 34.0 + seed)", "32.0 * sin(s / 150.0 + seed * 2.3)", "210.0 * sin(s / 900.0 + seed * 1.7)", "i * 2.1"]:
		check(here.replace("float(i)", "i").contains(part) and FileAccess.get_file_as_string("res://Scenes/cosmos/cosmos_land.gd").contains(part), "o leito e a estrada: «%s»" % part)


## A árvore do planeta tem o tamanho da do jogo, medido nas transformações que o mapa desenha, e a mata fechada tem quase tantas quanto ele.
func test_the_forest_has_one_scale_on_both_sides_of_the_border() -> void:
	var drawn := Land.trees()
	var tall: Array[float] = []
	for y in range(40, 60):
		for x in range(40, 60):
			var crown: Transform3D = Scenery.tree_transforms(Vector2i(x, y), Vector3.ZERO)[1]
			tall.append((crown.origin.y + Scenery.CROWN_HEIGHT * 0.5 * crown.basis.y.length()) * Scenery.Grid.cell_meters)
	var mean: float = tall.reduce(func(a, b): return a + b) / tall.size()
	var out: Vector2 = drawn.tree_tall
	check(out.x > 0.0 and out.x < out.y, "vai da baixa à alta (%s)" % out)
	check(absf((out.x + out.y) * 0.5 / mean - 1.0) < 0.25, "o meio delas é a média do mapa: %.1f contra %.1f m" % [(out.x + out.y) * 0.5, mean])
	check(out.y <= tall.max() * 1.05 and out.x >= tall.min() * 0.95, "nenhuma maior ou menor que as do mapa")


## A mata passa da borda, rareia sem linha reta e deixa livres o rio e a estrada; nunca põe árvore dentro do mapa.
func test_the_forest_goes_past_the_border_and_thins_out() -> void:
	for side in [40, 55, 140, 260]:
		var size := Vector2i(side, side)
		var cell_m := 1.5
		var mouths := Land.river_mouths(_map(size), size, cell_m)
		eq(mouths.river_out.size(), 2, "o rio sai pelos dois lados")
		var wide := Land.fringe_m(size, cell_m)
		var cells := Land.fringe_cells(size, cell_m, mouths)
		check(cells.size() > 100 and cells.size() <= Land.FRINGE_TREES, "%d árvores num mapa de %d" % [cells.size(), side])
		var rings := [0.0, 0.0, 0.0] # árvores por área em cada terço da faixa
		var farthest := {}
		for cell: Vector2i in cells:
			check(not Rect2i(Vector2i.ZERO, size).has_point(cell), "fora do mapa: %s" % cell)
			var off := Vector2(maxf(maxf(-cell.x, cell.x - side + 1), 0.0), maxf(maxf(-cell.y, cell.y - side + 1), 0.0)).length() * cell_m
			var third := clampi(int(off / wide * 3.0), 0, 2)
			rings[third] += 1.0 / (side * cell_m * 4.0 + (third * 2 + 1) * wide / 3.0 * PI)
			var g := (Vector2(cell) + Vector2(0.5, 0.5) - Vector2(size) * 0.5) * cell_m
			check(Land.to_river(g, mouths.river_out) >= mouths.river_half, "nenhuma na água")
			check(Land.to_road(g, side * cell_m * 0.5, mouths.river_out) >= Land.ROAD_CLEAR, "nem na estrada")
			if cell.y < 0:
				farthest[cell.x / 6] = maxf(farthest.get(cell.x / 6, 0.0), off)
		check(rings[0] > rings[1] and rings[1] > rings[2], "cheia na borda, rala no fim: %s" % [rings])
		var reach: Array = farthest.values()
		check(reach.max() - reach.min() > wide * 0.15, "e o contorno não é uma linha reta (de %.0f a %.0f m)" % [reach.min(), reach.max()])


## As árvores de fora saem da mesma fábrica das do mapa e crescem com a subida; paradas, ou com o mapa coberto, não custam desenho.
func test_the_fringe_grows_with_the_climb_and_vanishes_with_the_map() -> void:
	var ring := Fringe.new()
	tree.root.add_child(ring)
	ring.setup({"size": Vector2(55.0, 55.0), "cell_m": 1.5, "climate": {}, "rivers": _map(Vector2i(55, 55))})
	check(await wait_until(func() -> bool: ring.follow(0.0, true); return ring.ready_now()), "montada fora do quadro")
	check(not ring.visible, "no mapa parado, nada")
	var last := 0
	for shown in [0.2, 0.6, 1.0]:
		ring.follow(shown, true)
		var now := 0
		for part in ring.trees.get_children():
			if part is MultiMeshInstance3D:
				now += part.multimesh.visible_instance_count
		check(ring.visible and now > last, "cresce (%d)" % now)
		last = now
	check(ring.trees.get_child_count() <= 6, "em poucos desenhos (%d)" % ring.trees.get_child_count())
	ring.follow(1.0, false)
	check(not ring.visible, "coberto o mapa, some")
	ring.queue_free()
	await tree.process_frame


## O chão do pé da tela nunca passa por trás da câmera de cima, em nenhum tamanho de mapa nem altura da passagem.
func test_the_camera_never_cuts_the_ground_at_the_foot_of_the_screen() -> void:
	for size: float in [20.0, 80.0, 113.0, 200.0, 512.0, 1400.0]:
		for pitch: float in [Rig.ISO_PITCH, -0.6, -1.2]:
			var back := Rig.iso_back(size, pitch)
			var foot := size * 0.5 / tan(-pitch) # quanto o chão do pé da tela está à frente do foco, ao longo do olhar
			check(back > foot + 10.0, "vista de %.0f: câmera a %.0f, chão a %.0f" % [size, back, foot])
	eq(Rig.iso_back(60.0), Rig.ISO_BACK, "no zoom de sempre a câmera está onde sempre esteve")


## Nem anel de névoa nem salto: ela sai no primeiro trecho, e a câmera e a sombra do jogo voltam ao que eram.
func test_the_haze_leaves_early_and_the_map_gets_its_camera_back() -> void:
	check(Ground.haze_left(1.8) == 0.0 and Ground.haze_reach(1.7, 300.0) > 300.0, "a 1,8 vez a altura do mapa não há névoa nenhuma")
	var app = await _app()
	var back: float = app.rig.camera.position.z
	var far: float = app.rig.camera.far
	var shade: float = app._sun.directional_shadow_max_distance
	eq(app._sun.shadow_caster_mask & (1 << 11), 0, "#722: a peça que segura a luz dos poderes não faz sombra do sol")
	var host := Host.new(app)
	host.hold_map(0.05, 900.0 * Host.Grid.cell_meters, false)
	check(app.rig.camera.position.z > back and app._sun.directional_shadow_max_distance > shade, "na subida a câmera recua, e a sombra vai junto")
	host.release_map()
	eq([app.rig.camera.position.z, app.rig.camera.far, app._sun.directional_shadow_max_distance], [back, far, shade], "na volta está tudo como era")
	app.queue_free()
	await tree.process_frame
	await tree.process_frame
