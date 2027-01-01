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
	screen.play_pressed.connect(func(id: String, fresh: bool, _life: String): asked.append([id, fresh]))
	check(screen.fresh_button.visible, "há um salvo: dá para começar outro")
	check("Começa com: Barco\nMundo salvo: " in screen.info.text, screen.info.text)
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
	screen.play_pressed.connect(func(id: String, _fresh: bool, _life: String): asked.append(id))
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


## #1405: o texto do cartão inteiro dentro dele, por maior que seja, nas telas em que se joga.
func test_the_whole_text_of_a_card_fits_in_it() -> void:
	const LONG := "Uma aldeia de lavradores à beira do rio, com ferraria, moinho e feira aos sábados, onde todo mundo sabe da vida de todo mundo e quase ninguém vai embora."
	for size in [Vector2i(1280, 720), Vector2i(1600, 900), Vector2i(1920, 1080)]:
		var host := Control.new()
		host.size = size
		tree.root.add_child(host)
		var row := HBoxContainer.new()
		row.size = Vector2(minf(size.x - 48, 900), 0)
		host.add_child(row)
		var card := Kit.card("Vila pequena", LONG, PeriodArt.picture(4, 3), row, func(): pass, "40 pessoas · mapa de 83 m")
		Kit.card("Outra", LONG, PeriodArt.picture(4, 3), row, func(): pass, "9 pessoas")
		Kit.card("Mais uma", LONG, PeriodArt.picture(4, 3), row, func(): pass, "9 pessoas")
		var wide := Kit.wide_card("Ana", LONG + " " + LONG + " " + LONG, "12 pessoas", PeriodArt.picture(4, 3), row, func(): pass)
		for i in 6:
			await tree.process_frame
		for b in [card, wide]:
			for label: Label in b.find_children("*", "Label", true, false):
				check(b.get_global_rect().encloses(label.get_global_rect()), "%s: “%s…” passa do cartão %s %s" % [size, label.text.left(20), b.get_global_rect(), label.get_global_rect()])
				check(label.get_line_count() * label.get_line_height() <= label.size.y + 1, "%s: “%s…” cortado" % [size, label.text.left(20)])
		host.free()


const LIVES := [{"id": "moca", "person": "Ana", "phase": "20 anos", "text": "O barco é seu.", "secret": "", "dilemmas": []},
	{"id": "rui", "person": "Rui", "phase": "", "text": "Você pesca com Ana.", "secret": "", "dilemmas": []}]


func _with_lives(world: Dictionary) -> Control:
	var screen: Control = await _screen([{"worldId": "w", "name": "Ana", "periodId": "vida", "origin": "player", "year": 2}.merged(world)])
	screen.places[0] = screen.places[0].duplicate(true)
	screen.places[0].card.lives = LIVES
	screen.select("outra")
	screen.select("vida")
	return screen


## Com um mundo salvo, a tela diz de quem ele é, e escolher outra vida só vale para começar do zero.
func test_the_saved_world_says_whose_life_it_is() -> void:
	var screen := await _with_lives({"lifeId": "rui"})
	var asked: Array = []
	screen.play_pressed.connect(func(_id: String, fresh: bool, life: String): asked.append([fresh, life]))
	check(screen.info.text.begins_with("Você pesca com Ana.\nMundo salvo: ") and screen.info.text.ends_with("começado como Rui."), "a vida do salvo já vem escolhida: " + screen.info.text)
	eq(screen.fresh_button.text, "Começar do zero como Rui")
	screen.lives_row.get_child(0).pressed.emit()
	check(screen.info.text.begins_with("O barco é seu.") and screen.info.text.ends_with("começado como Rui."), screen.info.text)
	eq([screen.fresh_button.text, screen.play_button.text], ["Começar do zero como Ana", "Continuar o mundo salvo ▶"])
	screen.pick("vida")
	screen.pick("vida")
	eq(asked, [], "apertar o cartão com outra vida escolhida não abre a do salvo calado")
	check(screen.fresh_button.has_focus(), "leva a quem começa a vida escolhida")
	screen.fresh_button.pressed.emit()
	eq(asked, [[true, "moca"]])
	screen.free()
	screen = await _with_lives({})
	check(screen.info.text.contains("Mundo salvo: ") and not screen.info.text.contains("começado como"), "o de antes, que não guardou a vida: " + screen.info.text)
	screen.free()


