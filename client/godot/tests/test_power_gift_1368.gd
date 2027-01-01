extends "res://tests/test_base.gd"
## #1368: dar e tirar o poder de uma pessoa, e a etapa "Poderes" do criador de personagem. Transporte falso: o catálogo é o que o servidor manda.

const Gift := preload("res://Scenes/creator/power_gift.gd")
const Catalog := preload("res://Scenes/creator/power_catalog.gd")
const Designers := preload("res://tests/test_character_designer.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
## O servidor de verdade nunca responde no mesmo quadro: sem esta espera, um `await` esquecido passava aqui e falhava no jogo.
class SlowTransport extends "res://tests/fake_transport.gd":
	func request(method: String, path: String, body: Variant = null, extra_headers: Dictionary = {}) -> Dictionary:
		await Engine.get_main_loop().process_frame
		return super(method, path, body, extra_headers)


const GRANT := "POST /authoring/npcs/7/extraordinary/grant"
const REVOKE := "POST /authoring/npcs/7/extraordinary/revoke"


static func power(id: String, name: String, kind: String = "pack") -> Dictionary:
	return {"id": id, "name": name, "description": "Frase de %s." % name, "kind": kind, "from": "Pacote A", "passive": false, "does": ["faz %s" % id], "costs": ["12 de energia"],
		"weakTo": ["pedra azul"], "origins": ["nascenca", "acidente"], "inherits": false, "brings": "", "type": "ataque", "icon": "beam", "find": ["raio"], "facts": [], "sameAs": "", "trains": true}


static func catalog(has: Array = [], may: bool = true, extra: Array = []) -> Dictionary:
	return {"mayGive": may, "origins": [{"id": "nascenca", "name": "Nasceu com ele", "description": "Desde o berço.", "mastery": ""}, {"id": "acidente", "name": "Um acidente", "description": "Foi de repente.", "mastery": ""}],
		"powers": [power("a", "Asa"), power("b", "Brasa")] + extra, "has": has, "skipped": [], "mastery": [], "mayArrive": may, "masteryMax": "mestre", "types": [{"id": "movimento", "name": "Movimento", "color": "#6cc7ff"},
			{"id": "ataque", "name": "Ataque", "color": "#ff8a4c"}, {"id": "outros", "name": "Outros", "color": "#c8c8c8"}]}


func _gift(transport) -> Gift:
	var gift := Gift.new()
	gift.api = ApiClient.new(transport)
	tree.root.add_child(gift)
	return gift


func test_a_power_is_given_with_its_origin_and_taken_back() -> void:
	var transport := SlowTransport.new()
	var has: Array = []
	transport.on("GET /powers/catalog?npc=7", func(_p): return {"status": 200, "body": catalog(has.duplicate())})
	transport.on(GRANT, func(_p): has.append("b"); return {"status": 200, "body": {}})
	transport.on(REVOKE, func(_p): has.clear(); return {"status": 200, "body": {}})
	var gift := _gift(transport)
	var told: Array = []
	gift.changed.connect(func(id: int): told.append(id))
	await gift.open(7, "Ana")
	eq(gift.catalog.api.validate_shapes, true)
	check(gift.catalog.pick("b", "acidente"), "o poder está na lista")
	for part in ["Frase de Brasa.", "faz b", "12 de energia", "pedra azul", "Pacote A"]:
		var told_text: String = gift.catalog.details.text + gift.catalog.more.text
		check(part in told_text, "a prévia diz %s: %s" % [part, told_text])
	eq(gift.catalog.origin_text.text, "Foi de repente.")
	eq(gift.catalog.action.text, "Dar “Brasa” a Ana")
	await gift._send(gift.catalog.power(), gift.catalog.origin())
	eq(transport.bodies[GRANT].back(), {"powerId": "b", "origin": "acidente"})
	eq([told, gift.catalog._shown.map(func(p): return p.id)], [[7], ["a"]], "quem já tem não ganha de novo")
	check("Ana agora tem" in gift.status.text, gift.status.text)

	gift.show_side(true)
	eq(gift.catalog._shown.map(func(p): return p.id), ["b"], "tirar mostra só o que ela tem")
	check(not gift.catalog.origin_row.visible, "tirar não pede origem")
	await gift._send(gift.catalog.power(), "")
	eq(transport.bodies[REVOKE].back(), {"powerId": "b"})
	check(gift.catalog._shown.is_empty() and not gift.catalog.action.visible, "não sobrou o que tirar")
	gift.free()


## #1435: um poder por efeito: o que faz quase o mesmo que outro não é oferecido, mas quem já o tem pode perdê-lo; os números vêm à parte do texto.
func test_only_one_power_of_each_effect_is_offered_and_the_numbers_come_apart() -> void:
	var transport := SlowTransport.new()
	var twin := power("c", "Brasa fria")
	twin.sameAs = "b"
	var full := catalog(["d"], true, [twin, power("d", "Brasa velha").merged({"sameAs": "b"}, true)])
	full.powers[1].facts = [{"label": "Alcance", "value": "36 m"}, {"label": "Dano", "value": "12"}]
	transport.on("GET /powers/catalog?npc=7", {"status": 200, "body": full})
	var gift := _gift(transport)
	gift.catalog.api = gift.api
	gift.api.validate_shapes = false
	await gift.open(7, "Ana")
	eq(gift.catalog._shown.map(func(p): return p.id), ["a", "b"], "o parecido não aparece para dar")
	gift.catalog.pick("b", "acidente")
	eq(gift.catalog.facts.get_children().map(func(l): return l.text), ["Alcance", "36 m", "Dano", "12"], "nome e valor, na ordem do servidor")
	check(not "faz b" in gift.catalog.details.text, "com os dados à parte, o texto é só a frase")
	gift.show_side(true)
	eq(gift.catalog._shown.map(func(p): return p.id), ["d"], "tirar mostra o que ela tem, mesmo parecido")
	gift.free()


func test_the_reason_of_a_refusal_stays_on_screen() -> void:
	var transport := SlowTransport.new()
	transport.on("GET /powers/catalog?npc=7", {"status": 200, "body": catalog()})
	transport.on(GRANT, {"status": 409, "body": {"error": "o mundo está em pausa de admin"}})
	var gift := _gift(transport)
	await gift.open(7, "Ana")
	await gift._send(gift.catalog.power(), "nascenca")
	eq(gift.status.text, "o mundo está em pausa de admin")
	gift.free()


func test_a_broken_power_of_a_pack_is_told_and_the_others_stay() -> void:
	var transport := SlowTransport.new()
	var body := catalog()
	body.skipped = ["Meu pacote: 'x' aparece duas vezes; vale o primeiro", "Meu pacote: 'y': sem efeito"]
	transport.on("GET /powers/catalog?npc=7", {"status": 200, "body": body})
	var gift := _gift(transport)
	await gift.open(7, "Ana")
	eq(gift.catalog.left_out.text, "Ficou de fora: Meu pacote: 'x' aparece duas vezes; vale o primeiro (e mais 1)")
	check(gift.catalog.left_out.visible and gift.catalog._shown.size() == 2, "e os bons seguem na lista")
	gift.free()


## A resposta demora e quem joga já abriu outra pessoa: o poder vai para quem foi escolhido, e a janela da outra não fala dele.
func test_changing_person_while_the_world_answers_never_gives_to_the_other() -> void:
	for swap_before in [true, false]:
		var transport := SlowTransport.new()
		transport.on("GET /powers/catalog?npc=7", {"status": 200, "body": catalog(["b"])})
		transport.on("GET /powers/catalog?npc=8", {"status": 200, "body": catalog(["a"])})
		transport.on(GRANT, {"status": 200, "body": {}})
		var gift := _gift(transport)
		var told: Array = []
		gift.changed.connect(func(id: int): told.append(id))
		await gift.open(7, "Ana")
		if swap_before:
			gift.before = func() -> void:
				await tree.process_frame
				gift.open(8, "Bia", true)
		gift._send(gift.catalog.power(), "acidente")
		if not swap_before:
			gift.open(8, "Bia", true)
		for i in 8:
			await tree.process_frame
		eq([transport.bodies.get(GRANT, []).size(), transport.bodies.get(REVOKE, []).size()], [1, 0])
		eq(told, [7])
		eq([gift.npc_id, gift.taking, gift.catalog.has], [8, true, ["a"]], "a janela mostra a segunda pessoa")
		check(not "Ana" in gift.status.text and not "Bia" in gift.status.text, gift.status.text)
		gift.free()


func test_a_visitor_reads_the_catalog_and_gives_nothing() -> void:
	var transport := SlowTransport.new()
	transport.on("GET /powers/catalog?npc=7", {"status": 200, "body": catalog([], false)})
	var gift := _gift(transport)
	await gift.open(7, "Ana")
	check(gift.catalog.action.disabled and gift.catalog.create_button.disabled, "nada a apertar")
	check("só quem administra" in gift.status.text, gift.status.text)
	gift.free()


func test_a_new_power_is_kept_and_shows_up_in_the_catalog() -> void:
	var transport := SlowTransport.new()
	var extra: Array = []
	transport.on("GET /powers/catalog?npc=7", func(_p): return {"status": 200, "body": catalog([], true, extra)})
	transport.on("GET /creator/templates", {"status": 200, "body": []})
	transport.on("GET /authoring/extraordinary/primitives", {"status": 200, "body": {"primitives": [], "genetics": []}})
	transport.on("POST /creator/check", {"status": 200, "body": {"error": null, "beds": 0, "workPosts": 0, "usePoints": 0}})
	transport.on("POST /creator/templates", func(_p): extra.append(power("Sopro", "Sopro", "own")); return {"status": 200, "body": {}})
	var gift := _gift(transport)
	await gift.open(7, "Ana")
	await gift.catalog.open_editor()
	check("a" in gift.catalog.editor.taken, "o editor recusa um nome que já existe")
	await gift.catalog._keep([{"Id": "Sopro", "Source": "dom", "Effects": ["npc.health:+5"], "Mode": "Active", "Reliability": "Guaranteed"}])
	eq(transport.bodies["POST /creator/templates"].back().kind, "power")
	eq([gift.catalog.editor, gift.catalog.power().get("id")], [null, "Sopro"], "volta à lista já com ele à vista")
	gift.free()


func test_the_catalog_says_it_is_reading_and_a_failure_can_be_tried_again() -> void:
	var answers := [{"status": 0, "body": null}, {"status": 500, "body": {}}, {"status": 200, "body": catalog()}]
	var transport := SlowTransport.new()
	transport.on("GET /powers/catalog", func(_p): return answers.pop_front())
	var shown := Catalog.new()
	shown.api = ApiClient.new(transport)
	tree.root.add_child(shown)
	var blank := func(): return shown.action.visible or shown.origin_row.visible or shown.type_pick.visible
	shown.load_list(-1, "b")
	eq([shown.details.text, shown.retry.visible, blank.call()], ["Carregando os poderes…", false, false], "lendo, ele diz")
	await shown.loaded
	check("não respondeu" in shown.details.text and shown.retry.visible and not blank.call(), shown.details.text)
	shown.retry.pressed.emit()
	eq([shown.details.text, shown.retry.visible], ["Carregando os poderes…", false], "de novo")
	await shown.loaded
	check("erro 500" in shown.details.text and shown.retry.visible, shown.details.text)
	shown.retry.pressed.emit()
	await shown.loaded
	eq([shown.retry.visible, shown.action.visible, shown.power().get("id")], [false, true, "b"], "leu, com o que se pedia à vista")
	await tree.process_frame # quem avisou ainda está a responder
	shown.free()


func test_the_search_reads_names_and_effects() -> void:
	var transport := SlowTransport.new()
	transport.on("GET /powers/catalog?npc=7", {"status": 200, "body": catalog()})
	var gift := _gift(transport)
	await gift.open(7, "Ana")
	gift.catalog.search.text = "faz b"
	gift.catalog.sync()
	eq(gift.catalog._shown.map(func(p): return p.id), ["b"])
	gift.catalog.search.text = "xyz"
	gift.catalog.sync()
	eq(gift.catalog.details.text, "Nenhum poder com essas palavras.")
	gift.free()


func test_the_character_only_carries_powers_that_were_chosen() -> void:
	var suite = Designers.new()
	suite.tree = tree
	var transport = suite._transport()
	transport.on("GET /powers/catalog", {"status": 200, "body": catalog()})
	var creator = suite._creator(transport)
	await creator.open()
	var designer = creator.designer
	check(not designer.spec().has("powers"), "sem escolher, a escolha é a de sempre")
	for i in range(1, 5):
		await designer.go_to(i)
	await tree.process_frame
	eq(designer.STEPS[designer.step], "Poderes")
	check(designer.powers.pick("a", "acidente"), "o catálogo foi lido ao chegar na etapa")
	designer.powers.press()
	eq(designer.spec().powers, [{"id": "a", "origin": "acidente"}])
	eq([designer.powers.action.text, designer.powers.origin()], ["Desmarcar", "acidente"], "a origem à vista é a escolhida")
	await designer.go_to(5)
	check("5 · Poderes: Asa." in designer._review.text, designer._review.text)
	await designer.go_to(4)
	designer.powers.pick("a")
	designer.powers.press()
	check(not designer.spec().has("powers"), "desfeito")
	suite._free(creator)


static func typed(id: String, name: String, type: String, find: Array) -> Dictionary:
	var out := power(id, name)
	out.merge({"type": type, "find": find}, true)
	return out


func test_the_list_is_grouped_by_type_and_everyday_words_find_the_power() -> void:
	var transport := SlowTransport.new()
	transport.on("GET /powers/catalog?npc=7", {"status": 200, "body": catalog([], true, [typed("p", "Passo", "movimento", ["correr"]), typed("v", "Pena", "movimento", ["voar", "céu"]),
		typed("z", "Zelo", "coisa-nova", [])])})
	var gift := _gift(transport)
	await gift.open(7, "Ana")
	var shelf = gift.catalog
	var texts: Array = range(shelf.list.item_count).map(func(i): return shelf.list.get_item_text(i))
	eq(texts, ["Movimento", "Passo", "Pena", "Ataque", "Asa", "Brasa", "Outros", "Zelo"])
	check(not shelf.list.is_item_selectable(0) and shelf.list.is_item_selectable(1), "o nome do grupo não se escolhe")
	eq(shelf.power().id, "p", "começa no primeiro poder")
	for pair in [["correr", ["p"]], ["VOAR", ["v"]], ["ceu", ["v"]], ["raio", ["a", "b"]]]:
		shelf.search.text = pair[0]
		shelf.sync()
		eq(shelf._shown.map(func(p): return p.id), pair[1], pair[0])
	shelf.search.text = ""
	eq(range(shelf.type_pick.item_count).map(func(i): return shelf.type_pick.get_item_text(i)), ["Todos os tipos", "Movimento", "Ataque", "Outros"])
	shelf.type_pick.select(2)
	shelf.sync()
	eq(shelf._shown.map(func(p): return p.id), ["a", "b"], "o filtro mostra um tipo só")
	await shelf.load_list(7)
	eq(shelf.type_shown(), "ataque", "ler de novo não troca o filtro")
	gift.free()


# --- só com o teclado, e com o controle ----------------------------------------------------

func _key(code: Key, shift := false) -> void:
	for down in [true, false]:
		var event := InputEventKey.new()
		event.keycode = code
		event.physical_keycode = code
		event.shift_pressed = shift
		event.pressed = down
		tree.root.push_input(event)
	await tree.process_frame


func _pad(button: JoyButton) -> void:
	for down in [true, false]:
		var event := InputEventJoypadButton.new()
		event.button_index = button
		event.pressed = down
		event.pressure = 1.0 if down else 0.0
		tree.root.push_input(event)
	await tree.process_frame


func _focus() -> Control:
	return tree.root.gui_get_focus_owner()


## Tab leva a tudo o que se aperta em `needed`, sem passar por nada de fora de `inside`.
func _walk(inside: Control, needed: Array, what: String) -> void:
	var seen: Array = []
	for i in 80:
		await _key(KEY_TAB)
		await tree.process_frame # quem escapa é trazido de volta no fim do quadro
		var at := _focus()
		check(at != null and inside.is_ancestor_of(at), "%s: o foco saiu para %s" % [what, at])
		if at == null:
			return
		seen.append(at)
	for control in needed:
		check(control in seen, "%s: Tab não chega a %s" % [what, control.text if "text" in control else control])


func _by_hand(step: Callable, right: Callable, next: Callable, ok: Callable, code_name: String) -> void:
	var transport := SlowTransport.new()
	var has: Array = []
	transport.on("GET /powers/catalog?npc=7", func(_p): return {"status": 200, "body": catalog(has.duplicate())})
	transport.on(GRANT, func(_p): has.append(transport.bodies[GRANT].back().powerId); return {"status": 200, "body": {}})
	transport.on(REVOKE, func(_p): has.erase(transport.bodies[REVOKE].back().powerId); return {"status": 200, "body": {}})
	var behind := Button.new() # um botão do jogo, atrás da janela
	tree.root.add_child(behind)
	var gift := _gift(transport)
	await gift.open(7, "Ana")
	var shelf = gift.catalog
	eq(_focus(), shelf.list, "%s: começa na lista" % code_name)
	await step.call()
	eq(shelf.power().id, "b", "%s: a seta escolhe na lista" % code_name)
	await right.call()
	eq(_focus(), shelf.origin_pick, "%s: a seta da direita vai à origem" % code_name)
	await next.call()
	eq(_focus(), shelf.action, "%s: e dali ao botão" % code_name)
	await ok.call()
	for i in 6:
		await tree.process_frame
	eq(has, ["b"], "%s: deu" % code_name)
	eq(_focus(), shelf.list, "%s: o foco volta à lista, não fica num botão que já fala de outro poder" % code_name)
	gift.show_side(true)
	await ok.call()
	eq(_focus(), shelf.action, "%s: tirar vai direto ao botão" % code_name)
	await ok.call()
	for i in 6:
		await tree.process_frame
	eq(has, [], "%s: tirou" % code_name)
	check(_focus() != null and gift.is_ancestor_of(_focus()), "%s: sem nada a tirar, o foco continua na janela" % code_name)
	gift.free()
	behind.free()


func test_giving_and_taking_only_with_the_keyboard() -> void:
	await _by_hand(_key.bind(KEY_DOWN), _key.bind(KEY_RIGHT), _key.bind(KEY_TAB), _key.bind(KEY_ENTER), "teclado")


func test_giving_and_taking_only_with_the_gamepad_buttons() -> void:
	await _by_hand(_pad.bind(JOY_BUTTON_DPAD_DOWN), _pad.bind(JOY_BUTTON_DPAD_RIGHT), _pad.bind(JOY_BUTTON_DPAD_DOWN), _pad.bind(JOY_BUTTON_A), "controle")
	check(not _pad_event(JOY_BUTTON_A).is_action("ui_accept"), "fechada a janela, o botão volta a ser só do jogo")


func test_b_closes_the_window() -> void:
	var transport := SlowTransport.new()
	transport.on("GET /powers/catalog?npc=7", {"status": 200, "body": catalog()})
	var gift := _gift(transport)
	await gift.open(7, "Ana")
	await _pad(JOY_BUTTON_B)
	check(not gift.is_open, "B fecha")
	gift.free()


func _pad_event(button: JoyButton) -> InputEventJoypadButton:
	var event := InputEventJoypadButton.new()
	event.button_index = button
	event.pressed = true
	return event


func test_every_control_of_the_window_is_reached_and_the_focus_never_leaves_it() -> void:
	var transport := SlowTransport.new()
	transport.on("GET /powers/catalog?npc=7", {"status": 200, "body": catalog(["b"], true, [typed("p", "Passo", "movimento", ["correr"])])})
	var behind := Button.new()
	tree.root.add_child(behind)
	var gift := _gift(transport)
	await gift.open(7, "Ana")
	var shelf = gift.catalog
	await _walk(gift, gift.tabs + [gift._close_button, shelf.search, shelf.type_pick, shelf.list, shelf.create_button, shelf.origin_pick, shelf.action], "dar")
	shelf.list.grab_focus()
	for i in 2: # do primeiro poder para cima; no controle não há Tab
		await _pad(JOY_BUTTON_DPAD_UP)
	eq(_focus(), shelf.search, "a seta sai da lista pela ponta de cima")
	shelf.list.grab_focus()
	for i in 2: # os dois que ela não tem
		await _pad(JOY_BUTTON_DPAD_DOWN)
	eq(_focus(), shelf.create_button, "e pela de baixo")
	gift.tabs[1].grab_focus()
	await _key(KEY_ENTER)
	check(gift.taking, "a aba se troca pelo teclado")
	await _walk(gift, gift.tabs + [shelf.list, shelf.action], "tirar")
	await _key(KEY_ESCAPE)
	check(not gift.is_open, "Esc fecha")
	gift.free()
	behind.free()


func test_the_editor_of_a_new_power_keeps_the_focus_too() -> void:
	var transport := SlowTransport.new()
	transport.on("GET /powers/catalog?npc=7", {"status": 200, "body": catalog()})
	transport.on("GET /creator/templates", {"status": 200, "body": []})
	transport.on("GET /authoring/extraordinary/primitives", {"status": 200, "body": {"primitives": [], "genetics": []}})
	transport.on("POST /creator/check", {"status": 200, "body": {"error": null, "beds": 0, "workPosts": 0, "usePoints": 0}})
	var gift := _gift(transport)
	await gift.open(7, "Ana")
	gift.catalog.create_button.grab_focus()
	await _key(KEY_ENTER)
	for i in 8:
		await tree.process_frame
	var editor = gift.catalog.editor
	check(editor != null, "Enter abre o editor")
	await _walk(editor, [editor.try_button, editor.done_button], "editor")
	var pick: OptionButton = editor.form.find_children("*", "OptionButton", true, false)[0]
	pick.grab_focus()
	pick.item_selected.emit(1)
	check(_focus() is OptionButton and editor.is_ancestor_of(_focus()), "quem troca uma escolha continua nela")
	await _key(KEY_ESCAPE)
	check(gift.catalog.editor != null, "com algo mudado, o primeiro Esc pergunta antes de perder")
	await _key(KEY_ESCAPE)
	eq([gift.catalog.editor, gift.is_open], [null, true], "o segundo Esc fecha só o editor")
	eq(_focus(), gift.catalog.create_button, "e volta ao botão que o abriu")
	gift.free()


func test_the_step_of_the_creator_only_with_the_keyboard() -> void:
	var suite = Designers.new()
	suite.tree = tree
	var transport = suite._transport()
	transport.on("GET /powers/catalog", {"status": 200, "body": catalog()})
	var creator = suite._creator(transport)
	await creator.open()
	var designer = creator.designer
	for i in range(1, 5):
		await designer.go_to(i)
	await tree.process_frame
	var shelf = designer.powers
	await _walk(creator, [shelf.search, shelf.list, shelf.create_button, shelf.origin_pick, shelf.action], "criador")
	shelf.list.grab_focus()
	await _key(KEY_ENTER)
	eq(designer.spec().get("powers", []).map(func(p): return p.id), ["a"], "Enter marca")
	await _key(KEY_DOWN)
	await _key(KEY_SPACE)
	eq(designer.spec().get("powers", []).map(func(p): return p.id), ["a", "b"], "Espaço marca outro")
	eq(_focus(), shelf.list, "e o foco segue na lista, para marcar mais")
	await _key(KEY_SPACE)
	await _key(KEY_UP)
	await _key(KEY_RIGHT)
	eq(_focus(), shelf.origin_pick, "a seta da direita vai ao que se ajusta")
	await _key(KEY_TAB)
	eq([_focus(), shelf.action.text], [shelf.action, "Desmarcar"], "o botão desfaz o mesmo poder")
	await _key(KEY_ENTER)
	check(not designer.spec().has("powers"), "desfeito pelo teclado")
	suite._free(creator)


## #1361: a janela da corrida fala de fôlego, não de energia nem de tecla.
func test_the_run_of_the_catalog_speaks_of_breath() -> void:
	var data: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(ProjectSettings.globalize_path("res://").path_join("../../scenarios/catalog/powers.json")))
	var words: Dictionary = data.PowerCatalog.Words
	var run := power("passo-do-poente", "Supervelocidade")
	run.does = [String(words["movement.sprint/1"]).replace("{0}", "260")]
	run.costs = [words.breath]
	run.brings = "Corpo de corredor"
	var said := Catalog.describe(run) + Catalog.conditions(run)
	check("fôlego" in said and "volta sozinho" in said and not "energia" in said, said)
	var keys := RegEx.create_from_string("\\b(Shift|tecla|[XHNF])\\b")
	for label in data.PowerCatalog.Powers:
		check(keys.search(String(label.Description)) == null, "sem tecla no texto: %s" % label.Description)
	check(keys.search(said) == null, said)


