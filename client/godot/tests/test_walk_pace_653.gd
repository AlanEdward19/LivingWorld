extends "res://tests/test_base.gd"
## #653/#660 (AD-418): quem anda na tela não salta. O relógio da rota nunca volta no mesmo mundo quando o ritmo muda (3× → 1× encolhia a
## folga de 6 s para 2 s e o relógio voltava ~6 s: a pessoa da rua recuava uma célula num quadro); o lado da faixa (LANE) não vira inteiro
## na esquina (0,2–0,4 m de lado num quadro, toda esquina); e o passo sem rota anda no tempo do mundo (o motor que segura o mundo, a conversa,
## não deixa ninguém deslizar no tempo real).

const RouteClock := preload("res://Scenes/route_clock.gd")
const RouteWalk := preload("res://Scenes/route_walk.gd")
const S := preload("res://tests/test_street_life.gd")
const Grid := preload("res://Scenes/grid.gd")

const ONE_X := 1.0 / 3600.0 ## 1×: um segundo de mundo por segundo real (em horas por segundo)
const FRAME := 1.0 / 30.0
const H := 3600000


## Anda `seconds` a 30 qps com o motor em `engine_rate` (horas/s), lendo o status a cada 1 s (a barra do relógio); devolve
## [motor, a maior volta do relógio num quadro ou numa leitura, em segundos de mundo].
func _run(clock: RouteClock, engine: float, engine_rate: float, declared: float, seconds: float) -> Array:
	var back := 0.0
	var frames := int(seconds * 30.0)
	for i in frames:
		var was := clock.tick
		clock.advance(FRAME)
		engine += engine_rate * FRAME
		back = maxf(back, (was - clock.tick) * 3600.0)
		if i % 30 == 29:
			was = clock.tick
			clock.set_status(engine, declared, false)
			back = maxf(back, (was - clock.tick) * 3600.0)
	return [engine, back]


## Controle: com o snap de antes (|relógio − motor| > folga → vai para o motor), a volta a 1× é de ~4–6 s.
func test_route_clock_never_goes_back_when_the_speed_drops_from_3x_to_1x() -> void:
	var clock := RouteClock.new()
	var engine := 10.0
	clock.set_status(engine, ONE_X, false)
	clock.observe(10)
	var run: Array = _run(clock, engine, ONE_X, ONE_X, 5.0)
	clock.set_status(run[0], 3.0 * ONE_X, false) # speed:3
	run = _run(clock, run[0], 3.0 * ONE_X, 3.0 * ONE_X, 1.0)
	clock.tick = run[0] + 5.0 * 3.0 * ONE_X # o relógio correu 5 s reais à frente no ritmo de 3× (dentro da folga de 6 s)
	var worst: float = run[1]
	var was := clock.tick
	clock.set_status(run[0], ONE_X, false) # speed:1: a folga cai para 2 s
	worst = maxf(worst, (was - clock.tick) * 3600.0)
	run = _run(clock, run[0], ONE_X, ONE_X, 30.0)
	worst = maxf(worst, run[1])
	check(worst <= 0.0, "o relógio não volta na troca de ritmo: voltou %.2f s de mundo" % worst)
	check(absf(clock.tick - run[0]) * 3600.0 < 2.0, "e alcança o motor: %.2f s à frente" % ((clock.tick - run[0]) * 3600.0))


## O motor que segura o mundo (o sandbox, a conversa): `atMs` parado. Controle: de antes, 3× → 1× voltava ~6 s.
func test_route_clock_with_the_world_held_does_not_go_back_on_speed_changes() -> void:
	var clock := RouteClock.new()
	var engine := 7.0
	clock.set_status(engine, ONE_X, false)
	clock.observe(7)
	var worst := 0.0
	for pace in [3.0, 1.0, 3.0, 1.0]:
		var was := clock.tick
		clock.set_status(engine, pace * ONE_X, false)
		worst = maxf(worst, (was - clock.tick) * 3600.0)
		var run: Array = _run(clock, engine, 0.0, pace * ONE_X, 20.0)
		worst = maxf(worst, run[1])
	check(worst <= 0.0, "com o mundo seguro o relógio não volta: voltou %.2f s" % worst)
	check((clock.tick - engine) * 3600.0 < 7.0, "nem foge do motor: %.2f s à frente" % ((clock.tick - engine) * 3600.0))


## De 60× (ou 300×) para 1× com o aviso meio segundo atrasado: o relógio espera o motor, nesta leitura e nas seguintes. Controle: com a
## distância medida no ritmo novo (30 s de mundo), voltava 29 s de uma vez.
func test_route_clock_does_not_go_back_from_a_fast_speed_to_1x_when_the_notice_is_late() -> void:
	for fast in [10.0, 60.0, 300.0]:
		var clock := RouteClock.new()
		var engine := 10.0
		clock.set_status(engine, fast * ONE_X, false)
		clock.observe(10)
		var run: Array = _run(clock, engine, fast * ONE_X, fast * ONE_X, 4.0)
		var worst: float = run[1]
		for i in 30: # o motor já está a 1×; o relógio ainda não sabe
			clock.advance(FRAME)
		var was := clock.tick
		engine = run[0] + ONE_X
		clock.set_status(engine, ONE_X, false)
		worst = maxf(worst, (was - clock.tick) * 3600.0)
		check((clock.tick - engine) * 3600.0 > fast * 0.5, "%d×: o relógio ficou mesmo à frente: %.0f s" % [fast, (clock.tick - engine) * 3600.0])
		run = _run(clock, engine, ONE_X, ONE_X, fast * 3.0)
		worst = maxf(worst, run[1])
		check(worst <= 0.0, "%d× → 1×: o relógio não volta: voltou %.1f s de mundo" % [fast, worst])
		check((clock.tick - run[0]) * 3600.0 < 3.0, "%d× → 1×: e o motor o alcança: %.1f s à frente" % [fast, (clock.tick - run[0]) * 3600.0])


