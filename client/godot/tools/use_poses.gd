extends Node3D
## #315: galeria dos usos da casa (só captura; nada vai para o jogo). Para cada uso do catálogo (`home-life.json`, `home-build.json`) monta um
## cômodo com a peça de verdade e um ocupante usando-a, como o motor manda (`usingObject`/`usingUse`), e fotografa a pose na peça.
## Uso (janela de verdade, sem API): godot --path client/godot res://tools/use_poses.tscn -- out=<pasta> [only=<peça/uso>]

const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")

const DIRS: Array[Vector2i] = [Vector2i(0, -1), Vector2i(-1, 0), Vector2i(1, 0), Vector2i(0, 1)]

var _out := "/tmp"
var _only := ""


func _ready() -> void:
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("out="):
			_out = arg.substr(4)
		elif arg.begins_with("only="):
			_only = arg.substr(5)
	DirAccess.make_dir_recursive_absolute(_out)
	var env := WorldEnvironment.new()
	env.environment = Environment.new()
	env.environment.background_mode = Environment.BG_COLOR
	env.environment.background_color = Color("2b2f36")
	env.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.environment.ambient_light_color = Color("d9dde6")
	env.environment.ambient_light_energy = 0.75
	add_child(env)
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-55, 30, 0)
	sun.shadow_enabled = true
	add_child(sun)
	NpcActor.frozen = false
	await _run()
	get_tree().quit()


func _descriptors() -> Array:
	var out: Array = []
	for name in ["home-life", "home-build"]:
		var file := FileAccess.open("res://../../scenarios/catalog/%s.json" % name, FileAccess.READ)
		for descriptor in JSON.parse_string(file.get_as_text()).Objects:
			if descriptor.get("uses") is Array and not descriptor.uses.is_empty():
				out.append(descriptor)
	return out


func _view(descriptor: Dictionary, occupants: Array) -> Node3D:
	var cells: Array = []
	var walls: Array = []
	var room: Array = []
	for y in 4:
		for x in 6:
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
			room.append({"x": x, "y": y})
			for d in DIRS:
				var n: Vector2i = Vector2i(x, y) + d
				if n.x < 0 or n.y < 0 or n.x >= 6 or n.y >= 4:
					var a := Vector2i(x, y).min(n)
					var b := Vector2i(x, y).max(n)
					walls.append({"a": {"x": a.x, "y": a.y}, "b": {"x": b.x, "y": b.y}, "material": 1})
	var info := {"building": 9, "floors": 1, "layout": [{"level": 0, "cells": cells, "walls": walls, "doors": []}],
		"rooms": [{"rooms": [{"kind": "sala", "cells": room}], "walls": [], "doors": []}], "occupants": occupants,
		"objects": {"format": 1, "catalog": [descriptor], "furniture": [{"id": descriptor.id, "variation": 0, "floor": 0, "cell": {"x": 2, "y": 0}, "facing": 0}]}}
	var view := InteriorView.new()
	view.catalog = AssetCatalog.load_default()
	add_child(view)
	view.show_interior(info, Vector2i(0, 0), ActionLabels.new(), 3)
	return view


func _occupant(npc: int, action: int, object_id: String, use_id: Variant) -> Dictionary:
	var occupant := {"npc": {"value": npc}, "floor": {"value": 0}, "localCell": {"x": 2, "y": 1}, "action": action, "usingObject": object_id}
	if use_id != null:
		occupant["usingUse"] = use_id
	return occupant


func _body(npc: int, cell: Vector2i, pose: String, with: int) -> Dictionary:
	return {"npc": {"value": npc}, "floor": {"value": 0}, "localCell": {"x": cell.x, "y": cell.y}, "action": 5,
		"body": {"state": {"fallen": "fainted", "retch": "retching", "backache": "backache"}.get(pose, "aiding"), "label": "", "pose": pose, "with": with if with >= 0 else null}}


func _shot(view: Node3D, name: String, focus: Vector3, from: Vector3 = Vector3(1.3, 1.25, 1.9)) -> void:
	var cam := Camera3D.new()
	add_child(cam)
	cam.fov = 40.0
	cam.position = focus + from
	cam.look_at(focus + Vector3(0, 0.3, 0))
	cam.current = true
	view.set_view_direction(cam.position - focus)
	for _i in 75: # ~1,2 s: o corpo chega à pose e as mãos ao alvo
		await get_tree().process_frame
	await RenderingServer.frame_post_draw
	get_viewport().get_texture().get_image().save_png("%s/%s.png" % [_out, name])
	print("shot ", name)
	cam.queue_free()


func _run() -> void:
	var scenes: Array = []
	for descriptor in _descriptors():
		for use in descriptor.uses:
			scenes.append([descriptor, "%s-%s" % [descriptor.id, use.id], [_occupant(7, 5, String(descriptor.id), use.id)]])
		if String(descriptor.id) == "bed":
			scenes.append([descriptor, "bed-casal-dormindo", [_occupant(4, 1, "bed", null), _occupant(9, 1, "bed", null)]])
		if String(descriptor.id) == "sofa":
			scenes.append([descriptor, "sofa-cochilo", [_occupant(7, 1, "sofa", "relax")]])
		if String(descriptor.id) == "chair": # #320: desmaiado no chão e quem acode ajoelhado ao lado
			scenes.append([descriptor, "corpo-desmaio", [_body(4, Vector2i(2, 2), "fallen", -1), _body(9, Vector2i(3, 2), "kneel", 4)]])
			scenes.append([descriptor, "corpo-vomito-rua", [_body(4, Vector2i(2, 2), "retch", -1)]]) # #322: em pé onde parou, curvado, mãos nos joelhos
			scenes.append([descriptor, "corpo-gravida-costas", [_body(4, Vector2i(2, 2), "backache", -1)]]) # #323: a gestante com as mãos na lombar
	for scene in scenes:
		if _only != "" and not String(scene[1]).begins_with(_only):
			continue
		var view := _view(scene[0], scene[2])
		var focus: Vector3 = view.occupant_nodes[4].global_position if String(scene[1]).begins_with("corpo") else view._piece_nodes[0].global_position
		await _shot(view, scene[1], focus)
		if String(scene[1]).begins_with("corpo"): # de lado, para ver o corpo caído inteiro
			await _shot(view, scene[1] + "-lado", focus, Vector3(-0.4, 1.3, -2.1))
		view.queue_free()
		await get_tree().process_frame
