extends "res://tests/test_base.gd"
## #732: os nomes que o cenário deste mundo soma (ofício, habilidade, tipo de local, recurso) valem sobre os do período nas telas, e o Novo mundo
## mostra os do pacote marcado.

const App := preload("res://Scenes/app.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const PacksTest := preload("res://tests/test_menu_packs_106.gd")
const EconomyTest := preload("res://tests/test_economy.gd")

const CATALOG := {"professionIds": [1], "professionNames": {"1": "Lavrador"}, "skillIds": [0], "skillNames": {"0": "Agricultura"},
	"descriptors": {"resource": [{"id": 1, "name": "Trigo"}], "locationType": [{"id": 1, "name": "Lavoura"}]}}
const NAMES := {"professions": {"91": "Faroleiro"}, "professionsFemale": {"91": "Faroleira"}, "skills": {"41": "Guarda do lume", "0": "Lavoura de sal"},
	"locationTypes": {"77": "Casa do farol"}, "resources": {"78": "Azeite"}, "buildingTypes": {"9": "Farol"}}


## O transporte que segura a resposta do catálogo até o teste soltar.
class SlowCatalog extends "res://tests/fake_transport.gd":
	signal released
	var held := ""

	func request(method: String, path: String, body: Variant = null, extra_headers: Dictionary = {}) -> Dictionary:
		if held != "" and path.ends_with(held):
			await released
		return super(method, path, body, extra_headers)


func _app(period: String, names: Variant) -> Node:
	var helper = EconomyTest.new()
	var transport = helper._app_transport()
	transport.on("GET /world/info", {"status": 200, "body": {"name": "Vale", "periodId": period, "technologyAxes": [], "names": names}})
	transport.on("GET /periods/vila-pequena/catalog", {"status": 200, "body": CATALOG})
	var app := App.new()
	app.player_id = "p-1"
	tree.root.add_child(app)
	await app.start(transport, false)
	return app


func test_the_names_of_this_world_go_over_the_period_ones() -> void:
	var app = await _app("vila-pequena", NAMES)
	eq(app.professions, {1: "Lavrador", 91: "Faroleiro"}, "o ofício do período continua e o do mundo entra")
	eq(app.npc_panel.skill_name_of.call(41), "Guarda do lume", "a habilidade na ficha")
	eq(app.npc_panel.skill_name_of.call(0), "Lavoura de sal", "a que o mundo renomeou vale o nome do mundo")
	eq(app.registry.location_types, {1: "Lavoura", 77: "Casa do farol"})
	eq(app.economy.resource_name_of.call(78), "Azeite")
	var event := {"label": "Obra pronta", "involved": {"workId": 3, "outcome": "predio-9"}}
	eq(app.registry.event_title(event), "Obra pronta — farol", "a linha do tempo diz o prédio pelo nome")
	app.queue_free()

	var alone = await _app("", NAMES)
	eq(alone.professions, {91: "Faroleiro"}, "mundo sem período também tem os nomes dele")
	alone.queue_free()


func test_without_names_the_screens_are_the_ones_of_the_period() -> void:
	var app = await _app("vila-pequena", null)
	eq(app.professions, {1: "Lavrador"})
	eq(app.registry.skills, {0: "Agricultura"})
	app.queue_free()


func test_the_new_world_names_follow_the_chosen_packs() -> void:
	var helper = PacksTest.new()
	helper.tree = tree
	var wizard: Control = await helper._wizard({"status": 200, "body": [helper._pack("farol")]})
	var transport = wizard.api.transport
	check(not transport.calls.any(func(c: String) -> bool: return "catalog?packs" in c), "sem pacote marcado, o pedido é o de sempre")
	var plain: Dictionary = transport.routes["GET /periods/medieval/catalog"]
	var with_pack := {"status": 200, "body": {"professionIds": [1, 91], "skillIds": [41],
		"professionNames": {"1": "Fazendeiro", "91": "Faroleiro"}, "skillNames": {"41": "Guarda do lume"},
		"descriptors": {"locationType": [{"id": 77, "name": "Casa do farol"}]}}}
	transport.on("GET /periods/medieval/catalog", func(path: String) -> Dictionary:
		return with_pack if path.ends_with("?packs=farol") else plain)

	wizard.pack_picker.boxes["farol"].button_pressed = true
	await tree.process_frame
	eq(wizard.professions, {1: "Fazendeiro", 91: "Faroleiro"}, "o ofício do pacote entra na escolha das famílias")
	eq(wizard.skills, {41: "Guarda do lume"})
	eq(wizard.workplace_name(77), "Casa do farol")
	check("Faroleiro" in wizard.period_info.text, "e no texto do lugar")

	wizard.pack_picker.boxes["farol"].button_pressed = false
	await tree.process_frame
	eq(wizard.professions, {1: "Fazendeiro"}, "soltou o pacote: some")
	wizard.free()


## O pacote do jogador pode não servir no lugar novo (o mesmo número de ofício, por exemplo): o assistente mostra o lugar escolhido, não o anterior.
func test_a_pack_refused_by_the_new_place_leaves_the_names_of_that_place() -> void:
	var helper = PacksTest.new()
	helper.tree = tree
	var wizard: Control = await helper._wizard({"status": 200, "body": [helper._pack("farol")]})
	var transport = wizard.api.transport
	transport.on("GET /periods/oleiros/catalog", func(path: String) -> Dictionary:
		return {"status": 400, "body": "3 já existe"} if "?packs=" in path else {"status": 200, "body": {"professionIds": [3], "professionNames": {"3": "Oleiro"}, "wardrobe": "antiga"}})
	transport.on("GET /periods/oleiros", {"status": 200, "body": {}, "text": helper.Menu539.village_definition()})
	var list: Variant = transport.routes["GET /periods"] # o transporte falso usa a primeira rota que casa: a lista vai por último
	transport.routes.erase("GET /periods")
	transport.on("GET /periods", list)
	wizard.pack_picker.boxes["farol"].button_pressed = true
	await tree.process_frame

	await wizard.select_period("oleiros")
	eq(wizard.pack_picker.ids(), ["farol"] as Array[String], "o pacote continua marcado")
	check(transport.calls.any(func(c: String) -> bool: return "oleiros/catalog?packs=farol" in c), "tentou com ele")
	eq(wizard.professions, {3: "Oleiro"}, "os ofícios são os do lugar escolhido")
	eq(wizard.wardrobe, "antiga")
	check("Oleiro" in wizard.period_info.text and not "Carregando" in wizard.period_info.text, "e o texto também: " + wizard.period_info.text)
	wizard.free()


## Marcou o pacote recusado enquanto os nomes do lugar ainda vinham: a resposta boa é descartada, e o assistente pede o lugar de novo sem o pacote.
func test_a_refused_pack_marked_while_the_place_loads_does_not_leave_it_loading() -> void:
	var helper = PacksTest.new()
	helper.tree = tree
	var wizard: Control = await helper._wizard({"status": 200, "body": [helper._pack("farol")]})
	var slow := SlowCatalog.new()
	slow.on("GET /periods/medieval/catalog", func(path: String) -> Dictionary:
		return {"status": 400, "body": "3 já existe"} if "?packs=" in path else {"status": 200, "body": {"professionIds": [3], "professionNames": {"3": "Oleiro"}}})
	slow.routes.merge(wizard.api.transport.routes)
	wizard.api.transport = slow
	slow.held = "/catalog"

	wizard.select_period("medieval") # sem esperar: os nomes ficam no caminho
	await tree.process_frame
	check("Carregando" in wizard.period_info.text, "ainda carregando")
	slow.held = ""
	wizard.pack_picker.boxes["farol"].button_pressed = true
	await tree.process_frame
	slow.released.emit()
	await tree.process_frame
	eq(wizard.professions, {3: "Oleiro"})
	check("Oleiro" in wizard.period_info.text and not "Carregando" in wizard.period_info.text, wizard.period_info.text)
	wizard.free()
