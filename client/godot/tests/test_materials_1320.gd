extends "res://tests/test_base.gd"
## #1320 etapa 2: relevo dos materiais por código (normal, tom e rugosidade por camada), molhado e neve pelo tempo do motor.

const Detail := preload("res://Scenes/render/material_detail.gd")
const Solid := preload("res://Scenes/render/solid_material.gd")
const Merge := preload("res://Scenes/render/building_mesh.gd")
const Buildings := preload("res://Scenes/render/building_renderer.gd")
const Forms := preload("res://Scenes/render/house_forms.gd")
const Surface := preload("res://Scenes/render/terrain_surface.gd")
const Backdrop := preload("res://Scenes/render/sky_backdrop.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")


func test_every_layer_has_relief_keeps_the_colour_and_repeats_without_a_seam() -> void:
	eq([Detail.SCALES.size(), Detail.DEPTHS.size(), Detail.TONES.size(), Detail.ROUGH.size()], [Detail.LAYERS, Detail.LAYERS, Detail.LAYERS, Detail.LAYERS], "uma conta por camada")
	for layer in Detail.LAYERS:
		var image := Detail.image_of(layer)
		check(image.has_mipmaps() and image.get_format() == Image.FORMAT_RGBA8, "camada %d" % layer)
		var data := image.get_data()
		var tone := 0.0
		var tilt := 0
		var seam := 0.0
		var inside := 0.0
		for i in Detail.N * Detail.N:
			tone += data[i * 4 + 2]
			tilt = maxi(tilt, maxi(absi(data[i * 4] - 128), absi(data[i * 4 + 1] - 128)))
		for y in Detail.N:
			var row := y * Detail.N * 4
			seam += absf(data[row + 2] - data[row + (Detail.N - 1) * 4 + 2])
			inside += absf(data[row + 40 * 4 + 2] - data[row + 41 * 4 + 2]) + absf(data[row + 80 * 4 + 2] - data[row + 81 * 4 + 2]) + absf(data[row + 100 * 4 + 2] - data[row + 101 * 4 + 2])
		tone /= Detail.N * Detail.N
		check(absf(tone - 127.5) < 5.0, "camada %d: o tom médio não muda a cor (%.1f)" % [layer, tone])
		check(tilt >= 4, "camada %d: há relevo (%d)" % [layer, tilt])
		check(seam <= inside * 2.5 + Detail.N * 6.0, "camada %d: sem emenda (%.0f na borda, %.0f por dentro)" % [layer, seam, inside / 3.0])


func test_the_layers_are_always_the_same() -> void:
	eq(Detail.image_of(Detail.STONE).get_data(), Detail.image_of(Detail.STONE).get_data(), "semente fixa")


func test_the_piece_and_the_batch_agree_on_colour_and_kind() -> void:
	var piece := Buildings._shared_flat(Color("a9a399"), Detail.STONE)
	check(piece is ShaderMaterial and piece.shader == Merge.body_material().shader, "a peça solta e o lote usam o mesmo programa")
	check(Buildings._shared_flat(Color("a9a399"), Detail.STONE) == piece, "um material por cor e tipo")
	var paint := Solid.paint_of(piece)
	eq(Color(paint, 1.0), Color("a9a399"), "a cor é a da peça")
	for kind in Detail.LAYERS:
		var stored := roundf(Solid.code(kind) * 255.0) / 255.0 # o alfa vai em 8 bits
		eq(int(floor((1.0 - stored) * 32.0 + 0.5)), kind, "o tipo %d sobrevive ao vértice" % kind)
	eq(Solid.paint_of(Buildings._shared_flat(Color("a9a399"))).a, 1.0, "peça sem tipo é lisa")


func test_walls_and_roofs_get_the_layer_of_their_material() -> void:
	eq(Buildings.wall_kind(0, ""), Detail.STONE)
	check(Detail.image_of(Detail.BOARDS).get_height() == Detail.N, "porta e veneziana têm tábua em pé")
	eq(Buildings.wall_kind(1, ""), Detail.PLANKS)
	eq(Buildings.wall_kind(1, "plaster"), Detail.PLASTER)
	eq(Buildings.roof_kind({"roof": Forms.THATCH, "rise": 1.0}), Detail.THATCH)
	eq([Buildings.wall_kind(1, "", 1), Buildings.wall_kind(1, "timber", 2), Buildings.wall_kind(0, "", 3)], [Detail.PLASTER, Detail.STONE, Detail.PLASTER], "#218: a técnica da parede diz a matéria")
	eq([Buildings.roof_kind({}, 1), Buildings.roof_kind({"roof": Forms.THATCH, "rise": 1.0}, 2)], [Detail.THATCH, Detail.TILES], "e a do telhado também")
	eq(Buildings.roof_kind({"roof": Color("9a5a4a"), "rise": 1.0}), Detail.TILES)
	eq(Buildings.roof_kind({"roof": Color("9a5a4a"), "rise": 0.0}), Detail.PLAIN, "laje não tem telha")


