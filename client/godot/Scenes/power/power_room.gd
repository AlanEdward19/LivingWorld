extends RefCounted
## #692: o espaço em volta de quem está em pose de poder. As poses são largas (punho adiante no voo, braços abertos ao planar) e o motor só
## guarda o centro do corpo: aqui o desenho é empurrado para o lado de onde o corpo está, para nada entrar em parede, telhado, cerca ou
## poste, e o fio acha a borda do prédio em que prende. Só desenho, funções puras; quem não está em pose de poder não passa por aqui.
## Um sólido é [AABB, feitio, miolo, águas]: SQUARE = bloco reto; ROOF = telhado, com as águas tiradas da malha desenhada (qualquer feitio sem
## reentrância). Miolo é a parte de que se decide o lado de fora: o corpo debaixo do beiral está fora da casa.

const Grid := preload("res://Scenes/grid.gd")
const SwingRoom := preload("res://Scenes/render/swing_room.gd")

enum {SQUARE, ROOF}

const PASSES := 4 ## canto: empurrado de uma parede pode cair na outra
const SKIN := 0.012 ## u de folga até a superfície
const FENCE_H := 0.41 ## u: `ground_renderer._fence`
const POST_H_M := 3.0
const TRIM := 0.03 ## u: rodapé, friso e peitoril saem isto da parede
const HOOK_OUT := 0.03 ## u: o fio prende rente, por fora
const HOOK_DOWN := 0.05 ## u abaixo do beiral
const HOOK_STEP := 0.5
const GRAZE := 0.02 ## u: o fio que só raspa a quina não a atravessa


## Os sólidos de um prédio desenhado (guardados no nó): as paredes por faixa de células e cada peça do telhado que está na tela.
static func solids_of(node: Node) -> Array:
	if node.has_meta("power_solids"):
		return node.get_meta("power_solids")
	var out: Array = []
	var roof: Dictionary = node.get_meta("roof", {})
	if not roof.is_empty():
		var walls: Array[AABB] = []
		for strip: Rect2i in strips(roof.cells):
			var wall := AABB(Vector3(strip.position.x, 0, strip.position.y), Vector3(strip.size.x, roof.base, strip.size.y))
			walls.append(wall)
			out.append([wall.grow(TRIM), SQUARE, wall, []])
		for tile in roof.tiles:
			out.append(_roof(tile[0], tile[1], walls))
		out = out.map(_raised.bind(float(node.get_meta("level", 0.0))))
	node.set_meta("power_solids", out)
	return out


## #308: a planta guardada no nó é a do plano; o prédio está no patamar do lote dele.
static func _raised(solid: Array, level: float) -> Array:
	if level == 0.0:
		return solid
	var up := Vector3(0, level, 0)
	var box: AABB = solid[0]
	var core: AABB = solid[2]
	return [AABB(box.position + up, box.size), solid[1], AABB(core.position + up, core.size),
		solid[3].map(func(water: Plane) -> Plane: return Plane(water.normal, water.d + water.normal.y * level))]


static func _roof(mesh: Mesh, at: Transform3D, walls: Array[AABB]) -> Array:
	var box: AABB = at * mesh.get_aabb()
	var core := box
	var middle := box.get_center()
	for wall in walls:
		if wall.has_point(Vector3(middle.x, 0.01, middle.z)):
			core = AABB(Vector3(maxf(wall.position.x, box.position.x), 0, maxf(wall.position.z, box.position.z)), Vector3.ZERO)
			core.size = Vector3(minf(wall.end.x, box.end.x) - core.position.x, wall.end.y, minf(wall.end.z, box.end.z) - core.position.z)
	var planes: Array[Plane] = []
	for face in slopes(mesh, at):
		if face.normal.y > 0.999: # laje: vale o ponto mais alto dela (a platibanda)
			return [box, ROOF, core, []]
		if not planes.any(func(known: Plane) -> bool: return known.is_equal_approx(face.plane)):
			planes.append(face.plane)
	return [box, ROOF, core, planes]


## As faces de cima de um telhado desenhado: [{plane, normal, points}], no espaço do prédio.
static func slopes(mesh: Mesh, at: Transform3D) -> Array:
	var out: Array = []
	var v := mesh.get_faces()
	for i in range(0, v.size(), 3):
		var points := [at * v[i], at * v[i + 1], at * v[i + 2]]
		var normal: Vector3 = (points[2] - points[0]).cross(points[1] - points[0]) # no Godot a frente é horária
		if normal.length_squared() > 1e-10 and normal.normalized().y > 0.05:
			normal = normal.normalized()
			out.append({"plane": Plane(normal, normal.dot(points[0])), "normal": normal, "points": points})
	return out