## #1361: no ar, ao lado de alguém na mesma altura, o motor oferece a conversa e a tela a mostra; sem a porta e sem o colo.
func test_the_talk_offered_in_the_air_is_on_the_menu() -> void:
	const PlayerHud := preload("res://Scenes/player_hud.gd")
	var chat := {"id": "chat", "name": "Bater papo", "category": "friendly", "categoryName": "Amigável", "enabled": true, "seconds": 60}
	var entries: Array = PlayerHud.menu_entries([{"kind": "person", "id": 8, "label": "Rafael", "verbs": ["talk"], "social": [chat], "x": 1, "y": 1, "resources": []}])
	check(entries.size() == 1 and "Rafael" in String(entries[0].text), str(entries))
	entries = PlayerHud.menu_entries([{"kind": "person", "id": 8, "label": "Rafael", "verbs": ["talk"], "x": 1, "y": 1, "resources": []}])
	eq(entries.map(func(e): return e.verb), ["talk"], "sem menu social no mundo, a conversa")


# --- #1435: vários poderes, cada um com o seu domínio ----------------------------------------------------

const LEVELS := [{"id": "l1", "name": "Descobriu", "text": "Ainda escapa."}, {"id": "l2", "name": "Controla", "text": "Sai quando se chama."}, {"id": "l3", "name": "Domina", "text": "Gasta menos."}]


