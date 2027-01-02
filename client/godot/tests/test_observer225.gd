extends "res://tests/test_base.gd"
## #225 (reteste de 2026-12-13, seção Observador): a cidade abre inteira, a velocidade diz quanto tempo passa, o criador segura o
## mundo, o minimapa marca quem você segue e as cidades (com legenda), as fichas falam a língua do jogador, a placa da cidade é
## nome e população por cima dos marcadores, a lista filtra por ofício e estado e o meio-dia não estoura.

const T := preload("res://tests/test_inspector.gd")
const Panels := preload("res://Scenes/panels.gd")
const Session := preload("res://Scenes/session.gd")
const Minimap := preload("res://Scenes/minimap.gd")
const CityRenderer := preload("res://Scenes/render/city_renderer.gd")
const DayCycle := preload("res://Scenes/day_cycle.gd")
const PopupHold := preload("res://Scenes/popup_hold.gd")
const Registry := preload("res://Store/entity_registry.gd")
const WorldStore := preload("res://Store/world_store.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const App := preload("res://Scenes/app.gd")
const TimeRuler := preload("res://Scenes/time_ruler.gd")

const FAST := {"rhythm": "Fast", "tickDeltaMs": 3600000, "ticksPerSecond": 1.0}


func test_entering_a_city_frames_all_of_it_without_falling_back_to_the_world_map() -> void:
	var area := Rect2i(10, 10, 30, 26) # a vila de 150 pessoas do reteste
	var fit := Session.city_fit_zoom(area, 98.0)
	check(fit > 13.0, "o enquadramento passa do teto antigo de 12,4: %s" % fit)
	check(fit >= 30.0 * 0.8, "o lado maior cabe na tela (diagonal de 45°): %s" % fit)
	var app = await T.make_app(tree, T.transport())
	await app.enter_scope("City", "city-a")
	var expected := clampf(Session.city_fit_zoom(app.session.built_area(), app.rig.max_size), 7.0, app.rig.city_exit_size - 0.6)
	check(absf(app.rig.zoom_size - expected) < 0.01, "a câmera abre no enquadramento da cidade: %s vs %s" % [app.rig.zoom_size, expected])
	check(app.rig.zoom_size < app.rig.city_exit_size, "e não pede o mapa-múndi por estar longe")
	await app.enter_scope("World", "")
	eq(app.rig.city_exit_size, Session.CITY_EXIT_MIN, "no mapa-múndi o limiar de sair volta ao de sempre")
	app.queue_free()


func test_the_observer_speed_says_how_much_time_passes() -> void:
	# #535: "1×" é tempo real também para o observador (a régua do jogador); o ritmo rápido ocioso (1 h por tick) é o degrau Pular, com as horas por segundo na dica
	var status := FAST.merged({"loopTicksPerSecond": 1.0, "speeds": [1, 3, 10, 60, 300], "speed": -1, "skipHoursPerSecond": 8.0, "timeScale": 1.0})
	check("1 h de jogo por segundo" in TimeRuler.tooltip(-1, 6, Panels.ClockPanel.live_skip(status)), "o ritmo ocioso diz quanto corre: 1 h/s")
	check("8 h de jogo por segundo" in TimeRuler.tooltip(-1, 6, status), "o pulo escolhido corre as horas do motor")
	check("1 s de jogo por segundo" in TimeRuler.tooltip(1, 1, status) and "tempo real" in TimeRuler.tooltip(1, 1, status), TimeRuler.tooltip(1, 1, status))
	eq(TimeRuler.rate_text(300, status), "5 min", "300× são 5 min de jogo por segundo")
	var app = await T.make_app(tree, T.transport())
	await app.clock_panel.refresh()
	eq(app.clock_panel.speed_picker.get_item_text(0), "1×", "o seletor do topo usa o rótulo do jogador")
	eq(app.clock_panel.rungs[app.clock_panel.speed_picker.selected], -1, "o ritmo rápido ocioso marca o pulo, não o 1×")
	app.queue_free()


func test_incarnating_tells_the_switch_to_real_time() -> void:
	var text := App.realtime_notice({"timeScale": 1.0, "rhythm": "RealTime"})
	check("tempo real" in text and "1 segundo de jogo por segundo" in text, text)
	check("6 segundos de jogo" in App.realtime_notice({"timeScale": 6.0}), "a escala do motor entra no aviso")


func test_the_open_creator_holds_the_world_and_closing_lets_it_go() -> void:
	var fake = T.transport()
	fake.on("GET /players/origins", {"status": 200, "body": {"cities": []}})
	var app = await T.make_app(tree, fake)
	await app.open_creator()
	check(app.popup_hold.reasons.has("creator"), "o criador aberto segura o mundo (pausa de popup, que aceita criar)")
	check(app.popup_hold.held, "o pedido de hold está ligado")
	app.creator.close()
	check(not app.popup_hold.reasons.has("creator") and not app.popup_hold.held, "fechou: o mundo volta a andar")
	app.queue_free()


func test_hold_reasons_combine_with_the_modal() -> void:
	var hold := PopupHold.new()
	tree.root.add_child(hold)
	hold.set_reason("creator", true)
	hold.set_hold(true) # um popup do modal por cima
	hold.set_reason("creator", false)
	check(hold.held, "o modal ainda aberto segura")
	hold.set_hold(false)
	check(not hold.held, "nada aberto: solta")
	hold.queue_free()


func test_minimap_marks_who_you_follow_the_cities_and_has_a_legend() -> void:
	var store := WorldStore.new()
	store.cities = {"c": {"name": "Morpelon", "location": Vector2i(20, 20), "bounds": Rect2i(10, 10, 20, 20)}}
	var map := Minimap.new()
	map.store = store
	tree.root.add_child(map)
	eq(map.city_marks(), [{"name": "Morpelon", "cell": Vector2i(20, 20)}], "a cidade é marcada com o nome")
	map.set_focus(Vector3(12.5, 0, 14.5), true)
	eq(map.focus_point, Vector3(12.5, 0, 14.5), "o corpo que você controla")
	check(map.focus_is_player)
	map.set_focus(Vector3.INF)
	eq(map.focus_point, Vector3.INF, "ninguém seguido, sem anel")
	check(map.size.y >= Minimap.SIZE.y + Minimap.LEGEND_H - 0.1, "a faixa da legenda cabe embaixo do mapa")
	eq(Minimap.LEGEND.map(func(e): return e[1]), ["você/seguido", "cidade", "vista", "pessoas"], "a legenda diz cada marca")
	check(map._texture_rect.show_behind_parent, "o terreno é desenhado por baixo das marcas (antes as cobria)")
	map.queue_free()


func test_app_puts_the_followed_person_on_the_minimap() -> void:
	var app = await T.make_app(tree, T.transport())
	app.minimap.visible = true
	app.director.target = Registry.ref(Registry.PERSON, 7)
	app.director.last_point = Vector3(3.0, 0, 4.0)
	app._update_minimap_focus()
	eq(app.minimap.focus_point, Vector3(3.0, 0, 4.0), "o anel segue a pessoa seguida")
	app.director.target = {}
	app._update_minimap_focus()
	eq(app.minimap.focus_point, Vector3.INF)
	app.queue_free()


func test_buildings_have_player_names_never_internal_types_or_numbers() -> void:
	var store := WorldStore.new()
	var registry := Registry.new(store)
	store.names = {5: "Lornoran Morrenow"}
	store.buildings = {1: {"type": 2, "floors": 2}, 2: {"type": 1, "floors": 3}, 3: {"type": 1, "floors": 1}, 4: {"type": 7, "floors": 1}}
	store.building_states = {
		1: {"residents": [5], "function": "dwelling"},
		2: {"location_type_name": "Lavoura", "function": "workplace", "workplace_id": 1},
		3: {"function": "workplace", "workplace_id": 2},
	}
	eq(registry.building_name(1), "Casa dos Morrenow", "a casa leva o nome da família")
	eq(registry.building_name(2), "Lavoura", "o local de trabalho, como o período o nomeia")
	eq(registry.building_name(3), "Oficina", "sem nome no período: a função")
	eq(registry.building_name(4), "Prédio")
	eq(registry.building_name(4, "casa dos Vallor"), "Casa dos Vallor", "o nome do vínculo do servidor, com maiúscula")
	for id in [1, 2, 3, 4]:
		check(not "tipo" in registry.title_of(Registry.ref(Registry.BUILDING, id)) and not "nº" in registry.title_of(Registry.ref(Registry.BUILDING, id)),
			registry.title_of(Registry.ref(Registry.BUILDING, id)))
	eq(registry.title_of(Registry.ref(Registry.WORKPLACE, 1)), "Oficina", "sem \"Local de trabalho nº 1\"")


func test_inspector_building_sheet_has_no_internal_number_or_cell() -> void:
	var app = await T.make_app(tree, T.transport())
	await app.enter_scope("City", "city-a")
	var ids: Array = app.store.buildings.keys()
	await app.inspect(Registry.ref(Registry.BUILDING, int(ids[0])))
	var text: String = app.inspector.text
	check(not "Edifício" in text and not "célula" in text and not "Prédio tipo" in text, text)
	app.queue_free()


func test_city_plate_is_name_and_population_above_the_markers() -> void:
	var renderer := CityRenderer.new()
	eq(renderer.label_text({"name": "Morpelon", "population": 150, "density": {"inside": 119, "outdoors": 0, "pooled": 0, "actions": [],
		"temperature": 5.0}}), "Morpelon\n150 habitantes", "nada de \"no pool\" nem contagens técnicas na placa")
	var store := WorldStore.new()
	store.kind = "World"
	store.cities = {"c": {"id": "c", "name": "Morpelon", "population": 150, "location": Vector2i(5, 5), "bounds": Rect2i(0, 0, 10, 10)}}
	renderer.rebuild(store)
	var label: Label3D = renderer.nodes["c"].get_node("CityLabel")
	check(label.render_priority >= CityRenderer.LABEL_PRIORITY and label.no_depth_test, "desenhada por cima do que é transparente")
	check(label.position.y >= 3.5, "acima dos marcadores de evento: %s" % label.position.y)
	renderer.free()


func test_people_list_filters_by_profession_and_state_and_tells_similar_names_apart() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /npcs?", {"status": 200, "body": {"total": 2, "items": [
		{"id": {"value": 1}, "name": "Alina Vallor", "ageYears": 34, "profession": "Lavrador", "action": 1, "place": "home"},
		{"id": {"value": 2}, "name": "Alina Valor", "ageYears": 61, "profession": "Artesão", "action": 2, "place": "work"}]}})
	var api := ApiClient.new(transport)
	api.validate_shapes = false
	var panel := Panels.NpcListPanel.new()
	panel.api = api
	panel.professions_of = func() -> Dictionary: return {1: "Lavrador", 2: "Artesão"}
	await panel.load_page()
	eq(panel.profession_select.item_count, 3, "qualquer ofício + os do período")
	eq(Panels.NpcListPanel.row_text({"name": "Alina Vallor", "ageYears": 34, "profession": "Lavrador"}), "Alina Vallor · 34 anos · Lavrador")
	check(panel.row_tooltip({"name": "A", "place": "home"}).ends_with("em casa"), "a dica diz onde a pessoa está")
	panel.profession_select.select(2)
	panel.state_select.select(1) # dormindo
	await panel.search("ali")
	var call: String = transport.calls.back()
	check("professionId=2" in call and "action=1" in call and "q=ali" in call, call)
	panel.state_select.select(7) # em casa
	await panel.search("")
	check("place=home" in transport.calls.back(), transport.calls.back())
	panel.free()


