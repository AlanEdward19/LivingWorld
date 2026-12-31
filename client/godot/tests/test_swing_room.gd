extends "res://tests/test_base.gd"
## #673 (AD-424): a ferramenta de quem trabalha não atravessa a cerca do quintal nem a parede do prédio, em nenhum instante do golpe
## (e antes dele, ao virar). Mede os vértices da ferramenta DESENHADA contra as bordas do lote, tiradas do que o motor mandou.

const Store := preload("res://Store/world_store.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const WorldView := preload("res://Scenes/world_view.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const House := preload("res://tests/test_interior_view.gd")
const Grips := preload("res://Scenes/npc_grips.gd")
const ClipProbe := preload("res://Scenes/clip_probe.gd")
const Grid := preload("res://Scenes/grid.gd")
const T := preload("res://tests/test_inspector.gd")
const O := preload("res://tests/observable_fixtures.gd")

const DIRS: Array[Vector2i] = [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]
## um ofício para cada ferramenta de cabo (`NpcLook.TRADE_WORDS`): enxada, machado, picareta, vara, pá de forno, lança, cajado, martelo
const TRADES := ["Lavrador", "Lenhador", "Mineiro", "Pescador", "Padeiro", "Guarda", "Monge", "Ferreiro"]
const BODIES := [
	{"lifeStage": "Adult", "ageYears": 34, "sex": "Male", "heightCm": 192},
	{"lifeStage": "Adult", "ageYears": 29, "sex": "Female", "heightCm": 150, "dominantEmotion": "fear"},
	{"lifeStage": "Elder", "ageYears": 82, "sex": "Male", "heightCm": 172, "mourning": true, "dominantEmotion": "grief"},
]
static var _seen_meshes: Dictionary = {}
const HOUSE := Rect2i(1, 1, 2, 2)
const SHED := Rect2i(1, 4, 2, 1) ## uma viela de uma célula entre a casa e o galpão
const CROFTS := [[Vector2i(3, 1), Vector2i(4, 1), Vector2i(3, 2), Vector2i(4, 2), Vector2i(3, 3), Vector2i(4, 3)], ## 2x3 encostado na casa
	[Vector2i(7, 1), Vector2i(7, 2), Vector2i(7, 3)], ## uma célula de largura: cerca dos dois lados
	[Vector2i(7, 6)]] ## uma célula só, cercada nos quatro lados
## #669: a ferraria e a taverna frente a frente, com uma viela de uma célula entre as fachadas, e outra de cada com a rua aberta
const FACADES := [[4, Rect2i(1, 1, 3, 3), Vector2i(2, 3), "Ferraria"], [5, Rect2i(1, 5, 3, 3), Vector2i(2, 5), "Taverna"],
	[6, Rect2i(7, 1, 3, 3), Vector2i(8, 3), "Taverna"], [7, Rect2i(7, 7, 3, 3), Vector2i(8, 7), "Ferraria"]]
const BY_WALL := [Vector2i(0, 1), Vector2i(2, 0), Vector2i(1, 3), Vector2i(2, 3), Vector2i(0, 4), Vector2i(1, 2), Vector2i(2, 1)] ## fora e dentro


static func _cells(rect: Rect2i) -> Array:
	var out: Array = []
	for y in rect.size.y:
		for x in rect.size.x:
			out.append(rect.position + Vector2i(x, y))
	return out


static func _json(cells: Array) -> Array:
	return cells.map(func(c: Vector2i) -> Dictionary: return {"x": c.x, "y": c.y})


static func _building(id: int, rect: Rect2i, croft: Array) -> Dictionary:
	return {"id": {"value": id}, "buildingTypeId": 3, "location": {"x": rect.position.x, "y": rect.position.y}, "orientation": 0, "floors": 1,
		"groundFootprint": _cells(rect).map(func(c: Vector2i) -> Dictionary: return {"cell": {"x": c.x - rect.position.x, "y": c.y - rect.position.y}, "material": 1}),
		"value": 100, "locationIsDerived": false, "lot": {"croft": _json(croft), "frontPath": [], "street": null}}


## As bordas que nada atravessa: [ponto a, ponto b] no chão, da cerca (na borda do quintal) e da parede (na aresta do prédio).
static func _edges() -> Array:
	var out: Array = []
	var owner := {}
	for cell in _cells(HOUSE):
		owner[cell] = 4
	for cell in _cells(SHED):
		owner[cell] = 5
	for croft: Array in CROFTS:
		for cell: Vector2i in croft:
			for dir in DIRS:
				if not croft.has(cell + dir) and not (owner.get(cell + dir, -1) == 4 and croft == CROFTS[0]):
					out.append(_line(cell, dir, 0.47))
	for cell: Vector2i in owner:
		for dir in DIRS:
			if owner.get(cell + dir, -1) != owner[cell]:
				out.append(_line(cell, dir, 0.5))
	return out


static func _line(cell: Vector2i, dir: Vector2i, at: float) -> Array:
	var middle := Vector2(cell) + Vector2(0.5, 0.5) + Vector2(dir) * at
	var along := Vector2(absi(dir.y), absi(dir.x)) * 0.5
	return [middle - along, middle + along]


func _view(places: Array, trade: String, body: Dictionary, toward: Vector3, buildings: Array = [], profession := 40) -> WorldView:
	var env := T.city()
	env.payload.bounds = {"x": 0, "y": 0, "width": 12, "height": 12}
	env.payload.buildings = [_building(4, HOUSE, CROFTS[0]), _building(5, SHED, CROFTS[1]), _building(6, Rect2i(10, 10, 1, 1), CROFTS[2])]
	if not buildings.is_empty():
		env.payload.buildings = buildings
	env.payload.livingState.processes = []
	env.payload.livingState.npcs = []
	for i in places.size():
		var seen := O.observable("P%d" % i, {"professionId": profession, "professionName": trade})
		seen.merge(body, true)
		env.payload.livingState.npcs.append({"id": {"value": 20 + i}, "location": {"x": places[i].x, "y": places[i].y}, "currentAction": 2,
			"city": {"value": "city-a"}, "observable": seen, "actionTarget": {"kind": "building", "id": "4"}})
	var store := Store.new()
	var view := WorldView.new()
	tree.root.add_child(view)
	view.set_process(false) # o teste anda os bonecos
	view.bind(store, ActionLabels.new())
	view.npcs.clock.rate = 1.0 / 3600.0 # 1×: o passo dentro da célula é o de uma pessoa
	view.npcs.building_point = func(_id: int) -> Vector3: return Vector3(6, 0, 6) + toward * 100.0
	store.apply_snapshot(env)
	return view


## Os vértices da peça, sem repetir (as peças são caixas e cilindros: o alcance é de um vértice).
static func _corners(mesh: Mesh) -> Array:
	if not _seen_meshes.has(mesh):
		var unique := {}
		for i in mesh.get_surface_count():
			for p: Vector3 in mesh.surface_get_arrays(i)[Mesh.ARRAY_VERTEX]:
				unique[p] = true
		_seen_meshes[mesh] = unique.keys()
	return _seen_meshes[mesh]


## Quanto (m) a ferramenta passa de alguma borda, vista do meio do corpo, e quanto (m) ela entra no chão.
static func _through(actor: Node3D, edges: Array) -> Array:
	var from := Vector2(actor.position.x, actor.position.z)
	var past := 0.0
	var low := 0.0
	if actor._tool == null or not actor._tool.visible:
		return [0.0, 0.0]
	for part in actor._tool.get_children():
		var xf: Transform3D = part.global_transform
		for p: Vector3 in _corners(part.mesh):
			var w := xf * p
			var at := Vector2(w.x, w.z)
			low = minf(low, w.y)
			for edge: Array in edges:
				var cross: Variant = Geometry2D.segment_intersects_segment(from, at, edge[0], edge[1])
				if cross != null:
					past = maxf(past, at.distance_to(cross))
	return [past * Grid.cell_meters, -low * Grid.cell_meters]


## A ponta do golpe desenhado (a da ferramenta na mão; sem ela, a palma), vista do corpo, em m.
static func _tip(actor) -> Vector3:
	var at: Vector3 = actor._tool.global_transform * Vector3(0, 0.45, 0) if actor._tool.visible else actor._rig._hands[1].global_transform * Vector3(0, -0.04, 0)
	return actor.global_transform.affine_inverse() * at * actor.scale.y * Grid.cell_meters


## Roda `seconds` desde a chegada e guarda o pior de cada pessoa; também o maior salto num quadro e se saiu da célula do motor.
func _sweep(places: Array, trade: String, body: Dictionary, toward: Vector3, worst: Dictionary, seconds := 2.8) -> void:
	NpcActor.frozen = false
	var view := _view(places, trade, body, toward)
	var edges := _edges()
	for id in view.npcs.nodes:
		view.npcs.nodes[id].set_detail(true)
	var t := 0.0
	var swung := {}
	var near := {}
	for id in view.npcs.nodes:
		var middle: Vector2 = Vector2(view.npcs.nodes[id].cell) + Vector2(0.5, 0.5)
		near[id] = edges.filter(func(e: Array) -> bool: return Geometry2D.get_closest_point_to_segment(middle, e[0], e[1]).distance_to(middle) < 1.8)
	while t < seconds:
		t += 0.05
		for id in view.npcs.nodes:
			var actor = view.npcs.nodes[id]
			var before: Vector3 = actor.position
			actor.advance(0.05)
			var seen := _through(actor, near[id])
			var tag := "%s na célula %s, alvo %s, corpo de %d cm" % [trade, actor.cell, toward, int(body.heightCm)]
			for k in 2:
				if float(seen[k]) > float(worst[["past", "low"][k]][0]):
					worst[["past", "low"][k]] = [seen[k], tag + " t=%.2f" % t]
			if actor.position.distance_to(before) > float(worst.jump[0]):
				worst.jump = [actor.position.distance_to(before), tag]
			if Grid.to_cell(actor.position) != actor.cell:
				worst.left = tag
			if actor._last_effective == "work" and (actor._tool.visible or actor.get("work_arc") == 2):
				var tip := _tip(actor) # o golpe desenhado
				swung.get_or_add(id, []).append(tip)
	for id in view.npcs.nodes:
		if not swung.has(id) or _span(swung[id]) < 0.1 and not Grips.stands(view.npcs.nodes[id]._tool_kind): # a lança e o cajado ficam em pé, apoiados
			worst.idle += "%s parado na célula %s" % [trade, view.npcs.nodes[id].cell]
		var hands := "%s %s" % [trade, view.npcs.nodes[id].cell]
		if view.npcs.nodes[id].get("work_arc") == 2 and not hands in worst.hands:
			worst.hands.append(hands)
		if view.npcs.nodes[id].get("work_arc") == 1 and not hands in worst.brief:
			worst.brief.append(hands)
	view.free()


## O golpe inteiro: a maior distância entre dois pontos por onde a ponta passou (#1111: medir do primeiro visto dependia da fase em que a pessoa nasceu).
static func _span(tips: Array) -> float:
	var most := 0.0
	for i in tips.size():
		for k in range(i + 1, tips.size()):
			most = maxf(most, tips[i].distance_to(tips[k]))
	return most


static func _none() -> Dictionary:
	return {"past": [0.0, ""], "low": [0.0, ""], "jump": [0.0, ""], "left": "", "idle": "", "hands": [], "brief": []}


func _expect_clear(worst: Dictionary, what: String) -> void:
	check(float(worst.past[0]) < 0.005, "a ferramenta passa %.1f cm %s: %s" % [float(worst.past[0]) * 100.0, what, worst.past[1]])
	check(float(worst.low[0]) < ClipProbe.CONTACT_M, "a ferramenta entra %.1f cm no chão: %s" % [float(worst.low[0]) * 100.0, worst.low[1]])
	check(float(worst.jump[0]) < 0.06, "ninguém salta (%.2f célula num quadro): %s" % worst.jump)
	eq(worst.left, "", "fica na célula do motor")
	eq(worst.idle, "", "todos golpeiam")
	check(worst.hands.all(func(t: String) -> bool: return t in ["Pescador (7, 6)", "Guarda (7, 6)", "Monge (7, 6)"]),
		"só a vara, a lança e o cajado, no cercado de uma célula só, ficam de lado: %s" % [worst.hands])
	eq(worst.brief.filter(func(t: String) -> bool: return t.begins_with("Lavrador") and not t.ends_with("(7, 6)")), [], "no quintal o lavrador golpeia inteiro")


func test_no_long_tool_crosses_any_fenced_edge_during_the_whole_swing() -> void:
	var worst := _none()
	var places: Array = []
	for croft in CROFTS:
		places.append_array(croft)
	for trade in TRADES:
		for i in BODIES.size():
			for dir in DIRS:
				_sweep(places, trade, BODIES[i], Vector3(dir.x, 0, dir.y), worst)
	_expect_clear(worst, "da cerca")


func test_no_long_tool_enters_a_building_wall_from_either_side() -> void:
	var worst := _none()
	for trade in TRADES:
		for dir in DIRS:
			_sweep(BY_WALL, trade, BODIES[0], Vector3(dir.x, 0, dir.y), worst)
	_expect_clear(worst, "da parede")


func test_no_long_tool_enters_the_wall_of_the_room_it_works_in() -> void:
	NpcActor.frozen = false
	var past := [0.0, ""]
	var low := [0.0, ""]
	var info: Dictionary = House.new()._info()
	info.occupants = []
	for i in 9:
		if i != 4: # a do meio é a escada
			info.occupants.append({"npc": {"value": 50 + i}, "floor": {"value": 0}, "localCell": {"x": i % 3, "y": i / 3}, "action": 2})
	for kind in ["hoe", "axe", "pick", "rod", "peel", "spear", "staff", "hammer"]:
		var view := InteriorView.new()
		tree.root.add_child(view)
		view.show_interior(info, Vector2i(10, 10), ActionLabels.new())
		view.set_occupants(info.occupants)
		for id in view.occupant_nodes:
			view.occupant_nodes[id]._set_tool_kind(kind)
		view.set_occupants(info.occupants)
		var edges: Array = []
		for box: AABB in view.wall_boxes():
			var a := Vector2(box.position.x, box.position.z)
			var b := Vector2(box.end.x, box.end.z)
			edges.append_array([[a, Vector2(b.x, a.y)], [Vector2(b.x, a.y), b], [b, Vector2(a.x, b.y)], [Vector2(a.x, b.y), a]])
		eq(edges.size(), (12 - 1) * 4, "as paredes da sala entram na conta: 12 arestas menos a da porta, 4 lados")
		for step in 56:
			for id in view.occupant_nodes:
				var actor = view.occupant_nodes[id]
				actor.advance(0.05)
				var seen := _through(actor, edges)
				var tag := "%s, pessoa %d, t=%.2f" % [kind, id, step * 0.05]
				if float(seen[0]) > float(past[0]):
					past = [seen[0], tag]
				if float(seen[1]) > float(low[0]):
					low = [seen[1], tag]
		view.free()
	check(float(past[0]) < 0.005, "a ferramenta entra %.1f cm na parede da sala: %s" % [float(past[0]) * 100.0, past[1]])
	check(float(low[0]) < ClipProbe.CONTACT_M, "e %.1f cm no chão: %s" % [float(low[0]) * 100.0, low[1]])


func test_a_fence_that_appears_turns_who_is_already_working_and_the_player_keeps_the_spot() -> void:
	NpcActor.frozen = false
	var view := _view([Vector2i(7, 3), Vector2i(7, 2)], "Lavrador", BODIES[0], Vector3(0, 0, 1))
	var ground = view.ground
	var fences: Dictionary = ground.fences
	ground.fences = {}
	view.npcs.use_edges(ground)
	var actor = view.npcs.nodes[20]
	check(is_nan(actor.work_yaw), "sem cerca nem parede em volta, livre como antes")
	view.npcs.nodes[21].driven = true
	var stood: Vector3 = view.npcs.nodes[21].position
	ground.fences = fences
	view.npcs.use_edges(ground)
	check(not is_nan(actor.work_yaw) and cos(actor.work_yaw) < 0.7, "a cerca nasceu à frente dele: vira para dentro (%.2f)" % actor.work_yaw)
	eq(view.npcs.nodes[21].position, stood, "o corpo do jogador só vira, não sai de onde o motor o pôs")
	view.free()


## #653/#660: o mundo seguro (a conversa) não tira do lugar nem vira quem já trabalha junto da cerca; quem ainda ia para o lugar espera em
## pé, sem a ferramenta no ar, e chega quando o mundo volta a andar.
func test_with_the_world_held_who_works_stays_put_and_turned() -> void:
	NpcActor.frozen = false
	var one_x := 1.0 / 3600.0
	var view := _view([Vector2i(7, 3)], "Lavrador", BODIES[0], Vector3(0, 0, 1))
	var actor = view.npcs.nodes[20]
	actor.set_detail(true)
	NpcActor.world_rate = one_x * 0.001
	actor.set_spread(actor.spread + Vector3(0.2, 0, 0), 1.0) # um passo dentro da célula ainda por andar
	for i in 30:
		actor.advance(1.0 / 60.0) # direto no boneco: o LOD da pose do renderizador depende da câmera que houver
	check(actor.is_moving(), "o passo ficou no meio")
	eq(actor._last_effective, "idle", "no meio do passo: de pé, sem golpear fora do lugar")
	NpcActor.world_rate = one_x
	view.npcs._respread(actor.cell)
	for i in 300:
		actor.advance(1.0 / 60.0)
	check(not actor.is_moving() and actor._last_effective == "work", "o mundo anda: chegou e trabalha (%s)" % actor._last_effective)
	NpcActor.world_rate = one_x * 0.001
	var at: Vector3 = actor.position
	for i in 120:
		actor.advance(1.0 / 60.0)
	eq(actor.position, at, "mundo seguro: não sai do lugar")
	eq(actor._last_effective, "work", "e segue no trabalho")
	check(not is_nan(actor.work_yaw) and absf(angle_difference(actor.rotation.y, actor.work_yaw)) < NpcActor.WORK_ALIGNED, "virado para onde o golpe cabe (%.2f / %.2f)" % [actor.rotation.y, actor.work_yaw])
	NpcActor.world_rate = 0.0
	view.free()


## #673/#669: a bigorna, os tonéis e os caixotes encostados na fachada também são obstáculo; e o ferreiro e o taverneiro, ao lado dos
## deles, seguem com a ferramenta na mão. O ofício do prédio chega depois da planta (as fatias da entrada): quem já trabalha confere de novo.
func test_no_tool_enters_a_facade_prop_and_the_owner_beside_it_keeps_the_tool() -> void:
	NpcActor.frozen = false
	var buildings: Array = []
	for plan: Array in FACADES:
		var b := _building(plan[0], plan[1], [])
		for entry: Dictionary in b.groundFootprint:
			if Vector2i(int(entry.cell.x), int(entry.cell.y)) + (plan[1] as Rect2i).position == plan[2]:
				entry.material = 2
		buildings.append(b)
	var places: Array = []
	for x in 3:
		for at in [Vector2i(1, 4), Vector2i(7, 4), Vector2i(7, 6)]:
			places.append(at + Vector2i(x, 0))
	var past := [0.0, ""]
	var stale := 0.0
	for who: Array in [["Ferreiro", 40], ["Taverneiro", 40], ["Taverneiro", 41], ["Taverneiro", 42], ["Taverneiro", 43], ["Lavrador", 40], ["Guarda", 40]]:
		for dir in DIRS:
			var view := _view(places, who[0], BODIES[0], Vector3(dir.x, 0, dir.y), buildings, who[1])
			for id in view.npcs.nodes:
				view.npcs.nodes[id].set_detail(true)
			var before := {}
			for id in view.npcs.nodes:
				before[id] = [view.npcs.nodes[id].work_yaw, view.npcs.nodes[id].spread]
			for plan: Array in FACADES:
				view.store.building_states[plan[0]] = {"function": "workplace", "location_type_name": plan[3], "type_name": plan[3]}
			view.store.building_states_changed.emit(FACADES.map(func(p: Array) -> int: return p[0]))
			view.npcs.refit_near_posts()
			check(view.buildings.posts.moved.is_empty(), "a mudança foi conferida")
			for id in view.npcs.nodes:
				stale += absf(angle_difference(before[id][0], view.npcs.nodes[id].work_yaw)) + (before[id][1] as Vector3).distance_to(view.npcs.nodes[id].spread)
			var edges: Array = []
			for plan: Array in FACADES:
				var rects: Array = view.buildings.posts.props.get(plan[0], [])
				check(not rects.is_empty(), "%s %d tem enfeite no chão" % [plan[3], plan[0]])
				for rect: Rect2 in rects:
					var a := rect.position
					var b := rect.end
					edges.append_array([[a, Vector2(b.x, a.y)], [Vector2(b.x, a.y), b], [b, Vector2(a.x, b.y)], [Vector2(a.x, b.y), a]])
				for cell in _cells(plan[1]):
					for d in DIRS:
						if not (plan[1] as Rect2i).has_point(cell + d):
							edges.append(_line(cell, d, 0.5))
			var held := {}
			for step in 56:
				for id in view.npcs.nodes:
					var actor = view.npcs.nodes[id]
					actor.advance(0.05)
					var seen := _through(actor, edges)
					if float(seen[0]) > float(past[0]):
						past = [seen[0], "%s %d na célula %s, alvo %s, t=%.2f" % [who[0], who[1], actor.cell, dir, step * 0.05]]
					if actor._tool.visible:
						held[id] = true
			for id in view.npcs.nodes:
				if who[0] in ["Ferreiro", "Taverneiro", "Lavrador"]:
					check(held.has(id), "%s %d (%s) de mãos vazias na célula %s, alvo %s" % [who[0], who[1], view.npcs.nodes[id]._tool_kind, view.npcs.nodes[id].cell, dir])
			view.free()
	check(float(past[0]) < 0.005, "a ferramenta entra %.1f cm no enfeite ou na parede: %s" % [float(past[0]) * 100.0, past[1]])
	check(stale > 0.1, "o enfeite que chega depois da planta muda a posição de alguém (%.2f)" % stale)


## #592: o tronco da criança gira no quadril dela, mais baixo que o do adulto: o alcance medido é o da ferramenta desenhada na mão de cada um.
func test_the_measured_reach_is_the_one_of_the_drawn_tool_in_the_adult_and_in_the_child() -> void:
	NpcActor.frozen = false
	for stage in ["adult", "child"]:
		var actor := NpcActor.new()
		actor.setup(3, Vector2i.ZERO, 2, ActionLabels.new()) # trabalhando
		actor.spec = {"stage": stage, "female": false, "tool": "hoe"}
		tree.root.add_child(actor)
		actor._apply_style()
		actor.set_detail(true)
		actor._set_tool_kind("hoe")
		var ahead := 0.0
		for i in 80:
			actor.advance(0.05)
			var into: Transform3D = actor.global_transform.affine_inverse()
			for part in actor._tool.get_children() if actor._tool != null and actor._tool.visible else []:
				for p: Vector3 in _corners(part.mesh):
					ahead = maxf(ahead, (into * part.global_transform * p).z)
		check(ahead > 0.2, "%s: a enxada foi à frente (%.2f)" % [stage, ahead])
		check(absf(actor.swing().full.end.y - ahead) < 0.012, "%s: medido %.3f, desenhado %.3f" % [stage, actor.swing().full.end.y, ahead])
		actor.free()