func _shelf(body: Dictionary) -> Catalog:
	var transport := SlowTransport.new()
	transport.on("GET /powers/catalog", {"status": 200, "body": body})
	var shelf := Catalog.new()
	shelf.boxes = true
	shelf.arriving = true
	shelf.api = ApiClient.new(transport)
	shelf.api.validate_shapes = false
	tree.root.add_child(shelf)
	await shelf.load_list()
	await tree.process_frame
	return shelf


func _click(shelf: Catalog, row: int, x: float, double := false) -> void:
	var at := shelf.list.get_global_transform_with_canvas() * (shelf.list.get_item_rect(row).position + Vector2(x, 10))
	for down in [true, false]:
		var event := InputEventMouseButton.new()
		event.button_index = MOUSE_BUTTON_LEFT
		event.pressed = down
		event.double_click = double and down
		event.position = at
		event.global_position = at
		tree.root.push_input(event, true) # já nas medidas da tela do jogo, seja qual for a janela do teste
	await tree.process_frame


func test_many_powers_are_marked_by_the_box_and_by_two_clicks() -> void:
	var shelf := await _shelf(catalog([], true, [power("z", "Água"), power("y", "Zelo")]))
	eq(range(shelf.list.item_count).map(func(i): return shelf.list.get_item_text(i)), ["Ataque", "Água", "Asa", "Brasa", "Zelo"], "em ordem, sem o acento atrapalhar")
	var ids := func() -> Array: return shelf.picked.map(func(p): return p.id)
	await _click(shelf, 3, 12)
	eq(ids.call(), ["b"], "um clique na caixa marca")
	await _click(shelf, 1, 80)
	eq([ids.call(), shelf.power().id], [["b"], "z"], "um clique no nome só mostra")
	await _click(shelf, 1, 80, true)
	eq(ids.call(), ["z", "b"], "dois marcam, e os marcados ficam em ordem de nome")
	await _click(shelf, 3, 12)
	eq(ids.call(), ["z"], "outro clique na caixa desmarca")
	await _click(shelf, 3, 12)
	await _click(shelf, 3, 12, true)
	eq(ids.call(), ["z"], "dois cliques na caixa marcam e desmarcam")
	shelf.free()


