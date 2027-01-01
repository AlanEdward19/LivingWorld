extends "res://tests/test_base.gd"
## #1447: os mapas de quem joga: a casa, o trabalho, os lugares que o corpo conhece e o destino, com nome e distância; o que ele não conhece não aparece, e andar
## não refaz o chão.

const T := preload("res://tests/test_inspector.gd")
const Play := preload("res://Scenes/minimap_play.gd")
const Places := preload("res://Scenes/map_places.gd")
const Tiles := preload("res://Scenes/map_tiles.gd")
const Rows := preload("res://Scenes/minimap_rows.gd")
const Sign := preload("res://Scenes/map_sign.gd")
const MapWindow := preload("res://Scenes/map_window.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Grid := preload("res://Scenes/grid.gd")
const Overview := preload("res://Scenes/map_overview.gd")
const PhoneButton := preload("res://Scenes/phone/phone_button.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const Lang := preload("res://lang/lang.gd")
const FILE := "user://test_mapa_1447.cfg"
const ME := 7
const HOME := 900
const FORGE := 901
const BAKERY := 902
const INN := 903
const NEIGHBOUR := 904
const FAR_SHOP := 905


func _house(id: int, cell: Vector2i) -> Dictionary:
	return {"id": id, "type": -1, "cell": cell, "orientation": 0, "floors": 1, "value": 0, "lodging": null, "walls": [], "doors": [], "damage_pm": 0, "lot": {}, "founder": -1, "work": {},
		"footprint": [{"cell": Vector2i.ZERO, "material": 0}, {"cell": Vector2i(3, 3), "material": 0}]}


func _state(extra: Dictionary) -> Dictionary:
	return {"residents": [], "workers": [], "function": "", "workplace_id": null, "use": {}, "location_type_name": "", "type_name": ""}.merged(extra, true)


func _add(app, id: int, cell: Vector2i, state: Dictionary) -> void:
	app.store.buildings[id] = _house(id, cell)
	app.store.building_states[id] = _state(state)
	app.store.buildings_changed.emit([id])
	app.store.building_states_changed.emit([id])


## A cidade: a casa, a forja onde trabalha, a padaria e a taverna na vizinhança, uma casa alheia e uma loja do outro lado da cidade.
func _play(mine := true) -> Node:
	DirAccess.remove_absolute(ProjectSettings.globalize_path(FILE))
	var app = await T.make_app(tree, T.transport())
	await app.enter_scope("City", "city-a")
	app.set_process(false)
	app.store.buildings.clear()
	app.store.building_states.clear()
	app.store.roads.clear()
	app.play_map.tiles.reset()
	app.player_hud.is_active = true
	app.player_hud.npc_id = ME
	app.player_hud.home_building = -1
	app.player_hud.body_lore = {"npc": ME, "borrowed": {}}
	app.play_map.file = FILE
	app.play_map.places.file = FILE
	app.play_map.level = 0
	app.play_map.north_up = false
	_add(app, HOME, Vector2i(10, 10), {"residents": [ME] if mine else []})
	_add(app, FORGE, Vector2i(60, 10), {"workers": [ME] if mine else [], "workplace_id": 1, "location_type_name": "Forja"})
	_add(app, BAKERY, Vector2i(20, 14), {"workplace_id": 2, "location_type_name": "Padaria"})
	_add(app, INN, Vector2i(30, 30), {"residents": [56], "use": {"name": "Taverna do Poço", "seats": 8, "beds": 2}})
	_add(app, NEIGHBOUR, Vector2i(14, 20), {"residents": [55]})
	_add(app, FAR_SHOP, Vector2i(900, 900), {"workplace_id": 3, "location_type_name": "Oficina"})
	var body := NpcActor.new()
	app.world_view.add_child(body)
	body.setup(ME, Vector2i(12, 12), 5, app.labels)
	app.world_view.npc_nodes[ME] = body
	return app


func _ids(marks: Array) -> Array:
	return marks.map(func(mark): return mark.id)


func _end(app) -> void:
	app.queue_free()
	await tree.process_frame


func test_home_work_and_known_places_come_with_name_and_distance() -> void:
	var app = await _play()
	var map: Play = app.play_map
	map.follow(1.0)
	check(map.visible, "jogando na cidade, o minimapa aparece")
	var marks: Array = map.list()
	eq(_ids(marks), [HOME, FORGE, BAKERY, INN], "casa, trabalho e os lugares por perto; a casa alheia não é lugar de ir")
	eq(marks.map(func(mark): return mark.kind), ["home", "work", "trade", "meal"])
	eq([marks[0].name, marks[1].name, marks[3].name], ["Casa", "Trabalho: Forja", "Taverna do Poço"])
	check(absf(marks[1].meters - map.body.distance_to(Vector2(62, 12)) * Grid.cell_meters) < 0.01, "a distância é até o meio do prédio, em metros")
	eq(map.rows.rows.size(), 4, "a lista embaixo diz os quatro")
	await _end(app)


func test_what_he_does_not_know_is_not_there_until_he_sees_it() -> void:
	var app = await _play()
	var places: Places = app.play_map.places
	app.play_map.follow(1.0)
	check(not places.knows_place(FAR_SHOP), "do outro lado da cidade, onde nunca foi")
	check(not places.knows_block(Tiles.block_at(Vector2(900, 900))), "nem as ruas de lá")
	places.learn(Vector2(905, 902), 0.5)
	check(places.knows_place(FAR_SHOP) and places.knows_block(Tiles.block_at(Vector2(900, 900))), "passando por lá, aprende")
	places.save()
	var later := Places.new()
	later.setup(app, app.play_map.tiles, FILE)
	later.learn(Vector2(12, 12), 0.5)
	check(later.knows_place(FAR_SHOP), "e não esquece na próxima vez que joga")
	app.player_hud.npc_id = 99
	app.player_hud.body_lore = {"npc": 99, "borrowed": {}}
	later.learn(Vector2(12, 12), 0.5)
	check(not later.knows_place(FAR_SHOP), "outro corpo não sabe o que este viu")
	await _end(app)


func test_a_stranger_only_knows_what_is_beside_him() -> void:
	var app = await _play(false)
	app.play_map.follow(1.0)
	eq(_ids(app.play_map.list()), [BAKERY], "quem é de fora só leu a placa da padaria ao lado")
	await _end(app)


## Quem possui outra pessoa não herda o que ela sabe (#209): vê o que ele mesmo viu, e a casa e o trabalho quando o motor diz que já os descobriu.
func test_who_possesses_another_only_sees_what_he_found_out() -> void:
	var app = await _play()
	var map: Play = app.play_map
	app.player_hud.body_lore = {}
	map.follow(1.0)
	eq(_ids(map.list()), [BAKERY], "antes de o motor responder, só o que está à vista")
	app.player_hud.body_lore = {"npc": ME, "borrowed": {"homeUnknown": true, "craftUnknown": true}}
	map.follow(1.0)
	eq(_ids(map.list()), [BAKERY], "nem a casa, nem o trabalho, nem a vizinhança")
	check(not map.places.knows_block(Tiles.block_at(Vector2(130, 12))), "as ruas que ele não andou, também não")
	app.player_hud.body_lore = {"npc": ME, "borrowed": {"homeUnknown": false, "craftUnknown": true}}
	eq(_ids(map.list()), [HOME, BAKERY], "descobriu a casa: ela entra; a taverna da vizinhança, ainda não")
	await _end(app)


func test_the_phone_brings_the_whole_city() -> void:
	var app = await _play(false)
	app.phone_button.phone.exists = true
	check(app.play_map.places.knows_place(FAR_SHOP), "com celular, a cidade inteira")
	app.phone_button.phone.exists = false
	await _end(app)


func test_a_family_house_where_someone_works_is_no_place_to_go() -> void:
	var app = await _play()
	_add(app, NEIGHBOUR, Vector2i(14, 20), {"residents": [55], "workplace_id": 9})
	eq(app.play_map.places.kind_of(NEIGHBOUR), "")
	_add(app, NEIGHBOUR, Vector2i(14, 20), {"residents": [55], "use": {"name": "Pouso da Ponte", "beds": 2}})
	eq(app.play_map.places.kind_of(NEIGHBOUR), "bed", "com cama de aluguel, é")
	app.store.buildings.erase(NEIGHBOUR)
	app.store.building_removed.emit(NEIGHBOUR)
	check(not app.play_map.places.shops.has(NEIGHBOUR), "o prédio que caiu sai do mapa")
	await _end(app)


func test_marks_never_pile_up_and_his_own_always_show() -> void:
	var app = await _play()
	_add(app, FORGE, Vector2i(200, 10), {"workers": [ME], "workplace_id": 1, "location_type_name": "Forja"})
	for i in 12:
		_add(app, 950 + i, Vector2i(18 + i * 2, 16), {"workplace_id": 50 + i, "location_type_name": "Loja %d" % i})
	var map: Play = app.play_map
	map.level = 0
	map.follow(1.0)
	var drawn: Array = map.marks.layout()
	for i in drawn.size():
		for j in i:
			check(drawn[i].mark.kind in map.marks.ALWAYS or drawn[i].at.distance_to(drawn[j].at) >= map.marks.APART, "%s sobre %s" % [drawn[i].mark.name, drawn[j].mark.name])
	var forge: Array = drawn.filter(func(entry): return entry.mark.id == FORGE)
	check(forge.size() == 1 and forge[0].has("way"), "o trabalho, fora do quadro, vira seta na borda")
	var font: Font = map.marks.get_theme_default_font()
	var short := Sign.fit("Armazém dos Siltoranes de Baixo", font, 90.0, 14)
	check(short.ends_with("…") and font.get_string_size(short, HORIZONTAL_ALIGNMENT_LEFT, -1, 14).x <= 90.0, "nome longo acaba em reticências: %s" % short)
	await _end(app)


func test_the_map_turns_with_the_camera_and_the_ground_is_painted_once() -> void:
	var app = await _play()
	var map: Play = app.play_map
	for i in 200:
		map.follow(0.1)
		await tree.process_frame
		if i > 3 and not map.tiles.waiting():
			break
	check(not map.tiles.waiting() and map.tiles.paints > 0, "o chão à vista ficou pronto")
	var before: int = map.tiles.paints
	for i in 8:
		app.rig.yaw = i * 0.4
		map.follow(0.1)
		var ahead: Vector2 = map.body + Vector2(app.rig.heading()) * 5.0
		var on: Vector2 = map.on_map(ahead) - map.size / 2.0
		check(absf(on.x) < 0.01 and on.y < 0.0, "o que está à frente da câmera fica para cima: %s" % on)
		check((map.ground.transform * ahead).distance_to(map.on_map(ahead)) < 0.01, "o chão e as marcas andam juntos")
		await tree.process_frame
	eq(map.tiles.paints, before, "girar não repinta o chão")
	_add(app, BAKERY, Vector2i(20, 14), {"workplace_id": 2, "location_type_name": "Padaria"})
	await tree.process_frame
	map.follow(0.1)
	check(map.tiles.paints - before in [1, 2], "um prédio que muda repinta só o quadrado dele")
	map.set_north(true)
	map.follow(0.1)
	var north: Vector2 = map.on_map(map.body + Vector2(0, -5))
	check(north.y < map.size.y / 2.0 and absf(north.x - map.size.x / 2.0) < 0.01, "com o norte fixo, o norte fica em cima")
	await _end(app)


func test_roads_and_houses_are_in_the_picture() -> void:
	var app = await _play()
	app.store.roads[Vector2i(3, 2)] = {"cell": Vector2i(3, 2), "city": "city-a", "surface": 1, "users": 3}
	app.store.rivers[Vector2i(5, 2)] = true
	var picture: Image = app.play_map.tiles._paint(Vector2i.ZERO)
	var at := func(cell: Vector2i) -> String: return picture.get_pixelv(cell * Tiles.FINE + Vector2i.ONE).to_html(false)
	eq([at.call(Vector2i(3, 2)), at.call(Vector2i(5, 2)), at.call(Vector2i(11, 11)), at.call(Vector2i(0, 0))],
		[Tiles.ROAD.to_html(false), Tiles.WATER.to_html(false), Tiles.HOUSE.to_html(false), Tiles.LAND.to_html(false)])
	app.store.rivers.erase(Vector2i(5, 2))
	await _end(app)


func test_the_size_is_kept_and_hides() -> void:
	var app = await _play()
	var map: Play = app.play_map
	map.follow(1.0)
	var near := map.scale_px()
	map.set_level(1)
	map.follow(0.1)
	check(map.visible and map.scale_px() < near, "a segunda distância mostra mais chão")
	map.set_level(Play.HIDDEN)
	map.follow(0.1)
	check(not map.visible, "escondido")
	var kept := ConfigFile.new()
	eq(kept.load(FILE), OK)
	eq(int(kept.get_value("map", "level", -1)), Play.HIDDEN, "a escolha fica guardada")
	app.map_window.toggle()
	check(app.map_window.visible, "o mapa grande abre mesmo com o pequeno escondido")
	await _end(app)


func test_the_big_map_finds_filters_and_marks_where_to_go() -> void:
	var app = await _play()
	var map: Play = app.play_map
	var window: MapWindow = app.map_window
	map.follow(1.0)
	window.toggle()
	await tree.process_frame
	check(app.modal.active, "é uma janela como as outras: o corpo não anda com ela aberta")
	eq(_ids(window.shown), [HOME, FORGE, BAKERY, INN])
	window.filter.select(2)
	window.refresh()
	eq(_ids(window.shown), [INN], "comer e beber")
	window.filter.select(0)
	window.search.text = "poco"
	window.refresh()
	eq(_ids(window.shown), [INN], "acha sem o acento")
	window.pick(window.shown[0], true)
	check("Taverna do Poço" in window.chosen.text and "a sudeste" in window.chosen.text, window.chosen.text)
	check(window.to_map(window.picked.at).distance_to(window.canvas.size / 2.0) < 0.01, "e o mapa vai até ele")
	window.goal_button.pressed.emit()
	eq(window.goal_button.text, "Tirar o destino")
	window.toggle()
	map.follow(1.0)
	eq(map.list()[0].kind, "goal", "o destino está no minimapa")
	app.world_view.npc_nodes[ME].global_position = Vector3(32.0 * Grid.CELL, 0, 32.0 * Grid.CELL)
	map.follow(1.0)
	eq(map.goal, {}, "chegou: a marca sai")
	await _end(app)


func test_the_wheel_zooms_around_the_pointer_and_the_click_picks() -> void:
	var app = await _play()
	app.play_map.follow(1.0)
	var window: MapWindow = app.map_window
	window.toggle()
	await tree.process_frame
	var spot := Vector2(80, 60)
	var cell := window.to_cell(spot)
	window.zoom_by(1, spot)
	check(window.to_cell(spot).distance_to(cell) < 0.01, "o ponto sob o cursor fica sob o cursor")
	window.pick_at(window.to_map(app.play_map.places.middle(BAKERY)) + Vector2(3, 3))
	eq(window.picked.id, BAKERY, "o clique escolhe a padaria")
	window.pick_at(window.to_map(Vector2(40, 12)))
	eq(window.picked.name, "Ponto no mapa", "e o chão conhecido também vale")
	var before: Dictionary = window.picked
	window.pick_at(window.to_map(Vector2(2000, 2000)))
	eq(window.picked, before, "o que ele não conhece, não")
	await _end(app)


func test_out_of_play_or_under_a_window_there_is_no_minimap() -> void:
	var app = await _play()
	app.player_hud.is_active = false
	app.play_map.follow(1.0)
	check(not app.play_map.visible, "quem observa não tem o minimapa de quem joga")
	await _end(app)


## A planta de uma casa chega já na porta e a cada compra: a cidade é a mesma.
func test_a_house_plan_arriving_changes_nothing_on_the_map() -> void:
	var app = await _play()
	var map: Play = app.play_map
	map.follow(1.0)
	for i in 200:
		map.follow(0.1)
		await tree.process_frame
		if i > 3 and not map.tiles.waiting():
			break
	map.set_goal({"name": "Taverna", "at": Vector2(300, 300)})
	map.places.seen[FAR_SHOP] = true # aprendido agora, ainda não gravado
	map.places._dirty = true
	var live: int = map.tiles.tiles.size()
	var before: int = map.tiles.paints
	check(live > 0, "há chão pintado")
	app.store.reloaded.emit("Interior")
	eq(map.tiles.tiles.size(), live, "o chão fica")
	map.follow(1.0)
	await tree.process_frame
	map.follow(1.0)
	eq(map.tiles.paints, before, "e não se repinta")
	eq(map.goal.get("name", ""), "Taverna", "o destino fica")
	check(map.places.seen.has(FAR_SHOP), "o que aprendeu fica")
	app.store.reloaded.emit("City")
	map.follow(1.0)
	eq(map.goal.get("name", ""), "Taverna", "um retrato novo da mesma cidade também não tira o destino")
	check(map.places.seen.has(FAR_SHOP), "nem o que aprendeu, que é gravado antes de reler")
	app.player_hud.world_id = "outra-linha"
	map.follow(1.0)
	eq(map.goal, {}, "noutro mundo, ou noutra linha do tempo, o destino sai")
	check(not map.places.seen.has(FAR_SHOP), "e o que se viu aqui não vale lá")
	await _end(app)


## A maior cidade, com celular: nem de perto nem de longe passa do teto de memória, e fechar acaba com a fila.
func test_the_biggest_city_stays_under_the_memory_limit() -> void:
	var app = await _play()
	var map: Play = app.play_map
	app.phone_button.set_process(false) # sem motor, ele esqueceria o celular em 0,25 s
	app.phone_button.phone.exists = true
	app.store.city.bounds = Rect2i(0, 0, 4096, 4096)
	for y in range(0, 4096, 32):
		for x in range(0, 4096, 32):
			app.store.roads[Vector2i(x, y)] = {"cell": Vector2i(x, y), "city": "city-a", "surface": 1, "users": 3}
	map.follow(1.0)
	var window: MapWindow = app.map_window
	window.toggle()
	window.size = Vector2(2600, 1400) # a maior área central, em 4K
	await tree.process_frame
	window.set_process(false)
	for stop in 4:
		window.go_to(Vector2(400 + stop * 600, 2000))
		await tree.process_frame
		await tree.process_frame
		for i in 3000:
			if not map.tiles.waiting():
				break
			map.tiles.step(1000000)
		check(map.tiles.bytes <= Tiles.MOST_BYTES, "%d quadrados, %.1f MB" % [map.tiles.tiles.size(), map.tiles.bytes / 1048576.0])
	var live: int = map.tiles.tiles.keys().reduce(func(sum: int, at: Vector3i) -> int: return sum + (Tiles.tile_bytes(at.z) if map.tiles.tiles[at] != null else 0), 0)
	eq(map.tiles.bytes, live, "a conta bate com os vivos")
	check(live > Tiles.MOST_BYTES / 2, "e o teste chega perto do teto: %.1f MB" % (live / 1048576.0))
	var near: int = map.tiles.paints
	window.zoom = 0
	window.set_process(true)
	window.canvas.queue_redraw()
	for i in 2000:
		await tree.process_frame
		if window.overview.texture != null:
			break
	check(window.overview.texture != null, "de longe, uma imagem só")
	check(maxi(window.overview.texture.get_width(), window.overview.texture.get_height()) <= Overview.SIDE, str(window.overview.texture.get_size()))
	eq(map.tiles.paints, near, "sem pintar quadrado nenhum")
	check(Tiles.MOST_BYTES + Overview.BYTES <= 32 * 1024 * 1024, "os dois juntos cabem em 32 MB")
	window.zoom = window.START_ZOOM
	window.go_to(Vector2(200, 3600))
	await tree.process_frame
	window.close()
	eq([map.tiles.waiting(), window.overview.texture, window.overview.working()], [false, null, false], "fechado, ninguém pinta nem guarda a imagem")
	app.store.roads.clear()
	app.phone_button.phone.exists = false
	await _end(app)


func test_the_far_picture_only_shows_what_he_knows() -> void:
	var app = await _play()
	app.store.roads[Vector2i(3, 2)] = {"cell": Vector2i(3, 2), "city": "city-a", "surface": 1, "users": 3}
	app.store.roads[Vector2i(100, 2)] = {"cell": Vector2i(100, 2), "city": "city-a", "surface": 1, "users": 3}
	var far := Overview.new()
	far.store = app.store
	far.unknown = Play.UNKNOWN
	far.start(Rect2i(0, 0, 128, 64), func(block: Vector2i) -> bool: return block.x == 0)
	var spins := 0
	while not far.step(1) and spins < 1000:
		spins += 1
	check(spins > 0, "pinta aos poucos")
	var picture := far.texture.get_image()
	eq([picture.get_pixel(3, 2).to_html(false), picture.get_pixel(100, 2).to_html(false), picture.get_pixel(11, 11).to_html(false)],
		[Tiles.ROAD.to_html(false), Play.UNKNOWN.to_html(false), Tiles.HOUSE.to_html(false)], "a rua que ele não conhece não aparece")
	await _end(app)


func test_the_phone_key_does_not_open_it_under_the_map() -> void:
	var app = await _play()
	app.play_map.follow(1.0)
	app.map_window.toggle()
	var button = app.phone_button
	button.visible = true
	var key := InputEventKey.new()
	key.keycode = PhoneButton.key()
	key.pressed = true
	button._unhandled_key_input(key)
	await tree.process_frame
	check(not button.phone.is_open and app.map_window.is_open, "com o mapa aberto, o T não faz nada")
	await _end(app)


func test_distances_and_directions_read_short() -> void:
	eq([Places.distance_text(3.0), Places.distance_text(42.0), Places.distance_text(1540.0)], ["aqui", "40 m", "1,5 km"])
	Lang.use(Lang.EN)
	eq(tr(Places.distance_text(1540.0)), "1.5 km", "em inglês, com ponto")
	Lang.off()
	eq([Vector2(0, -9), Vector2(9, 0), Vector2(0, 9), Vector2(-9, -9)].map(func(to): return Places.way_text(Vector2.ZERO, to)), ["ao norte", "a leste", "ao sul", "a noroeste"])
	var marks: Array = [["home", "Casa"], ["trade", "Padaria"], ["trade", "Padaria"], ["meal", "Taverna"]].map(func(entry): return {"kind": entry[0], "name": entry[1]})
	eq(Rows.shown(marks).map(func(mark): return mark.name), ["Casa", "Padaria", "Taverna"], "a lista diz só o mais perto de cada nome")
