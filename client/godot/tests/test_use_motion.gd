extends "res://tests/test_base.gd"
## #315: cada uso do catálogo da casa tem a animação própria no corpo, na peça (lugar e giro do catálogo), para o NPC e para o corpo do jogador.

const Anim := preload("res://Scenes/animation_catalog.gd")
const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const BodyBusy := preload("res://Scenes/body_busy.gd")
const BodyPose := preload("res://Scenes/body_pose.gd")
const LoadSpot := preload("res://Scenes/load_spot.gd")
const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")
const UseAnchor := preload("res://Scenes/use_anchor.gd")

const IDLE := 5
const SLEEP := 1
const DIRS: Array[Vector2i] = [Vector2i(0, -1), Vector2i(-1, 0), Vector2i(1, 0), Vector2i(0, 1)]


## As peças de verdade da casa (home-life.json e home-build.json), com os usos.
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
	var faith := FileAccess.open("res://../../scenarios/catalog/faith.json", FileAccess.READ) # #305: rezar é um uso a mais da cadeira
	var extra: Dictionary = JSON.parse_string(faith.get_as_text()).ObjectUses
	for descriptor in out:
		descriptor.uses.append_array(extra.get(descriptor.id, []))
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


func _settle(actor, seconds: float = 1.5) -> void:
	NpcActor.frozen = false
	var t := 0.0
	while t < seconds:
		actor.advance(0.05)
		t += 0.05


func test_every_use_of_the_home_catalog_has_its_own_animation() -> void:
	var seen := 0
	for descriptor in _catalog():
		for use in descriptor.uses:
			seen += 1
			var pose := String(use.get("pose", ""))
			check(UseMotion.has(pose), "%s/%s: pose '%s' sem animação própria (cairia no fallback)" % [descriptor.id, use.id, pose])
			if use.get("poseFallback") != null:
				check(String(use.poseFallback) in Anim.POSES, "%s/%s: o fallback é uma pose base do cliente antigo" % [descriptor.id, use.id])
			elif not pose in Anim.POSES:
				failures.append("%s/%s: pose nova sem poseFallback" % [descriptor.id, use.id])
	check(seen >= 30, "o catálogo da casa foi lido (%d usos)" % seen)


func test_each_use_puts_the_body_in_its_pose_on_the_piece() -> void:
	for descriptor in _catalog():
		for use in descriptor.uses:
			var view := _view(descriptor, [_occupant(7, IDLE, descriptor.id, use.id)])
			var actor = view.occupant_nodes[7]
			var pose := String(use.pose)
			var tag := "%s/%s (%s)" % [descriptor.id, use.id, pose]
			_settle(actor)
			eq(actor.pose, pose, tag + ": a pose do catálogo")
			var slot: Dictionary = view._use_slots[String(descriptor.id)][0]
			var size: Vector2i = view._footprints[String(descriptor.id)]
			var expected := Vector3(clampf(Grid.units(float(use.slot[0])), -size.x / 2.0 + 0.04, size.x / 2.0 - 0.04), 0.0,
				clampf(Grid.units(float(use.slot[1])), -size.y / 2.0 + 0.04, size.y / 2.0 - 0.04))
			check(actor.position.distance_to(slot.base + expected) < 0.01, tag + ": no lugar do uso em unidades (%s)" % str(actor.position - slot.base))
			check(is_equal_approx(actor.rotation.y, deg_to_rad(float(use.get("facing", 0.0)))), tag + ": virado como o catálogo manda")
			var rig = actor._rig
			check(rig != null and rig.active, tag + ": dentro da casa o corpo é o articulado")
			match UseMotion.base_of(pose):
				UseMotion.SIT:
					# #589: o quadril assenta no topo MEDIDO do assento desenhado sob ele (não numa altura fixa de 45 cm)
					var k: float = Grid.cell_meters * actor.scale.y
					var seat: Dictionary = UseAnchor.top_under(actor.use_boxes, -0.12, 0.12, -0.1, 0.1, BodyPose.HIP_Y * k * 1.6, UseMotion.SEAT_COVER)
					check(float(seat.top) > 0.0, tag + ": o assento sob o quadril foi medido na peça")
					var hip: float = float(seat.top) / k + UseMotion.PELVIS_LOW
					check(rig.sit_w > 0.9, tag + ": sentado (pés à frente pelo IK)")
					check(absf(rig._pelvis.position.y - hip) < 0.03, tag + ": quadril na altura do assento (%.3f, esperado %.3f)" % [rig._pelvis.position.y, hip])
				UseMotion.LIE:
					check(actor._body.rotation.x < -1.3, tag + ": deitado")
				UseMotion.TUB:
					check(absf(actor._body.rotation.y - PI / 2.0) < 0.1, tag + ": ao comprido da banheira")
					var hip_world: Vector3 = actor.to_global(actor._body.position + actor._body.basis * Vector3(0, BodyPose.HIP_Y, 0))
					var tub_center: Vector3 = view._piece_nodes[0].to_global(view._piece_nodes[0].get_node("Body").position)
					check(Vector2(hip_world.x - tub_center.x, hip_world.z - tub_center.z).length() < 0.3, tag + ": dentro da banheira")
				UseMotion.KNEEL: # #322: o vômito ajoelha diante do vaso (lugar e giro do dado do uso)
					check(absf(rig._pelvis.position.y - UseMotion.kneel_hip(actor)) < 0.04, tag + ": de joelhos (%.3f)" % rig._pelvis.position.y)
				_:
					# #589: em pé sobre o chão sob os pés (o piso, o fundo do box): o quadril na altura de quem está de pé ali (o tronco pode
					# inclinar no quadril para a mão alcançar a peça, mas as pernas seguem em pé)
					check(rig.sit_w < 0.05 and absf(rig._pelvis.position.y - (BodyPose.HIP_Y + rig.floor_lift)) < 0.05,
						tag + ": em pé (quadril %.3f, chão %.3f)" % [rig._pelvis.position.y, rig.floor_lift])
			if UseMotion.drawn_here(pose):
				for i in 2:
					if float(rig._ik_w[i]) > 0.5:
						var hand: Vector3 = actor.to_local(rig._hands[i].global_position)
						check(hand.distance_to(rig._ik_target[i]) < 0.06, tag + ": a mão %d alcança o alvo no móvel (falta %.3f)" % [i, hand.distance_to(rig._ik_target[i])])
			view.free()