func test_route_clock_still_follows_another_world_and_the_end_of_a_skip() -> void:
	var clock := RouteClock.new()
	clock.set_status(100.0, 8.0, false) # o pulo: 8 h por segundo
	clock.observe(100)
	for i in 10:
		clock.advance(FRAME)
	clock.set_status(100.0 + 13.0 / 3600.0, ONE_X, false) # o fim do pulo: o relógio 1 h à frente volta ao motor (AD-404)
	check(absf(clock.tick - (100.0 + 13.0 / 3600.0)) * 3600.0 < 3.0, "o fim do pulo vai para o motor: %.0f s" % ((clock.tick - 100.0) * 3600.0))
	clock.set_status(20.0, ONE_X, false) # outro mundo
	check(absf(clock.tick - 20.0) < 0.01, "outro mundo, outra hora: %.3f" % clock.tick)


## Controle: com o lado do trecho de antes, o boneco pula 0,2 célula de lado no quadro da esquina.
func test_the_lane_offset_turns_the_corner_without_a_sideways_jump() -> void:
	var walk := RouteWalk.new()
	var cells := [Vector2i(0, 0), Vector2i(1, 0), Vector2i(2, 0), Vector2i(2, 1), Vector2i(2, 2), Vector2i(3, 2), Vector2i(3, 3)]
	check(walk.setup(cells, 0.0, 1.0, Grid.to_world(cells[0])), "a caminhada monta")
	var worst := 0.0
	var steps := 600
	walk.step(0.0)
	var last := walk.position
	for i in range(1, steps + 1):
		walk.step(float(i) / steps)
		worst = maxf(worst, Vector2(walk.position.x - last.x, walk.position.z - last.z).length())
		last = walk.position
	var ideal := walk.total / steps
	check(worst < ideal * 3.0, "o maior passo de um quadro é %.4f célula para %.4f do passo (sem salto de lado na esquina)" % [worst, ideal])


## Controle: com o passo no tempo real (antes), o motor seguro deixa a pessoa andar 1,4 m por segundo real (a conversa: 50–1800 m/s de mundo).
func test_a_step_without_route_follows_world_time_when_the_engine_holds_the_world() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 42}, "location": {"x": 0, "y": 3}, "currentAction": 2,
		"city": {"value": "city-a"}, "actionStartedAtMs": 10 * H}]}))
	var actor = npcs.nodes[42]
	npcs.clock.set_status(11, ONE_X, false)
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false) # o relógio publica o ritmo
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 42}, "location": {"x": 10, "y": 3}, "currentAction": 2,
		"city": {"value": "city-a"}, "actionStartedAtMs": 11 * H}]}))
	var before: Vector3 = actor.position
	npcs.advance(1.0, Vector3.ZERO, 40.0, false, false)
	var walked: float = before.distance_to(actor.position) * Grid.cell_meters
	check(walked > 1.0 and walked < 1.8, "a 1×, um passo de gente por segundo: %.2f m" % walked)
	for i in 10:
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	actor.pose_now()
	eq(actor._last_effective, "walk", "a 1× as pernas andam")
	npcs.clock.rate = ONE_X * 0.001 # o motor segurou o mundo (a conversa): o ritmo medido cai
	before = actor.position
	npcs.advance(1.0, Vector3.ZERO, 40.0, false, false)
	walked = before.distance_to(actor.position) * Grid.cell_meters
	check(walked < 0.05, "com o mundo seguro ninguém desliza: %.3f m num segundo real" % walked)
	actor.pose_now()
	check(actor.is_moving(), "o passo ficou no meio")
	eq(actor._last_effective, "idle", "no meio do passo e o mundo seguro: parada em pé, sem marcar passo nem trabalhar no meio da rua")
	# o passo do jogador ao sair da conversa: o ritmo medido volta de ~0 a 1× no meio dele. Controle: na proporção do ritmo, acabava num quadro
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	actor.move_to(actor.cell + Vector2i(1, 0), 1.0, true)
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	npcs.clock.rate = ONE_X
	before = actor.position
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	walked = before.distance_to(actor.position) * Grid.cell_meters
	check(walked < 1.0, "o passo do jogador não acaba num quadro quando o mundo volta a andar: %.2f m" % walked)
	npcs.clock.server_at = -1.0 # sem leitura: o renderizador volta o ritmo publicado a 0 (o passo no tempo real dos outros testes)
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	app.queue_free()
