extends "res://tests/test_base.gd"
## #322 (lacunas do cliente depois de #320/#322): quem vomita longe do vaso (`body` {state: retching, pose: retch}) fica em pé onde parou, curvado com
## as mãos nos joelhos e o rótulo do motor no balão — o NPC da casa em foco, o NPC da rua (pelo observável) e o corpo do jogador (pela tarefa `retch`).
## E o painel O guarda todos os avisos de saúde que o motor manda (vômito no trabalho, na rua e de visita, o socorro chamado).

const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const BodyBusy := preload("res://Scenes/body_busy.gd")
const BodyPose := preload("res://Scenes/body_pose.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")
const CareerPanel := preload("res://Scenes/career_panel.gd")
const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")
const WorldStore := preload("res://Store/world_store.gd")
const ObservableParse := preload("res://Store/observable_parse.gd")
const Obs := preload("res://tests/observable_fixtures.gd")

const IDLE := 5
const RETCHING := {"state": "retching", "label": "Vomitando", "pose": "retch", "with": null}


func _settle(actor, seconds: float = 1.5) -> void:
	NpcActor.frozen = false
	var t := 0.0
	while t < seconds:
		actor.advance(0.05)
		t += 0.05


## Sala 6x6 vazia com os ocupantes (o posto do bairro, a loja: um prédio qualquer em foco).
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


## A pose de quem vomita em pé: quadril baixo mas não de joelhos, joelhos dobrados fora do chão, pés no chão, tronco curvado, mãos à frente
## e embaixo, na altura dos joelhos.
func _check_retching(actor, who: String) -> void:
	var rig = actor._rig
	var hip: float = rig._pelvis.position.y
	check(hip > UseMotion.kneel_hip(actor) + 0.03 and hip < BodyPose.HIP_Y - 0.03, "%s: em pé com os joelhos dobrados, não ajoelhado (quadril %.3f)" % [who, hip])
	for i in 2:
		var knee: Vector3 = actor.to_local(rig._knees[i].global_position)
		check(knee.y > 0.09, "%s: o joelho %d fora do chão (%.3f)" % [who, i, knee.y])
		var ankle: Vector3 = actor.to_local(rig._ankles[i].global_position)
		check(ankle.y < 0.06, "%s: o pé %d no chão (%.3f)" % [who, i, ankle.y])
		var hand: Vector3 = actor.to_local(rig._hands[i].global_position)
		check(hand.z > 0.05 and hand.y < 0.36, "%s: a mão %d à frente, baixa, nos joelhos (%s)" % [who, i, str(hand)])
		check(hand.distance_to(knee) < 0.2, "%s: a mão %d apoiada perto do joelho (%.3f)" % [who, i, hand.distance_to(knee)])
	check(actor._body.rotation.x > 0.9, "%s: curvado para a frente (%.2f)" % [who, actor._body.rotation.x])


func test_a_body_retching_in_a_building_stands_bent_with_hands_on_knees_where_it_stopped_and_says_so() -> void:
	var view := _view([_occupant(7)])
	var actor = view.occupant_nodes[7]
	actor.position += Vector3(0.15, 0, -0.1) # andava dentro da célula
	actor.rotation.y = 0.8
	_settle(actor, 0.3)
	var was: Vector3 = actor.position
	view.set_occupants([_occupant(7, RETCHING)])
	_settle(actor)
	eq(actor.pose, "retch", "a pose do motor manda sobre a da ação")
	check(actor.position.distance_to(was) < 0.01, "para onde estava (%s)" % str(actor.position - was))
	check(absf(wrapf(actor.rotation.y - 0.8, -PI, PI)) < 0.05, "virado como vinha")
	_check_retching(actor, "NPC no prédio")
	eq(actor.thought_text, "Vomitando", "o rótulo do motor no balão (o ocupante sem `thought`)")
	var told := _occupant(7, RETCHING)
	told["thought"] = "Passando mal"
	view.set_occupants([told])
	eq(actor.thought_text, "Passando mal", "o `thought` do motor, quando vem, vence")
	view.set_occupants([_occupant(7)])
	_settle(actor)
	check(actor.pose != "retch", "acabou: endireita")
	view.free()


