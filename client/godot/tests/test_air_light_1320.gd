extends "res://tests/test_base.gd"
## #1320 etapa 4: feixes na mata e na janela, lampiões que iluminam e halo; sem o caso em cena, nenhum nó.

const Shafts := preload("res://Scenes/render/light_shafts.gd")
const Air := preload("res://Scenes/render/air_light.gd")
const Street := preload("res://Scenes/render/street_lights.gd")
const LampPosts := preload("res://Scenes/render/lamp_posts.gd")
const LampGlow := preload("res://Scenes/render/lamp_glow.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")
const Leaf := preload("res://Scenes/render/leaf_material.gd")


class Woods:
	func crowns_near(_at: Vector3, _reach: float, most: int) -> PackedVector3Array:
		var out := PackedVector3Array()
		for k in most:
			out.append(Vector3(k, 3.0, 2.0))
		return out


func _sky(golden: float, outside := true) -> Dictionary:
	return {"golden": golden, "cover": 0.3, "sun": Vector3(0.6, 0.25 + 1.5 * (1.0 - golden), 0.0).normalized(), "light": 0.4, "mist": 0.5, "outside": outside}


func test_only_the_window_that_faces_the_sun_lets_a_beam_in() -> void:
	var beam := Shafts.new()
	var sun := Vector3(0.8, 0.5, 0.0).normalized()
	var windows := [[Vector3(5, 1, 0), Vector3.RIGHT, 0.6, 0.6], [Vector3(0, 1, 0), Vector3.LEFT, 0.6, 0.6]]
	eq(beam.through_windows(windows, sun), 1, "a de leste, com o sol a leste")
	var box: AABB = beam.mesh.get_aabb()
	check(box.position.x < 4.0 and box.position.y < 0.5, "o feixe entra e desce")
	beam.shine(0.1, Color.WHITE)
	check(beam.visible, "aceso")
	eq(beam.through_windows(windows, Vector3(0.8, -0.2, 0)), 0, "sol posto: nenhum")
	beam.shine(0.1, Color.WHITE)
	check(not beam.visible, "sem lâmina não há desenho")
	beam.free()


func test_forest_beams_need_low_sun_and_open_sky() -> void:
	eq(Air.slant(Vector3(0.4, 0.9, 0.0).normalized(), 1.0), 0.0, "sol a pino")
	eq(Air.slant(Vector3(0.95, 0.3, 0.0).normalized(), 0.5), 1.0, "sol baixo entra de lado")
	eq(Air.slant(Vector3(0.95, 0.3, 0.0).normalized(), 0.0), 0.0, "à noite não há sol")
	eq(Air.forest_strength(0.0, 0.3, 1.0), 0.0, "sem sol de lado não há feixe")
	eq(Air.forest_strength(1.0, 0.9, 1.0), 0.0, "céu fechado")
	check(Air.forest_strength(1.0, 0.3, 1.0) > Air.forest_strength(1.0, 0.3, 0.0), "a névoa engrossa o feixe")


func test_the_air_makes_nothing_without_the_case() -> void:
	Levels.restore({})
	var air := Air.new()
	air.scenery = Woods.new()
	var around := Environment.new()
	air.step(Vector3.ZERO, Vector3(0, 5, 5), {}, _sky(0.0), around)
	check(air.forest == null and air.street.lights.is_empty(), "dia alto: nem feixe nem luz")
	air.step(Vector3.ZERO, Vector3(0, 5, 5), {}, _sky(1.0), around)
	check(air.forest != null and air.forest.visible, "fim de tarde na mata")
	air.step(Vector3.ZERO, Vector3(0, 5, 5), {}, _sky(1.0, false), around)
	check(not air.forest.visible, "dentro de casa, apagado")
	check(not around.volumetric_fog_enabled, "o volume só no nível dele")
	Levels.put("rays", 2)
	air.step(Vector3.ZERO, Vector3(0, 5, 5), {}, _sky(1.0), around)
	check(around.volumetric_fog_enabled and not air.forest.visible, "Volume troca a lâmina pela névoa que recebe luz")
	Levels.restore({})
	air.free()


