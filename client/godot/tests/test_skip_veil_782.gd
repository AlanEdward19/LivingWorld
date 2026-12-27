extends "res://tests/test_base.gd"
## #782: ao pular o tempo ninguém visível atravessa a tela num quadro. O pulo do motor (8 h por segundo, um delta por hora) é refeito aqui
## com gente indo e vindo por rota e sem rota: conta-se cada quadro em que um corpo à vista andou mais que o passo possível.

const S := preload("res://tests/test_street_life.gd")
const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const SkipVeil := preload("res://Scenes/skip_veil.gd")

const FRAME := 1.0 / 30.0
const H := 3600000
const SKIP := 8.0 ## horas de mundo por segundo real
const RUN_MPS := 3.0


func _at(id: int, cell: Vector2i, action: int, since: int) -> Dictionary:
	return {"id": {"value": id}, "location": {"x": cell.x, "y": cell.y}, "currentAction": action, "city": {"value": "city-a"}, "actionStartedAtMs": since}


func _line(from_x: int, to_x: int, y: int) -> Array:
	return S.xy(range(from_x, to_x + (1 if to_x > from_x else -1), 1 if to_x > from_x else -1).map(func(x): return [x, y]))


## Uma perna de rota de `from_x` a `to_x` na linha `y`, saindo em `ms`, no passo de 1,4 m/s.
func _leg(id: int, from_x: int, to_x: int, y: int, ms: int) -> Dictionary:
	var walker := S.walk_payload(id, _line(from_x, to_x, y), 0, 0)
	walker["actionStartedAtMs"] = ms
	walker["routeDepartedAtMs"] = ms
	walker["routeArrivalAtMs"] = ms + int(absi(to_x - from_x) * Grid.cell_meters / 1.4 * 1000.0)
	return walker


func _send(app, ms: int, people: Array) -> void:
	var envelope := S.delta(0, {"npcUpserts": people})
	envelope.payload.atMs = ms
	app.stream.delta_applied.emit(envelope)


## Um quadro; devolve o maior passo (m) de quem estava à vista antes e depois dele.
func _frame(app, ids: Array) -> float:
	var npcs = app.world_view.npcs
	var before := {}
	for id in ids:
		if npcs.nodes[id].visible:
			before[id] = npcs.nodes[id].position
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	var worst := 0.0
	for id in before:
		if npcs.nodes[id].visible:
			worst = maxf(worst, before[id].distance_to(npcs.nodes[id].position) * Grid.cell_meters)
	return worst


func _village() -> Array:
	var app = await S.city_app(tree)
	app.world_view.npcs.clock.paused = false
	app.world_view.npcs.clock.set_status(8.0, 1.0 / 3600.0, false, 0.0) # 8 h, em tempo real
	_send(app, 8 * H, [_at(41, Vector2i(0, 3), 2, 7 * H), _at(42, Vector2i(0, 13), 2, 7 * H), _at(43, Vector2i(5, 8), 2, 7 * H)])
	for i in 60:
		app.world_view.npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	return [app, [41, 42, 43]]