## As células do prédio em retângulos: linhas seguidas, juntando as iguais (a casa retangular dá um só).
static func strips(cells: Dictionary) -> Array[Rect2i]:
	var out: Array[Rect2i] = []
	var left := cells.duplicate()
	var keys := cells.keys()
	keys.sort_custom(func(a: Vector2i, b: Vector2i) -> bool: return a.y < b.y or (a.y == b.y and a.x < b.x))
	for cell: Vector2i in keys:
		if not left.has(cell):
			continue
		var wide := 1
		while left.has(cell + Vector2i(wide, 0)):
			wide += 1
		var tall := 1
		while range(wide).all(func(i: int) -> bool: return left.has(cell + Vector2i(i, tall))):
			tall += 1
		for x in wide:
			for y in tall:
				left.erase(cell + Vector2i(x, y))
		out.append(Rect2i(cell, Vector2i(wide, tall)))
	return out


## #308: onde o corpo está no mundo. O da casa aberta é filho dela, e ela fica no patamar do lote: a posição dele só vale lá dentro.
static func at_of(body: Node3D) -> Vector3:
	return body.global_position if body.is_inside_tree() else body.position


## O que está de pé a até `reach` (u) de `at`: prédios, cercas e postes.
static func around(at: Vector3, reach: float, buildings: Dictionary, room = null) -> Array:
	var out: Array = []
	for node: Node in buildings.values():
		var shell: AABB = node.get_meta("shell", AABB())
		if shell.size.y > 0.0 and at.x > shell.position.x - reach and at.x < shell.end.x + reach and at.z > shell.position.z - reach and at.z < shell.end.z + reach:
			for solid in solids_of(node):
				var box: AABB = solid[0]
				if at.x > box.position.x - reach and at.x < box.end.x + reach and at.z > box.position.z - reach and at.z < box.end.z + reach:
					out.append(solid)
	if room == null:
		return out
	var cell := Grid.to_cell(at)
	var span := ceili(reach)
	if not room.fences.is_empty():
		for y in range(-span, span + 1):
			for x in range(-span, span + 1):
				var mask := int(room.fences.get(cell + Vector2i(x, y), 0))
				for i in 4:
					if mask & (1 << i):
						out.append(_standing(SwingRoom._edge(cell + Vector2i(x, y), SwingRoom.DIRS[i], SwingRoom.FENCE_AT, SwingRoom.FENCE_HALF), FENCE_H))
	if room.posts != null:
		var half := Vector2.ONE * Grid.units(0.08)
		for post: Vector2 in room.posts.around(Vector2(at.x, at.z), reach):
			out.append(_standing(Rect2(post - half, half * 2.0), Grid.units(POST_H_M)))
	return out


## #722: o maior retângulo de células livres em volta de `cell`, crescendo um lado de cada vez enquanto `same` valer na fileira inteira.
static func free_rect(cell: Vector2i, same: Callable) -> Rect2i:
	var lo := cell
	var hi := cell
	var growing := true
	while growing:
		growing = false
		for way: Vector2i in [Vector2i.RIGHT, Vector2i.LEFT, Vector2i.DOWN, Vector2i.UP]:
			var row: Array = []
			for i in range(lo.y, hi.y + 1) if way.x != 0 else range(lo.x, hi.x + 1):
				row.append(Vector2i(hi.x + 1 if way.x > 0 else lo.x - 1, i) if way.x != 0 else Vector2i(i, hi.y + 1 if way.y > 0 else lo.y - 1))
			if row.all(same):
				growing = true
				hi += way if way.x + way.y > 0 else Vector2i.ZERO
				lo += way if way.x + way.y < 0 else Vector2i.ZERO
	return Rect2i(lo, hi - lo + Vector2i.ONE)


## As células como espaço do mundo, do piso `base` até `top`.
static func space(cells: Rect2i, base: float, top: float) -> AABB:
	return AABB(Vector3(cells.position.x * Grid.CELL, base, cells.position.y * Grid.CELL), Vector3(cells.size.x * Grid.CELL, top - base, cells.size.y * Grid.CELL))


## As paredes de dentro de uma casa, no formato dos sólidos da rua.
static func panels(boxes: Array) -> Array:
	return boxes.map(func(box: AABB) -> Array: return [box.grow(TRIM), SQUARE, box, []])


static func _standing(rect: Rect2, height: float) -> Array:
	var center := rect.get_center()
	var box := AABB(Vector3(rect.position.x, Grid.lift_at(center.x, center.y), rect.position.y), Vector3(rect.size.x, height, rect.size.y))
	return [box, SQUARE, box, []]


