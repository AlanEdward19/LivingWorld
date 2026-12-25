extends "res://tests/test_base.gd"
## #926: a vila ao amanhecer e ao pôr do sol: a névoa baixa pela hora e pelo tempo do motor, os raios (a névoa recebe a sombra das casas) e a
## fumaça das chaminés com o vento do motor.

const S := preload("res://tests/test_street_life.gd")
const O := preload("res://tests/observable_fixtures.gd")
const W := preload("res://tests/test_weather.gd")
const Mist := preload("res://Scenes/render/dawn_mist.gd")
const Grid := preload("res://Scenes/grid.gd")
const TerrainRenderer := preload("res://Scenes/render/terrain_renderer.gd")
const Sheets := preload("res://Scenes/render/mist_sheets.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")
const Buildings := preload("res://Scenes/render/building_renderer.gd")

const CALM := {"precipitation": "none", "intensity": "none", "wind": 1.0, "wind_from": 270.0, "wet_pm": 500}


static func _at(hour: float, extra := {}) -> float:
	var weather := CALM.duplicate()
	weather.merge(extra, true)
	return Mist.strength(weather, hour, 6.0, 18.0)


func test_the_mist_gathers_before_dawn_and_the_sun_undoes_it() -> void:
	check(_at(6.0) > 0.95, "no nascer do sol, cheia: %.2f" % _at(6.0))
	check(_at(5.0) > 0.2 and _at(5.0) < _at(6.0), "ela se junta antes")
	check(_at(7.2) < _at(6.0) and _at(7.2) > 0.0, "e o sol a vai desfazendo")
	eq([_at(8.0), _at(12.0), _at(0.0)], [0.0, 0.0, 0.0], "de dia e no meio da noite, nenhuma")
	check(_at(18.5) > 0.3 and _at(18.5) < _at(6.0), "ao anoitecer, mais fraca: %.2f" % _at(18.5))


func test_wind_drought_and_storm_leave_no_mist_and_wet_ground_gives_more() -> void:
	eq(Mist.strength({}, 6.0, 6.0, 18.0), 0.0, "sem o tempo do motor, nada inventado")
	for none: Dictionary in [{"wind": 8.0}, {"drought": true}, {"heat_wave": true}, {"storm": true}]:
		eq(_at(6.0, none), 0.0, "sem névoa com %s" % none)
	check(_at(6.0, {"wet_pm": 0}) < _at(6.0, {"wet_pm": 500}) * 0.6, "chão seco dá pouca")
	eq(_at(6.0, {"precipitation": "rain", "intensity": "heavy"}), 0.0, "nem com chuva forte")
	var drizzle := _at(6.0, {"precipitation": "rain", "intensity": "light"})
	check(drizzle > 0.5 and drizzle < _at(6.0), "a fraca só a afina: %.2f" % drizzle)
	check(_at(6.0, {"wind": 4.5}) < _at(6.0) and _at(6.0, {"wind": 4.5}) > 0.0, "a brisa a afina")


