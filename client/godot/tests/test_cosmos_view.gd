extends "res://tests/test_base.gd"
## #689: a vista em cada escala, com o servidor de exemplo: o que aparece, quantos desenhos, clique, viagem, som, memória. O desenho em si
## é conferido por captura (`docs/cosmos.md`); aqui se prova que cada camada entra, sai e recebe o que o shader espera.

const Kit := preload("res://tests/cosmos_kit.gd")
const Scale := preload("res://Scenes/cosmos/cosmos_scale.gd")
const Textures := preload("res://Scenes/cosmos/cosmos_textures.gd")
const Sound := preload("res://Scenes/cosmos/cosmos_sound.gd")
const Quality := preload("res://Scenes/cosmos/cosmos_quality.gd")
const Ground := preload("res://Scenes/cosmos/cosmos_ground.gd")
const Terrain := preload("res://Scenes/cosmos/cosmos_terrain.gd")
const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const Steps := preload("res://Scenes/cosmos/cosmos_steps.gd")
const MAX_DRAWS := 150


func _drop(v: Node) -> void:
	var data = v.data
	v.queue_free()
	await tree.process_frame
	data.close()


func _shown(layer: Node) -> int:
	return layer.find_children("*", "GeometryInstance3D", true, false).filter(func(n): return n.is_visible_in_tree()).size()


func _uniform(node: GeometryInstance3D, field: String) -> Variant:
	return node.material_override.get_shader_parameter(field)


func test_planet_scale_shows_surface_clouds_storms_and_the_real_cities() -> void:
	var v = await Kit.view(tree)
	v.host.at_hour = 0.0
	v.host.light = 0.0
	Kit.put(v, 0.4) # a hora mudou de repente: perto do chão a câmera acompanha o planeta
	Kit.put(v, 1.0)
	var planet: MeshInstance3D = v.bodies.nodes[v.model.body_id]
	check(planet.visible and planet.get_meta("look") == "planet", "o planeta com relevo está na tela")
	eq(_uniform(planet, "land_tex"), v.data.surfaces[v.model.body_id].land, "com a superfície da rota")
	eq(_uniform(planet, "has_weather"), true, "as nuvens seguem o tempo da rota")
	eq(_uniform(planet, "storm_count"), v.data.weathers[v.model.body_id].storms.size(), "e as tempestades também")
	check(float(_uniform(planet, "air")) > 0.5, "há atmosfera")
	check(float(_uniform(planet, "aurora")) > 0.5, "a tempestade solar em curso acende a aurora")
	check(float(_uniform(planet, "meteors")) > 0.0, "e a chuva de meteoros aparece")
	eq(v.lights.seen.size(), v.host.towns.size(), "as luzes são as das cidades do mundo, nenhuma inventada")
	v.host.towns = []
	Kit.put(v, 1.0)
	eq(v.lights.shown, v.lights.contacts.size(), "sem cidade, só o contato da incursão brilha")
	eq(v.scale_name(), "Planeta")
	check(v.draw_count() < MAX_DRAWS, "%d desenhos" % v.draw_count())
	await _drop(v)


func test_system_scale_shows_orbits_belts_comet_and_every_body() -> void:
	var v = await Kit.view(tree)
	Kit.put(v, Scale.SYSTEM)
	for id in v.model.system.order:
		var b: Dictionary = v.model.body(id)
		if b.parent == v.model.system.star:
			check(v.bodies.nodes[id].visible, "%s está na tela" % b.name)
	eq(v.orbits.visible, true)
	eq(_shown(v.orbits), 1 + v.model.system.belts.size() + 1, "as órbitas num desenho só, um por cinturão e a cauda do cometa")
	for item in v.orbits._belts:
		check(item.node is MultiMeshInstance3D and item.node.multimesh.instance_count <= v.orbits.MAX_ROCKS, "cinturão em MultiMesh")
	eq(v.scale_name(), "Sistema")
	check(v.draw_count() < MAX_DRAWS, "%d desenhos" % v.draw_count())
	await _drop(v)


