extends "res://tests/test_base.gd"
## #953: quem escala fica encostado na parede sem entrar nela, contorna o beiral por fora, anda nas águas do telhado e volta, sem salto. O que o motor
## mandaria (contrato do #951) passa pelo caminho do jogo (retrato, diretor, pose) e a conferência é da malha desenhada, contra a casa desenhada.

const ClimbScene := preload("res://Scenes/dev/climb_scene.gd")
const Hull := preload("res://Scenes/power/climb_skin.gd")
const BodyPose := preload("res://Scenes/body_pose.gd")
const ClipProbe := preload("res://Scenes/clip_probe.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")
const PowerDirector := preload("res://Scenes/power/power_director.gd")
const PowerClimb := preload("res://Scenes/power/power_climb.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Parse := preload("res://Store/observable_parse.gd")
const Grid := preload("res://Scenes/grid.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const GroundGrid := preload("res://Scenes/ground_grid.gd")
const PowerIndoors := preload("res://Scenes/power/power_indoors.gd")
const IndoorsTest := preload("res://tests/test_power_indoors.gd")

const CLIP_U := 0.02 ## u: a folga de contato do resto do projeto (2 a 3 cm)
const HOP_U := 0.12 ## u por quadro: mais que isto é salto (o motor passa a beira de uma vez: mais de 0,6)
const FLICK_U := 0.16 ## u por quadro, em relação ao corpo: a mão que troca de apoio e a perna que corre vão a até 0,12; acima disto é pulo
const HOUSES := [["gable", 1], ["gable", 2], ["shed", 1], ["shed", 2], ["cottage", 2], ["flat", 1], ["hipped", 2]]
const SIZE := Vector2i(6, 4)


## As quatro paredes: [ponto, para fora, até onde anda no telhado].
func _walls() -> Array:
	return [[Vector2(12.6, 14), Vector2(0, 1), Vector2(12.6, 11)], [Vector2(12.6, 10), Vector2(0, -1), Vector2(12.6, 13)],
		[Vector2(16, 12.3), Vector2(1, 0), Vector2(13, 12.3)], [Vector2(10, 11.7), Vector2(-1, 0), Vector2(13, 11.7)]]


var _lot := 0.0 ## #308: o patamar do lote da casa em teste; as contas abaixo são no plano dele


## Põe a casa num lote alto (3,4 u), na encosta que sobe com x: a planta inteira no patamar, como o motor a nivela.
func _hill() -> void:
	var corners := PackedFloat32Array()
	for y in 31:
		for x in 31:
			corners.append(5.1 if Rect2i(ClimbScene.AT, SIZE + Vector2i.ONE).has_point(Vector2i(x, y)) else 5.1 + (x - 13) * 0.15)
	Grid.cell_meters = ClimbScene.ENGINE_SCALE.cellMeters
	Grid.use_hills(corners.to_byte_array(), 30, 30)
	_lot = Grid.lift_of(ClimbScene.AT)


func _plain() -> void:
	Grid.clear_hills()
	_lot = 0.0


## O ponto do mundo no plano do lote.
func _in_lot(p: Vector3) -> Vector3:
	return p - Vector3(0, _lot, 0)


## O quanto o ponto está dentro da casa desenhada (u): dentro da planta, abaixo do telhado; fora dela, na espessura do beiral.
func _inside(skin: Dictionary, p: Vector3) -> float:
	var over: bool = skin.cells.has(Vector2i(floori(p.x), floori(p.z)))
	if not over and p.y < skin.tiles.map(func(tile: Dictionary) -> float: return tile.box.position.y).min(): # fora da planta e abaixo de qualquer beiral
		return 0.0
	var top := Hull.surface(skin, p.x, p.z)
	if over:
		var side := minf(minf(p.x - 10.0, 10.0 + SIZE.x - p.x), minf(p.z - 10.0, 10.0 + SIZE.y - p.z))
		return minf(side, (skin.top if is_nan(top) else top) - p.y)
	if is_nan(top):
		return 0.0
	for tile in skin.tiles:
		var box: AABB = tile.box
		if box.has_point(p):
			var under: float = Hull._low(tile.downs, p.x, p.z) if not tile.downs.is_empty() else box.position.y
			var side := minf(minf(p.x - box.position.x, box.end.x - p.x), minf(p.z - box.position.z, box.end.z - p.z))
			return minf(side, minf(top - p.y, p.y - under))
	return 0.0


## Do ponto à casa (parede, beiral, telhado ou o que está encostado na fachada), para dentro, para baixo ou na diagonal: a mão na quina de cima
## da beira tem a casa ao lado e abaixo ao mesmo tempo (u).
func _to_house(skin: Dictionary, p: Vector3, out: Vector2) -> float:
	for k in 40:
		var aside := Vector3(out.x, 0, out.y)
		for way: Vector3 in [aside, Vector3.UP, (aside + Vector3.UP).normalized()]:
			var q := p - way * 0.01 * k
			if _inside(skin, q) > 0.0 or skin.fronts.any(func(box: AABB) -> bool: return box.has_point(q)):
				return 0.01 * k
	return 0.4


func _deepest(actor, skin: Dictionary) -> Array:
	var worst := [0.0, "", Vector3.ZERO]
	for part in ClipProbe.body_meshes(actor):
		var xf: Transform3D = part.global_transform
		for p in ClipProbe.mesh_points(part.mesh):
			var deep := _inside(skin, _in_lot(xf * p))
			if deep > worst[0]:
				worst = [deep, ClipProbe.part_label(actor, part), xf * p]
	return worst


## O telhado em que se pisa é o desenhado: cada vértice de cima da malha está na altura que a casca diz.
func test_the_skin_is_the_roof_on_screen() -> void:
	for kind in HOUSES:
		var scene := ClimbScene.new()
		scene.build(tree, kind[0], kind[1], SIZE)
		var skin := Hull.of(scene.house)
		check(not skin.is_empty() and not skin.tiles.is_empty(), "%s: há telhado" % [kind])
		for tile in scene.house.get_meta("roof").tiles:
			for face in preload("res://Scenes/power/power_room.gd").slopes(tile[0], tile[1]):
				var middle: Vector3 = (face.points[0] + face.points[1] + face.points[2]) / 3.0
				check(absf(Hull.surface(skin, middle.x, middle.z) - middle.y) < 0.02, "%s: a água em %s (%.2f)" % [kind, middle, Hull.surface(skin, middle.x, middle.z)])
		scene.free_all()


## A subida e a descida inteiras, em cada casa e parede: nada entra na casa, nada salta, a mão encosta, o pé pisa.
func test_one_storey_two_slopes() -> void:
	_whole_climb("gable", 1)


func test_two_storeys_two_slopes() -> void:
	_whole_climb("gable", 2)


func test_one_storey_one_slope() -> void:
	_whole_climb("shed", 1)


func test_two_storeys_one_slope() -> void:
	_whole_climb("shed", 2)


func test_a_loft_whose_wall_is_lower_than_the_engine_says() -> void:
	_whole_climb("cottage", 2)


func test_a_flat_roof_with_its_rim() -> void:
	_whole_climb("flat", 1)


func test_a_hipped_roof() -> void:
	_whole_climb("hipped", 2)


## O corpo que chega à parede no meio de qualquer passada agarra a beira do mesmo jeito: a mão encosta em todas.
func test_the_hand_holds_the_edge_at_any_step() -> void:
	NpcActor.frozen = false
	var wall: Array = _walls()[3]
	for k in 5:
		var scene := ClimbScene.new()
		scene.build(tree, "gable", 1, SIZE)
		var skin := Hull.of(scene.house)
		var r := {"far": 0.0, "begun": false}
		scene.play(wall[0], wall[1], wall[2], func(name: String, i: int, _k: int) -> bool:
			var power = scene.actor.power
			if power != null and power.climb != null and not r.begun:
				power.climb._phase += k * 0.2
				r.begun = true
			if name == "agarrado" and i > 30:
				for hand in scene.actor._rig._hands:
					r.far = maxf(r.far, _to_house(skin, hand.global_position, wall[1]))
			return name == "beiral")
		check(r.begun and r.far <= 0.1, "passada %.1f: a mão a %.2f u da casa" % [k * 0.2, r.far])
		scene.free_all()


## #592: a perna curta é da criança: as medidas da escalada saem da perna de quem sobe.
func test_a_child_climbs_on_shorter_legs() -> void:
	_whole_climb("gable", 1, {"stage": "Child", "age": 9, "sex": "Female", "height_cm": 135})


## Numa tela rápida a pose é refeita 60 vezes por segundo e o corpo anda em todos os quadros: nem pula, nem entra na casa, nem solta a mão.
func test_the_climb_on_a_fast_screen() -> void:
	_whole_climb("gable", 1, {}, 180.0)


func test_the_pose_is_redone_sixty_times_a_second_and_the_body_follows_every_frame() -> void:
	NpcActor.frozen = false
	var scene := ClimbScene.new()
	scene.build(tree, "gable", 2, SIZE)
	scene.fps = 240.0
	var seen := {"frames": 0, "poses": 0, "still": 0, "last": Vector3.INF, "elbow": Basis()}
	var wall: Array = _walls()[0]
	scene.play(wall[0], wall[1], wall[2], func(name: String, i: int, k: int) -> bool:
		if name == "subindo" and k == 1 and i > 120:
			var elbow: Basis = scene.actor._rig._elbows[0].basis
			var at: Vector3 = scene.actor._body.global_position
			if seen.last != Vector3.INF:
				seen.frames += 1
				seen.poses += 0 if elbow == seen.elbow else 1
				seen.still += 1 if at.y <= seen.last.y else 0
			seen.last = at
			seen.elbow = elbow
		return k > 1)
	check(seen.frames > 100, "houve o que medir")
	check(seen.poses <= seen.frames * 0.27 + 2, "%d poses em %d quadros" % [seen.poses, seen.frames])
	check(seen.poses >= seen.frames * 0.2, "a pose anda (%d em %d)" % [seen.poses, seen.frames])
	check(seen.still <= seen.frames * 0.05, "o corpo sobe em todos os quadros (parado em %d de %d)" % [seen.still, seen.frames])
	scene.free_all()


## A conta depressa do ponto livre nunca diz que está fora um ponto que está dentro.
func test_the_quick_check_agrees_with_the_house() -> void:
	NpcActor.frozen = false
	var rng := RandomNumberGenerator.new()
	rng.seed = 953
	for form: Array in [["gable", 1], ["shed", 2], ["cottage", 2], ["flat", 1], ["hipped", 2]]:
		var scene := ClimbScene.new()
		scene.build(tree, form[0], form[1], SIZE)
		var skin := Hull.of(scene.house)
		var climb := PowerClimb.new()
		climb.skin = skin
		var wrong := 0
		var quick := 0
		var free := 0
		for i in 4000:
			if i % 40 == 0:
				climb.at = Vector3(rng.randf_range(9.0, 17.0), rng.randf_range(0.0, skin.base + 1.5), rng.randf_range(9.0, 15.0))
			var q: Vector3 = climb.at + Vector3(rng.randf_range(-0.6, 0.6), rng.randf_range(0.0, 1.3), rng.randf_range(-0.6, 0.6))
			var r := rng.randf_range(0.014, 0.06)
			var out: bool = climb._outside(q, r)
			var inside: bool = Hull.push(skin, q, r).length() > 0.0005
			quick += 1 if out else 0
			free += 0 if inside else 1
			wrong += 1 if out and inside else 0
		eq(wrong, 0, "%s de %d: pontos de dentro dados como livres" % form)
		check(quick > free * 0.7, "%s de %d: reconhece %d de %d livres" % [form[0], form[1], quick, free])
		scene.free_all()


## Quem dorme ou cai no telhado não fica com a pose de cama: agacha-se, com os pés na água.
func test_nobody_lies_in_bed_on_the_roof() -> void:
	NpcActor.frozen = false
	var scene := ClimbScene.new()
	scene.build(tree, "gable", 1, SIZE)
	scene.here = Vector2(12.6, 12.5)
	for i in 90:
		if i == 30:
			scene.actor.pose = "sleep"
		scene.frame(scene.on_roof(), i % 6 == 0)
	check(scene.actor.lies_down(), "o motor diz que dorme")
	eq(scene.actor.power.pose, "climb", "agachado")
	check(scene.actor._body.global_basis.y.y > 0.8, "o tronco em pé (%.2f)" % scene.actor._body.global_basis.y.y)
	var skin := Hull.of(scene.house)
	for ankle in scene.actor._rig._ankles:
		var p: Vector3 = ankle.global_position
		check(absf(p.y - Hull.surface(skin, p.x, p.z)) < 0.08, "o pé na água (%.3f)" % (p.y - Hull.surface(skin, p.x, p.z)))
	scene.actor.pose = "idle"
	for i in 60:
		scene.frame(scene.on_roof(), i % 6 == 0)
	eq(scene.actor.power.pose, "", "acordou: de pé")
	scene.free_all()


func _whole_climb(form: String, floors: int, body: Dictionary = {}, fps := ClimbScene.FPS) -> void:
	NpcActor.frozen = false
	for wall in _walls():
		var scene := ClimbScene.new()
		scene.fps = fps
		scene.build(tree, form, floors, SIZE)
		if not body.is_empty():
			scene.actor.apply_observable(body)
			check(scene.actor.hip_y < BodyPose.HIP_Y, "tem a perna curta")
		var skin := Hull.of(scene.house)
		var r := {"deep": 0.0, "deep_at": "", "hop": 0.0, "hop_at": "", "off_wall": 0.0, "gap": 0.0, "last": Vector3.INF, "limbs": [], "flick": 0.0, "flick_at": "", "poses": {}, "held": 0, "stood": 0, "hold_at": "", "trace": []}
		scene.play(wall[0], wall[1], wall[2], func(name: String, q: int, k: int) -> bool:
			var i := int(q * ClimbScene.FPS / fps)
			var actor = scene.actor
			if actor.power == null:
				r.last = Vector3.INF
				r.limbs = []
				return false
			r.poses[actor.power.pose] = true
			var at: Vector3 = actor.power.drawn_at()
			if r.last != Vector3.INF and at.distance_to(r.last) > r.hop:
				r.hop = at.distance_to(r.last)
				r.hop_at = "%s %d, quadro %d" % [name, k, i]
			r.last = at
			var limbs: Array = [] # as mãos e os pés, vistos do corpo
			for node in actor._rig._hands + actor._rig._ankles:
				limbs.append(actor.basis.inverse() * (node.global_position - at))
			for node in actor._rig._elbows + actor._rig._knees: # e as juntas
				limbs.append(actor.basis.inverse() * (node.global_position - at))
			if r.limbs.size() == limbs.size():
				for n in limbs.size():
					var far: float = limbs[n].distance_to(r.limbs[n])
					if far > r.flick:
						r.flick = far
						r.flick_at = "%s, %s %d, quadro %d" % [["mão esquerda", "mão direita", "pé esquerdo", "pé direito", "cotovelo esquerdo", "cotovelo direito", "joelho esquerdo", "joelho direito"][n], name, k, i]
					if far > FLICK_U:
						r.trace.append("pula %s %d q%d membro %d %.3f %s" % [name, k, i, n, far, actor.power.pose])
			r.limbs = limbs
			if i % (2 if k in [4, 8] else 6) == 0: # na beira, quadro sim, quadro não
				var deep := _deepest(actor, skin)
				if deep[0] > CLIP_U:
					r.trace.append("entra %s %d q%d %s %.3f %s/%s em %s, corpo %s rumo %.2f" % [name, k, i, deep[1], deep[0], actor.power.pose, actor.power.climb.mode if actor.power.climb != null else "-", deep[2] - at, at, actor.rotation.y])
				if deep[0] > r.deep:
					r.deep = deep[0]
					r.deep_at = "%s, %s %d, quadro %d" % [deep[1], name, k, i]
			if name == "agarrado" and i == 50:
				var c = actor.power.climb
				r.hold_at = "mãos %s, s %.2f de %.2f, trechos %s, beira %s, eixo a %.2f da parede, altura %.2f, frentes %s, casa %.2f" % [
					actor._rig._hands.map(func(h: Node3D) -> Vector3: return h.global_position - Vector3(wall[0].x, 0, wall[0].y)), c._s, c._long(), c._legs(), c._lip, c._depth(), c.at.y,
					skin.fronts.filter(func(box: AABB) -> bool: return Vector2(box.get_center().x, box.get_center().z).distance_to(wall[0]) < 1.0), skin.base]
			if name == "agarrado" and i > 30: # parado a meia altura: as mãos na parede
				r.held += 1
				for node in actor._rig._hands:
					r.off_wall = maxf(r.off_wall, _to_house(skin, _in_lot(node.global_position), wall[1]))
			if name == "em pé" and i > 25: # no telhado: a sola na água
				r.stood += 1
				for node in actor._rig._ankles:
					var p := _in_lot(node.global_position)
					r.gap = maxf(r.gap, absf((p.y - Hull.surface(skin, p.x, p.z)) / sqrt(1.0 + Hull.slope(skin, p.x, p.z).length_squared()) - 0.02 * actor.scale.y)) # em pé na água: a distância a ela, não a altura
			return false)
		var where := "%s de %d andar(es), parede %s" % [form, floors, wall[1]]
		check(r.held > 0 and r.stood > 0, "%s: houve o que medir" % where)
		check(r.poses.has("climb"), "%s: tem a pose de escalar (%s)" % [where, r.poses.keys()])
		check(not r.poses.has("hover") and not r.poses.has("fly") and not r.poses.has("glide"), "%s: não paira nem voa (%s)" % [where, r.poses.keys()])
		check(r.deep <= CLIP_U, "%s: %.3f u dentro da casa (%s): %s" % [where, r.deep, r.deep_at, "; ".join(r.trace.slice(0, 14))])
		check(r.hop <= HOP_U, "%s: saltou %.2f u num quadro (%s)" % [where, r.hop, r.hop_at])
		check(r.flick <= FLICK_U, "%s: um membro pula %.2f u num quadro (%s): %s" % [where, r.flick, r.flick_at, "; ".join(r.trace.slice(0, 14))])
		check(r.off_wall <= 0.1, "%s: agarrado, a mão fica a %.2f u da casa (%s)" % [where, r.off_wall, r.hold_at])
		check(r.gap <= 0.035, "%s: em pé no telhado, a sola a %.3f u da água" % [where, r.gap])
		check(scene.actor.power == null or scene.actor.power.climb == null, "%s: de volta ao chão nada sobra" % where)
		scene.cost.sort()
		print("#953 custo, %s: %d us por quadro no meio, %d em 1 de cada 20, %d no pior" % [where, scene.cost[scene.cost.size() / 2], scene.cost[scene.cost.size() * 19 / 20], scene.cost[-1]])
		scene.free_all()


## #308: a mesma subida com a casa num lote alto, na encosta: a parede, o beiral e a água são os do patamar.
func test_the_same_climb_on_a_high_lot() -> void:
	_hill()
	check(_lot > 2.0, "o lote está mais alto que um andar")
	_whole_climb("gable", 1)
	_whole_climb("flat", 1)
	_plain()


func test_a_leap_lands_on_the_roof_of_a_high_lot() -> void:
	_hill()
	test_a_leap_lands_on_the_roof()
	_plain()


func test_the_landing_ring_lies_on_the_roof_of_a_high_lot() -> void:
	_hill()
	test_the_landing_ring_lies_on_the_drawn_roof()
	_plain()


func test_a_power_on_the_roof_of_a_high_lot_is_outside() -> void:
	_hill()
	test_a_power_on_the_roof_is_not_inside_the_closed_house()
	_plain()


func test_the_camera_stays_out_of_the_house_on_a_high_lot() -> void:
	_hill()
	test_the_camera_stays_out_of_the_house()
	_plain()


## O motor anda reto por dentro da chaminé: o corpo dá a volta nela.
func test_the_body_walks_around_the_chimney() -> void:
	NpcActor.frozen = false
	var scene := ClimbScene.new()
	scene.build(tree, "gable", 1, SIZE)
	var skin := Hull.of(scene.house)
	eq(skin.stacks.size(), 1, "a casa tem uma chaminé")
	var box: AABB = skin.stacks[0]
	var middle := Vector2(box.get_center().x, box.get_center().z)
	var near := INF
	var hop := 0.0
	var last := Vector3.INF
	for i in 120:
		scene.here = middle + Vector2(lerpf(2.0, -0.4, i / 119.0), 0.02)
		scene.frame(scene.on_roof(), i % 6 == 0)
		var at: Vector3 = scene.actor.power.drawn_at()
		near = minf(near, maxf(maxf(box.position.x - at.x, at.x - box.end.x), maxf(box.position.z - at.z, at.z - box.end.z)))
		if last != Vector3.INF:
			hop = maxf(hop, at.distance_to(last))
		last = at
	check(near > 0.12, "o eixo do corpo passa a %.2f u da chaminé" % near)
	check(hop < HOP_U, "sem salto (%.2f u)" % hop)
	scene.free_all()


## As mãos trocam de lugar com o que o corpo sobe; parado, ficam onde estão, e o corpo está de frente para a parede.
func test_hands_alternate_with_the_climb_and_hold_when_still() -> void:
	NpcActor.frozen = false
	var scene := ClimbScene.new()
	scene.build(tree, "gable", 3, SIZE)
	var above := {"side": 0, "swaps": 0}
	var still := {"from": [], "moved": 0.0}
	scene.play(Vector2(12.6, 14), Vector2(0, 1), Vector2(12.6, 11), func(name: String, i: int, k: int) -> bool:
		var hands: Array = scene.actor._rig._hands.map(func(h: Node3D) -> Vector3: return h.global_position)
		if name == "subindo" and (k == 3 or i > 15):
			var side := 1 if hands[0].y > hands[1].y else -1
			if side != above.side:
				above.side = side
				above.swaps += 1
		if name == "agarrado" and i == 30:
			still.from = hands
			check(absf(angle_difference(scene.actor.rotation.y, PI)) < 0.05, "de frente para a parede (%.2f)" % scene.actor.rotation.y)
		elif name == "agarrado" and i > 30:
			for h in 2:
				still.moved = maxf(still.moved, hands[h].distance_to(still.from[h]))
		return k > 3)
	check(above.swaps >= 6, "as mãos alternam (%d trocas)" % above.swaps)
	check(still.moved < 0.015, "parado, a mão não sai do lugar (%.3f u)" % still.moved)
	scene.free_all()


## O salto que pousa no telhado: `toHeight` chega ao desenho, o corpo não passa pela água e a aterrissagem é a de sempre.
func test_a_leap_lands_on_the_roof() -> void:
	NpcActor.frozen = false
	eq(PowerDirector.height_m(Parse._air({"kind": "leap", "startMs": 0, "endMs": 1000, "fromHeight": 1.0, "toHeight": 6.0, "apex": 2.0}), 1000.0), 6.0, "o arco acaba na altura em que o motor pousa")
	var scene := ClimbScene.new()
	scene.build(tree, "gable", 1, SIZE)
	var skin := Hull.of(scene.house)
	var from := Vector2(12.6, 17.0)
	var to := Vector2(12.6, 13.0)
	var air := {"kind": "leap", "startMs": 100, "endMs": 1300, "apex": 2.5, "toHeight": scene.top_m(), "toCell": {"x": 12, "y": 12}}
	var poses := {}
	var low := 0.0
	var last := Vector3.INF
	var hop := 0.0
	for i in 160:
		scene.here = from.lerp(to, clampf((scene.clock - 100.0) / 1200.0, 0.0, 1.0))
		scene.frame(air if scene.clock < 1300.0 else scene.on_roof(), i % 6 == 0)
		var at: Vector3 = scene.actor.power.drawn_at()
		poses[scene.actor.power.pose] = true
		if skin.cells.has(Vector2i(floori(at.x), floori(at.z))):
			low = maxf(low, Hull.surface(skin, at.x, at.z) - _in_lot(at).y)
		if last != Vector3.INF:
			hop = maxf(hop, at.distance_to(last))
		last = at
	check(poses.has("land"), "aterrissa (%s)" % [poses.keys()])
	check(low < 0.03, "não passa pelo telhado (%.3f u)" % low)
	check(hop < 0.25, "sem salto (%.2f u num quadro)" % hop)
	check(absf(_in_lot(last).y - Hull.surface(skin, last.x, last.z)) < 0.01, "e fica de pé na água")
	scene.free_all()


## #1019: o anel de onde o salto acaba fica por cima da água desenhada, que passa da altura do motor (o alto da parede), e deitado nela.
func test_the_landing_ring_lies_on_the_drawn_roof() -> void:
	NpcActor.frozen = false
	for kind in HOUSES:
		var scene := ClimbScene.new()
		scene.build(tree, kind[0], kind[1], SIZE)
		var skin := Hull.of(scene.house)
		scene.here = Vector2(12.6, 17.0)
		for cell: Vector2i in [Vector2i(12, 13), Vector2i(12, 12), Vector2i(12, 11), Vector2i(10, 10), Vector2i(15, 12)]:
			var start := scene.clock
			for i in 3:
				scene.frame({"kind": "leap", "startMs": start, "endMs": start + 1200.0, "apex": 2.5, "toHeight": scene.top_m(), "toCell": {"x": cell.x, "y": cell.y}}, true)
			var ring: MeshInstance3D = scene.director.landing
			check(ring != null and ring.visible, "%s, %s: o salto marca onde acaba" % [kind, cell])
			eq(Grid.to_cell(ring.position), cell, "%s: na célula do motor" % [kind])
			var low := INF
			var high := -INF
			for p in ring.mesh.get_faces():
				var at := _in_lot(ring.transform * p)
				var y := Hull.surface(skin, at.x, at.z)
				if not is_nan(y):
					low = minf(low, at.y - y)
					high = maxf(high, at.y - y)
			check(low > 0.0, "%s, %s: nada do anel fica sob o telhado (%.2f u)" % [kind, cell, low])
			check(high < 0.45, "%s, %s: nem paira longe dele (%.2f u)" % [kind, cell, high])
			scene.frame({}, true)
		scene.free_all()


## #722 com #953: quem usa poder de pé na água, abaixo da cumeeira, está na rua; sob o telhado, na casa fechada.
func test_a_power_on_the_roof_is_not_inside_the_closed_house() -> void:
	NpcActor.frozen = false
	var scene := ClimbScene.new()
	scene.build(tree, "gable", 1, SIZE)
	var skin := Hull.of(scene.house)
	var app := IndoorsTest.App.new()
	app.stage.active = false
	app.world_view.building_nodes = {ClimbScene.ID: scene.house}
	for cell in skin.cells:
		app.world_view.npcs.room.walls[cell] = ClimbScene.ID
	var tread := Hull.surface(skin, 12.6, 13.6) + _lot
	var hand := Vector3(12.6, tread + 0.5, 13.6)
	check(hand.y < (scene.house.get_meta("shell") as AABB).end.y, "a mão está abaixo da cumeeira")
	eq(PowerIndoors.room_of(app, hand), {}, "em cima da água é a rua")
	check(PowerIndoors.room_of(app, Vector3(12.6, tread - 0.3, 13.6)).get("shut", false), "embaixo dela é a casa fechada")
	scene.free_all()


## O corpo no telhado e na parede está fora do prédio para a câmera: ela não o abre nem entra nele.
func test_the_camera_stays_out_of_the_house() -> void:
	NpcActor.frozen = false
	for kind in HOUSES:
		var scene := ClimbScene.new()
		scene.build(tree, kind[0], kind[1], SIZE)
		var skin := Hull.of(scene.house)
		var boxes: Array = Hull.slabs(skin).map(func(slab: AABB) -> Array: return [ClimbScene.ID, slab, slab, []])
		for wall in _walls():
			scene.play(wall[0], wall[1], wall[2], func(name: String, i: int, _k: int) -> bool:
				if i % 15 != 0 or name == "chão" or scene.actor.power == null:
					return false
				var eye: Vector3 = scene.actor.power.drawn_at() + Vector3(0, 1.15, 0)
				check(CameraRig.containing(eye, boxes).is_empty(), "%s, %s: o olho não está dentro da casa" % [kind, name])
				for yaw in [0.0, 1.5, 3.0, 4.6]:
					var plan := PowerClimb.clear_arm(CameraRig.plan_third(eye, yaw, -0.25, 4.0, boxes), eye, yaw, -0.25, boxes)
					var back := Basis(Vector3.UP, yaw) * Basis(Vector3.RIGHT, -0.25) * Vector3(0, 0, 1)
					var spot: Vector3 = eye + Vector3(0, plan.lift, 0) + Basis(Vector3.UP, yaw) * Vector3.RIGHT * float(plan.shoulder) + back * float(plan.arm)
					check(_inside(skin, _in_lot(spot)) <= 0.0, "%s, %s, rumo %.1f: a câmera entra na casa (%s)" % [kind, name, yaw, spot])
				return false)
		scene.free_all()


## Sem ninguém escalando nada nasce: nem no corpo que voa, nem no prédio.
func test_nobody_climbing_costs_nothing() -> void:
	NpcActor.frozen = false
	var scene := ClimbScene.new()
	scene.build(tree, "gable", 1, SIZE)
	scene.here = Vector2(12.6, 15.0)
	for i in 30:
		scene.frame({"kind": "flight", "height": 3.0}, i % 6 == 0)
		check(scene.actor.power.climb == null, "quem voa não tem escalada")
	check(not scene.house.has_meta("climb_skin"), "a casa só é medida quando alguém sobe nela")
	scene.free_all()


func _air(raw: Dictionary) -> Dictionary:
	return Parse.power({"manifested": true, "charge": 0.0, "casts": [], "air": raw} if not raw.is_empty() else {"manifested": true, "casts": []}).air


## O passo do jogador: em cima do telhado as paredes de baixo não o seguram e a beira segura; no mesmo ponto, dentro da casa, a máscara do motor segura;
## quem desce pela beira sai para a rua e não volta para dentro.
func test_only_the_roof_frees_the_player_from_the_inner_walls() -> void:
	NpcActor.frozen = false
	var scene := ClimbScene.new()
	scene.build(tree, "gable", 1, SIZE)
	var houses := {ClimbScene.ID: scene.house}
	var hud := PlayerHud.new()
	var mask: Array = []
	for y in range(2, 22):
		for x in range(2, 22): # cada célula da casa é um cômodo fechado; na rua anda-se
			var bits := 0
			for dy in range(-1, 2):
				for dx in range(-1, 2):
					if (dx != 0 or dy != 0) and not _in_house(x, y) and not _in_house(x + dx, y + dy):
						bits |= 1 << ((dy + 1) * 3 + (dx + 1))
			mask.append(bits)
	hud.ground = GroundGrid.from_body({"x": 2, "y": 2, "size": 20, "mask": mask})
	hud.body.ground = hud.ground
	var run := func(from: Vector2, way: Vector2, raw: Dictionary) -> Vector2:
		var air := _air(raw)
		hud.scale_house(Hull.house_of(houses, air), air.get("kind", "") == "roof")
		hud.body.place(from)
		for i in 180:
			hud.body.advance(way, 3.0, 1.0 / 60.0)
		return hud.body.pos
	var room := Vector2(12.5, 11.5)
	var at: Vector2 = run.call(room, Vector2.RIGHT, scene.on_roof())
	check(at.x > 15.8 and at.x < 16.0, "no telhado corre por cima das paredes e para na beira (x=%.2f)" % at.x)
	at = run.call(room, Vector2.RIGHT, {})
	check(at.x > 12.8 and at.x < 13.0, "dentro da casa, no mesmo ponto, a parede segura (x=%.2f)" % at.x)
	at = run.call(room, Vector2.RIGHT, {"kind": "flight", "height": 1.0})
	check(at.x < 13.0, "no ar dentro da casa também (x=%.2f)" % at.x)
	var wall := scene.on_wall(Vector2(12.5, 14.0), 2.0)
	at = run.call(Vector2(12.5, 13.8), Vector2.DOWN, wall)
	check(at.y > 14.5, "quem desce pela beira sai para a rua (y=%.2f)" % at.y)
	at = run.call(Vector2(12.5, 14.4), Vector2.UP, wall)
	check(at.y >= 14.0, "e da parede não entra na casa (y=%.2f)" % at.y)
	at = run.call(Vector2(12.5, 14.4), Vector2.UP, {})
	check(at.y >= 14.0, "nem depois de voltar ao chão (y=%.2f)" % at.y)
	hud.free()
	scene.free_all()


func _in_house(x: int, y: int) -> bool:
	return x >= 10 and x < 10 + SIZE.x and y >= 10 and y < 10 + SIZE.y
