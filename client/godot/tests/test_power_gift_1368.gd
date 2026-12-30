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
		"weakTo": ["pedra azul"], "origins": ["nascenca", "acidente"], "inherits": false, "brings": ""}


static func catalog(has: Array = [], may: bool = true, extra: Array = []) -> Dictionary:
	return {"mayGive": may, "origins": [{"id": "nascenca", "name": "Nasceu com ele", "description": "Desde o berço."}, {"id": "acidente", "name": "Um acidente", "description": "Foi de repente."}],
		"powers": [power("a", "Asa"), power("b", "Brasa")] + extra, "has": has}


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
		check(part in gift.catalog.details.text, "a prévia diz %s: %s" % [part, gift.catalog.details.text])
	eq(gift.catalog.origin_text.text, "Foi de repente.")
	eq(gift.catalog.action.text, "Dar a Ana")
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


func test_the_reason_of_a_refusal_stays_on_screen() -> void:
	var transport := SlowTransport.new()
	transport.on("GET /powers/catalog?npc=7", {"status": 200, "body": catalog()})
	transport.on(GRANT, {"status": 409, "body": {"error": "o mundo está em pausa de admin"}})
	var gift := _gift(transport)
	await gift.open(7, "Ana")
	await gift._send(gift.catalog.power(), "nascenca")
	eq(gift.status.text, "o mundo está em pausa de admin")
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
	eq([designer.powers.action.text, designer.powers.list.get_item_text(0)], ["Chegar sem ele", "✓ Asa"])
	eq([designer.powers.origin(), designer.powers.origin_pick.disabled], ["acidente", true], "a origem à vista é a escolhida")
	await designer.go_to(5)
	check("5 · Poderes: Asa." in designer._review.text, designer._review.text)
	await designer.go_to(4)
	designer.powers.pick("a")
	designer.powers.press()
	check(not designer.spec().has("powers"), "desfeito")
	suite._free(creator)
