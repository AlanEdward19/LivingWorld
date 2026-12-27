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
const PlayerBody := preload("res://Scenes/player_body.gd")
const WorldView := preload("res://Scenes/world_view.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")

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
				# o passo de lado que afasta o braço das paredes assenta (não fica preso no limite: o corpo não sai andando do lugar do uso)
				if actor._rig != null:
					check(absf(actor._rig.side_x) < UseMotion.SIDE_MAX - 0.001, "%s/%s corpo %d: o passo de lado assenta (%.3f)" % [descriptor.id, use.id, b, actor._rig.side_x])
				view.free()
	check(seen >= 120, "conferiu todas as poses em todos os corpos (%d)" % seen)


## #592: em todo assento do catálogo, todo adulto que o motor gera (do mais baixo ao mais alto: `GrowthRules`, 3,5 desvios da média de cada
## sexo) senta com a sola no chão (a no máximo 2 cm dele), sem o corpo entrar no assento e com o quadril apoiado nele.
const ADULTS := [["Female", 138], ["Female", 146], ["Female", 159], ["Female", 180], ["Male", 148], ["Male", 160], ["Male", 171], ["Male", 182], ["Male", 194]]
const SOLE_MAX_M := 0.02


## #592: o piso desenhado fica no plano em que o corpo pisa e o móvel assenta; 6 cm acima, comia as solas e o tapete.
func test_the_drawn_floor_is_where_the_body_steps() -> void:
	var chair: Dictionary = _catalog().filter(func(d): return d.id == "chair")[0]
	var view := _view(chair, [])
	var found := 0
	for node in view.find_children("*", "MeshInstance3D", true, false):
		if node.mesh is BoxMesh and is_equal_approx(node.mesh.size.y, InteriorView.FLOOR_SLAB) and is_equal_approx(node.mesh.size.x, Grid.CELL):
			found += 1
			var top_m: float = (node.position.y + node.mesh.size.y / 2.0) * 1.5
			check(top_m >= 0.0 and top_m <= 0.01, "o topo do piso está a %.1f cm de onde o corpo pisa" % (top_m * 100.0))
	check(found > 0, "a casa tem piso")
	view.free()


func test_every_seated_adult_has_the_soles_on_the_floor() -> void:
	var seen := 0
	for descriptor in _catalog():
		for use in descriptor.uses:
			if not UseMotion.seated(String(use.get("pose", ""))):
				continue
			for tall in ADULTS:
				for age in [30, 78]:
					var view := _view(descriptor, [_occupant(7, IDLE, descriptor.id, use.id)])
					var actor = view.occupant_nodes[7]
					actor.apply_observable({"stage": "Elder" if age > 60 else "Adult", "age": age, "sex": tall[0], "height_cm": tall[1]})
					var tag := "%s/%s, %s de %d cm e %d anos" % [descriptor.id, use.id, tall[0], tall[1], age]
					var r := _worst(view, actor, 2.0)
					if ClipProbe.clipped(r):
						failures.append(_say(tag, r))
					for i in 2:
						var sole := _sole_m(actor, i)
						check(sole <= SOLE_MAX_M, "%s: a sola %d está a %.1f cm do chão" % [tag, i, sole * 100.0])
					var gap := ClipProbe.rest_gap(actor, func(_p: Vector3) -> float: return 0.0, _boxes(view))
					check(gap <= ClipProbe.REST_M, "%s: o quadril apoia no assento (%.1f cm no ar)" % [tag, gap * 100.0])
					seen += 1
					view.free()
	check(seen >= 100, "todos os assentos em todos os adultos (%d)" % seen)


## Do chão (y = 0) ao ponto mais baixo do sapato `i`, em metros.
func _sole_m(actor, i: int) -> float:
	var shoe: MeshInstance3D = actor._rig._feet[i]
	var low := INF
	for p in ClipProbe.mesh_points(shoe.mesh):
		low = minf(low, (shoe.global_transform * p).y)
	return low * Grid.cell_meters