## O quanto deslocar os trechos `bones` ([a, b, raio] no mundo) para nenhum entrar num sólido, voltando para o lado de `home` (onde o motor tem o
## corpo). Um sólido que já contém `home` não conta (dentro de casa manda o interior), salvo o telhado: dele se sai por cima.
static func push(home: Vector3, bones: Array, solids: Array) -> Vector3:
	var moved := Vector3.ZERO
	for _pass in PASSES:
		var step := Vector3.ZERO
		for solid in solids:
			step = _out_of(home, bones, moved, solid)
			if step != Vector3.ZERO:
				break
		if step == Vector3.ZERO:
			return moved
		moved += step
	return moved


static func _out_of(home: Vector3, bones: Array, moved: Vector3, solid: Array) -> Vector3:
	var box: AABB = solid[0]
	var core: AABB = solid[2]
	var need := {} ## saída -> o quanto
	var touched := false
	for bone in bones:
		var r: float = bone[2] + SKIN
		var a: Vector3 = bone[0] + moved
		var b: Vector3 = bone[1] + moved
		var fat := box.grow(r)
		if not fat.has_point(b) and not fat.has_point(a) and fat.intersects_segment(a, b) == null:
			continue
		var above := _top(solid, a, b) + r - minf(a.y, b.y)
		if solid[1] != SQUARE and above <= 0.0:
			continue
		touched = true
		if home.x <= core.position.x:
			need["-x"] = maxf(need.get("-x", 0.0), maxf(a.x, b.x) - fat.position.x)
		elif home.x >= core.end.x:
			need["+x"] = maxf(need.get("+x", 0.0), fat.end.x - minf(a.x, b.x))
		if home.z <= core.position.z:
			need["-z"] = maxf(need.get("-z", 0.0), maxf(a.z, b.z) - fat.position.z)
		elif home.z >= core.end.z:
			need["+z"] = maxf(need.get("+z", 0.0), fat.end.z - minf(a.z, b.z))
		if home.y >= (box.end.y if solid[1] == SQUARE else box.position.y) - 0.02:
			need["up"] = maxf(need.get("up", 0.0), above)
	if not touched or need.is_empty():
		return Vector3.ZERO
	var best := ""
	for way in need:
		if best == "" or need[way] < need[best]:
			best = way
	var by: float = need[best] + 0.0005
	return {"-x": Vector3(-by, 0, 0), "+x": Vector3(by, 0, 0), "-z": Vector3(0, 0, -by), "+z": Vector3(0, 0, by), "up": Vector3(0, by, 0)}[best]


## A altura do sólido sob o trecho: o bloco, ou o ponto mais alto das águas do telhado ao longo dele.
static func _top(solid: Array, a: Vector3, b: Vector3) -> float:
	var box: AABB = solid[0]
	var planes: Array = solid[3]
	if planes.is_empty():
		return box.end.y
	var best := maxf(_under(planes, a), _under(planes, b))
	if a.x != b.x or a.z != b.z:
		for i in planes.size(): # a mais alta de um telhado sem reentrância está numa ponta do trecho ou onde duas águas se encontram
			for j in i:
				var from := _height(planes[i], a) - _height(planes[j], a)
				var to := _height(planes[i], b) - _height(planes[j], b)
				if from * to < 0.0:
					best = maxf(best, _under(planes, a.lerp(b, from / (from - to))))
	return clampf(best, box.position.y, box.end.y)


static func _height(plane: Plane, at: Vector3) -> float:
	return (plane.d - plane.normal.x * at.x - plane.normal.z * at.z) / plane.normal.y


static func _under(planes: Array, at: Vector3) -> float:
	var low := INF
	for plane: Plane in planes:
		low = minf(low, _height(plane, at))
	return low


## O trecho de `a` a `b` passa por dentro do sólido (mais que um triz)?
static func crosses(solid: Array, a: Vector3, b: Vector3) -> bool:
	var box: AABB = solid[0]
	if not box.has_point(a) and box.intersects_segment(a, b) == null:
		return false
	var sides: Array = [Plane(Vector3.RIGHT, box.end.x), Plane(Vector3.LEFT, -box.position.x), Plane(Vector3.UP, box.end.y), Plane(Vector3.DOWN, -box.position.y),
		Plane(Vector3.BACK, box.end.z), Plane(Vector3.FORWARD, -box.position.z)]
	var from := 0.0
	var to := 1.0
	for side: Plane in sides + solid[3]:
		var one := side.distance_to(a)
		var two := side.distance_to(b)
		if one > 0.0 and two > 0.0:
			return false
		if one > 0.0:
			from = maxf(from, one / (one - two))
		elif two > 0.0:
			to = minf(to, one / (one - two))
	return (to - from) * a.distance_to(b) > GRAZE