func test_the_hands_work_the_piece_in_a_loop() -> void:
	for pair in [["stove", "cook"], ["sink", "dishes"], ["computer", "browse"], ["shower", "shower"]]:
		var descriptor: Dictionary = _catalog().filter(func(d): return d.id == pair[0])[0]
		var view := _view(descriptor, [_occupant(7, IDLE, pair[0], pair[1])])
		var actor = view.occupant_nodes[7]
		_settle(actor)
		var before: Vector3 = actor._rig._hands[1].global_position
		_settle(actor, 0.2)
		check(actor._rig._hands[1].global_position.distance_to(before) > 0.004, "%s/%s: a mão mexe (panela, louça, teclado, cabelo)" % pair)
		view.free()


func test_the_engine_pose_becomes_the_player_body_animation() -> void:
	var busy := BodyBusy.new()
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(3, Vector2i(2, 2), IDLE, null)
	for descriptor in _catalog():
		for use in descriptor.uses:
			var pose := String(use.pose)
			busy.note_pose({"busy": {"action": "use", "totalMs": 60000, "remainingMs": 60000, "use": use.id, "label": use.name, "phase": "do",
				"pose": pose, "slotFx": 2.5, "slotFy": 2.5, "facing": float(use.get("facing", 0.0))}}, 0.0, 1.0)
			var motion := UseMotion.for_kind(busy.kind())
			eq(motion, pose if UseMotion.drawn_here(pose) else "", "%s/%s: a tarefa do motor escolhe a animação" % [descriptor.id, use.id])
			actor.set_use_motion(motion)
			if motion != "":
				eq(actor.base_pose(), pose, "%s/%s: o corpo do jogador faz a pose do uso" % [descriptor.id, use.id])
	busy.note_pose({"busy": {"action": "use", "totalMs": 1, "remainingMs": 1, "use": "cook", "label": "Cozinhar", "phase": "walk", "pose": "cook"}}, 0.0, 1.0)
	eq(UseMotion.for_kind(busy.kind()), "", "andando até a peça: sem animação de uso")
	actor.set_use_motion("")
	eq(actor.base_pose(), actor.pose, "acabou: volta à pose do motor")
	actor.free()


