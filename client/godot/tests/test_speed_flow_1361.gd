extends "res://tests/test_base.gd"
## #1361: a corrida na tela, quadro a quadro, com o HUD de verdade, a rede com atraso e um motor simulado que arranca como o de verdade: enquanto a tecla está apertada e o
## caminho está livre, a velocidade do corpo na tela nunca cai, em nenhum degrau, a 1x e a 3x.

const PlayerBody := preload("res://Scenes/player_body.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const Sync := preload("res://tests/test_walk_sync.gd")

const DT := 1.0 / 60.0
const RUN := 7.3
const RAMP_S := 0.15
const STEPS := [[12.0, 0.70], [24.0, 0.46], [240.0, 0.07]] ## as escalas do pacote filho-do-poente
const SLIM := [[10.0, 0.82], [18.0, 0.58]] ## as do doze-vidas
const BAD := [[12.0, 0.50], [24.0, 0.05], [30.0, 0.9], [240.0, 0.01]] ## de propósito: cada degrau faria quem corre se ver mais devagar


class OpenGround:
	extends RefCounted
	var floor_level := 0
	var building_id := -1
	func is_valid() -> bool:
		return true
	func covers(_cell, _slack) -> bool:
		return true
	func can_step(_from, _to) -> bool:
		return true


## O motor: um tique de 50 ms de tela; o mundo anda a escala dele; a velocidade cresce por instante de mundo.
class Engine_:
	extends RefCounted
	var at := Vector2(20.5, 20.5)
	var heading := Vector2.ZERO
	var applied := 0
	var mps := 0.0
	var top := 260.0
	var quick := 1.0
	var ticked := 0.0
	var steps := STEPS

	## A regra do motor (`HighSpeed.SmoothAt`): N vezes mais lento, com N em reta, e a velocidade vezes a escala sempre sobe.
	func scale() -> float:
		if quick > 1.0:
			return 1.0
		var from := RUN
		var slow := 1.0
		for step in steps:
			var next: float = step[1] if step[1] > slow else minf(slow, maxf(step[1], 1.05 * slow * from / step[0]))
			if mps < step[0]:
				return 1.0 / lerpf(1.0 / slow, 1.0 / next, clampf((mps - from) / (step[0] - from), 0.0, 1.0))
			from = step[0]
			slow = next
		return slow

	func advance_to(t: float) -> void:
		while ticked + 0.05 <= t + 0.0000001:
			ticked += 0.05
			if heading == Vector2.ZERO:
				mps = 0.0
				continue
			var world := 0.05 * quick * scale()
			var x := world / RAMP_S
			mps = minf(top, maxf(RUN, mps) * (1.0 + x + x * x * 0.5))
			at += heading * mps * world / 1.5

	func pose() -> Dictionary:
		return {"fx": at.x, "fy": at.y, "speedMps": maxf(mps, RUN), "cellMeters": 1.5, "floor": 0, "seq": applied, "running": true, "worldScale": scale(), "runCeiling": top}


## A velocidade do corpo na tela (m/s), por quadro, da tecla apertada ao teto e um segundo além.
func _run(top: float, quick: int, jitter: bool, seconds: float, steps: Array) -> Array:
	var hud := PlayerHud.new()
	hud.set_process(false)
	var api := Sync.FakeApi.new()
	hud.api = api
	hud.player_id = "p"
	hud.is_active = true
	hud.time_view = {"speed": quick, "walkMaxSpeed": 10}
	var now := [0]
	hud.clock = func(): return now[0]
	var engine := Engine_.new()
	engine.top = top
	engine.steps = steps
	engine.quick = quick
	hud.body.ground = OpenGround.new()
	hud.ground = hud.body.ground
	hud.fine = engine.at
	hud.body.place(hud.fine)
	hud.speed_cells = RUN * quick / 1.5
	var arriving: Array = []
	var replying: Array = []
	var rng := RandomNumberGenerator.new()
	rng.seed = 1361
	var out: Array = []
	var t := 0.0
	var seen := 0
	while t < seconds:
		t += DT
		now[0] = int(round(t * 1000.0))
		for reply in replying.duplicate():
			if float(reply[0]) <= t:
				replying.erase(reply)
				api.delivered.emit(reply[1], {"ok": true, "status": 200, "body": reply[2]})
		for command in arriving.duplicate():
			if float(command[0]) <= t:
				arriving.erase(command)
				engine.advance_to(float(command[0]))
				engine.heading = Vector2(command[1], command[2]).normalized()
				engine.applied = int(command[3])
				replying.append([float(command[0]) + float(command[4]), command[5], engine.pose()])
		engine.advance_to(t)
		var before: Vector2 = hud.fine
		hud.glide(Vector2.RIGHT, DT)
		out.append((hud.fine - before).x * 1.5 / DT)
		while seen < api.sent.size():
			var cmd: Dictionary = api.sent[seen]
			seen += 1
			arriving.append([t + (rng.randf_range(0.005, 0.045) if jitter else 0.02), cmd.dx, cmd.dy, cmd.seq, rng.randf_range(0.005, 0.045) if jitter else 0.02, cmd.token])
	out.append(hud.fine.distance_to(engine.at) * 1.5)
	hud.free()
	return out


func test_the_speed_on_the_screen_never_falls_while_the_key_is_held() -> void:
	for case in [[28.0, 1, 3.0, STEPS], [260.0, 1, 6.0, STEPS], [390.0, 1, 7.0, STEPS], [28.0, 3, 2.0, STEPS], [260.0, 3, 2.0, STEPS], [20.0, 1, 3.0, SLIM], [260.0, 1, 8.0, BAD]]:
		for jitter in [false, true]:
			var shown := _run(case[0], case[1], jitter, case[2], case[3])
			var gap: float = shown.pop_back()
			var name := "%d m/s a %dx%s%s" % [case[0], case[1], " com a rede irregular" if jitter else "", " com escalas ruins" if case[3] == BAD else ""]
			var most: float = RUN * case[1] * 0.9
			var fell := 0.0
			var step := 0.0
			for i in range(8, shown.size()):
				if 1.0 - shown[i] / most > maxf(fell, 0.02):
					print("  cai no quadro ", i, ": ", shown.slice(maxi(0, i - 4), i + 5))
				fell = maxf(fell, 1.0 - shown[i] / most)
				most = maxf(most, shown[i])
				step = maxf(step, 1.0 - shown[i] / shown[i - 1])
			var end: float = shown[-1]
			print("na tela, ", name, ": começa a %.1f, acaba a %.1f m/s; maior queda %.1f%%; longe do motor %.2f m" % [shown[8], end, fell * 100.0, gap])
			check(step < 0.01, "%s: de um quadro ao outro a velocidade na tela caiu %.1f%%" % [name, step * 100.0])
			check(fell < 0.02, "%s: a velocidade na tela caiu %.1f%%" % [name, fell * 100.0])
			var right: float = case[0] * (1.0 if case[1] > 1 else _share(case[0], case[3])) * case[1]
			check(absf(end / right - 1.0) < 0.06, "%s: chega à velocidade certa (%.1f de %.1f)" % [name, end, right])
			check(gap < right * 0.12 + 0.2, "%s: o corpo não se perde do motor (%.2f m)" % [name, gap])


func _share(mps: float, steps: Array) -> float:
	var engine := Engine_.new()
	engine.steps = steps
	engine.mps = mps
	return engine.scale()


## A parede da casa: da rua não se entra nela; no telhado só se anda sobre ela.
class Walled:
	extends RefCounted
	var floor_level := 0
	var building_id := -1
	var on_top := false
	func is_valid() -> bool:
		return true
	func covers(_cell, _slack) -> bool:
		return true
	func can_step(_from, to) -> bool:
		return Rect2i(4, 21, 7, 6).has_point(to) == on_top


## Leituras gravadas no jogo, a cada tique de 50 ms: [x, y, m/s, no telhado]. Com `wrong`, a velocidade que o motor informava enquanto o corpo subia.
func _climb(wrong: bool) -> Array:
	var told := [[9.30, 20.42, 15.0, false], [9.21, 20.98, 15.0, false]]
	for i in 6:
		told.append([9.14, 20.65, 274.0 if wrong else 0.0, false])
	for i in 6:
		told.append([9.10, 21.30 + 0.17 * i, 5.0, true])
	var hud := PlayerHud.new()
	hud.set_process(false)
	hud.player_id = "p"
	hud.is_active = true
	hud.api = Sync.FakeApi.new()
	hud.time_view = {"speed": 1, "walkMaxSpeed": 10}
	var now := [0]
	hud.clock = func(): return now[0]
	hud.body.ground = Walled.new()
	hud.ground = hud.body.ground
	hud.fine = Vector2(9.35, 20.05)
	hud.body.place(hud.fine)
	hud.speed_cells = 10.0
	var way := Vector2(-0.15, 1.0).normalized()
	var out: Array = []
	for frame in told.size() * 3:
		now[0] += 17
		if frame % 3 == 0:
			var pose: Array = told[frame / 3]
			hud.body.ground.on_top = pose[3]
			hud.apply_pose({"fx": pose[0], "fy": pose[1], "speedMps": pose[2], "cellMeters": 1.5, "floor": 0, "running": true, "runCeiling": 0.5}, true)
		hud.glide(way, DT)
		out.append([hud.fine, bool(told[frame / 3][3])])
	hud.free()
	return out


func test_the_body_on_the_screen_stays_at_the_wall_while_it_climbs() -> void:
	for wrong in [true, false]:
		var aside := 0.0
		var back := 0.0
		var was := 0.0
		for step in _climb(wrong):
			aside = maxf(aside, absf(step[0].x - 9.14))
			back = maxf(back, was - step[0].y)
			was = step[0].y
			check(wrong or step[1] or step[0].y < 20.67, "da rua o corpo não entra na parede: %s" % step[0])
		print("subindo a parede", " com a leitura de antes" if wrong else "", ": %.3f quadrados para o lado, %.4f para trás" % [aside, back])
		if wrong:
			check(aside > 1.0, "a leitura de antes levava o corpo parede afora: o teste a vê")
		else:
			check(aside < 0.35 and back < 0.05, "o corpo fica onde o motor o tem (%.2f de lado, %.2f para trás)" % [aside, back])
