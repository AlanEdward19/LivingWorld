extends "res://tests/test_base.gd"
## #845: casa geminada. O que se desenha de um prédio (telhado, viga, veneziana, rodapé, andaime) acaba na parede do lado colado a outro.
## As vilas são sorteadas aqui (seed fixa; larguras, fundos, andares, formas, frentes nos quatro rumos), sem depender da planta do motor.

const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const Forms := preload("res://Scenes/render/house_forms.gd")
const Grid := preload("res://Scenes/grid.gd")
const NpcLook := preload("res://Scenes/npc_look.gd")
const WorldStore := preload("res://Store/world_store.gd")

const DIRS: Array[Vector2i] = [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]
const SLACK := 0.001 ## unidades: encostar na linha da parede não é entrar
const HOME := {"function": "dwelling", "type_name": "Casa", "residents": [1], "lit": false}
const TRADES: Array[String] = ["Ferraria", "Padaria", "Mercado", "Taverna", "Fazenda", "Pedreira", "Templo", "Oficina"]


## Um prédio do motor: planta `size` a partir de `lo` (`notch` = sem um canto), paredes nas arestas e uma porta na fachada `front`.
## `edged` falso = servidor antigo, a parede é a célula.
static func _house(id: int, lo: Vector2i, size: Vector2i, floors: int, front: Vector2i, door := 1, material := 1, type := -1, notch := false, edged := true) -> Dictionary:
	var cells := {}
	for y in size.y:
		for x in size.x:
			if not (notch and x < 2 and y < 2):
				cells[Vector2i(x, y)] = true
	var fronts: Array = cells.keys().filter(func(c: Vector2i) -> bool: return not cells.has(c + front))
	var door_cell: Vector2i = fronts[door % fronts.size()]
	var foot: Array = []
	var walls: Array = []
	var doors: Array = []
	for c: Vector2i in cells:
		var border := false
		for dir in DIRS:
			if cells.has(c + dir):
				continue
			border = true
			var edge := {"a": c.min(c + dir), "b": c.max(c + dir), "material": material}
			if c == door_cell and dir == front:
				doors.append(edge)
			else:
				walls.append(edge)
		foot.append({"cell": c, "material": 3 if edged or not border else (2 if c == door_cell else material)})
	var info := {"id": id, "type": type, "cell": lo, "floors": floors, "orientation": 0, "footprint": foot, "value": 0}
	if edged:
		info.walls = walls
		info.doors = doors
	return info


static func _store(infos: Array, states: Dictionary = {}) -> RefCounted:
	var store := WorldStore.new()
	store.kind = "City"
	for info in infos:
		store.buildings[info.id] = info
		store.building_states[info.id] = states.get(info.id, HOME)
	return store


## Quarteirões de `per_row` casas em fila, de costas para outra fila: quase todas geminadas de lado, muitas também de fundos, umas tocando
## a vizinha só pela quina. `turned` = os mesmos quarteirões com a rua no outro sentido.
static func _town(town_seed: int, blocks: int, per_row: int, everything: bool) -> RefCounted:
	var rng := RandomNumberGenerator.new()
	rng.seed = town_seed
	var infos: Array = []
	var states := {}
	for block in blocks:
		var turned := block % 2 == 1
		for up: bool in [true, false]:
			var u := rng.randi_range(0, 3)
			for i in per_row:
				var id := infos.size() + 1
				var width := rng.randi_range(3, 8)
				var depth := rng.randi_range(3, 8)
				var back := rng.randi_range(0, 1) if rng.randf() < 0.3 else 0
				var w := block * 24 + (back if up else -back - depth)
				var lo := Vector2i(w + 400, u) if turned else Vector2i(u, w)
				var size := Vector2i(depth, width) if turned else Vector2i(width, depth)
				var way := 1 if up else -1
				var trade := everything and rng.randf() < 0.3
				var odd := rng.randf() if everything else 1.0
				infos.append(_house(id, lo, size, rng.randi_range(1, 3), Vector2i(way, 0) if turned else Vector2i(0, way), rng.randi_range(0, 7),
					rng.randi_range(0, 1), 2 if trade else -1, odd < 0.08 and mini(width, depth) >= 4, odd < 0.92))
				if trade:
					states[id] = {"function": "workplace", "location_type_name": TRADES[rng.randi() % TRADES.size()], "workers": [1], "closed": rng.randf() < 0.3}
				u += width + (0 if rng.randf() < 0.8 else rng.randi_range(1, 3))
	return _store(infos, states)


