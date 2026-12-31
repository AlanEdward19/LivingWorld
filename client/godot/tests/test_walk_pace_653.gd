extends "res://tests/test_base.gd"
## #653/#660 (AD-418): quem anda na tela não salta quando o ritmo do mundo muda (3× → 1× encolhia a folga de 6 s para 2 s, o relógio da
## rota voltava ~6 s e a pessoa da rua recuava uma célula num quadro); o lado da faixa (LANE) não vira inteiro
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


## Pouco à frente do motor (3× → 1× encolhe a folga de 6 s para 2 s): o relógio não volta, anda mais devagar por poucos segundos.
func test_route_clock_a_little_ahead_waits_for_the_engine_without_going_back() -> void:
	var clock := RouteClock.new()
	var engine := 10.0
	clock.set_status(engine, ONE_X, false)
	clock.observe(10)
	var run: Array = _run(clock, engine, ONE_X, ONE_X, 5.0)
	clock.set_status(run[0], 3.0 * ONE_X, false) # speed:3
	run = _run(clock, run[0], 3.0 * ONE_X, 3.0 * ONE_X, 1.0)
	clock.tick = run[0] + 3.5 * ONE_X
	var worst: float = run[1]
	var was := clock.tick
	clock.set_status(run[0], ONE_X, false) # speed:1: a folga cai para 2 s
	worst = maxf(worst, (was - clock.tick) * 3600.0)
	run = _run(clock, run[0], ONE_X, ONE_X, 5.0)
	worst = maxf(worst, run[1])
	check(worst <= 0.0, "o relógio não volta: voltou %.2f s de mundo" % worst)
	check(absf(clock.tick - run[0]) * 3600.0 < 2.0, "e em 5 s alcança o motor: %.2f s à frente" % ((clock.tick - run[0]) * 3600.0))


## O motor que segura o mundo (o sandbox, a conversa): `atMs` parado. O relógio não foge dele, e o que volta de uma vez está em `jumped`.
func test_route_clock_with_the_world_held_never_runs_away_from_the_engine() -> void:
	var clock := RouteClock.new()
	var engine := 7.0
	clock.set_status(engine, ONE_X, false)
	clock.observe(7)
	clock.jumped = 0.0
	for pace in [3.0, 1.0, 3.0, 1.0]:
		var was := clock.tick
		clock.set_status(engine, pace * ONE_X, false)
		check(is_equal_approx((clock.tick - was) * 3600.0, clock.jumped * 3600.0), "%d×: o que voltou (%.2f s) é o que o relógio diz (%.2f s)" % [pace, (was - clock.tick) * 3600.0, -clock.jumped * 3600.0])
		clock.jumped = 0.0
		_run(clock, engine, 0.0, pace * ONE_X, 20.0)
		check((clock.tick - engine) * 3600.0 < pace * 4.0 + 0.1, "não foge do motor: %.2f s à frente" % ((clock.tick - engine) * 3600.0))
		clock.jumped = 0.0


## De 10×, 60× ou 300× para 1× com o aviso atrasado: em poucos segundos reais o relógio está com o motor, no passo normal. Controle: a
## esperar o motor a meio passo, 1 s de atraso levava 2 min a 60× e 10 min a 300×.
func test_after_a_late_notice_of_1x_the_clock_is_back_with_the_engine_in_seconds() -> void:
	for fast in [10.0, 60.0, 300.0]:
		for late_s in [0.3, 1.0]:
			var clock := RouteClock.new()
			var engine := 10.0
			clock.set_status(engine, fast * ONE_X, false)
			clock.observe(10)
			var run: Array = _run(clock, engine, fast * ONE_X, fast * ONE_X, 4.0)
			clock.jumped = 0.0
			for i in int(late_s * 30.0): # o motor já está a 1×; o relógio ainda não sabe
				clock.advance(FRAME)
			engine = run[0] + late_s * ONE_X
			var was := clock.tick
			clock.set_status(engine, ONE_X, false)
			var tag := "%d× → 1×, aviso %.1f s atrasado" % [fast, late_s]
			check((was - engine) * 3600.0 > fast * late_s * 0.5, "%s: o relógio ficou mesmo à frente: %.0f s" % [tag, (was - engine) * 3600.0])
			check(is_equal_approx(was + clock.jumped, clock.tick), "%s: o que voltou está em `jumped`" % tag)
			run = _run(clock, engine, ONE_X, ONE_X, 4.0)
			check(absf(clock.tick - run[0]) * 3600.0 <= 2.1, "%s: em 4 s está com o motor: %.1f s à frente" % [tag, (clock.tick - run[0]) * 3600.0])
			was = clock.tick
			_run(clock, run[0], ONE_X, ONE_X, 1.0)
			check(absf((clock.tick - was) * 3600.0 - 1.0) < 0.25, "%s: e no passo normal: %.2f s de mundo num segundo" % [tag, (clock.tick - was) * 3600.0])