func test_noon_is_exposed_lower_than_night() -> void:
	var cycle := DayCycle.new()
	var environment := Environment.new()
	var sun := DirectionalLight3D.new()
	cycle.bind(sun, environment, StandardMaterial3D.new())
	cycle.hour = 13.0
	cycle._apply()
	var noon := environment.tonemap_exposure
	cycle.hour = 1.0
	cycle._apply()
	check(noon < environment.tonemap_exposure, "o meio-dia não estoura: %s < %s" % [noon, environment.tonemap_exposure])
	check(is_equal_approx(environment.tonemap_exposure, DayCycle.NIGHT_EXPOSURE), "a noite fica como era (é do motor)")
	sun.free()


func test_a_farmer_who_was_an_artisan_reads_the_strongest_skill_first_without_zeros() -> void:
	var panel := Panels.NpcDetailPanel.new()
	panel.profession_name_of = func(id: int) -> String: return {1: "Lavrador", 2: "Artesão"}[id]
	panel.skill_name_of = func(id: int) -> String: return {0: "Agricultura", 7: "Artesanato"}[id]
	var text: String = panel._describe({"sex": 1, "profession": {"id": 1}, "skills": {"values": {"0": 2.2, "7": 90.4}}})
	check("Habilidades: Artesanato 90, Agricultura 2" in text, text)
	text = panel._describe({"sex": 1, "profession": {"id": 1}, "skills": {"values": {"0": 64.0, "7": 0.1}}})
	check("Habilidades: Agricultura 64" in text and not "Artesanato" in text, "o zero não aparece: " + text)
	# #449: a ficha diz por que o lavrador sabe artesanato: a troca de ofício guardada pelo motor, no gênero da pessoa
	text = panel._describe({"sex": 0, "profession": {"id": 1}, "skills": {"values": {"0": 2.2, "7": 90.4}},
		"tradeHistory": {"previousProfessionId": 2, "summary": "ex-artesã, lavradora desde o dia 3 do mês 2 do ano 5"}})
	check(text.begins_with("Mulher · ex-artesã, lavradora desde o dia 3 do mês 2 do ano 5\n"), text)
	text = panel._describe({"sex": 1, "profession": {"id": 1}, "skills": {"values": {}}})
	check(text.begins_with("Homem · Lavrador"), "sem troca guardada, o ofício de sempre: " + text)
	panel.free()


## #1505: as fazendas longe, na estrada, não puxam o meio da cidade para o campo vazio; a vila pequena entra inteira.
func test_the_middle_of_a_city_ignores_the_farms_far_down_the_road() -> void:
	var town: Array = []
	for x in range(800, 1000, 20):
		for y in range(200, 400, 20):
			town.append(Vector2i(x, y))
	var core := Session.core_of(town + [Vector2i(1452, 322), Vector2i(1465, 321), Vector2i(1475, 323)])
	check(town.all(func(cell: Vector2i) -> bool: return core.has_point(cell)), "a cidade inteira")
	check(not core.has_point(Vector2i(1452, 322)), "sem a fazenda da estrada")
	var hamlet := [Vector2i(0, 0), Vector2i(1, 0), Vector2i(2, 1), Vector2i(20, 15)]
	check(hamlet.all(func(cell: Vector2i) -> bool: return Session.core_of(hamlet).has_point(cell)), "a vila pequena inteira")
	eq(Session.core_of([]), Rect2i())
