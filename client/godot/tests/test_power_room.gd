extends "res://tests/test_base.gd"
## #692 (revisão do #698, item 6): nas poses de poder nenhuma parte do corpo entra em parede, telhado, cerca ou poste, no chão, voando junto da
## fachada, de encontro a ela e por cima do telhado; e o fio prende na borda do prédio. A conferência é da malha desenhada (`clip_probe.gd`).

const Room := preload("res://Scenes/power/power_room.gd")
const Poses := preload("res://Scenes/power/power_poses.gd")
const PowerDirector := preload("res://Scenes/power/power_director.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ClipProbe := preload("res://Scenes/clip_probe.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Buildings := preload("res://Scenes/render/building_renderer.gd")
const Grid := preload("res://Scenes/grid.gd")

const BODY_GAP := 0.2 ## `player_body.RADIUS`: o motor não deixa o centro do corpo chegar mais perto da parede que isto
const CLIP_M := 0.02 ## m além da tolerância de contato do detector


func _house(cells: Array, floors: int = 2) -> Node3D:
	var made := Buildings.new()
	tree.root.add_child(made)
	var footprint: Array = cells.map(func(c: Vector2i) -> Dictionary: return {"cell": c, "material": 1})
	var node: Node3D = made.make_building({"id": 5, "cell": Vector2i(10, 10), "floors": floors, "type": 0, "footprint": footprint, "walls": [], "doors": []}, {})
	made.add_child(node)
	return node


func _block(size: Vector2i) -> Array:
	var out: Array = []
	for y in size.y:
		for x in size.x:
			out.append(Vector2i(x, y))
	return out


func _actor() -> Node3D:
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(1, Vector2i(0, 0), 5, ActionLabels.new(), {})
	actor.apply_observable({"stage": "Adult", "age": 34, "sex": "Male", "height_cm": 185})
	actor.driven = true
	actor.advance(0.05)
	return actor


func test_the_solids_of_a_building_follow_its_plan() -> void:
	eq(Room.strips({Vector2i(0, 0): 1, Vector2i(1, 0): 1, Vector2i(0, 1): 1, Vector2i(1, 1): 1}), [Rect2i(0, 0, 2, 2)] as Array[Rect2i], "a casa retangular é um bloco")
	var ell := _house(_block(Vector2i(4, 2)) + [Vector2i(0, 2), Vector2i(0, 3)])
	var free := Vector3(12.5, 0.5, 12.5) # o recuo do L: rua
	check(not Room.solids_of(ell).any(func(solid: Array) -> bool: return solid[1] == Room.SQUARE and (solid[0] as AABB).has_point(free)), "o recuo de um prédio em L não é parede")
	eq(Room.push(free, [[free, free, 0.1]], Room.solids_of(ell)), Vector3.ZERO, "e quem está nele não é empurrado")
	ell.get_parent().free()


## O telhado contra o qual o corpo se mede é o desenhado: cada vértice da malha dele está na superfície do sólido.
func test_the_solid_roof_is_the_one_on_screen() -> void:
	for size in [Vector2i(6, 3), Vector2i(3, 6), Vector2i(4, 4)]:
		var made := Buildings.new()
		made.merged = false
		tree.root.add_child(made)
		var plan: Array = _block(size).map(func(c: Vector2i) -> Dictionary: return {"cell": c, "material": 1})
		var house: Node3D = made.make_building({"id": 5, "cell": Vector2i(10, 10), "floors": 1, "type": 0, "footprint": plan, "walls": [], "doors": []}, {})
		made.add_child(house)
		var solid: Array = Room.solids_of(house).filter(func(one: Array) -> bool: return one[1] == Room.ROOF)[0]
		var ridge: MeshInstance3D = house.get_node("Roof")
		for face in Room.slopes(ridge.mesh, ridge.global_transform):
			for p in face.points:
				check(absf(Room._top(solid, p, p) - p.y) < 0.01, "%s: o vértice %s está na água do telhado (%.2f)" % [size, p, Room._top(solid, p, p)])
		made.free()


## O corpo inteiro, pelo caminho do jogo (diretor, pose, ator), em cada pose e rumo junto da parede.
func test_no_pose_puts_the_body_into_a_wall() -> void:
	NpcActor.frozen = false
	var house := _house(_block(Vector2i(6, 6)))
	var walls: Array = Room.solids_of(house).filter(func(solid: Array) -> bool: return solid[1] == Room.SQUARE).map(func(solid: Array) -> Dictionary: return ClipProbe.wall_box(solid[0]))
	var bare: Array = Room.solids_of(house).filter(func(solid: Array) -> bool: return solid[1] == Room.SQUARE).map(func(solid: Array) -> Dictionary: return ClipProbe.wall_box(solid[2]))
	var flat := func(_p: Vector3) -> float: return NAN
	var worst := {}
	for name in Poses.NAMES:
		for step_ in 8:
			var actor := _actor()
			var body := preload("res://Scenes/power/power_body.gd").new(actor)
			actor.power = body
			actor.position = Vector3(10.0 - BODY_GAP - 0.03, 0, 13.0)
			actor.rotation.y = step_ * TAU / 8.0
			body.solids = Room.around(actor.position, 2.2, {5: house})
			body.lift = 1.0 if name in Poses.AIRBORNE else 0.0
			var shown: String = "hover" if name in ["fly", "glide"] and body.cramped(name) else ("" if name == "dash" and body.cramped(name) else name)
			body.strike_pose(shown, true)
			for i in 30:
				body.step(0.034)
				actor.advance(0.034)
				# sem pose de poder é o corpo comum: a parede dele é a lisa, sem a folga das molduras que as poses guardam
				var r := ClipProbe.probe(actor, flat, walls if shown != "" else bare)
				if i >= 2 and float(r.box_m) > float(worst.get(name, [0.0])[0]):
					worst[name] = [float(r.box_m), r.box_part, step_, i]
			actor.free()
	for name in worst:
		check(worst[name][0] <= CLIP_M, "%s: %.1f cm dentro da parede (%s, rumo %d, quadro %d)" % [name, worst[name][0] * 100.0, worst[name][1], worst[name][2], worst[name][3]])
	house.get_parent().free()


## Voando de encontro à parede, ao longo dela e por cima do telhado, com o motor parando o centro do corpo a BODY_GAP.
func test_flying_beside_into_and_over_a_house_never_enters_it() -> void:
	NpcActor.frozen = false
	var house := _house(_block(Vector2i(6, 6)))
	var top: float = house.get_meta("roof").base
	var walls: Array = Room.solids_of(house).filter(func(solid: Array) -> bool: return solid[1] == Room.SQUARE).map(func(solid: Array) -> Dictionary: return ClipProbe.wall_box(solid[0]))
	for part in house.find_children("Roof", "MeshInstance3D", true, false):
		check(part.mesh != null, "o telhado está desenhado")
	var flights := {"de encontro": [Vector3(6, 1.0, 13), Vector3(10.0 - BODY_GAP, 1.0, 13)], "ao longo": [Vector3(10.0 - BODY_GAP, 1.0, 9), Vector3(10.0 - BODY_GAP, 1.0, 17)],
		"na quina": [Vector3(8, 1.0, 8), Vector3(10.0 - BODY_GAP, 1.0, 10.0 - BODY_GAP)], "por cima": [Vector3(7, top + 0.15, 13), Vector3(19, top + 0.15, 13)]}
	for name in flights:
		var layer := PowerLayer.new()
		layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string("res://tests/fixtures/power_presentation.json")))
		tree.root.add_child(layer)
		layer.process_mode = Node.PROCESS_MODE_DISABLED
		var director := PowerDirector.new(layer)
		director.solids_of = func(at: Vector3, reach: float) -> Array: return Room.around(at, reach, {5: house})
		var actor := _actor()
		var from: Vector3 = flights[name][0]
		var to: Vector3 = flights[name][1]
		actor.position = Vector3(from.x, 0, from.z)
		actor.rotation.y = atan2(to.x - from.x, to.z - from.z)
		var power := {"manifested": true, "form": "", "charge": 0.0, "energy": 5.0, "energy_max": 9.0, "casts": [], "air": {"kind": "flight", "height": from.y * Grid.cell_meters, "start": 0.0, "end": 0.0, "apex": 0.0}}
		director.observe(1, actor, power, 0.0)
		actor.power.lift = from.y / actor.scale.y
		var worst := 0.0
		var where := ""
		var poses := {}
		for i in 150:
			var step_ := (Vector3(to.x, 0, to.z) - actor.position).limit_length(4.0 / 30.0)
			actor.position += step_
			director.step(1.0 / 30.0, i * 33.0)
			actor.advance(1.0 / 30.0)
			poses[actor.power.pose] = true
			var r := ClipProbe.probe(actor, func(_p: Vector3) -> float: return NAN, walls)
			var deep := maxf(float(r.box_m), _in_roof(actor, house))
			if deep > worst:
				worst = deep
				where = "%s, quadro %d, pose %s" % [r.box_part if float(r.box_m) >= deep else "telhado", i, actor.power.pose]
		check(poses.has("fly"), "%s: voa (%s)" % [name, poses.keys()])
		check(worst <= CLIP_M, "%s: %.1f cm dentro (%s)" % [name, worst * 100.0, where])
		check(Vector2(actor.position.x - to.x, actor.position.z - to.z).length() < 0.01, "%s: a posição do motor não muda" % name)
		director.clear()
		actor.free()
		layer.free()
	house.get_parent().free()


