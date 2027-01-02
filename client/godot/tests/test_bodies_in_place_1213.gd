extends "res://tests/test_base.gd"
## O corpo e as mãos no lugar: a saia que acompanha a passada (#1213), a criança com ferramenta (#1107) e no assento de adulto (#1109), o cabelo sob o
## chapéu (#930), quem está dentro de casa (#1103), o poste no caminho de quem escala (#1067), os anéis na encosta (#1128) e a chuva na casa que o
## observador vê aberta (#1099). Conta de posição, ângulo e contato, sem placa de vídeo.

const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const NpcMesh := preload("res://Scenes/npc_mesh.gd")
const Props := preload("res://Scenes/npc_props.gd")
const ClipProbe := preload("res://Scenes/clip_probe.gd")
const ClimbScene := preload("res://Scenes/dev/climb_scene.gd")
const SwingRoom := preload("res://Scenes/render/swing_room.gd")
const AimHighlight := preload("res://Scenes/aim_highlight.gd")
const ReachRing := preload("res://Scenes/reach_ring.gd")
const PowerLanding := preload("res://Scenes/power/power_landing.gd")
const Registry := preload("res://Store/entity_registry.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")
const S := preload("res://tests/test_street_life.gd")
const O := preload("res://tests/observable_fixtures.gd")
const W := preload("res://tests/test_weather.gd")
const Rooms := preload("res://tests/test_no_clipping.gd")
const Hats := preload("res://tests/test_npc_look_642_650.gd")

const WALKERS := {
	"mulher": {"age": 29, "sex": "Female", "height_cm": 158}, "mulher alta": {"age": 29, "sex": "Female", "height_cm": 185},
	"idosa": {"age": 74, "sex": "Female", "stage": "Elder", "height_cm": 155}, "homem de túnica": {"age": 34, "sex": "Male", "height_cm": 180},
	"menina": {"age": 9, "sex": "Female", "stage": "Child", "height_cm": 128},
}


func _someone(body: Dictionary) -> NpcActor:
	NpcActor.frozen = false
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(1003, Vector2i.ZERO, 2, null, {})
	var seen := {"stage": "Adult", "profession_id": 1, "profession_name": ""}
	seen.merge(body, true)
	actor.apply_observable(seen)
	actor.set_detail(true)
	return actor


## As peças das pernas (coxa, joelho e canela).
static func _legs_of(actor) -> Array:
	var out: Array = []
	for i in 2:
		for node in [actor._legs[i], actor._rig._knees[i]]:
			for part in node.get_children():
				if part is MeshInstance3D and part.visible:
					out.append(part)
	return out


## Até onde a saia vai naquela altura e naquele rumo, medido na malha desenhada (os anéis dela têm 12 lados: mede-se pelo lado, não pela quina).
static func _hem_at(mesh: Mesh, y: float, way: Vector2) -> float:
	var points: PackedVector3Array = mesh.surface_get_arrays(0)[Mesh.ARRAY_VERTEX]
	var rows := {}
	for p in points:
		rows.get_or_add(snappedf(p.y, 0.0001), []).append(Vector2(p.x, p.z))
	var heights: Array = rows.keys()
	heights.sort()
	for k in heights.size() - 1:
		if y >= heights[k] and y <= heights[k + 1]:
			var ends := [0.0, 0.0]
			for e in 2:
				var ring: Array = rows[heights[k + e]].duplicate()
				ring.sort_custom(func(a: Vector2, b: Vector2) -> bool: return a.angle() < b.angle())
				ring.append(ring[0])
				for i in ring.size() - 1:
					var hit = Geometry2D.segment_intersects_segment(Vector2.ZERO, way * 2.0, ring[i], ring[i + 1])
					if hit != null:
						ends[e] = maxf(ends[e], (hit as Vector2).length())
			return lerpf(ends[0], ends[1], (y - heights[k]) / (heights[k + 1] - heights[k]))
	return INF


