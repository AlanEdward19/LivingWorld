extends "res://tests/test_base.gd"
## #589: nenhuma pose atravessa o chão nem o móvel. Para cada uso do catálogo da casa (a pose e o móvel em que ela se ancora), em corpos
## de alturas diferentes (adulto, adulta, idoso, criança), a malha do corpo não fica abaixo do piso nem dentro das peças do móvel além da
## tolerância de contato (`clip_probe.gd`: 2 cm; tecido cede 5 cm). Também a cama própria, o caído, quem acode e o vômito.

const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ClipProbe := preload("res://Scenes/clip_probe.gd")
const ClipWatch := preload("res://Scenes/clip_watch.gd")
const Grid := preload("res://Scenes/grid.gd")

const IDLE := 5
const SLEEP := 1
const DIRS: Array[Vector2i] = [Vector2i(0, -1), Vector2i(-1, 0), Vector2i(1, 0), Vector2i(0, 1)]
## corpos de alturas diferentes (o motor manda a altura; a pose tem de caber em todas)
const BODIES := [
	{"stage": "Adult", "age": 34, "sex": "Male", "height_cm": 182},
	{"stage": "Adult", "age": 29, "sex": "Female", "height_cm": 158},
	{"stage": "Elder", "age": 74, "sex": "Male", "height_cm": 166},
	{"stage": "Child", "age": 9, "sex": "Female", "height_cm": 128},
]


func _catalog() -> Array:
	var out: Array = []
	for name in ["home-life", "home-build"]:
		var file := FileAccess.open("res://../../scenarios/catalog/%s.json" % name, FileAccess.READ)
		if file == null:
			failures.append("%s.json não encontrado" % name)
			continue
		for descriptor in JSON.parse_string(file.get_as_text()).Objects:
			if descriptor.get("uses") is Array and not descriptor.uses.is_empty():
				out.append(descriptor)
	return out


## Sala 6x6 com contorno, a peça `descriptor` na célula (2, 2) virada para `facing`.
func _view(descriptor: Dictionary, occupants: Array, facing: int = 0) -> Node3D:
	var cells: Array = []
	var walls: Array = []
	var room: Array = []
	for y in 6:
		for x in 6:
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
			room.append({"x": x, "y": y})
			for d in DIRS:
				var n: Vector2i = Vector2i(x, y) + d
				if n.x < 0 or n.y < 0 or n.x >= 6 or n.y >= 6:
					var a := Vector2i(x, y).min(n)
					var b := Vector2i(x, y).max(n)
					walls.append({"a": {"x": a.x, "y": a.y}, "b": {"x": b.x, "y": b.y}, "material": 1})
	var info := {"building": 9, "floors": 1, "layout": [{"level": 0, "cells": cells, "walls": walls, "doors": []}],
		"rooms": [{"rooms": [{"kind": "sala", "cells": room}], "walls": [], "doors": []}], "occupants": occupants,
		"objects": {"format": 1, "catalog": [descriptor], "furniture": [{"id": descriptor.id, "variation": 0, "floor": 0, "cell": {"x": 2, "y": 2}, "facing": facing}]}}
	var view := InteriorView.new()
	view.catalog = AssetCatalog.load_default()
	tree.root.add_child(view)
	view.show_interior(info, Vector2i(10, 10), ActionLabels.new(), 3)
	return view


func _occupant(npc: int, action: int, object_id: Variant = null, use_id: Variant = null) -> Dictionary:
	var occupant := {"npc": {"value": npc}, "floor": {"value": 0}, "localCell": {"x": 2, "y": 3}, "action": action}
	if object_id != null:
		occupant["usingObject"] = object_id
	if use_id != null:
		occupant["usingUse"] = use_id
	return occupant


## As caixas da peça (todas as partes) e das paredes da sala de teste.
func _boxes(view: Node3D) -> Array:
	var out: Array = []
	for piece in view._pieces:
		out.append_array(ClipProbe.boxes_of(piece.node, String(piece.node.name)))
	for wall: AABB in view.wall_boxes():
		out.append(ClipProbe.wall_box(wall))
	return out


## Assenta a pose e confere a malha do corpo em vários instantes do laço do uso (a garfada, a página, o golpe): a pior penetração.
func _worst(view: Node3D, actor, seconds: float = 3.0) -> Dictionary:
	NpcActor.frozen = false
	var boxes := _boxes(view)
	var flat := func(_p: Vector3) -> float: return 0.0
	var worst := {"floor_m": 0.0, "floor_part": "", "box_m": 0.0, "box_name": "", "box_part": "", "at": 0.0}
	var t := 0.0
	while t < seconds:
		actor.advance(0.05)
		t += 0.05
		if t < 1.0: # o corpo ainda chega e assenta (a mistura de pose de 0,28 s e o peso das mãos)
			continue
		var r := ClipProbe.probe(actor, flat, boxes + ClipWatch._own_bed(actor))
		if float(r.floor_m) > float(worst.floor_m):
			worst.floor_m = r.floor_m
			worst.floor_part = r.floor_part
			worst.at = t
		if float(r.box_m) > float(worst.box_m):
			worst.box_m = r.box_m
			worst.box_name = r.box_name
			worst.box_part = r.box_part
			worst.at = t
	return worst


