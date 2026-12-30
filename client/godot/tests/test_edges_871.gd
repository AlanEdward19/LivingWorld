extends "res://tests/test_base.gd"
## #871 e a revisão das fotos do #714: a sombra que some antes do fim da malha do chão, o rio que segue além do mapa, a chuva que não risca a
## tela nem o cômodo aberto, e a foto de `light:` com a folhagem e as janelas da hora presa. O que é conta da placa se confere pelo que ela recebe.

const S := preload("res://tests/test_street_life.gd")
const O := preload("res://tests/observable_fixtures.gd")
const W := preload("res://tests/test_weather.gd")
const Surface := preload("res://Scenes/render/terrain_surface.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")
const Weather := preload("res://Scenes/render/weather_renderer.gd")
const Rig := preload("res://Scenes/camera_rig.gd")
const DevSteps := preload("res://Scenes/dev_steps.gd")


## Um mapa de 14 × 9 com um rio de duas células de largura que o cruza de uma beira à outra.
func _river_map(app) -> Dictionary:
	var land := {}
	var rivers := {}
	for y in 9:
		for x in 14:
			land[Vector2i(x, y)] = 1
			if y in [4, 5]:
				rivers[Vector2i(x, y)] = true
	app.world_view.terrain.rebuild({"terrain": land, "rivers": rivers, "cities": {}, "terrain_rev": 871, "map_size": Vector2i(14, 9), "climate": {"season_key": "summer"}})
	return rivers


func test_the_shadow_fades_out_before_the_end_of_the_ground_mesh() -> void:
	var app = await S.city_app(tree)
	_river_map(app)
	var ground: ShaderMaterial = app.world_view.terrain.ground_material
	eq(ground.get_shader_parameter("map_rect"), Vector4(0, 0, 14, 9), "o chão sabe onde o mapa acaba")
	check(Surface.SHADE_END < Surface.SKIRT_RINGS[-1] and Surface.SHADE_END > 4.0, "a sombra acaba antes da malha (%.1f de %.1f)" % [Surface.SHADE_END, Surface.SKIRT_RINGS[-1]])
	# a conta sai do shader e se confere pelos valores: `sun` é a sombra do sol, a das outras luzes fica como veio
	var found := RegEx.create_from_string("float shade = ATTENUATION;\\s*if \\(LIGHT_IS_DIRECTIONAL\\) \\{[^}]*\\bshade = ([^;]+);\\s*\\}\\s*DIFFUSE_LIGHT \\+= LIGHT_COLOR \\* body \\* shade;").search(ground.shader.code)
	check(found != null, "só a sombra do sol muda")
	var limit := RegEx.create_from_string("SKIRT_END = ([0-9.]+);").search(ground.shader.code)
	eq(limit.get_string(1).to_float(), Surface.SHADE_END, "e some onde a sombra acaba")
	var sum := Expression.new()
	eq(sum.parse(found.get_string(1).replace("mix(", "lerp("), ["ATTENUATION", "SKIRT_END", "off", "leaning"]), OK)
	var sun := func(off: float, leaning: float) -> float: return sum.execute([0.0, Surface.SHADE_END, off, leaning])
	for inside: float in [-20.0, -0.5, 0.0]:
		check(is_zero_approx(sun.call(inside, 0.0)), "dentro do mapa a sombra é inteira")
	for leaning: float in [0.0, 0.5, 1.0]: # no plano e no barranco
		var last: float = sun.call(0.0, leaning)
		check(last < 0.9, "nem no barranco ela some de todo")
		for step in range(1, 19):
			var now: float = sun.call(Surface.SHADE_END * step / 18.0, leaning)
			check(now >= last and now - last < 0.1, "some aos poucos, sem degrau")
			last = now
		check(is_equal_approx(last, 1.0), "e acabou antes do fim da malha")
	app.queue_free()


func test_a_river_that_reaches_the_edge_goes_on_past_it() -> void:
	var app = await S.city_app(tree)
	var rivers := _river_map(app)
	var terrain = app.world_view.terrain
	var land := {}
	for y in 9:
		for x in 14:
			land[Vector2i(x, y)] = 1
	var out := Water.past_edge(rivers, land)
	for cell: Vector2i in out:
		if land.has(cell):
			check(rivers.has(cell), "nenhuma água nova dentro do mapa: %s" % cell)
	eq(out.size(), rivers.size() + 4 * Water.PAST, "as duas pontas seguem %d células, com a mesma largura" % Water.PAST)
	var span: AABB = terrain.water.mesh_instance.mesh.get_aabb()
	check(span.position.x < -8.0 and span.end.x > 22.0, "a malha da água passa das duas beiras: %s" % span)
	# o leito segue cavado e a faixa de fora leva a marca de molhado onde o rio sai, e só ali
	var arrays: Array = terrain.ground_mesh.mesh.surface_get_arrays(0)
	var at: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var tint: PackedColorArray = arrays[Mesh.ARRAY_COLOR]
	var wet := 0
	for i in at.size():
		if at[i].x < -1.0 and absf(at[i].z - 5.0) < 0.1:
			check(tint[i].a < 0.2 and at[i].y < Water.LEVEL, "o meio do rio lá fora: molhado e cavado (%.2f, %.2f)" % [tint[i].a, at[i].y])
			wet += 1
		elif at[i].x < -1.0 and at[i].z < 2.5:
			check(tint[i].a > 0.9 and at[i].y == 0.0, "longe do rio o chão de fora é seco e plano")
	check(wet >= 4, "a faixa toda na saída do rio (%d)" % wet)
	var backdrop = app.day_cycle.backdrop
	eq(backdrop.material.get_shader_parameter("water"), Water.edge_color(0.0), "o horizonte pinta o rio com a cor da água")
	eq(terrain.ground_material.get_shader_parameter("water"), Water.edge_color(0.0), "e a faixa de fora também")
	terrain.apply_season({"season_key": "winter", "weather": {"ground": "frozen"}})
	eq(backdrop.material.get_shader_parameter("water"), Water.edge_color(1.0), "congelado aqui, congelado até o horizonte")
	check(Water.edge_color(1.0).x > Water.edge_color(0.0).x + 0.2, "o gelo é claro")
	app.queue_free()