## A cidade chega antes do primeiro status: o relógio do jogo já anda a 1×, e o status põe o ritmo do motor.
func test_before_the_first_status_the_game_clock_runs_at_real_time() -> void:
	var clock := RouteClock.new()
	clock.start_real_time()
	clock.observe(11)
	for i in 60:
		clock.advance(FRAME)
	check(absf((clock.tick - 11.0) * 3600.0 - 60.0 * FRAME) < 0.05, "2 s reais são 2 s de mundo: %.2f" % ((clock.tick - 11.0) * 3600.0))
	clock.set_status(11.001, 60.0 * ONE_X, false)
	check(is_equal_approx(clock.rate, 60.0 * ONE_X), "o primeiro status manda no ritmo")
	var app = await S.T.make_app(tree, S.transport(S.city()))
	check(app.world_view.npcs.clock.server_at >= 0.0 or app.world_view.npcs.clock.rate < 0.01, "o jogo liga o relógio assim")
	app.queue_free()


## Quem está à vista quando o relógio volta: não recua nem corre. Quem está fora da vista vai na hora para onde o motor diz.
## #615 mudou o que se cobra aqui: a #653 mantinha o passo (1,2 a 1,6 m/s) e a pessoa esperava no fim da perna, desenhada até 40 m à frente de
## onde o motor a tem o caminho todo. Agora ela para de pé onde está (pose de parada, sem arrastar o passo) até o motor alcançá-la, e segue no passo dela.
func test_when_the_clock_goes_back_who_is_in_view_stands_until_the_engine_catches_up_and_the_rest_is_put_right() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.tick = 11.0
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	var legs: Array = []
	for id in [81, 82]:
		var cells: Array = []
		for x in 61:
			cells.append([x, 13 if id == 81 else 23])
		var leg := S.walk_payload(id, S.xy(cells), 0, 0)
		leg["currentAction"] = 2
		for key in ["actionStartedAtMs", "routeDepartedAtMs"]:
			leg[key] = 11 * H
		leg["routeArrivalAtMs"] = 11 * H + 64000 # 1,4 m/s
		legs.append(leg)
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": legs}))
	npcs.clock.tick = 11.0 + 40.0 * ONE_X # 40 s à frente da saída: o motor está nos 10 s
	npcs.advance(0.0, Vector3.ZERO, 40.0, false, false)
	for id in [81, 82]:
		npcs.nodes[id].walk.from_tick = 11.0
		npcs.nodes[id].walk.step(npcs.clock.tick)
		npcs.nodes[id].position = npcs.nodes[id].walk.position
	var here: Vector3 = npcs.nodes[81].position
	npcs.clock.tick -= 30.0 * ONE_X
	npcs._keep_place(-30.0 * ONE_X, func(actor) -> bool: return actor.npc_id == 81)
	var last: float = here.x
	var back := 0.0
	var fastest := 0.0
	var dragging := 0
	for f in int(12.0 / FRAME):
		npcs.clock.tick += FRAME * ONE_X
		npcs.advance(0.0, Vector3.ZERO, 40.0, false, false)
		var actor = npcs.nodes[81]
		actor.walk.step(npcs.clock.tick)
		var moved: float = (actor.walk.centre.x - last) * Grid.cell_meters / FRAME
		last = actor.walk.centre.x
		back = minf(back, moved)
		fastest = maxf(fastest, moved)
		dragging += 1 if f > 1 and moved > 0.01 and moved < 0.8 else 0
		if f == 0:
			var other = npcs.nodes[82]
			check(absf(other.walk.centre.x - 0.5 - 10.0 * 1.4 / Grid.cell_meters) < 0.3, "fora da vista: já onde o motor diz (x=%.1f)" % other.walk.centre.x)
	check(back > -0.001 and fastest < 1.6, "à vista: nunca para trás e sem correr: de %.2f a %.2f m/s" % [back, fastest])
	check(dragging == 0, "sem câmera lenta: %d quadros a menos de 0,8 m/s" % dragging)
	check(npcs.nodes[81].walk.waiting and npcs.nodes[81].walk.halt > 0.0, "de pé à espera, na pose de parada")
	var at: Vector3 = npcs.nodes[81].position
	var ahead: float = npcs.nodes[81].walk.early
	check(ahead > 17.0 * ONE_X and ahead < 19.0 * ONE_X, "12 s de pé descontam 12 dos 30 s (%.1f s)" % (ahead / ONE_X))
	npcs._keep_place(10.0 * ONE_X, func(_actor) -> bool: return true) # o relógio adianta: ela já andou esse tempo
	check(absf(npcs.nodes[81].walk.early - (ahead - 10.0 * ONE_X)) < 0.001 * ONE_X, "a dianteira é gasta antes de qualquer salto")
	npcs.clock.tick += 10.0 * ONE_X
	npcs.advance(0.0, Vector3.ZERO, 40.0, false, false)
	check(npcs.nodes[81].position.distance_to(at) < 0.2, "sem sair do lugar")
	for f in int(12.0 / FRAME):
		npcs.clock.tick += FRAME * ONE_X
		npcs.advance(0.0, Vector3.ZERO, 40.0, false, false)
	var engine_x: float = 0.5 + (npcs.clock.tick - 11.0) / ONE_X * 60.0 / 64.0
	var off: float = absf(npcs.nodes[81].walk.centre.x - engine_x) * Grid.cell_meters
	check(not npcs.nodes[81].walk.waiting and off < 1.0, "e volta a andar junto do motor: %.2f m" % off)
	app.queue_free()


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