func test_star_and_giant_and_black_hole_wear_their_own_shader() -> void:
	var v = await Kit.view(tree)
	Kit.put(v, 1.0, v.model.system.star)
	var star: MeshInstance3D = v.bodies.nodes[v.model.body_id]
	eq(star.get_meta("look"), "star")
	check(float(_uniform(star, "flare")) > 0.0, "a tempestade solar solta uma erupção")
	Kit.put(v, 1.0, "home_p6")
	eq(v.bodies.nodes["home_p6"].get_meta("look"), "gas", "gigante de faixas")
	check((_uniform(v.bodies.nodes["home_p6"], "ring_inner_outer") as Vector3).y > 2.0, "com os anéis da rota")
	await v.data.system("s-hole")
	v.model.anchor(v.data.universe.id, "s-hole", "")
	Kit.put(v, 1.0)
	var hole: MeshInstance3D = v.bodies.nodes[v.model.body_id]
	eq(hole.get_meta("look"), "hole")
	check(float(_uniform(hole, "disk_out")) > float(_uniform(hole, "disk_in")), "com disco de acreção")
	eq(v.scale_name(), "Buraco negro")
	check(v.draw_count() < MAX_DRAWS, "%d desenhos" % v.draw_count())
	await _drop(v)


func test_star_scale_shows_the_neighbours_of_the_server() -> void:
	var v = await Kit.view(tree)
	Kit.put(v, Scale.STARS)
	eq(v.heavens._star_count, v.data.neighbours.size(), "todas as estrelas da rota estão no desenho")
	check(v.heavens.seen.size() > 0 and v.heavens.seen.keys().all(func(id): return v.name_of({"kind": "star", "id": id}) != id), "só as que têm nome ganham rótulo")
	var clicked := 0
	for s in v.data.neighbours.slice(0, 400): # a que está sozinha no seu ponto da tela é a que o clique acha
		var at: Vector2 = v.heavens._project(v.heavens._to_screen * v.heavens._places[v.data.neighbour_at[s.id]])
		if s.name == "" and Rect2(Vector2.ZERO, v.heavens._size).has_point(at) and v.pick(at) == {"kind": "star", "id": s.id}:
			clicked += 1
			v.hover(at)
			v.step(Kit.DT)
			check(v.heavens.seen.has(s.id), "a do cursor é marcada, mesmo sem nome")
	check(clicked > 20, "e as sem nome também podem ser clicadas (%d)" % clicked)
	eq(_shown(v.orbits), 0, "as órbitas já saíram")
	eq(_shown(v.multiverse), 0, "e as bolhas não chegaram")
	check(v.draw_count() < MAX_DRAWS, "%d desenhos" % v.draw_count())
	await _drop(v)


func test_thousands_of_stars_do_not_cost_the_frame() -> void:
	var v = await Kit.view(tree)
	var many: Array = v.data.neighbours.duplicate()
	while many.size() < 5000:
		var s: Dictionary = many[many.size() % v.data.neighbours.size()].duplicate()
		s.id = "extra%d" % many.size()
		s.name = ""
		many.append(s)
	v.data.neighbours = many
	for i in many.size():
		v.data.neighbour_at[many[i].id] = i
	Kit.put(v, Scale.STARS)
	eq(v.heavens._star_count, 5000)
	var times: Array[int] = []
	for i in 60:
		var from := Time.get_ticks_usec()
		v.step(Kit.DT)
		times.append(Time.get_ticks_usec() - from)
	times.sort()
	check(times[30] < 6000, "5 mil estrelas: %.2f ms de script por quadro" % (times[30] / 1000.0))
	await _drop(v)


func test_galaxy_scale_draws_the_galaxy_of_the_server() -> void:
	var v = await Kit.view(tree)
	Kit.put(v, Scale.GALAXY)
	check(_shown(v.heavens) > 0, "a galáxia está na tela")
	eq(_shown(v.bodies), 0, "nenhum corpo é desenhado daqui")
	eq(v.heavens.galaxy_look(v.model).arms, 4.0, "com os braços que o motor disse")
	eq(v.scale_name(), "Galáxia")
	eq(v.place_name(), "Espiral Mansa")
	check(v.draw_count() < MAX_DRAWS, "%d desenhos" % v.draw_count())
	await _drop(v)


func test_multiverse_scale_links_the_universes_of_the_server() -> void:
	var v = await Kit.view(tree)
	Kit.put(v, Scale.MULTIVERSE)
	eq(v.multiverse.seen.size(), v.data.universes.size(), "uma bolha por universo")
	check(v.multiverse.seen.has(v.data.universe.id), "o universo aberto é um deles, apesar do outro nome na rota")
	eq(v.name_of({"kind": "universe", "id": v.data.universe.id}), "Origem")
	check(_shown(v.multiverse) <= 4, "bolhas e linhas em poucos desenhos")
	var roots: Array = v.data.universes.filter(func(u): return u.parent == "")
	for a in v.data.universes:
		var mine: float = v.multiverse.tint_of(a.id).h
		for b in roots:
			var gap := absf(angle_difference(mine * TAU, v.multiverse.tint_of(b.id).h * TAU)) / TAU
			if a.parent == b.id:
				check(gap < 0.06, "%s tem a cor da família de %s (%.2f)" % [a.name, b.name, gap])
			elif a.parent == "" and a.id != b.id:
				check(gap > 0.12, "%s e %s, sem parentesco, não se confundem (%.2f)" % [a.name, b.name, gap])
	check(v.draw_count() < MAX_DRAWS, "%d desenhos" % v.draw_count())
	await _drop(v)