func test_the_nearest_lamps_light_for_real_and_only_at_night() -> void:
	Levels.restore({})
	var glow := LampGlow.new()
	glow.posts = LampPosts.new()
	for id in 20:
		glow.posts._lamps[id] = PackedVector2Array([Vector2(id * 2.0, 0.0)])
	glow.in_city = true
	var street := Street.new()
	street.glow = glow
	street.step(Vector3.ZERO, 0.0)
	eq(street.lights.size(), 0, "de dia nada")
	glow.set_level(1.0)
	street.step(Vector3.ZERO, 0.0)
	eq(street.lights.size(), Street.COUNT[1], "conta fixa")
	check(street.lights[0].position.x < 1.0 and street.lights[-1].position.x < Street.COUNT[1] * 2.0, "as mais perto")
	for sky: Array in [[1.0, 0.0, false], [0.35, 0.0, false], [0.25, 0.45, true], [0.05, 0.0, true]]:
		street.step(Vector3.ZERO, 0.0, Street.gloom(sky[0], sky[1]))
		eq(street.visible, sky[2], "luz do dia %s e nuvem %s: quem decide é a luz que há no céu" % [sky[0], sky[1]])
	var last := 0.0
	for k in 41: # do dia claro à noite
		street.step(Vector3.ZERO, 0.0, k / 40.0)
		var shown: float = street.lights[0].light_energy if street.visible else 0.0
		check(shown >= last and shown - last < Street.ENERGY * 0.25, "sobe aos poucos, sem estalo: %.2f -> %.2f" % [last, shown])
		last = shown
	street.step(Vector3.ZERO, 0.0, 1.0)
	check(street.halo == null, "ar limpo: sem halo")
	var lit := func(x: float) -> float: # quanto o lampião do meio (x = 20) ilumina com a vista em x
		street.step(Vector3(x, 0, 0), 0.0, 1.0)
		for light in street.lights:
			if light.visible and is_equal_approx(light.position.x, 20.0):
				return light.light_energy
		return 0.0
	var had := 0.0
	for k in 81: # a vista chega perto dele andando
		var has: float = lit.call(k * 0.25)
		check(absf(has - had) < Street.ENERGY * 0.25, "trocar de lampião não estala: %.2f -> %.2f" % [had, has])
		had = has
	for k in 5: # e para debaixo dele por meio segundo
		had = lit.call(20.0)
	check(had > Street.ENERGY * 0.95, "e debaixo dele a luz é inteira")
	street.step(Vector3(38, 0, 0), 0.8)
	eq(street.lights.size(), Street.COUNT[1], "a vista andou: as mesmas luzes")
	check(street.lights[0].position.x > 30.0, "agora as de lá")
	check(street.halo != null and street.halo.visible, "neblina: halo")
	Levels.put("lamps", 0)
	street.step(Vector3(38, 0, 0), 0.8)
	check(not street.visible, "desligada nas Opções")
	Levels.restore({})
	street.free()
	glow.free()


func test_lamps_at_the_same_distance_keep_three_lit() -> void:
	Levels.restore({})
	var glow := LampGlow.new()
	glow.posts = LampPosts.new()
	for id in 4: # os quatro cantos de um cruzamento
		glow.posts._lamps[id] = PackedVector2Array([Vector2(3, 0).rotated(id * PI * 0.5)])
	glow.in_city = true
	glow.set_level(1.0)
	var street := Street.new()
	street.glow = glow
	street.step(Vector3.ZERO, 0.0)
	var first: Array = street.lights.map(func(light: OmniLight3D) -> Vector3: return light.position)
	for at: Vector3 in [Vector3.ZERO, Vector3(0.3, 0, 0.3), Vector3(-0.3, 0, 0.3), Vector3(0.3, 0, -0.3), Vector3.ZERO]:
		for tick in 3:
			street.step(at * 0.99 + Vector3(0, tick, 0), 0.0)
		check(street.lights.all(func(light: OmniLight3D) -> bool: return light.visible and is_equal_approx(light.light_energy, Street.ENERGY)), "no meio do cruzamento as três seguem inteiras")
	eq(street.lights.map(func(light: OmniLight3D) -> Vector3: return light.position), first, "e nenhuma troca de canto por um passo")
	Levels.put("lamps", 2)
	street.step(Vector3.ZERO, 0.0)
	Levels.put("lamps", 1)
	for tick in 12:
		street.step(Vector3.ZERO, 0.0)
		check(street.lights.filter(func(light: OmniLight3D) -> bool: return light.visible).size() <= Street.COUNT[1], "de Muitas para Poucas: só as três")
	eq(street.lights.slice(0, 3).filter(func(light: OmniLight3D) -> bool: return light.visible).size(), 3, "e as três seguem acesas")
	glow.posts._lamps.erase(0)
	glow.posts.lamps_moved = true
	street.step(Vector3.ZERO, 0.0)
	for light in street.lights:
		check(light.position.x < 2.9 or not light.visible, "o poste que saiu não ilumina")
	street.free()
	glow.free()


func test_leaf_lets_light_through_and_holds_snow() -> void:
	var made := Leaf.make()
	check("BACKLIGHT" in made.shader.code and "lw_snow" in made.shader.code, "luz de trás e neve")
	check(Leaf.make().shader == made.shader, "um programa só")
