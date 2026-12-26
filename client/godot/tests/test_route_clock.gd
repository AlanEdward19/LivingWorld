extends "res://tests/test_base.gd"
## #596 (AD-404): o relógio da rota (`route_clock.gd`) segue o instante do motor (`atMs` do status, com a fração) nos dois sentidos.
## O fim do pulo deixava o relógio 1 h à frente (o mundo parava para quem olha) ou 50 min atrás; o relógio da barra relê o status a cada 1 s.

const RouteClock := preload("res://Scenes/route_clock.gd")
const T := preload("res://tests/test_inspector.gd")
const HOUR_MS := 3600000
const ONE_X := 1.0 / 3600.0 ## 1×: um segundo de mundo por segundo real (em horas por segundo)


## O pulo: 8 h de mundo por segundo em passos de 5 min; o delta só diz a hora cheia.
func _skipping_clock(hour: int) -> RouteClock:
	var clock := RouteClock.new()
	clock.set_status(float(hour), 8.0, false)
	clock.observe(hour)
	return clock


func test_route_clock_after_skip_ahead_returns_to_the_engine_and_walks_next_frame() -> void:
	var clock := _skipping_clock(100)
	for i in 10:
		clock.advance(1.0 / 30.0)
	eq(clock.tick, 101.0, "no pulo o relógio corre até o tick em curso (a hora seguinte)")
	var engine := 100.0 + 13.0 / 3600.0 # o motor parou às 100:00:13 ao voltar a 1×
	clock.set_status(engine, ONE_X, false)
	check(absf(clock.tick - engine) * 3600.0 < 3.0, "a 1×, a menos de alguns segundos do motor: %.0f s à frente" % ((clock.tick - engine) * 3600.0))
	var before := clock.tick
	clock.advance(1.0 / 30.0)
	check(clock.tick > before, "quem anda volta a andar no quadro seguinte (sem tempo morto)")


func test_route_clock_after_skip_behind_jumps_to_the_engine_instant() -> void:
	var clock := _skipping_clock(100)
	clock.tick = 100.0 # parado na hora cheia que o delta disse
	var engine := 100.0 + 50.0 / 60.0 # o motor está às 100:50
	clock.set_status(engine, ONE_X, false)
	check(absf(clock.tick - engine) * 3600.0 < 3.0, "a 1×, não fica 50 min atrás: %.0f s" % ((clock.tick - engine) * 3600.0))


## #615: o pulo parou com o relógio 15 s à frente (menos que FAR_S): todos vão para onde o motor os tem, ainda sob o véu do pulo. Antes, quem estava
## à vista ficava 15 s (21 m) adiante. De 60× para 1×, sem véu, quem está à vista continua no lugar.
func test_the_end_of_a_skip_puts_everybody_where_the_engine_has_them_and_a_speed_change_does_not() -> void:
	for skip in [true, false]:
		var clock := RouteClock.new()
		clock.set_status(100.0, 8.0 if skip else 60.0 * ONE_X, false)
		clock.observe(100)
		clock.tick = 100.0 + 15.0 * ONE_X
		clock.set_status(100.0, ONE_X, false)
		check(absf(clock.tick - 100.0) < 0.001 * ONE_X, "o relógio volta ao motor")
		eq(clock.jumped == -INF, skip, "todos com o motor" if skip else "controle: quem está à vista fica (%.1f s)" % (clock.jumped * 3600.0))
		clock.jumped = 0.0
		clock.tick += 15.0 * ONE_X
		clock.set_status(100.0, ONE_X, false)
		check(clock.jumped > -1.0, "depois do pulo, a regra de sempre")


func test_route_clock_small_error_converges_without_a_jump() -> void:
	var clock := RouteClock.new()
	clock.set_status(10.0, ONE_X, false)
	clock.tick = 10.0 + 1.0 / 3600.0 # 1 s à frente: dentro da folga, sem salto para trás
	clock.set_status(10.0, ONE_X, false)
	eq(clock.tick, 10.0 + 1.0 / 3600.0, "erro pequeno não salta")
	var worst := 0.0
	var least := INF
	for i in 180: # 6 s a 30 qps
		var was := clock.tick
		clock.advance(1.0 / 30.0)
		var step := (clock.tick - was) / (ONE_X / 30.0)
		worst = maxf(worst, step)
		least = minf(least, step)
	check(least >= 0.8 - 1e-6 and worst <= 1.2 + 1e-6, "o passo fica entre 0,8× e 1,2× do ritmo: %.2f–%.2f" % [least, worst])
	var engine := 10.0 + 6.0 * ONE_X # o motor andou 6 s no ritmo
	check(absf(clock.tick - engine) * 3600.0 < 0.2, "e o erro some: %.2f s" % ((clock.tick - engine) * 3600.0))