func test_rain_and_snow_of_the_engine_reach_every_surface() -> void:
	eq(Detail.wetness({"ground": "dry", "precipitation": "none"}), 0.0)
	eq(Detail.wetness({"ground": "dry", "precipitation": "rain"}), 1.0, "chovendo, molha na hora")
	check(Detail.wetness({"ground": "mud"}) > 0.5, "o chão molhado segue molhado depois da chuva")
	eq(Detail.wetness({"ground": "snow", "precipitation": "rain"}), 0.0, "neve não brilha de molhada")
	eq(Detail.wetness({}), 0.0, "sem tempo do motor, seco")
	for code: String in [Solid.shader().code, Surface.code()]:
		check("lw_wet" in code and "lw_snow" in code, "o mesmo molhado e a mesma neve")
	for name in ["shader_globals/lw_wet", "shader_globals/lw_snow"]:
		check(ProjectSettings.has_setting(name), name)


func test_the_ground_and_the_horizon_vary_by_the_same_noise() -> void:
	check("p * 0.022" in Surface.code() and "p * 0.022" in Backdrop.SHADER and "p * 0.09 + 0.37" in Surface.code() and "p * 0.09 + 0.37" in Backdrop.SHADER,
		"a borda do mapa não aparece")
	check(not "fract(sin(" in Surface.code(), "sem o ruído de seno por ponto")


func test_furniture_and_floors_have_relief_that_the_options_turn_off() -> void:
	Levels.restore({})
	var floor_material: StandardMaterial3D = preload("res://Scenes/interior_view.gd").surface_material(Color("c9b896"), "planks")
	var cloth: StandardMaterial3D = preload("res://Scenes/render/furniture_models.gd")._mat("fabric", Color("8a6a43"))
	check(floor_material.normal_enabled and floor_material.normal_texture != null, "a tábua do piso tem relevo")
	check(cloth.normal_enabled and cloth.normal_texture != floor_material.normal_texture, "o pano tem a trama dele")
	Levels.put("surface", 0)
	check(not floor_material.normal_enabled and not cloth.normal_enabled, "desligado, some na hora")
	Levels.restore({})
	check(floor_material.normal_enabled, "e volta")


func test_the_relief_stays_in_the_foreground_until_the_high_level() -> void:
	Levels.restore({})
	var material := ShaderMaterial.new()
	Detail.use(material)
	eq(material.get_shader_parameter("detail_reach"), Detail.NEAR, "no padrão, só o primeiro plano")
	Levels.put("surface", 2)
	Detail.use(material)
	eq(material.get_shader_parameter("detail_reach"), 1.0, "no Alto, até onde se vê")
	Levels.restore({})


func test_far_away_no_surface_reads_the_texture() -> void:
	for code: String in [preload("res://Scenes/render/solid_material.gd").shader().code, preload("res://Scenes/render/terrain_surface.gd").SHADER]:
		check(code.contains("detail_seen(") and code.contains("if (seen > 0.0)"), "de longe a textura não é lida")
	check(Detail.chunk().contains("ROUGHS[%d]" % Detail.LAYERS), "e a aspereza de longe é a média da camada")


## O terreno registra materiais em outro fio enquanto a textura do relevo fica pronta e as Opções mudam. Antes, os dois fios mexiam nas mesmas
## listas e o jogo fechava ao abrir o mundo. Os materiais nascem aqui: sem placa, criar qualquer um fora do fio principal já derruba o Godot (#536).
func test_materials_enlisted_on_another_thread_never_race_the_shared_lists() -> void:
	var Leaf = preload("res://Scenes/render/leaf_material.gd")
	var Levels = preload("res://Scenes/render/visual_levels.gd")
	Detail.settle()
	var shader: Shader = Leaf.make().shader
	for turn in 25:
		var theirs: Array[ShaderMaterial] = []
		for i in 200:
			var one := ShaderMaterial.new()
			one.shader = shader
			theirs.append(one)
		var before: int = Detail._users.size()
		var task := WorkerThreadPool.add_task(func() -> void:
			for one in theirs:
				Detail.use(one))
		var kept: Array = []
		while not WorkerThreadPool.is_task_completed(task) or kept.size() < 10:
			kept.append(Leaf.make(kept.size() % 2 == 0))
			Levels.put("surface", kept.size() % 3)
			Detail._refresh("surface")
		WorkerThreadPool.wait_for_task_completion(task)
		check(Detail._users.size() <= before + kept.size(), "o que o outro fio registrou ainda espera")
		eq(Detail._waiting.size(), theirs.size(), "todos na espera, nenhum perdido")
		Detail.settle()
		eq(Detail._waiting.size(), 0, "a montagem acabou")
		var listed := {}
		for ref: WeakRef in Detail._users:
			listed[ref.get_ref()] = true
		check(theirs.all(func(one: ShaderMaterial) -> bool: return listed.has(one)), "e todos entram na lista")
	Levels.restore({})


## Duas montagens ao mesmo tempo: a que acaba primeiro não solta os materiais da outra, que o outro fio ainda escreve.
func test_nobody_is_enlisted_while_another_build_is_running() -> void:
	Detail.settle()
	var one := ShaderMaterial.new()
	one.shader = preload("res://Scenes/render/leaf_material.gd").make().shader
	var listed := func() -> int: return Detail._users.filter(func(ref: WeakRef) -> bool: return ref.get_ref() == one).size()
	Detail.begin()
	Detail.begin()
	WorkerThreadPool.wait_for_task_completion(WorkerThreadPool.add_task(func() -> void: Detail.use(one)))
	Detail.finish()
	eq([listed.call(), Detail._waiting.size()], [0, 1], "a outra ainda monta: espera")
	Detail.finish()
	eq([listed.call(), Detail._waiting.size()], [1, 0], "acabaram todas: entra")
	Detail.use(one)
	eq(listed.call(), 1, "e só uma vez")