## Um ramo nasceu do mesmo céu: a galáxia dele é a mesma. A de um universo alheio é outra.
func test_a_branch_has_the_galaxy_of_its_origin() -> void:
	var v = await Kit.view(tree)
	var home: Dictionary = v.heavens.galaxy_look(v.model)
	for u in v.data.universes:
		v.model.universe_id = u.id
		var look: Dictionary = v.heavens.galaxy_look(v.model)
		eq(look.galaxy_seed == home.galaxy_seed, u.cosmos == v.data.universe.id, "%s" % u.name)
	v.model.universe_id = v.data.universe.id
	await _drop(v)


func test_an_incursion_puts_the_other_planet_in_the_sky() -> void:
	var v = await Kit.view(tree)
	Kit.put(v, 1.0)
	check(v.bodies.other != null and v.bodies.other.visible, "o planeta do outro universo está no céu")
	eq(v.name_of({"kind": "body", "id": "incursion:i-1"}), "Mar sem Fim", "com o nome dele")
	eq(v.lights.contacts.size(), 1, "e o ponto de contato brilha no chão")
	v.data.incursions = []
	Kit.put(v, 1.0)
	check(not v.bodies.other.visible, "sem incursão, sem planeta")
	await _drop(v)


func test_no_scale_ever_passes_the_draw_budget() -> void:
	var v = await Kit.view(tree)
	var worst := 0
	for i in 81:
		Kit.put(v, i * 0.05)
		worst = maxi(worst, v.draw_count())
		if i > 2:
			check(v.draw_count() > 0, "nenhuma escala fica vazia (%.2f)" % (i * 0.05))
	check(worst < MAX_DRAWS, "do mapa ao multiverso: no máximo %d desenhos" % worst)
	await _drop(v)


func test_a_click_shows_data_and_travels() -> void:
	var v = await Kit.view(tree)
	Kit.put(v, Scale.SYSTEM)
	var what: Dictionary = v.pick(v.bodies.on_screen["home_p6"].at)
	eq(what, {"kind": "body", "id": "home_p6"}, "o cursor acha o planeta")
	v.choose(what)
	check(v.hud.card.visible and v.hud.card.text().contains("Diadema") and v.hud.card.text().contains("Anéis"), "o cartão mostra os dados dele")
	check(v.hud.card.text().contains(" °C") and not v.hud.card.text().contains(" K"), "a temperatura de um planeta em graus Celsius")
	v.hud.card.show_for({"kind": "body", "id": v.data.systems[v.data.universe.system].star})
	check(v.hud.card.text().contains(" K"), "e a de uma estrela em kelvin")
	_ride(v)
	eq(v.model.body_id, "home_p6", "e a câmera viajou até lá")
	check(absf(v.camera.level - Scale.PLANET) < 0.03, "parando na escala do planeta")
	v.choose({"kind": "star", "id": "s-hole"})
	for i in 5:
		_ride(v)
		await tree.process_frame
	eq(v.model.system_id, "s-hole", "a estrela também")
	var chosen := []
	v.universe_chosen.connect(func(id: String) -> void: chosen.append(id))
	v.choose({"kind": "universe", "id": "u-5"})
	eq(chosen, ["u-5"], "a escolha é avisada a quem abre a tela dele (#695)")
	_ride(v)
	eq(v.model.universe_id, "u-5", "e o universo")
	check(v.camera.level >= v.camera.FOREIGN_FLOOR, "de que o servidor não mostra o interior")
	v.back_to_multiverse()
	_ride(v)
	check(absf(v.camera.level - Scale.MULTIVERSE) < 0.03 and not v.hud.card.visible, "e a volta é ao Multiverso, sem cartão aberto")
	eq(chosen.size(), 1, "sem escolher de novo")
	await _drop(v)


func _ride(v: Node, limit := 4000) -> void:
	for i in limit:
		v.step(Kit.DT)
		if not v.camera.travelling() and v.camera.level == v.camera.goal:
			return