func _renderer(store: RefCounted = null) -> Node3D:
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	if store != null:
		renderer.rebuild(store)
	return renderer


## Os triângulos (vértices no mundo) que o lote desenha do prédio agora; `group` = só o telhado etc.
static func _drawn(renderer: Node3D, id: int, group := "") -> PackedVector3Array:
	var out := PackedVector3Array()
	var parts: Dictionary = renderer.batches._entries[id].parts
	for key in parts:
		if group == "" or key == group:
			out.append_array(parts[key].v)
	return out


static func _plan(info: Dictionary) -> Rect2:
	var box := Rect2(Vector2(info.cell + info.footprint[0].cell), Vector2.ONE)
	for entry in info.footprint:
		box = box.merge(Rect2(Vector2(info.cell + entry.cell), Vector2.ONE))
	return box


## O chão que os vértices cobrem.
static func _cover(v: PackedVector3Array) -> Rect2:
	var box := Rect2(v[0].x, v[0].z, 0, 0)
	for p in v:
		box = box.expand(Vector2(p.x, p.z))
	return box


static func _owners(store: RefCounted) -> Dictionary:
	var out := {}
	for id in store.buildings:
		for entry in store.buildings[id].footprint:
			out[store.buildings[id].cell + entry.cell] = id
	return out


## O pedaço do triângulo dentro da coluna da célula (corte pelos quatro lados); vazio = não entra.
static func _inside(a: Vector3, b: Vector3, c: Vector3, cell: Vector2i) -> PackedVector3Array:
	var poly := PackedVector3Array([a, b, c])
	for axis: int in [Vector3.AXIS_X, Vector3.AXIS_Z]:
		var low := float(cell.x if axis == Vector3.AXIS_X else cell.y) + SLACK
		for side: float in [1.0, -1.0]:
			var limit := low if side > 0.0 else low + 1.0 - 2.0 * SLACK
			var kept := PackedVector3Array()
			for i in poly.size():
				var p := poly[i]
				var q := poly[(i + 1) % poly.size()]
				var dp := (p[axis] - limit) * side
				var dq := (q[axis] - limit) * side
				if dp >= 0.0:
					kept.append(p)
				if (dp >= 0.0) != (dq >= 0.0):
					kept.append(p.lerp(q, dp / (dp - dq)))
			poly = kept
			if poly.is_empty():
				return poly
	return poly


## Quanto (unidades) os triângulos `v` do prédio `id` entram na planta de outro: {deep, triangles, other}.
static func _intrusion(v: PackedVector3Array, id: int, plan: Rect2, owners: Dictionary) -> Dictionary:
	var out := {"deep": 0.0, "triangles": 0, "other": -1}
	for i in range(0, v.size(), 3):
		var lo := v[i].min(v[i + 1]).min(v[i + 2])
		var hi := v[i].max(v[i + 1]).max(v[i + 2])
		var entered := false
		for x in range(floori(lo.x + SLACK), floori(hi.x - SLACK) + 1):
			for z in range(floori(lo.z + SLACK), floori(hi.z - SLACK) + 1):
				var other: int = owners.get(Vector2i(x, z), id)
				if other == id:
					continue
				for p in _inside(v[i], v[i + 1], v[i + 2], Vector2i(x, z)):
					var at := Vector2(p.x, p.z)
					entered = true
					if at.distance_to(at.clamp(plan.position, plan.end)) >= out.deep:
						out.deep = at.distance_to(at.clamp(plan.position, plan.end))
						out.other = other
		out.triangles += 1 if entered else 0
	return out


