extends "res://tests/test_base.gd"
## #1320 etapa 1 (e #1091): o céu que ilumina, a gradação, a sombra macia das nuvens e o nível de cada efeito nas Opções.

const DayCycle := preload("res://Scenes/day_cycle.gd")
const SkyLight := preload("res://Scenes/render/sky_light.gd")
const CloudShade := preload("res://Scenes/render/cloud_shade.gd")
const Backdrop := preload("res://Scenes/render/sky_backdrop.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const Options := preload("res://Scenes/menu/options_screen.gd")


func _cycle() -> Array:
	Levels.restore({})
	var cycle := DayCycle.new()
	var environment := Environment.new()
	var sun := DirectionalLight3D.new()
	cycle.shade = CloudShade.new()
	cycle.bind(sun, environment, StandardMaterial3D.new())
	return [cycle, environment, sun]


func _free(parts: Array) -> void:
	parts[0].shade.free()
	parts[2].free()
	parts[0].free()


func test_the_sky_of_the_hour_lights_the_scene_by_day_only() -> void:
	var parts := _cycle()
	parts[0].hold(12.0)
	eq(parts[1].ambient_light_source, Environment.AMBIENT_SOURCE_SKY, "a ambiente vem do céu")
	check(parts[1].ambient_light_sky_contribution > 0.4, "de dia o céu pesa")
	var noon: Vector3 = parts[0].sky_light.material.get_shader_parameter("zenith")
	parts[0].hold(1.0)
	eq(parts[1].ambient_light_sky_contribution, 0.0, "à noite a ambiente é a cor única de sempre (#225)")
	var night: Vector3 = parts[0].sky_light.material.get_shader_parameter("zenith")
	check(noon.length() > night.length() * 5.0, "o céu do meio-dia é bem mais claro: %s %s" % [noon, night])
	_free(parts)


func test_the_light_sky_is_only_rebuilt_when_the_colour_moves() -> void:
	var parts := _cycle()
	parts[0].hold(12.0)
	var before: int = parts[0].sky_light.rebuilds
	for i in 50:
		parts[0].hold(12.0 + i * 0.0001)
	eq(parts[0].sky_light.rebuilds, before, "parado, nada é refeito")
	parts[0].hold(18.0)
	check(parts[0].sky_light.rebuilds > before, "o fim da tarde muda o céu")
	_free(parts)


func test_the_palette_moves_slowly_and_then_rests() -> void:
	var parts := _cycle()
	var light = parts[0].sky_light
	parts[0].hold(12.0)
	light.step(10.0)
	check(light.settled(), "assentada")
	var noon: Vector3 = light._now[1]
	parts[0].hold(17.8)
	eq(light._now[1], noon, "a troca não é de repente")
	light.step(0.5)
	check(light._now[1] != noon and not light.settled(), "anda")
	light.step(5.0)
	check(light.settled() and light._now[1].x > noon.x and light._now[1].z < noon.z, "o fim da tarde esquenta: %s -> %s" % [noon, light._now[1]])
	parts[0].set_place("indoors")
	var baked: int = light.bakes
	for i in 300:
		light.step(1.0 / 170.0)
	check(light.settled() and light.bakes - baked <= 17, "a troca refaz a curva umas dez vezes por segundo, não a cada quadro: %d" % (light.bakes - baked))
	parts[0].set_place("cave")
	check(not light.settled(), "e o lugar também muda a paleta")
	_free(parts)


func test_no_palette_burns_or_crushes_the_picture() -> void:
	for season in ["", "winter", "spring", "summer", "autumn"]:
		for night in [false, true]:
			for where in ["", "indoors", "cave"]:
				for dim in [0.0, 0.45]:
					var p: Array[Vector3] = SkyLight.palette(0.0 if night else 1.0, night, dim, 1.0, season, where)
					for c in 3:
						check(p[0][c] < 0.04 and absf(p[1][c] - 0.5) < 0.06 and p[2][c] > 0.93 and p[2][c] <= 1.0, "%s %s %s: %s" % [season, night, where, p])


## A placa lê a curva como textura linear: o tom `t` cai em `t * largura - 0,5` e a borda se repete.
func _read(image: Image, t: float) -> Vector3:
	var last := image.get_width() - 1
	var at := clampf(t * image.get_width() - 0.5, 0.0, last)
	var c := image.get_pixel(int(at), 0).lerp(image.get_pixel(mini(int(at) + 1, last), 0), fposmod(at, 1.0))
	return Vector3(c.r, c.g, c.b)


func test_the_curve_does_not_eat_the_shade() -> void:
	# com 16 pontos lidos sem o meio ponto da borda, 10/255 virava 3/255 e o rosto escuro na sombra sumia
	Levels.restore({})
	var parts := _cycle()
	var light = parts[0].sky_light
	for hour: float in [12.0, 0.0]:
		parts[0].hold(hour)
		light.step(5.0)
		var image := SkyLight.bake(light._now)
		var before := 0.0
		for v: float in [4.0, 10.0, 16.0, 30.0, 60.0, 128.0, 200.0, 250.0]:
			var seen := _read(image, v / 255.0)
			check(seen.distance_to(SkyLight.tone(light._now, v / 255.0)) < 0.006, "às %d h a placa lê %s o tom pretendido" % [hour, v])
			var plain := v if hour > 0.0 else v + (SkyLight.CONTRAST - 1.0) * (v - 127.5) # a noite é a da main: só o contraste
			check(seen.y * 255.0 > plain - 1.0 or v > 60.0, "às %d h %s não escurece: %.1f" % [hour, v, seen.y * 255.0])
			check(hour == 0.0 or v > 16.0 or seen.y * 255.0 > v * 1.9, "de dia o quase preto abre: %s -> %.1f" % [v, seen.y * 255.0])
			check(seen.y > before, "e a curva só sobe")
			before = seen.y
		check(_read(image, 0.0).x * 255.0 < 5.0, "o preto continua preto")
		if hour == 0.0:
			check(_read(image, 16.0 / 255.0).y * 255.0 < 19.0, "a noite não ganha a abertura da sombra")
	_free(parts)


## A luz que uma superfície de pé recebe do céu na sombra (sem o sol), por canal: a parte de cor única e a parte do céu, somada na esfera.
func _standing(parts: Array) -> Vector3:
	var env: Environment = parts[1]
	var m: ShaderMaterial = parts[0].sky_light.material
	var sum := Vector3.ZERO
	var weight := 0.0
	for i in 24:
		var up := -1.0 + (i + 0.5) / 12.0
		for k in 24:
			var side := sqrt(1.0 - up * up)
			var facing := maxf(cos(TAU * k / 24.0) * side, 0.0)
			var sky: Vector3 = (m.get_shader_parameter("horizon") as Vector3).lerp(m.get_shader_parameter("zenith"), pow(maxf(up, 0.0), 0.55)) * (m.get_shader_parameter("gain") as Vector3)
			sum += (m.get_shader_parameter("below") as Vector3).lerp(sky, smoothstep(-0.12, 0.06, up)) * facing
			weight += facing
	var flat: Vector3 = SkyLight._linear(env.ambient_light_color) * env.ambient_light_energy
	return flat.lerp(sum / weight, env.ambient_light_sky_contribution)


func test_the_open_shade_of_the_day_is_never_darker_than_the_single_color_was() -> void:
	# antes do #1320 a sombra do meio-dia recebia a cor única a 0,5 por todos os lados
	Levels.restore({})
	var parts := _cycle()
	for season in ["", "winter", "spring", "summer", "autumn"]:
		parts[0].season = season
		parts[0].hold(12.0)
		var was: Vector3 = SkyLight._linear(parts[1].ambient_light_color) * 0.5
		var now := _standing(parts)
		for c in 3:
			check(now[c] >= was[c] * 1.25, "%s: de pé na sombra chega %s, era %s" % [season, now, was])
		var sunny: Vector3 = SkyLight._linear(parts[2].light_color) * parts[2].light_energy * maxf(parts[2].basis.z.y, 0.0)
		var ambient: Vector3 = SkyLight._linear(parts[1].ambient_light_color) * parts[1].ambient_light_energy
		check((sunny.y + ambient.y) / ambient.y > 1.6, "%s: o sol ainda se separa da sombra: %.2f vezes" % [season, (sunny.y + ambient.y) / ambient.y])
	parts[0].hold(0.0)
	check(is_equal_approx(parts[1].ambient_light_energy, DayCycle.NIGHT_AMBIENT_ENERGY), "e a noite fica como era")
	_free(parts)


func test_the_shade_opens_with_the_grade_off_too() -> void:
	Levels.restore({})
	var parts := _cycle()
	Levels.put("grade", 0)
	parts[0].hold(12.0)
	parts[0].sky_light.step(5.0)
	check(parts[1].adjustment_color_correction != null, "a curva segue ligada")
	var now: Array[Vector3] = parts[0].sky_light._now
	check(SkyLight.tone(now, 0.04).y > 0.04 * 1.9, "o quase preto abre do mesmo jeito")
	var mid := SkyLight.tone(now, 0.5)
	check(absf(mid.x - mid.z) < 0.002, "e sem cor nenhuma")
	parts[0].hold(0.0)
	parts[0].sky_light.step(5.0)
	check(SkyLight.tone(parts[0].sky_light._now, 0.04).y < 0.04, "à noite não")
	Levels.restore({})
	_free(parts)


func test_the_weather_of_a_world_does_not_follow_to_the_title() -> void:
	var Detail := preload("res://Scenes/render/material_detail.gd")
	var world = preload("res://Scenes/world_view.gd").new()
	var parts := _cycle()
	tree.root.add_child(world)
	tree.root.add_child(parts[0].shade)
	Detail.weather(1.0, 0.8)
	parts[0].hold(12.0)
	parts[0].shade.apply(1.0, 0.4, Vector3.UP)
	check(CloudShade.told_dark > 0.0, "há mancha de nuvem no mundo")
	tree.root.remove_child(world)
	tree.root.remove_child(parts[0].shade)
	eq(Detail.told, Vector2.ZERO, "nem molhado nem neve no título")
	eq(CloudShade.told_dark, 0.0, "nem mancha")
	world.free()
	_free(parts)


func test_the_sky_is_mirrored_only_by_wet_ground() -> void:
	Levels.restore({})
	var parts := _cycle()
	var light = parts[0].sky_light
	eq(light.environment.reflected_light_source, Environment.REFLECTION_SOURCE_BG, "chão seco não espelha: nem a leitura se faz")
	light.soak(0.75)
	eq(light.environment.reflected_light_source, Environment.REFLECTION_SOURCE_SKY, "molhado, o céu aparece nele")
	light.soak(0.0)
	eq(light.environment.reflected_light_source, Environment.REFLECTION_SOURCE_BG, "secou")
	_free(parts)


func test_the_cloud_shadow_is_read_by_vertex() -> void:
	for code: String in [preload("res://Scenes/render/solid_material.gd").shader().code, preload("res://Scenes/render/terrain_surface.gd").code(), preload("res://Scenes/render/leaf_material.gd").make().shader.code,
			preload("res://Scenes/render/bark_material.gd").make().shader.code]:
		var vertex := code.substr(code.find("void vertex()"), code.find("void fragment()") - code.find("void vertex()"))
		check("cloud_at(" in vertex and "clouded" in code.substr(code.find("void fragment()")), "a mancha chega a cada superfície pelo vértice")


func test_cloud_shadow_is_light_and_follows_the_cover() -> void:
	check(CloudShade.DARKEST <= 0.3, "nunca mais que ~30%")
	check(CloudShade.strength(1.0, 0.38) > 0.2, "com nuvens soltas há mancha")
	eq(CloudShade.strength(0.0, 0.38), 0.0, "à noite não")
	eq(CloudShade.strength(1.0, 0.95), 0.0, "encoberto não tem mancha solta")
	var parts := _cycle()
	parts[0].hold(12.0)
	check(parts[0].shade.visible, "ao ar livre")
	parts[0].set_place("indoors")
	check(not parts[0].shade.visible, "dentro de casa não há mancha")
	parts[0].set_place("")
	Levels.put("clouds", 0)
	check(not parts[0].shade.visible, "desligada nas Opções some na hora")
	Levels.restore({})
	check(parts[0].shade.visible, "e volta")
	_free(parts)


func test_the_sun_disc_is_brighter_than_the_bloom_threshold_and_the_sky_is_not() -> void:
	check("vec3(5.0, 4.3, 3.1)" in Backdrop.SHADER, "o disco do sol passa do limiar do brilho")
	var look := DayCycle.sky_look(1.0, false, Color("a9c7d8"), {"cover": 0.38, "dim": 0.0}, Basis.IDENTITY, Color.WHITE, 0.8, Color.WHITE, 0.5)
	check(maxf(look.horizon.r, maxf(look.horizon.g, look.horizon.b)) < 1.0, "o céu em volta não")


func test_every_effect_has_levels_and_the_choice_is_kept() -> void:
	Levels.restore({})
	var path := "user://test_visual_1320.cfg"
	var settings = GameSettings.load_from(path)
	settings.path = path
	for key: String in Levels.EFFECTS:
		var effect: Dictionary = Levels.EFFECTS[key]
		check((effect.levels as Array).size() >= 2 and int(effect.start) < (effect.levels as Array).size() and String(effect.note) != "", key)
	settings.set_effect("ssao", 0)
	settings.save()
	Levels.restore({})
	eq(Levels.of("ssao"), int(Levels.EFFECTS.ssao.start), "a fábrica")
	GameSettings.load_from(path).apply(null)
	eq(Levels.of("ssao"), 0, "reaberto, o nível escolhido volta")
	DirAccess.remove_absolute(path)
	Levels.restore({})


func test_the_options_list_every_effect_and_apply_at_once() -> void:
	Levels.restore({})
	var parts := _cycle()
	var screen := Options.new()
	screen.settings = GameSettings.new()
	screen.settings.path = "user://test_visual_1320b.cfg"
	tree.root.add_child(screen)
	eq(screen.effect_picks.keys(), Levels.EFFECTS.keys(), "uma linha por efeito")
	screen.effect_picks.bloom.item_selected.emit(0)
	eq(parts[1].glow_enabled, false, "o brilho apaga na hora")
	screen.effect_picks.ssao.item_selected.emit(0)
	eq(parts[1].ssao_enabled, false, "a sombra de contato também")
	screen.queue_free()
	DirAccess.remove_absolute("user://test_visual_1320b.cfg")
	Levels.restore({})
	GameSettings.new().apply(null)
	_free(parts)


func test_the_flat_ground_gets_the_same_light_as_the_horizon() -> void:
	# sem isso a borda do mapa vira uma linha: o chão recebe o céu e o fundo, a cor única da ambiente
	var ambient := Vector3(0.55, 0.62, 0.78)
	var sky := {"horizon": Vector3(0.4, 0.55, 0.65), "zenith": Vector3(0.08, 0.24, 0.5), "glow": Vector3(1.0, 0.3, 0.05), "star_dir": Vector3(0.8, 0.6, 0.0)}
	var gain := SkyLight.level_gain(sky, ambient)
	var lit := {}
	for key: String in ["horizon", "zenith", "glow"]:
		lit[key] = (sky[key] as Vector3) * gain
	lit.star_dir = sky.star_dir
	check(SkyLight.level_gain(lit, ambient).distance_to(Vector3.ONE) < 0.01, "o céu igualado já não pede ganho")
	eq(SkyLight.level_gain(sky, Vector3.ZERO), Vector3.ONE, "sem a cor da ambiente, o céu fica como é")


func test_every_new_effect_is_warmed_behind_the_title() -> void:
	var holder := Node3D.new()
	tree.root.add_child(holder)
	var steps := preload("res://Scenes/render/prewarm_effects.gd").steps(holder)
	check(steps.size() >= 8, "folha, água, capim, vento, pegada, blocos, feixe, halo, luz e borrão (%d)" % steps.size())
	for item in steps:
		var before := holder.get_child_count()
		item.call()
		check(holder.get_child_count() > before, "cada item põe algo diante da câmera")
	holder.free()


func test_the_high_view_drops_the_contact_shadow_and_the_street_keeps_it() -> void:
	Levels.restore({})
	var env := Environment.new()
	var sky := preload("res://Scenes/render/sky_light.gd").new(env)
	check(env.ssao_enabled, "na rua, ligada")
	sky.look_from(sky.HIGH + 1.0)
	eq(env.ssao_enabled, false, "do alto não tem um pixel")
	sky.look_from(sky.HIGH - 1.0)
	eq(env.ssao_enabled, false, "na beira não pisca")
	sky.look_from(10.0)
	check(env.ssao_enabled, "de volta à rua")