## #600: quem senta ou deita está SOBRE a peça medida (Cadeira, Cama e todo uso assentado do catálogo), e o detector vê quem senta longe dela:
## o mesmo corpo do jogador (ancorado por `anchor_boxes`, como em `app._anchor_player`), no lugar do uso e a 2 células dele.
func test_the_seated_body_is_over_the_measured_seat_and_a_far_one_is_seen_in_the_air() -> void:
	var seen := {}
	var flat := func(_p: Vector3) -> float: return 0.0
	for descriptor in _catalog():
		for use in descriptor.uses:
			var pose := String(use.pose)
			if not (UseMotion.seated(pose) or UseMotion.base_of(pose) == UseMotion.LIE):
				continue
			for b in BODIES.size():
				var view := _view(descriptor, [_occupant(7, IDLE, descriptor.id, use.id)])
				var actor = view.occupant_nodes[7]
				actor.apply_observable(BODIES[b])
				_worst(view, actor, 1.5)
				var tag := "%s/%s (%s) corpo %d" % [descriptor.id, use.id, pose, b]
				check(ClipWatch.resting(actor), "%s: o corpo está assentado" % tag)
				var gap := ClipProbe.rest_gap(actor, flat, _boxes(view))
				check(gap <= ClipProbe.REST_M, "%s: sobre o assento medido (ar de %.1f cm)" % [tag, gap * 100.0])
				var slot: Vector3 = actor.position
				actor.position = slot + Vector3(2.0, 0.0, 2.0) # #600: o uso começou com o corpo longe da peça
				actor.use_boxes = view.anchor_boxes(actor.position, actor.rotation.y)
				actor.set_use_motion(pose)
				for _n in 40:
					actor.position = slot + Vector3(2.0, 0.0, 2.0)
					actor.advance(0.05)
				gap = ClipProbe.rest_gap(actor, flat, _boxes(view))
				if UseMotion.seated(pose):
					check(gap > ClipProbe.REST_M, "%s: longe da peça, está sentado no ar (%.1f cm)" % [tag, gap * 100.0])
				seen[String(descriptor.id)] = true
				view.free()
	check(seen.size() >= 4, "assentos e camas conferidos: %s" % str(seen.keys()))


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
					if i == 20: # #589: a câmera se aproxima e se afasta: o rig (o corpo de perto) liga e desliga no meio do passo, e o
						actor.set_detail(leg % 2 == 1) # LOD da pose (#564) só refaz o desenho quadros depois: o de agora já não pode afundar
						var now := ClipProbe.probe(actor, flat, [])
						if float(now.floor_m) > float(worst.floor_m):
							worst = {"floor_m": now.floor_m, "floor_part": "%s (rig trocado)" % now.floor_part, "at": t}
					var dt: float = [0.05, 0.15, 0.1][i % 3] # a multidão refaz a pose a cada 2 a 8 quadros (o passo acumula)
					actor.advance(dt)
					t += dt
					var r := ClipProbe.probe(actor, flat, [])
					if float(r.floor_m) > float(worst.floor_m):
						worst = {"floor_m": r.floor_m, "floor_part": r.floor_part, "at": t}
			if float(worst.floor_m) > 0.0:
				failures.append("rua ação %d corpo %d: %.1f cm abaixo do chão (%s) em t=%.2f pose=%s" % [action, b, float(worst.floor_m) * 100.0, worst.floor_part, float(worst.at), actor.base_pose()])
			actor.free()


