extends "res://tests/test_base.gd"
## AD-197t: o criador de personagem de verdade. A tela monta a escolha, o motor valida e devolve a pessoa; a prévia e o resumo vêm
## da resposta, nunca da escolha local. Transporte falso: nenhum servidor.

const Creator := preload("res://Scenes/character_creator.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const App := preload("res://Scenes/app.gd")
const Fx := preload("res://tests/fixtures.gd")
const Designer := preload("res://Scenes/character_designer.gd")
const GrowthRow := preload("res://Scenes/growth_row.gd")
const Grid := preload("res://Scenes/grid.gd")

const CITY := "11111111-1111-1111-1111-111111111111"
const OTHER := "22222222-2222-2222-2222-222222222222"
const PREVIEW := "POST /players/p-1/character/preview"
const CREATE := "POST /players/p-1/character"


func _roles(child: bool, sibling: bool, spouse: bool) -> Dictionary:
	var role := func(on: bool, vias: Array = []) -> Dictionary:
		return {"available": on, "minAge": (6 if on else 0), "maxAge": (24 if on else 0), "reason": "" if on else "sem pais registrados", "vias": vias,
			"ancestors": false}
	var via := [{"npcId": 12, "name": "Davi Souza", "ageYears": 44, "minAge": 6, "maxAge": 20}]
	return {"child": role.call(child), "grandchild": role.call(child, via), "sibling": role.call(sibling), "nephew": role.call(sibling, via),
		"uncle": role.call(false), "cousin": role.call(sibling, via), "spouse": role.call(spouse), "relative": role.call(true),
		"sibling-in-law": role.call(false), "parent-in-law": role.call(false), "child-in-law": role.call(false), "step-child": role.call(false),
		"step-parent": role.call(false)}


func _options() -> Dictionary:
	var range_of := func(lo: float, hi: float, typical: float) -> Dictionary: return {"min": lo, "max": hi, "typical": typical}
	return {"cityId": CITY, "startSeed": 1, "name": "Alfa", "ageMin": 18, "ageMax": 89, "economy": true, "typicalMoney": 60, "moneyCap": 500,
		"heightM": {"female": range_of.call(1.4, 1.9, 1.62), "male": range_of.call(1.5, 2.0, 1.75)},
		"outfits": ["Camponês", "Artesão", "Burguês", "Nobre", "Clérigo", "Viajante"],
		"professions": [{"id": 1, "name": "Lavrador", "nameFemale": "Lavradora"}, {"id": 2, "name": "Ferreiro", "nameFemale": "Ferreira"}], # #534: o motor manda a forma da mulher
		"ageMinMinor": 6, "playableAge": 6, "roles": ["newcomer", "child", "grandchild", "sibling", "nephew", "uncle", "cousin", "spouse", "relative"],
		"origins": [{"cityId": OTHER, "name": "Beta"}],
		"families": [{"householdId": 7, "head": "Ana Souza", "members": [
			{"npcId": 11, "name": "Ana Souza", "sex": "Female", "ageYears": 41, "spouseId": 12, "roles": _roles(true, false, false)},
			{"npcId": 13, "name": "Davi Souza", "sex": "Male", "ageYears": 20, "spouseId": 0, "roles": _roles(false, true, true)}]}]}


## A pessoa como o motor a devolve: o que a escolha trouxe e o que ele sorteou; `look` pode divergir da escolha (o motor manda).
func _character(spec: Dictionary, look: Dictionary = {}) -> Dictionary:
	var chosen: Dictionary = spec.get("look", {})
	var made := {"skinTone": int(chosen.get("skinTone", 55)), "hairTone": 40, "hairCurl": 20, "build": int(chosen.get("build", 50)),
		"eyeTone": 33, "faceShape": 61, "outfit": int(chosen.get("outfit", 2)), "heightM": float(chosen.get("heightM", 1.7)), "weightKg": 66.5}
	made.merge(look, true)
	var role: Dictionary = spec.get("role", {"kind": "newcomer"})
	var given := String(spec.get("name", "Sorteada Dias")).get_slice(" ", 0).to_lower()
	var reads := {"sex": "Female" if given.ends_with("a") else ("Male" if given.ends_with("o") else ""), "ending": given.right(1), "ownCulture": false}
	return {"name": String(spec.get("name", "Sorteada Dias")), "sex": String(spec.get("sex", "Female")), "ageYears": int(spec.get("ageYears", 31)),
		"lifeStage": "Elder" if int(spec.get("ageYears", 31)) > 64 else "Adult", "nameReads": reads,
		"cityId": CITY, "cityName": "Alfa", "professionId": 1, "profession": "Lavrador", "cultureId": 1, "health": int(spec.get("health", 80)),
		"money": int(spec.get("money", 60)), "personality": {"extroversion": 50, "agreeableness": 50, "conscientiousness": 50,
			"emotionalStability": 50, "openness": 50, "ambition": 50, "loyalty": 50, "altruism": 50, "impulsivity": 50, "riskAversion": 50},
		"role": {"kind": String(role.kind), "viaId": int(role.get("viaId", 0)), "relativeId": int(role.get("relativeId", 0)), "relativeName": "Ana Souza" if role.has("relativeId") else "",
			"fromCityId": String(role.get("fromCityId", ""))}, "look": made, "outfitName": "Nobre", "household": 0,
		"ancestors": [], "nurse": null, "playableAge": 6, "smallChild": int(spec.get("ageYears", 31)) < 6}


func _transport(options: Dictionary = {}) -> Object:
	var transport := FakeTransport.new()
	transport.on("GET /players/origins/" + CITY, {"status": 200, "body": options if not options.is_empty() else _options()})
	transport.on("GET /players/origins", {"status": 200, "body": {"cities": [{"cityId": CITY, "name": "Alfa", "aggregateCount": 40, "detailedCount": 12}]}})
	transport.on(PREVIEW, func(_path):
		var spec: Dictionary = transport.bodies[PREVIEW].back()
		return {"status": 200, "body": {"character": _character(spec)}})
	transport.on(CREATE, func(_path):
		var spec: Dictionary = transport.bodies[CREATE].back()
		return {"status": 200, "body": {"npcId": 501, "playerId": "p-1", "cityId": CITY, "character": _character(spec)}})
	return transport


func _creator(transport) -> Object:
	var api := ApiClient.new(transport)
	api.validate_shapes = true
	var hud := PlayerHud.new()
	hud.api = api
	hud.player_id = "p-1"
	var creator := Creator.new()
	creator.api = api
	creator.hud = hud
	tree.root.add_child(creator)
	tree.root.add_child(hud)
	return creator


func _free(creator) -> void:
	creator.hud.queue_free()
	creator.queue_free()


func test_opening_loads_what_the_engine_offers_and_the_first_preview_sends_only_the_city_and_the_role() -> void:
	var transport := _transport()
	var creator = _creator(transport)

	await creator.open()

	var designer = creator.designer
	eq(creator.mode, "design", "o padrão é montar")
	eq(designer.profession_select.item_count, 3, "sortear + os dois ofícios do motor")
	eq(designer.outfit_select.get_item_text(4), "Nobre", "os trajes são os do motor")
	eq(designer.fields.money.input.max_value, 500.0, "o teto de dinheiro é o do motor")
	eq(designer.fields.money.input.value, 60.0, "o dinheiro típico da cidade")
	var first: Dictionary = transport.bodies[PREVIEW][0]
	eq(first.keys().filter(func(k): return not k in ["ageYears", "health"]).size(), 3, "só cidade, semente e papel além do padrão jogável (#541)")
	check(int(first.ageYears) >= 18 and int(first.ageYears) <= 30 and int(first.health) >= 90, "padrão jogável: %d anos, saúde %d" % [first.ageYears, first.health])
	eq(designer.create_button.disabled, false)
	eq(designer.state.name, "Sorteada Dias")
	_free(creator)


func test_every_choice_goes_to_the_engine_and_only_what_was_chosen() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer

	designer.name_edit.text = "Marina Teixeira"
	designer.sex_select.select(1)
	designer.profession_select.select(2)
	designer.set_field("age", 29)
	designer.set_field("money", 120)
	designer.set_field("health", 90)
	designer.set_field("heightM", 1.65)
	designer.set_field("look.skinTone", 25)
	designer.set_field("look.build", 70)
	designer.set_field("trait.openness", 80)
	designer.outfit_select.select(4)
	designer.origin_select.select(1)
	await designer.refresh()

	eq(transport.bodies[PREVIEW].back(), {"cityId": CITY, "seed": 1, "name": "Marina Teixeira", "sex": "Female", "ageYears": 29,
		"professionId": 2, "health": 90, "money": 120, "traits": {"openness": 80},
		"look": {"heightM": 1.65, "skinTone": 25, "build": 70, "outfit": 3}, "role": {"kind": "newcomer", "fromCityId": OTHER}})
	_free(creator)


func test_the_preview_is_drawn_from_the_state_the_engine_returned_not_from_the_local_choice() -> void:
	var transport := _transport()
	transport.on(PREVIEW, func(_path):
		var spec: Dictionary = transport.bodies[PREVIEW].back()
		return {"status": 200, "body": {"character": _character(spec, {"skinTone": 77, "heightM": 1.58, "outfit": 5})}})
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer

	designer.set_field("look.skinTone", 10)
	designer.set_field("heightM", 1.9)
	await designer.refresh()

	eq(designer.figure.last_look.skin_tone, 77, "a pele que o motor devolveu, não a que se escolheu")
	eq(designer.figure.last_look.outfit, 5)
	eq(designer.figure.last_height_m, 1.58)
	check(designer.figure.actor != null and designer.figure.actor.look.has("eye_tone"), "o corpo do mundo recebe olhos e rosto do motor")
	check("1,58 m" in designer.summary.text, designer.summary.text)
	_free(creator)


## #225: a prévia desenha o corpo pela pessoa que o motor devolveu: sexo, idade e fase da vida (a "Mulher, 65 anos" não sai rapaz).
func test_the_preview_body_follows_the_sex_age_and_life_stage_the_engine_returned() -> void:
	var creator = _creator(_transport())
	await creator.open()
	var designer = creator.designer
	designer.sex_select.select(1)
	designer.set_field("age", 65)
	await designer.refresh()

	var body: Dictionary = designer.figure.last_body
	eq([body.sex, body.age, body.stage], ["Female", 65, "Elder"], "o que vai ao corpo é o que o motor disse")
	eq(designer.figure.actor.spec.stage, "elder", "o corpo do mundo entra na fase de idosa")
	eq(designer.figure.actor.spec.female, true, "e de mulher")
	check(is_equal_approx(designer.figure.actor.scale.y, 1.0), "a altura do motor (1,70 m) vira a escala do mesmo jeito que no mundo")
	designer.sex_select.select(2)
	designer.set_field("age", 25)
	await designer.refresh()
	eq([designer.figure.actor.spec.stage, designer.figure.actor.spec.female], ["adult", false], "homem jovem: adulto, não idoso")
	_free(creator)


## #225: o tom da amostra ao lado da barra é a mesma cor cheia que pinta o boneco, marcado ou não.
func test_the_skin_swatch_is_the_full_color_of_the_figure_even_when_the_engine_chose_it() -> void:
	var creator = _creator(_transport())
	await creator.open()
	var designer = creator.designer
	await designer.refresh()
	var field: Dictionary = designer.fields["look.skinTone"]
	eq(field.check.button_pressed, false, "deixada com o motor")
	eq(field.swatch.modulate, Color.WHITE, "sem apagar a cor")
	eq(field.swatch.color, designer.figure.actor._skin_color, "a cor da barra é a do boneco")
	_free(creator)


## #225: nome × sexo é só aviso: aparece quando o nome escrito soa do outro sexo, some quando bate, e criar continua liberado.
func test_a_name_that_reads_as_the_other_sex_warns_without_blocking() -> void:
	var creator = _creator(_transport())
	await creator.open()
	var designer = creator.designer
	designer.name_edit.text = "Ana Torres"
	designer.sex_select.select(2)
	await designer.refresh()
	check(designer.name_warning.visible and "“Ana” soa como nome de mulher" in designer.name_warning.text and "Homem" in designer.name_warning.text,
		"avisa: " + designer.name_warning.text)
	check("só um aviso" in designer.name_warning.text, "e diz que não impede")
	eq(designer.state.is_empty(), false, "a prévia segue aceita (nada bloqueado)")
	designer.sex_select.select(1)
	await designer.refresh()
	eq(designer.name_warning.visible, false, "nome e sexo batem: sem aviso")
	designer.name_edit.text = ""
	designer.sex_select.select(2)
	await designer.refresh()
	eq(designer.name_warning.visible, false, "nome sorteado pelo motor não leva aviso")
	eq(designer.name_sex_warning({"name": "Ana", "sex": "Male", "nameReads": {"sex": "Female", "ending": "a", "ownCulture": true}}, true, false).contains("O motor sorteou Homem"),
		true, "com o sexo em Sortear, o aviso diz que foi o motor e como trocar")
	_free(creator)


## #225: os dois botões de sortear dizem o que fazem: um troca de pessoa (alguém que já mora na cidade), o outro só o que ficou em branco.
func test_the_two_draw_buttons_say_what_each_one_does() -> void:
	var creator = _creator(_transport())
	await creator.open()
	eq(creator.sample_button.text, "Ser alguém que já mora na cidade", "o atalho do topo diz que troca de modo")
	check(creator.designer.reroll_button.text.contains("mesmas escolhas"), "o da ficha diz que mantém as escolhas: " + creator.designer.reroll_button.text)
	var side_text := ""
	for label in creator.designer.reroll_button.get_parent().find_children("*", "Label", false, false):
		side_text += (label as Label).text + " "
	check("Troca só o que você deixou em branco" in side_text, "e explica sem precisar do mouse: " + side_text)
	_free(creator)


func test_an_incoherent_choice_shows_the_engine_reason_and_blocks_creating() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer
	transport.on(PREVIEW, {"status": 409, "body": {"error": "conflict: idade fora da longevidade: de 18 a 89 anos"}})

	designer.set_field("age", 80)
	await designer.refresh()

	eq(designer.message, "idade fora da longevidade: de 18 a 89 anos")
	eq(designer.error_step, 1, "a idade é da etapa Identidade")
	eq(designer.step_valid(0), true, "a etapa 1 segue livre: o erro é da etapa 2")
	await designer.go_to(1)
	eq(designer.create_button.disabled, true, "a etapa com o erro não deixa avançar")
	eq(designer._banners[1].visible, true, "o aviso aparece na página da etapa que o causou")
	eq(designer._banners[1].text, "idade fora da longevidade: de 18 a 89 anos")
	designer.step = 4
	designer._show_step()
	eq(designer.create_button.disabled, true, "sem prévia aceita não cria")
	eq(designer.figure.actor, null, "nada desenhado do que o motor recusou")
	await designer.create()
	check(not transport.bodies.has(CREATE), "a criação nem sai")
	_free(creator)


func test_the_family_list_comes_from_the_engine_and_only_lists_who_the_role_allows() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer

	designer.role_select.select(1) # filho
	designer._refill_families()
	eq(designer.family_select.item_count, 1, "só Ana pode ter um filho adulto")
	check("Ana Souza, 41 anos" in designer.family_select.get_item_text(0), designer.family_select.get_item_text(0))
	designer.role_select.select(7) # cônjuge
	designer._refill_families()
	eq(designer.family_select.item_count, 1, "só Davi está livre")
	check("Davi Souza" in designer.family_select.get_item_text(0))
	await designer.refresh()

	eq(transport.bodies[PREVIEW].back().role, {"kind": "spouse", "relativeId": 13})
	check("Casa com Ana Souza" in designer.summary.text or "Casa com" in designer.summary.text, designer.summary.text)
	designer.role_select.select(1)
	designer._refill_families()
	eq(designer.fields.age.input.max_value, 24.0, "a faixa de idade do laço, que o motor deu")
	_free(creator)


func test_reroll_asks_the_engine_for_another_draw_of_what_was_left_blank() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()

	await creator.designer.reroll()

	eq(transport.bodies[PREVIEW].map(func(b): return b.seed), [1, 2])
	_free(creator)


func test_creating_uses_the_validated_choice_and_enters_the_world_as_that_person() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()
	var entered := []
	creator.entered.connect(func(id, name, city): entered.append([id, name, city]))
	creator.designer.name_edit.text = "Marina Teixeira"
	await creator.designer.refresh()

	await creator.designer.create()

	var drawn: Dictionary = creator.designer.spec() # #541: o padrão jogável (idade e saúde sorteadas) vai junto
	eq(transport.bodies[CREATE], [{"cityId": CITY, "seed": 1, "name": "Marina Teixeira", "ageYears": int(drawn.ageYears), "health": int(drawn.health), "role": {"kind": "newcomer"}}])
	eq(entered, [[501, "Marina Teixeira", CITY]])
	eq(creator.is_open, false)
	eq(creator.hud.is_active, true)
	eq(creator.hud._title.text, "Você é Marina Teixeira")
	_free(creator)


func test_a_refused_creation_keeps_the_screen_open_with_the_reason() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()
	transport.on(CREATE, {"status": 409, "body": {"error": "conflict: Davi Souza não aceita: sem afinidade com essa pessoa"}})

	await creator.designer.create()

	eq(creator.is_open, true)
	eq(creator.hud.is_active, false)
	eq(creator.designer.message, "Davi Souza não aceita: sem afinidade com essa pessoa")
	_free(creator)


func test_the_old_draw_from_the_city_stays_as_an_option() -> void:
	var transport := _transport()
	transport.on("POST /players/p-1/candidates", {"status": 200, "body": {"cityId": CITY, "cityName": "Alfa", "sample": 4, "aggregateCount": 40,
		"matching": 40, "candidates": []}})
	var creator = _creator(transport)

	await creator.open("design")
	await creator.set_mode("sample")

	eq(creator.designer.visible, false)
	eq(creator._sample_box.visible, true)
	check(transport.bodies.has("POST /players/p-1/candidates"), "pediu a amostra do agregado")
	_free(creator)


## A pessoa criada como o snapshot da cidade a projeta (o motor a materializou: está no estado de agora).
func _created_body(cell: Vector2i = Vector2i(1, 1)) -> Dictionary:
	return {"id": {"value": 501}, "location": {"x": cell.x, "y": cell.y}, "currentAction": 0, "observable": {"name": "Sorteada Dias", "sex": "Female",
		"ageYears": 31, "lifeStage": "Adult", "professionId": 1, "heightCm": 170, "growthFraction": 1.0, "emotions": {}, "mourning": false, "carried": []}}


func test_in_the_app_the_created_person_enters_the_city_and_goes_straight_to_third_person() -> void:
	var transport := _transport()
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": []})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 5 * 3600000, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": Fx.snapshot(0, {
		"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")})
	var city := Fx.snapshot(0, {
		"id": {"value": CITY}, "name": "Alfa", "location": {"x": 1, "y": 1}, "aggregatePool": {}, "residents": [],
		"pendingResidentIds": [], "buildings": [], "layers": {}, "portals": [],
		"indicators": {"population": 3, "wealth": 1, "health": 1, "inequality": 0, "economy": 1, "housing": 0},
		"livingState": {"npcs": [_created_body()]}, "bounds": {"x": 0, "y": 0, "width": 2, "height": 2}, "boundsAreDerived": true}, "City")
	city.scope.kind = 1
	transport.on("GET /visual/subscribe?scope=City", {"status": 200, "body": city})
	transport.on("GET /npcs/501", Fx.npc_inspect([]))
	var app := App.new()
	app.player_id = "p-1"
	tree.root.add_child(app)
	await app.start(transport, false)
	app.player_hud.session_enabled = false

	await app.open_creator()
	await app.creator.designer.create()
	for _i in 4:
		await tree.process_frame

	check(transport.calls.any(func(c): return c.begins_with("GET /visual/subscribe?scope=City&refId=" + CITY)), "assina a cidade")
	eq(app.rig.mode, app.rig.THIRD, "entrou: 3ª pessoa do modo jogador")
	eq(app.selected_npc, 501)
	eq(app.player_hud.is_active, true)
	app.queue_free()