func test_a_city_click_comes_home_to_that_city() -> void:
	var v = await Kit.view(tree)
	Kit.put(v, 0.4)
	var got := []
	v.closed.connect(func() -> void: got.append("fechou"))
	v.arrived_city.connect(func(id: String) -> void: got.append(id))
	var city: Dictionary = v.lights.seen["c2"]
	eq(v.pick(city.at).get("kind", ""), "city", "a luz é clicável")
	v.choose({"kind": "city", "id": "c2"})
	check(v.hud.card.text().contains("Vau do Rio"), "com o nome da cidade")
	for i in 2000:
		if not got.is_empty(): break
		v.step(Kit.DT)
	eq(got, ["fechou", "c2"], "a descida termina no mapa, na cidade")
	check(v.host.released > 0, "e devolve o mapa ao jogo")
	await _drop(v)


func test_every_capture_step_lands_where_it_says() -> void:
	var v = await Kit.view(tree)
	for place in Steps.PLACES:
		var look: Dictionary = Steps.PLACES[place]
		check(await Steps.go(v, v, look), "%s: existe" % place)
		v.step(Kit.DT)
		check(absf(v.camera.level - look.level) < 1e-4, "%s: na altura dela (%.4f)" % [place, v.camera.level])
		check(v.draw_count() > 0 and v.draw_count() < 150, "%s: %d geometrias" % [place, v.draw_count()])
		if look.has("find") or look.has("system"):
			check(v.model.body_id != v.data.universe.body, "%s: o foco saiu do planeta da casa" % place)
		else:
			eq(v.model.body_id, v.data.universe.body, "%s: o foco é a casa" % place)
		eq(v.data.errors, [] as Array[String], "%s: sem dado ruim" % place)
	await _drop(v)


func test_the_map_is_covered_only_after_the_handover() -> void:
	var v = await Kit.view(tree)
	v.host.held = []
	Kit.put(v, 0.0001)
	v.camera.goal = 0.5
	for i in 120:
		v.step(Kit.DT)
	check(v.host.held[0][2] == false, "no primeiro quadro o mapa ainda está lá")
	eq(v.host.held[-1][2], true, "depois ele para de ser desenhado")
	for h in v.host.held:
		if h[0] < v.HANDOVER * 0.5:
			eq(h[2], false, "nunca coberto antes de sumir (%.3f)" % h[0])
	await _drop(v)


func test_textures_stay_under_the_ceiling_and_die_with_the_view() -> void:
	var v = await Kit.view(tree)
	var data = v.data
	for id in ["home_p1", "home_p4", "home_p2"]: # três planetas com relevo: o que não está em foco sai
		data.fetch = func(path: String) -> Dictionary: return Kit.answer(path.replace(id, "home_p3"))
		data.load_planet(id, 0.0)
		await wait_until(func() -> bool: return data.surfaces.has(id))
	check(data.surfaces.size() <= Textures.MAX_PLANETS, "guarda no máximo %d (%d)" % [Textures.MAX_PLANETS, data.surfaces.size()])
	check(v.texture_bytes() > 0 and v.texture_bytes() <= Textures.CEILING, "%.1f MiB de um teto de %.0f" % [v.texture_bytes() / 1048576.0, Textures.CEILING / 1048576.0])
	var held: Array = [weakref(data.surfaces.values()[0].land), weakref(v.heavens), weakref(v)]
	v.queue_free()
	v = null
	await tree.process_frame
	await tree.process_frame
	eq(data.texture_bytes(), 0, "fechou: nenhuma textura de planeta fica")
	for ref in held:
		eq(ref.get_ref(), null, "nem textura nem nó sobrevive")
	data.close()


## O teto vale para o pior caso que o leitor deixa passar, não só para o exemplo pequeno.
func test_the_ceiling_covers_the_worst_case_the_reader_accepts() -> void:
	var worst: int = Textures.worst_case_bytes() + Ground.worst_case_bytes()
	for level in Quality.LEVELS:
		check(level.atlas <= Textures.CLOUD_SIDE, "as nebulosas de nenhum nível passam do que o teto conta")
	check(worst <= Textures.CEILING, "%.1f MiB no pior caso" % (worst / 1048576.0))