## Na rua a câmera passa: a pose troca (o corpo mistura a pose velha com a nova) e logo o corpo de perto (rig) desliga ou liga no meio da
## mistura. A mistura não leva as pernas de um esqueleto para o outro (a coxa simples nascia na altura do quadril do rig, dentro do chão).
func test_switching_the_near_body_in_the_middle_of_a_pose_change_stays_above_the_ground() -> void:
	NpcActor.frozen = false
	var flat := func(_p: Vector3) -> float: return 0.0
	for action in 13:
		for b in BODIES.size():
			for start_near in [true, false]:
				var actor := NpcActor.new()
				tree.root.add_child(actor)
				actor.setup(5, Vector2i(0, 0), action, ActionLabels.new())
				actor.apply_observable(BODIES[b])
				actor.set_detail(start_near)
				for i in 6:
					actor.advance(0.05)
				actor.set_action((action + 4) % 13, ActionLabels.new())
				actor.advance(0.05) # a mistura começa com o esqueleto de agora
				actor.set_detail(not start_near)
				var worst := {"floor_m": 0.0, "floor_part": ""}
				for i in 8:
					actor.advance(0.03)
					var r := ClipProbe.probe(actor, flat, [])
					if float(r.floor_m) > float(worst.floor_m):
						worst = {"floor_m": r.floor_m, "floor_part": r.floor_part}
				if float(worst.floor_m) > 0.0:
					failures.append("ação %d→%d corpo %d rig %s→%s: %.1f cm abaixo do chão (%s)" % [action, (action + 4) % 13, b, start_near, not start_near,
						float(worst.floor_m) * 100.0, worst.floor_part])
				actor.free()


## Deitar e levantar (dormir no chão ou na cama própria, de e para cada ação, parado e andando, com e sem rig): o corpo gira 90° na
## mistura das poses e, a meio caminho, a perna não varre o chão (antes do #589 a coxa entrava 1,4 a 2,2 cm ao levantar sem cama).
func test_lying_down_and_getting_up_never_sweep_a_leg_through_the_floor() -> void:
	NpcActor.frozen = false
	var flat := func(_p: Vector3) -> float: return 0.0
	for other in 13:
		for detail in [true, false]:
			for bed in [true, false]:
				for moving in [false, true]:
					for getting_up in [false, true]:
						var a0: int = SLEEP if getting_up else other
						var a1: int = other if getting_up else SLEEP
						var actor := NpcActor.new()
						tree.root.add_child(actor)
						actor.setup(5, Vector2i(0, 0), a0, ActionLabels.new())
						actor.apply_observable(BODIES[0])
						actor.enable_bed(bed)
						actor.set_detail(detail)
						for i in 6:
							actor.advance(0.1)
						actor.set_action(a1, ActionLabels.new())
						if moving:
							actor.move_to(Vector2i(4, 0), 1.0)
						var worst := {"floor_m": 0.0, "floor_part": ""}
						for i in 12:
							actor.advance([0.05, 0.12, 0.08][i % 3]) # o LOD da pose refaz o desenho com passos diferentes
							var r := ClipProbe.probe(actor, flat, ClipWatch._own_bed(actor))
							if float(r.floor_m) > float(worst.floor_m):
								worst = {"floor_m": r.floor_m, "floor_part": r.floor_part}
						if float(worst.floor_m) > 0.0:
							failures.append("ação %d→%d rig=%s cama=%s andando=%s: %.1f cm abaixo do chão (%s)" % [a0, a1, detail, bed, moving,
								float(worst.floor_m) * 100.0, worst.floor_part])
						actor.free()