func test_the_skirt_opens_with_the_stride_and_the_knee_stays_inside() -> void:
	for who: String in WALKERS:
		for mps: float in [0.8, 1.4]:
			var actor := _someone(WALKERS[who])
			var rig = actor._rig
			check(rig._hem.visible, "%s: veste saia ou túnica" % who)
			actor.advance(0.1)
			var still: Mesh = rig._hem.mesh
			actor.move_to(Vector2i(200, 0), 300.0 / mps)
			var worst := 0.0
			var swaps := 0
			var last: Mesh = null
			for k in 80:
				actor.advance(1.0 / 30.0)
				if k < 40:
					continue
				swaps += 1 if last != null and rig._hem.mesh != last else 0
				last = rig._hem.mesh
				if k % 2 == 1:
					continue
				var to_hem: Transform3D = rig._hem.global_transform.affine_inverse()
				for part: MeshInstance3D in _legs_of(actor):
					for p in ClipProbe.mesh_points(part.mesh):
						var q: Vector3 = to_hem * (part.global_transform * p)
						var flat := Vector2(q.x, q.z)
						if q.y > -0.01 or q.y < -rig._hem_len or flat.length() < 0.15:
							continue
						worst = maxf(worst, (flat.length() - _hem_at(rig._hem.mesh, q.y, flat.normalized())) * actor.scale.y * Grid.cell_meters)
			check(worst <= 0.01, "%s a %.1f m/s: a perna sai %.1f cm da saia" % [who, mps, worst * 100.0])
			check(rig._hem.mesh != still, "%s: a roda abriu" % who)
			eq(swaps, 0, "%s: a passo certo a roda não muda de quadro em quadro" % who)
			actor.move_to(actor.cell, 0.05)
			actor.walk = null
			actor._t = 1.0
			for k in 60:
				actor.advance(1.0 / 30.0)
			check(rig._hem.mesh == still, "%s: parada, a roda volta a ser a de antes" % who)
			actor.free()


## #1107: a conta do espaço do golpe usa o quadril desta criança: a ferramenta desenhada fica no retângulo contado e fora do chão.
func test_the_tool_of_a_child_is_where_the_room_was_counted() -> void:
	for body: Dictionary in [{"age": 6, "height_cm": 115}, {"age": 9, "height_cm": 130}, {"age": 12, "height_cm": 150}]:
		for kind: String in ["hoe", "axe", "pick", "hammer"]:
			var actor := _someone({"stage": "Child", "sex": "Female"}.merged(body))
			actor._set_tool_kind(kind)
			actor._tool_ready = true
			actor._sync_props()
			var counted: Rect2 = actor.swing().full.grow(0.012)
			var out := 0.0
			var low := INF
			var shown := 0
			for k in 60:
				actor.advance(0.05)
				if k < 12 or actor._tool == null or not actor._tool.is_visible_in_tree():
					continue
				shown += 1
				var local: Transform3D = actor.global_transform.affine_inverse()
				for part: MeshInstance3D in actor._tool.get_children():
					var box := part.mesh.get_aabb()
					for c in 8:
						var p: Vector3 = local * (part.global_transform * box.get_endpoint(c))
						low = minf(low, p.y)
						var at := Vector2(p.x, p.z)
						out = maxf(out, at.distance_to(at.clamp(counted.position, counted.end)))
			var tag := "%s, %d anos" % [kind, body.age]
			check(shown > 20, "%s: a ferramenta aparece" % tag)
			check(out * Grid.cell_meters * actor.scale.y < 0.02, "%s: passa %.1f cm do espaço contado" % [tag, out * Grid.cell_meters * actor.scale.y * 100.0])
			check(low >= 0.0, "%s: entra %.1f cm no chão" % [tag, -low * Grid.cell_meters * actor.scale.y * 100.0])
			actor.free()