func test_the_city_draws_one_mist_mesh_only_while_there_is_mist_and_never_over_the_open_house() -> void:
	var app = await S.city_app(tree)
	var mist = app.world_view.mist
	app.stream.delta_applied.emit(O.delta({"climate": W.climate({"precipitation": "none", "intensity": "none", "storm": false, "windMs": 1.0, "groundWetPm": 500})}))
	app.day_cycle.hold(12.0)
	app._update_air(0.1)
	check(not mist.visible, "ao meio-dia nem é desenhada")
	app.day_cycle.hold(app.day_cycle.sunrise)
	app._update_air(0.1)
	check(mist.visible and mist.level > 0.9, "no nascer do sol: %.2f" % mist.level)
	eq(mist.material.get_shader_parameter("amount"), mist.level, "a placa recebe a força")
	mist.set_land({}, Rect2(0, 0, 14, 9)) # o terreno do mapa (`terrain.land_drawn`)
	check(app.world_view.terrain.land_drawn.is_connected(mist.set_land), "o terreno novo refaz os lençóis")
	eq(mist.mesh.get_surface_count(), 1, "todos os lençóis num desenho só")
	check(mist.mesh.get_aabb().end.y < 1.0, "baixa: rente ao chão")
	check(mist.material.render_priority < 0, "desenhada antes dos rótulos")
	var box := AABB(Vector3(3, 0, 4), Vector3(5, 4, 6))
	app.world_view.weather.shelter(box)
	app._update_air(0.1)
	eq([mist.material.get_shader_parameter("room_min"), mist.material.get_shader_parameter("room_max")], [box.position, box.end], "não tapa a casa aberta")
	var home: int = app.world_view.buildings.nodes.keys()[0]
	var walls: AABB = app.world_view.buildings.nodes[home].get_meta("box")
	var info: Dictionary = app.store.buildings[home]
	var eye: Vector3 = preload("res://Scenes/grid.gd").to_world(info.cell + info.footprint[0].cell) + Vector3(0, walls.position.y + 0.8, 0)
	eq(app.world_view.house_box_at(eye), walls, "quem está dentro de casa não vê névoa no cômodo")
	eq(app.world_view.house_box_at(Vector3(-40, 1, -40)), AABB(), "na rua, vê")
	mist.in_city = false
	check(not mist.visible, "no mapa-múndi não há")
	app.queue_free()


## A deriva volta a zero de tempos em tempos: em nenhum dos dois lençóis a névoa pode saltar nessa hora.
func test_the_mist_drifts_without_a_jump_when_the_drift_starts_over() -> void:
	var mist := Mist.new()
	mist.in_city = true
	mist.apply(CALM, 6.0, 6.0, 18.0)
	check("drift * (1.0 + of * LAYER_DRIFT)" in Mist.SHADER and not "LAYER_DRIFT" in mist.material.shader.code, "a placa usa o mesmo passo do lençol de cima")
	var before := Vector2.ZERO
	var moved := 0.0
	var starts_over := 0
	var worst := 0.0
	for i in 250:
		mist.step(20.0)
		var now: Vector2 = mist.material.get_shader_parameter("drift")
		if i > 0 and now.x > before.x:
			starts_over += 1
		for layer in Sheets.LAYERS.size():
			var by := (now - before) * (1.0 + layer * Mist.LAYER_DRIFT)
			worst = maxf(worst, (by - by.round()).length()) # o ruído se repete a cada 1: volta inteira não se vê
			moved = maxf(moved, absf(by.x))
		before = now
	check(starts_over > 0 and moved > 1.0, "o teste passou pela volta")
	check(worst < 0.06, "o maior passo num lençol foi %.3f do ruído" % worst)
	mist.free()


## Céu fechado: a névoa pode ficar, os raios não.
func test_a_closed_sky_has_no_sun_rays() -> void:
	eq(Mist.rays(CALM), 1.0, "céu aberto")
	for closed: Dictionary in [{"precipitation": "rain", "intensity": "light"}, {"precipitation": "snow", "intensity": "light"}, {"storm": true}]:
		eq(Mist.rays(closed), 0.0, "nenhum raio com %s" % closed)
	var mist := Mist.new()
	mist.apply({"precipitation": "rain", "intensity": "light", "wet_pm": 500, "wind": 1.0}, 6.0, 6.0, 18.0)
	check(mist.level > 0.5, "ainda há névoa")
	eq(mist.material.get_shader_parameter("rays"), 0.0, "e a placa recebe o céu fechado")
	mist.apply(CALM, 6.0, 6.0, 18.0)
	eq(mist.material.get_shader_parameter("rays"), 1.0, "abriu, voltam")
	mist.free()


## A névoa passa por cima do riacho e da nascente: a água é pintada antes dela (e do resto que é transparente).
func test_the_mist_is_painted_over_the_water() -> void:
	var water := Water.new()
	water.rebuild({Vector2i(2, 2): true, Vector2i(9, 9): true, Vector2i(9, 10): true, Vector2i(9, 11): true, Vector2i(9, 12): true, Vector2i(9, 13): true})
	var mist := Mist.new()
	for made: ShaderMaterial in [water.material, water.spring_material]:
		check(made.render_priority < mist.material.render_priority, "água %d antes da névoa %d" % [made.render_priority, mist.material.render_priority])
	check(mist.material.render_priority < 0, "e a névoa antes do resto")
	mist.free()
	water.free()


