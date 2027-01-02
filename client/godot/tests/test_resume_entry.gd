extends "res://tests/test_base.gd"
## #552: Continuar com o personagem criado (e "Voltar como"). O personagem próprio sai do mundo no logout e volta no login (AD-366); o
## painel da volta (#63) pausa o mundo (#240), então o delta que traria o corpo não chega. Como no Criar e entrar (#529), a cortina cobre
## até o corpo estar desenhado: no 1º quadro descoberto ele está visível e a câmera de 3ª pessoa já está atrás dele, e nenhum quadro depois
## fica sem ele. Transporte falso: nenhum servidor; nenhum tick chega.

const FakeTransport := preload("res://tests/fake_transport.gd")
const App := preload("res://Scenes/app.gd")
const Fx := preload("res://tests/fixtures.gd")
const Grid := preload("res://Scenes/grid.gd")
const FrameMeter := preload("res://Scenes/frame_meter.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")

const CITY := "11111111-1111-1111-1111-111111111111"
const BACK := "POST /players/501/incarnate"
const REPORT := {"npcId": 501, "name": "Sorteada Dias", "awayMs": 24 * 3600000, "daysAway": 1, "ageYears": 31, "employed": true}


## As preferências do Continuar: o corpo da última sessão neste mundo.
class Remembered extends RefCounted:
	func body_of(_world: String) -> int:
		return 501

	func remember_body(_world: String, _id: int) -> void:
		pass


func _body() -> Dictionary:
	return {"id": {"value": 501}, "location": {"x": 3, "y": 3}, "currentAction": 0, "observable": {"name": "Sorteada Dias", "sex": "Female",
		"ageYears": 31, "lifeStage": "Adult", "professionId": 1, "heightCm": 170, "growthFraction": 1.0, "emotions": {}, "mourning": false, "carried": []}}


## #563: o servidor do mundo grande: o snapshot do mundo fica "baixando" até o teste soltar (as outras respostas chegam na hora).
class SlowWorld extends "res://tests/fake_transport.gd":
	signal released
	signal city_released
	var held := true
	var city_held := false ## também segura a cidade (o corpo ainda a caminho depois do mundo)

	func request(method: String, path: String, body: Variant = null, extra_headers: Dictionary = {}) -> Dictionary:
		var response: Dictionary = super.request(method, path, body, extra_headers)
		if held and path.begins_with("/visual/subscribe?scope=World"):
			await released
		if city_held and path.begins_with("/visual/subscribe?scope=City"):
			await city_released
		return response

	func release() -> void:
		held = false
		released.emit()

	func release_city() -> void:
		city_held = false
		city_released.emit()


func _transport(transport: Object = FakeTransport.new()) -> Object:
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": []})
	transport.on("GET /world/info", {"status": 200, "body": {"name": "Vale", "periodId": ""}})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 5 * 3600000, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": Fx.snapshot(0, {
		"width": 8, "height": 8, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")})
	transport.on("GET /visual/subscribe?scope=City", func(_path): # projetado do estado de agora: o personagem só está no mundo depois de voltar
		var city := Fx.snapshot(0, {
			"id": {"value": CITY}, "name": "Alfa", "location": {"x": 3, "y": 3}, "aggregatePool": {}, "residents": [],
			"pendingResidentIds": [], "buildings": [], "layers": {}, "portals": [],
			"indicators": {"population": 3, "wealth": 1, "health": 1, "inequality": 0, "economy": 1, "housing": 0},
			"livingState": {"npcs": [_body()] if transport.calls.has(BACK) else []}, "bounds": {"x": 0, "y": 0, "width": 8, "height": 8},
			"boundsAreDerived": true}, "City")
		city.scope.kind = 1
		return {"status": 200, "body": city})
	transport.on("GET /npcs?", {"status": 200, "body": {"items": [{"id": {"value": 501}, "name": "Sorteada Dias"}]}})
	var detail: Dictionary = Fx.npc_inspect([])
	detail.body["currentScope"] = {"kind": 1, "cityId": {"value": CITY}}
	transport.on("GET /npcs/501", detail)
	transport.on(BACK, {"status": 200, "body": {"npcId": 501, "playerId": "p-1", "returned": REPORT}})
	return transport


func test_continue_shows_the_body_framed_on_the_first_uncovered_frame() -> void:
	await _back(false) # Continuar: o jogo abre no mapa do mundo (a cidade do corpo é assinada sob a cortina)


func test_coming_back_inside_the_city_draws_the_body_before_the_curtain_opens() -> void:
	await _back(true) # "Voltar como": a cidade já está na tela, sem o corpo (ele saiu do mundo); nenhuma troca de escopo o traria


