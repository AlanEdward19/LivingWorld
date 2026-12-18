extends "res://tests/test_base.gd"
## Menu de videogame (AD-174): título, Continuar só com mundo, Novo mundo em passos até entrar no mundo, teclado.

const MainMenu := preload("res://Scenes/main_menu.gd")
const Pages := preload("res://Scenes/menu/wizard_pages.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const LauncherText := preload("res://Scenes/menu/launcher_text.gd")
const SavedWorldsMenu := preload("res://Scenes/saved_worlds_menu.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const JsonRaw := preload("res://Contract/json_raw.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")

const DEFINITION := '{"periodId":"medieval","periodDefinition":{"Width":2,"Height":2,"Seed": 1,"InitialPopulation":40,"Nested":{"Seed":9},"Name":"a \\"Seed\\": 5"},"version":1}'
const SETTINGS_PATH := "user://test-menu-settings.cfg"
const CARD := {"name": "Vila do vale", "era": "Aldeias agrícolas", "description": "Poucas famílias num vale.", "startingTechnology": "Ferramentas de mão",
	"initialPopulation": 40, "settlementCount": 1, "professionCount": 1, "professions": ["Fazendeiro"], "inventionEnabled": true, "quickStart": false}


## Mundo como `GET /worlds` devolve desde o AD-175 (aberto agora, ano, período e origem vêm do servidor).
static func world_item(id: String, world_name: String, current := true, origin := "player", year := 3) -> Dictionary:
	return {"worldId": id, "name": world_name, "seed": 7, "currentDate": 30, "population": 20, "createdAt": 0,
		"lastSavedAtUtc": "2026-10-15T20:00:00Z", "lastPlayedAtUtc": "2026-10-15T20:00:00Z", "periodId": "medieval",
		"periodName": "Vila do vale", "year": year, "isCurrent": current, "origin": origin}


## Andamento da criação em segundo plano: uma etapa no meio, depois pronto com o resultado.
static func job_route(failed := false, status := 200, error := "") -> Callable:
	var calls := [0]
	return func(_path: String) -> Dictionary:
		calls[0] += 1
		if calls[0] == 1:
			return {"status": 200, "body": {"jobId": "j", "stage": "families", "stageLabel": "Chamando as famílias", "stageIndex": 2, "stageCount": 6,
				"done": false, "failed": false, "status": 202, "error": "", "result": null, "running": false}}
		return {"status": 200, "body": {"jobId": "j", "stage": "ready", "stageLabel": "Pronto!", "stageIndex": 5, "stageCount": 6, "done": true,
			"failed": failed, "status": status, "error": error, "result": null if failed else {"npcCount": 3, "name": "Vale"}, "running": false}}


func _transport(online: bool = true, worlds: Array = [world_item("a", "Aldeia")], period := "medieval") -> RefCounted:
	var transport := FakeTransport.new()
	transport.on("POST /worlds/create/async", {"status": 202, "body": {"jobId": "j", "statusUrl": "/worlds/create/jobs/j", "stages": []}})
	transport.on("GET /worlds/create/jobs/", job_route())
	if online:
		transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 5 * 3600000, "tickDeltaMs": 3600000, "year": 3}})
		transport.on("GET /worlds", {"status": 200, "body": worlds})
		transport.on("GET /world/info", {"status": 200, "body": {"name": "Aldeia", "periodId": period, "technologyAxes": []}})
	transport.on("GET /periods/medieval/catalog", {"status": 200, "body": {"professionIds": [1], "professionNames": {"1": "Fazendeiro"}}})
	transport.on("GET /periods/medieval", {"status": 200, "body": {}, "text": DEFINITION})
	transport.on("GET /periods", {"status": 200, "body": [{"periodId": "medieval", "source": "Vila medieval", "width": 2, "height": 2, "card": CARD}]})
	transport.on("POST /worlds/preview", {"status": 200, "body": {"width": 2, "height": 1,
		"cells": [{"x": 0, "y": 0, "terrain": 0, "hasWater": false, "altitude": 0}, {"x": 1, "y": 0, "terrain": 1, "hasWater": true, "altitude": 0}],
		"settlements": [{"name": "vila", "x": 0, "y": 0}]}})
	transport.on("POST /worlds/create", {"status": 200, "body": {"npcCount": 3}})
	transport.on("GET /npcs?", {"status": 200, "body": {"total": 0, "items": []}})
	transport.on("GET /authoring/extraordinary/catalog", {"status": 200, "body": []})
	return transport