## As peças que entram no vizinho (só para a mensagem de falha).
static func _culprits(renderer: Node3D, id: int, plan: Rect2, owners: Dictionary) -> String:
	var out := ""
	var root: Node3D = renderer.pieces(id)
	for piece: MeshInstance3D in root.find_children("*", "MeshInstance3D", true, false):
		var xf := piece.transform
		if piece.get_parent() != root:
			xf = (piece.get_parent() as Node3D).transform * xf
		var found := _intrusion(xf * piece.mesh.get_faces(), id, plan, owners)
		if found.triangles > 0:
			out += "; %s %s %s" % [piece.name, piece.mesh.get_class(), xf * piece.mesh.get_aabb()]
	return out.left(400)


## Todos os pares de vizinhos de uma vila medieval e de uma cidade moderna: nada de um prédio dentro da planta do outro (a coluna inteira,
## em qualquer altura) e nenhum telhado cruzando o do vizinho por cima da rua. E a casa geminada não desenha mais do que a mesma casa só.
func test_no_building_enters_its_neighbour_in_a_village_or_a_city() -> void:
	for town: Array in [["vila", "medieval", 845, 2, 6, false], ["cidade", "modern", 846, 6, 10, true], ["cidade antiga", "medieval", 847, 6, 10, true]]:
		NpcLook.set_era(town[1])
		var store := _town(town[2], town[3], town[4], town[5])
		var renderer := _renderer(store)
		var alone := _renderer()
		var owners := _owners(store)
		var pairs := {}
		var faults: Array[String] = []
		var deepest := 0.0
		var triangles := [0, 0]
		var draws := [0, 0]
		var covers := {}
		for id: int in store.buildings:
			var info: Dictionary = store.buildings[id]
			for entry in info.footprint:
				for x in range(-1, 2):
					for y in range(-1, 2):
						var other: int = owners.get(info.cell + entry.cell + Vector2i(x, y), id)
						if other != id:
							pairs[Vector2i(mini(id, other), maxi(id, other))] = true
			var v := _drawn(renderer, id)
			var found := _intrusion(v, id, _plan(info), owners)
			if found.triangles > 0:
				deepest = maxf(deepest, found.deep)
				faults.append("%d entra %.3f em %d (%d triângulos%s)" % [id, found.deep, found.other, found.triangles,
					_culprits(renderer, id, _plan(info), owners) if faults.size() < 3 else ""])
			if info.footprint.size() == int(_plan(info).get_area()):
				covers[id] = _cover(_drawn(renderer, id, "Roof"))
			alone.upsert(info, store.building_states[id])
			var lone := _drawn(alone, id)
			triangles[0] += lone.size() / 3
			triangles[1] += v.size() / 3
			draws[0] += alone.batches._entries[id].parts.size()
			draws[1] += renderer.batches._entries[id].parts.size()
			if v.size() > lone.size():
				check(false, "%s: a casa %d geminada tem %d triângulos; sozinha, %d" % [town[0], id, v.size() / 3, lone.size() / 3])
			alone.remove(id)
		var crossed := 0
		for pair: Vector2i in pairs:
			if covers.has(pair.x) and covers.has(pair.y):
				var both: Rect2 = (covers[pair.x] as Rect2).intersection(covers[pair.y])
				crossed += 1 if both.size.x > SLACK and both.size.y > SLACK else 0
		print("    #845 %s: %d prédios, %d pares vizinhos, %d prédios entram no vizinho (até %.3f), %d telhados cruzados; triângulos %d sozinhos, %d juntos; grupos %d e %d" % [
			town[0], store.buildings.size(), pairs.size(), faults.size(), deepest, crossed, triangles[0], triangles[1], draws[0], draws[1]])
		check(pairs.size() >= store.buildings.size() * 3 / 4, "%s: há vizinhos de sobra para conferir (%d pares)" % [town[0], pairs.size()])
		check(faults.is_empty(), "%s: %d prédios entram no vizinho: %s" % [town[0], faults.size(), "; ".join(faults.slice(0, 6))])
		eq(crossed, 0, "%s: telhados que se cruzam" % town[0])
		check(draws[1] <= draws[0], "%s: nenhum desenho a mais (%d, eram %d)" % [town[0], draws[1], draws[0]])
		renderer.free()
		alone.free()
	NpcLook.set_era("medieval")