func test_a_nap_on_the_sofa_dozes_seated_with_closed_eyes() -> void:
	var sofa: Dictionary = _catalog().filter(func(d): return d.id == "sofa")[0]
	var view := _view(sofa, [_occupant(7, SLEEP, "sofa", "relax")])
	var actor = view.occupant_nodes[7]
	_settle(actor)
	eq(actor.pose, "doze", "#314: quem dorme no assento cochila sentado")
	check(actor._rig.sit_w > 0.9, "sentado")
	check(actor._zzz != null and actor._zzz.visible, "o z de quem dorme")
	view.free()


func test_two_in_a_double_bed_lie_side_by_side_lower_id_on_the_left() -> void:
	var bed: Dictionary = _catalog().filter(func(d): return d.id == "bed")[0]
	var view := _view(bed, [_occupant(9, SLEEP, "bed"), _occupant(4, SLEEP, "bed")])
	var left: Vector3 = view.occupant_nodes[4].position
	var right: Vector3 = view.occupant_nodes[9].position
	check(absf((right - left).length() - 2.0 * Grid.units(InteriorView.BED_SIDE_M)) < 0.01, "cada um no seu lado (%s)" % str(right - left))
	check(right.x > left.x, "o de menor id à esquerda (giro 0)")
	view.free()


func test_arriving_at_the_chair_walks_in_turns_and_sits_then_stands_up() -> void:
	var chair: Dictionary = _catalog().filter(func(d): return d.id == "chair")[0]
	var view := _view(chair, [_occupant(7, IDLE)], 0)
	var actor = view.occupant_nodes[7]
	actor.rotation.y = PI
	_settle(actor, 0.3)
	view.set_occupants([_occupant(7, IDLE, "chair", "meal")])
	check(actor.is_moving(), "chega andando, não aparece na cadeira")
	_settle(actor, 0.25)
	check(actor._rig.sit_w < 0.5, "ainda não sentou no meio do caminho")
	_settle(actor, 1.5)
	check(not actor.is_moving(), "chegou")
	check(absf(wrapf(actor.rotation.y, -PI, PI)) < 0.05, "virou para onde a cadeira manda")
	check(actor._rig.sit_w > 0.9, "sentou")
	view.set_occupants([_occupant(7, IDLE)])
	_settle(actor, 0.1)
	check(actor._rig.sit_w > 0.1, "levanta sem estalo")
	_settle(actor, 1.0)
	check(actor._rig.sit_w < 0.05, "em pé de novo")
	view.free()


## #320: o corpo do motor (`body`: caído ou acudindo) com a pose dele.
func _bodied(npc: int, cell: Vector2i, pose: String, with: int = -1) -> Dictionary:
	var occupant := _occupant(npc, IDLE)
	occupant["localCell"] = {"x": cell.x, "y": cell.y}
	occupant["body"] = {"state": "fainted" if pose == "fallen" else "aiding", "label": "Desmaiado", "pose": pose, "with": with if with >= 0 else null}
	return occupant


func test_a_fainted_body_falls_on_the_floor_where_it_was_not_like_sleeping() -> void:
	var chair: Dictionary = _catalog().filter(func(d): return d.id == "chair")[0]
	var plain := _occupant(7, IDLE)
	plain["localCell"] = {"x": 4, "y": 4}
	var view := _view(chair, [plain])
	var actor = view.occupant_nodes[7]
	actor.position += Vector3(0.2, 0, -0.15) # andava dentro da célula
	actor.rotation.y = 1.1
	_settle(actor, 0.3)
	var was: Vector3 = actor.position
	view.set_occupants([_bodied(7, Vector2i(4, 4), "fallen")])
	_settle(actor)
	eq(actor.pose, "fallen", "a pose do motor")
	check(actor.position.distance_to(was) < 0.01, "cai onde estava, sem saltar para o meio da célula (%s)" % str(actor.position - was))
	check(absf(wrapf(actor.rotation.y - 1.1, -PI, PI)) < 0.05, "virado como vinha")
	var spine: Vector3 = actor._body.basis.y.normalized()
	check(absf(spine.y) < 0.2, "deitado (a coluna na horizontal)")
	check(absf(actor._body.basis.z.normalized().y) < 0.97, "meio virado de lado, não de barriga para cima como quem dorme")
	check(actor._body.position.y < 0.2, "no chão, não na altura da cama (%.3f)" % actor._body.position.y)
	check(actor._zzz == null or not actor._zzz.visible, "desmaiado não ronca: sem o z de quem dorme")
	check(actor._bed == null or not actor._bed.visible, "sem a cama do NPC")
	check(actor._blink < 0.2, "olhos fechados")
	check(not actor._legs[0].rotation.is_equal_approx(actor._legs[1].rotation), "uma perna dobrada, a outra esticada (largado)")
	view.free()


