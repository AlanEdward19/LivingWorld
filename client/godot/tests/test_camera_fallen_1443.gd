extends "res://tests/test_base.gd"
## #1443: a 1ª pessoa de quem cai: desce com suavidade, para acima do chão e fora da parede, o horizonte quase não pende, olha-se em volta num limite e
## de pé a vista volta à altura de sempre, para onde se olhava.

const Fall := preload("res://Scenes/dev/fall_scene.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")
const Fallen := preload("res://Scenes/camera_fallen.gd")
const Grid := preload("res://Scenes/grid.gd")

const STEP_M := 0.09 ## o olho não anda mais que isto num quadro além do que o corpo andou
const ROLL_S := 40.0 ## graus por segundo que o horizonte gira
const FALLS := {"tropeço": [{"how": "fall"}, 3.0], "supervelocidade": [{"how": "fall"}, 12.0], "desmaio": [{"how": "fall", "out": true, "down": 6000.0}, 1.0],
	"golpe": [{}, 6.0], "queda de altura": [{"height": 3.0}, 3.0], "contra o muro": [{"wall_at": 1.6}, 6.0]}


func _rig(actor, walls: Array[AABB]) -> CameraRig:
	var rig := CameraRig.new()
	tree.root.add_child(rig)
	rig.blockers = func() -> Array: return walls.map(func(b: AABB) -> Array: return [1, b, b, []])
	rig.set_mode(rig.THIRD)
	rig.follow(actor)
	rig.set_mode(rig.FIRST)
	rig.set_process(false)
	return rig


func test_the_eye_goes_down_and_back_up_without_a_jolt() -> void:
	for tall in [175, 120]:
		for name: String in FALLS:
			var opts: Dictionary = FALLS[name][0]
			var scene := Fall.new()
			scene.build(tree)
			var actor := scene.add(1, Vector2(4.5, 4.5), tall, {}, 0.7)
			if opts.has("wall_at"):
				scene.walls = [AABB(Vector3((4.5 + 1.6 + 0.3) * Grid.CELL, 0, 0), Vector3(2, 3, 20))]
			var rig := _rig(actor, scene.walls)
			for i in 30:
				scene.frame()
				rig._process(1.0 / 60.0)
			var stood: float = rig._last_xf.origin.y
			var yaw := rig.yaw
			var path := scene.hit(1, Vector2(1, 0), FALLS[name][1], opts)
			var eye: Vector3 = rig._last_xf.origin - rig.view_target
			var roll := 0.0
			var jolt := 0.0
			var spin := 0.0
			var least := INF
			var most_roll := 0.0
			var inside := 0
			while scene.clock < path.up + 2500.0:
				scene.frame()
				rig._process(1.0 / 60.0)
				var at: Vector3 = rig._last_xf.origin
				jolt = maxf(jolt, eye.distance_to(at - rig.view_target))
				eye = at - rig.view_target
				var now := rad_to_deg(rig._last_xf.basis.get_euler().z)
				spin = maxf(spin, absf(now - roll) * 60.0)
				roll = now
				most_roll = maxf(most_roll, absf(now))
				least = minf(least, at.y)
				for box: AABB in scene.walls:
					inside += 1 if box.has_point(at) else 0
			var what := "%s, %d cm" % [name, tall]
			print("  %s: olho até %.2f m do chão, %.3f m por quadro, horizonte %.1f graus a %.0f graus/s" % [what, least / Grid.units(1.0), jolt / Grid.units(1.0), most_roll, spin])
			check(least < stood * 0.6, "%s: o olho desce (%.2f de %.2f)" % [what, least, stood])
			check(least >= Grid.units(Fallen.FLOOR_M) - 0.001, "%s: nunca no chão (%.3f)" % [what, least])
			check(jolt < Grid.units(STEP_M), "%s: sem tranco (%.3f m num quadro)" % [what, jolt / Grid.units(1.0)])
			check(spin < ROLL_S and most_roll < 8.0, "%s: horizonte %.1f graus, %.0f graus/s" % [what, most_roll, spin])
			eq(inside, 0, what + ": fora da parede")
			check(absf(rig._last_xf.origin.y - stood) < 0.01 and rig.yaw == yaw, "%s: de pé, a vista de antes (%.3f de %.3f)" % [what, rig._last_xf.origin.y, stood])
			rig.free()
			scene.free_all()


