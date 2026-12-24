extends "res://tests/test_base.gd"
## #46: os editores do criador no cliente: a planta que se desenha, o poder montado do catálogo do servidor, o tipo de prédio próprio e os modelos.

const WorldEditor := preload("res://Scenes/world_editor.gd")
const PlanDraft := preload("res://Scenes/creator/plan_draft.gd")
const PlanEditor := preload("res://Scenes/creator/plan_editor.gd")
const PowerEditor := preload("res://Scenes/creator/power_editor.gd")
const PowerToken := preload("res://Scenes/creator/power_token.gd")
const FamilyBuilder := preload("res://Scenes/family_builder.gd")
const JsonRaw := preload("res://Contract/json_raw.gd")
const PackPicker := preload("res://Scenes/menu/pack_picker.gd")
const TemplateShelf := preload("res://Scenes/creator/template_shelf.gd")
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
	eq(draft.door_cell(), Vector2i(1, 7), "a porta da frente continua na frente, fora do canto (ali o servidor a recusa)")
	for row in draft.block().Floors[0].Rows:
		eq(String(row).length(), 3, "linhas do mesmo tamanho")


## Mudar o tamanho não troca a porta de parede, não a deixa no canto (o servidor recusa) e não deixa a escada fora do desenho.
func test_resizing_keeps_the_door_on_its_wall_and_the_stair_on_the_floor() -> void:
	var draft := PlanDraft.new()
	for case in [[Vector2i(0, 2), Vector2i(8, 7), Vector2i(0, 2)], [Vector2i(3, 0), Vector2i(8, 7), Vector2i(3, 0)], [Vector2i(5, 2), Vector2i(8, 7), Vector2i(7, 2)],
			[Vector2i(5, 2), Vector2i(4, 3), Vector2i(3, 1)], [Vector2i(3, 4), Vector2i(8, 7), Vector2i(3, 6)], [Vector2i(3, 4), Vector2i(4, 5), Vector2i(2, 4)]]:
		draft.open(PlanDraft.blank(6, 5))
		draft.set_door(case[0])
		draft.resize(case[1].x, case[1].y)
		eq(draft.door_cell(), case[2], "porta em %s, planta de %s" % [case[0], case[1]])
	draft.open(CreatorSteps.HOUSE)
	draft.resize(4, 4)
	check(draft.inside(0, draft.stair_cell()) and draft.stair_cell() != draft.door_cell(), "a escada volta para dentro: %s" % draft.stair_cell())


## "+ Cômodo novo", o uso dele e só então a primeira célula: o uso fica no cômodo novo, e até lá o desenho segue servindo.
func test_the_use_of_a_new_room_can_be_chosen_before_painting_it() -> void:
	var editor := PlanEditor.new()
	tree.root.add_child(editor)
	editor.setup(_api(), SCENARIO, {})
	editor.room_pick.select(1)
	editor.room_pick.item_selected.emit(1)
	editor.kind_pick.select(2)
	editor.kind_pick.item_selected.emit(2)
	eq(editor.draft.block().Floors[0].Rooms, {"a": "sala"}, "sem célula pintada, o cômodo ainda não vai para o desenho")
	eq([editor.room_letter(), editor.kind_pick.get_item_text(editor.kind_pick.selected)], ["b", "Quarto"], "e continua escolhido, com o uso dele")
	editor._on_cell(Vector2i(5, 0), false)
	eq([editor.draft.letter(0, Vector2i(5, 0)), editor.draft.block().Floors[0].Rooms], ["b", {"a": "sala", "b": "quarto"}], "a primeira célula o põe na planta")
	eq(editor.room_pick.get_item_text(editor.room_pick.item_count - 1), "+ Cômodo novo", "e dá para pedir outro")
	editor.room_pick.select(2)
	editor.room_pick.item_selected.emit(2)
	editor.draft.add_floor()
	editor.show_level(1)
	eq(editor.room_letter(), "a", "o que não foi pintado não passa para o outro andar")
	editor.free()