## Cada forma de telhado, com a vizinha em cada um dos quatro lados: daquele lado acaba na parede; nos outros três o beiral é o da casa só.
func test_the_roof_ends_at_the_wall_on_the_shared_side_in_every_form() -> void:
	var seen := {}
	for era in ["medieval", "modern"]:
		NpcLook.set_era(era)
		for size: Vector2i in [Vector2i(6, 4), Vector2i(4, 6), Vector2i(8, 5), Vector2i(5, 8)]:
			for id in range(1, 9):
				var form := Forms.pick(id, "dwelling", true, size.x * size.y, 2, era)
				var mine := _house(id, Vector2i(20, 20), size, 2, Vector2i(0, 1))
				var plan := _plan(mine)
				var lone := _renderer(_store([mine]))
				var free := _cover(_drawn(lone, id, "Roof"))
				lone.free()
				for dir in DIRS:
					seen["%s|%s" % [form, dir]] = true
					var at := Vector2i(20 + (size.x if dir.x > 0 else -3 if dir.x < 0 else 1), 20 + (size.y if dir.y > 0 else -3 if dir.y < 0 else 1))
					var renderer := _renderer(_store([mine, _house(id + 100, at, Vector2i(3, 3), 1, dir)]))
					var roof := _cover(_drawn(renderer, id, "Roof"))
					renderer.free()
					var out := [roof.end.x - plan.end.x, plan.position.x - roof.position.x, roof.end.y - plan.end.y, plan.position.y - roof.position.y]
					var before := [free.end.x - plan.end.x, plan.position.x - free.position.x, free.end.y - plan.end.y, plan.position.y - free.position.y]
					for side in 4:
						var label := "%s %s, vizinha em %s, lado %s" % [form, size, dir, DIRS[side]]
						check(before[side] > 0.03, "%s: a casa só tem beiral" % label)
						if DIRS[side] == dir:
							check(absf(out[side]) <= SLACK, "%s: o telhado passa %.3f da parede" % [label, out[side]])
						else:
							check(absf(out[side] - before[side]) <= SLACK, "%s: beiral de %.3f, era %.3f" % [label, out[side], before[side]])
	eq(seen.size(), Forms.FORMS.size() * 4, "todas as formas, nos quatro lados")
	NpcLook.set_era("medieval")


## O corte não abre buraco: em cada ponto da planta o telhado passa por cima do alto da parede (na casa de quatro águas, a parede podia
## furar o telhado junto ao corte).
func test_the_cut_roof_still_covers_the_whole_house() -> void:
	NpcLook.set_era("medieval")
	for id in range(1, 9):
		var mine := _house(id, Vector2i(20, 20), Vector2i(8, 5), 2, Vector2i(0, 1))
		var renderer := _renderer(_store([mine, _house(100, Vector2i(28, 21), Vector2i(3, 3), 1, Vector2i(1, 0))]))
		var top: float = Forms.shape(Forms.pick(id, "dwelling", true, 40, 2, "medieval"), Vector2i(8, 5), 2, Grid.floor_height(), 0.0, Grid.units(1.0), id).wall_top
		var v := _drawn(renderer, id, "Roof")
		for x: float in [20.03, 22.0, 27.0, 27.9, 27.97]:
			for z: float in [20.03, 20.4, 22.6, 24.6, 24.97]:
				var high := -INF
				for i in range(0, v.size(), 3):
					var hit = Geometry3D.ray_intersects_triangle(Vector3(x, 50.0, z), Vector3.DOWN, v[i], v[i + 1], v[i + 2])
					if hit != null:
						high = maxf(high, (hit as Vector3).y)
				check(high >= top - SLACK, "casa %d: em (%.2f, %.2f) o telhado está a %.2f e a parede vai a %.2f" % [id, x, z, high, top])
		renderer.free()