## Na rua e em casa sem peça do catálogo: dormir na cama própria, de cama doente, caído, ajoelhado ao lado de quem caiu, vomitando e as
## posturas da emoção (cabisbaixo, encolhido, com medo, leve), com o corpo de perto (rig) e o simples, em cada corpo: nada abaixo do
## chão nem dentro da própria cama além do contato.
func test_own_bed_fallen_kneel_retch_and_moods_keep_the_body_out_of_floor_and_bed() -> void:
	NpcActor.frozen = false
	var flat := func(_p: Vector3) -> float: return 0.0
	var cases := [["dorme", SLEEP, "", {}], ["dorme andando", SLEEP, "", {}], ["doente", IDLE, "", {"bedridden": true}], ["caído", IDLE, "fallen", {}],
		["ajoelhado", IDLE, "kneel", {}], ["vomita", IDLE, "retch", {}], ["luto", IDLE, "", {"dominant": "grief"}],
		["medo", IDLE, "", {"dominant": "fear"}], ["sintoma", IDLE, "", {"symptomatic": true}], ["alegre", IDLE, "", {"dominant": "joy"}]]
	for c in cases:
		for b in BODIES.size():
			for detail in [true, false]:
				var actor := NpcActor.new()
				tree.root.add_child(actor)
				actor.setup(5, Vector2i(0, 0), int(c[1]), ActionLabels.new())
				var obs: Dictionary = BODIES[b].duplicate()
				obs.merge(c[3])
				actor.apply_observable(obs)
				if String(c[2]) != "":
					actor.set_action(int(c[1]), ActionLabels.new(), String(c[2]))
				actor.enable_bed(true)
				actor.set_detail(detail)
				var worst := {"floor_m": 0.0, "floor_part": "", "box_m": 0.0, "box_part": ""}
				for i in 50:
					if i == 10 and String(c[0]) == "dorme andando": # o motor já o leva à cama (andando) com a ação de dormir
						actor.set_action(IDLE, ActionLabels.new())
						actor.advance(0.05)
						actor.set_action(SLEEP, ActionLabels.new())
						actor.move_to(Vector2i(3, 0), 1.0)
					actor.advance(0.05)
					var r := ClipProbe.probe(actor, flat, ClipWatch._own_bed(actor))
					if float(r.floor_m) > float(worst.floor_m):
						worst.floor_m = r.floor_m
						worst.floor_part = r.floor_part
					if float(r.box_m) > float(worst.box_m):
						worst.box_m = r.box_m
						worst.box_part = r.box_part
				if float(worst.floor_m) > 0.0 or float(worst.box_m) > 0.0:
					failures.append("%s corpo %d %s: %.1f cm no chão (%s), %.1f cm na cama (%s)" % [c[0], b, "rig" if detail else "simples",
						float(worst.floor_m) * 100.0, worst.floor_part, float(worst.box_m) * 100.0, worst.box_part])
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


## #612: a reação de briga por cima da ação (a esquiva agacha 10 cm, o bloqueio, o tranco, o recuo), parada, andando e chegando, com e
## sem rig: andando, a esquiva agachava o quadril com o pé de trás no chão e a canela entrava até 4,3 cm nele (a adulta, ao trabalhar).
func test_every_combat_reaction_keeps_the_shin_above_the_ground() -> void:
	NpcActor.frozen = false
	var flat := func(_p: Vector3) -> float: return 0.0
	for kind in ["dodge", "block", "hurt", "recoil"]:
		for b in BODIES.size():
			for walk_s in [0.0, 0.4, 0.7, 2.5]:
				for detail in [true, false]:
					var actor := NpcActor.new()
					tree.root.add_child(actor)
					actor.setup(5, Vector2i(0, 0), 2, ActionLabels.new())
					actor.apply_observable(BODIES[b])
					actor.set_detail(detail)
					var worst := {"floor_m": 0.0, "floor_part": "", "at": 0}
					for i in 30:
						if i == 2 and walk_s > 0.0:
							actor.move_to(Vector2i(2, 0), walk_s)
						if i == 6:
							actor.play_defense(kind)
						actor.advance([0.05, 0.15, 0.1, 0.016, 0.33][i % 5])
						var r := ClipProbe.probe(actor, flat, [])
						if float(r.floor_m) > float(worst.floor_m):
							worst = {"floor_m": r.floor_m, "floor_part": r.floor_part, "at": i}
					if float(worst.floor_m) > 0.0:
						failures.append("%s corpo %d andando %.1f s rig %s: %.1f cm abaixo do chão (%s) no quadro %d" % [kind, b, walk_s, detail,
							float(worst.floor_m) * 100.0, worst.floor_part, int(worst.at)])
					actor.free()


