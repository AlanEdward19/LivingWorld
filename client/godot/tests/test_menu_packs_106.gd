extends "res://tests/test_base.gd"
## #106: escolher pacotes de dado no Novo mundo: a fileira só existe se o servidor os tem, o exigido vem junto e antes, o pedido de prévia e
## de criação leva os ids, a recusa do servidor aparece, e sem pacote o pedido é o de sempre.

const Wizard := preload("res://Scenes/menu/new_world_wizard.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const MenuTest := preload("res://tests/test_main_menu.gd")
const Menu539 := preload("res://tests/test_menu_wizard_539.gd")


func _pack(id: String, requires: Array = [], error: Variant = null, more := {}) -> Dictionary:
	return {"id": id, "version": 1, "name": id.capitalize(), "description": "Traz %s." % id, "builtIn": false, "requires": requires, "replaces": [],
		"blocks": ["Presentation"], "error": error}.merged(more, true)


func _wizard(packs: Variant) -> Control:
	var transport := FakeTransport.new()
	transport.on("GET /worlds/create/jobs/", MenuTest.job_route())
	transport.on("GET /packs", packs)
	transport.on("GET /periods/medieval/catalog", {"status": 200, "body": {"professionIds": [1], "professionNames": {"1": "Fazendeiro"}}})
	transport.on("GET /periods/medieval", {"status": 200, "body": {}, "text": Menu539.village_definition()})
	transport.on("GET /periods", {"status": 200, "body": [{"periodId": "medieval", "source": "Vila", "width": 52, "height": 52, "card": MenuTest.CARD}]})
	transport.on("POST /worlds/preview", {"status": 200, "body": {"width": 52, "height": 52, "cells": [], "settlements": []}})
	transport.on("POST /worlds/create/async", {"status": 202, "body": {"jobId": "j", "statusUrl": "/worlds/create/jobs/j", "stages": []}})
	var wizard := Wizard.new()
	wizard.api = ApiClient.new(transport)
	wizard.api.validate_shapes = false
	wizard.poll_seconds = 0.0
	tree.root.add_child(wizard)
	await wizard.open()
	return wizard


func _sent(wizard: Control, route: String) -> Dictionary:
	return wizard.api.transport.bodies["POST " + route].back()


func test_the_chosen_pack_goes_with_what_it_requires_first_to_the_preview_and_the_creation() -> void:
	var wizard: Control = await _wizard({"status": 200, "body": [_pack("farol", ["mares"]), _pack("mares"), _pack("vento")]})
	var picker = wizard.pack_picker
	check(picker.visible, "o servidor tem pacotes: a fileira aparece")
	eq(picker.note.text, picker.HINT, "nada escolhido: a frase que explica")

	picker.boxes["farol"].button_pressed = true
	eq(picker.ids(), ["mares", "farol"] as Array[String], "o exigido entrou junto, antes")
	check(picker.boxes["mares"].button_pressed, "e aparece marcado")
	check("Traz farol." in picker.note.text, "a descrição do escolhido fica à vista")

	await wizard.go_to(wizard.SUMMARY_STEP)
	eq(_sent(wizard, "/worlds/preview").get("packIds"), ["mares", "farol"], "a prévia já leva os pacotes")
	check("Pacotes: Mares, Farol" in wizard.summary_label.text, "o resumo diz quais")
	await wizard.create()
	eq(_sent(wizard, "/worlds/create/async").get("packIds"), ["mares", "farol"], "a criação também")

	picker.boxes["mares"].button_pressed = false
	eq(picker.ids(), [] as Array[String], "soltar o exigido solta quem depende dele")
	wizard.free()


func test_without_packs_the_request_and_the_screen_are_the_old_ones() -> void:
	for answer in [{"status": 200, "body": []}, {"status": 404, "body": null}]:
		var wizard: Control = await _wizard(answer)
		check(not wizard.pack_picker.visible, "sem pacotes a fileira não aparece")
		await wizard.go_to(wizard.SUMMARY_STEP)
		check(not "Pacotes" in wizard.summary_label.text, "nem o resumo fala deles")
		await wizard.create()
		check(not _sent(wizard, "/worlds/create/async").has("packIds"), "o pedido é o de sempre")
		wizard.free()


func test_a_broken_pack_is_shown_off_with_its_reason_and_a_refusal_reaches_the_player() -> void:
	var wizard: Control = await _wizard({"status": 200, "body": [_pack("bom"), _pack("ruim", [], "pacote 'ruim': JSON inválido")]})
	var picker = wizard.pack_picker
	check(picker.boxes["ruim"].disabled, "o pacote com erro não dá para escolher")
	picker.toggle("ruim", true)
	eq(picker.ids(), [] as Array[String], "nem por fora")
	check("pacote 'ruim': JSON inválido" in picker.note.text, "e o motivo está à vista")

	picker.toggle("bom", true)
	wizard.api.transport.on("POST /worlds/preview", {"status": 400, "body": "pacote 'bom': blocks.Objects[0].id: 'mesa' já existe"})
	await wizard.go_to(wizard.MAP_STEP)
	check("pacote 'bom': blocks.Objects[0].id" in wizard.preview_note.text, "a recusa do servidor aparece no passo da planta")
	wizard.free()


func test_many_packs_never_push_the_footer_off_the_screen() -> void:
	var many: Array = []
	for i in 40:
		many.append(_pack("pacote-de-nome-comprido-%d" % i, [], "x ".repeat(900) if i % 9 == 0 else null))
	var wizard: Control = await _wizard({"status": 200, "body": many})
	for i in range(1, 9):
		wizard.pack_picker.toggle("pacote-de-nome-comprido-%d" % i, true)
	for _i in 4:
		await tree.process_frame
	var height: float = wizard.pack_picker.size.y
	check(height < 190.0, "a fileira e o texto cabem em %.0f px" % height)
	check(height > 60.0, "e continuam à vista")
	wizard.free()


func test_quick_start_never_takes_the_packs_of_the_wizard() -> void:
	var wizard: Control = await _wizard({"status": 200, "body": [_pack("farol")]})
	wizard.pack_picker.toggle("farol", true)
	await wizard.quick_create("medieval", "Rápido")
	check(not _sent(wizard, "/worlds/create/async").has("packIds"), "o início rápido é o período como ele é")
	wizard.free()


## A cópia do exemplo na pasta do jogador (ou um servidor que repete o id): o aviso aparece e o pacote do jogo segue valendo.
## #812: um lugar que já traz pacotes: começam marcados, à vista, na ordem dele; dá para tirar todos e pôr outros.
func _wizard_with_period_packs(ids: Array, server: Array, quick := false) -> Control:
	var wizard: Control = await _wizard({"status": 200, "body": server})
	var definition: String = Menu539.village_definition("ilha").replace('"periodDefinition":{', '"periodDefinition":{"Packs": %s,' % JSON.stringify(ids))
	check('"Packs"' in definition, "o cenário de teste pede pacotes")
	var card: Dictionary = MenuTest.CARD.duplicate()
	card.merge({"quickStart": quick, "packs": ids.map(func(id): return {"id": id, "name": String(id).capitalize()})}, true)
	wizard.api.transport.routes.erase("GET /periods") # a rota curta tem de ficar por último
	wizard.api.transport.on("GET /periods/ilha/catalog", {"status": 200, "body": {"professionIds": [1], "professionNames": {"1": "Fazendeiro"}}})
	wizard.api.transport.on("GET /periods/ilha", {"status": 200, "body": {}, "text": definition})
	wizard.api.transport.on("GET /periods", {"status": 200, "body": [
		{"periodId": "medieval", "source": "Vila", "width": 52, "height": 52, "card": MenuTest.CARD},
		{"periodId": "ilha", "source": "Ilha", "width": 52, "height": 52, "card": card}]})
	await wizard.load_periods()
	return wizard


func test_a_place_with_packs_starts_with_them_on_and_the_player_changes_them() -> void:
	var wizard: Control = await _wizard_with_period_packs(["vento", "farol"], [_pack("bruma"), _pack("farol"), _pack("vento")])
	var picker = wizard.pack_picker
	eq(picker.ids(), [] as Array[String], "o primeiro lugar não traz nenhum")
	picker.boxes["bruma"].button_pressed = true

	await wizard.select_period("ilha")
	eq(picker.ids(), ["vento", "farol", "bruma"] as Array[String], "os do lugar, na ordem dele, e o que o jogador já tinha posto")
	check(picker.boxes["vento"].button_pressed and picker.boxes["farol"].button_pressed, "à vista, marcados")
	await wizard.go_to(wizard.SUMMARY_STEP)
	check("Pacotes: Vento, Farol, Bruma" in wizard.summary_label.text, "o resumo diz quais")

	for id in ["vento", "farol", "bruma"]:
		picker.boxes[id].button_pressed = false
	await wizard.create()
	eq(_sent(wizard, "/worlds/create/async").get("packIds"), [], "tirou todos: a lista vazia vai no pedido, senão o servidor usaria os do lugar")

	await wizard.select_period("ilha")
	await wizard.select_period("medieval")
	eq(picker.ids(), [] as Array[String], "outro lugar: os do anterior saem")
	wizard.free()


func test_a_pack_the_server_lacks_stays_in_sight_and_can_be_taken_off() -> void:
	var wizard: Control = await _wizard_with_period_packs(["sumido"], [_pack("farol")])
	await wizard.select_period("ilha")
	var picker = wizard.pack_picker
	eq(picker.ids(), ["sumido"] as Array[String], "o pedido leva o id: a recusa do servidor diz qual falta")
	check("o servidor não o tem pronto" in picker.note.text, "e a tela já avisa")
	picker.boxes["sumido"].button_pressed = false
	eq(picker.ids(), [] as Array[String], "dá para seguir sem ele")
	await wizard.select_period("medieval")
	check(not picker.boxes.has("sumido"), "noutro lugar ele nem aparece")
	wizard.free()


## #1435: o que vem com o jogo não é pergunta; a época é uma escolha só, com a do lugar ao lado.
func test_packs_of_the_game_are_not_asked_and_the_era_is_one_choice() -> void:
	var game := {"builtIn": true}
	var wizard: Control = await _wizard({"status": 200, "body": [_pack("heroi", [], null, game), _pack("dura", [], null, {"builtIn": true, "menu": "era"}),
		_pack("branda", [], null, {"builtIn": true, "menu": "era"})]})
	var picker = wizard.pack_picker
	check(picker.visible and picker.era_row.visible, "há época para escolher")
	check(not picker.shelf.visible and not picker.boxes["heroi"].visible, "o pacote do jogo não aparece")
	eq(picker.era_row.get_children().filter(func(n): return n is Button).map(func(b): return b.text), [MenuTest.CARD.era, "Dura", "Branda"], "a do lugar e as dos pacotes")

	picker.pick_era("dura")
	picker.pick_era("branda")
	eq(picker.ids(), ["branda"] as Array[String], "uma época por vez")
	check("Traz branda." in picker.era_note.text, "a descrição dela fica à vista")
	await wizard.go_to(wizard.SUMMARY_STEP)
	check("Branda" in wizard.summary_label.text and not "Pacotes" in wizard.summary_label.text, "o resumo diz a época, não um pacote: " + wizard.summary_label.text)
	await wizard.create()
	eq(_sent(wizard, "/worlds/create/async").get("packIds"), ["branda"], "e ela vai no pedido")

	picker.pick_era("")
	eq(picker.ids(), [] as Array[String], "a do lugar: nenhum pacote")
	wizard.free()


func test_quick_start_takes_the_packs_of_its_place_and_not_those_of_the_wizard() -> void:
	var wizard: Control = await _wizard_with_period_packs(["vento", "farol"], [_pack("bruma"), _pack("farol"), _pack("vento")], true)
	check(not "ilha" in wizard.period_ids, "a vida pronta mora no Modo carreira, não no Mundo livre")
	wizard.pack_picker.boxes["bruma"].button_pressed = true
	await wizard.quick_create("ilha", "Ilha")
	eq(_sent(wizard, "/worlds/create/async").get("packIds"), ["vento", "farol"], "os do lugar, sem o que ficou marcado no assistente")
	wizard.free()


func test_many_places_scroll_instead_of_widening_the_window() -> void:
	var wizard: Control = await _wizard({"status": 200, "body": []})
	var places: Array = []
	for i in 9:
		places.append({"periodId": "p%d" % i, "source": "Lugar %d" % i, "width": 52, "height": 52, "card": MenuTest.CARD})
	wizard.Pages.fill_periods(wizard, places)
	await tree.process_frame
	await tree.process_frame
	check(wizard._frame.get_combined_minimum_size().x <= 1100.0, "nove lugares cabem na janela (%d px)" % wizard._frame.get_combined_minimum_size().x)
	wizard.free()


func test_a_broken_entry_with_the_same_id_does_not_take_the_place_of_the_good_pack() -> void:
	var wizard: Control = await _wizard({"status": 200, "body": [_pack("farol"), _pack("farol", [], "pacote 'farol': id: 'farol' já é de outro pacote")]})
	var picker = wizard.pack_picker
	check(not picker.boxes["farol"].disabled, "o do jogo continua escolhível")
	picker.boxes["farol"].button_pressed = true
	eq(picker.ids(), ["farol"] as Array[String], "e entra no pedido")
	check("já é de outro pacote" in picker.note.text, "o motivo da cópia fica à vista")
	wizard.free()


func test_leaving_the_map_step_gives_up_on_the_preview() -> void:
	var wizard: Control = await _wizard({"status": 200, "body": [_pack("farol")]})
	var transport = wizard.api.transport
	await wizard.go_to(wizard.MAP_STEP)
	transport.cancelled.clear()
	await wizard.go_to(1)
	eq(transport.cancelled, ["/worlds/preview"], "saiu da tela: ninguém espera mais a prévia")
	wizard.free()


## O transporte de verdade, com um servidor que nunca responde: desistir não prende o quadro, quem esperava é solto e a conexão fecha.
func test_giving_up_on_a_silent_server_is_immediate_and_closes_the_connection() -> void:
	var server := TCPServer.new()
	eq(server.listen(0, "127.0.0.1"), OK, "porta livre")
	var transport := _real_transport(server)
	var got: Array = []
	var ask := func() -> void: got.append(await transport.request("POST", "/worlds/preview", {"a": 1}))
	ask.call()
	var peer := await _heard(server)
	check(peer != null and peer.get_available_bytes() > 0, "o pedido chegou ao servidor")
	transport.cancel("/periods")
	eq(got.size(), 0, "outro caminho não mexe neste")
	var started := Time.get_ticks_msec()
	transport.cancel("/worlds/preview")
	check(Time.get_ticks_msec() - started < 500, "sem esperar o servidor")
	eq(got.size(), 1, "quem esperava foi solto")
	eq(got[0].status, 0, "como uma conexão que caiu")
	eq(transport._droppable.size(), 0, "nada ficou em andamento")
	for i in 60:
		if peer.get_status() != StreamPeerTCP.STATUS_CONNECTED: break
		peer.get_data(peer.get_available_bytes())
		peer.poll()
		await tree.process_frame
	check(peer.get_status() != StreamPeerTCP.STATUS_CONNECTED, "o servidor vê que ninguém mais espera")
	transport.free()
	server.stop()


## A resposta inteira chega, com acento, em pedaços ou com tamanho declarado, e o código de recusa também.
func test_the_droppable_request_reads_what_the_server_answers() -> void:
	var text := JSON.stringify({"error": "pacote 'x': não".repeat(4000)})
	var bytes := text.to_utf8_buffer()
	for chunked in [false, true]:
		var server := TCPServer.new()
		eq(server.listen(0, "127.0.0.1"), OK, "porta livre")
		var transport := _real_transport(server)
		var got: Array = []
		var ask := func() -> void: got.append(await transport.request("POST", "/worlds/preview", {"a": "é"}))
		ask.call()
		var peer := await _heard(server)
		var asked := peer.get_utf8_string(peer.get_available_bytes())
		check(asked.begins_with("POST /worlds/preview HTTP/1.1") and asked.ends_with('{"a":"é"}'), "o pedido foi inteiro: " + asked.right(60))
		var head := "HTTP/1.1 400 Bad Request\r\nContent-Type: application/json\r\n"
		peer.put_data((head + ("Transfer-Encoding: chunked\r\n\r\n" if chunked else "Content-Length: %d\r\n\r\n" % bytes.size())).to_ascii_buffer())
		var at := 0
		while at < bytes.size():
			var piece := bytes.slice(at, at + 4077)
			if chunked: peer.put_data(("%x\r\n" % piece.size()).to_ascii_buffer())
			peer.put_data(piece)
			if chunked: peer.put_data("\r\n".to_ascii_buffer())
			at += 4077
		if chunked: peer.put_data("0\r\n\r\n".to_ascii_buffer())
		var frames := 0
		while got.is_empty() and frames < 300:
			frames += 1
			await tree.process_frame
		eq(got.size(), 1, "a resposta chegou (em pedaços: %s)" % chunked)
		if got.size() == 1:
			eq(got[0].status, 400, "o código da recusa")
			eq(got[0].text, text, "o corpo inteiro")
		transport.free()
		server.stop()


func _real_transport(server: TCPServer) -> Node:
	var transport: Node = preload("res://Contract/http_transport.gd").new()
	transport.base_url = "http://127.0.0.1:%d" % server.get_local_port()
	tree.root.add_child(transport)
	return transport


## Espera o pedido chegar ao servidor de mentira.
func _heard(server: TCPServer) -> StreamPeerTCP:
	var peer: StreamPeerTCP = null
	for i in 300:
		await tree.process_frame
		if peer == null and server.is_connection_available(): peer = server.take_connection()
		if peer != null:
			peer.poll()
			if peer.get_available_bytes() > 0: break
	return peer
