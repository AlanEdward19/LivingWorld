extends "res://tests/test_base.gd"
## #298 no cliente: a despensa, as compras e as idas. O freezer tem modelo; a geladeira e o freezer apagam quando a luz é cortada ou quebram (etiqueta do
## conserto); "Sair ▸" na roda de dentro de casa leva às idas do motor (o mercado com a lista do jogador, o posto direto) e a recusa diz o motivo do motor;
## fora do mapa o cartão e a cena dizem onde o corpo foi e quando volta; o painel O mostra a despensa e os avisos da casa (os de outro morador também).

const PlayerHud := preload("res://Scenes/player_hud.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const CareerPanel := preload("res://Scenes/career_panel.gd")
const HomeFoodMarks := preload("res://Scenes/render/home_food_marks.gd")
const FurnitureModels := preload("res://Scenes/render/furniture_models.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const Grid := preload("res://Scenes/grid.gd")

const ERRANDS := {"kind": "errands", "id": 3, "label": "Sair", "verbs": ["market", "doctor"], "x": 4, "y": 4,
	"resources": [{"resourceId": 1, "quantity": 300, "price": 3}],
	"uses": [{"id": "market", "name": "Ir ao mercado (lista: 18)", "minutes": 0, "need": null, "busy": false, "quantity": 18},
		{"id": "doctor", "name": "Ir ao Posto de saúde (consulta: 50)", "minutes": 0, "need": null, "busy": false}]}
const SOFA := {"kind": "object", "id": 6, "label": "Sofá", "verbs": ["use:relax"], "x": 4, "y": 4, "resources": [],
	"uses": [{"id": "relax", "name": "Sentar e relaxar", "minutes": 20, "need": "fun", "busy": false}]}


func _descriptors(file_name: String) -> Dictionary:
	var file := FileAccess.open("res://../../scenarios/catalog/%s.json" % file_name, FileAccess.READ)
	var out := {}
	for descriptor in JSON.parse_string(file.get_as_text()).Objects:
		out[String(descriptor.id)] = descriptor
	return out


func _kitchen(pieces: Array) -> Node3D:
	var cells: Array = []
	var room: Array = []
	for y in 6:
		for x in 8:
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
			room.append({"x": x, "y": y})
	var catalog: Array = []
	var furniture: Array = []
	for piece in pieces:
		catalog.append(piece[0])
		furniture.append({"id": piece[0].id, "variation": 0, "floor": 0, "cell": {"x": piece[1].x, "y": piece[1].y}, "facing": 0})
	var view := InteriorView.new()
	view.catalog = AssetCatalog.load_default()
	tree.root.add_child(view)
	view.show_interior({"building": 9, "floors": 1, "layout": [{"level": 0, "cells": cells, "walls": [], "doors": []}],
		"rooms": [{"rooms": [{"kind": "cozinha", "cells": room}], "walls": [], "doors": []}], "occupants": [],
		"objects": {"format": 1, "catalog": catalog, "furniture": furniture}}, Vector2i(10, 10), ActionLabels.new(), 3)
	return view


func _hud(replies: Dictionary = {}) -> Array:
	var transport := FakeTransport.new()
	transport.on("POST /players/7/incarnate", {"status": 200, "body": {"npcId": 7, "playerId": "p-1"}})
	for route in replies:
		transport.on(route, replies[route])
	var hud := PlayerHud.new()
	hud.api = ApiClient.new(transport)
	hud.labels = ActionLabels.new()
	hud.player_id = "p-1"
	hud.frame = PlayerFrame.new()
	tree.root.add_child(hud)
	tree.root.add_child(hud.frame)
	await hud.incarnate(7, "Marina")
	hud.set_rpg(true)
	return [hud, transport]


func _free(made: Array) -> void:
	made[0].frame.queue_free()
	made[0].queue_free()


func test_the_freezer_from_the_catalog_is_a_chest_with_lid_handle_and_grille_against_the_wall() -> void:
	var freezer: Dictionary = _descriptors("home-life").freezer
	check(FurnitureModels.supports(freezer), "o gerador do freezer existe")
	var node: Node3D = FurnitureModels.build(freezer, 0)
	var parts := node.find_children("*", "MeshInstance3D", true, false).size()
	check(parts >= 12, "baú com tampa, puxador, dobradiças, grade e termostato (%d partes)" % parts)
	var box := FurnitureModels.node_bounds(node)
	var size: Array = freezer.model.sizeM
	check(absf(box.size.y * Grid.cell_meters - float(size[2])) < 0.03, "a altura do dado (%.2f m)" % (box.size.y * Grid.cell_meters))
	check(box.size.x * Grid.cell_meters < 1.0 and box.size.x * Grid.cell_meters > float(size[0]) - 0.02, "a largura do dado, deitado (horizontal)")
	node.free()


func test_a_broken_fridge_or_freezer_goes_dark_with_the_repair_tag_and_the_cut_light_darkens_both() -> void:
	var home := _descriptors("home-life")
	var view := _kitchen([[home.fridge, Vector2i(1, 1)], [home.freezer, Vector2i(3, 1)], [home.sink, Vector2i(5, 1)]])
	var working := {"items": [{"resource": 1, "name": "comida fresca", "units": 20, "fresh": 20, "passing": 0, "spoiled": 0, "frozen": 8}],
		"account": {"storage": "fridge", "freezer": true, "broken": []}}
	view.set_food(working, [], 10.0 * 3600000.0)
	var marks: Dictionary = view.food_marks()
	check(marks.get("led_on", false) and marks.get("freezer_led_on", false), "com luz e inteiros: os dois LEDs acesos")
	var broken_freezer := working.duplicate(true)
	broken_freezer.account.broken = ["freezer"]
	view.set_food(broken_freezer, [], 11.0 * 3600000.0)
	marks = view.food_marks()
	check(marks.get("led_on", false), "a geladeira segue gelando")
	eq(marks.get("freezer_led_on"), false, "o freezer quebrado apaga")
	check(marks.get("freezer_puddle", false) and marks.get("freezer_tag", false), "e degela, com a etiqueta do conserto")
	check(not marks.get("tag", false), "a geladeira sem etiqueta")
	var cut := {"items": working.items, "account": {"storage": "room", "freezer": false, "broken": []}}
	view.set_food(cut, [], 12.0 * 3600000.0)
	marks = view.food_marks()
	check(not marks.get("led_on", true) and not marks.get("freezer_led_on", true), "a luz cortada apaga as duas")
	check(not marks.get("freezer_tag", true), "sem conserto: sem etiqueta")
	view.free()


func test_the_food_state_tells_broken_from_cut_and_an_old_engine_freezer_follows_the_fridge() -> void:
	var state := HomeFoodMarks.state_of({"items": [], "account": {"storage": "room", "broken": ["fridge"], "freezer": true}}, [], 1.0)
	eq([state.fridge_off, state.fridge_broken, state.freezer_off], [true, true, false], "a geladeira quebrada; o freezer da casa gela")
	var old := HomeFoodMarks.state_of({"items": [], "account": {"storage": "room"}}, [], 1.0)
	eq([old.fridge_off, old.freezer_off, old.freezer_broken], [true, true, false], "sem os campos novos: o freezer segue a geladeira")


func test_leave_is_one_line_last_in_the_wheel_and_never_the_e_under_the_feet() -> void:
	var entries := PlayerHud.menu_entries([ERRANDS, SOFA])
	eq(entries.size(), 2, "o sofá e a saída")
	eq(entries.back().text, "Sair ▸", "a ordem Sair do motor, por último")
	eq(entries.back().verb, "errands_menu", "abre as idas")
	var first := PlayerFrame.game_entries(entries, [ERRANDS, SOFA], Vector2(4.5, 4.5), Vector2(1, 0))
	check(String(first[0].kind) != "errands", "parado em casa, o E não manda o corpo sair")


func test_the_errands_and_the_market_list_come_from_what_the_engine_says_the_house_lacks_and_the_store_has() -> void:
	var leave: Dictionary = PlayerHud.menu_entries([ERRANDS]).back()
	var errands := PlayerHud.errand_entries(leave)
	eq(errands.map(func(e): return e.text), ["Ir ao mercado (lista: 18) ▸", "Ir ao Posto de saúde (consulta: 50)", "◂ Voltar"], "o texto do dado")
	eq(errands[1].verb, "doctor", "o posto vai direto")
	var market := PlayerHud.market_entries(errands[0], 40)
	var texts: Array = market.map(func(e): return e.text)
	check("Lista da casa: 18 un. · 54 moedas (a carteira paga 13)" in texts, "a lista da casa, o preço do balcão e o que a carteira paga (%s)" % str(texts))
	check("Comprar 6 un. · 18 moedas" in texts and "Comprar 9 un. · 27 moedas" in texts, "a metade e as quantidades prontas")
	eq(market.filter(func(e): return e.verb == "market").map(func(e): return e.quantity), [6, 9, 12, 18, 24], "da menor à maior")
	eq(market.back().verb, "errands_back", "volta às idas")
	var empty := PlayerHud.market_entries(errands[0].merged({"shelf": {"resourceId": 1, "quantity": 0, "price": 3}}, true), 40)
	check(empty[0].get("disabled", false) and String(empty[0].reason).contains("sem comida"), "o mercado vazio: a linha esmaecida diz por quê")
	var short := PlayerHud.market_entries(errands[0].merged({"shelf": {"resourceId": 1, "quantity": 4, "price": 3}, "list": 0}, true), 40)
	eq(short.filter(func(e): return e.verb == "market").map(func(e): return e.quantity), [4], "o mercado com pouco: leva o que há")


func test_ordering_the_market_sends_the_list_and_the_refusal_shows_the_engine_reason() -> void:
	var made: Array = await _hud({"POST /players/p-1/interact": {"status": 409, "body": {"error": "conflict: mercado: o mercado está fechado na chegada"}}})
	var hud = made[0]
	var transport = made[1]
	var held: Array = []
	hud.held_warning.connect(func(text): held.append(text))
	await hud.interact({"text": "Comprar 12 un.", "kind": "errands", "id": 3, "verb": "market", "resource": -1, "quantity": 12})
	var sent: String = str(transport.bodies.get("POST /players/p-1/interact", []).back())
	check(sent.contains("\"quantity\":12") or sent.contains("\"quantity\": 12"), "a lista do jogador vai como quantity (%s)" % sent)
	check(sent.contains("market") and sent.contains("errands"), "o verbo e o tipo do motor")
	eq(held, ["Não deu para ir ao mercado: o mercado está fechado na chegada."], "o motivo do motor, legível")
	eq(PlayerHud.errand_refusal("doctor", "conflict: posto: a consulta custa 50"), "Não deu para ir ao posto de saúde: a consulta custa 50.", "o posto também")
	_free(made)


## #420: o desejo da gestante vira uma ida do "Sair ▸" com o texto do motor; vai direto (sem a lista) e a recusa fala do mercado.
func test_the_craving_errand_goes_straight_to_the_market_and_its_refusal_names_the_market() -> void:
	var leave: Dictionary = PlayerHud.menu_entries([ERRANDS]).back()
	var craving := leave.merged({"uses": leave.uses + [{"id": "craving", "name": "Comprar sorvete para Marina (desejo)"}]}, true)
	var errands := PlayerHud.errand_entries(craving)
	var line: Dictionary = errands.filter(func(e): return e.verb == "craving")[0]
	eq(line.text, "Comprar sorvete para Marina (desejo)", "o texto do motor, sem a seta da lista")
	eq(line.kind, "errands", "a ida vai ao motor como as outras")
	eq(PlayerHud.errand_refusal("craving", "conflict: mercado: o mercado está fechado na chegada"), "Não deu para ir ao mercado: o mercado está fechado na chegada.", "o desejo é ida ao mercado")


## #349: a feira, a outra loja e comer fora são idas do "Sair ▸" com o texto do motor, vão direto, e a recusa, o cartão e a conta da casa falam delas.
func test_the_fair_the_other_store_and_eating_out_are_errands_with_the_engine_text() -> void:
	var leave: Dictionary = PlayerHud.menu_entries([ERRANDS]).back()
	var more := leave.merged({"uses": leave.uses + [{"id": "store:7", "name": "Comprar · Feira (2 a unidade, 2 min a pé, lista: 9)", "quantity": 9}, {"id": "eatout:8", "name": "Comer fora · Lanchonete (9 moedas, 7 min a pé)"}]}, true)
	var errands := PlayerHud.errand_entries(more)
	eq(errands.map(func(e): return e.verb), ["market_menu", "doctor", "store:7", "eatout:8", "errands_root"], "as idas novas vão direto ao motor")
	eq(errands[2].text, "Comprar · Feira (2 a unidade, 2 min a pé, lista: 9)", "o texto do motor")
	for line in errands.slice(0, 4): # na captura a roda dizia "50) · Ir ao Posto de saúde (consulta"
		eq(PlayerFrame.prompt_text(line.text), line.text, "a nota entre parênteses não vira o alvo na roda")
	eq(PlayerFrame.prompt_text("Caio: Conversar"), "Conversar · Caio", "o alvo do motor segue depois do verbo")
	check(not errands[2].has("quantity"), "sem quantidade: o motor usa a lista da casa")
	eq(PlayerHud.errand_refusal("store:7", "conflict: compras: a despensa está cheia"), "Não deu para ir às compras: a despensa está cheia.", "a recusa da loja")
	eq(PlayerHud.errand_refusal("eatout:8", "conflict: fora: a refeição custa 9"), "Não deu para comer fora: a refeição custa 9.", "a recusa da refeição")
	eq(PlayerHud.errand_message("Marina", {"kind": "fair", "place": "Feira", "backText": "08:10"}), "Marina foi à feira — volta às 08:10", "a feira")
	eq(PlayerHud.errand_message("Marina", {"kind": "stall", "place": "Feira", "backText": "13:01"}), "Marina foi vender na feira — volta às 13:01", "quem vende nela (#1027)")
	eq(PlayerHud.errand_message("Marina", {"kind": "meal", "place": "Lanchonete", "backText": "19:10"}), "Marina foi comer fora (lanchonete) — volta às 19:10", "o lugar de comer pelo nome do dado")
	eq(CareerPanel.errand_place({"kind": "store", "place": "Supermercado"}), "Nas compras (supermercado)", "o cartão da outra loja")
	eq(CareerPanel.outside_line({"mealsOut": 1, "mealsOutCoins": 18, "lunchesBought": 1, "lunchboxes": 20, "fairRuns": 1}), "Fora de casa: 2 refeições por 18 moedas · 20 marmitas · 1 ida à feira", "a conta da casa")
	eq(CareerPanel.outside_line({"bigRuns": 2}), "", "sem nada disso, sem linha")


func test_away_on_an_errand_hides_the_figure_shows_where_and_when_and_skips_to_the_return() -> void:
	var hud := PlayerHud.new()
	hud.npc_id = 7
	hud.npc_name = "Marina"
	var hidden: Array = []
	var scene: Array = []
	hud.body_away.connect(func(away: bool, id: int): hidden.append([away, id]))
	hud.both_away_changed.connect(func(on: bool, text: String): scene.append([on, text]))
	hud._note_career({"notices": []})
	var errand := {"kind": "market", "backMs": 5000, "backText": "10:40"}
	hud._note_career({"notices": [], "errand": errand})
	eq(hidden, [[true, 7]], "no mercado: a figura some do mapa")
	eq(scene.back(), [true, "Marina foi ao mercado — volta às 10:40"], "sozinha em casa: a cena diz onde e quando volta")
	eq(CareerPanel.card_lines({"errand": errand}), ["No mercado · volta às 10:40"] as Array[String], "o cartão também")
	eq(PlayerHud.errand_message("Marina", {"kind": "doctor", "place": "Posto de saúde", "backText": "15:10"}), "Marina foi ao posto de saúde — volta às 15:10", "o posto pelo nome do dado")
	hud._note_career({"notices": []})
	eq(hidden.back(), [false, 7], "voltou: a figura volta")
	eq(scene.back()[0], false, "e a cena some")
	var frame := PlayerFrame.new()
	frame.set_speed({"canSkip": true, "speed": 1})
	frame.set_career({"notices": [], "bills": [], "listings": [], "errand": errand})
	check(frame.skip_button.visible and frame.skip_button.text == "Pular para a volta", "sozinha no mundo: pular até a volta")
	frame.free()
	hud.free()


func test_with_someone_home_the_errand_hands_the_camera_to_them_and_their_view_shows_who_is_out() -> void:
	var hud := PlayerHud.new()
	hud.npc_id = 7
	hud.npc_name = "Marina"
	hud.housemates = [{"id": 8, "name": "Rafael"}]
	var scene: Array = []
	hud.both_away_changed.connect(func(on: bool, text: String): scene.append([on, text]))
	check(hud._someone_home([]), "o Rafael está em casa")
	hud._note_both_away(true, {}, [], {"kind": "market", "backMs": 5000, "backText": "10:40"})
	eq(scene.size(), 0, "com alguém em casa não há cena: a troca leva a câmera a ele")
	check(not hud._someone_home([{"id": 8, "name": "Rafael", "away": true, "returnMs": 9000, "returnText": "17:40"}]), "ele no trabalho: ninguém em casa")
	hud._note_both_away(true, {}, [{"id": 8, "name": "Rafael", "away": true, "returnMs": 9000, "returnText": "17:40"}], {"kind": "market", "backMs": 5000, "backText": "10:40"})
	eq(scene.back(), [true, "Os dois estão fora — Marina volta às 10:40"], "os dois fora: volta primeiro quem está no mercado")
	hud.free()


func test_the_o_panel_shows_the_pantry_the_trips_and_the_house_notices_of_everyone_newest_first() -> void:
	var view := {"notices": [
		{"id": 2, "kind": "pension", "text": "Aposentadoria: 150 entraram na carteira."},
		{"id": 5, "kind": "bill-issued", "text": "Conta de Luz: 14, vence amanhã 08:00."},
		{"id": 6, "kind": "paid", "text": "+72 salário"}],
		"house": [{"id": 3, "kind": "plan", "text": "Rafael saiu para a compra da semana no mercado."},
			{"id": 4, "kind": "food-broke", "text": "Rafael: Geladeira quebrou. O técnico vem consertar (60 moedas)."},
			{"id": 7, "kind": "plan", "text": "A entrega do mercado chegou: Rafael guardou as compras."}],
		"mates": [{"id": 8, "name": "Rafael", "away": true, "returnMs": 9000, "returnText": "10:40"}],
		"food": {"items": [{"resource": 1, "name": "comida fresca", "units": 22, "fresh": 22, "passing": 0, "spoiled": 0, "frozen": 9},
			{"resource": 3, "name": "refeição", "units": 2, "fresh": 2, "passing": 0, "spoiled": 0}],
			"account": {"storage": "room", "bigRuns": 2, "topUps": 1, "bought": 64, "boughtCoins": 192, "freezer": true, "broken": ["fridge"], "shopperOut": 8}}}
	var notes := CareerPanel.home_lines(view)
	eq(notes[0], "A entrega do mercado chegou: Rafael guardou as compras.", "o mais novo primeiro, de quem for da casa")
	check(not "+72 salário" in notes, "só os avisos da casa")
	check("Aposentadoria: 150 entraram na carteira." in notes and "Conta de Luz: 14, vence amanhã 08:00." in notes, "aposentadoria e a conta de luz")
	var pantry := CareerPanel.pantry_lines(view)
	eq(pantry[0], "Despensa: comida fresca 22 (9 no freezer), refeição 2", "o que há e o que está no freezer (#534: o nome e quanto)")
	eq(pantry[1], "Compras: 2 da semana, 1 rápida · 64 un. por 192 moedas", "as idas e o custo (#534: 1 rápida, no singular)")
	check("⚠ A geladeira quebrou: o técnico vem consertar" in pantry, "a geladeira quebrada")
	check("Rafael está no mercado" in pantry, "quem está no mercado agora")
	var panel := CareerPanel.new()
	panel.set_career(view)
	var shown: Array = panel.home.find_children("*", "Label", true, false).map(func(c): return c.text)
	check("Casa e compras" in shown and "Rafael saiu para a compra da semana no mercado." in shown, "o painel O mostra o bloco da casa")
	panel.free()


func test_the_o_panel_shows_the_diet_the_engine_reports_and_warns_when_it_is_poor() -> void:
	var food := {"items": [], "account": {"storage": "fridge"}}
	check(CareerPanel.pantry_lines({"food": food}).filter(func(l): return String(l).contains("Dieta")).is_empty(), "sem a dieta no motor, nada")
	food["diet"] = {"quality": 82, "poor": false}
	check("Dieta: variada (82%)" in CareerPanel.pantry_lines({"food": food}), "a dieta boa")
	food["diet"] = {"quality": 61, "poor": false}
	check("Dieta: razoável (61%)" in CareerPanel.pantry_lines({"food": food}), "a dieta razoável")
	food["diet"] = {"quality": 38, "poor": true}
	check("⚠ Dieta pobre (38%): menos energia, a saúde cai devagar" in CareerPanel.pantry_lines({"food": food}), "a dieta pobre avisa o que custa ao corpo")


func test_a_housemate_notice_warns_once_in_the_order_of_the_engine() -> void:
	var hud := PlayerHud.new()
	var said: Array = []
	hud.warning.connect(func(text): said.append(text))
	hud._note_career({"notices": [{"id": 3, "kind": "paid", "text": "+72 salário"}]})
	hud._note_career({"notices": [{"id": 3, "kind": "paid", "text": "+72 salário"}],
		"house": [{"id": 4, "kind": "plan", "text": "Rafael voltou do mercado com 18 de comida (54 moedas) e guardou as compras."}]})
	eq(said, ["Rafael voltou do mercado com 18 de comida (54 moedas) e guardou as compras."], "o aviso da casa aparece a quem joga")
	hud._note_career({"notices": [{"id": 5, "kind": "pension", "text": "Aposentadoria: 150 entraram na carteira."}],
		"house": [{"id": 4, "kind": "plan", "text": "Rafael voltou do mercado com 18 de comida (54 moedas) e guardou as compras."}]})
	eq(said.size(), 2, "sem repetir o da casa; o novo da pessoa aparece")
	hud.free()


func test_the_neighbor_asking_for_a_loan_comes_as_two_lines_with_the_text_of_the_data() -> void:
	# #360: quem está no aperto liga para o corpo do jogador: emprestar ou não, com as frases do dado; o verbo e o id (quem pediu) são os do motor
	var loan := {"kind": "loan", "id": 6, "label": "Dona Lúcia", "verbs": ["lend", "refuse"], "x": 9, "y": 11, "resources": [],
		"uses": [{"id": "lend", "name": "Emprestar 30 moedas a Dona Lúcia", "minutes": 0, "busy": false}, {"id": "refuse", "name": "Não emprestar a Dona Lúcia", "minutes": 0, "busy": false}]}
	var entries := PlayerHud.menu_entries([loan])
	eq(entries.map(func(e): return String(e.text)), ["Emprestar 30 moedas a Dona Lúcia", "Não emprestar a Dona Lúcia"], "o texto do dado vale")
	eq([String(entries[0].kind), int(entries[0].id), String(entries[0].verb)], ["loan", 6, "lend"], "a resposta vai ao motor com o verbo e quem pediu")
	eq(String(entries[1].verb), "refuse", "recusar também é um verbo do motor")