func test_enter_marks_even_after_a_click_on_the_box() -> void:
	var shelf := await _shelf(catalog())
	await _click(shelf, 1, 12)
	eq(shelf.picked.size(), 1)
	shelf.list.grab_focus()
	var key := InputEventKey.new()
	key.keycode = KEY_ENTER
	key.pressed = true
	tree.root.push_input(key, true)
	eq(shelf.picked.size(), 0, "o primeiro Enter já vale")
	shelf.free()


func test_the_limit_of_marked_powers_is_told() -> void:
	var many: Array = range(Catalog.MAX_PICKED).map(func(i): return power("n%d" % i, "Nome %d" % i))
	var shelf := await _shelf(catalog([], true, many))
	var said: Array = []
	shelf.refused.connect(func(text: String): said.append(text))
	for p in many:
		shelf.toggle(p)
	eq(said, [])
	shelf.toggle(shelf.entries[0])
	eq([shelf.picked.size(), said.size()], [Catalog.MAX_PICKED, 1])
	check("12" in said[0] and "Asa" in said[0], said[0])
	shelf.free()


## Quem já tem o parecido de mesmo nome não vê o outro para ganhar: seriam dois poderes iguais na lista.
func test_the_same_name_is_not_offered_to_who_has_its_twin() -> void:
	var twin := power("c", "Brasa").merged({"sameAs": "b"}, true)
	var transport := SlowTransport.new()
	transport.on("GET /powers/catalog?npc=7", {"status": 200, "body": catalog(["c"], true, [twin])})
	var gift := _gift(transport)
	await gift.open(7, "Ana")
	eq(gift.catalog._shown.map(func(p): return p.id), ["a"])
	gift.show_side(true)
	eq(gift.catalog._shown.map(func(p): return p.id), ["c"], "e pode perder o que tem")
	gift.free()


