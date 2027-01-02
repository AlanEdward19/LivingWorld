extends "res://tests/test_base.gd"
## #1361: a largada, a virada e a freada da supervelocidade são as mesmas a 60, 20, 15 ou 10 quadros por segundo: o desenho acompanha o motor, não acumula atraso e para onde ele para.
## O motor de mentira anda em tiques de 50 ms; o comando leva `up` ms até ele, a resposta outro tanto, e só se lê no quadro seguinte. Os quadros tortos são os medidos no jogo (freada-desenho.csv).

const PlayerHud := preload("res://Scenes/player_hud.gd")
const Flow := preload("res://tests/test_speed_flow_1361.gd")

const CELL_M := 1.5
const CELLS := 5.3 ## por segundo de tela, como no registro
const STOP_M := 1.15
const TICK_MS := 50.0
const NEAR_M := 0.65 ## o motor começa a frear no tique em que estava (0,4 m a esta velocidade) e a pose pode errar 0,06 s de corrida sem ser corrigida
const ROUGH: Array = [0.067, 0.067, 0.094, 0.025, 0.095, 0.083, 0.096, 0.097, 0.084, 0.042, 0.099, 0.038, 0.053, 0.113, 0.067, 0.126, 0.082, 0.053]


class Engine_ extends RefCounted:
	signal heard(seq: int)
	var now := 0.0
	var up := 8.0
	var at := Vector2(20.5, 20.5)
	var way := Vector2.ZERO
	var speed := 0.0
	var brake := 0.0
	var seq := 0
	var _tick := 0.0
	var _going: Array = []
	var _coming: Array = []
	var _said := {}

	func player_walk(_id: String, dx: int, dy: int, _run := false, wseq := 0, _pace := 0, _push := false) -> Dictionary:
		_going.append([now + up, Vector2(dx, dy) / 1000.0, wseq])
		while true:
			var got: int = await heard
			if got == wseq:
				break
		return {"ok": true, "status": 200, "body": _said[wseq]}

	func player_ground(_id = "", _a = null, _b = null, _c = null, _d = null) -> Dictionary:
		return {"ok": false, "status": 0, "body": null}

	func pose() -> Dictionary:
		var runs := way != Vector2.ZERO
		return {"fx": at.x, "fy": at.y, "speedMps": CELLS * CELL_M, "cellMeters": CELL_M, "floor": 0, "seq": seq, "running": runs, "runCeiling": 1.0, "atMs": now, "stopM": STOP_M if runs else speed * speed * CELL_M / (2.0 * brake) if end != Vector2.INF else 0.0}

	func run_to(until: float) -> void:
		while true:
			var next := _tick + TICK_MS
			var order: float = _going[0][0] if not _going.is_empty() else INF
			if minf(next, order) > until:
				break
			if order < next:
				var one: Array = _going.pop_front()
				if one[1] == Vector2.ZERO and way != Vector2.ZERO:
					speed = CELLS
					brake = speed * speed * CELL_M / (2.0 * STOP_M)
					end = at + _slide * STOP_M / CELL_M
					braked_at = order
				elif one[1] != Vector2.ZERO:
					speed = CELLS
					brake = 0.0
					end = Vector2.INF
				if one[1] != Vector2.ZERO:
					_slide = one[1]
				way = one[1]
				seq = one[2]
				_said[seq] = pose()
				_coming.append([order + up, seq])
			else:
				var spent := TICK_MS / 1000.0 * honest
				if brake == 0.0:
					at += _slide * speed * spent
				speed = maxf(0.0, speed - brake * spent)
				if speed == 0.0 and end != Vector2.INF:
					at = end
					end = Vector2.INF
				_tick = next
		now = until
		while not _coming.is_empty() and _coming[0][0] <= now:
			heard.emit(_coming.pop_front()[1])

	var _slide := Vector2.ZERO
	var honest := 1.0 ## quanto do que anuncia o mundo anda mesmo
	var end := Vector2.INF ## para onde vai a freada: até lá a pose do motor fica onde ela começou
	var braked_at := -1.0


