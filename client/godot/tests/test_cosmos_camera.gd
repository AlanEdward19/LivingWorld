extends "res://tests/test_base.gd"
## #689: o zoom contínuo. O aceite mede o deslocamento a cada quadro na ida e volta casa -> multiverso -> casa, com o mundo andando.

const Kit := preload("res://tests/cosmos_kit.gd")
const Host := preload("res://tests/fake_cosmos_host.gd")
const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const Scale := preload("res://Scenes/cosmos/cosmos_scale.gd")
const HOUR_MS := 3.6e6
const PAN := 0.08 ## alturas da tela por quadro
const TURN := 4.0 ## graus por quadro
const ZOOM := 0.20 ## décadas por quadro
const JERK_PAN := 0.015 ## e a mudança de velocidade de um quadro para o outro: um tranco é isto, não a velocidade
const JERK_TURN := 0.35
const JERK_ZOOM := 0.035


func _open() -> RefCounted:
	var d = Kit.data()
	await d.open()
	await d._load_neighbours()
	await d._load_multiverse()
	return Kit.camera(d)


## Anda até a câmera assentar (ou `limit` quadros); devolve os piores números. `hours_per_s`: a velocidade do mundo.
func _ride(c, limit: int, hours_per_s := 1.0, start_hour := 9.0) -> Dictionary:
	var worst := {"pan": 0.0, "turn": 0.0, "zoom": 0.0, "jerk_pan": 0.0, "jerk_turn": 0.0, "jerk_zoom": 0.0, "frames": 0, "where": ""}
	c.place(c._t_ms, start_hour)
	var before := Kit.shot(c)
	var last := {}
	for i in limit:
		var hours: float = (c._t_ms / HOUR_MS) + hours_per_s * Kit.DT
		var hour := fposmod(start_hour + (i + 1) * hours_per_s * Kit.DT, 24.0)
		c.step(Kit.DT, hours * HOUR_MS, hour)
		var now := Kit.shot(c)
		if now.body == before.body and now.system == before.system and now.universe == before.universe:
			var j := Kit.jump(before, now)
			for key in ["pan", "turn", "zoom"]:
				if j[key] > worst[key]:
					worst[key] = j[key]
				if last.get("scene", "") == j.scene and absf(j[key] - last[key]) > worst["jerk_" + key]:
					worst["jerk_" + key] = absf(j[key] - last[key])
					if key == "pan": worst.where = "nível %.3f" % now.level
			last = j
		else:
			# cada sistema é desenhado no tamanho dele: o que não pode mudar é o quanto ele ocupa da tela (nas estrelas, a própria altura)
			var grew: float = now.height / before.height / (now.drawn / before.drawn if now.system == before.system else 1.0)
			check(absf(log(grew)) < 0.01, "a troca de foco não mexe no zoom: %s -> %s (%.4f)" % [before.body, now.body, grew])
			check(rad_to_deg((before.basis.inverse() * now.basis).get_rotation_quaternion().get_angle()) < TURN, "nem no giro: %s -> %s" % [before.body, now.body])
		before = now
		worst.frames += 1
		if not c.travelling() and c.level == c.goal and i > 3:
			break
	return worst


func _smooth(w: Dictionary, what: String) -> void:
	check(w.pan < PAN, "%s: o centro da tela anda no máximo %.0f%% por quadro (%.4f)" % [what, PAN * 100.0, w.pan])
	check(w.turn < TURN, "%s: gira no máximo %.1f° por quadro (%.3f)" % [what, TURN, w.turn])
	check(w.zoom < ZOOM, "%s: aproxima no máximo %.2f década por quadro (%.3f)" % [what, ZOOM, w.zoom])
	check(w.jerk_pan < JERK_PAN and w.jerk_turn < JERK_TURN and w.jerk_zoom < JERK_ZOOM, "%s: sem tranco entre quadros (%s)" % [what, w])


func test_house_to_multiverse_and_back_never_jumps() -> void:
	var c = await _open()
	var start := Kit.shot(c)
	for i in 400: # #1376: um clique é 1,18 vez a altura; da casa ao multiverso são 20 ordens de grandeza
		c.zoom(1.0)
	eq(c.goal, Scale.MULTIVERSE, "a roda leva até o fim")
	var up: Dictionary = await _ride(c, 3000)
	eq(c.level, Scale.MULTIVERSE, "chega ao multiverso")
	check(up.frames > 200, "é uma viagem, não um corte (%d quadros)" % up.frames)
	_smooth(up, "subida")
	c.zoom(-400.0)
	var down: Dictionary = await _ride(c, 3000)
	eq(c.level, 0.0, "volta à casa")
	_smooth(down, "descida")
	var end := Kit.shot(c)
	check(absf(end.height / start.height - 1.0) < 1e-9, "com a mesma altura de onde saiu")
	eq(c.model.body_id, start.body, "no mesmo planeta")


