extends "res://tests/test_base.gd"
## #323: a gestante parada em pé com dor nas costas (`body` {state: backache, pose: backache}, do dado `Pregnancy.pose`) fica inclinada para trás com as duas
## mãos na lombar, atrás do corpo, e o rótulo do motor no balão; sem a dor, volta à pose da ação.

const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")

const IDLE := 5
const BACKACHE := {"state": "backache", "label": "Dor nas costas", "pose": "backache", "with": null}


func _settle(actor, seconds: float = 1.5) -> void:
	NpcActor.frozen = false
	var t := 0.0
	while t < seconds:
		actor.advance(0.05)
		t += 0.05


func _view(occupants: Array) -> Node3D:
	var cells: Array = []
	var room: Array = []
	for y in 6:
		for x in 6:
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
			room.append({"x": x, "y": y})
	var info := {"building": 9, "floors": 1, "layout": [{"level": 0, "cells": cells, "walls": [], "doors": []}],
		"rooms": [{"rooms": [{"kind": "sala", "cells": room}], "walls": [], "doors": []}], "occupants": occupants,
		"objects": {"format": 1, "catalog": [], "furniture": []}}
	var view := InteriorView.new()
	view.catalog = AssetCatalog.load_default()
	tree.root.add_child(view)
	view.show_interior(info, Vector2i(10, 10), ActionLabels.new(), 3)
	return view


func _occupant(npc: int, body: Variant = null) -> Dictionary:
	var occupant := {"npc": {"value": npc}, "floor": {"value": 0}, "localCell": {"x": 3, "y": 3}, "action": IDLE}
	if body != null:
		occupant["body"] = body
	return occupant


func test_the_pregnant_woman_with_back_pain_stands_leaning_back_with_hands_on_her_lower_back() -> void:
	check(UseMotion.has("backache") and UseMotion.drawn_here("backache"), "a pose tem animação própria")
	var view := _view([_occupant(4)])
	var actor = view.occupant_nodes[4]
	_settle(actor, 0.3)
	view.set_occupants([_occupant(4, BACKACHE)])
	_settle(actor)
	eq(actor.pose, "backache", "a pose do motor manda sobre a da ação")
	check(actor._body.rotation.x < -0.1, "inclinada para trás (%.2f)" % actor._body.rotation.x)
	var rig = actor._rig
	for i in 2:
		var hand: Vector3 = actor.to_local(rig._hands[i].global_position)
		check(hand.z < 0.0, "a mão %d atrás do corpo (%s)" % [i, str(hand)])
		check(hand.y > 0.3 and hand.y < 0.65, "a mão %d na altura da lombar (%.3f)" % [i, hand.y])
	eq(actor.thought_text, "Dor nas costas", "o rótulo do motor no balão")
	view.set_occupants([_occupant(4)])
	_settle(actor)
	check(actor.pose != "backache", "passou: endireita")
	view.free()