func _menu(transport: RefCounted, has_played := false, played_worlds: PackedStringArray = []) -> Control:
	DirAccess.remove_absolute(ProjectSettings.globalize_path(SETTINGS_PATH))
	var menu := MainMenu.new()
	menu.api = ApiClient.new(transport)
	menu.api.validate_shapes = false
	menu.probe_delays = [0.0, 0.0] # #530: sem esperar 4 s de verdade nos testes offline
	menu.settings = GameSettings.load_from(SETTINGS_PATH)
	menu.settings.has_played = has_played
	menu.settings.played_worlds = played_worlds
	tree.root.add_child(menu)
	return menu


func _done(menu: Control) -> void:
	menu.free()
	DirAccess.remove_absolute(ProjectSettings.globalize_path(SETTINGS_PATH))


func _press(action: String) -> void:
	var event := InputEventAction.new()
	event.action = action
	event.pressed = true
	tree.root.push_input(event)
	var release := InputEventAction.new()
	release.action = action
	tree.root.push_input(release)
	await tree.process_frame


func test_json_raw_replaces_only_top_level_member() -> void:
	var scenario := JsonRaw.member(DEFINITION, "periodDefinition")
	check(scenario.begins_with('{"Width":2'), "extrai o objeto inteiro")
	var changed := JsonRaw.replace_member(scenario, "Seed", "42")
	check('"Seed":42' in changed.replace(" ", ""), "seed do topo trocada")
	check('"Nested":{"Seed":9}' in changed, "seed aninhada intacta")
	check('a \\"Seed\\": 5' in changed, "texto dentro de string intacto")
	check(not ("42.0" in changed), "inteiro continua inteiro")
	eq(JsonRaw.replace_member(scenario, "Ausente", "1"), scenario, "membro ausente não muda nada")


func test_title_shows_continue_with_world_and_offline_screen_without_server() -> void:
	var online := _menu(_transport(true))
	await online.refresh_server()
	eq(online.title.continue_button.visible, true, "online com mundo mostra Continuar")
	check("Aldeia" in online.title.continue_button.text and "ano 3" in online.title.continue_button.text and "20 pessoas" in online.title.continue_button.text,
		"Continuar diz nome, ano e população: " + online.title.continue_button.text)
	eq(online.current, online.title, "fica no título")
	_done(online)
	var offline := _menu(_transport(false))
	await offline.refresh_server()
	eq(offline.title.continue_button.visible, false, "offline esconde Continuar")
	eq(offline.current, offline.offline, "tela amigável em vez de 'Conectando…' eterno")
	var text := Kit.all_text(offline.offline)
	check("ainda não está ligado" in text, "diz que o mundo está desligado")
	check(LauncherText.launcher() in text, "diz como ligar pelo lançador desta plataforma: " + text)
	eq(offline.offline.start_button.visible, false, "sem o binário e em teste, não oferece ligar daqui")
	_done(offline)


## #433: primeira vez, um mundo sem nome que o jogador nunca criou (qualquer origem) não é oferecido como Continuar.
## #530: API lenta com a máquina ocupada (as 2 primeiras sondas expiram) não pode mostrar "desligado" em momento algum.
func test_slow_api_never_shows_the_offline_screen_and_connects_by_itself() -> void:
	var transport := _transport(true)
	var online_status = transport.routes["GET /simulation/status"]
	var misses := [0]
	transport.on("GET /simulation/status", func(_path):
		misses[0] += 1
		return {"status": 0, "body": null} if misses[0] <= 2 else online_status)
	var menu := _menu(transport)
	var seen: Array[String] = []
	var finished := [false]
	(func():
		await menu.refresh_server()
		finished[0] = true).call()
	for i in 40:
		await tree.process_frame
		seen.append(menu.title.status_label.text + "|" + str(menu.current == menu.offline))
		if finished[0]:
			break
	check(finished[0], "a sonda terminou")
	eq(menu.current, menu.title, "chegou ao título sozinho")
	eq(menu.title.status_label.text, "Mundo ligado", "acaba em Mundo ligado")
	check(not seen.any(func(s): return "desligado" in s or s.ends_with("|true")), "nunca mostrou desligado nem a tela offline: " + str(seen))
	check(misses[0] == 3, "tentou de novo até responder: %d sondas" % misses[0])
	_done(menu)


