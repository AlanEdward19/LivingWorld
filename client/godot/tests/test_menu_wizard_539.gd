extends "res://tests/test_base.gd"
## #539 (AD-390): o título não se mexe depois do 1º quadro; "Sandbox: casal" retoma o mundo salvo em vez de criar outro a cada
## clique (e não cria dois com dois cliques no voo); a planta desenha os locais onde o servidor os PÔS (nunca dois na mesma célula)
## e a água; Personalizar cabe inteiro na janela; os lugares vêm do menor ao maior; Meus mundos não lista o mundo que a API criou sozinha.

const MainMenu := preload("res://Scenes/main_menu.gd")
const Wizard := preload("res://Scenes/menu/new_world_wizard.gd")
const Pages := preload("res://Scenes/menu/wizard_pages.gd")
const SavedWorldsMenu := preload("res://Scenes/saved_worlds_menu.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const MenuTest := preload("res://tests/test_main_menu.gd")

const SETTINGS_PATH := "user://test-menu-539-settings.cfg"
const SANDBOX_CARD := {"name": "Sandbox: casal", "era": "Hoje", "description": "Um casal.", "startingTechnology": "", "initialPopulation": 2,
	"quickStart": true}
const WORKPLACE := '{"LocationTypeId":%d,"X":%d,"Y":%d,"MaxVacancies":40,"Treasury":1000,"Stock":{},"Prices":{}}'


## Um servidor de verdade demora: cada resposta chega um quadro depois (o 2º clique cai com o 1º pedido ainda no ar).
class SlowTransport extends "res://tests/fake_transport.gd":
	func request(method: String, path: String, body: Variant = null, extra_headers: Dictionary = {}) -> Dictionary:
		await Engine.get_main_loop().process_frame
		return super.request(method, path, body, extra_headers)


## O cenário como o seeder grava a Vila (150): três lavouras e as DUAS forjas pedidas no mesmo ponto do miolo.
static func village_definition(period_id := "medieval") -> String:
	var places := ",".join([WORKPLACE % [1, 33, 33], WORKPLACE % [1, 19, 19], WORKPLACE % [1, 33, 19], WORKPLACE % [2, 26, 26], WORKPLACE % [2, 26, 26]])
	return '{"periodId":"%s","periodDefinition":{"Width":52,"Height":52,"Seed":2,"InitialPopulation":150,"Settlements":[{"Name":"vila","X":26,"Y":26}],"Workplaces":[%s]},"version":1}' % [period_id, places]


func _transport(worlds: Array, slow := false) -> RefCounted:
	var transport: RefCounted = SlowTransport.new() if slow else FakeTransport.new()
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 0, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /worlds/create/jobs/", MenuTest.job_route())
	transport.on("GET /worlds", func(_path: String) -> Dictionary: return {"status": 200, "body": worlds.duplicate(true)})
	transport.on("GET /periods/sandbox-casal/catalog", {"status": 200, "body": {"professionIds": [1], "professionNames": {"1": "Morador"}}})
	transport.on("GET /periods/sandbox-casal", {"status": 200, "body": {}, "text": village_definition("sandbox-casal")})
	transport.on("GET /periods/medieval/catalog", {"status": 200, "body": {"professionIds": [1, 2], "professionNames": {"1": "Fazendeiro", "2": "Ferreiro"}}})
	transport.on("GET /periods/medieval", {"status": 200, "body": {}, "text": village_definition()})
	transport.on("GET /periods", {"status": 200, "body": [
		{"periodId": "medieval", "source": "Vila", "width": 52, "height": 52, "card": MenuTest.CARD},
		{"periodId": "sandbox-casal", "source": "Sandbox: casal", "width": 24, "height": 24, "card": SANDBOX_CARD}]})
	transport.on("POST /worlds/preview", {"status": 200, "body": {"width": 52, "height": 52, "cells": [], "settlements": [{"name": "vila", "x": 26, "y": 26}]}})
	transport.on("GET /npcs?", {"status": 200, "body": {"total": 0, "items": []}})
	return transport


## O servidor de verdade: cada criação acrescenta o mundo à lista (aberto agora), como o `GET /worlds` real.
func _creating_transport(worlds: Array, slow := false) -> RefCounted:
	var transport := _transport(worlds, slow)
	var bodies: Dictionary = transport.bodies # o dicionário, não o transporte: a rota guardada nele não faz ciclo (vazamento)
	transport.on("POST /worlds/create/async", func(_path: String) -> Dictionary:
		for world in worlds:
			world.isCurrent = false
		var body: Dictionary = bodies["POST /worlds/create/async"].back()
		worlds.push_front({"worldId": "w%d" % worlds.size(), "name": String(body.name), "periodId": String(body.periodId), "origin": "player",
			"isCurrent": true, "year": 0, "population": 2, "lastSavedAtUtc": "2026-12-18T10:00:00Z"})
		return {"status": 202, "body": {"jobId": "j", "statusUrl": "/worlds/create/jobs/j", "stages": []}})
	return transport


func _menu(transport: RefCounted) -> Control:
	DirAccess.remove_absolute(ProjectSettings.globalize_path(SETTINGS_PATH))
	var menu := MainMenu.new()
	menu.api = ApiClient.new(transport)
	menu.api.validate_shapes = false
	menu.probe_delays = [0.0, 0.0]
	menu.settings = GameSettings.load_from(SETTINGS_PATH)
	tree.root.add_child(menu)
	menu.wizard.poll_seconds = 0.0
	return menu


func _done(node: Node) -> void:
	node.free()
	DirAccess.remove_absolute(ProjectSettings.globalize_path(SETTINGS_PATH))


func _frames(count: int) -> void:
	for _i in count:
		await tree.process_frame


## Retângulo na tela de cada botão do título (pelo nome do que ele faz).
func _layout(title: Control) -> Dictionary:
	var rects := {"Novo mundo": title.new_world_button.get_global_rect(), "Meus mundos": title.my_worlds_button.get_global_rect(),
		"Opções": title.options_button.get_global_rect(), "Conta Claude": title.account_button.get_global_rect(),
		"Sair": title.quit_button.get_global_rect(), "vaga do Continuar": title.continue_slot.get_global_rect()}
	for i in title.quick_rows.size():
		rects["início rápido %d" % i] = title.quick_buttons[i].get_global_rect()
		rects["novo %d" % i] = title.quick_new_buttons[i].get_global_rect()
	return rects


func test_no_title_button_moves_after_the_first_frame() -> void:
	var menu := _menu(_transport([MenuTest.world_item("a", "Aldeia")]))
	await _frames(2)
	var first := _layout(menu.title) # o 1º quadro: o servidor ainda não respondeu (sem Continuar, sem nome do início rápido)
	check(menu.title.quick_buttons[0].disabled, "a vaga do início rápido já está no layout, desligada até a sonda")

	await menu.refresh_server()
	await _frames(3)
	var later := _layout(menu.title)

	check(menu.title.continue_button.visible, "o Continuar apareceu (há mundo do jogador)")
	eq(menu.title.quick_buttons[0].text, "Sandbox: casal", "o início rápido ganhou o nome do cartão")
	for key in first:
		eq(later[key], first[key], "%s mudou de lugar depois do 1º quadro" % key)
	for button in [menu.title.new_world_button, menu.title.quick_buttons[0], menu.title.my_worlds_button, menu.title.options_button,
			menu.title.account_button, menu.title.quit_button]:
		eq(button.size.y, 56.0, "altura uniforme (%s)" % button.text)
	_done(menu)


func test_three_presses_of_the_sandbox_button_leave_one_world() -> void:
	var worlds: Array = []
	var transport := _creating_transport(worlds)
	var menu := _menu(transport)
	await menu.refresh_server()
	var entered := [0]
	menu.world_ready.connect(func(): entered[0] += 1)

	for press in 3:
		await menu.quick_start("sandbox-casal")
		menu.show_title()

	eq(transport.bodies.get("POST /worlds/create/async", []).size(), 1, "um mundo criado, os outros cliques retomam o mesmo")
	eq(worlds.size(), 1, "Meus mundos tem um Sandbox: casal")
	eq(entered[0], 3, "cada clique entra no mundo")
	_done(menu)


func test_a_second_press_while_the_first_is_in_flight_does_nothing() -> void:
	var worlds: Array = []
	var transport := _creating_transport(worlds, true)
	var menu := _menu(transport)
	await menu.refresh_server()

	menu.quick_start("sandbox-casal") # sem esperar: o 2º clique chega com o 1º no servidor
	check(menu.title.quick_buttons[0].disabled, "o botão trava enquanto o pedido está no servidor")
	await menu.quick_start("sandbox-casal")
	check(await wait_until(func(): return not menu._quick_busy), "o 1º início rápido termina")

	eq(transport.bodies.get("POST /worlds/create/async", []).size(), 1, "dois cliques no voo criam um mundo só")
	check(not menu.title.quick_buttons[0].disabled, "o botão volta a valer depois")
	_done(menu)


func test_the_new_button_starts_a_fresh_world_with_a_numbered_name_and_resuming_opens_the_saved_one() -> void:
	var worlds: Array = [{"worldId": "old", "name": "Sandbox: casal", "periodId": "sandbox-casal", "origin": "player", "isCurrent": false,
		"year": 1, "population": 2, "lastSavedAtUtc": "2026-12-17T10:00:00Z"}]
	var transport := _creating_transport(worlds)
	transport.on("POST /worlds/old/load", {"status": 200, "body": {}})
	var menu := _menu(transport)
	await menu.refresh_server()

	await menu.quick_start("sandbox-casal")
	check("POST /worlds/old/load" in transport.calls, "o botão abre o Sandbox salvo")
	eq(transport.bodies.get("POST /worlds/create/async", []).size(), 0, "sem criar outro")

	menu.show_title()
	menu.title.quick_new_buttons[0].pressed.emit()
	check(await wait_until(func(): return transport.bodies.has("POST /worlds/create/async") and not menu._quick_busy), "o Novo cria")
	eq(String(transport.bodies["POST /worlds/create/async"][0].name), "Sandbox: casal 2", "nome numerado, sem dois mundos iguais na lista")
	_done(menu)


func test_the_plan_draws_each_workplace_where_the_server_placed_it_never_two_in_one_cell() -> void:
	var cells: Array = []
	for y in 20:
		for x in 20:
			cells.append({"x": x, "y": y, "terrain": 1, "hasWater": x == 0 and y == 19, "altitude": 0})
	var body := {"width": 20, "height": 20, "cells": cells, "settlements": [{"name": "vila", "x": 10, "y": 10}], "workplaces": [
		{"locationTypeId": 2, "x": 3, "y": 3, "footprint": [{"x": 3, "y": 3}, {"x": 4, "y": 3}]},
		{"locationTypeId": 2, "x": 15, "y": 15, "footprint": [{"x": 15, "y": 15}]},
		{"locationTypeId": 1, "x": 5, "y": 12, "footprint": [{"x": 5, "y": 12}, {"x": 6, "y": 12}, {"x": 5, "y": 13}, {"x": 6, "y": 13}]}]}
	var drafted: Array = [{"LocationTypeId": 2, "X": 10, "Y": 10}, {"LocationTypeId": 2, "X": 10, "Y": 10}, {"LocationTypeId": 1, "X": 5, "Y": 12}]

	var places: Array = Wizard.plan_workplaces(body, drafted)
	var image: Image = Pages.plan_image(body, places)
	var scale := image.get_width() / 20
	var at := func(x: int, y: int) -> String: return image.get_pixel(x * scale + scale / 2, y * scale + scale / 2).to_html(false)

	eq(places.size(), 3, "os três locais que o servidor pôs")
	eq(at.call(3, 3), Pages.work_color(2).to_html(false), "a 1ª forja no lote dela")
	eq(at.call(15, 15), Pages.work_color(2).to_html(false), "a 2ª forja em outro lote (não sob a 1ª, no ponto pedido)")
	eq(at.call(6, 13), Pages.work_color(1).to_html(false), "a lavoura inteira")
	eq(at.call(0, 19), Pages.WATER_COLOR.to_html(false), "a água do mapa aparece")
	var owner := {}
	for i in places.size():
		for cell in places[i].Footprint:
			check(not owner.has(cell), "dois locais na mesma célula %s" % cell)
			owner[cell] = i
	var old_server: Array = Wizard.plan_workplaces({"width": 20, "height": 20}, drafted)
	eq(old_server, drafted, "servidor sem `workplaces`: o rascunho, como antes")


## Personalizar inteiro na janela: o painel (com o rodapé Voltar/Pronto) dentro da tela em 1280×720, 1600×900 e 1920×1080
## (com a escala do projeto, 1280×720 e 1920×1080 viram 1600×900 lógicos; 1280×720 sem escala é o caso mais apertado).
func test_customize_fits_inside_the_window() -> void:
	for size in [Vector2i(1280, 720), Vector2i(1600, 900), Vector2i(1920, 1080)]:
		var viewport := SubViewport.new()
		viewport.size = size
		tree.root.add_child(viewport)
		var wizard := Wizard.new()
		wizard.api = ApiClient.new(_transport([]))
		wizard.api.validate_shapes = false
		viewport.add_child(wizard)
		await wizard.open()
		await wizard.go_to(Wizard.CUSTOM_STEP)
		await _frames(4)
		var screen := Rect2(Vector2.ZERO, Vector2(size))
		var frame: Rect2 = wizard._frame.get_global_rect()
		check(screen.encloses(frame), "%s: o painel de Personalizar sai da janela (%s)" % [size, frame])
		check(screen.encloses(wizard.next_button.get_global_rect()), "%s: o Pronto fica à vista" % size)
		eq(wizard.custom.building_rows.get_child_count(), 5, "%s: os cinco locais do rascunho estão na lista (rolável)" % size)
		viewport.free()


func test_places_are_offered_from_the_smallest_to_the_largest() -> void:
	var transport := FakeTransport.new()
	var cards := []
	for item in [["grande", "Cidade", 400], ["media", "Vila", 150], ["pequena", "Vila pequena", 40]]:
		cards.append({"periodId": item[0], "source": item[1], "width": 10, "height": 10, "card": {"name": item[1], "initialPopulation": item[2]}})
		transport.on("GET /periods/%s/catalog" % item[0], {"status": 200, "body": {"professionIds": [1], "professionNames": {"1": "Fazendeiro"}}})
		transport.on("GET /periods/%s" % item[0], {"status": 200, "body": {}, "text": village_definition(item[0])})
	transport.on("GET /periods", {"status": 200, "body": cards}) # depois dos de cada um: a rota casa pelo começo do caminho
	var wizard := Wizard.new()
	wizard.api = ApiClient.new(transport)
	wizard.api.validate_shapes = false
	tree.root.add_child(wizard)
	await wizard.open()

	eq(wizard.period_ids, ["pequena", "media", "grande"] as Array[String], "do menor ao maior")
	wizard.free()


## #812: um mundo pequeno que vem com pacotes não vira o ponto de partida; se todos vêm, vale o menor.
func test_the_wizard_opens_on_the_smallest_place_without_packs() -> void:
	for case in [[[], "pequena"], [["farol"], "ilha"]]:
		var transport := FakeTransport.new()
		var cards := []
		for item in [["ilha", 4, ["farol"]], ["pequena", 40, case[0]]]:
			var card := {"name": item[0], "initialPopulation": item[1]}
			if not item[2].is_empty():
				card["packs"] = [{"id": "farol", "name": "Farol"}]
			cards.append({"periodId": item[0], "source": item[0], "width": 10, "height": 10, "card": card})
			transport.on("GET /periods/%s/catalog" % item[0], {"status": 200, "body": {"professionIds": [1], "professionNames": {"1": "Fazendeiro"}}})
			transport.on("GET /periods/%s" % item[0], {"status": 200, "body": {}, "text": village_definition(item[0])})
		transport.on("GET /periods", {"status": 200, "body": cards})
		var wizard := Wizard.new()
		wizard.api = ApiClient.new(transport)
		wizard.api.validate_shapes = false
		tree.root.add_child(wizard)
		await wizard.open()
		eq(wizard.period_ids, ["ilha", "pequena"] as Array[String], "os cartões seguem do menor ao maior")
		eq(wizard.selected_period, case[1], "o escolhido ao abrir")
		wizard.free()


func test_my_worlds_hides_the_world_the_api_made_on_its_own_until_the_player_enters_it() -> void:
	var automatic := MenuTest.world_item("auto", "Isquarast · 18/12/2026", true, "automatic")
	var prefs := GameSettings.new()
	eq(SavedWorldsMenu.is_listed(automatic, prefs), false, "jogo novo: o mundo que a API criou não aparece")
	eq(SavedWorldsMenu.is_listed(MenuTest.world_item("mine", "Vale", false), prefs), true, "o do jogador aparece")
	prefs.played_worlds = PackedStringArray(["auto"])
	eq(SavedWorldsMenu.is_listed(automatic, prefs), true, "depois de entrar nele, aparece")

	var screen := SavedWorldsMenu.new()
	screen.api = ApiClient.new(_transport([automatic, MenuTest.world_item("mine", "Vale", false)]))
	screen.api.validate_shapes = false
	screen.settings = GameSettings.new()
	tree.root.add_child(screen)
	await screen.refresh_worlds()
	eq(screen.rows.get_child_count(), 1, "Meus mundos lista só o Vale")
	screen.free()


## Auditoria da #539: o volume dizia a porcentagem e os efeitos não; os dois dizem e acompanham o controle.
func test_both_volume_sliders_say_their_percentage() -> void:
	DirAccess.remove_absolute(ProjectSettings.globalize_path(SETTINGS_PATH))
	var settings = GameSettings.load_from(SETTINGS_PATH)
	var screen = load("res://Scenes/menu/options_screen.gd").new()
	screen.settings = settings
	tree.root.add_child(screen)
	screen.sfx_slider.value = 35
	var sfx_label = screen.get("sfx_label")
	check(sfx_label != null and sfx_label.text == "35%", "efeitos com a porcentagem à vista")
	eq(screen.volume_label.text, "%d%%" % int(round(settings.volume * 100)), "volume segue com a dele")
	screen.free()
	settings.sfx_volume = 1.0
	settings.volume = 0.8
	settings.apply(tree)
	DirAccess.remove_absolute(ProjectSettings.globalize_path(SETTINGS_PATH))