## O quanto a malha do corpo entra na água do telhado (m), pela altura do prisma sob cada ponto.
func _in_roof(actor: Node3D, house: Node3D) -> float:
	var deep := 0.0
	for solid in Room.solids_of(house):
		if solid[1] == Room.SQUARE:
			continue
		var box: AABB = solid[0]
		for part in ClipProbe.body_meshes(actor):
			var xf: Transform3D = part.global_transform
			if not (xf * part.mesh.get_aabb()).intersects(box):
				continue
			for p in ClipProbe.mesh_points(part.mesh):
				var w: Vector3 = xf * p
				if box.has_point(w): # o que falta para sair pelo lado mais perto
					var side := minf(minf(w.x - box.position.x, box.end.x - w.x), minf(w.z - box.position.z, box.end.z - w.z))
					deep = maxf(deep, minf(Room._top(solid, w, w) - w.y, side) * Grid.cell_meters)
	return maxf(0.0, deep - ClipProbe.CONTACT_M)


func test_fences_and_posts_count_as_walls() -> void:
	var room := preload("res://Scenes/render/swing_room.gd").new()
	room.fences[Vector2i(5, 5)] = 1 # cerca do lado +x
	var solids: Array = Room.around(Vector3(5.5, 0, 5.5), 1.0, {}, room)
	eq(solids.size(), 1, "a cerca está em volta")
	var home := Vector3(5.7, 0, 5.5)
	var out := Room.push(home, [[home, home + Vector3(0.5, 0.3, 0), 0.05]], solids)
	check(out.x < -0.2, "a mão que a atravessaria volta (%s)" % out)
	eq(Room.push(home, [[home + Vector3(0, 1, 0), home + Vector3(0.5, 1, 0), 0.05]], solids), Vector3.ZERO, "por cima dela passa")