## #1109: no assento de adulto a criança dobra o joelho e a canela pende, em vez de a perna ir reta para a frente.
func test_a_small_child_on_an_adult_seat_bends_the_knees() -> void:
	var maker := Rooms.new()
	maker.tree = tree
	var seen := 0
	for descriptor in maker._catalog():
		for use in descriptor.uses:
			if not UseMotion.seated(String(use.get("pose", ""))) or String(use.pose) == "vomit":
				continue
			for body: Dictionary in [{"age": 4, "height_cm": 100}, {"age": 6, "height_cm": 115}, {"age": 9, "height_cm": 128}]:
				var view: Node3D = maker._view(descriptor, [maker._occupant(7, 5, descriptor.id, use.id)])
				var actor = view.occupant_nodes[7]
				actor.apply_observable({"stage": "Child", "sex": "Female"}.merged(body))
				var tag := "%s/%s, %d anos" % [descriptor.id, use.id, body.age]
				var r: Dictionary = maker._worst(view, actor, 1.6)
				check(not ClipProbe.clipped(r), maker._say(tag, r))
				for i in 2:
					var hip: Vector3 = actor._legs[i].global_position
					var knee: Vector3 = actor._rig._knees[i].global_position
					var ankle: Vector3 = actor._rig._ankles[i].global_position
					check((knee - hip).angle_to(ankle - knee) > deg_to_rad(55.0), "%s: o joelho dobra %.0f°" % [tag, rad_to_deg((knee - hip).angle_to(ankle - knee))])
					check((ankle - knee).angle_to(Vector3.DOWN) < deg_to_rad(20.0), "%s: a canela pende (%.0f° da vertical)" % [tag, rad_to_deg((ankle - knee).angle_to(Vector3.DOWN))])
				seen += 1
				view.free()
	check(seen >= 20, "assentos conferidos: %d" % seen)
	for f in maker.failures:
		failures.append(f)


## #930: abaixo da linha do chapéu o cabelo sai da borda e abre aos poucos.
func test_the_hair_under_a_hat_widens_little_by_little() -> void:
	var kit := Hats.new()
	kit.tree = tree
	var ids: Dictionary = kit._ids_by_style()
	var seen := 0
	for style: String in ids:
		for kind: String in kit.TRADES:
			for curl: int in kit.CURLS:
				var actor = kit._actor(int(ids[style][0]), String(ids[style][1]), bool(ids[style][2]), String(kit.TRADES[kind]), curl)
				var shell: Dictionary = Props.hat_shell(kind)
				if not shell.is_empty():
					var rim := 0.0
					for r: float in shell.rim:
						rim = maxf(rim, r)
					for v in kit._surface(actor._hair_mesh.mesh):
						var p: Vector3 = v * actor._hair_mesh.scale
						var under := float(shell.band) - p.y
						if under > 0.0:
							seen += 1
							var past := Vector2(p.x, p.z).length() - rim - under * 0.25
							if past > 0.002:
								failures.append("%s + %s, volume %d: sai %.3f além da borda, %.3f abaixo dela" % [style, kind, curl, past, under])
								break
				actor.free()
	check(seen > 1000, "viu o cabelo abaixo do chapéu (%d pontos)" % seen)


## #1103: de um a oito na mesma célula do canto, em cada pose, nada do corpo passa da parede de fora.
func test_nobody_inside_sticks_out_of_the_outer_wall() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	var house: Dictionary = app.store.buildings.values()[0]
	var plan := AABB(Vector3(house.cell.x, -5, house.cell.y), Vector3(2, 20, 2)) # a casa de 2 x 2 do retrato
	eq(house.footprint.size(), 4, "a casa do retrato tem quatro células")
	var pattern: Dictionary = npcs.store.npcs[npcs.nodes.keys()[0]]
	for action: int in [0, 1, 2, 5, 9]:
		for many: int in [1, 2, 5, 8]:
			for cell: Vector2i in [house.cell, house.cell + Vector2i.ONE]:
				for turn in 4:
					var group: Array = []
					for k in many:
						var id: int = 100 + k
						npcs.store.npcs[id] = pattern.duplicate(true)
						npcs.store.npcs[id].merge({"id": id, "cell": cell, "action": 5 if turn == 3 else action}, true)
						npcs.spawn(npcs.store.npcs[id])
						group.append(npcs.nodes[id])
						group[-1].rotation.y = turn * PI / 2.0
						group[-1].set_detail(true)
					if turn == 3: # já lá dentro, muda de ação: quem deita também cabe
						for actor in group:
							npcs.store.npcs[actor.npc_id].action = action
							npcs.on_changed(actor.npc_id, cell, cell, action)
					for k in 14:
						for actor in group:
							actor.advance(0.1)
					var worst := [0.0, ""]
					for actor in group:
						for part in ClipProbe.body_meshes(actor):
							for p in ClipProbe.mesh_points(part.mesh):
								var q: Vector3 = part.global_transform * p
								var past := q.distance_to(q.clamp(plan.position, plan.end))
								if past > worst[0]:
									worst = [past, ClipProbe.part_label(actor, part)]
					check(worst[0] <= 0.005, "ação %d, %d na célula %s, rumo %d: %s a %.2f m fora da parede" % [action, many, cell, turn, worst[1], worst[0] * Grid.cell_meters])
					for actor in group:
						npcs.on_removed(actor.npc_id)
	app.queue_free()