## O aviso que faz o relógio voltar e a perna nova chegam antes do mesmo quadro: a perna nova já nasce na hora certa e não é acertada de novo.
## E quem ficou adiantado por estar à vista, ao sair da vista, volta a sair na hora do motor.
func test_a_route_that_arrives_with_the_clock_going_back_is_not_moved_twice() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.get_viewport().get_camera_3d().clear_current(false) # sem câmera, à vista é o raio: a pessoa conta como vista (fora da tela, a volta a acertaria de qualquer jeito)
	npcs.clock.tick = 11.0
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	npcs.clock.tick = 11.0
	npcs.clock.jumped = -30.0 * ONE_X
	var cells: Array = []
	for x in 30:
		cells.append([x, 13])
	var leg := S.walk_payload(91, S.xy(cells), 0, 0)
	leg["currentAction"] = 2
	for key in ["actionStartedAtMs", "routeDepartedAtMs"]:
		leg[key] = 11 * H
	leg["routeArrivalAtMs"] = 11 * H + 32000
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [leg]}))
	npcs.advance(0.0, Vector3.ZERO, 40.0, false, false)
	var walk = npcs.nodes[91].walk
	check(npcs._in_view(npcs.nodes[91], Vector3.ZERO, 40.0), "ela está à vista")
	check(absf(walk.from_tick - 11.0) * 3600.0 < 0.5, "a perna nova sai na hora do motor: %.1f s fora" % ((walk.from_tick - 11.0) * 3600.0))
	check(npcs.clock.jumped == 0.0, "a volta foi consumida")
	npcs._keep_place(-20.0 * ONE_X, func(_actor) -> bool: return true)
	check(absf(walk.from_tick - 11.0 + 20.0 * ONE_X) * 3600.0 < 0.5, "à vista: 20 s à frente do motor")
	npcs._keep_place(-5.0 * ONE_X, func(_actor) -> bool: return false)
	check(absf(walk.from_tick - 11.0) * 3600.0 < 0.5 and walk.early == 0.0, "fora da vista: de volta à hora do motor (%.1f s fora)" % ((walk.from_tick - 11.0) * 3600.0))
	app.queue_free()


## Conta as vezes em que a transformação do corpo é refeita, também quando a posição gravada é a mesma: uma peça filha, como o tronco.
class Probe extends Node3D:
	var redone := 0

	func _init() -> void:
		set_notify_transform(true)

	func _notification(what: int) -> void:
		if what == NOTIFICATION_TRANSFORM_CHANGED:
			redone += 1


func _redone(npcs, probe: Probe, frames: int) -> int:
	probe.force_update_transform()
	probe.redone = 0
	for f in frames:
		npcs.clock.tick += FRAME * ONE_X
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
		probe.force_update_transform()
	return probe.redone