func test_nobody_in_sight_leaps_while_the_time_skips() -> void:
	var made := await _village()
	var app = made[0]
	var npcs = app.world_view.npcs
	var hour := 8.0
	var leaps := 0
	var worst := 0.0
	var stayed := 0
	npcs.clock.set_status(hour, SKIP, false, 1.0)
	for i in 120: # 4 s de pulo: um delta por hora, o status a cada 1 s
		var next := hour + SKIP * FRAME
		if floori(next) > floori(hour):
			var h := floori(next)
			var out := h % 2 == 0
			_send(app, h * H, [_leg(41, 0 if out else 40, 40 if out else 0, 3, h * H), # pela rota
				_at(42, Vector2i(0 if out else 40, 13), 2, h * H)]) # sem rota: o motor já o pôs lá
		hour = next
		if i % 30 == 29:
			npcs.clock.set_status(hour, SKIP, false, 1.0)
		var step := _frame(app, made[1])
		worst = maxf(worst, step)
		leaps += 1 if step > 1.0 else 0
		stayed += 1 if npcs.nodes[43].visible and npcs.nodes[43].veil == null else 0
	eq(leaps, 0, "saltos à vista no pulo (o maior, %d cm)" % roundi(worst * 100.0))
	eq(stayed, 120, "quem não sai do lugar segue à vista o pulo todo")
	check(not npcs.nodes[41].visible and not npcs.nodes[42].visible, "quem vai e vem está fora do desenho")
	# o pulo acaba: todos à vista, no lugar que o motor diz, sem salto e no passo de gente
	npcs.clock.set_status(hour, 1.0 / 3600.0, false, 0.0)
	worst = 0.0
	for i in 60:
		worst = maxf(worst, _frame(app, made[1]))
	for id in made[1]:
		check(npcs.nodes[id].visible and npcs.nodes[id].veil == null, "%d de volta" % id)
	check(worst <= RUN_MPS * FRAME + 0.01, "e ninguém corre ao voltar (o maior passo, %d cm)" % roundi(worst * 100.0))
	eq(Grid.to_cell(npcs.nodes[42].position), app.store.npcs[42].cell, "no lugar do motor")
	for part in npcs.nodes[42].find_children("*", "GeometryInstance3D", true, false):
		eq(part.transparency, 0.0, "inteiro: %s" % part.name)
	app.queue_free()


func test_who_vanishes_fades_where_it_stood() -> void:
	var made := await _village()
	var app = made[0]
	var npcs = app.world_view.npcs
	var actor = npcs.nodes[42]
	var stood: Vector3 = actor.position
	npcs.clock.set_status(8.0, SKIP, false, 1.0)
	_send(app, 9 * H, [_at(42, Vector2i(40, 13), 2, 9 * H)])
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	check(actor.visible and actor.position.is_equal_approx(stood), "esmaece onde estava")
	check(actor._torso.transparency > 0.0 and actor._torso.transparency < 1.0, "aos poucos")
	for i in 10:
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	check(not actor.visible, "e sai do desenho")
	npcs.set_interior_hidden({42: true}) # a casa em foco passa a desenhá-lo
	npcs.clock.set_status(9.0, 1.0 / 3600.0, false, 0.0)
	for i in 60:
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	check(not actor.visible and actor.veil == null, "quem a casa em foco desenha não volta por cima dela")
	npcs.set_interior_hidden({})
	check(actor.visible, "e volta quando ela deixa")
	app.queue_free()


func test_a_paused_skip_brings_everybody_back() -> void:
	var made := await _village()
	var app = made[0]
	var npcs = app.world_view.npcs
	npcs.clock.set_status(8.0, SKIP, false, 1.0)
	_send(app, 9 * H, [_at(42, Vector2i(40, 13), 2, 9 * H)])
	for i in 12:
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	NpcActor.frozen = true # o jogador pausa no meio do pulo
	npcs.clock.set_status(9.0, 0.0, true, 0.0)
	for i in 60:
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	NpcActor.frozen = false
	check(npcs.nodes[42].visible and npcs.nodes[42].veil == null, "à vista com o mundo parado")
	eq(Grid.to_cell(npcs.nodes[42].position), Vector2i(40, 13), "no lugar do motor")
	app.queue_free()


