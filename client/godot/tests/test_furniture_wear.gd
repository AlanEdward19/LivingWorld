extends "res://tests/test_base.gd"
## #424 no cliente: o móvel gasto ou quebrado pelo uso é desenhado só do que o motor diz (`food.account.wear`): a peça quebrada ganha a etiqueta do conserto e não
## solta o efeito do uso (o chuveiro queimado não solta vapor), a gasta ganha as marcas do uso, e o painel O diz o nome da parte e quanto da vida já foi.

const CareerPanel := preload("res://Scenes/career_panel.gd")
const HomeWearMarks := preload("res://Scenes/render/home_wear_marks.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const UseFx := preload("res://Scenes/render/use_fx.gd")


func _descriptors() -> Dictionary:
	var file := FileAccess.open("res://../../scenarios/catalog/home-life.json", FileAccess.READ)
	var out := {}
	for descriptor in JSON.parse_string(file.get_as_text()).Objects:
		out[String(descriptor.id)] = descriptor
	return out


func _home(pieces: Array) -> Node3D:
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
		"rooms": [{"rooms": [{"kind": "banheiro", "cells": room}], "walls": [], "doors": []}], "occupants": [],
		"objects": {"format": 1, "catalog": catalog, "furniture": furniture}}, Vector2i(10, 10), ActionLabels.new(), 3)
	return view


func _food(wear: Array) -> Dictionary:
	return {"items": [], "account": {"storage": "fridge", "broken": wear.filter(func(w): return w.broken).map(func(w): return w.object), "wear": wear}}


func test_the_wear_state_reads_the_engine_list_by_piece() -> void:
	var state := HomeWearMarks.state_of(_food([{"piece": 2, "object": "shower", "name": "a resistência do chuveiro", "wear": 1.02, "worn": true, "broken": true},
		{"piece": 5, "object": "sofa", "name": "o sofá", "wear": 0.7, "worn": true, "broken": false}]))
	eq(state, {2: "broken", 5: "worn"}, "a quebrada e a gasta, pelo índice da peça")
	eq(HomeWearMarks.state_of({"items": [], "account": {"storage": "fridge"}}), {}, "sem `wear` (motor antigo): nada")
	eq(HomeWearMarks.state_of(null), {}, "sem a conta: nada")


func test_a_broken_shower_gets_the_repair_tag_and_no_steam_and_a_worn_sofa_the_marks_of_use() -> void:
	var home := _descriptors()
	var view := _home([[home.shower, Vector2i(1, 1)], [home.sofa, Vector2i(4, 3)]])
	view.set_food(_food([{"piece": 0, "object": "shower", "name": "a resistência do chuveiro", "wear": 1.0, "worn": true, "broken": true},
		{"piece": 1, "object": "sofa", "name": "o sofá", "wear": 0.7, "worn": true, "broken": false}]), [], 1.0)
	var marks: Dictionary = view.wear_marks()
	check(marks.get("0:tag", false), "o chuveiro queimado tem a etiqueta do conserto")
	check(marks.get("1:worn", false) and not marks.has("1:tag"), "o sofá gasto tem as marcas do uso, sem etiqueta")
	var shower: Node3D = view._piece_nodes[0]
	check(shower.has_meta("fx"), "o chuveiro solta vapor no uso (#306)")
	view._in_use = {0: "shower"}
	view.set_food(_food([{"piece": 0, "object": "shower", "name": "a resistência do chuveiro", "wear": 1.0, "worn": true, "broken": false}]), [], 2.0)
	check(UseFx.is_active(shower.get_meta("fx")), "inteiro e em uso: o vapor sai")
	view.set_food(_food([{"piece": 0, "object": "shower", "name": "a resistência do chuveiro", "wear": 1.0, "worn": true, "broken": true}]), [], 2.5)
	check(not UseFx.is_active(shower.get_meta("fx")), "queimado e em uso: banho frio, sem vapor")
	view.set_food(_food([]), [], 3.0)
	marks = view.wear_marks()
	check(not marks.get("0:tag", true) and not marks.get("1:worn", true), "consertado e trocado: as marcas somem")
	view.free()


func test_the_panel_names_the_broken_part_and_says_how_worn_a_piece_is() -> void:
	var view := {"food": _food([{"piece": 2, "object": "shower", "name": "a resistência do chuveiro", "wear": 1.02, "worn": true, "broken": true},
		{"piece": 5, "object": "stove", "name": "o fogão", "wear": 0.72, "worn": true, "broken": false}])}
	var pantry := CareerPanel.pantry_lines(view)
	check("⚠ A resistência do chuveiro quebrou: o técnico vem consertar" in pantry, "a parte quebrada pelo nome do dado")
	check("O fogão: gasto, 72% da vida já usada" in pantry, "o fogão gasto e quanto")
	var lamp := CareerPanel.pantry_lines({"food": _food([{"piece": 3, "object": "lamp", "name": "a lâmpada do abajur", "wear": 1.0, "worn": false, "broken": true, "run": "lit"}])})
	check("⚠ A lâmpada do abajur queimou: o cômodo fica escuro até trocar a lâmpada" in lamp, "#428: a lâmpada queima e a casa troca, sem técnico")


func test_the_marks_follow_the_model_torn_sofa_sunken_mattress_cold_stove_and_burnt_lamp() -> void:
	var home := _descriptors()
	var view := _home([[home.sofa, Vector2i(1, 1)], [home.bed, Vector2i(4, 1)], [home.stove, Vector2i(1, 4)], [home.lamp, Vector2i(6, 4)]])
	view.set_food(_food([{"piece": 0, "object": "sofa", "name": "o sofá", "wear": 0.9, "worn": true, "broken": false},
		{"piece": 1, "object": "bed", "name": "o colchão", "wear": 0.7, "worn": true, "broken": false},
		{"piece": 2, "object": "stove", "name": "o fogão", "wear": 1.1, "worn": true, "broken": true},
		{"piece": 3, "object": "lamp", "name": "a lâmpada do abajur", "wear": 1.0, "worn": false, "broken": true, "run": "lit"}]), [], 1.0)
	var marks: Dictionary = view.wear_marks()
	var nodes: Dictionary = view._wear_nodes
	eq(String(nodes["0:worn"].name), "WearTorn", "o sofá gasto rasga (a espuma no assento), não a mancha genérica")
	eq(String(nodes["1:worn"].name), "WearSag", "o colchão gasto afunda no meio")
	check(marks.get("2:broken", false) and marks.get("2:tag", false), "o fogão quebrado: as bocas sem chama e a etiqueta do conserto")
	check(marks.get("3:broken", false) and marks.get("3:tag", false), "a lâmpada queimada: a cúpula escura e a etiqueta")
	check(not marks.has("3:worn"), "a lâmpada não ganha manchas de uso: só queima")
	view.set_food(_food([{"piece": 2, "object": "stove", "name": "o fogão", "wear": 0.6, "worn": true, "broken": false}]), [], 2.0)
	marks = view.wear_marks()
	check(not marks.get("2:broken", true) and marks.get("2:worn", false), "consertado e ainda velho: volta a ter chama, segue gasto")
	check(not marks.get("3:broken", true) and not marks.get("0:worn", true) and not marks.get("1:worn", true), "a lâmpada trocada e os móveis novos: as marcas somem")
	view.free()