## #538: o corpo do jogador andando 2 s contra a mesa, a escrivaninha e a cama (de frente, de lado e na diagonal, andando e correndo): o rumo
## desvia na borda do móvel (`PlayerBody.steer`, o mesmo rumo que vai ao motor) e a malha do corpo não entra na peça.
func test_walking_into_a_table_a_desk_or_a_bed_never_enters_it() -> void:
	NpcActor.frozen = false
	var flat := func(_p: Vector3) -> float: return 0.0
	var wanted := ["table", "computer", "bed"]
	for descriptor in _catalog():
		if not descriptor.id in wanted:
			continue
		wanted.erase(descriptor.id)
		for side in [Vector2(0, 1), Vector2(0, -1), Vector2(1, 0), Vector2(-1, 0), Vector2(0.7, 0.7)]:
			for run in [[0.93, 0.0], [0.93, 0.14], [0.93, 0.28], [0.93, 0.42], [2.2, 0.0]]: # células/s: andando (1,4 m/s) e correndo; de onde sai: chega em outra fase do passo (#592)
				var speed: float = run[0]
				var view := _view(descriptor, [])
				var boxes: Array = []
				for piece in view._pieces:
					boxes.append_array(ClipProbe.boxes_of(piece.node, String(piece.node.name)))
				var piece_box: AABB = view._pieces[0].xf * view._pieces[0].bounds
				var center := Vector2(piece_box.get_center().x, piece_box.get_center().z) / Grid.CELL
				var actor := NpcActor.new()
				view.add_child(actor)
				actor.setup(5, Vector2i(0, 0), IDLE, ActionLabels.new())
				actor.apply_observable(BODIES[0])
				actor.set_detail(true)
				actor.driven = true
				var body := PlayerBody.new()
				var start: Vector2 = center + (side as Vector2).normalized() * (maxf(piece_box.size.x, piece_box.size.z) / Grid.CELL * 0.5 + 0.9 + float(run[1]))
				body.place(start)
				body.furniture.assign(view.furniture_near(start, 4.0, actor.body_top()))
				actor.near_pieces = body.furniture # como o jogo faz (`app.gd`)
				var toward: Vector2 = (center - start).normalized()
				var worst := {"box_m": 0.0, "box_part": "", "at": 0.0}
				var t := 0.0
				var closest := INF
				while t < 2.0:
					var dt := 1.0 / 30.0
					body.advance(body.steer(toward, speed * 0.15), speed, dt)
					actor.set_fine(body.pos)
					actor.advance(dt)
					t += dt
					var r := ClipProbe.probe(actor, flat, boxes)
					if float(r.box_m) > float(worst.box_m):
						worst = {"box_m": r.box_m, "box_part": r.box_part, "at": t}
					for rect: Rect2 in body.furniture: # o quanto chegou perto (na diagonal ele contorna a quina)
						closest = minf(closest, body.pos.distance_to(Vector2(clampf(body.pos.x, rect.position.x, rect.end.x), clampf(body.pos.y, rect.position.y, rect.end.y))))
				check(closest < 0.45, "%s lado %s: o corpo chegou junto do móvel (folga mínima %.2f células)" % [descriptor.id, str(side), closest])
				if float(worst.box_m) > 0.0:
					failures.append("andando contra %s pelo lado %s a %.2f células/s: %.1f cm dentro (%s) em t=%.2f" % [descriptor.id, str(side), speed, float(worst.box_m) * 100.0, worst.box_part, float(worst.at)])
				view.free()
	check(wanted.is_empty(), "o catálogo tem mesa, escrivaninha e cama (faltou %s)" % str(wanted))