## A cama ocupa duas células: as ferramentas de móvel valem em qualquer uma.
func test_a_piece_answers_on_every_cell_it_covers() -> void:
	var editor := PlanEditor.new()
	tree.root.add_child(editor)
	editor.setup(_api(), SCENARIO, {})
	editor.choose_tool("piece")
	editor.piece_pick.select(editor.catalog.keys().find("bed"))
	editor._on_cell(Vector2i(2, 1), false)
	editor._on_cell(Vector2i(2, 2), false)
	eq(editor.draft.furniture(), [{"Id": "bed", "Floor": 0, "X": 2, "Y": 1, "Facing": 90}], "o clique nos pés gira a cama, em vez de pôr outra em cima")
	editor.choose_tool("drop")
	editor._on_cell(Vector2i(3, 1), false)
	eq(editor.draft.furniture(), [], "e tira")
	editor.free()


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


func test_the_plan_is_drawn_with_the_keyboard_alone() -> void:
	var editor := PlanEditor.new()
	tree.root.add_child(editor)
	editor.setup(_api(), SCENARIO, {})
	var closed: Array = []
	editor.cancelled.connect(func(): closed.append(true))
	editor.tool_buttons["erase"].pressed.emit()
	check(editor.canvas.has_focus(), "escolher a ferramenta leva à folha")
	_press(editor.canvas, ["ui_right", "ui_accept"])
	check(not editor.draft.inside(0, Vector2i(1, 0)) and editor.draft.inside(0, Vector2i(0, 0)), "a seta anda e Enter apaga a célula")
	_press(editor.canvas, ["ui_left", "ui_left", "ui_up"])
	eq(editor.canvas.cursor, Vector2i(0, 0), "não sai do desenho")
	editor.choose_tool("wall")
	eq(editor.tool_buttons.keys().filter(func(id): return editor.tool_buttons[id].button_pressed), ["wall"], "uma ferramenta acesa por vez")
	_press(editor.canvas, ["ui_down", "ui_down", "ui_right", "ui_accept"]) # o lado já era o de baixo: anda duas; a direita só escolhe o lado
	eq(editor.draft.edge(0, Vector2i(0, 2), Vector2i(1, 2)), "wall", "a parede no lado escolhido")
	_press(editor.canvas, ["ui_cancel"])
	check(not editor.canvas.has_focus() and closed.is_empty(), "Esc na folha volta às ferramentas, sem perder o desenho")
	editor._unhandled_input(_action("ui_cancel"))
	eq(closed.size(), 1, "fora da folha, Esc fecha")
	editor.free()


func _action(name: String) -> InputEventAction:
	var event := InputEventAction.new()
	event.action = name
	event.pressed = true
	return event


func _press(canvas: Control, names: Array) -> void:
	for name in names:
		canvas._gui_input(_action(name))


# --- poderes -----------------------------------------------------------------------

func test_a_world_whose_powers_come_from_a_pack_is_left_alone() -> void:
	eq(WorldEditor.with_powers(SCENARIO, []), SCENARIO, "criar um poder, tirar e confirmar não grava nada")
	var one := [{"Id": "Mão", "Source": "dom", "Effects": ["npc.health:+5"], "Mode": "Active", "Costs": [], "Reliability": "Guaranteed"}]
	var with_one: String = WorldEditor.with_powers(SCENARIO, one)
	eq(WorldEditor.with_powers(with_one, one), with_one, "sem mudança, o texto é o mesmo")
	eq(WorldEditor.with_powers(with_one, []), SCENARIO, "tirar o último tira o bloco: não sobra `Enabled: false` para brigar com o pacote")
	var cultured := '{"Extraordinary":{"Enabled":true,"Descriptors":[],"CulturalResponses":[{"CultureId":1}]},"Seed":2}'
	eq(JSON.parse_string(WorldEditor.with_powers(WorldEditor.with_powers(cultured, one), [])).Extraordinary, JSON.parse_string(cultured).Extraordinary, "o que não é poder fica")
	for case in [['{"a":1,"b":{"b":2},"c":3}', '{"a":1,"c":3}'], ['{"b":1}', '{}'], ['{"a":"b", "b":[1] }', '{"a":"b" }'], ['{"a":1}', '{"a":1}']]:
		eq(JsonRaw.remove_member(case[0], "b"), case[1], "tira só o membro de " + case[0])

	var picker := PackPicker.new()
	picker.fill([{"id": "vigia", "name": "Vigia do Farol", "description": "", "requires": [], "blocks": ["Extraordinary", "Presentation"], "error": null},
		{"id": "casa", "name": "Casa cheia", "description": "", "requires": [], "blocks": ["Objects"], "error": null}])
	picker.toggle("casa", true)
	eq(picker.names_with("Extraordinary"), "", "pacote sem poder não conta")
	picker.toggle("vigia", true)
	eq(picker.names_with("Extraordinary"), "Vigia do Farol", "o que traz poder é dito pelo nome")
	picker.free()
	var editor := PowerEditor.new()
	tree.root.add_child(editor)
	editor.others = "Vigia do Farol"
	await editor.setup(_api({"error": null}), [])
	editor.remove_power()
	check("Nenhum poder seu; os de Vigia do Farol continuam." in _texts(editor.form), "a tela não diz que o mundo nasce sem poderes")
	editor.free()


