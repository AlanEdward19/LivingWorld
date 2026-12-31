extends "res://tests/test_base.gd"
## #1447: o minimapa de quem joga: casa, trabalho, lojas e quem ele segue, com nome e distância; gira com a câmera e não refaz o chão por quadro.

const T := preload("res://tests/test_inspector.gd")
const PlayMinimap := preload("res://Scenes/minimap_play.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Grid := preload("res://Scenes/grid.gd")
const Registry := preload("res://Store/entity_registry.gd")
const FILE := "user://test_minimapa_1447.cfg"
const ME := 7


func _house(id: int, cell: Vector2i) -> Dictionary:
	return {"id": id, "type": -1, "cell": cell, "orientation": 0, "floors": 1, "value": 0, "lodging": null, "walls": [], "doors": [], "damage_pm": 0, "lot": {}, "founder": -1, "work": {},
		"footprint": [{"cell": Vector2i.ZERO, "material": 0}, {"cell": Vector2i(3, 3), "material": 0}]}


func _state(extra: Dictionary) -> Dictionary:
	return {"residents": [], "workers": [], "function": "", "workplace_id": null, "use": {}, "location_type_name": "", "type_name": ""}.merged(extra, true)


## A cidade: a casa (900), o trabalho (901), duas padarias (902 perto, 903 longe) e uma casa alheia (904).
func _play() -> Node:
	DirAccess.remove_absolute(ProjectSettings.globalize_path(FILE))
	var app = await T.make_app(tree, T.transport())
	await app.enter_scope("City", "city-a")
	app.store.buildings.clear()
	app.store.building_states.clear()
	for entry in [[900, Vector2i(10, 10), {"residents": [ME]}], [901, Vector2i(40, 10), {"workers": [ME], "workplace_id": 1, "location_type_name": "Forja"}],
			[902, Vector2i(20, 14), {"workplace_id": 2, "location_type_name": "Padaria"}], [903, Vector2i(90, 90), {"workplace_id": 3, "location_type_name": "Padaria"}], [904, Vector2i(14, 20), {"residents": [55]}]]:
		app.store.buildings[entry[0]] = _house(entry[0], entry[1])
		app.store.building_states[entry[0]] = _state(entry[2])
	var body := NpcActor.new()
	app.world_view.add_child(body)
	body.setup(ME, Vector2i(12, 12), 5, app.labels)
	app.world_view.npc_nodes[ME] = body
	app.player_hud.is_active = true
	app.player_hud.npc_id = ME
	app.player_hud.home_building = -1
	app.play_map.file = FILE
	app.play_map.level = 0
	app.play_map.north_up = false
	app.set_process(false)
	return app


func _kinds(rows: Array) -> Array:
	return rows.map(func(row): return row.kind)


func test_home_work_and_shops_come_with_name_and_distance() -> void:
	var app = await _play()
	var map = app.play_map
	map.follow(1.0)
	check(map.visible, "jogando na cidade, o minimapa aparece")
	var rows: Array = map.list()
	eq(_kinds(rows), ["home", "work", "shop", "shop"], "casa, trabalho e as duas padarias; a casa alheia não é loja")
	eq(rows[0].name, "Casa")
	eq(rows[1].name, "Trabalho: Forja")
	eq(rows[2].name, "Padaria")
	check(absf(rows[1].meters - map.body.distance_to(Vector2(42, 12)) * Grid.cell_meters) < 0.01, "a distância é até o meio do prédio, em metros")
	check(rows[2].meters < rows[3].meters, "a loja mais perto primeiro")
	eq(_kinds(PlayMinimap.shown_rows(rows)), ["home", "work", "shop"], "a lista diz só a mais perto de cada tipo")
	app.queue_free()


## Quem trabalha na própria casa não faz dela uma loja: só entra o lugar que o motor diz o que é.
func test_a_family_house_where_someone_works_is_no_shop() -> void:
	var app = await _play()
	app.store.building_states[904] = _state({"residents": [55], "workplace_id": 9})
	check(not app.play_map.is_shop(904), "a casa dos outros não vira loja")
	app.store.building_states[904] = _state({"residents": [55], "workplace_id": 9, "use": {"name": "Taverna do Poço"}})
	check(app.play_map.is_shop(904), "com nome de casa aberta, vira")
	app.queue_free()


## De longe, as marcas não se empilham: a mais perto fica, e o que é dele aparece sempre.
func test_marks_never_pile_up() -> void:
	var app = await _play()
	for i in 12:
		app.store.buildings[950 + i] = _house(950 + i, Vector2i(18 + i * 2, 16))
		app.store.building_states[950 + i] = _state({"workplace_id": 50 + i, "location_type_name": "Loja %d" % i})
	var map = app.play_map
	map.level = 2
	map.follow(1.0)
	var drawn: Array = map.marks.layout()
	for i in drawn.size():
		for j in i:
			check(drawn[i].mark.kind != "shop" or drawn[i].at.distance_to(drawn[j].at) >= map.marks.APART, "%s sobre %s" % [drawn[i].mark.name, drawn[j].mark.name])
	eq(drawn.filter(func(entry): return entry.mark.kind in ["home", "work"]).size(), 2, "casa e trabalho sempre")
	var font: Font = map.marks.get_theme_default_font()
	var short: String = map.marks.fit("Armazém dos Siltoranes de Baixo", font, 90.0)
	check(short.ends_with("…") and font.get_string_size(short, HORIZONTAL_ALIGNMENT_LEFT, -1, map.marks.FONT).x <= 90.0, "nome longo acaba em reticências: %s" % short)
	eq(map.marks.fit("Forja", font, 90.0), "Forja")
	app.queue_free()


func test_who_you_follow_is_on_the_map() -> void:
	var app = await _play()
	app.director.target = {"kind": Registry.PERSON, "id": 55}
	app.director.last_point = Vector3(30.0 * Grid.CELL, 0, 12.0 * Grid.CELL)
	app.play_map.follow(1.0)
	var rows: Array = app.play_map.list().filter(func(row): return row.kind == "person")
	eq(rows.size(), 1, "quem você segue tem marca")
	eq(rows[0].name, app.registry.person_name(55))
	app.director.target = {"kind": Registry.PERSON, "id": ME}
	check(not _kinds(app.play_map.list()).has("person"), "o próprio corpo não é alguém que se segue")
	app.queue_free()


func test_the_map_turns_with_the_camera_and_the_ground_is_drawn_once() -> void:
	var app = await _play()
	var map = app.play_map
	map.follow(1.0)
	await tree.process_frame
	await tree.process_frame
	var before: int = map.ground.draws
	check(before > 0, "o chão foi desenhado")
	for i in 8:
		app.rig.yaw = i * 0.4
		map.follow(0.1)
		var ahead: Vector2 = map.body + Vector2(app.rig.heading()) * 5.0
		var shown: Vector2 = map.on_map(ahead) - map.size / 2.0
		check(absf(shown.x) < 0.01 and shown.y < 0.0, "o que está à frente da câmera fica para cima: %s" % shown)
		check((map.ground.transform * ahead).distance_to(map.on_map(ahead)) < 0.01, "o chão e as marcas andam juntos")
		await tree.process_frame
	eq(map.ground.draws, before, "girar e andar não refaz o chão")
	map.turn_north()
	map.follow(0.1)
	check(map.on_map(map.body + Vector2(0, -5)).y < map.size.y / 2.0 and absf(map.on_map(map.body + Vector2(0, -5)).x - map.size.x / 2.0) < 0.01, "com o norte fixo, o norte fica em cima")
	app.queue_free()


func test_the_key_changes_the_distance_and_hides_and_it_is_kept() -> void:
	var app = await _play()
	var map = app.play_map
	map.follow(1.0)
	var near: float = map.scale_px()
	map.turn_level()
	map.follow(0.1)
	check(map.scale_px() < near, "a segunda distância mostra mais chão")
	map.turn_level()
	map.turn_level()
	map.follow(0.1)
	check(not map.visible, "depois da mais longe, esconde")
	var kept := ConfigFile.new()
	eq(kept.load(FILE), OK)
	eq(int(kept.get_value("map", "level", -1)), PlayMinimap.REACH_M.size(), "a escolha fica guardada")
	map.turn_level()
	map.follow(0.1)
	check(map.visible, "e volta")
	app.queue_free()


func test_a_stranger_only_knows_the_shops_seen_up_close() -> void:
	var app = await _play()
	app.store.building_states[900].residents = []
	app.store.building_states[901].workers = []
	var map = app.play_map
	map.follow(1.0)
	var shops: Array = map.list()
	eq(shops.size(), 1, "quem é de fora só sabe da padaria que está ao lado: %s" % [shops])
	map.body = Vector2(400, 400)
	eq(map.list().size(), 1, "e não a esquece ao se afastar")
	app.queue_free()


func test_out_of_play_or_under_a_window_there_is_no_minimap() -> void:
	var app = await _play()
	app.player_hud.is_active = false
	app.play_map.follow(1.0)
	check(not app.play_map.visible, "quem observa não tem o minimapa de quem joga")
	app.queue_free()


func test_distances_read_short() -> void:
	eq(PlayMinimap.distance_text(3.0), "aqui")
	eq(PlayMinimap.distance_text(42.0), "40 m")
	eq(PlayMinimap.distance_text(1540.0), "1,5 km")
