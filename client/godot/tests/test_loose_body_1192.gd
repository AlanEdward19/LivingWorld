extends "res://tests/test_base.gd"
## #1192: o corpo solto de quem um impacto derruba: acaba onde o motor disse, sem salto, sem membro na parede nem no chão, e cabe no quadro.

const Fall := preload("res://Scenes/dev/fall_scene.gd")
const Path := preload("res://Scenes/loose/loose_path.gd")
const Body := preload("res://Scenes/loose/loose_body.gd")
const People := preload("res://Scenes/loose/loose_people.gd")
const Grid := preload("res://Scenes/grid.gd")

const FRAME := 1.0 / 60.0


func _scene() -> Fall:
	var scene := Fall.new()
	scene.build(tree)
	return scene


func _limbs(actor) -> Array[Vector3]:
	var out: Array[Vector3] = []
	for i in 2:
		out.append(actor._rig._hands[i].global_position)
		out.append(actor._rig._elbows[i].global_position)
		out.append(actor._rig._knees[i].global_position)
		out.append(actor._rig._ankles[i].global_position)
	out.append(actor._head.global_position)
	return out


func test_the_path_is_the_engines_own_account() -> void:
	var path := Path.parse({"how": "throw", "startMs": 0, "landMs": 2000, "upMs": 4000, "wayX": 1, "x": 2.5, "y": 3.5, "h": 1.0, "speed": 5,
		"legs": [{"kind": "air", "endMs": 1000, "x": 4.5, "y": 3.5, "h": 0, "apex": 1.25}, {"kind": "slide", "endMs": 2000, "x": 6.5, "y": 3.5, "h": 0}]})
	eq(Path.at(path, 500.0).at, Vector2(3.5, 3.5), "no meio do arco")
	check(is_equal_approx(Path.at(path, 500.0).h, 0.5 + 1.25), "a altura do arco")
	check(is_equal_approx(Path.at(path, 1500.0).at.x, 4.5 + 2.0 * 0.75), "o deslize freia")
	eq(Path.at(path, 9000.0).at, Vector2(6.5, 3.5), "e para no fim")


func test_the_body_ends_where_the_engine_said_without_a_jump_and_stands_up() -> void:
	for opts: Dictionary in [{}, {"wall_at": 1.6}, {"how": "fall"}, {"height": 3.0}, {"out": true}]:
		for yaw in [0.0, 1.6, 3.1]:
			var scene := _scene()
			var actor := scene.add(1, Vector2(4.5, 4.5), 175, {}, yaw)
			if opts.has("wall_at"):
				scene.walls = [AABB(Vector3((4.5 + 1.6 + 0.3) * Grid.CELL, 0, 0), Vector3(2, 3, 20))]
			for i in 20:
				scene.frame()
			var path := scene.hit(1, Vector2(1, 0.0), 6.0 if opts.get("how", "") != "fall" else 3.0, opts)
			var last := actor.position
			var limbs := _limbs(actor)
			var worst := 0.0
			var fastest := 0.0
			var when := ""
			while scene.clock < path.up + 900.0:
				scene.frame()
				var now := _limbs(actor)
				worst = maxf(worst, last.distance_to(actor.position))
				for i in now.size():
					if now[i].distance_to(limbs[i]) > fastest:
						fastest = now[i].distance_to(limbs[i])
						when = "membro %d aos %d ms (pouso %d, de pé %d)" % [i, scene.clock - path.start, path.land - path.start, path.up - path.start]
				last = actor.position
				limbs = now
				if scene.clock > path.land + 700.0 and scene.clock < path.up - Body.RISE_MS:
					for at in now:
						check(at.y > -0.02, "%s: membro no chão %s" % [opts, at])
						for box in scene.walls:
							check(not box.grow(-0.02).has_point(at), "%s: membro na parede %s" % [opts, at])
					var middle: Vector3 = actor.loose.middle()
					check(Vector2(middle.x, middle.z).distance_to(Path.ending(path) * Grid.CELL) < 0.03, "%s: o corpo fora do lugar do motor" % opts)
			var end := Path.ending(path) * Grid.CELL
			check(Vector2(actor.position.x, actor.position.z).distance_to(end) < 0.05, "%s: parou em %s, o motor disse %s" % [opts, actor.position, end])
			check(worst < 0.2, "%s: o corpo saltou %.2f u num quadro" % [opts, worst])
			check(fastest < 0.45, "%s: um membro saltou %.2f u num quadro: %s" % [opts, fastest, when])
			check(actor.loose == null and not actor.routed and not scene.people.busy(), "%s: de pé e solto" % opts)
			check(actor._head.global_position.y > 0.7 * actor.scale.y, "%s: de pé" % opts)
			scene.free_all()