func test_probe_budget_fits_in_ten_seconds_even_when_the_api_answers_on_the_last_probe() -> void:
	var menu := MainMenu.new()
	var worst: float = 3.0 + MainMenu.RETRY_PROBE_TIMEOUT_S * menu.probe_delays.size()
	for delay in menu.probe_delays:
		worst += float(delay)
	check(worst <= 10.0, "pior caso da sonda até 'desligado': %.1f s" % worst)
	menu.free()


func test_offline_screen_retries_by_itself_and_leaves_when_the_world_answers() -> void:
	var transport := _transport(true)
	var online_status = transport.routes["GET /simulation/status"]
	transport.on("GET /simulation/status", {"status": 0, "body": null})
	var menu := _menu(transport)
	await menu.refresh_server()
	eq(menu.current, menu.offline, "sem servidor mesmo: tela offline")
	transport.on("GET /simulation/status", online_status)
	menu.offline.timer.timeout.emit() # passaram 2 s
	for i in 8:
		await tree.process_frame
	eq(menu.current, menu.title, "a tela offline sai sozinha quando a API responde")
	_done(menu)


func test_first_launch_does_not_offer_continue_for_an_unnamed_world() -> void:
	for origin in ["automatic", "player"]:
		var first := _menu(_transport(true, [world_item("u", "", true, origin, 0)], ""))
		await first.refresh_server()
		eq(first.title.continue_button.visible, false, "1ª vez, mundo sem nome (%s): sem Continuar" % origin)
		check(first.title.new_world_button.has_focus(), "o foco começa em Novo mundo (%s)" % origin)
		_done(first)
	var named := _menu(_transport(true, [world_item("n", "Aldeia", true, "player", 3)], ""))
	await named.refresh_server()
	eq(named.title.continue_button.visible, true, "um mundo com nome do jogador continua oferecido")
	_done(named)
	var played := _menu(_transport(true, [world_item("u", "", true, "automatic", 2)], ""), true, PackedStringArray(["u"]))
	await played.refresh_server()
	eq(played.title.continue_button.visible, true, "quem já jogou o mundo inicial volta a ele")
	eq(played.title.continue_button.text, "Continuar\nano 2 · 20 pessoas · Vila do vale", "sem anunciar 'Mundo inicial' como se fosse do jogador")
	_done(played)
	eq(SavedWorldsMenu.display_name(world_item("u", "", true, "automatic")), "Mundo inicial", "o da API tem nome decente na lista")
	eq(SavedWorldsMenu.display_name(world_item("u", "", true, "player")), "Mundo de Vila do vale · 15/10/2026", "#225: o de fora do jogo ganha lugar e dia, nunca Mundo sem nome")


func test_continue_is_hidden_without_a_world_to_return_to() -> void:
	var empty := _menu(_transport(true, []))
	await empty.refresh_server()
	eq(empty.title.continue_button.visible, false, "nenhum mundo salvo: sem Continuar")
	check(empty.title.new_world_button.has_focus(), "o foco começa em Novo mundo")
	_done(empty)
	var bootstrap := _menu(_transport(true, [world_item("b", "Mundo", true, "automatic", 0)], ""))
	await bootstrap.refresh_server()
	eq(bootstrap.title.continue_button.visible, false, "o mundo que a API cria sozinha não conta antes de jogar")
	_done(bootstrap)
	var other := _menu(_transport(true, [world_item("b", "Mundo", true, "automatic", 0)], ""), true, PackedStringArray(["outro"]))
	await other.refresh_server()
	eq(other.title.continue_button.visible, false, "#225: ter jogado OUTRO mundo não faz do inicial um mundo do jogador")
	_done(other)
	var played := _menu(_transport(true, [world_item("b", "Mundo", true, "automatic", 0)], ""), true, PackedStringArray(["b"]))
	await played.refresh_server()
	eq(played.title.continue_button.visible, true, "quem já jogou continua o mesmo mundo")
	check(played.title.continue_button.has_focus(), "o foco começa em Continuar")
	_done(played)