func test_the_player_body_retches_by_the_engine_task_and_the_bar_reads_the_engine_label() -> void:
	var busy := BodyBusy.new()
	busy.note_pose({"busy": {"action": "retch", "totalMs": 300000, "remainingMs": 300000, "use": "retch", "label": "Vomitando", "phase": "do", "pose": "retch"}}, 0.0, 1.0)
	eq(busy.kind(), "retch", "a tarefa do corpo")
	eq(UseMotion.for_kind(busy.kind(), busy.use_pose), "retch", "vira a animação de quem vomita em pé")
	eq(busy.name_now(), "Vomitando", "a barra diz o rótulo do motor, não 'Ocupado'")
	check(busy.text(0.0).begins_with("Vomitando — "), "a linha da barra (%s)" % busy.text(0.0))
	busy.note_pose({"busy": {"action": "faint", "totalMs": 60000, "remainingMs": 60000, "use": "faint", "label": "Desmaiado", "phase": "do", "pose": "fallen"}}, 0.0, 1.0)
	eq(busy.name_now(), "Desmaiado", "o desmaio também (#320)")
	var body := NpcActor.new()
	tree.root.add_child(body)
	body.setup(5, Vector2i.ZERO, IDLE, ActionLabels.new())
	body.set_detail(true)
	body.set_use_motion(UseMotion.for_kind("retch", "retch"))
	_settle(body)
	_check_retching(body, "corpo do jogador")
	body.free()


func _street() -> Array:
	var city: Dictionary = Obs.city()
	var store := WorldStore.new()
	store.apply_snapshot(city)
	var renderer := NpcRenderer.new()
	renderer.store = store
	renderer.labels = ActionLabels.new()
	renderer.catalog = AssetCatalog.load_default()
	tree.root.add_child(renderer)
	renderer.rebuild()
	var ana := -1
	for id in renderer.nodes:
		if String(store.npcs[id].obs.get("name", "")) == "Ana":
			ana = int(id)
	return [store, renderer, ana]


## Na rua (fora da casa em foco) o NPC não é ocupante de interior: o corpo vem do observável.
func test_a_street_npc_retches_by_the_observable_and_straightens_when_it_goes() -> void:
	eq(ObservableParse.observable(Obs.observable("Ana", {"body": RETCHING})).body, RETCHING, "o observável traz o corpo")
	eq(ObservableParse.observable(Obs.observable("Ana")).body, null, "fora disso, nulo")
	var parts := _street()
	var store = parts[0]
	var renderer = parts[1]
	var ana: int = parts[2]
	var actor = renderer.nodes[ana]
	actor.set_detail(true)
	actor.set_thought("", "Enjoado", "88aa66")
	store.npcs[ana].obs["body"] = RETCHING
	renderer.apply_observable(ana)
	eq(actor.use_motion, "retch", "a pose do motor por cima da ação")
	eq([actor.thought_text, actor.mood_text], ["Vomitando", "Enjoado"], "o rótulo no balão, sem apagar o humor")
	check(not is_nan(actor.rest_yaw), "parado onde está, sem virar para o alvo da ação")
	_settle(actor)
	_check_retching(actor, "NPC na rua")
	store.npcs[ana].obs["body"] = null
	renderer.apply_observable(ana)
	eq([actor.use_motion, actor.thought_text, actor.mood_text], ["", "", "Enjoado"], "acabou: solta a pose e o rótulo, o humor fica")
	check(is_nan(actor.rest_yaw), "volta a olhar para o alvo da ação")
	actor.driven = true # o corpo do jogador: o app o anima pela tarefa, o observável não mexe
	store.npcs[ana].obs["body"] = RETCHING
	renderer.apply_observable(ana)
	eq(actor.use_motion, "", "o corpo do jogador fica com o app")
	renderer.free()


func test_the_career_panel_keeps_every_health_notice_the_engine_sends() -> void:
	var kinds := ["vomited-work", "vomited-street", "vomited-visit", "help-called", "help-checked", "help-closed", "ill-checkup", "vomited", "fainted"]
	var notices: Array = [{"id": 0, "kind": "need-critical", "text": "Sede crítica (4%)"}]
	for i in kinds.size():
		notices.append({"id": i + 1, "kind": kinds[i], "text": kinds[i]})
	for kind in kinds:
		check(kind.begins_with("ill-") or kind in CareerPanel.HEALTH_KINDS, "%s: aviso de saúde" % kind)
	var lines := CareerPanel.health_lines({"notices": notices.slice(0, 7)})
	eq(lines, ["help-closed", "help-checked", "help-called", "vomited-visit", "vomited-street"], "os do vômito longe de casa e do socorro entram, o mais novo primeiro")
	check(not "Sede crítica (4%)" in CareerPanel.health_lines({"notices": notices.slice(0, 2)}), "a necessidade crítica não é histórico de saúde")