func test_from_the_ground_the_mouse_looks_around_within_a_limit() -> void:
	var scene := Fall.new()
	scene.build(tree)
	var actor := scene.add(1, Vector2(4.5, 4.5), 175, {}, 0.0)
	var rig := _rig(actor, [])
	var yaw := rig.yaw
	var path := scene.hit(1, Vector2(1, 0), 3.0, {"how": "fall"})
	while scene.clock < path.up - 2000.0:
		scene.frame()
		rig._process(1.0 / 60.0)
	rig.look(Vector2(-100, 0))
	check(rig.yaw != yaw, "o mouse vale no chão")
	for i in 60:
		rig.look(Vector2(-200, -200))
	check(absf(absf(wrapf(rig.yaw - yaw, -PI, PI)) - Fallen.YAW_MOST) < 0.01, "até o limite do lado (%.0f graus)" % rad_to_deg(wrapf(rig.yaw - yaw, -PI, PI)))
	check(rig.pitch <= Fallen.PITCH_HIGH + 0.001, "e para cima")
	while scene.clock < path.up + 1500.0:
		scene.frame()
		rig._process(1.0 / 60.0)
	for i in 10:
		rig.look(Vector2(-200, 0))
	check(absf(wrapf(rig.yaw - yaw, -PI, PI)) > Fallen.YAW_MOST or not rig._fallen.down, "de pé, sem limite")
	rig.free()
	scene.free_all()


## Quem caiu olhando para o chão: a vista sobe até o limite sozinha e devagar, e o primeiro toque no mouse não a faz pular.
func test_who_falls_looking_down_does_not_see_the_view_jump() -> void:
	var scene := Fall.new()
	scene.build(tree)
	var actor := scene.add(1, Vector2(4.5, 4.5), 175, {}, 0.0)
	var rig := _rig(actor, [])
	rig.pitch = deg_to_rad(-70.0)
	for i in 30:
		rig._process(1.0 / 60.0)
	var path := scene.hit(1, Vector2(1, 0), 3.0, {"how": "fall"})
	var was: float = rig.view_pitch
	var most := 0.0
	var touched := false
	while scene.clock < path.up - 500.0:
		scene.frame()
		if rig._fallen.down: # cada quadro, um toque quase nada
			touched = true
			rig.look(Vector2(0, 1))
		rig._process(1.0 / 60.0)
		most = maxf(most, absf(rig.view_pitch - was))
		was = rig.view_pitch
	check(touched, "caiu")
	check(most < deg_to_rad(3.0), "a vista não pula (%.1f graus num quadro)" % rad_to_deg(most))
	check(rig.pitch > Fallen.PITCH_LOW - deg_to_rad(4.0), "e chega ao limite (%.0f graus)" % rad_to_deg(rig.pitch))
	rig.free()
	scene.free_all()


## Quem morre caído, ou sai do desenho caído: a câmera passa a um ponto de apoio no mesmo lugar, e a vista fica no chão; de volta ao corpo, sobe com ele.
func test_who_dies_on_the_ground_keeps_the_view_down_there() -> void:
	var scene := Fall.new()
	scene.build(tree)
	var actor := scene.add(1, Vector2(4.5, 4.5), 175, {}, 0.0)
	var rig := _rig(actor, [])
	for i in 30:
		rig._process(1.0 / 60.0)
	var stood: float = rig._last_xf.origin.y
	var path := scene.hit(1, Vector2(1, 0), 3.0, {"how": "fall"})
	while scene.clock < path.up - 1500.0:
		scene.frame()
		rig._process(1.0 / 60.0)
	var low: Transform3D = rig._last_xf
	check(low.origin.y < stood * 0.6, "está no chão")
	var place := Node3D.new()
	tree.root.add_child(place)
	place.position = actor.position
	place.scale = actor.scale
	rig.release()
	rig.follow(place)
	for i in 240:
		check(rig._last_xf.origin.distance_to(low.origin) < Grid.units(STEP_M) and rig._last_xf.basis.get_euler().distance_to(low.basis.get_euler()) < 0.02,
			"quadro %d: a vista não salta nem se levanta (%s, era %s)" % [i, rig._last_xf.origin, low.origin])
		rig._process(1.0 / 60.0)
	for i in 2: # olha de fora e volta
		rig.toggle_person()
		for frame in 60:
			rig._process(1.0 / 60.0)
	check(rig.mode == rig.FIRST and rig._last_xf.origin.distance_to(low.origin) < Grid.units(STEP_M), "de volta da 3ª pessoa, no chão (%s, era %s)" % [rig._last_xf.origin, low.origin])
	rig.follow(actor)
	var was: Vector3 = rig._last_xf.origin
	check(was.distance_to(low.origin) < Grid.units(STEP_M), "de volta ao corpo, sem salto")
	while scene.clock < path.up + 2500.0:
		scene.frame()
		rig._process(1.0 / 60.0)
		check(was.distance_to(rig._last_xf.origin) < Grid.units(STEP_M), "nem ao se levantar")
		was = rig._last_xf.origin
	check(absf(was.y - stood) < 0.01, "e fica de pé")
	place.free()
	rig.free()
	scene.free_all()