## #596: na máquina carregada o motor anda menos que o ritmo declarado (a gravação viu o relógio 13 → 97 s à frente numa rodada).
func test_route_clock_follows_an_engine_slower_than_declared() -> void:
	var clock := RouteClock.new()
	var engine := 10.0
	clock.set_status(engine, ONE_X, false)
	clock.observe(10)
	var worst_ahead := 0.0
	var worst_step := 0.0
	for poll in 30: # 60 s, uma leitura a cada 2 s; o motor anda metade do declarado
		for i in 60:
			var was := clock.tick
			clock.advance(1.0 / 30.0)
			engine += 0.5 * ONE_X / 30.0
			worst_step = maxf(worst_step, (clock.tick - was) / (ONE_X / 30.0))
			worst_ahead = maxf(worst_ahead, (clock.tick - engine) * 3600.0)
		clock.set_status(engine, ONE_X, false)
	check(worst_ahead < 2.5, "o relógio não se afasta do motor: no máximo %.1f s à frente" % worst_ahead)
	check(worst_step <= 1.2 + 1e-6, "sem salto: o maior passo é %.2f× o declarado" % worst_step)


## #596/#615: a 60× o relógio fica uns segundos atrás do motor (a leitura chega atrasada); a hora cheia do delta não o faz saltar.
func test_route_clock_turning_hour_from_the_delta_does_not_jump_when_a_little_behind() -> void:
	var clock := RouteClock.new()
	var sixty := 60.0 * ONE_X
	clock.set_status(11.0 - 4.0 / 3600.0, sixty, false) # o motor às 10:59:56
	clock.observe(10)
	clock.tick -= 3.0 / 3600.0 # 3 s de mundo atrás (dentro da folga)
	var worst := 0.0
	for i in 30: # 1 s a 30 qps; o delta da hora 11 chega quando o motor a vira (2 quadros: 4 s de mundo)
		var was := clock.tick
		if i == 2:
			clock.observe(11)
		clock.advance(1.0 / 30.0)
		worst = maxf(worst, (clock.tick - was) / (sixty / 30.0))
	check(worst <= 1.2 + 1e-6, "a virada não salta: o maior passo é %.2f× o ritmo" % worst)
	clock.set_status(11.0 + 56.0 / 3600.0, sixty, false) # 1 s depois o motor está às 11:00:56
	check(absf(clock.tick - (11.0 + 56.0 / 3600.0)) * 3600.0 < 5.0, "e segue perto do motor: %.1f s" % ((clock.tick - 11.0) * 3600.0 - 56.0))


func test_route_clock_another_world_with_an_earlier_hour_is_followed() -> void:
	var clock := RouteClock.new()
	clock.set_status(500.0, ONE_X, false)
	clock.set_status(20.25, ONE_X, false) # outro mundo: começa antes
	eq(clock.tick, 20.25, "o relógio vai para o mundo novo")
	clock.observe(20)
	clock.advance(1.0)
	check(clock.tick > 20.25, "e anda nele")


func test_the_clock_bar_poll_gives_the_route_clock_the_fraction_of_the_hour() -> void:
	var fake = T.transport()
	var app = await T.make_app(tree, fake)
	var clock = app.world_view.npcs.clock
	fake.on("GET /simulation/status", {"status": 200, "body": {"isPaused": true, "ticksPerSecond": 1.0, "atMs": 50 * HOUR_MS + HOUR_MS / 2,
		"tickDeltaMs": 1000, "loopTicksPerSecond": 1.0, "year": 0}}) # o pulo acabou sem evento no cliente: o motor está às 50:30, em 1×
	var poll: Timer = app.clock_panel._timer
	check(poll.wait_time <= 1.0 and not poll.is_stopped(), "a barra do relógio relê o motor a cada %.1f s" % poll.wait_time)
	poll.timeout.emit()
	check(await wait_until(func(): return is_equal_approx(clock.tick, 50.5)), "a leitura leva o relógio da rota às 50:30: %.3f" % clock.tick)
	app.queue_free()