func _run(frames: Array, turns: bool, stuck := 0, up := 8.0, honest := 1.0) -> Dictionary:
	var engine := Engine_.new()
	engine.up = up
	engine.honest = honest
	var hud := PlayerHud.new()
	hud.set_process(false)
	hud.player_id = "p"
	hud.is_active = true
	hud.api = engine
	hud.time_view = {"speed": 1, "walkMaxSpeed": 10}
	hud.body.ground = Flow.OpenGround.new()
	hud.ground = hud.body.ground
	hud.clock = func(): return int(engine.now)
	hud.fine = engine.at
	hud.body.place(hud.fine)
	hud.apply_pose(engine.pose())
	hud.run.full = true
	hud.run.on = true
	var t := 0.0
	var i := 0
	var from := Vector2.INF
	var way := Vector2.RIGHT
	var seen := {"started": 0.0, "behind": 0.0, "slid": 0.0, "jump": 0.0, "still": 0.0, "last": 0.0, "turned": 0.0, "leap": 0.0, "ahead": 0.0, "led": false}
	var told := false
	while t < 1.0: # parado, com a supervelocidade acesa
		var idle: float = frames[i % frames.size()]
		i += 1
		t += idle
		engine.run_to(t * 1000.0)
		hud.glide(Vector2.ZERO, idle)
	var gone := t
	while t < 6.0:
		var dt: float = frames[i % frames.size()]
		i += 1
		if stuck > 0 and i == stuck:
			dt = 0.3
		t += dt
		engine.run_to(t * 1000.0)
		if turns and t > 2.0:
			way = Vector2.DOWN
		var held := t <= 3.0
		if not held and from == Vector2.INF:
			from = hud.fine
		var before: Vector2 = hud.fine
		hud.glide(way if held else Vector2.ZERO, dt)
		var step: float = hud.fine.distance_to(before)
		if t - gone <= 0.55:
			seen.started = hud.fine.x - 20.5 - CELLS * (t - gone)
		if held and t > 1.5 and not (turns and t > 2.0 and t < 2.4):
			seen.behind = maxf(seen.behind, hud.fine.distance_to(engine.at))
		if turns and t <= 2.4:
			seen.turned = hud.fine.distance_to(engine.at)
		seen.jump = maxf(seen.jump, step - CELLS * dt)
		if held and t > 2.5:
			seen.ahead = (hud.fine - engine.at).dot(way)
		if t > 3.5:
			seen.leap = maxf(seen.leap, step)
		if t > 3.45 and not told: # o trajeto da freada chega com a da tela já acabada
			told = true
			seen.led = not hud.coast.takes({"start": engine.braked_at}, engine.at)
		if not held:
			if step > 0.005:
				seen.still = t - 3.0
	seen.slid = hud.fine.distance_to(from)
	seen.last = hud.fine.distance_to(engine.at)
	for key: String in seen:
		if key not in ["still", "led"]:
			seen[key] *= CELL_M
	hud.free()
	return seen


func test_the_brake_is_the_same_at_any_frame_rate() -> void:
	var all := {}
	for turns: bool in [false, true]:
		for name: String in ["60", "20", "15", "10", "tortos"]:
			var frames: Array = ROUGH if name == "tortos" else [1.0 / float(name)]
			var seen := _run(frames, turns)
			all[name] = seen
			print("%s%s q/s: largada %+.2f m, correndo a até %.2f m do motor, na virada %.2f m; soltou: %.2f m em %.2f s, maior salto %.2f m, para a %.2f m do motor" % [name, " virando" if turns else "", seen.started, seen.behind, seen.turned, seen.slid, seen.still, seen.jump, seen.last])
			check(seen.behind < 1.2, "%s: não acumula atraso (%.2f m)" % [name, seen.behind])
			check(seen.last < 0.05, "%s: para onde o motor para (%.2f m)" % [name, seen.last])
			check(seen.jump < 0.35, "%s: sem salto (%.2f m)" % [name, seen.jump])
			check(seen.still < 0.8, "%s: sem arrasto (%.2f s)" % [name, seen.still])
			check(absf(seen.slid - all["60"].slid) < NEAR_M, "%s: o mesmo tanto que a 60 (%.2f e %.2f m)" % [name, seen.slid, all["60"].slid])
			check(absf(seen.started - all["60"].started) < 0.5, "%s: a mesma largada" % name)


## Um quadro de 300 ms um segundo antes de soltar: a tela alcança o motor correndo, e a freada é a de sempre.
func test_a_stuck_frame_is_not_paid_at_the_brake() -> void:
	var seen := _run([1.0 / 60.0], false, 120)
	print("quadro travado antes: soltou: %.2f m em %.2f s, maior salto %.2f m, para a %.2f m do motor" % [seen.slid, seen.still, seen.jump, seen.last])
	check(absf(seen.slid - STOP_M) < 0.5 and seen.last < 0.05, "a freada não paga o atraso (%.2f m)" % seen.slid)


## Com a resposta demorando (o motor ocupado), ele para mais adiante, e a tela ainda acaba lá, sem salto.
func test_a_slow_answer_still_ends_where_the_engine_does() -> void:
	var usual := 0.0
	for name: String in ["60", "20", "15", "10", "tortos"]:
		var seen := _run(ROUGH if name == "tortos" else [1.0 / float(name)], false, 0, 60.0)
		usual = seen.slid if name == "60" else usual
		print("%s q/s, 120 ms de ida e volta: soltou: %.2f m em %.2f s, maior salto %.2f m, para a %.2f m do motor" % [name, seen.slid, seen.still, seen.jump, seen.last])
		check(seen.last < 0.05 and seen.jump < 0.35, "%s: acaba no ponto, sem salto" % name)
		check(seen.slid - usual < NEAR_M, "%s: não vai mais longe que a 60 (%.2f e %.2f m)" % [name, seen.slid, usual]) # mais perto, pode: a tela larga na tecla e corre um pouco adiante dele


## O mundo anda menos do que anuncia (a máquina não dá conta): a tela chega adiante do motor. Ao parar ela volta andando ao lugar dele; o boneco parado nunca salta, e só um leva o corpo.
func test_whoever_ends_ahead_walks_back_and_never_leaps() -> void:
	for name: String in ["60", "12"]:
		var seen := _run([1.0 / float(name)], false, 0, 8.0, 0.75)
		print("%s q/s, o mundo a 75%% do que diz: correndo %.2f m adiante; parado, o maior passo num quadro %.2f m, para a %.2f m do motor" % [name, seen.ahead, seen.leap, seen.last])
		check(not seen.led, "%s: o trajeto que chega tarde não leva o corpo" % name)
		check(seen.leap < 0.3, "%s: parado, não salta (%.2f m)" % [name, seen.leap])
		check(seen.last < 0.05, "%s: acaba no lugar dele (%.2f m)" % [name, seen.last])