## A casa nova ao lado corta o beiral da antiga; demolida, ele volta. Só a vizinha se refaz, e só quando a planta ao lado muda.
func test_a_new_neighbour_redraws_only_the_house_beside_it() -> void:
	NpcLook.set_era("medieval")
	var old := _house(1, Vector2i(10, 10), Vector2i(5, 4), 2, Vector2i(0, 1))
	var far := _house(2, Vector2i(30, 10), Vector2i(5, 4), 2, Vector2i(0, 1))
	var store := _store([old, far])
	var renderer := _renderer(store)
	var free := _drawn(renderer, 1)
	var plan := _plan(old)
	check(_cover(_drawn(renderer, 1, "Roof")).end.x > plan.end.x + 0.05, "sozinha, com beiral")
	var nodes := [renderer.nodes[1], renderer.nodes[2]]
	var born := _house(3, Vector2i(15, 9), Vector2i(4, 6), 1, Vector2i(0, 1))
	store.buildings[3] = born
	renderer.upsert(born, HOME)
	renderer.step()
	check(_cover(_drawn(renderer, 1, "Roof")).end.x <= plan.end.x + SLACK, "a vizinha nasceu: a antiga perde o beiral daquele lado")
	check(not is_same(renderer.nodes[1], nodes[0]), "a antiga se refez")
	check(is_same(renderer.nodes[2], nodes[1]), "a de longe, não")
	nodes[0] = renderer.nodes[1]
	renderer.upsert(born, {"function": "workplace", "location_type_name": "Ferraria", "workers": [1]})
	renderer.step()
	renderer.rebuild(store)
	check(is_same(renderer.nodes[1], nodes[0]), "a vizinha mudou de função, não de planta: a antiga fica como está")
	var moved := _house(3, Vector2i(17, 9), Vector2i(4, 6), 1, Vector2i(0, 1))
	store.buildings[3] = moved
	renderer.rebuild(store) # um retrato novo
	check(_drawn(renderer, 1) == free, "a vizinha saiu de perto: o beiral volta")
	store.buildings[3] = born
	renderer.rebuild(store)
	check(_cover(_drawn(renderer, 1, "Roof")).end.x <= plan.end.x + SLACK, "voltou a encostar")
	store.buildings.erase(3)
	renderer.remove(3)
	renderer.step()
	check(_drawn(renderer, 1) == free, "demolida: a antiga volta a ser a de antes")
	check(is_same(renderer.nodes[2], nodes[1]), "e a de longe nunca se refez")
	renderer.free()


## O canteiro (AD-193) colado a uma casa pronta: vara e tábua do andaime não entram nela.
func test_the_scaffold_of_a_site_stays_out_of_the_house_beside_it() -> void:
	var store := _store([_house(1, Vector2i(10, 10), Vector2i(5, 4), 2, Vector2i(0, 1)), _house(2, Vector2i(15, 10), Vector2i(4, 4), 2, Vector2i(0, 1)),
		_house(3, Vector2i(9, 6), Vector2i(8, 4), 1, Vector2i(0, -1))])
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	renderer.work_of = func(id: int) -> Dictionary: return {"id": 7, "building_id": 2, "progress": 0.9, "materials": []} if id == 2 else {}
	renderer.rebuild(store)
	var site: Node3D = renderer.nodes[2]
	check(String(site.name).begins_with("Site"), "é o canteiro")
	var pieces := site.find_children("*", "MeshInstance3D", true, false)
	check(pieces.any(func(p: Node) -> bool: return String(p.name).contains("Scaffold")), "com andaime do lado livre")
	var owners := _owners(store)
	for piece: MeshInstance3D in pieces:
		var v: PackedVector3Array = piece.transform * piece.mesh.get_faces()
		var found := _intrusion(v, 2, _plan(store.buildings[2]), owners)
		check(found.triangles == 0, "%s entra %.3f no prédio %d" % [piece.name, found.deep, found.other])
	renderer.free()
