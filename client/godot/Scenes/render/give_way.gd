extends RefCounted
## #653 (AD-418): onde não cabem dois (o vão da porta, a soleira), ninguém atravessa ninguém: quem está parado dá um passo para o ponto livre
## mais perto fora do caminho de quem chega, dentro ou fora de casa, e volta depois (`npc_renderer._give_way`). Só desenho. Os obstáculos
## são os do desvio (`side_room.gd`): faces de parede, cercas, postes e enfeites de fachada.

const TURNS := 16 ## rumos provados em volta
const NEAREST := 0.3 ## células: do passo mais curto ao mais comprido, de décimo em décimo
const STEPS := 12


## Distância (células) do ponto ao caminho `way`, no eixo e na faixa da direita em que se anda (`lane`).
static func off(way: PackedVector3Array, lane: float, at: Vector2) -> float:
	var nearest := INF
	for i in way.size() - 1:
		var a := Vector2(way[i].x, way[i].z)
		var b := Vector2(way[i + 1].x, way[i + 1].z)
		var side := Vector2(a.y - b.y, b.x - a.x).normalized() * lane
		nearest = minf(nearest, at.distance_to(Geometry2D.get_closest_point_to_segment(at, a, b)))
		nearest = minf(nearest, at.distance_to(Geometry2D.get_closest_point_to_segment(at, a + side, b + side)))
	return nearest


## O ponto livre mais perto de `home` a `need` ou mais do caminho e de cada um de `others`, com o passo até lá livre para um corpo de meia
## largura `half` e sem passar por dentro de ninguém, nem de quem chega (`comer`); Vector2.INF se não há. `water`: células em que não se pisa.
static func spot(home: Vector2, way: PackedVector3Array, lane: float, need: float, others: PackedVector2Array, half: float, room, water: Dictionary, comer := Vector2.INF) -> Vector2:
	var rects := _around(home, NEAREST + 0.1 * STEPS + half, room)
	var ahead := Vector2(way[way.size() - 1].x - way[0].x, way[way.size() - 1].z - way[0].z)
	var first := Vector2(-ahead.y, ahead.x).angle() # de lado para o caminho primeiro
	var here := Vector2i(home.floor())
	var people := others.duplicate()
	if comer != Vector2.INF:
		people.append(comer)
	for step in STEPS:
		for k in TURNS:
			var at := home + Vector2.from_angle(first + TAU * k / TURNS) * (NEAREST + 0.1 * step)
			if off(way, lane, at) < need or _crowded(at, others, need):
				continue
			var cell := Vector2i(at.floor())
			if cell != here and water.has(cell):
				continue
			if not _through(home, at, people, half * 2.0) and not _blocked(home, at, rects, half):
				return at
	return Vector2.INF


## O passo de `from` a `to` chega a menos de um corpo de alguém? (Já encostado: pode afastar-se, não chegar mais perto.)
static func _through(from: Vector2, to: Vector2, people: PackedVector2Array, body: float) -> bool:
	for at in people:
		if at.distance_to(Geometry2D.get_closest_point_to_segment(at, from, to)) < minf(body, at.distance_to(from)) - 0.001:
			return true
	return false


static func _crowded(at: Vector2, others: PackedVector2Array, need: float) -> bool:
	for other in others:
		if at.distance_to(other) < need:
			return true
	return false


## O que está à volta: as faces de parede, as cercas e o miolo dos postes (a folga deles é maior que a do corpo).
static func _around(home: Vector2, reach: float, room) -> Array[Rect2]:
	var out: Array[Rect2] = []
	var low := Vector2i((home - Vector2(reach, reach)).floor()) - Vector2i.ONE
	var high := Vector2i((home + Vector2(reach, reach)).floor())
	for y in range(low.y, high.y + 1):
		for x in range(low.x, high.x + 1):
			out.append_array(room.edges(Vector2i(x, y)))
	if room.posts != null:
		for post: Vector2 in room.posts.around(home, reach + room.posts.clearance()):
			out.append(Rect2(post, Vector2.ZERO).grow(0.05))
	return out


static func _blocked(from: Vector2, to: Vector2, rects: Array[Rect2], half: float) -> bool:
	for rect in rects:
		var wide := rect.grow(half)
		if wide.has_point(from): # já encostado: pode afastar-se, não ficar, nem roçar mais a quina, nem passar para o outro lado
			if wide.has_point(to) or cuts(rect, from, to) or _nearest(rect, from, to) < _nearest(rect, from, from) - 0.001:
				return true
		elif cuts(wide, from, to):
			return true
	return false


## A menor distância do segmento ao retângulo, se não se cruzam: de uma ponta dele ou de uma quina.
static func _nearest(rect: Rect2, from: Vector2, to: Vector2) -> float:
	var near := minf(from.distance_to(from.clamp(rect.position, rect.end)), to.distance_to(to.clamp(rect.position, rect.end)))
	for corner: Vector2 in [rect.position, rect.end, Vector2(rect.position.x, rect.end.y), Vector2(rect.end.x, rect.position.y)]:
		near = minf(near, corner.distance_to(Geometry2D.get_closest_point_to_segment(corner, from, to)))
	return near


## O segmento toca o retângulo (também o sem espessura: a face da parede)?
static func cuts(rect: Rect2, from: Vector2, to: Vector2) -> bool:
	var enter := 0.0
	var leave := 1.0
	for axis in 2:
		var by := to[axis] - from[axis]
		var low := rect.position[axis] - from[axis]
		var high := rect.end[axis] - from[axis]
		if absf(by) < 0.00001:
			if low > 0.0 or high < 0.0:
				return false
			continue
		enter = maxf(enter, minf(low / by, high / by))
		leave = minf(leave, maxf(low / by, high / by))
	return enter <= leave