## Os raios são a sombra das casas na névoa: o material não pode perder a sombra nem a luz do sol.
func test_the_mist_takes_the_shadow_of_the_houses() -> void:
	var code: String = Mist.new().material.shader.code
	check("LIGHT_COLOR * mix(0.6, ATTENUATION, rays)" in code, "a luz do sol passa pela sombra (a imagem é provada por `tools/mist_proof.gd`)")
	check(not "unshaded" in code and not "shadows_disabled" in code, "e o material a recebe")


func test_the_chimney_smoke_leans_with_the_wind_of_the_engine() -> void:
	var app = await S.city_app(tree)
	var buildings = app.world_view.buildings
	var process := Buildings._smoke_process()
	app.stream.delta_applied.emit(O.delta({"climate": W.climate({"windMs": 0.0, "windFromDeg": 270.0})}))
	app._update_air(0.1)
	eq(process.direction, Vector3.UP, "sem vento, sobe reta")
	eq([process.gravity.x, process.gravity.z], [0.0, 0.0], "e nada a leva")
	app.stream.delta_applied.emit(O.delta({"climate": W.climate({"windMs": 10.0, "windFromDeg": 270.0})}))
	app._update_air(0.1)
	check(process.direction.x > 0.4 and absf(process.direction.z) < 0.01, "vento de oeste: sai para leste: %s" % process.direction)
	check(process.gravity.x > 0.3, "e é levada para leste")
	for other: ParticleProcessMaterial in buildings.batches.smoke_processes():
		eq(other.gravity, process.gravity, "a mesma em todo lote")
	buildings.set_smoke_light(0.0)
	check((Buildings._smoke_puff().material as StandardMaterial3D).albedo_color.r < 0.5, "à noite a fumaça não brilha")
	app.queue_free()


## Um vale de `size` × `size` células ao longo do eixo z: fundo plano no meio e encostas de `slope` metros por célula.
func _valley(size: int, slope: float) -> void:
	Grid.cell_meters = 1.5
	var corners := PackedFloat32Array()
	for y in size + 1:
		for x in size + 1:
			corners.append(maxf(absf(x - size / 2.0) - 8.0, 0.0) * slope)
	Grid.use_hills(corners.to_byte_array(), size, size)


## Os pontos dos lençóis: [lugar, altura do lençol sobre o chão do motor, quanto junta, usado por algum triângulo].
func _points(mesh: ArrayMesh) -> Array:
	var arrays := mesh.surface_get_arrays(0)
	var used := {}
	for i in arrays[Mesh.ARRAY_INDEX]:
		used[i] = true
	var out: Array = []
	for i in arrays[Mesh.ARRAY_VERTEX].size():
		var at: Vector3 = arrays[Mesh.ARRAY_VERTEX][i]
		out.append([at, at.y - Grid.lift_at(at.x, at.z), arrays[Mesh.ARRAY_TEX_UV][i].y, used.has(i)])
	return out


func test_the_flat_world_keeps_the_two_flat_sheets() -> void:
	Grid.clear_hills()
	var points := _points(Sheets.build(Rect2(0, 0, 40, 30)))
	eq(points.size(), 8, "dois retângulos, sem malha a mais")
	for point in points:
		check(point[1] in [Sheets.LAYERS[0], Sheets.LAYERS[1]] or absf(point[1] - Sheets.LAYERS[1]) < 0.001 or absf(point[1] - Sheets.LAYERS[0]) < 0.001, "na altura de sempre: %s" % point[1])
		eq(point[2], 1.0, "inteira em toda parte")