## #611 com #871: quem lê o chão (pés, bichos, detector) acha fora do mapa a mesma altura desenhada: o leito segue cavado até o fim da faixa.
func test_the_ground_read_past_the_edge_is_the_bed_that_was_drawn() -> void:
	var app = await S.city_app(tree)
	_river_map(app)
	var terrain = app.world_view.terrain
	for x: float in [-0.3, -2.5, -5.0, -9.9, 14.3, 19.0, 23.9]:
		check(absf(terrain.height_at(Vector3(x, 0, 5.0)) + Water.BED) < 0.001, "o meio do rio a x = %.1f" % x)
	check(is_nan(terrain.height_at(Vector3(-10.5, 0, 5.0))), "acabou a faixa: não há chão cavado")
	check(is_nan(terrain.height_at(Vector3(-5.0, 0, 2.0))), "fora do rio, o plano")
	var data: Dictionary = terrain._surface
	check(absf(Surface.bed_at(data, Vector3(-8.0, 0, 5.0)) + Water.BED) < 0.001, "a cor da água lá fora sai do mesmo leito, sem extrapolar a célula da borda")
	app.queue_free()


func test_no_rain_streak_is_large_on_the_screen_and_at_night_it_does_not_glow() -> void:
	var worst := 0.0
	var before := 0.0
	for step in range(3, 240): # de 0,3 a 24 unidades do olho
		var distance := step / 10.0
		worst = maxf(worst, Weather.seen_share(Weather.DROP_NEAR.y, distance, Rig.BASE_FOV))
		before = maxf(before, Weather.DROP_NEAR.y / (2.0 * distance * tan(deg_to_rad(Rig.BASE_FOV) * 0.5)))
	check(worst <= Weather.MAX_STREAK, "o maior risco tem %.3f da altura da tela" % worst)
	check(before > 0.33, "sem o sumiço perto do olho seria %.2f" % before)
	var app = await S.city_app(tree)
	app.stream.delta_applied.emit(O.delta({"climate": W.climate()}))
	var weather = app.world_view.weather
	var drop: ShaderMaterial = weather.rain.draw_pass_1.material
	eq(drop.get_shader_parameter("near_fade"), Weather.NEAR_FADE, "a placa recebe o sumiço")
	weather.set_daylight(1.0)
	eq(weather.glow, 1.0, "de dia a gota é clara")
	weather.set_daylight(0.0)
	check(weather.glow < 0.45 and drop.get_shader_parameter("glow") == weather.glow, "de noite ela escurece com a rua (%.2f)" % weather.glow)
	app.queue_free()


## A caixa da casa aberta chega à gota e ao floco: o raio do olho que passa por eles e entra nela não os desenha.
func test_nothing_falls_between_the_camera_and_the_open_room() -> void:
	var app = await S.city_app(tree)
	app.stream.delta_applied.emit(O.delta({"climate": W.climate()}))
	var weather = app.world_view.weather
	var box := AABB(Vector3(3, 0, 4), Vector3(5, 4, 6))
	weather.shelter(box)
	for falling in [weather.rain, weather.snow]:
		var made: ShaderMaterial = falling.draw_pass_1.material
		eq([made.get_shader_parameter("room_min"), made.get_shader_parameter("room_max")], [box.position, box.end], "%s sabe onde é o cômodo" % falling.name)
		check("enters_room(wpos, ray, room_min, room_max)" in made.shader.code, "e a conta do raio está na placa")
	weather.shelter(AABB())
	eq(weather.rain.draw_pass_1.material.get_shader_parameter("room_max"), Vector3.ZERO, "casa fechada: a chuva volta inteira")
	app.queue_free()


func test_the_light_step_dresses_the_trees_and_lights_the_windows_of_the_held_hour() -> void:
	var app = await S.city_app(tree)
	app.stream.delta_applied.emit(O.delta({"climate": W.climate()}))
	for season: String in ["summer", "winter"]:
		await DevSteps.run(app, ["light:12,%s,clear" % season])
		eq(app.store.climate.weather.foliage.fraction, 1.0 if season == "summer" else 0.0, "a folhagem de %s" % season)
	var home: int = app.store.building_states.keys()[0]
	var info: Dictionary = app.store.buildings[home]
	for id in app.store.npcs:
		app.store.npcs[id].cell = Vector2i(-50, -50)
	var someone: Dictionary = app.store.npcs[app.store.npcs.keys()[0]]
	someone.cell = info.cell + info.footprint[0].cell
	someone.action = 0
	await DevSteps.run(app, ["light:21"])
	check(app.store.building_states[home].lit, "gente acordada em casa na hora presa da noite: janela acesa")
	someone.action = 1
	await DevSteps.run(app, ["light:21"])
	check(not app.store.building_states[home].lit, "dormindo, apagada")
	someone.action = 0
	await DevSteps.run(app, ["light:12"])
	check(not app.store.building_states[home].lit, "de dia, apagada")
	app.queue_free()