func test_continue_emits_world_ready_and_remembers_playing() -> void:
	var menu := _menu(_transport())
	await menu.refresh_server()
	var fired := [false]
	menu.world_ready.connect(func(): fired[0] = true)
	menu.title.continue_button.pressed.emit()
	eq(fired[0], true, "Continuar entra no mundo")
	eq(GameSettings.load_from(SETTINGS_PATH).has_played, true, "fica lembrado que já jogou")
	_done(menu)


func test_full_new_world_journey_creates_and_enters_the_world() -> void:
	var transport := _transport()
	var menu := _menu(transport)
	await menu.refresh_server()
	menu.title.new_world_button.pressed.emit()
	await tree.process_frame
	var wizard = menu.wizard
	while wizard.selected_period == "" or wizard.draft == "":
		await tree.process_frame
	eq(menu.current, wizard, "Novo mundo abre o assistente")
	eq(wizard.period_ids, ["medieval"] as Array[String], "lista os períodos do servidor")
	eq(wizard.selected_period, "medieval", "seleciona o primeiro")
	check("Fazendeiro" in wizard.period_info.text, "mostra ofícios do catálogo")
	eq(wizard.period_cards.get_child_count(), 1, "um cartão por período")
	eq(wizard.step, 0, "começa na época")
	await wizard.next()
	eq(wizard.step, 1, "nome e semente")
	check(wizard.world_name != "" and wizard.seed_edit.text.is_valid_int(), "nome e semente já sorteados")
	await wizard.next()
	eq(wizard.step, 2, "pessoas")
	wizard.set_population(150)
	check("150 pessoas" in wizard.population_label.text and "Vila" in wizard.population_label.text, "rótulo humano e número: " + wizard.population_label.text)
	await wizard.next()
	eq(wizard.step, 3, "planta")
	check(wizard.preview_rect.texture != null, "prévia do mapa desenhada")
	check("POST /worlds/preview" in transport.calls, "a prévia veio de /worlds/preview")
	eq(menu.backdrop.map_size, Vector2i(2, 1), "o fundo 3D mostra o mapa real")
	await wizard.next()
	eq(wizard.step, 4, "resumo")
	check(wizard.world_name in wizard.summary_label.text and "150" in wizard.summary_label.text, "resumo com as escolhas")
	eq(wizard.next_button.text.begins_with("Criar mundo"), true, "último botão cria")
	var fired := [false]
	menu.world_ready.connect(func(): fired[0] = true)
	var stages: Array[String] = []
	wizard.creation_progress.connect(func(_i: int, _n: int, text: String): stages.append(text))
	await wizard.next()
	check("POST /worlds/create/async" in transport.calls, "chamou a criação em segundo plano")
	check("GET /worlds/create/jobs/j" in transport.calls, "acompanhou o andamento no endereço que o servidor deu")
	eq(stages, ["Chamando as famílias", "Pronto!"] as Array[String], "o carregamento mostrou as etapas do servidor")
	eq(fired[0], true, "criado, entra no mundo")
	eq(menu.current, menu.loading, "tela de carregamento enquanto entra")
	check(not ("POST /simulation/resume" in transport.calls), "sem token, não mexe no tempo")
	check(not ("POST /worlds/create/async?startRunning=true" in transport.calls), "sem token, não pede o mundo rodando")
	_done(menu)


func test_touchup_is_an_optional_detour_after_creating() -> void:
	var menu := _menu(_transport())
	await menu.show_new_world()
	menu.wizard.touchup_after = true
	var fired := [false]
	menu.world_ready.connect(func(): fired[0] = true)
	await menu.wizard.create()
	check(menu.touchup != null, "com a opção marcada, abre os retoques")
	eq(fired[0], false, "ainda não entrou")
	menu.touchup.finished.emit()
	eq(fired[0], true, "terminar os retoques entra no jogo")
	_done(menu)