## Uma casa em L (`cells`), e um morador novo em `cell` por pose. Devolve quanto do corpo passa da parede (m), no pior.
func _outside(npcs, group: Array, cells: Array) -> float:
	var worst := 0.0
	for actor in group:
		for part in ClipProbe.body_meshes(actor):
			for p in ClipProbe.mesh_points(part.mesh):
				var q: Vector3 = part.global_transform * p
				var past := INF
				for c: Vector2i in cells:
					var at := Vector2(q.x, q.z)
					past = minf(past, at.distance_to(at.clamp(Vector2(c), Vector2(c) + Vector2.ONE)))
				worst = maxf(worst, past)
	return worst * Grid.cell_meters


func _dwell(npcs, id: int, cell: Vector2i, action: int) -> Node3D:
	var info: Dictionary = npcs.store.npcs[npcs.store.npcs.keys()[0]].duplicate(true)
	info.merge({"id": id, "cell": cell, "action": action}, true)
	npcs.store.npcs[id] = info
	npcs.spawn(info)
	npcs.nodes[id].set_detail(true)
	return npcs.nodes[id]


## #1103: na quina de dentro de uma casa em L a rua está na diagonal.
func test_nobody_sticks_out_of_the_inner_corner_of_an_l_shaped_house() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	var cells: Array = []
	npcs.room.walls = {}
	for y in 4:
		for x in 4:
			if x < 2 or y < 2:
				cells.append(Vector2i(20 + x, 20 + y))
				npcs.room.walls[cells[-1]] = 77
	for action: int in [0, 2, 5, 9]:
		for many: int in [1, 2, 5, 8]:
			for cell: Vector2i in [Vector2i(21, 21), Vector2i(23, 21), Vector2i(21, 23)]:
				var group: Array = []
				for k in many:
					group.append(_dwell(npcs, 100 + k, cell, action))
				for k in 14:
					for actor in group:
						actor.advance(0.1)
				var past := _outside(npcs, group, cells)
				check(past <= 0.0075, "ação %d, %d na célula %s: %.2f m fora da parede" % [action, many, cell, past])
				for actor in group:
					npcs.on_removed(actor.npc_id)
	app.queue_free()


## #1103: quem passou mal e dorme deita ao longo da casa; se a casa sai do mapa, o rumo dela não fica no corpo.
func test_the_bearing_of_the_bed_survives_an_illness_and_leaves_with_the_house() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.room.walls = {}
	for x in 3:
		npcs.room.walls[Vector2i(20 + x, 20)] = 77
	var cell := Vector2i(21, 20)
	var actor = _dwell(npcs, 100, cell, 0)
	npcs._apply_body(actor, {"pose": "vomit", "state": "vomiting", "label": ""})
	check(actor.get_meta("body_pose", "") != "", "passa mal")
	npcs.store.npcs[100].action = npcs.SLEEP
	npcs.on_changed(100, cell, cell, npcs.SLEEP)
	npcs._apply_body(actor, null)
	check(is_equal_approx(actor.rest_yaw, PI / 2.0), "dorme ao longo da casa: %s" % actor.rest_yaw)
	npcs.room.walls = {}
	npcs._refit_workers(npcs.cell_members.keys())
	check(is_nan(actor.rest_yaw) and not actor.has_meta("house_bed"), "sem a casa, sem o rumo dela")
	app.queue_free()


const CHILD := {"stage": "Child", "age": 9, "sex": "Female", "height_cm": 135}