## Pausar no meio do pulo com alguém em rota: aparece onde o motor o deixou, e ao retomar ninguém salta.
func test_who_walks_a_route_is_in_its_place_when_the_skip_is_paused() -> void:
	for veiled in [true, false]: # fora do desenho desde o pulo, ou ainda à vista quando a hora chega com o mundo já parado
		var made := await _village()
		var app = made[0]
		var npcs = app.world_view.npcs
		var walker = npcs.nodes[41]
		_send(app, 8 * H, [_leg(41, 0, 40, 3, 8 * H)])
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
		if veiled:
			npcs.clock.set_status(8.0, SKIP, false, 1.0)
			for i in 12:
				npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
			npcs.clock.tick = 8.0
		NpcActor.frozen = true
		npcs.clock.server_tick = 8
		npcs.clock.set_status(8.0 + 30.0 / 3600.0, 0.0, true, 0.0) # o motor parou com ela no meio da rua (30 s de caminhada)
		var worst := 0.0
		for i in 60:
			worst = maxf(worst, _frame(app, made[1]))
		check(walker.visible and walker.veil == null, "à vista com o mundo parado")
		walker.walk.step(NpcActor.world_tick)
		check(Vector2(walker.position.x - walker.walk.position.x, walker.position.z - walker.walk.position.z).length() < 0.2 and walker.position.x > 10.0, "no ponto da rota em que o motor está")
		NpcActor.frozen = false
		npcs.clock.set_status(npcs.clock.tick, 1.0 / 3600.0, false, 0.0)
		for i in 30:
			worst = maxf(worst, _frame(app, made[1]))
		check(worst < 0.5, "ninguém salta, nem ao retomar (o maior passo, %d cm)" % roundi(worst * 100.0))
		app.queue_free()


## O mundo sem jogador corre a 1 h por segundo, e a máquina carregada anda menos do que declara: os dois são pulo.
func test_the_idle_pace_and_a_slow_machine_are_a_skip_too() -> void:
	var clock = preload("res://Scenes/route_clock.gd").new()
	check(SkipVeil.tail(clock, 0.0, FRAME) == 0.0, "sem o motor dizer o ritmo, não há pulo")
	clock.told = true
	for pace: Array in [[1.0, 1.0, true], [0.1, SKIP, true], [300.0 / 3600.0, 300.0 / 3600.0, false]]:
		clock.rate = pace[0]
		clock.nominal = pace[1]
		eq(SkipVeil.tail(clock, 0.0, FRAME) > 0.0, pace[2], "medido %s, declarado %s" % [pace[0], pace[1]])


## Sem jogador (1 h por segundo), o passo de uma célula cabe no segundo e se vê; a rota inteira, não.
func test_in_the_idle_world_a_step_is_seen_and_a_route_is_not() -> void:
	var made := await _village()
	var app = made[0]
	var npcs = app.world_view.npcs
	npcs.clock.set_status(8.0, 1.0, false, 1.0)
	_send(app, 8 * H, [_leg(41, 0, 40, 3, 8 * H)])
	npcs.nodes[43].move_to(Vector2i(6, 8), 1.0)
	var worst := 0.0
	for i in 20:
		worst = maxf(worst, _frame(app, made[1]))
		check(npcs.nodes[43].visible and npcs.nodes[43].veil == null, "o passo se vê")
	check(npcs.nodes[43].position.x > Grid.to_world(Vector2i(5, 8)).x + 0.2, "e anda")
	check(not npcs.nodes[41].visible and worst < 0.5, "quem tem 60 m pela frente some em vez de saltar (%d cm)" % roundi(worst * 100.0))
	for i in 60:
		worst = maxf(worst, _frame(app, made[1]))
	check(npcs.nodes[41].visible and npcs.nodes[41].veil == null and worst < 0.5, "e chegando volta à vista, com o mundo ainda correndo")
	app.queue_free()