func test_the_thread_holds_the_edge_of_the_building_and_not_its_middle() -> void:
	var house := _house(_block(Vector2i(6, 4)), 3)
	var top: float = house.get_meta("roof").base
	for path in [[Vector3(7, 1, 12), Vector3(18, 0, 7)], [Vector3(13, 1, 8), Vector3(13, 0, 6)], [Vector3(18, 1, 16), Vector3(8, 0, 16)]]:
		var at: Vector3 = Room.thread({5: house}, 5, path).at
		var box := AABB(Vector3(10, 0, 10), Vector3(6, top, 4))
		check(not box.has_point(at) and box.grow(0.25).has_point(at), "na borda, por fora (%s)" % at)
		check(at.y > top - 0.1, "no alto da parede")
		for from in path:
			check(box.intersects_segment(from, at) == null, "sem o fio atravessar o prédio (de %s a %s)" % [from, at])
	eq(Room.thread({}, 5, [Vector3.ZERO]), {}, "prédio fora da cena")
	house.get_parent().free()


## Revisão do #698, D3: o ponto que o motor escolheu pode ficar do outro lado da quina: o fio inteiro, em todo o balanço, fica por fora do prédio
## (o próprio e o vizinho), pelo caminho do jogo (diretor, corpo, efeito).
func test_the_whole_thread_stays_out_of_the_building_during_the_swing() -> void:
	NpcActor.frozen = false
	var tall := _house(_block(Vector2i(10, 10)), 3)
	var top: float = tall.get_meta("roof").base
	var metres: float = top * Grid.cell_meters
	for swing in [[Vector2(15.0, 9.0), Vector2i(22, 7), Vector2(20.0, 14.0)], [Vector2(15.0, 9.0), Vector2i(9, 7), Vector2(10.0, 14.0)],
			[Vector2(9.0, 15.0), Vector2i(7, 22), Vector2(14.0, 20.0)], [Vector2(12.0, 8.5), Vector2i(18, 8), Vector2(15.0, 10.0)]]:
		var layer := PowerLayer.new()
		layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string("res://tests/fixtures/power_presentation.json")))
		tree.root.add_child(layer)
		layer.process_mode = Node.PROCESS_MODE_DISABLED
		var director := PowerDirector.new(layer)
		director.thread_of = func(id: int, path: Array, wish: Variant) -> Dictionary: return Room.thread({5: tall}, id, path, wish)
		var actor := _actor()
		actor.position = Vector3(swing[0].x, 0, swing[0].y)
		var land := Grid.to_world(swing[1])
		var air := {"kind": "tether", "height": 0.0, "start": 1000.0, "end": 2500.0, "apex": metres / 2.0, "anchor": 5, "from_height": 0.0,
			"hold": {"x": swing[2].x, "z": swing[2].y, "y": metres}, "to": swing[1], "route": []}
		director.observe(1, actor, {"manifested": true, "form": "", "charge": 0.0, "energy": 1.0, "energy_max": 1.0, "air": air, "casts": [
			{"effect": "fio-seda", "start": 1000, "duration": 1500.0, "release": 0.0, "hit": 0.0, "hit_at": null, "target": -1, "cell": swing[1], "has_cell": true}]}, 1000.0)
		var box := AABB(Vector3(10, 0, 10), Vector3(10, top, 10))
		var seen := 0
		for i in 88:
			var t := i / 90.0
			actor.position = Vector3(swing[0].x, 0, swing[0].y).lerp(land, t)
			director.step(1.0 / 60.0, 1000.0 + i * 1000.0 / 60.0)
			actor.advance(1.0 / 60.0)
			layer.advance(1.0 / 60.0)
			if layer.active() == 0:
				continue
			seen += 1
			var fx = layer._live[0]
			check(box.intersects_segment(fx.from, fx.to) == null, "%s, quadro %d: o fio atravessa o prédio (%s a %s)" % [swing, i, fx.from, fx.to])
			if i == 0:
				check(box.grow(0.25).has_point(fx.to), "%s: preso no prédio (%s)" % [swing, fx.to])
		check(seen > 80, "%s: e fica à vista até o pouso (%d quadros)" % [swing, seen])
		director.clear()
		actor.free()
		layer.free()
	tall.get_parent().free()