func test_a_fast_world_does_not_shake_the_trip() -> void:
	var c = await _open()
	c.zoom(400.0)
	var up: Dictionary = await _ride(c, 3000, 24.0)
	check(up.jerk_zoom < JERK_ZOOM and up.jerk_pan < JERK_PAN and up.pan < PAN * 1.5, "um dia por segundo: o planeta gira, a câmera não treme (%s)" % up)


## Na passagem os dois desenhos coincidem: mesma altura, mesmo giro e inclinação, mesmo ponto do chão no meio da tela.
func test_the_first_frame_matches_the_map_camera() -> void:
	var c = await _open()
	var host := Host.new()
	check(absf(c.height - host.map_height()) < 1e-6, "a altura visível é a do mapa")
	var local: Basis = c.ground.inverse() * c.basis
	var game := Basis(Vector3.UP, PI / 4.0) * Basis(Vector3.RIGHT, deg_to_rad(-35.2644))
	check(rad_to_deg((game.inverse() * local).get_rotation_quaternion().get_angle()) < 0.05, "a câmera olha o chão como a do mapa")
	var site: Vector2 = c.model.site()
	var home: Dictionary = c.model.body(c.model.body_id)
	var up: Vector3 = (c.model.bases[c.model.body_id] * M.ground_basis(site.x, site.y)).y
	var spot := M.add(c.model.positions[c.model.body_id], M.from3(up, home.radius))
	var at: Vector3 = c.ground.inverse() * M.to3(M.add(c.focus, spot, -1.0))
	check(at.distance_to(Vector3(20.0, 0.0, -10.0)) < 1.0, "o meio da tela é o ponto que o mapa mostrava (%s)" % at)


## Origem flutuante: parado a 300 m do chão, a 1 UA da estrela, o chão não treme na tela nem com o planeta girando.
func test_nothing_jitters_at_rest() -> void:
	var c = await _open()
	for level in [0.0, 0.1, 0.35, 0.62]:
		c.level = level
		c.goal = level
		var home: Dictionary = c.model.body(c.model.body_id)
		var last := Vector2.INF
		var worst := 0.0
		for i in 120:
			var hour: float = 9.0 + i * Kit.DT * 0.5
			c.step(Kit.DT, 1.0e10 + hour * HOUR_MS, hour)
			var spot := M.add(c.model.positions[c.model.body_id], M.from3(c.ground.y, home.radius))
			var seen: Vector3 = c.basis.inverse() * M.to3(M.add(spot, c.eye, -1.0))
			var px := Vector2(seen.x, seen.y) / -seen.z * 900.0 / (2.0 * tan(deg_to_rad(c.fov) * 0.5))
			if last != Vector2.INF:
				worst = maxf(worst, px.distance_to(last))
			last = px
		check(worst < 0.25, "nível %.2f: o lugar do mapa fica parado na tela (%.4f px)" % [level, worst])


## Viajar a um planeta, a outra estrela e de volta a outra cidade é a mesma câmera contínua.
func test_travel_between_bodies_and_stars_never_cuts() -> void:
	var c = await _open()
	c.level = 1.0
	c.goal = 1.0
	c.step(Kit.DT, 1.0e10, 9.0)
	for to in [{"body": "home_p6", "level": 1.0}, {"body": "home_p5_m1", "level": 1.0}, {"system": "s-hole", "body": "", "level": 1.0}, {"system": "home", "body": "home_p3", "level": 0.0}]:
		c.travel(to)
		var w: Dictionary = await _ride(c, 4000, 0.0)
		eq(c.model.system_id, to.get("system", "home"), "chegou ao sistema")
		if to.body != "":
			eq(c.model.body_id, to.body, "chegou ao corpo")
		check(absf(c.level - to.level) < 0.02, "na escala pedida (%.2f)" % c.level)
		check(w.zoom < ZOOM and w.turn < TURN and w.pan < 0.16 and w.jerk_pan < 0.04, "sem corte até %s (%s)" % [to, w])


func test_an_unknown_system_stops_the_trip_where_it_is() -> void:
	var c = await _open()
	c.travel({"system": "nao-existe", "body": "", "level": 2.0})
	await _ride(c, 2000, 0.0)
	check(not c.travelling(), "sem o sistema a viagem acaba")
	eq(c.model.system_id, "home", "e o foco não muda")


func test_the_scale_ladder_only_goes_up() -> void:
	var c = await _open()
	var last := 0.0
	for i in 401:
		var h: float = c.model.scale.height(i * 0.01)
		check(h > last, "mais nível = mais longe (%.2f)" % (i * 0.01))
		last = h
	check(last > 1e21, "o multiverso é maior que uma galáxia")
