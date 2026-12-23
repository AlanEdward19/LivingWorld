extends RefCounted
## #692: o espaço em volta de quem está em pose de poder. As poses são largas (punho adiante no voo, braços abertos ao planar) e o motor só
## guarda o centro do corpo: aqui o desenho é empurrado para o lado de onde o corpo está, para nada entrar em parede, telhado, cerca ou
## poste, e o fio acha a borda do prédio em que prende. Só desenho, funções puras; quem não está em pose de poder não passa por aqui.
## Um sólido é [AABB, feitio, miolo]: SQUARE = bloco reto; ALONG_X e ALONG_Z = telhado de duas águas com a cumeeira nesse eixo; FLAT = telhado
## sem elas. Miolo é a parte de que se decide o lado de fora: o corpo debaixo do beiral está fora da casa.

const Grid := preload("res://Scenes/grid.gd")
const SwingRoom := preload("res://Scenes/render/swing_room.gd")

enum {SQUARE, ALONG_X, ALONG_Z, FLAT}

const PASSES := 4 ## canto: empurrado de uma parede pode cair na outra
const SKIN := 0.012 ## u de folga até a superfície
const FENCE_H := 0.41 ## u: `ground_renderer._fence`
const POST_H_M := 3.0
const TRIM := 0.03 ## u: rodapé, friso e peitoril saem isto da parede
const HOOK_OUT := 0.03 ## u: o fio prende rente, por fora
const HOOK_DOWN := 0.05 ## u abaixo do beiral
const HOOK_STEP := 0.5


## Os sólidos de um prédio desenhado (guardados no nó): as paredes por faixa de células e o telhado.
static func solids_of(node: Node) -> Array:
	if node.has_meta("power_solids"):
		return node.get_meta("power_solids")
	var out: Array = []
	var roof: Dictionary = node.get_meta("roof", {})
	if not roof.is_empty():
		var top: float = roof.base
		for strip: Rect2i in strips(roof.cells):
			var wall := AABB(Vector3(strip.position.x, 0, strip.position.y), Vector3(strip.size.x, top, strip.size.y))
			out.append([wall.grow(TRIM), SQUARE, wall])
			var eave: float = roof.eave
			out.append([AABB(Vector3(strip.position.x - eave, top, strip.position.y - eave), Vector3(strip.size.x + eave * 2.0, roof.pitch, strip.size.y + eave * 2.0)),
				(ALONG_X if strip.size.x < strip.size.y else ALONG_Z) if roof.gable else FLAT, wall]) # o `PrismMesh` do jogo: cumeeira ao longo do lado curto
	node.set_meta("power_solids", out)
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


## O que está de pé a até `reach` (u) de `at`: prédios, cercas e postes.
static func around(at: Vector3, reach: float, buildings: Dictionary, room = null) -> Array:
	var out: Array = []
	for node: Node in buildings.values():
		var shell: AABB = node.get_meta("shell", AABB())
		if shell.size.y > 0.0 and at.x > shell.position.x - reach and at.x < shell.end.x + reach and at.z > shell.position.z - reach and at.z < shell.end.z + reach:
			out.append_array(solids_of(node))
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


static func _standing(rect: Rect2, height: float) -> Array:
	var box := AABB(Vector3(rect.position.x, 0, rect.position.y), Vector3(rect.size.x, height, rect.size.y))
	return [box, SQUARE, box]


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


## A altura do sólido sob o trecho: o bloco, ou a água do telhado no ponto mais alto dele.
static func _top(solid: Array, a: Vector3, b: Vector3) -> float:
	var box: AABB = solid[0]
	if solid[1] == SQUARE or solid[1] == FLAT:
		return box.end.y
	var center := box.get_center()
	var half: float = (box.size.z if solid[1] == ALONG_X else box.size.x) * 0.5
	var from: float = (a.z - center.z) if solid[1] == ALONG_X else (a.x - center.x)
	var to: float = (b.z - center.z) if solid[1] == ALONG_X else (b.x - center.x)
	var near := 0.0 if from * to < 0.0 else minf(absf(from), absf(to))
	return box.position.y + box.size.y * clampf(1.0 - near / half, 0.0, 1.0)


## Onde o fio prende no prédio: na borda do beiral, por fora, no ponto que melhor serve ao caminho de `from` a `to` e que se vê de `from`
## sem atravessar o próprio prédio. Nulo se o nó não é um prédio desenhado.
static func hook(node, from: Vector3, to: Vector3) -> Variant:
	if node == null or (node.get_meta("roof", {}) as Dictionary).is_empty():
		return null
	var roof: Dictionary = node.get_meta("roof")
	var y: float = roof.base - HOOK_DOWN
	var middle := from.lerp(to, 0.5)
	var best: Variant = null
	var cost := INF
	var rects := strips(roof.cells)
	for rect: Rect2i in rects:
		for i in 4:
			var out: Vector2i = SwingRoom.DIRS[i]
			var corner := Vector2(rect.position) + Vector2(rect.size) * 0.5 + Vector2(rect.size) * 0.5 * Vector2(out)
			var along := Vector2(absf(out.y), absf(out.x))
			var length: float = (Vector2(rect.size) * along).length()
			var steps := maxi(1, roundi(length / HOOK_STEP))
			for k in steps + 1:
				var p := corner + along * length * (float(k) / steps - 0.5)
				if roof.cells.has(Vector2i((p + Vector2(out) * 0.1).floor())):
					continue # face interna de um prédio em L
				var at := Vector3(p.x + out.x * (TRIM + HOOK_OUT), y, p.y + out.y * (TRIM + HOOK_OUT))
				var c := at.distance_to(middle) + (0.0 if _sees(from, at, rects, y) else 1000.0)
				if c < cost:
					cost = c
					best = at
	return best


static func _sees(from: Vector3, at: Vector3, rects: Array[Rect2i], top: float) -> bool:
	for rect in rects:
		if AABB(Vector3(rect.position.x, 0, rect.position.y), Vector3(rect.size.x, top + HOOK_DOWN, rect.size.y)).intersects_segment(from, at) != null:
			return false
	return true