## #1273: a madeira que ia nas mãos voa com quem é lançado, também se o motor já a tira dele no meio da queda.
func test_the_load_in_the_hands_flies_too() -> void:
	for gone in [false, true]:
		var scene := _scene()
		var look := {"age": 30, "stage": "Adult", "height_cm": 175, "carried": [{"resource_id": 3, "quantity": 8, "name": "Madeira", "in_hands": true}]}
		var actor := scene.add(1, Vector2(4.5, 4.5), 175, {}, 0.0)
		actor.apply_observable(look)
		for i in 20:
			scene.frame()
		check(actor._load != null and actor._load.visible, "leva a madeira")
		var path := scene.hit(1, Vector2(1, 0.0), 6.0)
		for i in 20:
			scene.frame()
		var props: Array = scene.people._people[1].props
		eq(props.size(), 1, "uma peça no ar")
		check(not actor._load.visible, "e não mais nas mãos")
		if gone:
			look.carried = []
			actor.apply_observable(look)
		while scene.clock < path.up + 900.0:
			scene.frame()
		check(actor.loose == null and (actor._load == null) == gone, "de pé, com a carga que o motor diz")
		scene.free_all()


func test_bones_keep_their_size() -> void:
	var scene := _scene()
	var actor := scene.add(1, Vector2(4.5, 4.5))
	var path := scene.hit(1, Vector2(0.3, 1), 7.0)
	while scene.clock < path.up - Body.RISE_MS:
		scene.frame()
		if actor.loose == null:
			continue
		for bone in actor.loose.bones:
			var length: float = actor.loose.pts[bone[0]].distance_to(actor.loose.pts[bone[1]])
			check(length > bone[2] * 0.7 and (bone[3] or length < bone[2] * 1.35), "osso %s com %.3f de %.3f" % [bone, length, bone[2]])
	scene.free_all()


func test_who_staggers_stays_on_the_feet_and_who_steps_arrives() -> void:
	var scene := _scene()
	var actor := scene.add(1, Vector2(4.5, 4.5))
	scene.hit(1, Vector2(1, 0), 1.0, {"how": "stagger"})
	for i in 60:
		scene.frame()
	check(actor.loose == null and not actor.routed and actor.sway == Vector3.ZERO, "balançou e voltou")
	check(actor.position.distance_to(Vector3(4.5 * Grid.CELL, 0, 4.5 * Grid.CELL)) < 0.01, "sem sair do lugar")
	var path := scene.hit(1, Vector2(1, 0), 1.8, {"how": "step"})
	while scene.clock < path.up + 300.0:
		scene.frame()
	check(Vector2(actor.position.x, actor.position.z).distance_to(Path.ending(path) * Grid.CELL) < 0.05, "os passos acabam onde o motor disse")
	scene.free_all()


## #1460: como o motor o manda de verdade: quem só balança não tem trajeto, e x e y vêm zerados. O boneco ia para a origem do mapa: para quem jogava, sumia.
func test_who_staggers_without_a_path_does_not_leave_for_the_corner_of_the_map() -> void:
	var scene := _scene()
	var actor := scene.add(1, Vector2(4.5, 4.5))
	var at: Vector3 = actor.position
	scene.people.observe(1, actor, Path.parse({"how": "stagger", "cause": "blow", "startMs": scene.clock, "landMs": scene.clock, "upMs": scene.clock + 400.0,
		"wayX": 1.0, "wayY": 0.0, "speed": 1.0, "x": 0.0, "y": 0.0, "h": 0.0, "legs": []}), scene.clock)
	var far := 0.0
	var leaned := 0.0
	for i in 60:
		scene.frame()
		far = maxf(far, actor.position.distance_to(at))
		leaned = maxf(leaned, actor.sway.length())
	check(far < 0.01, "ficou onde estava (saiu %.2f)" % far)
	check(leaned > 0.05 and actor.sway == Vector3.ZERO, "balançou e voltou")
	check(not actor.routed and not scene.people.busy(), "e acabou")
	scene.free_all()