## Um mundo cujas origens citam poderes: eles não aparecem para mexer, e nada que a pessoa faz tira um deles do cenário.
func test_the_powers_the_world_itself_uses_are_not_for_editing() -> void:
	var origins := '{"Exposures":[{"Type":"rocha","Threshold":500,"Powers":["sentido"]}], "Artifacts":[{"Id":"aro","Powers":["pele"],"Arrival":{"PerKm2Year":6e-6}}],"Training":[{"Power":"mestre","Skill":0}]}'
	var factory := ["sentido", "pele", "mestre"].map(func(id): return {"Id": id, "Source": "do mundo", "Effects": ["attribute.strength:1.1"], "Mode": "Passive"})
	var world := '{"Seed":1,"Extraordinary":{"Enabled":true,"Descriptors":%s,"Origins":%s}}' % [WorldEditor.emit(factory), origins]
	eq(WorldEditor.read_powers(world), [], "nenhum deles é da pessoa")
	eq(WorldEditor.powers_from(world, "Vigia"), "fábrica, Vigia", "a tela diz de onde vêm")
	eq(WorldEditor.powers_from(SCENARIO, ""), "", "sem poder nenhum, nada a dizer")
	eq(WorldEditor.with_powers(world, []), world, "sem mudança, o texto é o mesmo")
	var one := [{"Id": "Mão", "Source": "dom", "Effects": ["npc.health:+5"], "Mode": "Active"}]
	var with_one: String = WorldEditor.with_powers(world, one)
	eq(JSON.parse_string(with_one).Extraordinary.Descriptors.map(func(p): return p.Id), ["sentido", "pele", "mestre", "Mão"], "o da pessoa se soma")
	eq(WorldEditor.read_powers(with_one), one, "e só ele volta para mexer")
	check(origins in with_one, "as origens ficam no texto em que vieram")
	eq(WorldEditor.with_powers(with_one, []), world, "tirar o da pessoa volta ao cenário de antes, byte a byte")

	var editor := PowerEditor.new()
	tree.root.add_child(editor)
	editor.taken = ["sentido"]
	editor.others = "fábrica"
	await editor.setup(_api({"error": null}), one)
	editor.powers[0].Id = "sentido"
	await editor.check()
	eq(editor.error, "Este mundo já tem um poder chamado “sentido”.", "nome de fábrica não se repete")
	editor.use_template('{"Id":"sentido"}')
	eq(editor.powers.size(), 1, "nem por um modelo")
	editor.remove_power()
	check("Nenhum poder seu; os de fábrica continuam." in _texts(editor.form), "e a tela diz que os de fábrica ficam")
	editor.free()