## Dentro de casa: quem conversa, quem trabalha e quem caiu voltam no lugar que a casa lhes deu, não no de antes.
func test_the_house_keeps_the_place_it_gave() -> void:
	var made := await _village()
	var app = made[0]
	var house = preload("res://Scenes/interior_view.gd").new()
	tree.root.add_child(house)
	var a = app.world_view.npcs.nodes[42]
	var b = app.world_view.npcs.nodes[43]
	house.occupant_nodes = {42: a, 43: b}
	NpcActor.world_skips = true
	NpcActor.world_leaps = true
	a.place(b.position) # o motor os pôs na mesma célula
	house._apply_social(a, {"with": 43, "initiator": true, "id": "x", "phase": "do"})
	for i in 30:
		if i == 12:
			NpcActor.world_skips = false
		a.advance_motion(FRAME)
	check(a.visible and a.veil == null, "de volta à vista")
	check(absf(a.position.distance_to(b.position) - house.SOCIAL_SIDE) < 0.05, "ao lado de quem conversa com ele, não dentro (%d cm)" % roundi(a.position.distance_to(b.position) * Grid.cell_meters * 100.0))
	NpcActor.world_skips = true
	var far: Vector3 = b.position + Vector3(4, 0, 4)
	house._place_body(a, {"pose": "fallen", "with": null}, far, false, true)
	check(a.position.distance_to(far) > 1.0, "ainda se vê onde estava")
	for i in 30:
		if i == 12:
			NpcActor.world_skips = false
		a.advance_motion(FRAME)
	check(a.visible and a.position.distance_to(far) < 0.05, "e volta onde caiu")
	house.occupant_nodes = {}
	NpcActor.world_skips = true # a casa abre no meio do pulo: quem nasce nela já nasce no lugar
	var born := NpcActor.new()
	tree.root.add_child(born)
	born.setup(99, Vector2i(5, 5), 4, null)
	born.place(far)
	check(born.visible and born.veil == null and born.position == far, "quem nasce na casa não some da porta")
	born.free()
	NpcActor.world_skips = false
	house.free()
	app.queue_free()


## O corpo do jogador que sai para o turno com o véu em curso não reaparece no mapa.
func test_who_leaves_for_work_during_the_veil_stays_away() -> void:
	var made := await _village()
	var app = made[0]
	var actor = app.world_view.npcs.nodes[43]
	actor.driven = true
	actor.set_fine(Vector2(25.5, 8.5))
	app._on_player_away(true, 43)
	for i in 30:
		_frame(app, made[1])
	check(not actor.visible and actor.veil == null, "fora do mapa, no turno")
	app._on_player_away(false, 43)
	check(actor.visible, "e volta ao sair dele")
	actor.driven = false
	app.queue_free()


func test_the_clock_that_catches_up_does_not_throw_who_walks() -> void:
	var made := await _village()
	var app = made[0]
	var npcs = app.world_view.npcs
	_send(app, 8 * H, [_leg(41, 0, 40, 3, int(npcs.clock.tick * H))])
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	npcs.clock.set_status(npcs.clock.tick + 20.0 / 3600.0, 1.0 / 3600.0, false, 0.0) # 20 s de atraso de uma vez: 28 m de rua
	var worst := 0.0
	for i in 45:
		worst = maxf(worst, _frame(app, made[1]))
	check(worst < 0.5, "sem salto (o maior passo, %d cm)" % roundi(worst * 100.0))
	check(npcs.nodes[41].visible and npcs.nodes[41].veil == null and npcs.nodes[41].position.x > 15.0, "segue de onde o motor está")
	app.queue_free()


func test_outside_the_skip_nothing_changes() -> void:
	var made := await _village()
	var npcs = made[0].world_view.npcs
	for rate in [1.0 / 3600.0, 300.0 / 3600.0]: # a régua toda, até 300×
		npcs.clock.set_status(npcs.clock.tick, rate, false, 0.0)
		_send(made[0], int(npcs.clock.tick * H), [_leg(41, 0, 40, 3, int(npcs.clock.tick * H))])
		for i in 20:
			npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
			check(npcs.nodes[41].veil == null and npcs.nodes[41].visible, "à vista a %d×" % roundi(rate * 3600.0))
	made[0].queue_free()
	await tree.process_frame
	check(not NpcActor.world_skips, "o pulo não passa para outro mundo")