## Levado para onde nenhum ponto serviria (o outro lado do prédio), o fio se solta: não fica atravessado na casa.
func test_a_thread_that_loses_its_line_lets_go() -> void:
	NpcActor.frozen = false
	var tall := _house(_block(Vector2i(10, 10)), 3)
	var layer := PowerLayer.new()
	layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string("res://tests/fixtures/power_presentation.json")))
	tree.root.add_child(layer)
	layer.process_mode = Node.PROCESS_MODE_DISABLED
	var director := PowerDirector.new(layer)
	director.thread_of = func(id: int, path: Array, wish: Variant) -> Dictionary: return Room.thread({5: tall}, id, path, wish)
	var actor := _actor()
	actor.position = Vector3(15, 0, 8.5)
	director.observe(1, actor, {"manifested": true, "form": "", "charge": 0.0, "energy": 1.0, "energy_max": 1.0,
		"air": {"kind": "tether", "height": 0.0, "start": 1000.0, "end": 9000.0, "apex": 1.0, "anchor": 5, "hold": null, "to": Vector2i(17, 8), "route": []},
		"casts": [{"effect": "fio-seda", "start": 1000, "duration": 8000.0, "release": 0.0, "hit": 0.0, "hit_at": null, "target": -1, "cell": Vector2i(17, 8), "has_cell": true}]}, 1000.0)
	for i in 60:
		if i == 20:
			eq(layer.active(), 1, "do lado certo, o fio está preso")
			actor.position = Vector3(15, 0, 21.5)
		director.step(1.0 / 60.0, 1000.0 + i * 16.0)
		actor.advance(1.0 / 60.0)
		layer.advance(1.0 / 60.0)
		if i >= 20:
			eq(layer.active(), 0, "sem linha livre, some já no quadro %d da perda, sem cruzar a parede apagando" % (i - 20))
			eq(layer.draws(), 0, "e nada dele fica desenhado")
	# e o que se apaga porque o uso acabou também não cruza a parede enquanto apaga
	actor.position = Vector3(15, 0, 8.5)
	var fading: int = layer.play("fio-seda", {"from": Vector3(15, 1, 8.5), "to": Vector3(15, 2, 9.9), "actor": actor, "loop": true, "solids": Room.solids_of(tall)})
	layer.advance(1.0 / 60.0)
	layer.stop(fading)
	layer.advance(1.0 / 60.0)
	eq(layer.active(), 1, "solto do lado livre, apaga aos poucos")
	actor.position = Vector3(15, 0, 21.5)
	layer.advance(1.0 / 60.0)
	eq(layer.active(), 0, "e some se a linha passar a cruzar")
	director.clear()
	actor.free()
	layer.free()
	tall.get_parent().free()