func test_create_failure_shows_human_message_and_stays() -> void:
	var transport := _transport()
	transport.on("POST /worlds/create/async", {"status": 404, "body": null}) # API de antes do AD-175: criação de uma vez
	transport.on("POST /worlds/create", {"status": 400, "body": "cenário inválido"})
	var menu := _menu(transport)
	await menu.show_new_world()
	var fired := [false]
	menu.world_ready.connect(func(): fired[0] = true)
	await menu.wizard.go_to(menu.wizard.SUMMARY_STEP)
	await menu.wizard.next()
	eq(fired[0], false, "falha não entra no jogo")
	check("cenário inválido" in menu.wizard.message_label.text, "mostra o motivo: " + menu.wizard.message_label.text)
	eq(menu.current, menu.wizard, "volta ao assistente")
	transport.on("POST /worlds/create", {"status": 409, "body": "Já existe um mundo salvo com esta seed."})
	await menu.wizard.next()
	check("semente" in menu.wizard.message_label.text and not ("seed" in menu.wizard.message_label.text), "conflito em frase humana")
	_done(menu)


func test_name_and_seed_errors_appear_next_to_the_field() -> void:
	var menu := _menu(_transport())
	await menu.show_new_world()
	var wizard = menu.wizard
	await wizard.go_to(1)
	wizard.name_edit.text = ""
	wizard.world_name = ""
	await wizard.next()
	eq(wizard.step, 1, "sem nome não avança")
	check("nome" in wizard.name_error.text, "erro ao lado do nome: " + wizard.name_error.text)
	wizard.world_name = "Vale"
	wizard.seed_edit.text = "abc"
	await wizard.next()
	eq(wizard.step, 1, "semente inválida não avança")
	check("número" in wizard.seed_error.text, "erro ao lado da semente: " + wizard.seed_error.text)
	wizard.seed_edit.text = "42"
	await wizard.next()
	eq(wizard.step, 2, "corrigido, avança")
	eq(wizard.seed_value, 42, "semente aplicada")
	_done(menu)


func test_surprise_me_fills_everything_and_goes_to_summary() -> void:
	var menu := _menu(_transport())
	await menu.show_new_world()
	var wizard = menu.wizard
	wizard.world_name = ""
	await wizard.surprise()
	eq(wizard.step, wizard.SUMMARY_STEP, "vai ao resumo")
	check(wizard.world_name != "" and wizard.selected_period == "medieval" and wizard.draft != "", "tudo preenchido")
	check(wizard.world_name in wizard.summary_label.text, "resumo mostra o nome sorteado")
	_done(menu)


func test_keyboard_moves_between_buttons_and_esc_goes_back() -> void:
	var menu := _menu(_transport(true, []))
	await menu.refresh_server()
	check(menu.title.new_world_button.has_focus(), "foco inicial em Novo mundo")
	await _press("ui_down")
	check(menu.title.my_worlds_button.has_focus(), "seta para baixo vai a Meus mundos (foco em %s)" % menu.get_viewport().gui_get_focus_owner())
	await _press("ui_up")
	check(menu.title.new_world_button.has_focus(), "seta para cima volta")
	menu.show_new_world()
	while menu.wizard.draft == "":
		await tree.process_frame
	await menu.wizard.go_to(1)
	await _press("ui_cancel")
	eq(menu.wizard.step, 0, "Esc volta um passo")
	await _press("ui_cancel")
	eq(menu.current, menu.title, "Esc no primeiro passo volta ao título")
	_done(menu)