## #1067: quem sobe pela parede onde está o poste do lampião (posto direto na casa, fora do nó `Dress`) passa por fora dele.
func test_the_climber_goes_around_the_lamp_post() -> void:
	NpcActor.frozen = false
	for form: Array in [["gable", 1, {}], ["flat", 1, {}], ["cottage", 2, {}], ["shed", 2, {}], ["hipped", 2, {}], ["gable", 1, CHILD], ["hipped", 2, CHILD]]:
		var scene := ClimbScene.new()
		scene.doors = [{"a": Vector2i(2, 3), "b": Vector2i(2, 4)}]
		scene.build(tree, form[0], form[1], Vector2i(6, 4))
		if not form[2].is_empty():
			scene.actor.apply_observable(form[2])
		var pole: Vector3 = (scene.house.get_node("LampPost") as Node3D).position
		var bulb: Vector3 = (scene.house.get_node("Lamp") as Node3D).position # #214: a altura é a do poste desenhado (ele cresceu)
		var worst := [0.0, ""]
		var seen := [0, 0, 0] # quadros medidos; dos quais, com os pés abaixo do lampião; e destes, na descida
		scene.play(Vector2(pole.x, 14), Vector2(0, 1), Vector2(pole.x, 11.5), func(name: String, i: int, k: int) -> bool:
			if k in [1, 2, 3, 9]:
				seen[0] += 1
				if scene.actor.power.climb.at.y < bulb.y:
					seen[1] += 1
					seen[2] += 1 if k == 9 else 0
				for part in ClipProbe.body_meshes(scene.actor):
					for p in ClipProbe.mesh_points(part.mesh):
						var q: Vector3 = part.global_transform * p
						var deep := 0.07 - q.distance_to(bulb)
						if q.y < bulb.y - 0.05:
							deep = maxf(deep, 0.03 - Vector2(q.x - pole.x, q.z - pole.z).length())
						if deep > worst[0]:
							worst[0] = deep
							worst[1] = "%s, %s, quadro %d" % [ClipProbe.part_label(scene.actor, part), name, i]
			return k > 9)
		check(seen[0] > 30 and seen[1] > 20 and seen[2] > 20, "%s: houve o que medir, e rente ao poste, subindo e descendo (%s)" % [form, seen])
		check(worst[0] <= 0.02, "%s: %.3f u dentro do poste (%s)" % [form, worst[0], worst[1]])
		var out: Array = scene.house.get_meta("roof").fronts
		check(out.all(func(box: AABB) -> bool: return box.end.y > 0.15), "%s: o degrau não empurra ninguém" % [form])
		scene.free_all()


## #1067: do levantamento por forma, só o poste, a lâmpada e a veneziana que passa da quina saem mais que `FLUSH`; esta também empurra quem sobe.
func test_the_climber_goes_around_the_shutter_past_the_corner() -> void:
	NpcActor.frozen = false
	for form: Array in [["cottage", 2], ["hipped", 2], ["loft", 2]]:
		var scene := ClimbScene.new()
		scene.build(tree, form[0], form[1], Vector2i(6, 4))
		var past: Array = (scene.house.get_meta("roof").fronts as Array).filter(func(box: AABB) -> bool: return box.end.x > 16.1 and box.size.z < 0.1)
		check(not past.is_empty(), "%s: há veneziana que passa da quina" % [form])
		var box: AABB = past[0]
		var side := clampf(box.get_center().z, 10.25, 13.75)
		var worst := [0.0, ""]
		var seen := [0]
		scene.play(Vector2(16, side), Vector2(1, 0), Vector2(13.5, side), func(name: String, i: int, k: int) -> bool:
			if k == 1 and i > 20 or k in [2, 3]:
				seen[0] += 1
				for part in ClipProbe.body_meshes(scene.actor):
					for p in ClipProbe.mesh_points(part.mesh):
						var q: Vector3 = part.global_transform * p
						var into := (q - box.position).min(box.end - q)
						var deep := minf(into.x, minf(into.y, into.z))
						if deep > worst[0]:
							worst[0] = deep
							worst[1] = "%s, %s, quadro %d" % [ClipProbe.part_label(scene.actor, part), name, i]
			return k > 3)
		check(seen[0] > 30, "%s: houve o que medir" % [form])
		check(worst[0] <= 0.02, "%s: %.3f u dentro da veneziana (%s)" % [form, worst[0], worst[1]])
		scene.free_all()