## #529: a pessoa é criada na cidade que já está na tela. O delta que a traria só vem no próximo tick, e o guia da primeira posse pausa o
## mundo logo depois (#240): o corpo não chegava nunca (câmera de 3ª pessoa no alto, `sem_figura` em 100% dos quadros). A cortina cobre
## a cidade até o corpo estar desenhado; no 1º quadro descoberto ele está visível e a câmera de 3ª pessoa já está atrás dele, como no Continuar.
func test_create_and_enter_shows_the_body_framed_on_the_first_uncovered_frame() -> void:
	await _create_and_enter(true)


func test_create_and_enter_from_the_world_map_draws_the_city_and_the_body_before_the_curtain_opens() -> void:
	await _create_and_enter(false) # #529: o criador aberto sobre o mapa-múndi (cidade média, metrópole): a cidade chega sob a cortina


func _create_and_enter(in_city: bool) -> void:
	var transport := _transport()
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": []})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 5 * 3600000, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": Fx.snapshot(0, {
		"width": 8, "height": 8, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")})
	transport.on("GET /visual/subscribe?scope=City", func(_path): # o snapshot é projetado do estado de agora: com a pessoa só depois de criada
		var npcs: Array = []
		if transport.bodies.has(CREATE):
			npcs.append(_created_body(Vector2i(3, 3)))
		var city := Fx.snapshot(0, {
			"id": {"value": CITY}, "name": "Alfa", "location": {"x": 3, "y": 3}, "aggregatePool": {}, "residents": [],
			"pendingResidentIds": [], "buildings": [], "layers": {}, "portals": [],
			"indicators": {"population": 3, "wealth": 1, "health": 1, "inequality": 0, "economy": 1, "housing": 0},
			"livingState": {"npcs": npcs}, "bounds": {"x": 0, "y": 0, "width": 8, "height": 8}, "boundsAreDerived": true}, "City")
		city.scope.kind = 1
		return {"status": 200, "body": city})
	transport.on("GET /npcs/501", Fx.npc_inspect([]))
	var app := App.new()
	app.player_id = "p-1"
	tree.root.add_child(app)
	await app.start(transport, false)
	app.player_hud.session_enabled = false
	if in_city:
		await app.enter_scope("City", CITY) # o jogador já olha a cidade em que a pessoa nasce: nenhuma troca de escopo traria o corpo
	eq(app.world_view.npc_nodes.has(501), false, "antes de criar, ninguém com esse id")

	await app.open_creator()
	await app.creator.designer.create()
	var covered := 0
	while app.curtain.visible and app.curtain.modulate.a >= 1.0 and covered < 120: # nenhum tick chega: o mundo está pausado pelo guia
		covered += 1
		await tree.process_frame

	eq(app.store.kind, "City", "a cidade da pessoa está desenhada")
	var body = app.player_actor()
	check(body != null and body.is_visible_in_tree(), "no 1º quadro descoberto o corpo novo está desenhado e visível")
	check(app.rig.following == body, "e a câmera o segue")
	eq(app.rig.mode, app.rig.THIRD, "em 3ª pessoa")
	if body != null:
		var behind: Vector3 = app.rig.camera.global_position - body.global_position
		var meters := Vector2(behind.x, behind.z).length() * Grid.cell_meters
		check(meters <= app.rig.THIRD_DISTANCE_M + app.rig.OPEN_M, "a câmera está atrás do corpo, no braço da 3ª pessoa (%.2f m), não no alto da cidade" % meters)
		check(behind.y * Grid.cell_meters < app.rig.AWAIT_LIFT_M / 2.0, "e na altura do ombro, não a %.1f m de altura esperando o corpo" % (behind.y * Grid.cell_meters))
	app.queue_free()


func test_a_via_role_lists_who_the_link_passes_through_and_sends_the_via() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer

	designer.role_select.select(2) # neto: o laço passa por um filho do parente
	designer._refill_families()
	await designer.refresh()

	eq(designer.family_select.item_count, 1, "só quem tem filho que serve de passagem")
	eq(designer.via_select.item_count, 1)
	check("Davi Souza, 44 anos" in designer.via_select.get_item_text(0), designer.via_select.get_item_text(0))
	eq(designer.via_select.get_parent().visible, true)
	eq(transport.bodies[PREVIEW].back().role, {"kind": "grandchild", "relativeId": 11, "viaId": 12})
	eq(designer.fields.age.input.min_value, 6.0, "menor de idade entra com quem cuida: a idade mínima é a do motor")
	eq(designer.fields.age.input.max_value, 20.0, "a faixa do parente de passagem")
	_free(creator)


func test_when_nobody_allows_the_link_the_screen_explains_the_engine_reason() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer

	designer.role_select.select(5) # tio: ninguém tem pais registrados nesta cidade
	designer._refill_families()

	eq(designer.family_select.item_count, 0)
	check("sem pais registrados" in designer._hint.text, designer._hint.text)
	eq(designer.via_select.get_parent().visible, false)
	_free(creator)



func test_the_wizard_has_six_steps_and_next_needs_the_step_to_be_valid() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer

	eq(designer.STEPS.size(), 6)
	eq(designer.step, 0)
	eq(designer.step_buttons[1].disabled, true, "as etapas à frente só se abrem pelo Avançar")
	designer.role_select.select(5) # tio: ninguém serve
	designer._refill_families()
	eq(designer.step_valid(0), false, "sem parente que o motor aceite, a etapa 1 não avança")
	eq(designer.next_button.disabled, true)
	await designer.go_to(1)
	eq(designer.step, 0, "não passa de etapa inválida")
	designer.role_select.select(0)
	designer._refill_families()
	eq(designer.next_button.disabled, false)
	var calls: int = transport.bodies[PREVIEW].size()
	designer.next_button.pressed.emit()
	await tree.process_frame
	await tree.process_frame
	eq(designer.step, 1, "Avançar vai à etapa 2")
	check(transport.bodies[PREVIEW].size() > calls, "trocar de etapa roda a prévia do motor")
	await designer.go_to(4)
	eq(designer.step, 1, "pular etapas não vale")
	await designer.go_to(2)
	await designer.go_to(3)
	await designer.go_to(4)
	await designer.go_to(5)
	eq(designer.next_button.text, "Criar e entrar  ✓")
	check("Origem" in designer._review.text and "Identidade" in designer._review.text, designer._review.text)
	await designer.go_to(0)
	eq(designer.step_buttons[3].disabled, false, "etapas já visitadas abrem pelo topo")
	_free(creator)


func test_changes_are_debounced_and_the_bars_show_what_the_engine_drew_for_what_was_left_blank() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer
	var calls: int = transport.bodies[PREVIEW].size()

	designer.name_edit.text = "Ana"
	designer._changed()
	designer.name_edit.text = "Ana B"
	designer._changed()
	eq(transport.bodies[PREVIEW].size(), calls, "ainda não pediu: espera ~0,4 s")
	eq(designer._timer.wait_time, 0.4)
	check(not designer._timer.is_stopped(), "o atraso está armado")
	check("Sorteada Dias" in designer.name_edit.placeholder_text, "o nome sorteado pelo motor vira a sugestão")
	eq(designer.fields["look.hairTone"].known, true, "a barra do cabelo mostra o que o motor sorteou")
	eq(designer.fields["look.hairTone"].input.value, 40.0)
	eq(designer._on("look.hairTone"), false, "e continua em branco: não vai na escolha")
	check("motor:" in designer.fields["look.hairTone"].label.text, designer.fields["look.hairTone"].label.text)
	_free(creator)


func test_random_per_group_marks_only_that_group_and_motor_decides_clears_it() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer

	designer._randomize_look(["look.skinTone"])
	await designer.refresh()
	eq(transport.bodies[PREVIEW].back().look.keys(), ["skinTone"], "só a pele foi para o motor")
	designer._randomize_look(["outfit"])
	await designer.refresh()
	check(transport.bodies[PREVIEW].back().look.has("outfit"), "o traje sorteado vai ao motor")
	designer._clear_keys(["look.skinTone", "outfit"])
	await designer.refresh()
	check(not transport.bodies[PREVIEW].back().has("look"), "o motor volta a decidir")
	_free(creator)


func test_attributes_are_optional_and_collapsed_until_asked() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer

	eq(designer._attrs_box.visible, false, "recolhido")
	check("O motor sorteou" in designer._attrs_note.text, designer._attrs_note.text)
	designer._toggle_attrs()
	eq(designer._attrs_box.visible, true)
	designer.set_field("trait.ambition", 90)
	designer.set_field("health", 70)
	await designer.refresh()
	eq(transport.bodies[PREVIEW].back().traits, {"ambition": 90})
	designer._toggle_attrs() # "deixar o motor decidir": desmarca tudo
	await designer.refresh()
	check(not transport.bodies[PREVIEW].back().has("traits") and not transport.bodies[PREVIEW].back().has("health"))
	_free(creator)


func test_a_family_error_is_shown_on_the_origin_step_even_from_a_later_one() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer
	await designer.go_to(1)
	transport.on(PREVIEW, {"status": 409, "body": {"error": "conflict: Davi Souza não aceita: sem afinidade com essa pessoa"}})

	await designer.refresh()

	eq(designer.error_step, 0)
	eq(designer._banners[0].visible, true)
	check("etapa 1" in designer._message.text and "Origem" in designer._message.text, designer._message.text)
	eq(designer.next_button.disabled, true, "volte à etapa que o motor apontou")
	_free(creator)


## #220: as opções com os laços por casamento e de criação, o bebê e os pais já falecidos que o motor registra.
func _kin_options() -> Dictionary:
	var options := _options()
	options["ageMinMinor"] = 0
	options["playableAge"] = 6
	var ana: Dictionary = options.families[0].members[0]
	ana.roles["child"] = {"available": true, "minAge": 0, "maxAge": 24, "reason": "", "vias": [], "ancestors": false}
	ana.roles["sibling-in-law"] = {"available": true, "minAge": 20, "maxAge": 60, "reason": "", "ancestors": false,
		"vias": [{"npcId": 12, "name": "Davi Souza", "ageYears": 44, "minAge": 25, "maxAge": 60, "relation": "spouse", "ancestors": true}]}
	ana.roles["parent-in-law"] = {"available": true, "minAge": 60, "maxAge": 89, "reason": "", "vias": [], "ancestors": false}
	return options


func test_in_law_ties_are_offered_by_name_and_say_who_the_link_passes_through_and_the_registered_dead_parents() -> void:
	var transport := _transport(_kin_options())
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer
	var index := -1
	for i in designer.ROLES.size():
		if designer.ROLES[i][0] == "sibling-in-law":
			index = i
	check(index > 0, "cunhado está na lista de laços")
	eq(designer.role_select.get_item_text(index), "Cunhado(a) de alguém da cidade")

	designer.role_select.select(index)
	designer._refill_families()
	await designer.refresh()

	eq(designer.family_select.item_count, 1, "só quem o motor deixa")
	check("(cônjuge)" in designer.via_select.get_item_text(0), designer.via_select.get_item_text(0))
	check("pais já falecidos" in designer.via_select.get_item_text(0), designer.via_select.get_item_text(0))
	check("pais já falecidos" in designer._hint.text and "genealogia" in designer._hint.text, designer._hint.text)
	eq(designer.fields.age.input.min_value, 25.0, "a faixa do parente de passagem")
	eq(transport.bodies[PREVIEW].back().role, {"kind": "sibling-in-law", "relativeId": 11, "viaId": 12})
	_free(creator)


func test_a_baby_can_be_chosen_and_the_hint_says_what_a_small_child_can_do() -> void:
	var transport := _transport(_kin_options())
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer

	designer.role_select.select(1) # filho
	designer._refill_families()
	await designer.refresh()

	eq(designer.fields.age.input.min_value, 0.0, "o bebê entra com quem cuida")
	check("criança pequena" in designer._hint.text and "Crescer" in designer._hint.text, designer._hint.text)
	check("amamente" in designer._hint.text, designer._hint.text)
	_free(creator)


func test_the_review_names_the_new_ties() -> void:
	var made := {"role": {"kind": "step-parent", "relativeName": "Kai"}, "cityName": "Alfa"}
	eq(Designer._role_text(made), "Padrasto ou madrasta de Kai")
	made.role.kind = "parent-in-law"
	eq(Designer._role_text(made), "Sogro(a) de Kai")
	check("pais já falecidos" not in Designer.tie_hint("step-child", {"min": 6, "max": 30}, false, 6))
	check("Menor de idade" in Designer.tie_hint("step-child", {"min": 8, "max": 30}, false, 6))


func test_the_growth_row_shows_what_the_small_body_does_and_asks_the_engine_to_grow() -> void:
	var row := GrowthRow.new()
	tree.root.add_child(row)
	var growth := {"ageYears": 0, "walks": false, "talks": false, "hands": false, "nursling": true, "canGrow": true,
		"nextBirthdayMs": 1000, "playableAtMs": 6000, "playableAge": 6}
	var asked: Array = []
	row.grow_requested.connect(func(until): asked.append(until))

	row.apply({"growth": growth}, true)
	row.playable_button.pressed.emit()

	eq(row.visible, true)
	check("mama" in row.info.text and "não anda" in row.info.text and "chorando" in row.info.text, row.info.text)
	eq(row.playable_button.text, "Crescer até os 6 anos")
	eq(asked, ["playable"])
	row.apply({}, true)
	eq(row.visible, false, "sem growth (passou da idade): some")
	growth.canGrow = false
	row.apply({"growth": growth, "growing": false}, true)
	eq(row.birthday_button.visible, false, "com outro jogador no mundo não há pulo")
	check("ritmo de todos" in row.info.text, row.info.text)
	row.queue_free()


## #541: quem não mexe em nada recebia "89 anos, Saúde 50". O padrão é adulto jovem (18–30) e saúde plena (≥ 90), sorteado por
## semente (a mesma semente dá a mesma pessoa; "Outra pessoa" muda a semente).
func test_the_default_person_is_a_young_adult_in_full_health_and_the_draw_is_seeded() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer
	var seen := {}
	for i in 20:
		var spec: Dictionary = designer.spec()
		check(int(spec.ageYears) >= 18 and int(spec.ageYears) <= 30, "criação %d: idade %d" % [i + 1, int(spec.get("ageYears", -1))])
		check(int(spec.health) >= 90 and int(spec.health) <= 100, "criação %d: saúde %d" % [i + 1, int(spec.get("health", -1))])
		seen[int(spec.ageYears)] = true
		await designer.reroll()
	check(seen.size() > 3, "ainda aleatório: %d idades diferentes em 20 sorteios" % seen.size())
	designer.seed_number = 7
	designer.apply_defaults()
	var a: Dictionary = designer.spec()
	designer.seed_number = 7
	designer.apply_defaults()
	eq(designer.spec().ageYears, a.ageYears, "mesma semente, mesma idade")
	eq(designer.fields.age.check.button_pressed, true, "a barra mostra a idade escolhida, não 'o motor decide'")
	_free(creator)


## #566: a 1ª pessoa sugerida parte da semente que o motor deu (estado do mundo), não de um 1 fixo: cidades ou momentos diferentes
## começam com pessoas diferentes; o mesmo estado repete a mesma pessoa; "Outra pessoa" soma a partir dela.
func test_the_first_suggested_person_starts_from_the_worlds_seed_not_a_fixed_one() -> void:
	var people := []
	for start in [1, 412907, 912345678, 77]:
		var opts := _options()
		opts["startSeed"] = start
		var creator = _creator(_transport(opts))
		await creator.open()
		var designer = creator.designer
		eq(designer.seed_number, start, "a semente inicial é a do motor")
		eq(designer.spec().seed, start, "e vai na escolha")
		people.append([int(designer.spec().ageYears), int(designer.spec().health)])
		await designer.reroll()
		eq(designer.seed_number, start + 1, "Outra pessoa soma 1 à semente do mundo")
		_free(creator)
	var distinct := {}
	for p in people:
		distinct[str(p)] = true
	check(distinct.size() >= 3, "4 mundos/momentos: %d pessoas iniciais diferentes (%s)" % [distinct.size(), str(people)])
	var again := _options()
	again["startSeed"] = 412907
	var a = _creator(_transport(again))
	await a.open()
	var b = _creator(_transport(again))
	await b.open()
	eq(a.designer.spec().ageYears, b.designer.spec().ageYears, "mesmo estado do mundo, mesma pessoa")
	eq(a.designer.spec().health, b.designer.spec().health)
	_free(a)
	_free(b)


func test_what_the_player_chose_survives_a_new_draw_and_heights_use_the_comma() -> void:
	var transport := _transport()
	var creator = _creator(transport)
	await creator.open()
	var designer = creator.designer
	designer.set_field("age", 52)
	await designer.reroll()
	eq(int(designer.spec().ageYears), 52, "o jogador escolheu 52: o sorteio não sobrescreve")
	check(int(designer.spec().health) >= 90, "o que ele não tocou continua no padrão")
	eq(Designer.meters_text(1.54), "1,54 m", "decimais com vírgula")
	eq(designer.format_value("heightM", 1.7), "1,70 m")
	_free(creator)