## #225: a planta no lugar do ruído: chão liso, a vila em dourado e cada local de trabalho na cor do tipo, na proporção do mapa.
func test_plan_image_draws_the_village_and_the_workplaces_on_plain_ground() -> void:
	var cells: Array = []
	for y in 20:
		for x in 40:
			cells.append({"x": x, "y": y, "terrain": (x * 7 + y) % 3, "hasWater": (x + y) % 5 == 0, "altitude": 0})
	var body := {"width": 40, "height": 20, "cells": cells, "settlements": [{"x": 10, "y": 10}]}
	var image: Image = Pages.plan_image(body, [{"LocationTypeId": 2, "X": 30, "Y": 5}])
	var scale := image.get_width() / 40
	eq(image.get_height(), 20 * scale, "a proporção do mapa (o clique em Personalizar acha a mesma célula)")
	var at := func(x: int, y: int) -> String: return image.get_pixel(x * scale + scale / 2, y * scale + scale / 2).to_html(false)
	eq(at.call(10, 10), Pages.SETTLEMENT_COLOR.to_html(false), "a vila em dourado")
	eq(at.call(30, 5), Pages.work_color(2).to_html(false), "o local de trabalho na cor do tipo")
	for x in range(2, 8):
		for y in range(14, 19):
			eq(at.call(x, y), Pages.WATER_COLOR.to_html(false) if (x + y) % 5 == 0 else Pages.LAND_COLOR.to_html(false),
				"chão liso (o terreno sorteado por célula não vira ruído); #539: a água do mapa sim, é onde não se constrói (%d,%d)" % [x, y])
	var crowded: Image = Pages.plan_image(body, [{"LocationTypeId": 2, "X": 31, "Y": 5}, {"LocationTypeId": 1, "X": 30, "Y": 5}, {"LocationTypeId": 1, "X": 5, "Y": 5}])
	eq(crowded.get_pixel(31 * scale + scale / 2, 5 * scale + scale / 2).to_html(false), Pages.work_color(2).to_html(false),
		"a ferraria ao lado da lavoura fica por cima (o tipo raro não some sob o comum)")
	var in_village: Image = Pages.plan_image(body, [{"LocationTypeId": 2, "X": 10, "Y": 10}])
	eq(in_village.get_pixel(10 * scale + scale / 2, 10 * scale + scale / 2).to_html(false), Pages.work_color(2).to_html(false),
		"a ferraria no centro da vila aparece sobre o disco dourado")


## #225: uma unidade só (metros pela escala do motor) no cartão, no passo das pessoas, na planta e no resumo; nada de "terras".
func test_the_wizard_speaks_of_the_map_in_meters_from_the_server() -> void:
	var menu := _menu(_transport())
	await menu.show_new_world()
	var wizard = menu.wizard
	while wizard.draft == "":
		await tree.process_frame
	var card_text := Kit.all_text(wizard.period_cards)
	check("mapa de 3 m × 3 m" in card_text, "o cartão diz o mapa do período em metros: " + card_text)
	await wizard.go_to(2)
	check("3 m × 3 m" in wizard.size_note.text, "o passo das pessoas diz o mapa do lugar: " + wizard.size_note.text)
	eq(wizard.pages[2].find_children("*", "Button", true, false).size(), 0, "o passo 3 não repete os cartões do passo 1")
	await wizard.go_to(3)
	check(wizard.preview_note.text.begins_with("Mapa de 3 m × 2 m"), "a planta diz o mapa real do servidor: " + wizard.preview_note.text)
	check("água em 50% do chão" in wizard.preview_note.text, "e quanto do chão tem água: " + wizard.preview_note.text)
	await wizard.go_to(4)
	for label in wizard.plan_legend.find_children("*", "Label", false, false):
		eq((label as Label).autowrap_mode, TextServer.AUTOWRAP_OFF, "a legenda não quebra letra por letra: " + (label as Label).text)
	check("Mapa: 3 m × 3 m" in wizard.summary_label.text, "o resumo também: " + wizard.summary_label.text)
	for page in wizard.pages:
		check(not ("terras" in Kit.all_text(page)), "nenhuma página fala em terras")
	_done(menu)


## #225: o nome do tipo de local vem do período; sem ele, o ofício que trabalha lá; nunca "tipo 1".
func test_workplace_types_have_player_names() -> void:
	var menu := _menu(_transport())
	var wizard = menu.wizard
	wizard.professions = {1: "Lavrador"}
	wizard.draft = '{"LocationTypeByProfession":{"1":1},"Workplaces":[]}'
	wizard.location_names = {2: "Ferraria"}
	eq(wizard.workplace_name(2), "Ferraria", "o nome que o período declara")
	eq(wizard.workplace_name(1), "Trabalho de lavrador", "sem nome declarado, o ofício que trabalha lá")
	eq(wizard.workplace_name(9), "Local de trabalho", "sem nada, nunca 'tipo 9'")
	_done(menu)