## #1128: em declive de 0, 10 e 20% o anel da mira e o do alcance ficam deitados no chão, e o da mira na altura do alvo.
func test_the_rings_lie_on_the_slope() -> void:
	for grade: float in [0.0, 0.1, 0.2]:
		var corners := PackedFloat32Array()
		for y in 31:
			for x in 31:
				corners.append(x * grade)
		Grid.use_hills(corners.to_byte_array(), 30, 30)
		var me := Grid.on_ground(Vector3(10.5, 0, 10.5))
		var aim := AimHighlight.new()
		tree.root.add_child(aim)
		aim.show_at("person", 3, aim.spot(Vector2.ZERO, Vector3(12.5, 0, 10.5), me.y, me))
		aim._process(0.1)
		check(absf(aim.position.y - Grid.lift_at(12.5, 10.5) - 0.05) < 0.001, "%d%%: o anel do alvo está na altura do alvo (%.2f)" % [grade * 100, aim.position.y])
		var body := Node3D.new()
		tree.root.add_child(body)
		body.position = me
		var reach := ReachRing.new()
		tree.root.add_child(reach)
		reach.show_around(body, 1.5)
		var landing := PowerLanding.new()
		tree.root.add_child(landing)
		landing.mark(Vector2i(10, 10), 0.0, func(at: Vector3) -> float: return Grid.lift_at(at.x, at.z))
		for ring: MeshInstance3D in [aim.ring, reach.ring, landing]:
			var radius: float = (ring.mesh as TorusMesh).outer_radius
			for k in 16:
				var rim := ring.global_transform * Vector3(cos(TAU * k / 16.0) * radius, 0, sin(TAU * k / 16.0) * radius)
				var over := rim.y - Grid.lift_at(rim.x, rim.z)
				check(over > 0.02 and over < 0.08, "%d%%: a beira do anel a %.3f do chão" % [grade * 100, over])
		var floor_at := me - Vector3(0, 0.6, 0) # o piso raso de uma gruta: reto, qualquer que seja a encosta em cima
		check(absf(aim.spot(Vector2.ZERO, Vector3(12.5, 0, 10.5), floor_at.y, floor_at).y - floor_at.y - 0.05) < 0.001, "%d%%: na gruta o anel fica no piso dela" % (grade * 100))
		for node in [aim, reach, body, landing]:
			node.free()
	Grid.clear_hills()


## #1099: quem observa em 3ª pessoa alguém dentro de casa não vê chuva nem neve no cômodo; sem chuva, nada se pergunta.
func test_it_does_not_rain_in_the_house_an_observer_sees_open() -> void:
	var app = await S.city_app(tree)
	var weather = app.world_view.weather
	var house: Dictionary = app.store.buildings.values()[0]
	var walls: AABB = app.world_view.buildings.nodes[house.id].get_meta("box")
	var id: int = app.world_view.npcs.nodes.keys()[0]
	app.world_view.npcs.nodes[id].position = Grid.to_world(house.cell) + Vector3(0, walls.position.y, 0)
	app.rig.mode = app.rig.THIRD
	app.follow(Registry.ref(Registry.PERSON, id)) # pela tela: o "seguir" da ficha
	for k in 60:
		app.rig._process(1.0 / 30.0)
	eq(Grid.to_cell(app.rig.target), house.cell, "a câmera seguiu a pessoa para dentro")
	app.rig.set_process(false)
	check(not app.stage.active, "a casa não entrou em foco: ele só observa")
	for kind: String in ["rain", "snow"]:
		app.stream.delta_applied.emit(O.delta({"climate": W.climate({"precipitation": kind})}))
		weather.follow(app.rig.target, 20.0, 1.0)
		check(weather.ratio > 0.0, "%s: cai" % kind)
		weather.shelter(app._open_house_box())
		eq(weather.room, walls, "%s: a casa em que está a pessoa seguida tem telhado para a gota" % kind)
		check(weather.roof.visible, "%s: e a gota morre nele" % kind)
	app.rig.target = Vector3(-40, 0, -40)
	eq(app._open_house_box(), AABB(), "na rua, nada")
	app.rig.target = Grid.to_world(house.cell)
	app.stream.delta_applied.emit(O.delta({"climate": W.climate({"precipitation": "none", "storm": false})}))
	weather.follow(app.rig.target, 20.0, 1.0)
	eq(app._open_house_box(), AABB(), "sem chuva, nem procura a casa")
	app.queue_free()