func test_each_power_has_its_own_starting_mastery_up_to_what_the_server_allows() -> void:
	var body := catalog([], true, [power("c", "Couro").merged({"trains": false}, true)]).merged({"mastery": LEVELS, "masteryMax": "l2"}, true)
	var shelf := await _shelf(body)
	shelf.pick("a", "acidente")
	check(shelf.level_box.visible, "o servidor deixa escolher")
	eq(range(3).map(func(i): return shelf.level_pick.is_item_disabled(i)), [false, false, true], "acima do que ele deixa não se escolhe")
	check("deixa chegar até “Controla”" in shelf.level_text.text, shelf.level_text.text)
	shelf.toggle(shelf.power())
	shelf.level_pick.select(1)
	shelf.level_pick.item_selected.emit(1)
	shelf.pick("b")
	eq(shelf.level(), "l1", "o outro começa do começo, não com o nível do primeiro")
	shelf.toggle(shelf.power())
	eq(shelf.picked.map(Catalog.to_send), [{"id": "a", "origin": "acidente", "mastery": "l2"}, {"id": "b", "origin": "nascenca", "mastery": "l1"}])
	eq(shelf.picked.map(shelf.pick_name), ["Asa (Controla)", "Brasa (Descobriu)"])
	shelf.pick("a")
	eq([shelf.level(), shelf.origin()], ["l2", "acidente"], "voltar a ele mostra o que se escolheu")
	shelf.pick("c")
	check(not shelf.level_box.visible, "o que age sozinho não tem nível")
	shelf.toggle(shelf.power())
	eq(Catalog.to_send(shelf.picked.back()), {"id": "c", "origin": "nascenca"}, "e vai sem ele")
	shelf.free()