static func blocked(a: Vector3, b: Vector3, solids: Array) -> bool:
	return solids.any(func(solid: Array) -> bool: return crosses(solid, a, b))


## O fio de quem vai por `path` (os pontos de onde ele sai, do lançamento ao pouso) até o prédio `id`: {at, solids, normal, room}. `wish` = o ponto que o motor
## escolheu, rente por fora; vale se o fio inteiro fica livre dele até o fim do caminho. Senão, o ponto da borda mais perto dele que se vê
## de todo o caminho (ou do maior pedaço). Vazio se o prédio não está na cena.
static func thread(buildings: Dictionary, id: int, path: Array, wish: Variant = null) -> Dictionary:
	var node: Node = buildings.get(id)
	if node == null or (node.get_meta("roof", {}) as Dictionary).is_empty():
		return {}
	var room: AABB = node.get_meta("shell", AABB())
	for p: Vector3 in path:
		room = room.expand(p)
	var solids: Array = []
	for other: Node in buildings.values():
		if room.intersects(other.get_meta("shell", AABB())):
			solids.append_array(solids_of(other))
	var goal: Vector3 = wish if wish != null else (path[0] as Vector3).lerp(path[-1], 0.5)
	var spots := _edges(node, wish)
	if wish != null:
		spots.append(wish)
	spots.sort_custom(func(a: Vector3, b: Vector3) -> bool: return a.distance_squared_to(goal) < b.distance_squared_to(goal))
	var best: Variant = null
	var fewest := path.size() + 1
	for at: Vector3 in spots:
		var hidden := path.filter(func(p: Vector3) -> bool: return blocked(p, at, solids)).size()
		if hidden < fewest:
			fewest = hidden
			best = at
			if hidden == 0:
				break
	var out := face_at(node, best) if best != null else {}
	out.merge({"at": best, "solids": solids})
	return out


## A superfície do prédio em que `at` encosta: {normal, room}. `room` = quanto dela há à esquerda, à direita, acima e abaixo do ponto, vista de fora
## (a teia se abre só nela): a parede mais perto ou, na ponta do beiral, a borda fina dele.
static func face_at(node: Node, at: Vector3) -> Dictionary:
	var out := {}
	var best := INF
	for solid in solids_of(node):
		var box: AABB = solid[2] if solid[1] == SQUARE else solid[0]
		for dir: Vector2i in SwingRoom.DIRS:
			var normal := Vector3(dir.x, 0, dir.y)
			var side := normal.cross(Vector3.UP)
			var gap := at - (box.get_center() + normal * absf(normal.dot(box.size)) * 0.5)
			var half := absf(side.dot(box.size)) * 0.5
			var over := maxf(absf(side.dot(gap)) - half, 0.0)
			var away := absf(normal.dot(gap)) + over
			if away < best - 0.001:
				best = away
				var tall := Vector2(maxf(box.end.y - at.y, 0.0), at.y - box.position.y) if solid[1] == SQUARE else Vector2(0.03, 0.06)
				out = {"normal": normal, "room": Vector4(maxf(half + side.dot(gap), 0.0), maxf(half - side.dot(gap), 0.0), tall.x, tall.y)}
	return out


## Onde um fio pode prender no prédio, por fora: no alto da parede, sob o beiral, e na ponta do beiral.
static func _edges(node: Node, wish: Variant) -> Array:
	var roof: Dictionary = node.get_meta("roof")
	var out: Array = []
	var high: float = roof.base - HOOK_DOWN + float(node.get_meta("level", 0.0))
	if wish != null:
		high = minf(high, wish.y)
	for solid in solids_of(node):
		var box: AABB = solid[2] if solid[1] == SQUARE else solid[0]
		var y: float = high if solid[1] == SQUARE else box.position.y + 0.02
		var gap: float = TRIM + HOOK_OUT if solid[1] == SQUARE else HOOK_OUT
		var center := Vector2(box.get_center().x, box.get_center().z)
		for dir: Vector2i in SwingRoom.DIRS:
			var half := Vector2(box.size.x, box.size.z) * 0.5
			var along := Vector2(absf(dir.y), absf(dir.x)) * half
			var steps := maxi(1, roundi(along.length() * 2.0 / HOOK_STEP))
			for k in steps + 1:
				var p := center + Vector2(dir) * (half + Vector2.ONE * gap) + along * (2.0 * k / steps - 1.0)
				if not roof.cells.has(Vector2i(p.floor())): # face interna de um prédio em L
					out.append(Vector3(p.x, y, p.y))
	return out