## O bloco que os mundos do menu trazem de verdade (#697): nenhum poder dele aparece como da pessoa, e as origens saem iguais.
func test_the_menu_world_keeps_its_own_powers_whatever_the_player_does() -> void:
	var menu := FileAccess.get_file_as_string("res://../../scenarios/extraordinary/menu.json")
	eq(WorldEditor.read_powers(menu), [], "nada do menu é da pessoa")
	eq(WorldEditor.factory_powers(menu).size(), JSON.parse_string(menu).Extraordinary.Descriptors.size(), "todos são de fábrica")
	var with_one: String = WorldEditor.with_powers(menu, [{"Id": "Mão", "Source": "dom", "Effects": ["npc.health:+5"], "Mode": "Active"}])
	var raw := JsonRaw.member(JsonRaw.member(menu, "Extraordinary"), "Origins")
	check(raw != "" and raw in with_one, "as origens ficam no texto em que vieram")
	eq(JSON.parse_string(WorldEditor.with_powers(with_one, [])), JSON.parse_string(menu), "tirar o da pessoa volta ao mundo de antes")


## Um valor que a lista do servidor não tem (cenário escrito à mão) aparece como está, e não como "(qualquer)".
func test_a_value_out_of_the_list_of_the_server_stays_in_sight() -> void:
	var editor := PowerEditor.new()
	tree.root.add_child(editor)
	await editor.setup(_api({"error": null}), [{"Id": "Dois", "Source": "dom", "Effects": ["control.possess:Sleep:Work"], "Mode": "Active"}])
	check("Sleep:Work" in _texts(editor.form), "o valor de duas ações")
	eq(editor.powers[0].Effects, ["control.possess:Sleep:Work"], "sem trocar nada")
	editor.free()


func test_the_editor_only_offers_what_the_engine_runs_and_in_portuguese() -> void:
	var editor := PowerEditor.new()
	tree.root.add_child(editor)
	await editor.setup(_api({"error": null}), [{"Id": "Mão", "Source": "dom", "Effects": ["mind.alter-trait:ambition:+5", "control.possess:Sleep"], "Mode": "Active", "Costs": [], "Reliability": "Guaranteed"}])
	eq(PowerEditor.MODES.map(func(m): return m[0]), ["Active", "Passive"], "nada no mundo dispara um Triggered")
	var shown := _texts(editor.form)
	check("Ambição" in shown and "Dormir" in shown, "traço e ação em português")
	var options: Array = []
	for pick in editor.form.find_children("*", "OptionButton", true, false):
		for i in pick.item_count:
			options.append(pick.get_item_text(i))
	check("Amabilidade" in options and "Trabalhar" in options, "nas listas também: %s" % [options])
	check(not options.any(func(t): return t in ["ambition", "agreeableness", "Sleep", "Work"]), "nenhum nome do motor à vista: %s" % [options])
	check(not "Em que hora" in shown, "a condição só vale para o que age sozinho")
	editor.powers[0].Mode = "Passive"
	editor.powers[0]["ManifestationCondition"] = "world:is-night"
	editor.rebuild()
	check("Em que hora" in _texts(editor.form) and "Só à noite" in _texts(editor.form), "e aí se escolhe")
	editor.powers[0].Mode = "Triggered"
	editor.rebuild()
	check("Dispara por um acontecimento (nunca age)" in _texts(editor.form), "o de um cenário escrito à mão fica à vista, sem virar outro")
	eq(editor.powers[0].Mode, "Triggered", "calado, nada muda")
	editor._unhandled_input(_action("ui_accept"))
	var closed: Array = []
	editor.cancelled.connect(func(): closed.append(true))
	editor._unhandled_input(_action("ui_cancel"))
	eq(closed.size(), 1, "Esc fecha")
	editor.free()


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


func test_a_new_workplace_starts_off_the_square_and_off_the_others() -> void:
	var square := Rect2i(26 - 5, 26 - 5, 11, 11)
	var draft := SCENARIO
	var seen: Array = []
	for i in 6:
		var spot: Vector2i = WorldEditor.free_spot(draft)
		var place := Rect2i(spot, Vector2i(WorldEditor.NEW_BUILDING_SIDE, WorldEditor.NEW_BUILDING_SIDE))
		check(not place.intersects(square), "fora do largo: %s" % spot)
		check(not seen.any(func(other): return other.intersects(place)), "longe dos outros: %s" % spot)
		check(Rect2i(0, 0, 52, 52).encloses(place), "dentro do mapa: %s" % spot)
		seen.append(place)
		draft = WorldEditor.with_workplaces(draft, WorldEditor.read_workplaces(draft) + [{"LocationTypeId": 1, "X": spot.x, "Y": spot.y, "MaxVacancies": 6}])