func _key(code: Key) -> void:
	for down in [true, false]:
		var key := InputEventKey.new()
		key.keycode = code
		key.pressed = down
		tree.root.push_input(key, true)
	await tree.process_frame


## Só no teclado: Tab passa por tudo sem trocar a escolha, e Enter escolhe.
func test_the_whole_screen_is_walked_by_keyboard() -> void:
	var screen := await _with_lives({"lifeId": "moca"})
	for i in 3:
		await tree.process_frame
	(screen.cards.get_child(0) as Control).grab_focus()
	var want: Array = screen.cards.get_children() + screen.lives_row.get_children() + [screen.back_button, screen.fresh_button, screen.play_button]
	var seen: Array = []
	for i in want.size():
		seen.append(tree.root.gui_get_focus_owner())
		await _key(KEY_TAB)
	eq(seen, want, "Tab alcança tudo, na ordem da tela")
	eq([screen.selected, screen.lives_row.get_child_count()], ["vida", 2], "passar por outro cartão não troca a escolha")
	var asked: Array = []
	screen.play_pressed.connect(func(id: String, fresh: bool, life: String): asked.append([id, fresh, life]))
	(screen.lives_row.get_child(1) as Control).grab_focus()
	await _key(KEY_ENTER)
	screen.fresh_button.grab_focus()
	await _key(KEY_ENTER)
	(screen.cards.get_child(1) as Control).grab_focus()
	eq(asked, [["vida", true, "rui"]])
	await _key(KEY_ENTER)
	eq([screen.selected, asked.size()], ["outra", 1], "o primeiro Enter escolhe")
	check((screen.cards.get_child(1) as Control).has_focus(), "e o foco fica no cartão")
	await _key(KEY_ENTER)
	eq(asked.back(), ["outra", false, ""], "o segundo joga")
	screen.free()


func test_the_lives_of_a_place_are_a_choice_and_the_chosen_one_goes_with_the_request() -> void:
	var screen: Control = await _screen()
	check(not screen.lives_row.visible, "sem vidas declaradas, nada a escolher")
	screen.places[0] = screen.places[0].duplicate(true)
	screen.places[0].card.lives = [
		{"id": "moca", "person": "Ana", "phase": "20 anos", "text": "O barco é seu.", "secret": "o rio fala com você.", "dilemmas": ["Contar a Rui?"]},
		{"id": "menina", "person": "Ana", "phase": "9 anos", "text": "Seu pai ainda pesca.", "secret": "", "dilemmas": []}]
	screen.select("outra")
	screen.select("vida")
	eq(screen.lives_row.get_children().map(func(b): return b.text), ["Ana · 20 anos", "Ana · 9 anos"])
	eq(screen.info.text, "O barco é seu.\nSegredo: o rio fala com você.\nO que pesa: Contar a Rui?")
	var asked: Array = []
	screen.play_pressed.connect(func(id: String, _fresh: bool, life: String): asked.append([id, life]))
	screen.play_button.pressed.emit()
	screen.lives_row.get_child(1).pressed.emit()
	eq(screen.info.text, "Seu pai ainda pesca.")
	screen.play_button.pressed.emit()
	screen.select("outra")
	screen.play_button.pressed.emit()
	eq(asked, [["vida", ""], ["vida", "menina"], ["outra", ""]], "sem escolher vale a primeira; trocar de lugar esquece a vida")
	screen.free()


func test_the_chosen_card_stays_whole_when_its_lives_take_room() -> void:
	var screen: Control = await _screen()
	var place: Dictionary = screen.places[0].duplicate(true)
	place.card.lives = [{"id": "a", "person": "Ana", "phase": "", "text": "", "secret": "", "dilemmas": []}, {"id": "b", "person": "Rui", "phase": "", "text": "", "secret": "", "dilemmas": []}]
	var many: Array = []
	for i in 6:
		var other := place.duplicate(true)
		other.periodId = "lugar-%d" % i
		many.append(other)
	screen.places = many
	screen._fill()
	screen.select("lugar-5")
	for _i in 4:
		await tree.process_frame
	var card: Rect2 = (screen.cards.get_child(5) as Control).get_global_rect()
	var shelf: Rect2 = screen.shelf.get_global_rect()
	check(card.position.y >= shelf.position.y - 1.0 and card.end.y <= shelf.end.y + 1.0, "cartão %s fora de %s" % [card, shelf])
	screen.free()