func _back(in_city: bool) -> void:
	var transport := _transport()
	var app := App.new()
	app.player_id = "p-1"
	app.resume_body = not in_city # veio do Continuar
	tree.root.add_child(app)
	await app.start(transport, false)
	app.player_hud.session_enabled = false
	app.settings = Remembered.new()
	if in_city:
		await app.enter_scope("City", CITY)
		eq(app.world_view.npc_nodes.has(501), false, "o personagem está fora do mundo: a cidade não o desenha")
	else:
		await tree.process_frame
		check(app.curtain.visible and app.curtain.modulate.a >= 0.99, "o mapa do mundo não aparece do alto antes do corpo: a cortina da abertura espera")
	var meter := FrameMeter.new()
	meter.app = app
	app.add_child(meter)

	if in_city:
		app.incarnate(501)
	else:
		app.enter_last_body()
	var frames := 0
	while (not app.player_hud.is_active or (app.curtain.visible and app.curtain.modulate.a >= 0.99)) and frames < 300:
		frames += 1
		await tree.process_frame

	eq(app.player_hud.is_active, true, "o personagem voltou")
	eq(app.curtain_label.text, "Voltando a Sorteada Dias…", "a cortina diz o que espera (na cidade grande a espera passa de 5 s)")
	eq(app.player_hud.frame.return_panel.visible, true, "o painel da volta está aberto (o mundo espera: nenhum tick traria o corpo)")
	eq(app.store.kind, "City", "a cidade do corpo está desenhada")
	var body = app.player_actor()
	check(body != null and body.is_visible_in_tree(), "no 1º quadro descoberto o corpo está desenhado e visível")
	check(app.rig.following == body, "e a câmera o segue")
	eq(app.rig.mode, app.rig.THIRD, "em 3ª pessoa")
	if body != null:
		var behind: Vector3 = app.rig.camera.global_position - body.global_position
		var meters := Vector2(behind.x, behind.z).length() * Grid.cell_meters
		check(meters <= app.rig.THIRD_DISTANCE_M + app.rig.OPEN_M, "a câmera está atrás do corpo, no braço da 3ª pessoa (%.2f m), não no alto da cidade" % meters)
		check(behind.y * Grid.cell_meters < app.rig.AWAIT_LIFT_M / 2.0, "e na altura do ombro, não a %.1f m de altura" % (behind.y * Grid.cell_meters))
	for _i in 60:
		await tree.process_frame
	eq(meter.body_missing, 0, "nenhum quadro descoberto sem o corpo (sem_figura)")
	check(meter.first_reach >= 0.0 and meter.first_reach <= app.rig.THIRD_DISTANCE_M + app.rig.OPEN_M, "1º quadro descoberto: câmera a %.2f m do corpo" % meter.first_reach)
	app.queue_free()


## #552: quem volta parado numa viela (o personagem saiu do mundo onde estava) não tem porta atrás: o olhar procura o círculo todo e acha a
## viela; e, sem rumo livre, fica com o de menos subida e mais braço, não com o olhar de antes (de frente para a parede, câmera a prumo).
func test_who_comes_back_in_an_alley_looks_along_it_and_never_keeps_the_worst_yaw() -> void:
	var eye := Vector3(0, 1.4, 0)
	var length := 3.0
	var pitch := deg_to_rad(-15.0)
	var alley := [[7, AABB(Vector3(0.6, 0, -10), Vector3(3, 5, 20))], [8, AABB(Vector3(-3.6, 0, -10), Vector3(3, 5, 20))]] # parede a leste e a oeste
	var start := deg_to_rad(112.5) # a câmera atrás do corpo daria na parede de leste
	var worst: Dictionary = App.CameraRig.plan_third(eye, start, pitch, length, alley)
	check(float(worst.arm) < length * App.CameraRig.COMFORT, "o olhar de antes não cabe (%s)" % [worst])
	var any := App.free_yaw(eye, start, pitch, length, alley, App.ANY_TURNS)
	var plan: Dictionary = App.CameraRig.plan_third(eye, any, pitch, length, alley)
	eq(float(plan.lift), 0.0, "ao longo da viela a câmera fica na altura do ombro")
	check(float(plan.arm) >= length * App.CameraRig.COMFORT, "com o braço da 3ª pessoa (%s)" % [plan])
	var door := App.free_yaw(eye, start, pitch, length, alley) # os giros de quem chega pela porta (de 45 em 45°) não acham a viela
	check(not is_equal_approx(door, start), "sem rumo livre, não fica com o pior olhar")
	var fallback: Dictionary = App.CameraRig.plan_third(eye, door, pitch, length, alley)
	check(float(fallback.arm) > float(worst.arm) and float(fallback.lift) <= float(worst.lift), "fica com mais braço e sem subir mais (%s, antes %s)" % [fallback, worst])


