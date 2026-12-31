extends "res://tests/test_base.gd"
## #1435: o menu tem duas entradas: Mundo livre e Modo carreira. Quem decide onde cada período entra é o servidor (`card.menu`); um período
## escondido some do menu mas continua abrindo pelo id (mundos salvos e roteiros de captura).

const CareerScreen := preload("res://Scenes/menu/career_screen.gd")
const PeriodArt := preload("res://Scenes/menu/period_art.gd")
const Wizard := preload("res://Scenes/menu/new_world_wizard.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const WizardTest := preload("res://tests/test_menu_wizard_539.gd")

const LIST := [
	{"periodId": "livre", "source": "Livre", "width": 20, "height": 20, "card": {"name": "Aldeia", "era": "Campo", "description": "Um lugar.", "initialPopulation": 30}},
	{"periodId": "vida", "source": "Vida", "width": 40, "height": 20, "card": {"name": "Ana, a pescadora", "era": "Dias de hoje", "description": "Você é Ana.",
		"initialPopulation": 12, "startingTechnology": "Barco", "menu": "career"}},
	{"periodId": "outra", "source": "Outra", "width": 40, "height": 20, "card": {"name": "Rui, o ferreiro", "initialPopulation": 9, "menu": "career"}},
	{"periodId": "velho", "source": "Velho", "width": 9, "height": 9, "card": {"name": "Antigo", "initialPopulation": 2, "quickStart": true, "menu": "hidden"}}]


func _transport(worlds: Array = []) -> RefCounted:
	var transport := FakeTransport.new()
	for period in LIST:
		transport.on("GET /periods/%s/catalog" % period.periodId, {"status": 200, "body": {"professionIds": [1], "professionNames": {"1": "Morador"}}})
		transport.on("GET /periods/%s" % period.periodId, {"status": 200, "body": {}, "text": WizardTest.village_definition(period.periodId)})
	transport.on("GET /periods", {"status": 200, "body": LIST})
	transport.on("GET /worlds", {"status": 200, "body": worlds})
	return transport


func _screen(worlds: Array = []) -> Control:
	var screen := CareerScreen.new()
	screen.api = ApiClient.new(_transport(worlds))
	screen.api.validate_shapes = false
	screen.saved_of = func(list: Array, id: String) -> Dictionary:
		for world in list:
			if String(world.periodId) == id:
				return world
		return {}
	tree.root.add_child(screen)
	await screen.open()
	return screen


func test_each_period_goes_where_the_server_says() -> void:
	eq(LIST.filter(PeriodArt.is_free).map(func(p): return p.periodId), ["livre"], "sem lugar declarado: Mundo livre")
	eq(LIST.filter(PeriodArt.is_career).map(func(p): return p.periodId), ["vida", "outra"], "as vidas prontas; o escondido não, nem sendo de início rápido")
	check(PeriodArt.is_career({"card": {"quickStart": true}}), "o servidor que ainda não diz o lugar: início rápido é carreira")


func test_the_cards_say_who_you_are_and_the_data_apart() -> void:
	var screen: Control = await _screen()
	eq(screen.cards.get_child_count(), 2, "um cartão por vida")
	var shown := Kit.all_text(screen.cards.get_child(0))
	check("Ana, a pescadora" in shown and "Você é Ana." in shown, shown)
	check("12 pessoas · mapa de 60 m × 30 m · Dias de hoje" in shown, "pessoas, mapa e época como dado: " + shown)
	eq(screen.info.text, "Começa com: Barco", "e o que há no lugar escolhido")
	screen.free()


func test_playing_starts_fresh_or_resumes_the_saved_world() -> void:
	var screen: Control = await _screen([{"worldId": "w", "name": "Ana, a pescadora", "periodId": "vida", "origin": "player", "year": 2}])
	var asked: Array = []
	screen.play_pressed.connect(func(id: String, fresh: bool): asked.append([id, fresh]))
	check(screen.fresh_button.visible, "há um salvo: dá para começar outro")
	check("Você já tem este mundo salvo" in screen.info.text, screen.info.text)
	screen.play_button.pressed.emit()
	screen.fresh_button.pressed.emit()

	screen.select("outra")
	check(not screen.fresh_button.visible, "sem salvo, só Jogar")
	eq(screen.play_button.text, "Jogar ▶")
	screen.play_button.pressed.emit()
	eq(asked, [["vida", false], ["vida", true], ["outra", false]], "o que o menu recebe")

	screen.set_busy(true)
	screen.play_button.pressed.emit()
	eq(asked.size(), 3, "com um pedido a caminho, outro clique não vale")
	screen.free()


func test_the_first_press_chooses_and_the_second_plays() -> void:
	var screen: Control = await _screen()
	var asked: Array = []
	screen.play_pressed.connect(func(id: String, _fresh: bool): asked.append(id))
	screen.pick("outra")
	eq(asked, [], "o primeiro aperto só escolhe")
	screen.pick("outra")
	eq(asked, ["outra"], "o segundo joga")
	screen.free()


func test_a_hidden_period_is_not_offered_but_still_opens_by_its_id() -> void:
	var wizard := Wizard.new()
	wizard.api = ApiClient.new(_transport())
	wizard.api.validate_shapes = false
	tree.root.add_child(wizard)
	await wizard.open()
	eq(wizard.period_ids, ["livre"] as Array[String], "o assistente só oferece os do Mundo livre")
	await wizard.select_period("velho")
	eq(wizard.selected_period, "velho", "quem pede pelo id (roteiro, mundo antigo) ainda o abre")
	check(wizard.draft != "", "com o cenário dele")
	wizard.free()