## No vale os lençóis andam com o chão, a névoa é inteira no fundo e nenhuma no alto da encosta.
func test_the_mist_follows_the_hills_and_pools_in_the_valley() -> void:
	_valley(120, 0.8)
	var points := _points(Sheets.build(Rect2(0, 0, 120, 120)))
	var off := 0.0
	var bottom := 1.0
	var high := 0.0
	var drawn_high := 0
	for point in points:
		var at: Vector3 = point[0]
		if at.x < 0.0 or at.z < 0.0 or at.x > 120.0 or at.z > 120.0:
			continue
		off = maxf(off, minf(absf(point[1] - Sheets.LAYERS[0]), absf(point[1] - Sheets.LAYERS[1])))
		if absf(at.x - 60.0) <= 6.0:
			bottom = minf(bottom, point[2])
		elif absf(at.x - 60.0) >= 40.0:
			high = maxf(high, point[2])
			drawn_high += int(point[3])
	check(off < 0.01, "o lençol fica na altura dele sobre o chão do motor (erro %.3f)" % off)
	check(bottom > 0.95, "inteira no fundo do vale: %.2f" % bottom)
	check(high < 0.05, "nenhuma na encosta alta: %.2f" % high)
	eq(drawn_high, 0, "e lá nem há malha")
	Grid.clear_hills()


## Um planalto é o fundo de si mesmo: a névoa não depende da altura no mapa, e sim de haver para onde o ar frio escorrer.
func test_high_flat_ground_keeps_its_mist() -> void:
	Grid.cell_meters = 1.5
	var corners := PackedFloat32Array()
	corners.resize(41 * 41)
	corners.fill(30.0)
	Grid.use_hills(corners.to_byte_array(), 40, 40)
	var lifts := PackedFloat32Array()
	lifts.resize(400)
	lifts.fill(20.0)
	check(Array(Sheets.pooled(lifts, 20, 5)).all(func(share): return share == 1.0), "plano, no alto: inteira")
	Grid.clear_hills()


## O terreno com relevo entrega a malha pronta (feita no fio dele); o mundo plano não paga nada.
func test_the_terrain_hands_the_mist_its_mesh_and_a_flat_world_goes_back_to_the_plane() -> void:
	var cells := {}
	for y in 40:
		for x in 40:
			cells[Vector2i(x, y)] = "grass"
	var terrain := TerrainRenderer.new()
	_valley(40, 0.8)
	var made: Dictionary = terrain._job(cells, {}, []).call()
	check(made.land.get("mist") is ArrayMesh, "a malha veio com o chão")
	var mist := Mist.new()
	mist.set_land(made.land, Rect2(0, 0, 40, 40))
	eq(mist.mesh, made.land.get("mist"), "e a névoa a usa")
	made.root.free()
	Grid.clear_hills()
	made = terrain._job(cells, {}, []).call()
	check(not made.land.has("mist"), "sem relevo, nada a mais no chão")
	mist.set_land(made.land, Rect2(0, 0, 40, 40))
	eq(mist.mesh.surface_get_array_len(0), 8, "e os lençóis voltam a ser planos")
	made.root.free()
	mist.free()
	terrain.free()


## Um lençol só, na rua e de cima: o segundo dobrava os pontos com leitura de sombra. E onde não há névoa sai antes de ler o que está atrás.
func test_the_mist_paints_one_sheet_in_every_view() -> void:
	var mist := Mist.new()
	var code: String = mist.material.shader.code
	check(mist.material.get_shader_parameter("one_sheet"), "um só")
	check("if (one_sheet) {" in code, "a vista de cima também")
	check("body += density(wpos.xz, 1.0)" in code, "e nela a névoa do outro continua")
	check(code.find("discard") < code.find("textureLod(depth"), "o ponto sem névoa não paga a profundidade")
	mist.free()


## A névoa rala onde encosta em parede, tronco ou gente (a imagem é provada por `tools/mist_proof.tscn`, que precisa de placa).
func test_the_mist_reads_what_is_behind_it() -> void:
	var mist := Mist.new()
	var code: String = mist.material.shader.code
	check("hint_depth_texture" in code and "smoothstep(0.0, rise * %s, gap)" % str(Mist.MEET) in code, "apaga pela distância ao que está atrás")
	mist.free()
