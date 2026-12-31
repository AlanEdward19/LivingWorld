extends "res://tests/test_base.gd"
## O corpo de quem anda, para e aparece: a vaga de quem nasce (#1111), a passada do encolhido (#1126), a quina (#1121), a volta do posto quando as
## ruas mudam (#1039) e o passo do corpo do jogador levado pelo motor (#1076).

const S := preload("res://tests/test_street_life.gd")
const L := preload("res://tests/test_leaving_together_653.gd")
const P := preload("res://tests/test_post_route_653.gd")
const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ClipProbe := preload("res://Scenes/clip_probe.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const PlayerBody := preload("res://Scenes/player_body.gd")
const Bodies := preload("res://tests/test_no_clipping.gd")

const FRAME := 1.0 / 30.0


func _gap(a, b) -> float:
	return Vector2(a.position.x - b.position.x, a.position.z - b.position.z).length() * Grid.cell_meters


func test_people_who_appear_together_in_a_cell_are_never_one_inside_the_other() -> void:
	for many in [2, 3]:
		var app = await S.city_app(tree)
		var npcs = P.new()._open(app)
		var cell := Vector2i(20, 13)
		var bodies: Array = []
		for n in many:
			bodies.append(P.new()._at(300 + n, cell))
		app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": bodies}))
		var near := INF
		var moved := 0.0
		var at := {}
		for f in 30:
			for n in many:
				var one = npcs.nodes[300 + n]
				moved = maxf(moved, one.position.distance_to(at.get(n, one.position)))
				at[n] = one.position
				for m in range(n + 1, many):
					near = minf(near, _gap(one, npcs.nodes[300 + m]))
			npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
		check(near >= 0.3, "%d que nascem juntos: o mais perto a %.2f m" % [many, near])
		check(moved < 0.001, "%d: já na vaga, sem passo (%.3f)" % [many, moved])
		# quem já estava abre lugar andando
		app.stream.delta_applied.emit(S.delta(12, {"npcUpserts": [P.new()._at(320, cell)]}))
		var hop := 0.0
		for f in 60:
			npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
			for n in many:
				var one = npcs.nodes[300 + n]
				hop = maxf(hop, one.position.distance_to(at[n]))
				at[n] = one.position
		check(hop < 0.12, "%d: quem já estava anda até a vaga nova, sem salto (%.2f num quadro)" % [many, hop])
		app.queue_free()


## #1111: quem nasceu pela fila já foi desenhado naquele quadro: abre lugar andando.
func test_who_was_born_from_the_queue_does_not_jump_when_another_arrives() -> void:
	var app = await S.city_app(tree)
	var npcs = P.new()._open(app)
	npcs._newborn[1] = true
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	check(npcs._newborn.is_empty(), "depois do quadro ninguém é recém-nascido")
	app.queue_free()


## Em toda a passada, a sair e a parar, com cada postura e cada corpo. Controle: um corpo mais baixo que isso é visto pela medida.
func test_no_posture_takes_a_leg_into_the_ground_along_the_whole_stride() -> void:
	NpcActor.frozen = false
	for posture in ["hunch", "slump", "down", "stiff", "light"]:
		for b in Bodies.BODIES.size():
			var seen := _deepest(Bodies.BODIES[b], posture)
			check(seen.x <= 0.0, "postura '%s', corpo %d: %.1f cm no chão" % [posture, b, seen.x * 100.0])
			if posture == "hunch":
				check(seen.y < -0.07, "e ele anda mesmo encolhido (%.3f)" % seen.y)
	check(_deepest(Bodies.BODIES[0], "hunch", -0.12).x > 0.005, "controle: mais baixo que isso, a perna entra no chão e a medida vê")


## x: o mais fundo (m) que uma perna entrou no chão; y: a menor altura do corpo.
func _deepest(body: Dictionary, posture: String, lower := 0.0) -> Vector2:
	var flat := func(_p: Vector3) -> float: return -lower
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(5, Vector2i.ZERO, 5, ActionLabels.new())
	actor.apply_observable(body)
	actor.spec["posture"] = posture
	actor.set_detail(true)
	var out := Vector2.ZERO
	for leg in 3:
		actor.move_to(Vector2i(3 * (leg + 1), 0), [3.2, 4.5, 2.0][leg])
		for i in 70:
			actor.advance(0.05)
			out.x = maxf(out.x, float(ClipProbe.probe(actor, flat, []).floor_m))
			out.y = minf(out.y, actor._body.position.y)
	actor.free()
	return out


const CORNER_OUT := [[4, 13], [5, 13], [6, 13], [7, 13], [8, 13], [9, 13], [10, 13], [11, 13], [11, 14], [11, 15], [11, 16], [11, 17], [11, 18], [11, 19], [11, 20]]


## 1, 2 e 3 contra 1, 2 e 3 na quina de 90°, com a volta a sair em instantes que põem o encontro em cima dela.
func test_people_who_meet_at_a_corner_pass_a_body_apart() -> void:
	var back := CORNER_OUT.duplicate()
	back.reverse()
	var helper := L.new()
	for fps: int in [20, 30, 60]:
		var app = await S.city_app(tree)
		var seen_n := 0
		var close := 0
		var least := INF
		for k in 27:
			var many := 1 + k % 3
			var seen := helper._groups(app, many, many, int(k / 3.0) * 260, 7000 + fps * 100 + k * 6, 1.0 / fps, k % 8, 1.0, [], 22.0, CORNER_OUT, back)
			seen_n += 1
			close += int(seen.gap < 0.3)
			least = minf(least, seen.gap)
		print("MED quina %d qps: %d de %d abaixo de 0,3 m; mais perto %.3f" % [fps, close, seen_n, least])
		check(close == 0, "%d qps: %d de %d encontros abaixo de 0,3 m (o mais perto, %.2f m)" % [fps, close, seen_n, least])
		app.queue_free()


func test_who_stands_at_the_post_goes_back_by_the_new_way_when_only_the_streets_change() -> void:
	var kit := P.new()
	var app = await S.city_app(tree)
	var npcs = kit._open(app)
	kit._send(app, [kit._at(60, P.DOOR)])
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	var straight := [P.DOOR, Vector2i(10, 17), P.POST]
	kit._send(app, [kit._at(60, P.POST, 2, straight, 11 * P.H)])
	kit._run(npcs, 60, 30.0)
	var worker = npcs.nodes[60]
	check(worker.position.distance_to(Grid.to_world(P.POST) + worker.spread) < 0.05, "chegou ao posto")
	var shed := [Vector2i(9, 16), Vector2i(10, 16), Vector2i(11, 16), Vector2i(9, 17), Vector2i(10, 17), Vector2i(11, 17)] # em cima do caminho de antes
	kit._town(npcs, shed)
	kit._send(app, [kit._at(60, P.POST, 2, [P.DOOR, Vector2i(12, 13), Vector2i(16, 17), P.POST], 11 * P.H)])
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	var now := roundi(npcs.clock.tick * P.H)
	kit._send(app, [L.new()._leg(60, S.xy([[6, 13], [5, 13], [4, 13], [3, 13], [2, 13]]), now, now + 4300)])
	var got: Dictionary = kit._run(npcs, 60, 34.0, shed)
	check(got.wall <= 0.0, "na volta não entra na obra nova (%.2f m)" % got.wall)
	check(worker.position.distance_to(Grid.to_world(Vector2i(2, 13))) < 1.0, "e chega (%s)" % worker.position)
	app.queue_free()


## As poses do motor chegam fora de cadência (uma atrasa e a seguinte vem logo atrás), sempre com o mesmo passo.
func test_the_carried_body_keeps_its_pace_when_the_poses_come_unevenly() -> void:
	var rng := RandomNumberGenerator.new()
	var worst := Vector2.ZERO
	for fps: int in [30, 60]:
		for seed_value in 12:
			rng.seed = seed_value + 1
			var speed := 0.93 # células/s: 1,4 m/s
			var body := PlayerBody.new()
			body.place(Vector2.ZERO)
			var sent := 0.0 # a hora da próxima pose
			var due: Array = [] # [quando chega, onde]
			var clock := 0.0
			var last := 0.0
			while sent < 9.0:
				last = maxf(last + 0.004, sent + rng.randf_range(0.0, 0.12))
				due.append([last, Vector2(sent * speed, 0.0)])
				sent += 0.1335
			var fastest := 0.0
			var behind := 0.0
			var target := Vector2.ZERO
			while clock < 8.5:
				clock += 1.0 / fps
				while not due.is_empty() and due[0][0] <= clock:
					target = due.pop_front()[1]
					body.carry_to(target)
				var was := body.pos
				body.advance(Vector2.ZERO, 0.0, 1.0 / fps)
				if clock > 0.8:
					fastest = maxf(fastest, body.pos.distance_to(was) * fps)
					behind = maxf(behind, body.pos.distance_to(target))
			worst = Vector2(maxf(worst.x, fastest / speed), maxf(worst.y, behind))
			check(fastest <= speed * 1.25, "%d qps, semente %d: %.2f vezes o passo" % [fps, seed_value, fastest / speed])
			check(behind <= PlayerBody.CORRECT_FAR, "%d qps, semente %d: %.2f célula atrás do motor" % [fps, seed_value, behind])
	print("MED levado pelo motor: %.2f vezes o passo, %.2f célula atrás" % [worst.x, worst.y])