## O limite do mouse é o do corpo de agora: de um caído a outro caído ao lado, a vista não é puxada para o rumo do primeiro.
func test_from_one_fallen_body_to_another_the_mouse_limit_is_the_second_ones() -> void:
	var scene := Fall.new()
	scene.build(tree)
	var bodies := [scene.add(1, Vector2(4.5, 4.5), 175, {}, 0.0), scene.add(2, Vector2(4.5, 5.5), 175, {}, 0.0)]
	var rig := _rig(bodies[0], [])
	var path := scene.hit(1, Vector2(1, 0), 3.0, {"how": "fall"})
	scene.hit(2, Vector2(1, 0), 3.0, {"how": "fall"})
	while scene.clock < path.up - 1500.0:
		scene.frame()
		rig._process(1.0 / 60.0)
	rig.yaw = wrapf(rig.yaw + PI, -PI, PI)
	rig.follow(bodies[1])
	rig._process(1.0 / 60.0)
	var yaw := rig.yaw
	rig.look(Vector2(1, 0))
	check(absf(wrapf(rig.yaw - yaw, -PI, PI)) < 0.05, "a vista não é puxada (%.0f graus)" % rad_to_deg(wrapf(rig.yaw - yaw, -PI, PI)))
	rig.free()
	scene.free_all()


## Caído, a tecla da câmera leva à 3ª pessoa, que mostra o corpo de fora, e volta.
func test_who_is_on_the_ground_can_choose_the_third_person() -> void:
	var scene := Fall.new()
	scene.build(tree)
	var actor := scene.add(1, Vector2(4.5, 4.5), 175, {}, 0.0)
	var rig := _rig(actor, [])
	var path := scene.hit(1, Vector2(1, 0), 3.0, {"how": "fall"})
	while scene.clock < path.up - 2500.0:
		scene.frame()
		rig._process(1.0 / 60.0)
	rig.toggle_person()
	for i in 60:
		rig._process(1.0 / 60.0)
	var out: Vector3 = rig._last_xf.origin
	check(rig.mode == rig.THIRD and out.distance_to(actor.position) > Grid.units(1.5), "de fora (%.1f m)" % (out.distance_to(actor.position) / Grid.units(1.0)))
	rig.toggle_person()
	for i in 60:
		rig._process(1.0 / 60.0)
	check(rig.mode == rig.FIRST and rig._last_xf.origin.y < out.y, "e de volta ao chão")
	rig.free()
	scene.free_all()


## Os vãos entre casas que ficaram para trás não se acumulam na memória.
func test_the_gaps_left_behind_are_forgotten() -> void:
	var rig := CameraRig.new()
	var body := Node3D.new()
	rig.add_child(body)
	var near := []
	rig.blockers = func() -> Array: return near
	rig.set_mode(rig.THIRD)
	rig.follow(body)
	for block in 40:
		near = []
		for i in 3:
			var box := AABB(Vector3(block * 100 + i * 5, 0, 2), Vector3(4, 5, 4))
			near.append([block * 10 + i, box, box.grow(0.2), []])
		body.position = Vector3(block * 100 + 5, 0, 1)
		rig._snap = true
		for i in 5:
			rig._process(1.0 / 60.0)
	check(rig._open.size() <= 3, "só os vãos daqui (%d guardados)" % rig._open.size())
	rig.free()