## #589: no terreno que não é plano (a rampa da margem, o degrau da calçada, a soleira da porta), andando em cada corpo: o pé de apoio fica a
## no máximo 2 cm do chão sob ele (não flutua) e nenhum ponto do corpo entra no chão (`ClipProbe`, com o chão de verdade sob cada ponto).
func test_feet_follow_the_ground_on_a_slope_a_step_and_a_door_threshold() -> void:
	NpcActor.frozen = false
	var grounds := {
		"rampa": func(p: Vector3) -> float: return maxf(p.x, 0.0) * 0.08, # unidades do mundo (células): ~4,6 graus
		"degrau": func(p: Vector3) -> float: return 0.12 if p.x > 2.0 else 0.0, # 18 cm
		"soleira": func(p: Vector3) -> float: return 0.02 if p.x > 2.0 and p.x < 2.12 else 0.0, # 3 cm na porta
	}
	for name: String in grounds:
		var ground: Callable = grounds[name]
		for b in BODIES.size():
			var actor := NpcActor.new()
			tree.root.add_child(actor)
			actor.setup(5, Vector2i(0, 0), IDLE, ActionLabels.new())
			actor.apply_observable(BODIES[b])
			actor.set_detail(true)
			actor.ground_probe = ground
			actor.move_to(Vector2i(4, 0), 4.0)
			var feet: Array = []
			for i in 2:
				feet.append_array(actor._rig._ankles[i].find_children("*", "MeshInstance3D", true, false))
			var floating := 0.0
			var floating_at := 0.0
			var t := 0.0
			var worst := {"floor_m": 0.0, "floor_part": "", "at": 0.0}
			while t < 3.6:
				actor.advance(0.05)
				t += 0.05
				if t < 0.5:
					continue
				var r := ClipProbe.probe(actor, ground, [], true)
				if float(r.floor_m) > float(worst.floor_m):
					worst = {"floor_m": r.floor_m, "floor_part": r.floor_part, "at": t}
				var lowest := INF # o pé mais perto do chão (o de apoio): quanto ele está acima do chão sob ele
				for foot: MeshInstance3D in feet:
					for p in ClipProbe.mesh_points(foot.mesh):
						var w: Vector3 = foot.global_transform * p
						lowest = minf(lowest, (w.y - float(ground.call(w))) * Grid.cell_meters)
				if lowest > floating:
					floating = lowest
					floating_at = t
			if float(worst.floor_m) > 0.0:
				failures.append("%s corpo %d: %.1f cm dentro do chão (%s) em t=%.2f" % [name, b, float(worst.floor_m) * 100.0, worst.floor_part, float(worst.at)])
			if floating > 0.02:
				failures.append("%s corpo %d: o pé de apoio flutua %.1f cm acima do chão em t=%.2f" % [name, b, floating * 100.0, floating_at])
			actor.free()


## #592: o degrau e a soleira chegam em qualquer fase do passo: em 16 distâncias o pé que pisou não entra na quina (a ponta 6 mm mais longa que
## a medida, ou o pé que derivava no apoio, punha 13 cm de sapato no degrau) nem fica no ar com só o bico nela. (No degrau de 18 cm
## a canela de trás do adulto e a coxa da criança ainda raspam a quina em 1 a 3 cm; no jogo o chão medido é só a margem do rio, sem quina.)
func test_the_planted_foot_neither_sinks_into_nor_hovers_over_an_edge_in_any_phase_of_the_stride() -> void:
	NpcActor.frozen = false
	for step in [[0.12, 9.0], [0.02, 0.12]]: # altura e largura (células): o degrau de 18 cm e a soleira de 3 cm
		for b in BODIES.size():
			for k in 16:
				var edge := 2.0 + k * 0.045
				var ground := func(p: Vector3) -> float: return step[0] if p.x > edge and p.x < edge + step[1] else 0.0
				var actor := NpcActor.new()
				tree.root.add_child(actor)
				actor.setup(5, Vector2i(0, 0), IDLE, ActionLabels.new())
				actor.apply_observable(BODIES[b])
				actor.set_detail(true)
				actor.ground_probe = ground
				actor.move_to(Vector2i(4, 0), 4.0)
				var feet: Array = []
				for i in 2:
					feet.append_array(actor._rig._ankles[i].find_children("*", "MeshInstance3D", true, false))
				var deep := 0.0
				var hover := 0.0
				for i in 72:
					actor.advance(0.05)
					if i < 10:
						continue
					var r := ClipProbe.probe(actor, ground, [], true)
					deep = maxf(deep, float(r.floor_m) if r.floor_part == "pé" else 0.0)
					var lowest := INF
					for foot: MeshInstance3D in feet:
						for p in ClipProbe.mesh_points(foot.mesh):
							var w: Vector3 = foot.global_transform * p
							lowest = minf(lowest, (w.y - float(ground.call(w))) * Grid.cell_meters)
					hover = maxf(hover, lowest)
				check(deep < 0.01 and hover < 0.02, "corpo %d, quina de %.2f em %.3f: %.1f cm dentro, %.1f cm no ar" % [b, step[0], edge, deep * 100.0, hover * 100.0])
				actor.free()


