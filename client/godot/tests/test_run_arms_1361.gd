extends "res://tests/test_base.gd"
## #1361: o braço de quem corre, medido no boneco: cotovelo a cerca de 90 graus dobrando para a frente, mão fechada do quadril ao queixo, junto ao corpo, contra a perna do
## mesmo lado; em velocidade extrema, mais curto e mais depressa.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const PowerDirector := preload("res://Scenes/power/power_director.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const Parse := preload("res://Store/observable_parse.gd")


## Um ciclo inteiro: por quadro, `[mão, cotovelo, ombro, tornozelo do mesmo lado]` no tronco, e a fase.
func _cycle(rush: float, running := true, tool := "", ms := 100.0) -> Dictionary:
	var actor := NpcActor.new()
	actor.setup(5, Vector2i(0, 0), 5, ActionLabels.new())
	actor.set_detail(true)
	actor.move_to(Vector2i(400, 0), ms if running else 400.0)
	actor.running = running
	if tool != "":
		actor._set_tool_kind(tool)
		actor._get_tool().visible = true
	for i in 60:
		actor._rig.rush = rush
		actor.advance(0.02)
	var frames: Array = []
	var from: float = actor._rig.phase
	var steps := 0
	while steps < 400 and actor._rig.phase - from < TAU:
		actor._rig.rush = rush
		actor.advance(0.01)
		steps += 1
		for i in 2:
			var arm: Transform3D = actor._arms[i].transform
			var elbow: Transform3D = arm * actor._rig._elbows[i].transform
			var ankle: Vector3 = (actor._legs[i].transform * actor._rig._knees[i].transform * actor._rig._ankles[i].transform).origin
			frames.append({"side": i, "hand": (elbow * actor._rig._hands[i].transform).origin, "elbow": elbow.origin, "shoulder": arm.origin, "ankle": ankle, "fist": actor._rig._closed[i]})
	var out := {"frames": frames, "seconds": steps * 0.01, "lean": actor._body.rotation.x}
	actor.free()
	return out


func test_the_runner_pumps_bent_arms_close_to_the_body() -> void:
	for rush: float in [0.0, 0.5, 1.0]:
		var cycle := _cycle(rush)
		var least := INF
		var most := -INF
		var opposite := 0.0
		check(cycle.frames.size() > 20, "o ciclo foi medido")
		for f: Dictionary in cycle.frames:
			var bend := rad_to_deg((f.shoulder - f.elbow).angle_to(f.hand - f.elbow))
			check(bend > 60.0 and bend < 115.0, "cotovelo a %.0f graus (rush %.1f)" % [bend, rush])
			var fore: Vector3 = f.hand - f.elbow
			check(fore.z > 0.0, "o antebraço aponta para a frente (%.3f)" % fore.z)
			check(absf(f.hand.x) <= absf(f.shoulder.x) + 0.02, "a mão não abre para o lado (%.3f)" % f.hand.x)
			check(f.hand.y < f.shoulder.y + 0.07 and f.hand.y > f.shoulder.y - 0.28, "a mão fica entre o quadril e o queixo (%.3f)" % (f.hand.y - f.shoulder.y))
			check(f.fist, "a mão fechada")
			least = minf(least, f.hand.z)
			most = maxf(most, f.hand.z)
			opposite += f.hand.z * f.ankle.z
		check(least < 0.03 and most > 0.12, "a mão vai do quadril à frente do peito (%.2f a %.2f)" % [least, most])
		check(opposite < 0.0, "o braço vai contra a perna do mesmo lado")
		check(cycle.lean > 0.15, "o tronco vai à frente (%.2f)" % cycle.lean)


## O caminho do jogo: o poder está à vista e o diretor dele passa pelo corpo a cada quadro. Vale para quem joga e para quem é do motor, em qualquer velocidade na tela.
func test_the_power_in_sight_does_not_open_the_arms() -> void:
	for driven in [true, false]:
		for case: Array in [[4.9, 0.0], [6.5, 0.2], [8.0, 0.35], [11.0, 0.7], [12.5, 1.0]]: # [u/s na tela, quanto se deita]
			var layer := PowerLayer.new()
			layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string("res://tests/fixtures/power_presentation.json")))
			tree.root.add_child(layer)
			layer.process_mode = Node.PROCESS_MODE_DISABLED
			var director := PowerDirector.new(layer)
			var actor := NpcActor.new()
			tree.root.add_child(actor)
			actor.setup(1, Vector2i(0, 0), 5, ActionLabels.new(), {})
			actor.set_detail(true)
			actor.running = driven
			director.observe(1, actor, Parse.power({"manifested": true, "charge": 0.0, "energy": 40, "energyMax": 100, "casts": []}), 0.0)
			actor.move_to(Vector2i(4000, 0), 4000.0 * preload("res://Scenes/grid.gd").CELL / case[0])
			actor.driven = driven
			for i in 150:
				actor._rig.rush = case[1]
				director.step(1.0 / 60.0, i * 16.0)
				actor.advance(1.0 / 60.0)
				if i < 60:
					continue
				for k in 2:
					var side := -1.0 if k == 0 else 1.0
					var arm: Transform3D = actor._arms[k].transform
					var elbow: Transform3D = arm * actor._rig._elbows[k].transform
					var fist: Vector3 = (elbow * actor._rig._hands[k].transform).origin
					var out: float = elbow.origin.x * side - absf(arm.origin.x)
					var wide: float = fist.x * side - absf(arm.origin.x)
					check(out < 0.02 and wide < 0.02, "a %.1f u/s o cotovelo abre %.3f e o punho %.3f do ombro" % [case[0], out, wide])
					check(rad_to_deg((arm.origin - elbow.origin).angle_to(fist - elbow.origin)) < 115.0, "o cotovelo dobrado")
					check(actor._rig._closed[k], "a mão fechada")
			director.clear()
			actor.free()
			layer.free()


func test_at_extreme_speed_the_arms_are_shorter_and_quicker() -> void:
	var travel := []
	var seconds := []
	for rush: float in [0.0, 1.0]:
		var cycle := _cycle(rush, true, "", 100.0 - 50.0 * rush) # #1361: a cadência vem do chão que passa: o pé não patina
		var zs: Array = cycle.frames.map(func(f): return f.hand.z)
		travel.append(zs.max() - zs.min())
		seconds.append(cycle.seconds)
	check(travel[1] < travel[0] * 0.8, "menos amplitude: %.2f e %.2f" % travel)
	check(seconds[1] < seconds[0], "mais cadência: %.2f e %.2f s" % seconds)


func test_who_walks_swings_loose_arms_with_open_hands() -> void:
	for f: Dictionary in _cycle(0.0, false).frames:
		check(rad_to_deg((f.shoulder - f.elbow).angle_to(f.hand - f.elbow)) > 150.0, "andando, o braço quase reto")
		check(not f.fist, "andando, a mão aberta")


func test_who_runs_with_a_tool_in_one_hand_still_pumps_the_other_arm() -> void:
	var zs: Array = _cycle(0.0, true, "hammer").frames.filter(func(f): return f.side == 1).map(func(f): return f.hand.z)
	check(zs.max() - zs.min() > 0.12, "o braço livre acompanha a passada: %.2f" % (zs.max() - zs.min()))