func test_a_broken_template_is_seen_with_the_reason_and_can_only_be_deleted() -> void:
	var api := _api()
	api.transport.on("GET /creator/templates", {"status": 200, "body": [{"id": "1", "kind": "plan", "name": "Boa", "block": "{}"}, {"id": "2", "kind": "", "name": "Modelo estragado 2", "block": "", "error": "o arquivo está estragado"}]})
	var shelf := TemplateShelf.new()
	tree.root.add_child(shelf)
	shelf.api = api
	var used: Array = []
	shelf.used.connect(func(block: String): used.append(block))
	await shelf.load_list()
	check(not shelf.use_button.disabled, "o bom se usa")
	shelf.pick.select(1)
	shelf.pick.item_selected.emit(1)
	eq(shelf.pick.get_item_text(1), "Modelo estragado 2 (estragado)", "o aviso na lista")
	check(shelf.use_button.disabled and "o arquivo está estragado" in shelf.use_button.tooltip_text, "com o motivo, e sem usar")
	shelf.use()
	eq(used, [], "nem pelo código")
	check(not shelf.drop_button.disabled, "mas dá para apagar")
	shelf.free()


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
	var named := '{"Descriptors":{"Ideology":[{"Id":1,"Name":"Ordem","RangeMin":0.50}],"LocationType":[{"Id":2,"Name":"Oficina","Explanation":"ferro"}]},"LocationTypeIds":[]}'
	var more: String = WorldEditor.with_building_type(named, {"id": -1, "name": "Escola"})
	eq(WorldEditor.read_building_types(more).map(func(t): return t.name), ["Escola"], "os nomes de fábrica não são tipos da pessoa")
	eq(JSON.parse_string(more).Descriptors.LocationType, [{"Id": 2.0, "Name": "Oficina", "Explanation": "ferro"}, {"Id": 100.0, "Name": "Escola"}], "e ficam na lista")
	check('"RangeMin":0.50' in more, "o resto dos nomes sai como veio")
	eq(JsonRaw.set_member("{}", "a", "1"), '{"a":1}', "objeto vazio não ganha vírgula")
	var recipe := {"Inputs": {}, "Outputs": {"4": 6.0}, "MaxWorkersPerCycle": 6.0}
	var makes: String = WorldEditor.with_building_type(SCENARIO, {"id": -1, "name": "Tecelagem", "furnishings": [], "rooms": [], "recipe": recipe})
	eq(WorldEditor.read_recipes(makes).get("100"), recipe, "o que produz vai para Recipes, que o motor já lê")
	check('"Recipe":' in WorldEditor.building_type_block(WorldEditor.read_building_types(makes)[0]), "e vai junto no modelo")
	var mine := {"Inputs": {}, "Outputs": {"6": 3.0}, "MaxWorkersPerCycle": 6.0, "Mine": {"DigM3PerWorkerDay": 1.0, "ReachM": 130.0, "StoneUnitsPerM3": 1.0}} # #308
	var digs: String = WorldEditor.with_building_type(SCENARIO, {"id": -1, "name": "Mina do norte", "furnishings": [], "rooms": [], "recipe": mine})
	eq(WorldEditor.read_recipes(digs).get("100"), mine, "«o mesmo que» a mina leva o bloco que cava")
	check('"Mine":' in WorldEditor.building_type_block(WorldEditor.read_building_types(digs)[0]), "também no modelo")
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
	wizard.custom.set_plan(0, PlanDraft.blank(), 0)
	eq(WorldEditor.read_workplaces(wizard.draft)[0].get("MaxVacancies"), 6, "redesenhada sem posto de trabalho, as vagas voltam a ser ditas (senão o mundo não nasce)")
	wizard.custom.set_plan(0, CreatorSteps.SHOP, 3)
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