## #1461: o posto de trabalho é a célula do móvel: quem cai ali fica no chão ao lado dele, à vista, e não dentro da peça; e não muda de lugar depois.
func test_who_falls_at_the_piece_lies_on_the_free_floor_beside_it() -> void:
	var table: Dictionary = _catalog().filter(func(d): return d.id == "table")[0]
	for alive_before: bool in [true, false]:
		var plain := _occupant(7, IDLE)
		plain["localCell"] = {"x": 2, "y": 2}
		var fallen := _bodied(7, Vector2i(2, 2), "fallen")
		var view := _view(table, [plain if alive_before else fallen])
		view.set_occupants([fallen])
		var actor = view.occupant_nodes[7]
		_settle(actor)
		var ground := func() -> Rect2: return LoadSpot.ground(LoadSpot.body_part("fallen"), Vector2(actor.position.x, actor.position.z), actor.rotation.y, actor.scale.x)
		var things: Array = view.furniture_near(Vector2(12.5, 12.5), 3.0, 1.0, 0)
		check(not things.is_empty(), "a mesa está na sala")
		check(things.all(func(rect: Rect2) -> bool: return not rect.intersects(ground.call())), "o corpo não fica dentro da mesa (%s, mesa %s)" % [ground.call(), things])
		check(Rect2(10, 10, 6, 6).encloses(ground.call()), "nem atravessa a parede")
		check(Vector2(actor.position.x - 12.5, actor.position.z - 12.5).length() < 2.1, "cai ali mesmo")
		var was: Vector3 = actor.position
		view.set_occupants([fallen])
		_settle(actor, 0.3)
		check(actor.position.distance_to(was) < 0.01, "e fica onde caiu")
		view.set_occupants([plain])
		_settle(actor)
		actor.place(Vector3(12.5, actor.position.y, 12.5))
		view.set_occupants([fallen])
		_settle(actor)
		check(things.all(func(rect: Rect2) -> bool: return not rect.intersects(ground.call())), "levantou e caiu de novo ali: outra vez ao lado da mesa")
		view.free()


## #1461: quem morre encostado na parede cabe inteiro na sala, virado para qualquer lado: a cabeça não some dentro dela.
func test_who_falls_by_the_wall_fits_in_the_room() -> void:
	var table: Dictionary = _catalog().filter(func(d): return d.id == "table")[0]
	for turn in 4:
		var plain := _occupant(7, IDLE)
		plain["localCell"] = {"x": 0, "y": 5}
		var view := _view(table, [plain])
		var actor = view.occupant_nodes[7]
		actor.rotation.y = turn * PI / 2.0
		view.set_occupants([_bodied(7, Vector2i(0, 5), "fallen")])
		_settle(actor)
		var ground: Rect2 = LoadSpot.ground(LoadSpot.body_part("fallen"), Vector2(actor.position.x, actor.position.z), actor.rotation.y, actor.scale.x)
		check(Rect2(10, 10, 6, 6).encloses(ground), "lado %d: o corpo cabe na sala (%s)" % [turn, ground])
		check(Vector2(actor.position.x - 10.5, actor.position.z - 15.5).length() < 2.1, "cai ali mesmo")
		view.free()


## #600: quem acode ou cai vindo de outro andar aparece no andar do motor: nenhum deslize em linha reta através do piso.
func test_who_comes_from_another_floor_to_aid_or_falls_does_not_glide_through_the_floor() -> void:
	var chair: Dictionary = _catalog().filter(func(d): return d.id == "chair")[0]
	var fallen := _bodied(7, Vector2i(3, 4), "fallen")
	for pose in ["kneel", "fallen"]:
		var view := _view(chair, [fallen, _occupant(9, IDLE)])
		var other = view.occupant_nodes[9]
		_settle(other, 0.3)
		other.place(Grid.to_world(Vector2i(14, 14), Grid.floor_height())) # em cima da célula (4, 4) da casa, que começa em (10, 10)
		view.set_occupants([fallen, _bodied(9, Vector2i(4, 4), pose, 7 if pose == "kneel" else -1)])
		check(absf(other.position.y) < 0.05, "%s: já no andar de quem caiu (altura %.2f)" % [pose, other.position.y])
		view.free()