func test_each_scale_has_its_own_sound_and_mute_silences_all() -> void:
	var seen := {}
	for u in [1.0, 2.0, 3.0, 4.0]:
		var mix: Dictionary = Sound.mix(u)
		var loud: String = mix.keys().reduce(func(a, b): return a if mix[a] >= mix[b] else b)
		check(mix[loud] > 0.5, "há som em %.0f" % u)
		seen[loud] = true
	eq(seen.size(), 4, "um som por escala")
	eq(Sound.mix(0.0).values().max(), 0.0, "no mapa manda o som do jogo")
	var v = await Kit.view(tree)
	Kit.put(v, 1.0)
	v.host.silent = true
	for i in 120:
		v.step(Kit.DT)
	for player in v.sound.players.values():
		check(not player.playing, "mudo do jogo cala o cosmos")
	await _drop(v)


## Quem manda num corpo tira a câmera do mapa: a visão sai na hora e devolve tudo.
func test_the_view_leaves_when_the_game_leaves_the_map() -> void:
	var v = await Kit.view(tree)
	Kit.put(v, 1.0)
	var got := []
	v.closed.connect(func() -> void: got.append(true))
	v.host.allowed = false
	v.step(Kit.DT)
	eq(got.size(), 1, "fechou")
	eq(v.host.released, 1, "e soltou o mapa")
	await _drop(v)


## Headless não compila shader: um nome trocado passaria calado. Todo parâmetro que o código escreve tem de existir na fonte.
func test_every_parameter_exists_in_its_shader() -> void:
	var v = await Kit.view(tree)
	for u in [0.05, 0.4, 1.0, 1.7, 2.0, 2.5, 3.0, 4.0]:
		Kit.put(v, u)
	var checked := {}
	for node in v._port.find_children("*", "GeometryInstance3D", true, false):
		if node.material_override is ShaderMaterial:
			_check_names(node.material_override, checked)
	check(checked.size() >= 9, "olhou os shaders todos (%d)" % checked.size())
	await _drop(v)


func _source(path: String) -> String:
	var text := FileAccess.get_file_as_string(path)
	for line in text.split("\n"):
		if line.begins_with("#include"):
			text += _source(path.get_base_dir().path_join(line.get_slice("\"", 1)))
	return text


func _check_names(material: ShaderMaterial, checked: Dictionary) -> void:
	var path: String = material.shader.resource_path
	var text := _source(path)
	checked[path] = true
	for p in material.get_property_list():
		if String(p.name).begins_with("shader_parameter/") and material.get(p.name) != null:
			var field := String(p.name).trim_prefix("shader_parameter/")
			check(RegEx.create_from_string("uniform [^;]*\\b%s\\b" % field).search(text) != null, "%s não tem '%s'" % [path.get_file(), field])


func test_a_wet_world_without_the_surface_route_is_not_a_grey_moon() -> void:
	var v = await Kit.view(tree, ["/planet/"])
	var id: String = v.data.universe.body
	check(await wait_until(func() -> bool: return v.data.busy == 0), "a leitura termina, mesmo sem as rotas")
	check(v.data.surfaces.has(id) and v.data.weathers.has(id), "o mundo com água líquida tem mares, terra e nuvens")
	Kit.put(v, Scale.PLANET)
	eq(v.bodies.nodes[id].get_meta("look"), "planet")
	eq(v.data.weathers[id].storms.size(), 0, "mas nenhuma tempestade que o motor não disse")
	v.hud.card.show_for({"kind": "body", "id": id})
	check(v.hud.card.text().contains("ilustrativa"), "e a ficha diz que a superfície é ilustrativa")
	v.data.load_planet("home_p6", v.now_ms)
	check(await wait_until(func() -> bool: return v.data.busy == 0))
	check(not v.data.surfaces.has("home_p6"), "um gigante gasoso não ganha mar")
	await _drop(v)


func test_the_drawn_surface_keeps_the_map_on_land_and_repeats() -> void:
	for name in ["a", "b", "c", "d", "e", "f"]:
		var site := Vector2(0.7, TAU * M.seed01(name) - PI)
		var grid := Terrain.surface(Terrain.seeds_of(name), 15.0, site, Terrain.SEAS, 96, 48)
		var sea := 0.0
		var whole := 0.0
		for y in 48:
			var share := cos((0.5 - (y + 0.5) / 48.0) * PI)
			for x in 96:
				sea += grid.water[y * 96 + x] * share
				whole += share
		check(sea / whole > 0.45 and sea / whole < 0.8, "%s: %.0f%% de mar" % [name, 100.0 * sea / whole])
		eq(grid.water[int((0.5 - site.x / PI) * 48) * 96 + int((site.y / TAU + 0.5) * 96)], 0.0, "%s: o mapa em terra firme" % name)
		eq(grid.height, Terrain.surface(Terrain.seeds_of(name), 15.0, site, Terrain.SEAS, 96, 48).height, "%s: sempre o mesmo" % name)