## #1435: «De nascença» começa onde o motor começa quem nasceu com o poder; o que o jogador escolheu fica, troque ele a origem ou não.
func test_the_starting_mastery_follows_the_origin_until_the_player_chooses() -> void:
	var starts := [{"id": "nascenca", "name": "Nasceu com ele", "description": "", "mastery": "l2"}, {"id": "acidente", "name": "Um acidente", "description": "", "mastery": "l1"}]
	var shelf := await _shelf(catalog().merged({"mastery": LEVELS, "masteryMax": "l3", "origins": starts}, true))
	var set_origin := func(at: int):
		shelf.origin_pick.select(at)
		shelf.origin_pick.item_selected.emit(at)
	shelf.pick("a")
	eq([shelf.origin(), shelf.level()], ["nascenca", "l2"], "quem nasceu com ele já o controla")
	set_origin.call(1)
	eq(shelf.level(), "l1")
	shelf.toggle(shelf.power())
	set_origin.call(0)
	eq(Catalog.to_send(shelf.picked[0]), {"id": "a", "origin": "nascenca", "mastery": "l2"}, "marcado, ainda segue a origem")
	shelf.level_pick.select(2)
	shelf.level_pick.item_selected.emit(2)
	set_origin.call(1)
	eq(Catalog.to_send(shelf.picked[0]), {"id": "a", "origin": "acidente", "mastery": "l3"}, "a escolha do jogador fica")
	shelf.toggle(shelf.entries[1])
	shelf.pick("b")
	shelf.pick("a")
	set_origin.call(0)
	eq([shelf.level(), shelf.picked[1].mastery], ["l3", "l2"], "e fica ao voltar a ele; o marcado pela caixa começa pela origem")
	shelf.free()
	shelf = await _shelf(catalog().merged({"mastery": LEVELS, "masteryMax": "l1", "origins": starts}, true))
	shelf.pick("a")
	eq(shelf.level(), "l1", "nunca acima do que o administrador deixa")
	shelf.free()