func test_who_aids_kneels_beside_the_fallen_facing_them() -> void:
	var chair: Dictionary = _catalog().filter(func(d): return d.id == "chair")[0]
	var fallen := _bodied(7, Vector2i(3, 4), "fallen")
	var view := _view(chair, [fallen, _occupant(9, IDLE)])
	var helper = view.occupant_nodes[9]
	_settle(helper, 0.3)
	view.set_occupants([fallen, _bodied(9, Vector2i(4, 4), "kneel", 7)])
	check(helper.is_moving(), "corre para acudir (chega andando)")
	_settle(helper, 1.5)
	var down = view.occupant_nodes[7]
	eq(helper.pose, "kneel", "a pose do motor")
	var chest: Vector3 = down.transform * UseMotion.FALLEN_CHEST
	var flat := Vector2(chest.x - helper.position.x, chest.z - helper.position.z)
	check(absf(flat.length() - UseMotion.KNEEL_REACH * helper.scale.y) < 0.02, "ao lado do peito de quem caiu (%.3f)" % flat.length())
	check(absf(wrapf(helper.rotation.y - atan2(flat.x, flat.y), -PI, PI)) < 0.05, "virado para quem caiu (`with`)")
	var rig = helper._rig
	check(absf(rig._pelvis.position.y - UseMotion.kneel_hip(helper)) < 0.03, "quadril baixo, de joelhos (%.3f)" % rig._pelvis.position.y)
	for i in 2:
		var knee: Vector3 = helper.to_local(rig._knees[i].global_position)
		check(knee.y < 0.07, "o joelho %d no chão (%.3f)" % [i, knee.y])
		var hand: Vector3 = helper.to_local(rig._hands[i].global_position)
		check(hand.distance_to(rig._ik_target[i]) < 0.06, "a mão %d alcança o peito dele (falta %.3f)" % [i, hand.distance_to(rig._ik_target[i])])
	check(helper._body.rotation.x > 0.5, "inclinado sobre ele")
	view.free()


func test_the_player_body_faints_and_aids_by_the_engine_task() -> void:
	var busy := BodyBusy.new()
	for pair in [["faint", "fallen"], ["aid", "kneel"]]:
		busy.note_pose({"busy": {"action": pair[0], "totalMs": 60000, "remainingMs": 60000, "use": pair[0], "label": "x", "phase": "do", "pose": pair[1], "with": 3}}, 0.0, 1.0)
		eq(UseMotion.for_kind(busy.kind(), busy.use_pose), pair[1], "%s: a pose da tarefa do corpo" % pair[0])
	eq(UseMotion.for_kind("faint", "voar"), "", "pose que o cliente não desenha: sem animação própria")


## #427: o uso de consertar (bloco `Repair` do home-life.json) que o servidor põe na peça quebrada: quem conserta ajoelha diante dela, as mãos
## trabalhando; o corpo do jogador faz a mesma pose pela tarefa do motor.
func test_who_repairs_kneels_before_the_piece_with_hands_working() -> void:
	var file := FileAccess.open("res://../../scenarios/catalog/home-life.json", FileAccess.READ)
	var repair: Dictionary = JSON.parse_string(file.get_as_text()).Repair.use
	eq(String(repair.pose), "repair", "o dado do conserto pede a pose de consertar")
	check(UseMotion.drawn_here("repair") and String(repair.poseFallback) in Anim.POSES, "pose própria, com fallback que o cliente antigo conhece")
	var shower: Dictionary = _catalog().filter(func(d): return d.id == "shower")[0].duplicate(true)
	var anchor: Dictionary = shower.uses[0]
	var served := repair.duplicate()
	served["slot"] = anchor.slot
	served["facing"] = anchor.get("facing", 0.0)
	shower.uses.append(served)
	var view := _view(shower, [_occupant(7, IDLE, "shower", "repair")])
	var actor = view.occupant_nodes[7]
	_settle(actor)
	eq(actor.pose, "repair", "a pose de consertar na peça")
	check(absf(actor._rig._pelvis.position.y - UseMotion.kneel_hip(actor)) < 0.04, "de joelhos (%.3f)" % actor._rig._pelvis.position.y)
	var before: Vector3 = actor._rig._hands[1].global_position
	_settle(actor, 0.2)
	check(actor._rig._hands[1].global_position.distance_to(before) > 0.004, "a mão da ferramenta mexe")
	view.free()
	eq(UseMotion.for_kind("use:repair"), "repair", "o corpo do jogador conserta com a mesma pose")