## #563: o Continuar não espera em série. Enquanto o snapshot do mundo ainda baixa (a tela de carga cobre), o corpo lembrado já volta, a
## cidade dele é lida e o snapshot dela já é pedido, sem a lista de pessoas; quando o mundo chega, a cidade já está na mão (um pedido só)
## e a cortina abre poucos quadros depois, no corpo. Antes, tudo isso só começava depois do mundo desenhado (5–10 s na metrópole).
func test_continue_brings_the_body_back_while_the_world_is_still_arriving() -> void:
	var transport: Object = _transport(SlowWorld.new())
	var app := App.new()
	app.player_id = "p-1"
	app.resume_body = true
	var prefs := GameSettings.new() # como no boot: as preferências de verdade chegam antes do `_ready`
	prefs.path = "user://test_resume_entry.cfg"
	prefs.tips_done = true
	prefs.last_body = {"Vale": 501}
	app.settings = prefs
	tree.root.add_child(app)
	var booted := [false]
	_boot(app, transport, booted) # o `_ready` do jogo: `start` e depois o Continuar
	for _i in 30:
		await tree.process_frame
	eq(app.store.kind, "", "o mundo ainda não chegou")
	check(app.loading.visible, "a tela de carga cobre a espera")
	check(transport.calls.has(BACK), "o corpo já voltou ao mundo enquanto o mundo baixa")
	eq(transport.count_calls("GET /visual/subscribe?scope=City&refId=" + CITY), 1, "e o snapshot da cidade dele já foi pedido")
	eq(transport.count_calls("GET /npcs?"), 0, "sem a lista de 200 pessoas só pelo nome")
	transport.release()
	var frames := 0
	while not booted[0] and frames < 300:
		frames += 1
		await tree.process_frame
	check(booted[0], "a entrada terminou")
	check(frames <= 10, "a cortina abre poucos quadros depois do mundo (%d quadros)" % frames)
	eq(transport.count_calls("GET /visual/subscribe?scope=City"), 1, "a cidade pedida antes é a que vale (nenhum pedido de novo)")
	eq(app.store.kind, "City", "a cidade do corpo está desenhada")
	eq(app.curtain_label.text, "Voltando a Sorteada Dias…", "a cortina diz quem volta")
	var body = app.player_actor()
	check(body != null and body.is_visible_in_tree(), "no 1º quadro descoberto o corpo está desenhado e visível")
	check(app.rig.following == body, "e a câmera o segue")
	eq(app.rig.mode, app.rig.THIRD, "em 3ª pessoa")
	if body != null:
		var behind: Vector3 = app.rig.camera.global_position - body.global_position
		check(Vector2(behind.x, behind.z).length() * Grid.cell_meters <= app.rig.THIRD_DISTANCE_M + app.rig.OPEN_M, "a câmera está atrás do corpo")
	app.queue_free()


## #563/#536: a tela de carga só sai com o terreno desenhado, e isso pode ser depois de o Continuar já ter começado a trazer o corpo: o
## mundo que aparece nessa hora não abre a cortina (abria sem o corpo, do alto: quadros sem figura). Quem abre é a chegada ao corpo.
func test_the_world_shown_while_the_body_is_coming_back_keeps_the_curtain_closed() -> void:
	var transport: Object = _transport(SlowWorld.new())
	transport.city_held = true # a cidade do corpo chega depois do mundo
	var app := App.new()
	app.player_id = "p-1"
	app.resume_body = true
	var prefs := GameSettings.new()
	prefs.path = "user://test_resume_entry.cfg"
	prefs.tips_done = true
	prefs.last_body = {"Vale": 501}
	app.settings = prefs
	tree.root.add_child(app)
	var booted := [false]
	_boot(app, transport, booted)
	for _i in 10:
		await tree.process_frame
	transport.release()
	for _i in 10:
		await tree.process_frame
	eq(app.store.kind, "World", "o mundo chegou; a cidade do corpo ainda não")
	check(not booted[0], "a volta do corpo segue em andamento")
	app.on_world_shown() # a tela de carga sai (terreno desenhado) com o corpo ainda a caminho
	for i in 40:
		await tree.process_frame
		check(app.curtain.visible and app.curtain.modulate.a >= 0.99, "a cortina segue fechada até o corpo (quadro %d)" % i)
	transport.release_city()
	var frames := 0
	while not booted[0] and frames < 300:
		frames += 1
		await tree.process_frame
	check(booted[0] and app.player_actor() != null, "e a entrada termina no corpo")
	app.queue_free()