## O pulo começa com o cliente ainda em pausa: as primeiras mudanças chegam antes de o status dizer que o tempo corre.
func test_the_first_changes_come_with_the_clock_still_paused() -> void:
	var made := await _village()
	var app = made[0]
	var npcs = app.world_view.npcs
	NpcActor.frozen = true
	npcs.clock.set_status(8.0, 0.0, true, 0.0)
	var worst := 0.0
	for h in [9, 10, 11]:
		var stood: Vector3 = npcs.nodes[42].position
		var seen: bool = npcs.nodes[42].visible
		_send(app, h * H, [_at(42, Vector2i(40 if h % 2 == 1 else 0, 13), 2, h * H)])
		_frame(app, made[1])
		if seen and npcs.nodes[42].visible: # do quadro de antes da mudança ao de depois
			worst = maxf(worst, stood.distance_to(npcs.nodes[42].position) * Grid.cell_meters)
		for i in 3:
			worst = maxf(worst, _frame(app, made[1]))
	check(worst <= 0.5, "ninguém salta (o maior passo, %d cm)" % roundi(worst * 100.0))
	for i in 30:
		worst = maxf(worst, _frame(app, made[1]))
	check(worst <= 0.5 and npcs.nodes[42].visible, "e volta à vista ainda na pausa (%d cm)" % roundi(worst * 100.0))
	eq(Grid.to_cell(npcs.nodes[42].position), app.store.npcs[42].cell, "onde o motor o pôs")
	NpcActor.frozen = false
	app.queue_free()


## O retrato novo refaz o corpo (saiu do escopo e voltou, ou a aparência mudou) noutro lugar, no mesmo quadro.
func test_a_body_made_anew_elsewhere_fades_in() -> void:
	var made := await _village()
	var app = made[0]
	var npcs = app.world_view.npcs
	var info: Dictionary = app.store.npcs[42]
	npcs.on_removed(42)
	info.cell = Vector2i(40, 13)
	npcs.spawn(info)
	check(not npcs.nodes[42].visible, "não aparece de repente 60 m adiante")
	var worst := 0.0
	for i in 30:
		worst = maxf(worst, _frame(app, made[1]))
	check(worst <= 0.5 and npcs.nodes[42].visible and npcs.nodes[42].veil == null, "aparece aos poucos, já no lugar")
	npcs.on_removed(42)
	npcs.spawn(info)
	check(npcs.nodes[42].visible and npcs.nodes[42].veil == null, "refeito no mesmo lugar, nada muda na tela")
	app.queue_free()


## O corpo do jogador, que o motor levou longe no pulo: a câmera vai com ele, e ele aparece aos poucos no lugar novo.
func test_the_player_body_fades_in_where_the_engine_took_it() -> void:
	var made := await _village()
	var app = made[0]
	var actor = app.world_view.npcs.nodes[43]
	actor.driven = true
	actor.set_fine(Vector2(5.6, 8.5))
	check(actor.visible and actor.veil == null, "um passo não some com ele")
	actor.set_fine(Vector2(25.5, 8.5))
	check(not actor.visible, "fora do desenho no quadro do salto")
	for i in 30:
		_frame(app, made[1])
	check(actor.visible and actor.veil == null and Grid.to_cell(actor.position) == Vector2i(25, 8), "e à vista no lugar novo")
	actor.driven = false
	app.queue_free()


## Numa vila grande o começo do pulo é repartido: as peças de LISTS bonecos por quadro, e quem espera a vez segue à vista, parado.
func test_the_start_of_the_skip_is_spread_over_frames() -> void:
	var clock = preload("res://Scenes/route_clock.gd").new()
	var listed := 0
	for i in SkipVeil.LISTS * 3:
		listed += 1 if SkipVeil._may_list() else 0
	check(listed <= SkipVeil.LISTS, "%d num quadro" % listed)
	SkipVeil.tail(clock, 0.0, FRAME)
	check(SkipVeil._may_list(), "e no quadro seguinte, mais")
