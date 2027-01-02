extends "res://tests/test_base.gd"
## #1361: a corrida lisa com o corpo de criança: o pulo no relógio de quem joga, o quadro que trava sem virar salto, a freada de frente e em linha reta e o pé que não patina.

const PlayerHud := preload("res://Scenes/player_hud.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Sync := preload("res://tests/test_walk_sync.gd")
const Flow := preload("res://tests/test_speed_flow_1361.gd")
const Grid := preload("res://Scenes/grid.gd")

const DT := 1.0 / 60.0
const SCALE := 0.07
const TOP := 260.0


func _child() -> Node3D:
	var actor := NpcActor.new()
	actor.setup(401, Vector2i(20, 20), 5, ActionLabels.new())
	actor.apply_observable({"sex": "Male", "age": 7, "stage": "Child", "profession_id": 1, "profession_name": "", "height_cm": 120.0})
	actor.set_detail(true)
	actor.set_self(true)
	actor.driven = true
	actor.running = true
	return actor


func _hud() -> Node:
	var hud := PlayerHud.new()
	hud.set_process(false)
	hud.player_id = "p"
	hud.is_active = true
	hud.api = Sync.FakeApi.new()
	hud.time_view = {"speed": 1, "walkMaxSpeed": 10}
	hud.body.ground = Flow.OpenGround.new()
	hud.ground = hud.body.ground
	hud.fine = Vector2(20.5, 20.5)
	hud.body.place(hud.fine)
	return hud


func _pose(at: Vector2, mps: float, seq: int, stop := 2.0) -> Dictionary:
	return {"fx": at.x, "fy": at.y, "speedMps": mps, "cellMeters": 1.5, "floor": 0, "seq": seq, "running": mps > 0.0, "worldScale": SCALE, "runCeiling": 1.0, "stopM": stop}


func test_the_jump_is_in_the_players_clock_and_leaves_the_ground_in_the_frame_of_the_key() -> void:
	var seen: Array = []
	for scale: float in [1.0, 0.07, 0.015]:
		var hud := _hud()
		hud.world_scale = scale
		var actor := _child()
		actor.world_rate = scale / 3600.0
		var air := 0.0
		# o motor diz 440 ms de voo: o que a tela faz deles
		air = 0.44 / hud.clock_pace() if hud.has_signal("jump_told") else 0.44 / hud._time_scale()
		if hud.has_signal("jump_told"):
			actor.play_jump(0.5, 0.0, hud.clock_pace())
			actor.animate(DT)
			check(actor._body.position.y > 0.0, "já no primeiro quadro ele sobe")
			actor.retime_jump(air, hud.clock_pace())
		else:
			actor.play_jump(air)
		var high := 0.0
		var lasted := 0.0
		for i in 60 * 8:
			actor.animate(DT)
			if actor._clock < actor._jump_from + actor._jump_air:
				lasted = actor._clock - actor._jump_from
				var t: float = lasted / actor._jump_air
				high = maxf(high, 4.0 * actor._jump_rise * t * (1.0 - t) * actor.scale.y / Grid.units(1.0))
		print("pulo com o mundo a %.1f%%: %.2f s no ar, %.2f m" % [scale * 100.0, lasted, high])
		seen.append([lasted, high])
		actor.free()
		hud.free()
	for one in seen:
		check(absf(one[0] - 0.44) < 0.03, "dura o mesmo na tela (%.2f s)" % one[0])
		check(absf(one[1] - 9.81 * 0.44 * 0.44 / 8.0) < 0.02, "e sobe o mesmo (%.2f m)" % one[1])


## Corre no topo, um quadro trava 300 ms e o motor andou tudo; quanto o corpo avança em cada quadro dali.
func test_a_stuck_frame_is_not_a_leap() -> void:
	var hud := _hud()
	var now := [0]
	hud.clock = func(): return now[0]
	var at := Vector2(20.5, 20.5)
	var cells := TOP * SCALE / 1.5
	hud.speed_cells = cells
	var steps: Array = []
	for i in 180:
		var dt := 0.3 if i == 60 else DT
		now[0] += int(round(dt * 1000.0))
		at.x += cells * dt
		if i % 3 == 0:
			hud.apply_pose(_pose(at, TOP, 0), true)
		var before: float = hud.fine.x
		hud.glide(Vector2.RIGHT, dt)
		steps.append((hud.fine.x - before) * 1.5)
	var usual := TOP * SCALE * DT
	var worst: float = steps.slice(58).max()
	print("quadro de 300 ms: o passo de sempre %.2f m, o maior depois dele %.2f m, o menor %.2f m; no fim a %.2f m do motor" % [usual, worst, steps.slice(61).min(), absf(hud.fine.x - at.x) * 1.5])
	check(worst < usual * 3.2, "nenhum quadro salta (%.2f m)" % worst)
	check(steps.slice(61).max() < usual * 1.35, "nem depois dele (%.2f m)" % steps.slice(61).max())
	check(steps.min() >= 0.0, "nem volta")
	hud.free()


func _brake(stop: float, mps: float) -> void:
	var hud := _hud()
	var now := [0]
	hud.clock = func(): return now[0]
	var actor := _child()
	hud.glided.connect(func(p: Vector2):
		if "facing" in hud:
			actor.set_fine(p, hud.facing)
		else:
			actor.set_fine(p))
	hud.run.full = true
	hud.run.on = true
	var way := Vector2(1.0, 0.35).normalized()
	var at: Vector2 = hud.fine
	var cells := mps * SCALE / 1.5
	hud.speed_cells = cells
	var turned := 0.0
	var aside := 0.0
	var back := 0.0
	for i in 90:
		now[0] += 17
		at += way * cells * DT
		if i % 3 == 0: # a pose do motor nunca cai certinha em cima do corpo
			hud.apply_pose(_pose(at + way.orthogonal() * 0.05 * (1.0 if i % 2 == 0 else -1.0), mps, 0, stop), true)
		var before: Vector2 = hud.fine
		hud.glide(way, DT)
		actor.advance(DT)
		if i > 20:
			turned = maxf(turned, absf(rad_to_deg(angle_difference(actor.rotation.y, atan2(way.x, way.y)))))
			back = maxf(back, -(hud.fine - before).dot(way) * 1.5)
			aside = maxf(aside, absf((hud.fine - before).dot(way.orthogonal())) * 1.5)
	var from: Vector2 = hud.fine
	var braked := 0.0
	var steps: Array = []
	for i in 60:
		now[0] += 17
		if i == 2: # o motor ouviu: a pose de onde ele começa a frear
			hud.apply_pose(_pose(from + way.orthogonal() * 0.06, 0.0, 0, 0.0), true)
		var before: Vector2 = hud.fine
		hud.glide(Vector2.ZERO, DT)
		actor.advance(DT)
		steps.append((hud.fine - before).dot(way) * 1.5)
		braked = maxf(braked, absf(rad_to_deg(angle_difference(actor.rotation.y, atan2(way.x, way.y)))))
	var slid: Vector2 = (hud.fine - from) * 1.5
	print("a %.0f m/s na tela: na reta o corpo desvia %.1f graus, %.3f m de lado e %.3f m para trás num quadro; soltou: vira %.1f graus e para em %.2f m (o motor diz %.2f)" % [mps * SCALE, turned, aside, back, braked, slid.dot(way), stop])
	check(turned <= 2.0, "na reta o corpo olha para onde corre (%.1f graus)" % turned)
	check(back <= 0.0, "sem recuo")
	check(braked <= 2.0, "freia de frente (%.1f graus)" % braked)
	check(absf(slid.dot(way) - stop) < 0.12, "para onde o motor para (%.2f de %.2f m)" % [slid.dot(way), stop])
	for i in range(1, steps.size()):
		check(steps[i] <= steps[i - 1] + 0.005, "a freada só diminui")
	actor.free()
	hud.free()


func test_he_runs_straight_and_brakes_facing_ahead() -> void:
	_brake(2.9, TOP)
	_brake(1.1, TOP)
	_brake(0.5, TOP * 0.3)


## O pé de apoio anda com o chão: quanto ele desliza, em fração do que o corpo anda.
func test_the_childs_foot_does_not_skate() -> void:
	for mps: float in [2.0, 4.0, 7.0, 12.0, 18.0]:
		var actor := _child()
		var at := Vector2(20.5, 20.5)
		var rush := clampf((mps - 3.0) / 9.0, 0.0, 1.0)
		var slid := 0.0
		var gone := 0.0
		var last := {}
		for i in 240:
			at.x += mps / 1.5 * DT
			actor.set_fine(at)
			actor._rig.rush = rush
			actor.advance(DT)
			if i < 90:
				continue
			for side in 2:
				var u := fposmod(actor._rig.phase / TAU + (0.0 if side == 0 else 0.5), 1.0)
				var foot: float = actor.position.x + preload("res://Scenes/body_pose.gd").foot_path(u, actor._rig._stride, actor._rig._lift, actor._rig._duty).x * actor.scale.x
				if u < actor._rig._duty and last.has(side) and u > last[side][1]:
					slid += absf(foot - last[side][0])
					gone += Grid.units(mps) * DT
				last[side] = [foot, u]
				if u >= actor._rig._duty:
					last.erase(side)
		var share := slid / maxf(gone, 0.001)
		print("criança a %.0f m/s: o pé de apoio desliza %.0f%% do que o corpo anda (%.1f passadas por segundo)" % [mps, share * 100.0, minf(99.0, actor._rig.speed / actor.scale.x * actor._rig._duty / maxf(actor._rig._stride, 0.001))])
		if mps <= 12.0:
			check(share < 0.1, "a %.0f m/s o pé não patina (%.0f%%)" % [mps, share * 100.0])
		actor.free()


## Voando, a altura projetada vem a cada tantos quadros e arredondada; o corpo sobe sem degrau, com o mundo normal e devagar.
func test_flying_up_is_smooth() -> void:
	var Director := preload("res://Scenes/power/power_director.gd")
	var Parse := preload("res://Store/observable_parse.gd")
	for share: float in [1.0, SCALE]:
		var layer = preload("res://Scenes/power/power_layer.gd").new()
		var director = Director.new(layer)
		var actor := _child()
		var steps: Array = []
		var last := 0.0
		for i in 150:
			var now := i * DT * 1000.0 * share
			if i % 12 == 0: # a notícia do motor
				var k := clampf(now / (3000.0 * share), 0.0, 1.0)
				var raw := {"kind": "flight", "height": snappedf(30.0 * k, 0.1), "startMs": 0.0, "endMs": 3000.0 * share, "toHeight": 30.0}
				director.observe(1, actor, {"manifested": true, "form": "", "charge": 0.0, "energy": 1.0, "energy_max": 1.0, "casts": [], "air": Parse._air(raw)}, now)
			director.step(DT, now)
			if i > 60:
				steps.append(actor.power.lift - last)
			last = actor.power.lift if actor.power != null else 0.0
		print("voo com o mundo a %.0f%%: o passo de subida por quadro vai de %.3f a %.3f" % [share * 100.0, steps.min(), steps.max()])
		check(steps.min() > 0.0 and steps.max() < steps.min() * 1.15, "sobe contínuo (%.3f a %.3f)" % [steps.min(), steps.max()])
		director.forget(1)
		actor.free()
		layer.free()


## Sem cerca, no meio do pulo o corpo está esticado; agacha um pouco no impulso e no pouso.
func test_in_the_air_the_body_is_stretched() -> void:
	for pace: float in [4.0, 18.0]:
		_stretched(pace)


func _stretched(pace: float) -> void:
	var actor := _child()
	actor.running = pace > 6.0
	var at := Vector2(20.5, 20.5)
	for i in 30:
		at.x += pace / 1.5 * DT
		actor._rig.rush = 1.0 if pace > 6.0 else 0.0
		actor.set_fine(at)
		actor.advance(DT)
	if "jump_over" in actor:
		actor.jump_over = false
	actor.play_jump(0.5, 0.0, 1.0) if "jump_over" in actor else actor.play_jump(0.5)
	var least := 1.0
	var bent := 0.0
	var high := 0.0 # de onde saem os raios
	for i in 45:
		at.x += pace / 1.5 * DT
		actor._rig.rush = 1.0 if pace > 6.0 else 0.0
		actor.set_fine(at)
		actor.advance(DT)
		var t: float = (actor._clock - actor._jump_from) / actor._jump_air
		var hip: Vector3 = actor._legs[0].position
		var ankle: Vector3 = (actor._legs[0].transform * actor._rig._knees[0].transform * actor._rig._ankles[0].transform).origin
		var long: float = hip.distance_to(ankle) / (actor._rig._thigh + actor._rig._shin)
		if t > 0.2 and t < 0.6:
			least = minf(least, long)
			high = maxf(high, actor.air_lift())
		elif t > 1.0:
			bent = maxf(bent, 1.0 - long)
	print("pulo correndo a %.0f m/s: no ar a perna fica a %.0f%% do comprimento; no pouso dobra %.0f%%" % [pace, least * 100.0, bent * 100.0])
	check(least > 0.85, "esticado no ar (%.2f)" % least)
	check(bent > 0.05, "amortece o pouso")
	print("no meio do pulo o rastro sai a %.2f u do chão; no pouso, a %.2f" % [high, actor.air_lift()])
	check(high > 0.1 and actor.air_lift() < 0.01, "o rastro sobe e desce com ele (%.2f)" % high)
	actor.free()


## Pulando no lugar, o pouso cede o joelho e volta: nem agacha fundo, nem estala de volta em pé.
func test_landing_bends_the_knee_a_little_and_rises_without_a_snap() -> void:
	var actor := _child()
	actor.jump_over = false
	for i in 30:
		actor.advance(DT)
	var stands: float = actor._legs[0].position.y
	actor.play_jump(0.5, 0.0, 1.0)
	var low := 0.0
	var snap := 0.0
	var last := 0.0
	for i in 60:
		actor.advance(DT)
		if actor._clock < actor._jump_from + actor._jump_air + DT:
			continue
		var down: float = (stands - actor._legs[0].position.y) / stands
		low = maxf(low, down)
		snap = maxf(snap, last - down)
		last = down
	print("pouso parado: o quadril cede %.0f%%, e volta no máximo %.1f%% por quadro" % [low * 100.0, snap * 100.0])
	check(low > 0.03 and low < 0.15, "cede pouco (%.2f)" % low)
	check(snap < 0.03, "volta sem estalo (%.3f)" % snap)
	actor.free()


## A notícia da freada chega com a tela já freando e para um pouco adiante ou aquém: a tela acaba lá, sem degrau.
func test_the_screen_stops_where_the_engine_does() -> void:
	for off: float in [-0.8, 0.0, 0.9]:
		var hud := _hud()
		hud.run.full = true
		hud.run.on = true
		hud.speed_cells = TOP * SCALE / 1.5
		hud.stop_m = 2.9
		for i in 30:
			hud.glide(Vector2.RIGHT, DT)
		var end: Vector2 = hud.fine + Vector2((2.9 + off) / 1.5, 0.05)
		var most := 0.0
		var last := INF
		for i in 60:
			if i == 6:
				check(hud.coast.takes({"start": 5.0}, end), "a tela é que freia")
			var before: Vector2 = hud.fine
			hud.glide(Vector2.ZERO, DT)
			var step: float = hud.fine.distance_to(before)
			most = maxf(most, step - last)
			last = step
		print("freada com o motor %.1f m adiante: para a %.2f m dele, maior solavanco %.3f m" % [off, hud.fine.distance_to(end) * 1.5, most * 1.5])
		check(hud.fine.distance_to(end) * 1.5 < 0.1, "para no mesmo ponto")
		check(most * 1.5 < 0.02, "só diminui")
		hud.free()


## #1361: os raios saem do corpo desenhado (no pulo e no voo também), somem logo depois de ele parar mesmo com o mundo devagar e nunca ligam uma corrida à outra.
func test_the_bolts_follow_the_body_and_go_when_he_stops() -> void:
	var Scene := preload("res://Scenes/dev/speed_scene.gd")
	var Look := preload("res://Scenes/speed/speed_look.gd")
	var Shots := preload("res://Scenes/dev/speed_shots.gd")
	for high: float in [0.0, 3.0]:
		var scene := Scene.new()
		scene.look = Look.parse(Shots.ARC)
		scene.build(tree, "")
		var actor = scene.add(1, Vector2(2, 8))
		actor.power = preload("res://Scenes/power/power_body.gd").new(actor) if high > 0.0 else actor.power
		for i in 60:
			scene.run(Vector2.RIGHT, 260.0, SCALE)
			if high > 0.0:
				actor.power.lift = high
		var trail = scene.speed_feel.trail
		var end: Vector4 = trail._points[-1]
		var off: float = absf(end.y - actor.position.y - high * actor.scale.y)
		print("raios a %.1f u do chão: saem a %.2f u da altura do corpo, %d pontos" % [high, off, trail._points.size()])
		check(off < 0.05, "o raio sai do corpo (%.2f)" % off)
		var left := 0
		while left < 600 and trail._wake.visible and trail._fades - trail._points[-1].w < trail.look.lasts:
			scene.run(Vector2.ZERO, 0.0, SCALE)
			left += 1
		print("parou: os raios somem em %.2f s" % (left * DT))
		check(left * DT < 1.0, "somem logo (%.2f s)" % (left * DT))
		actor.set_fine(Vector2(actor.position.x, actor.position.z) / preload("res://Scenes/grid.gd").CELL + Vector2(0, 4)) # andou até ali
		var longest := 0.0
		for i in 40:
			scene.run(Vector2.RIGHT, 260.0, SCALE)
			for k in range(1, trail._points.size()):
				var a: Vector4 = trail._points[k - 1]
				var b: Vector4 = trail._points[k]
				longest = maxf(longest, Vector3(a.x, a.y, a.z).distance_to(Vector3(b.x, b.y, b.z)))
		check(longest < 2.0, "não liga pontos distantes (%.2f u)" % longest)
		scene.free_all()


## Pairando com a supervelocidade acesa: o mostrador diz a velocidade do próximo passo, e a roda muda o que se pede ao motor.
func test_hovering_the_wheel_changes_what_he_asks() -> void:
	var hud := preload("res://Scenes/player_hud.gd").new()
	hud.is_active = true
	hud.run.press(1000, 300)
	hud.run.release()
	hud.run.press(1100, 300)
	hud.apply_pose({"runCeiling": 0.43, "speedMps": 108.0, "running": false, "cellM": 1.5, "fx": 20.0, "fy": 20.0, "x": 20, "y": 20})
	eq([hud.run_kept, hud.run.asked()], [108.0, 40], "pairando a 40%")
	check(hud.hold_pace(6), "a roda é dele no ar")
	eq(hud.run.asked(), 100, "pede 100%")
	hud.hold_pace(-3)
	eq(hud.run.asked(), 70, "e volta a 70%")
	hud.free()