func _boot(app, transport, booted: Array) -> void:
	await app.start(transport, false)
	await app.enter_last_body()
	booted[0] = true


## #1442: o mundo diz qual é o personagem do jogador; a 400 é outra pessoa, com o mesmo nome dele.
func _own_world(in_world_name := "Isgard, 1ª mudança") -> Object:
	var transport := _transport()
	transport.on("GET /world/info", {"status": 200, "body": {"name": in_world_name, "periodId": "", "worldId": "w-2",
		"own": {"npcId": 501, "name": "Sorteada Dias", "away": true}}})
	transport.on("POST /players/400/incarnate", {"status": 200, "body": {"npcId": 400, "playerId": "p-1"}})
	transport.on("POST /players/p-1/logout", {"status": 200, "body": {"away": false, "dazed": false}})
	var detail: Dictionary = Fx.npc_inspect([])
	detail.body.merge({"id": {"value": 400}, "name": "Alan"}, true)
	transport.on("GET /npcs/400", detail)
	return transport


func _continue(transport: Object, settings) -> Node:
	var app := App.new()
	app.player_id = "p-1"
	app.resume_body = true
	app.settings = settings
	tree.root.add_child(app)
	app.player_hud.session_enabled = false
	app.player_hud.settings = settings
	var booted := [false]
	_boot(app, transport, booted)
	var frames := 0
	while not booted[0] and frames < 600:
		frames += 1
		await tree.process_frame
	return app


func _prefs() -> Object:
	var settings = GameSettings.new()
	settings.path = "user://test_own_1442.cfg"
	DirAccess.remove_absolute(ProjectSettings.globalize_path(settings.path))
	return settings


func test_continue_gives_back_the_players_own_character_and_not_who_this_computer_remembers() -> void:
	var settings = _prefs()
	settings.last_body = {"Isgard, 1ª mudança": 400} # a anotação de antes, pelo nome: a outra pessoa
	var transport := _own_world()
	var app = await _continue(transport, settings)
	check(transport.calls.has("GET /world/info?playerId=p-1"), "pergunta ao servidor quem é o personagem")
	check(transport.calls.has(BACK) and not transport.calls.has("POST /players/400/incarnate"), "volta ao personagem próprio")
	eq([app.player_hud.npc_id, app.player_hud.own_body], [501, true])
	app.player_hud.housemates = [{"id": 501, "name": "Sorteada Dias"}, {"id": 0, "name": "Cordunia"}]
	eq(app.player_hud.next_housemate(), {}, "nada de «Trocar para»")
	eq(app.player_hud.return_button.visible, false, "já está nele")
	app.queue_free()
	await tree.process_frame


func test_who_possesses_someone_on_purpose_comes_back_to_them_with_the_way_back_in_sight() -> void:
	var settings = _prefs()
	var app = await _continue(_own_world(), settings)
	var hud = app.player_hud
	await hud.logout()
	check(hud.return_button.visible, "sem corpo, «Voltar como»")
	await hud.incarnate(400, "Alan")
	eq([hud.npc_id, hud.own_body, hud.return_button.visible, hud.return_button.text], [400, false, true, "Voltar como Sorteada Dias"])
	app.queue_free()
	await tree.process_frame

	var again = GameSettings.load_from(settings.path) # fechou e abriu, e o mundo mudou de nome
	var transport := _own_world("Isgard · linha 1")
	app = await _continue(transport, again)
	hud = app.player_hud
	eq(hud.npc_id, 400, "a escolha de propósito vale, pelo número do mundo")
	eq([hud.return_button.visible, hud.return_button.text], [true, "Voltar como Sorteada Dias"])
	hud.return_button.pressed.emit()
	for _i in 60:
		await tree.process_frame
	check(transport.calls.has("POST /players/p-1/logout") and transport.calls.has(BACK), "sai de quem possuía e volta a si")
	eq([hud.npc_id, hud.own_body, hud.return_button.visible], [501, true, false])
	app.queue_free()
	await tree.process_frame


func test_without_an_own_character_the_old_note_by_name_still_counts() -> void:
	var settings = _prefs()
	settings.last_body = {"Vale": 501}
	var transport := _transport()
	var app = await _continue(transport, settings)
	eq(app.player_hud.npc_id, 501)
	app.queue_free()
	await tree.process_frame