## #225: o mundo inicial da API só vira Continuar se o jogador já entrou NELE; um mundo que ele criou, sempre.
func test_continue_only_offers_the_players_world() -> void:
	var prefs := GameSettings.new()
	var automatic := world_item("auto", "Vila · 13/12/2026", true, "automatic", 0)
	eq(MainMenu.is_players_world(automatic, prefs), false, "1º lançamento: o mundo que a API criou não é do jogador")
	prefs.has_played = true
	eq(MainMenu.is_players_world(automatic, prefs), false, "ter jogado (instalação antiga, sem lista) não basta")
	prefs.played_worlds = PackedStringArray(["sandbox"])
	eq(MainMenu.is_players_world(automatic, prefs), false, "jogou outro mundo: o inicial continua não sendo dele")
	prefs.played_worlds.append("auto")
	eq(MainMenu.is_players_world(automatic, prefs), true, "entrou nele: agora é dele")
	eq(MainMenu.is_players_world(world_item("mine", "Vale", true, "player"), GameSettings.new()), true, "o que ele criou, sempre")
	var menu := _menu(_transport(true, [world_item("auto", "Vila · 13/12/2026", true, "automatic", 0)], ""))
	await menu.refresh_server()
	eq(menu.title.continue_button.visible, false, "sem Continuar no primeiro lançamento")
	await menu.show_saved_worlds()
	menu.saved_worlds_screen.loaded_id = "auto"
	menu.saved_worlds_screen.loaded.emit()
	check("auto" in menu.settings.played_worlds, "entrar pelo Meus mundos marca o mundo como jogado")
	check("auto" in GameSettings.load_from(SETTINGS_PATH).played_worlds, "e fica guardado")
	_done(menu)


func test_creating_a_world_sends_the_chosen_period_id() -> void:
	var transport := _transport()
	var menu := _menu(transport)
	menu.wizard.api = menu.api
	menu.wizard.selected_period = "medieval"
	menu.wizard.draft = DEFINITION
	menu.wizard.world_name = "Vale"
	await menu.wizard.create()
	var bodies: Array = transport.bodies.get("POST /worlds/create/async", [])
	eq(bodies.size(), 1, "uma criação")
	eq(bodies[0].get("periodId"), "medieval", "o período escolhido vai junto, para o servidor guardar")
	eq(bodies[0].get("name"), "Vale", "com o nome escolhido")
	_done(menu)


func test_default_presets_catalog_shows_names_not_numbered_fallback() -> void:
	# Mesmo formato que GET /periods/vila-pequena/catalog devolve com os presets padrão (#46 fatia 1).
	var transport := _transport()
	transport.on("GET /periods/medieval/catalog", {"status": 200, "body": {"professionIds": [1, 2],
		"professionNames": {"1": "Lavrador", "2": "Artesão"}}})
	var menu := _menu(transport)
	await menu.show_new_world()
	check("Lavrador" in menu.wizard.period_info.text and "Artesão" in menu.wizard.period_info.text, "mostra os dois nomes")
	check(not ("Profissão " in menu.wizard.period_info.text), "nenhum 'Profissão N' com os presets padrão")
	_done(menu)


func test_unnamed_profession_still_falls_back_to_numbered_label() -> void:
	# Braço de controle: sem nome no catálogo, o rótulo numerado aparece (prova que o teste acima discrimina).
	var transport := _transport()
	transport.on("GET /periods/medieval/catalog", {"status": 200, "body": {"professionIds": [1, 2], "professionNames": {"1": "Lavrador"}}})
	var menu := _menu(transport)
	await menu.show_new_world()
	check("Profissão 2" in menu.wizard.period_info.text, "id sem nome cai em 'Profissão 2'")
	_done(menu)


