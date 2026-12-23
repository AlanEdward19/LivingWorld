extends "res://tests/test_base.gd"
## #46: os editores do criador no cliente: a planta que se desenha, o poder montado do catálogo do servidor, o tipo de prédio próprio e os modelos.

const WorldEditor := preload("res://Scenes/world_editor.gd")
const PlanDraft := preload("res://Scenes/creator/plan_draft.gd")
const PlanEditor := preload("res://Scenes/creator/plan_editor.gd")
const PowerEditor := preload("res://Scenes/creator/power_editor.gd")
const PowerToken := preload("res://Scenes/creator/power_token.gd")
const FamilyBuilder := preload("res://Scenes/family_builder.gd")
const Wizard := preload("res://Scenes/menu/new_world_wizard.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const CreatorSteps := preload("res://Scenes/dev/creator_steps.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")

const SCENARIO := '{"Width":52,"Height":52,"Seed":2,"InitialPopulation":10,"LocationTypeIds":[1,2],"LocationTypeByProfession":{"1":1,"2":2},"Settlements":[{"Name":"vila","X":26,"Y":26}],"Workplaces":[{"LocationTypeId":1,"X":20,"Y":20,"MaxVacancies":4,"Treasury":9007199254740993,"Stock":{},"Prices":{}}],"Objects":[{"id":"table","name":"Mesa","usePoints":[{"id":"a"}]},{"id":"bed","footprint":[1,2],"usePoints":[{"id":"a"}]},{"id":"well"}],"Furnishings":{"1":["bed"]},"Rooms":{"kinds":[{"id":"sala"},{"id":"quarto"}],"plans":{"1":["quarto"]}}}'
const PRIMITIVES := {"primitives": [
	{"mechanic": "StatEffect", "prefix": "npc.health", "format": "npc.health:<±n>", "kind": "effect", "signed": true, "target": "target", "keys": {}},
	{"mechanic": "Mind", "prefix": "mind.alter-trait:", "format": "mind.alter-trait:<traço>:<±n>", "kind": "effect", "signed": true, "target": "target", "keys": {"traço": ["agreeableness", "ambition"]}},
	{"mechanic": "Transfer", "prefix": "transfer.health", "format": "transfer.health:<n>[:from-target]", "kind": "effect", "signed": false, "target": "target", "keys": {}},
	{"mechanic": "Possess", "prefix": "control.possess", "format": "control.possess[:<ActionType>...]", "kind": "effect", "signed": false, "target": "target", "keys": {"ActionType": ["Sleep", "Work"]}},
	{"mechanic": "Novidade", "prefix": "future.thing:", "format": "future.thing:<x>", "kind": "effect", "signed": false, "target": "target", "keys": {}},
	{"mechanic": "StatCost", "prefix": "carrier.sleep", "format": "carrier.sleep:<n>", "kind": "cost", "signed": false, "target": "carrier", "keys": {}},
	{"mechanic": "Beam", "prefix": "combat.beam", "format": "combat.beam:<tipo>:<alcance m>:<dano>", "kind": "effect", "signed": false, "target": "target", "keys": {}}],
	"genetics": [{"name": "Mode", "type": "choice", "default": "Dominant", "values": ["Dominant", "Recessive"]},
		{"name": "AlleleFrequency", "type": "number", "default": null, "values": null}, {"name": "PolygenicLoci", "type": "integer", "default": 4, "values": null},
		{"name": "TriggerRequiresGenotype", "type": "boolean", "default": false, "values": null}]}


func _api(check_body: Variant = {"error": null, "beds": 1, "workPosts": 2, "usePoints": 3}) -> RefCounted:
	var transport := FakeTransport.new()
	transport.on("GET /creator/templates", {"status": 200, "body": []})
	transport.on("POST /creator/templates", {"status": 200, "body": {}})
	transport.on("POST /creator/check", check_body if check_body is Callable else {"status": 200, "body": check_body})
	transport.on("GET /authoring/extraordinary/primitives", {"status": 200, "body": PRIMITIVES})
	transport.on("POST /worlds/preview", {"status": 200, "body": {"width": 52, "height": 52, "cells": [], "settlements": []}})
	var api := ApiClient.new(transport)
	api.validate_shapes = false
	return api


# --- o desenho ---------------------------------------------------------------------

func test_painting_opening_and_moving_change_only_the_drawing_they_should() -> void:
	var draft := PlanDraft.new()
	draft.open(PlanDraft.blank(6, 5, "sala"))
	eq(draft.block(), {"Floors": [{"Rows": ["aaaaaa", "aaaaaa", "aaaaaa", "aaaaaa", "aaaaaa"], "Rooms": {"a": "sala"}}], "Door": [3, 4]}, "a planta em branco é uma sala com a porta na frente")

	var fresh := draft.free_letter(0)
	for x in range(3, 6):
		draft.paint(0, Vector2i(x, 0), fresh)
	draft.set_kind(0, fresh, "quarto")
	eq(draft.edge(0, Vector2i(3, 0), Vector2i(3, 1)), "wall", "entre dois cômodos há parede sem pedir")
	draft.set_edge(0, Vector2i(3, 0), Vector2i(3, 1), "door")
	eq(draft.edge(0, Vector2i(3, 1), Vector2i(3, 0)), "door", "a porta vale pelos dois lados")
	draft.set_edge(0, Vector2i(0, 3), Vector2i(1, 3), "wall")
	eq(draft.edge(0, Vector2i(0, 3), Vector2i(1, 3)), "wall", "parede solta dentro do cômodo")

	draft.add_floor()
	check(draft.stair_cell() != PlanDraft.NOWHERE and draft.stair_cell() != draft.door_cell(), "o 2º andar já nasce com escada, fora da porta")
	draft.add_piece("bed", 1, Vector2i(5, 0), 0)
	draft.paint(1, Vector2i(5, 0), PlanDraft.OUTSIDE)
	check(not draft.inside(0, Vector2i(5, 0)) and not draft.inside(1, Vector2i(5, 0)), "o contorno é o mesmo em todos os andares")
	eq(draft.furniture().size(), 0, "o móvel sem chão sai junto")
	draft.remove_top_floor()
	check(not draft.block().has("Stair"), "casa térrea não tem escada")

	draft.resize(3, 8)
	eq(draft.size(), Vector2i(3, 8), "encolhe e estica")
	eq(draft.door_cell(), Vector2i(2, 7), "a porta da frente continua na frente")
	for row in draft.block().Floors[0].Rows:
		eq(String(row).length(), 3, "linhas do mesmo tamanho")


func test_the_plan_survives_the_json_of_the_scenario_without_changing() -> void:
	var draft := PlanDraft.new()
	draft.open(JSON.parse_string(WorldEditor.emit(CreatorSteps.HOUSE)))
	eq(WorldEditor.emit(draft.block()), WorldEditor.emit(CreatorSteps.HOUSE), "abrir e fechar dá o mesmo texto")
	draft.data.Floors[0].Rows[0] = "zzzzzz"
	eq(CreatorSteps.HOUSE.Floors[0].Rows[0], "aaabbb", "o editor trabalha numa cópia")


func test_the_editor_asks_the_server_and_only_finishes_a_plan_that_serves() -> void:
	var answers := [{"error": "Plan.Stair: a escada em (9, 0) está solta: ali não há piso"}, {"error": null, "beds": 1, "workPosts": 2, "usePoints": 3}]
	var api := _api(func(_path: String) -> Dictionary: return {"status": 200, "body": answers.pop_front()})
	var editor := PlanEditor.new()
	tree.root.add_child(editor)
	editor.setup(api, SCENARIO, {})
	var got: Array = []
	editor.done.connect(func(plan: Dictionary): got.append(plan))
	await editor.check()
	eq(editor.status.text, "A escada em (9, 0) está solta: ali não há piso", "o motivo do servidor, sem o caminho do campo")
	check(editor.done_button.disabled, "não se conclui")
	editor.finish()
	eq(got, [], "nem pelo atalho")

	editor.choose_tool("piece")
	editor.piece_pick.select(editor.catalog.keys().find("bed"))
	editor._on_cell(Vector2i(1, 1), false)
	editor._on_cell(Vector2i(1, 1), false)
	eq(editor.draft.furniture(), [{"Id": "bed", "Floor": 0, "X": 1, "Y": 1, "Facing": 90}], "põe o móvel e o segundo clique gira")
	await editor.check()
	check("Dormem aqui: 1" in editor.counts.text and "Trabalham aqui: 2" in editor.counts.text, "o que a planta dá, contado pelo servidor")
	editor.finish()
	eq(got.size(), 1, "agora serve")
	eq(api.transport.bodies["POST /creator/check"].back(), {"kind": "plan", "block": WorldEditor.emit(got[0]), "scenarioJson": SCENARIO}, "conferida com o rascunho do mundo")
	eq(editor.catalog.keys(), ["table", "bed"], "só os móveis de casa do lugar (o poço não)")
	editor.free()


func test_clicking_near_a_line_picks_the_wall_and_in_the_middle_the_cell() -> void:
	var editor := PlanEditor.new()
	tree.root.add_child(editor)
	editor.setup(_api(), SCENARIO, {})
	editor.canvas.size = Vector2(480, 420)
	var at: Dictionary = editor.canvas.layout()
	var middle: Vector2 = at.origin + Vector2(2.5, 1.5) * at.side
	eq(editor.canvas.cell_at(middle), Vector2i(2, 1), "a célula do meio")
	eq(editor.canvas.edge_at(middle).size(), 0, "longe das linhas não há aresta")
	eq(editor.canvas.edge_at(at.origin + Vector2(2.95, 1.5) * at.side), [Vector2i(2, 1), Vector2i(3, 1)] as Array[Vector2i], "perto da linha, a aresta")
	editor.choose_tool("wall")
	editor._on_edge(Vector2i(2, 1), Vector2i(3, 1))
	eq(editor.draft.edge(0, Vector2i(2, 1), Vector2i(3, 1)), "wall", "põe")
	editor._on_edge(Vector2i(2, 1), Vector2i(3, 1))
	eq(editor.draft.edge(0, Vector2i(2, 1), Vector2i(3, 1)), "", "e o segundo clique tira")
	editor.free()


# --- poderes -----------------------------------------------------------------------

func test_tokens_are_built_and_read_from_the_format_the_server_gives() -> void:
	for case in [["npc.health:-15", "npc.health", ["-15"]], ["mind.alter-trait:ambition:+5", "mind.alter-trait:", ["ambition", "+5"]],
			["transfer.health:4", "transfer.health", ["4", ""]], ["transfer.health:4:from-target", "transfer.health", ["4", ":from-target"]],
			["control.possess", "control.possess", [""]], ["control.possess:Sleep", "control.possess", ["Sleep"]], ["combat.beam:heat:30:12", "combat.beam", ["heat", "30", "12"]], ["future.thing:a.b", "future.thing:", ["a.b"]]]:
		var known: Dictionary = PowerToken.read(case[0], PRIMITIVES.primitives, "effect")
		eq(known.primitive.prefix, case[1], "a primitiva de " + case[0])
		eq(known.values, case[2], "os valores de " + case[0])
		eq(PowerToken.build(known.primitive, known.values), case[0], "volta ao mesmo token")
	eq(PowerToken.build(PRIMITIVES.primitives[0], ["1,5"]), "npc.health:1.5", "vírgula da pessoa vira ponto")
	eq(PowerToken.read("npc.mana:5", PRIMITIVES.primitives, "effect"), {}, "o que o servidor não lista não vira outra coisa")
	eq(PowerToken.label(PRIMITIVES.primitives[4]), "future.thing", "mecânica nova aparece mesmo sem nome bonito")


func test_a_power_made_in_the_editor_goes_to_the_scenario_with_its_costs_and_inheritance() -> void:
	var api := _api({"error": null, "beds": 0, "workPosts": 0, "usePoints": 0})
	var editor := PowerEditor.new()
	tree.root.add_child(editor)
	await editor.setup(api, [])
	eq(editor.powers.size(), 1, "abre com um poder para começar")
	eq(editor.powers[0].Effects, ["npc.health:+5"], "já com um efeito que serve")
	editor.powers[0].Costs.append("carrier.sleep:3")
	editor.powers[0]["Genetics"] = {"Mode": "Recessive", "AlleleFrequency": 0.05}
	editor.rebuild()
	check("Dá sono" in _texts(editor.form), "o custo com nome de gente")
	check("Precisa dos dois lados (recessivo)" in _texts(editor.form), "a herança também")
	await editor.check()
	var got: Array = []
	editor.done.connect(func(powers: Array): got.append(powers))
	editor.finish()
	var draft: String = WorldEditor.with_powers(SCENARIO, got[0])
	check('"Extraordinary":{"Enabled":true,"Descriptors":[{"Id":"Poder 1"' in draft, "o bloco do cenário")
	check('"Costs":["carrier.sleep:3"]' in draft and '"Genetics":{"Mode":"Recessive","AlleleFrequency":0.05}' in draft, "custo e herança")
	eq(WorldEditor.read_powers(draft).size(), 1, "e se lê de volta")
	check("9007199254740993" in draft, "o resto do cenário não é tocado")
	editor.free()


func test_a_token_the_server_refuses_keeps_the_editor_open_and_says_why() -> void:
	var editor := PowerEditor.new()
	tree.root.add_child(editor)
	await editor.setup(_api({"error": "Extraordinary.Descriptors[Mão].Effects: token desconhecido 'npc.mana:5'"}), [{"Id": "Mão", "Source": "dom", "Effects": ["npc.mana:5"], "Mode": "Active", "Reliability": "Guaranteed"}])
	check("npc.mana:5" in _texts(editor.form), "o token que não se conhece fica à vista")
	await editor.check()
	eq(editor.status.text, "Mão: Effects: token desconhecido 'npc.mana:5'", "o motivo do servidor")
	check(editor.done_button.disabled, "não se conclui")
	editor.free()


# --- tipos de prédio, plantas e modelos no rascunho ---------------------------------

func test_an_own_building_type_writes_the_blocks_the_engine_already_reads() -> void:
	var out: String = WorldEditor.with_building_type(SCENARIO, {"id": -1, "name": "Casa de chá", "furnishings": ["table"], "rooms": ["sala"]})
	eq(WorldEditor.read_building_types(out), [{"id": 100, "name": "Casa de chá", "furnishings": ["table"], "rooms": ["sala"], "recipe": {}}], "nome, mobília e cômodos")
	eq(WorldEditor.building_types(out), [1, 2, 100] as Array[int], "entra na lista dos locais de trabalho")
	check('"Furnishings":{"1":["bed"],"100":["table"]}' in out and '"plans":{"1":["quarto"],"100":["sala"]}' in out, "nos blocos de sempre")
	var second: String = WorldEditor.with_building_type(out, {"id": -1, "name": "Escola", "furnishings": [], "rooms": []})
	eq(WorldEditor.read_building_types(second).map(func(t): return t.id), [100, 101], "o segundo tipo tem número próprio")
	var bare: String = WorldEditor.without_building_type(WorldEditor.without_building_type(second, 101), 100)
	check(not '"100"' in bare and WorldEditor.read_building_types(bare).is_empty(), "tirar não deixa sobra")
	var recipe := {"Inputs": {}, "Outputs": {"4": 6.0}, "MaxWorkersPerCycle": 6.0}
	var makes: String = WorldEditor.with_building_type(SCENARIO, {"id": -1, "name": "Tecelagem", "furnishings": [], "rooms": [], "recipe": recipe})
	eq(WorldEditor.read_recipes(makes).get("100"), recipe, "o que produz vai para Recipes, que o motor já lê")
	check('"Recipe":' in WorldEditor.building_type_block(WorldEditor.read_building_types(makes)[0]), "e vai junto no modelo")
	var open_list := SCENARIO.replace('"LocationTypeIds":[1,2]', '"LocationTypeIds":[]')
	var own: String = WorldEditor.with_building_type(open_list, {"id": -1, "name": "Escola"})
	check('"LocationTypeIds":[]' in own and '"Id":100' in own, "lista vazia (qualquer tipo vale) continua vazia: pôr só o novo proibiria os outros")


func test_the_drawn_plan_of_a_workplace_and_of_a_home_go_to_the_scenario() -> void:
	var wizard := Wizard.new()
	wizard.api = _api()
	tree.root.add_child(wizard)
	wizard.draft = SCENARIO
	wizard.professions = {1: "Fazendeiro", 2: "Ferreiro"}
	wizard.custom.sync()
	wizard.custom.set_plan(0, CreatorSteps.SHOP, 3)
	var workplace: Dictionary = WorldEditor.read_workplaces(wizard.draft)[0]
	eq(WorldEditor.emit(workplace.Plan), WorldEditor.emit(CreatorSteps.SHOP), "a planta inteira")
	check(not workplace.has("MaxVacancies"), "as vagas passam a ser os postos da planta")
	check(Kit.find_button(wizard.custom.building_rows, "Planta ✎") != null, "a linha mostra que tem planta própria")
	wizard.custom.set_plan(0, {})
	check(not WorldEditor.read_workplaces(wizard.draft)[0].has("Plan") and WorldEditor.read_workplaces(wizard.draft)[0].has("MaxVacancies"), "e volta à que o jogo escolhe")

	wizard.custom.building_types.apply({"id": -1, "name": "Casa de chá", "furnishings": [], "rooms": []})
	eq(wizard.workplace_name(100), "Casa de chá", "o nome próprio aparece na lista")
	wizard.custom.building_types.move_trade(2, 100)
	eq(WorldEditor.trades_at(wizard.draft, 100), [2] as Array[int], "o ferreiro passa a trabalhar ali")
	wizard.custom.building_types.remove_type(100)
	eq(WorldEditor.trade_place(wizard.draft, 2), 2, "tirar o tipo devolve o ofício ao lugar de antes")

	var family := {"settlement": "", "plan": CreatorSteps.HOUSE, "members": [_person("Ana")]}
	var draft: String = WorldEditor.with_households(wizard.draft, [family])
	eq(WorldEditor.emit(WorldEditor.read_households(draft)[0].plan), WorldEditor.emit(CreatorSteps.HOUSE), "a casa da família também")
	wizard.free()


func test_a_family_from_a_template_is_the_same_text_as_by_hand() -> void:
	var family := {"settlement": "vila", "plan": CreatorSteps.HOUSE, "members": [_person("Ana"), _person("Beto")]}
	var block := WorldEditor.family_block(family)
	check(not "Settlement" in block, "o assentamento é do mundo, não do modelo")
	var used := WorldEditor.family_from_block(block)
	used.settlement = "vila"
	eq(WorldEditor.with_households("{}", [used]), WorldEditor.with_households("{}", [family]), "byte a byte")


func test_the_shelf_saves_with_a_name_and_asks_twice_before_deleting() -> void:
	var api := _api()
	var saved := [{"id": "7", "kind": "family", "name": "Os Lima", "block": WorldEditor.family_block({"settlement": "", "members": [_person("Ana")]})}]
	api.transport.on("GET /creator/templates", func(_p: String) -> Dictionary: return {"status": 200, "body": saved.duplicate()})
	api.transport.on("DELETE /creator/templates/7", func(_p: String) -> Dictionary: saved.clear(); return {"status": 204, "body": null})
	var builder := FamilyBuilder.new()
	builder.api = api
	builder.scenario = SCENARIO
	tree.root.add_child(builder)
	builder.setup([], {1: "Fazendeiro"}, [] as Array[String])
	await builder.shelf.load_list()
	builder.shelf.save()
	check(builder.message.text != "" and not api.transport.bodies.has("POST /creator/templates"), "sem família não há o que guardar")
	builder.shelf.use()
	eq(builder.families.size(), 1, "o modelo entra como família")
	eq(builder.families[0].members[0].name, "Ana", "com as pessoas dele")
	builder.shelf.name_edit.text = "Cópia"
	await builder.shelf.save()
	eq(api.transport.bodies["POST /creator/templates"].back(), {"kind": "family", "name": "Cópia", "block": saved[0].block}, "guarda o mesmo texto")
	await builder.shelf.drop()
	eq(saved.size(), 1, "o primeiro clique só pergunta")
	await builder.shelf.drop()
	eq(saved.size(), 0, "o segundo apaga")
	check(builder.shelf.use_button.disabled, "e a lista fica vazia")
	builder.free()


func _person(name: String) -> Dictionary:
	return {"name": name, "sex": "Female", "age": 30, "profession": 1, "personality": null, "spouse": -1, "mother": -1, "father": -1, "appearance": null, "skills": {}}


## Tudo o que se lê no formulário, com os escolhidos dos seletores.
static func _texts(node: Node) -> String:
	var parts: PackedStringArray = []
	for child in node.get_children():
		if child is OptionButton:
			parts.append(child.get_item_text(child.selected) if child.selected >= 0 else "")
		elif child is Label or child is LineEdit or child is Button:
			parts.append(child.text)
		parts.append(_texts(child))
	return " ".join(parts)