func test_a_server_from_before_the_field_offers_no_mastery() -> void:
	var body := catalog().merged({"mastery": LEVELS}, true)
	body.erase("masteryMax")
	body.erase("mayArrive")
	var shelf := await _shelf(body)
	shelf.toggle(shelf.power())
	eq([shelf.level_box.visible, shelf.picked.map(Catalog.to_send)], [false, [{"id": "a", "origin": "nascenca"}]])
	shelf.free()


func test_without_the_servers_word_there_is_no_mastery_to_choose() -> void:
	var shelf := await _shelf(catalog().merged({"mastery": LEVELS, "masteryMax": ""}, true))
	shelf.toggle(shelf.power())
	eq([shelf.level_box.visible, shelf.picked.map(Catalog.to_send)], [false, [{"id": "a", "origin": "nascenca"}]])
	shelf.free()


func test_the_marked_ones_are_given_one_after_the_other() -> void:
	var transport := SlowTransport.new()
	var has: Array = []
	transport.on("GET /powers/catalog?npc=7", func(_p): return {"status": 200, "body": catalog(has.duplicate(), true, [power("c", "Cor")])})
	transport.on(GRANT, func(_p):
		var id: String = transport.bodies[GRANT].back().powerId
		if id == "c":
			return {"status": 409, "body": {"error": "não cabe"}}
		has.append(id)
		return {"status": 200, "body": {}})
	var gift := _gift(transport)
	await gift.open(7, "Ana")
	gift.catalog.pick("a")
	gift.catalog.toggle(gift.catalog.power())
	gift.catalog.pick("b")
	eq([gift.catalog.heading.text, gift.catalog.action.text], ["Brasa", "Dar “Asa” a Ana"], "o botão diz o que vai, não o que está à vista")
	gift.catalog.toggle(gift.catalog.power())
	gift.catalog.pick("c")
	gift.catalog.toggle(gift.catalog.power())
	eq(gift.catalog.action.text, "Dar os 3 marcados a Ana")
	await gift._send_all()
	eq([has, gift.catalog.picked.map(func(p): return p.id), gift.status.text], [["a", "b"], ["c"], "não cabe"], "o recusado fica marcado, com o motivo")
	gift.free()