func test_period_cards_and_hint_come_from_the_server_card() -> void:
	var transport := _transport()
	transport.on("GET /periods", {"status": 200, "body": [
		{"periodId": "medieval", "source": "x", "width": 2, "height": 2, "card": CARD},
		{"periodId": "maior", "source": "y", "width": 4, "height": 4, "card": CARD.merged({"name": "Vila grande", "initialPopulation": 150}, true)}]})
	var menu := _menu(transport)
	await menu.show_new_world()
	var cards := Kit.all_text(menu.wizard.period_cards)
	check("Vila do vale" in cards and "Poucas famílias num vale." in cards and "40 pessoas · mapa de 3 m × 3 m" in cards, "cartão com nome, frase, pessoas e mapa (metros) do servidor: " + cards)
	check("Vila grande" in cards and "150 pessoas" in cards, "o segundo período também: " + cards)
	check("mesma época" in menu.wizard.period_hint.text and "Aldeias agrícolas" in menu.wizard.period_hint.text,
		"a época aparece como informação, sem prometer outras: " + menu.wizard.period_hint.text)
	check("Ferramentas de mão" in menu.wizard.period_info.text, "tecnologia de partida do cartão: " + menu.wizard.period_info.text)
	eq(menu.wizard.STEP_NAMES[0], "Começo", "o passo não se chama Época quando não há épocas para escolher")
	_done(menu)


func test_without_a_card_the_period_falls_back_to_its_source_and_map_size() -> void:
	var menu := _menu(_transport())
	menu.api.transport.on("GET /periods", {"status": 200, "body": [{"periodId": "medieval", "source": "Vila medieval", "width": 2, "height": 2}]})
	await menu.show_new_world()
	var cards := Kit.all_text(menu.wizard.period_cards)
	check("Vila medieval" in cards and "Mapa de 3 m × 3 m" in cards, "API antiga: nome do cadastro e tamanho em metros: " + cards)
	eq(menu.wizard.period_hint.text, Pages.PERIOD_HINT, "sem época conhecida, a frase de sempre")
	_done(menu)


func test_create_asks_the_server_for_a_running_world_when_the_session_has_the_token() -> void:
	var transport := _transport()
	var menu := _menu(transport)
	menu.can_run_clock = true
	await menu.show_new_world()
	menu.wizard.poll_seconds = 0.0
	await menu.wizard.create()
	check("POST /worlds/create/async?startRunning=true" in transport.calls, "pede rodando: " + str(transport.calls))
	eq(transport.count_calls("POST /simulation/resume"), 0, "o cliente não despausa por conta própria")
	_done(menu)


func test_can_run_clock_reads_the_token_when_used_not_when_the_menu_is_built() -> void:
	# #237: o token entra no ambiente depois do menu (o cliente liga a API ou lê o api.state): pedir rodando tem de valer
	var saved := OS.get_environment("LW_ADMIN_TOKEN")
	OS.unset_environment("LW_ADMIN_TOKEN")
	var menu := _menu(_transport())
	check(not menu.can_run_clock, "sem token, não pede rodando")
	OS.set_environment("LW_ADMIN_TOKEN", "tok-sessao")
	check(menu.can_run_clock, "o token chegou depois do menu: passa a pedir rodando")
	menu.show_saved_worlds()
	check(menu.saved_worlds_screen.start_running, "Mundos salvos abre o mundo rodando")
	if saved == "":
		OS.unset_environment("LW_ADMIN_TOKEN")
	else:
		OS.set_environment("LW_ADMIN_TOKEN", saved)
	_done(menu)


func test_failed_job_shows_the_server_reason_and_stays_in_the_wizard() -> void:
	var transport := _transport()
	transport.on("GET /worlds/create/jobs/", job_route(true, 409, "Já existe um mundo salvo com esta seed."))
	var menu := _menu(transport)
	await menu.show_new_world()
	var fired := [false]
	menu.world_ready.connect(func(): fired[0] = true)
	await menu.wizard.go_to(menu.wizard.SUMMARY_STEP)
	await menu.wizard.next()
	eq(fired[0], false, "falha não entra no jogo")
	check("semente" in menu.wizard.message_label.text, "conflito vindo do andamento em frase humana: " + menu.wizard.message_label.text)
	eq(menu.current, menu.wizard, "volta ao assistente")
	_done(menu)


func test_continue_uses_the_world_the_server_marks_as_open() -> void:
	var menu := _menu(_transport(true, [world_item("x", "Recente fechado", false), world_item("a", "Aberto", true, "player", 12)]))
	await menu.refresh_server()
	var text: String = menu.title.continue_button.text
	check("Aberto" in text and "ano 12" in text and "Vila do vale" in text, "nome, ano e lugar do mundo aberto: " + text)
	check(not ("Recente fechado" in text), "não adivinha pelo mais recente")
	_done(menu)