## #589: no jogo, o chão que não é plano é a margem do rio, que desce dentro da célula com água até o leito (`terrain_surface.gd`, #611).
## Com a sonda no chão que o WorldView desenha (`ground_at`), da grama até dentro da água, o pé de apoio fica a no máximo 2 cm do chão
## desenhado e nada do corpo entra nele. (O caminho do jogo inteiro, com rua e trilha na beira, em `test_river_bank_611.gd`.)
func test_on_the_river_bank_the_feet_follow_the_ground_the_game_draws() -> void:
	NpcActor.frozen = false
	var view := WorldView.new()
	var terrain := {}
	var rivers := {}
	for x in 12:
		for y in 9:
			terrain[Vector2i(x, y)] = 1
		rivers[Vector2i(x, 5)] = true
		rivers[Vector2i(x, 6)] = true
	view.terrain.rebuild({"terrain": terrain, "rivers": rivers, "cities": {}, "terrain_rev": 1, "map_size": Vector2i(12, 9), "climate": {}})
	check(view.terrain.relief.has(Vector2i(5, 5)) and not view.terrain.relief.has(Vector2i(5, 2)), "só a margem tem relevo")
	var ground := func(p: Vector3) -> float:
		var y: float = view.ground_at(p)
		return 0.0 if is_nan(y) else y
	check(float(ground.call(Grid.to_world(Vector2i(5, 5)))) < -0.05, "a margem desce: %.3f" % float(ground.call(Grid.to_world(Vector2i(5, 5)))))
	for b in BODIES.size():
		var actor := NpcActor.new()
		tree.root.add_child(actor)
		actor.setup(5, Vector2i(5, 2), IDLE, ActionLabels.new())
		actor.apply_observable(BODIES[b])
		actor.set_detail(true)
		actor.ground_probe = Callable(view, "ground_at") # a sonda pelo chão desenhado, só nas células com relevo
		actor.ground_zone = view.terrain.relief
		actor.move_to(Vector2i(5, 5), 3.0) # desce até a beira da água e fica
		var feet: Array = []
		for i in 2:
			feet.append_array(actor._rig._ankles[i].find_children("*", "MeshInstance3D", true, false))
		var floating := 0.0
		var floating_at := 0.0
		var worst := {"floor_m": 0.0, "floor_part": "", "at": 0.0}
		var t := 0.0
		while t < 4.5:
			actor.advance(0.05)
			t += 0.05
			if t < 0.5:
				continue
			var r := ClipProbe.probe(actor, ground, [], true)
			if float(r.floor_m) > float(worst.floor_m):
				worst = {"floor_m": r.floor_m, "floor_part": r.floor_part, "at": t}
			var lowest := INF
			for foot: MeshInstance3D in feet:
				for p in ClipProbe.mesh_points(foot.mesh):
					var w: Vector3 = foot.global_transform * p
					lowest = minf(lowest, (w.y - float(ground.call(w))) * Grid.cell_meters)
			if lowest > floating:
				floating = lowest
				floating_at = t
		if float(worst.floor_m) > 0.0:
			failures.append("margem corpo %d: %.1f cm dentro do chão (%s) em t=%.2f" % [b, float(worst.floor_m) * 100.0, worst.floor_part, float(worst.at)])
		if floating > 0.02:
			failures.append("margem corpo %d: o pé de apoio flutua %.1f cm acima do chão em t=%.2f" % [b, floating * 100.0, floating_at])
		actor.free()
	view.free()