## #1426: o gelo também vem sem trajeto: o corpo fica onde está, de pé, até o motor o soltar.
func test_who_is_held_by_the_ice_stays_where_he_is() -> void:
	var scene := _scene()
	var actor := scene.add(1, Vector2(4.5, 4.5))
	var at: Vector3 = actor.position
	scene.people.observe(1, actor, Path.parse({"how": "hold", "cause": "gelo", "startMs": scene.clock, "landMs": scene.clock + 400.0, "upMs": scene.clock + 400.0, "legs": []}), scene.clock)
	var far := 0.0
	for i in 60:
		scene.frame()
		far = maxf(far, actor.position.distance_to(at))
	check(far < 0.01 and actor.loose == null and not actor.routed, "ficou onde estava, de pé")
	check(not scene.people.busy(), "e acabou")
	scene.free_all()


func test_eight_loose_bodies_fit_in_the_frame_and_the_ninth_waits() -> void:
	var scene := _scene()
	for i in 10:
		scene.add(i + 1, Vector2(2.5 + i, 4.5))
	for i in 10:
		scene.hit(i + 1, Vector2(0.4, 1), 6.0)
	scene.frame()
	eq(scene.people.loose_count(), People.MOST, "o teto")
	scene.cost.clear()
	for i in 90:
		scene.frame()
	scene.cost.sort()
	var middle: int = scene.cost[scene.cost.size() / 2]
	print("  8 corpos soltos: mediana %d us, p95 %d us" % [middle, scene.cost[int(scene.cost.size() * 0.95)]])
	check(middle < 1000, "8 corpos soltos: %d us por quadro" % middle)
	scene.free_all()


func test_nobody_thrown_costs_nothing() -> void:
	var scene := _scene()
	scene.add(1, Vector2(4.5, 4.5))
	check(not scene.people.busy(), "ninguém")
	scene.people.observe(1, scene.actors[1], {}, scene.clock)
	check(not scene.people.busy() and scene.actors[1].loose == null, "de pé não entra")
	scene.free_all()


func test_light_things_near_the_shock_shake_and_return_exactly() -> void:
	var clatter = preload("res://Scenes/loose/loose_clatter.gd").new()
	var near := Node3D.new()
	var far := Node3D.new()
	for node in [near, far]:
		tree.root.add_child(node)
	near.position = Vector3(0.4, 0, 0)
	far.position = Vector3(9, 0, 0)
	var before := near.transform
	clatter.shake(Vector3.ZERO, 1.0, null, [near, far])
	var moved := 0.0
	for i in 60:
		clatter.step(1.0 / 60.0)
		moved = maxf(moved, near.transform.basis.x.distance_to(before.basis.x))
	check(moved > 0.01, "a peça perto balança")
	check(near.transform == before and not clatter.busy(), "e volta exatamente ao lugar")
	eq(far.transform, Transform3D(Basis(), Vector3(9, 0, 0)), "longe, nada")
	near.free()
	far.free()


## #1361: quem apaga correndo desliza deitado, e não de pé, também num jogo lento (quadro comprido).
func test_who_faints_running_slides_lying_down_from_the_start() -> void:
	for frame: float in [FRAME, 0.25]:
		var scene := _scene()
		var actor := scene.add(1, Vector2(4.5, 4.5), 175, {}, 1.57)
		for i in 20:
			scene.frame()
		var path := scene.hit(1, Vector2(1, 0), 60.0, {"how": "fall", "out": true, "slide": 54.0})
		var began := scene.clock
		var down := -1.0
		while down < 0.0 and scene.clock < path.land:
			scene.frame(frame)
			if actor._head.global_position.y - actor.position.y < 0.45 * actor.scale.y:
				down = scene.clock - began
		check(down >= 0.0 and down <= maxf(450.0, frame * 1000.0 * 2.0), "deitou em %d ms de %d ms de deslize, a %.2f s por quadro" % [down, path.land - began, frame])
		scene.free_all()