## Quem está parado não refaz o corpo: a soma de um passo de lado igual a zero, gravada todo quadro, refazia as peças da vila inteira
## (150 pessoas paradas: 149 → 107 FPS na medida conjunta). Em pé no lugar, à espera da hora de sair e já no fim da rota.
func test_someone_who_stands_still_does_not_redo_the_body_every_frame() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.tick = 11.0
	var still := {"id": {"value": 60}, "location": {"x": 0, "y": 3}, "currentAction": 2, "city": {"value": "city-a"}, "actionStartedAtMs": 10 * H}
	var people: Array = [still]
	for leg: Array in [[61, 6, 11 * H + 600000, 11 * H + 610000], [62, 9, 11 * H, 11 * H + 3000], [63, 12, 11 * H, 11 * H + 60000]]:
		var way := S.xy([[0, leg[1]], [1, leg[1]], [2, leg[1]]] if leg[0] != 63 else range(40).map(func(x): return [x, 12]))
		var walker := S.walk_payload(leg[0], way, 0, 0)
		walker.merge({"currentAction": 2, "actionStartedAtMs": leg[2], "routeDepartedAtMs": leg[2], "routeArrivalAtMs": leg[3]}, true)
		people.append(walker)
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": people}))
	for f in 240: # 8 s: assentam no lugar, e quem ia a 2 células daqui chega
		npcs.clock.tick += FRAME * ONE_X
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	var probes := {}
	for id in [60, 61, 62, 63]:
		probes[id] = Probe.new()
		npcs.nodes[id].add_child(probes[id])
	eq(_redone(npcs, probes[60], 60), 0, "em pé no lugar: nenhuma transformação refeita em 60 quadros")
	check(npcs.nodes[61].walk != null and npcs.nodes[61].walk.waiting, "a 61 espera a hora de sair, com a rota na mão")
	eq(_redone(npcs, probes[61], 60), 0, "à espera de sair: nenhuma")
	check(not npcs.nodes[62].is_moving(), "a 62 chegou")
	eq(_redone(npcs, probes[62], 60), 0, "no fim da rota: nenhuma")
	check(_redone(npcs, probes[63], 60) >= 60, "controle: quem anda refaz em todo quadro")
	probes[60].redone = 0
	npcs.nodes[60].position += Vector3.ZERO
	probes[60].force_update_transform()
	eq(probes[60].redone, 1, "controle: a sonda vê a posição gravada com o mesmo valor")
	app.queue_free()


## Quem anda e vira a esquina refaz o corpo uma vez por quadro, e não uma pela posição e outra pelo giro; vira para o rumo certo, e mil quadros a
## virar não mudam o tamanho do corpo.
func test_walking_and_turning_writes_the_body_once_a_frame_and_keeps_its_size() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.tick = 11.0
	var way: Array = []
	for i in 20: # degraus: vira 45° a cada célula ou duas
		way.append([i, i / 2])
	var walker := S.walk_payload(64, S.xy(way), 0, 0)
	walker.merge({"currentAction": 2, "actionStartedAtMs": 11 * H, "routeDepartedAtMs": 11 * H, "routeArrivalAtMs": 11 * H + 26000}, true)
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [walker]}))
	var actor = npcs.nodes[64]
	var size: Vector3 = actor.scale
	var turned := 0
	for f in 600:
		var yaw: float = actor.rotation.y
		var walked: Vector3 = actor.position
		npcs.clock.tick += FRAME * ONE_X
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
		if absf(angle_difference(yaw, actor.rotation.y)) > 0.0001:
			turned += 1
			check(walked.distance_to(actor.position) < 0.1, "vira sem salto")
	check(turned > 60, "controle: virou em %d quadros" % turned)
	check(absf(angle_difference(actor.rotation.y, atan2(actor.walk.heading.x, actor.walk.heading.z))) < 1.0, "olha para onde anda")
	for k in 1000:
		actor._draw_at(actor.position, Vector3(sin(k * 2.0), 0.0, cos(k * 2.0)), FRAME)
	check(actor.scale.distance_to(size) < 0.0001, "o tamanho do corpo é o mesmo: %s e %s" % [size, actor.scale])
	for k in 60:
		actor._draw_at(actor.position, Vector3(1, 0, 0), FRAME)
	check(absf(angle_difference(actor.rotation.y, PI * 0.5)) <= 0.0021, "acaba virado para o rumo certo")
	app.queue_free()


## O relógio que volta com a pessoa já num trecho adiante, sem `rewind`: ela fica no começo dele, na faixa, na reta e na esquina. Dividido
## pelo alcance da esquina (0 na reta), o lado dava um ponto que não existe, e na esquina jogava o corpo a várias células da rua.
func test_a_clock_that_goes_back_keeps_the_body_on_the_street() -> void:
	for cells in [[Vector2i(2, 2), Vector2i(3, 2), Vector2i(4, 2), Vector2i(5, 2)], [Vector2i(2, 2), Vector2i(3, 2), Vector2i(4, 2), Vector2i(4, 3)]]:
		var walk := RouteWalk.new()
		check(walk.setup(cells, 0.0, 1.0, Grid.to_world(cells[0])), "monta")
		walk.step(1.0)
		check(walk.done, "chegou")
		walk.step(0.4)
		var corner := Grid.to_world(cells[2])
		check(walk.position.is_finite() and not walk.done, "o ponto existe (%s)" % walk.position)
		check(walk.position.distance_to(corner) <= RouteWalk.LANE * sqrt(2.0) + 0.001, "no começo do último trecho, na faixa (%s)" % walk.position)