func _say(tag: String, r: Dictionary) -> String:
	return "%s: chão %.1f cm (%s), móvel %.1f cm (%s/%s) em t=%.2f" % [tag, float(r.floor_m) * 100.0, r.floor_part, float(r.box_m) * 100.0, r.box_name, r.box_part, float(r.at)]


func test_every_use_pose_keeps_every_body_out_of_the_floor_and_the_piece() -> void:
	var seen := 0
	for descriptor in _catalog():
		for use in descriptor.uses:
			for b in BODIES.size():
				var view := _view(descriptor, [_occupant(7, IDLE, descriptor.id, use.id)])
				var actor = view.occupant_nodes[7]
				actor.apply_observable(BODIES[b])
				var r := _worst(view, actor)
				seen += 1
				if ClipProbe.clipped(r):
					failures.append(_say("%s/%s (%s) corpo %d" % [descriptor.id, use.id, String(use.pose), b], r))
				view.free()
	check(seen >= 120, "conferiu todas as poses em todos os corpos (%d)" % seen)


## Na rua: andar, parar e voltar a andar em cada ação, em cada corpo, com o rig ligado (câmera perto): nada abaixo do chão.
func test_walking_in_the_street_keeps_every_body_above_the_ground() -> void:
	NpcActor.frozen = false
	var flat := func(_p: Vector3) -> float: return 0.0
	for action in 13:
		for b in BODIES.size():
			var actor := NpcActor.new()
			tree.root.add_child(actor)
			actor.setup(5, Vector2i(0, 0), action, ActionLabels.new())
			actor.apply_observable(BODIES[b])
			actor.set_detail(true)
			var worst := {"floor_m": 0.0, "floor_part": "", "at": 0.0}
			var t := 0.0
			for leg in 6:
				actor.move_to(Vector2i(4 * (leg + 1), leg % 2), [0.3, 1.2, 0.6, 2.4, 0.2, 1.0][leg]) # de corrida a passeio
				for i in 40:
					var dt: float = [0.05, 0.15, 0.1][i % 3] # a multidão refaz a pose a cada 2 a 8 quadros (o passo acumula)
					actor.advance(dt)
					t += dt
					var r := ClipProbe.probe(actor, flat, [])
					if float(r.floor_m) > float(worst.floor_m):
						worst = {"floor_m": r.floor_m, "floor_part": r.floor_part, "at": t}
			if float(worst.floor_m) > 0.0:
				failures.append("rua ação %d corpo %d: %.1f cm abaixo do chão (%s) em t=%.2f pose=%s" % [action, b, float(worst.floor_m) * 100.0, worst.floor_part, float(worst.at), actor.base_pose()])
			actor.free()


## Na rua: cada gesto (pegar do chão, dar, beber, abraçar...) parado e andando, em cada corpo: nada abaixo do chão.
func test_every_street_gesture_keeps_the_body_above_the_ground() -> void:
	NpcActor.frozen = false
	var flat := func(_p: Vector3) -> float: return 0.0
	for kind in ["reach", "give", "drink", "eat", "push", "climb", "talk", "work", "rest", "chop", "hug", "kiss", "laugh", "argue", "plead", "call"]:
		for b in BODIES.size():
			for moving in [false, true]:
				var actor := NpcActor.new()
				tree.root.add_child(actor)
				actor.setup(5, Vector2i(0, 0), 5, ActionLabels.new())
				actor.apply_observable(BODIES[b])
				actor.set_detail(true)
				if moving:
					actor.move_to(Vector2i(8, 0), 2.0)
				var worst := {"floor_m": 0.0, "floor_part": "", "at": 0.0}
				var t := 0.0
				for i in 40:
					if i == 4:
						actor.play_gesture(kind, 1.2)
					actor.advance(0.05)
					t += 0.05
					var r := ClipProbe.probe(actor, flat, [])
					if float(r.floor_m) > float(worst.floor_m):
						worst = {"floor_m": r.floor_m, "floor_part": r.floor_part, "at": t}
				if float(worst.floor_m) > 0.0:
					failures.append("gesto %s corpo %d %s: %.1f cm abaixo do chão (%s) em t=%.2f" % [kind, b, "andando" if moving else "parado", float(worst.floor_m) * 100.0, worst.floor_part, float(worst.at)])
				actor.free()
