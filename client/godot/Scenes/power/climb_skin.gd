extends RefCounted
## #953: a casca de um prédio desenhado para quem anda por fora dele: a face da parede mais perto, a ponta do beiral por cima dela e a altura do
## telhado (as águas da malha que está na tela, a laje atrás da platibanda) em qualquer ponto. Medida uma vez por prédio, na primeira pessoa que
## o escala, e guardada no nó; prédio redesenhado mede de novo. Só leitura e só desenho: quem decide onde o corpo está é o motor.

const Room := preload("res://Scenes/power/power_room.gd")

const DIRS: Array[Vector2] = [Vector2(1, 0), Vector2(-1, 0), Vector2(0, 1), Vector2(0, -1)]
const LEVELS := 6 ## fatias do telhado para a câmera (`slabs`)
const FLAT := 0.999


## No plano do lote, como o prédio é montado; `level` = o patamar em que ele está (#308), que `roof_under` e `slabs` já somam.
## {cells, strips, level, base (alto da parede desenhada), top (alto da parede no motor), tiles, stacks (o que sai do telhado: chaminé, torre), fronts (o
## que está encostado na fachada: toldo, placa, barril)}; vazio se o prédio não tem telhado.
static func of(node) -> Dictionary:
	if node == null or not is_instance_valid(node):
		return {}
	if node.has_meta("climb_skin"):
		return node.get_meta("climb_skin")
	var roof: Dictionary = node.get_meta("roof", {})
	var out := {}
	if not roof.is_empty():
		var strips: Array[Rect2] = []
		for strip: Rect2i in Room.strips(roof.cells):
			strips.append(Rect2(strip))
		out = {"cells": roof.cells, "strips": strips, "level": float(node.get_meta("level", 0.0)), "base": float(roof.base), "top": float(roof.get("top", roof.base)), "fronts": roof.get("fronts", []),
			"tiles": roof.tiles.map(func(tile: Array) -> Dictionary: return _tile(tile[0], tile[1]))}
		out["steep"] = 1.0 # quanto a folga vertical da água mais íngreme passa da grossura do ponto
		for tile: Dictionary in out.tiles:
			for plane: Plane in tile.ups:
				out.steep = maxf(out.steep, 1.0 / plane.normal.y)
		out["stepped"] = out.tiles.any(func(tile: Dictionary) -> bool: return tile.rim > 0.0)
		out["stacks"] = roof.get("stacks", []).filter(func(box: AABB) -> bool: # a trave da empena fica por baixo das águas: não estorva
			var under := surface(out, box.get_center().x, box.get_center().z)
			return not is_nan(under) and box.end.y > under + 0.1)
	node.set_meta("climb_skin", out)
	return out


## As caixas da casa a menos de `reach` do corpo em `at`, para reconhecer depressa o ponto que está fora de todas (`power_climb._outside`): o meio, a meia
## medida, o quanto a grossura do ponto conta por cima e as águas de cada uma.
static func near(skin: Dictionary, at: Vector3, reach: float) -> Dictionary:
	var zone := Rect2(at.x - reach, at.z - reach, reach * 2.0, reach * 2.0)
	var out := {"mids": PackedVector3Array(), "halves": PackedVector3Array(), "tops": PackedFloat32Array(), "ups": []}
	var add := func(box: AABB, top: float, ups: Array) -> void:
		out.mids.append(box.get_center())
		out.halves.append(box.size * 0.5)
		out.tops.append(top)
		out.ups.append(ups)
	var high: float = skin.base
	for tile: Dictionary in skin.tiles:
		var box: AABB = tile.box
		if zone.intersects(Rect2(box.position.x, box.position.z, box.size.x, box.size.z), true):
			high = maxf(high, box.position.y) # a parede vai até onde a peça de cima começa: entre as duas não fica vão
			if is_nan(tile.slab):
				add.call(box, skin.steep, tile.ups)
				continue
			add.call(AABB(box.position, Vector3(box.size.x, tile.slab - box.position.y, box.size.z)), 1.0, [])
			if tile.rim > 0.0:
				for edge: AABB in _rims(box, tile.rim):
					add.call(edge, 1.0, [])
	for strip: Rect2 in skin.strips:
		if zone.intersects(strip, true):
			add.call(AABB(Vector3(strip.position.x, -1.0, strip.position.y), Vector3(strip.size.x, 1.0 + high, strip.size.y)), 1.0, [])
	return out


## As células da casa que o motor diz que o corpo escala (`power.air`); {} se não escala ou se a casa não está na tela.
static func house_of(buildings: Dictionary, air: Dictionary) -> Dictionary:
	if not air.get("kind", "") in ["climb", "roof"]:
		return {}
	var node = buildings.get(air.anchor)
	return node.get_meta("roof", {}).get("cells", {}) if node != null and is_instance_valid(node) else {}


## Uma peça do telhado: a caixa justa, as águas de cima e as faces de baixo; `slab` = a altura da laje, `rim` = a largura da platibanda.
static func _tile(mesh: Mesh, at: Transform3D) -> Dictionary:
	var v := mesh.get_faces()
	var box := AABB(at * v[0], Vector3.ZERO)
	var ups: Array[Plane] = []
	var downs: Array[Plane] = []
	var flats: Array[Vector3] = []
	for i in range(0, v.size(), 3):
		var a := at * v[i]
		var b := at * v[i + 1]
		var c := at * v[i + 2]
		box = box.expand(a).expand(b).expand(c)
		var normal := (c - a).cross(b - a) # no Godot a frente é horária
		if normal.length_squared() < 1e-10:
			continue
		normal = normal.normalized()
		if normal.y > FLAT:
			flats.append_array([a, b, c])
		elif normal.y > 0.05:
			_add(ups, Plane(normal, normal.dot(a)))
		elif normal.y < -0.05:
			_add(downs, Plane(normal, normal.dot(a)))
	var slab := NAN
	var rim := 0.0
	if not flats.is_empty():
		slab = flats.map(func(p: Vector3) -> float: return p.y).min()
		rim = INF
		for p in flats:
			if p.y > slab + 0.001:
				for gap: float in [p.x - box.position.x, box.end.x - p.x, p.z - box.position.z, box.end.z - p.z]:
					if gap > 0.001:
						rim = minf(rim, gap)
		if rim == INF:
			rim = 0.0
	return {"box": box, "ups": ups, "downs": downs, "slab": slab, "rim": rim}


static func _add(planes: Array[Plane], one: Plane) -> void:
	for known in planes:
		if known.is_equal_approx(one):
			return
	planes.append(one)


static func _over(box: AABB, x: float, z: float) -> bool:
	return x >= box.position.x and x <= box.end.x and z >= box.position.z and z <= box.end.z


static func _low(planes: Array[Plane], x: float, z: float) -> float:
	var y := INF
	for plane in planes:
		y = minf(y, (plane.d - plane.normal.x * x - plane.normal.z * z) / plane.normal.y)
	return y


## A altura em que se pisa no telhado naquele ponto; NAN = não há telhado ali.
static func surface(skin: Dictionary, x: float, z: float) -> float:
	var best := NAN
	for tile: Dictionary in skin.tiles:
		var box: AABB = tile.box
		if not _over(box, x, z):
			continue
		var y: float
		if is_nan(tile.slab):
			y = clampf(_low(tile.ups, x, z), box.position.y, box.end.y)
		else:
			y = box.end.y if minf(minf(x - box.position.x, box.end.x - x), minf(z - box.position.z, box.end.z - z)) < tile.rim else tile.slab
		best = y if is_nan(best) else maxf(best, y)
	return best


## A inclinação ali: o quanto o telhado sobe por unidade em x e em z.
static func slope(skin: Dictionary, x: float, z: float) -> Vector2:
	const STEP := 0.04
	var a := surface(skin, x - STEP, z)
	var b := surface(skin, x + STEP, z)
	var c := surface(skin, x, z - STEP)
	var d := surface(skin, x, z + STEP)
	return Vector2(0.0 if is_nan(a) or is_nan(b) else (b - a) / (STEP * 2.0), 0.0 if is_nan(c) or is_nan(d) else (d - c) / (STEP * 2.0))


## Quanto um ponto de grossura `r` tem de andar para sair da casa: para um lado, por cima ou, no beiral, por baixo. Das saídas vale a que o deixa mais
## perto de onde estava (`back`, do ponto ao lugar anterior dele; zero = a mais curta): sem isto o pé trocaria de lado do beiral de um quadro para o outro.
static func push(skin: Dictionary, q: Vector3, r: float, back: Vector3 = Vector3.ZERO) -> Vector3:
	var worst := Vector3.ZERO
	var flat := Vector2(q.x, q.z)
	var ground := NAN
	var over := false
	for strip: Rect2 in skin.strips: # a casa, da rua ao telhado
		if not strip.grow(r).has_point(flat):
			continue
		var high: float = skin.base
		if strip.has_point(flat):
			over = true
			ground = surface(skin, q.x, q.z)
			high = skin.base if is_nan(ground) else ground
		if q.y < high + r:
			worst = _longer(worst, _leave(AABB(Vector3(strip.position.x, -1.0, strip.position.y), Vector3(strip.size.x, 1.0 + high, strip.size.y)), q, r, 0.0, false, back))
	for tile: Dictionary in skin.tiles:
		var box: AABB = tile.box
		if q.y <= box.position.y - r or q.y >= box.end.y + r * float(skin.steep): # por baixo ou por cima da peça inteira
			continue
		if Vector2(q.x - clampf(q.x, box.position.x, box.end.x), q.z - clampf(q.z, box.position.z, box.end.z)).length() >= r:
			continue
		if is_nan(tile.slab):
			var x := clampf(q.x, box.position.x, box.end.x)
			var z := clampf(q.z, box.position.z, box.end.z)
			var under := _low(tile.downs, x, z) if not tile.downs.is_empty() else box.position.y
			var top := maxf(ground if not is_nan(ground) and x == q.x and z == q.z else surface(skin, x, z), under)
			if q.y <= under - r or q.y >= top + r * float(skin.steep):
				continue
			var here := AABB(Vector3(box.position.x, under, box.position.z), Vector3(box.size.x, top - under, box.size.z))
			worst = _longer(worst, _leave(here, q, r, r * (sqrt(1.0 + slope(skin, x, z).length_squared()) - 1.0), not over, back))
			continue
		worst = _longer(worst, _leave(AABB(box.position, Vector3(box.size.x, tile.slab - box.position.y, box.size.z)), q, r, 0.0, not over, back))
		if tile.rim > 0.0 and q.y < box.end.y + r: # a platibanda: quatro muretas em volta da laje
			for edge: AABB in _rims(box, tile.rim):
				worst = _longer(worst, _leave(edge, q, r, 0.0, not over, back))
	return worst


static func _rims(box: AABB, rim: float) -> Array[AABB]:
	return [AABB(box.position, Vector3(rim, box.size.y, box.size.z)), AABB(Vector3(box.end.x - rim, box.position.y, box.position.z), Vector3(rim, box.size.y, box.size.z)),
		AABB(box.position, Vector3(box.size.x, box.size.y, rim)), AABB(Vector3(box.position.x, box.position.y, box.end.z - rim), Vector3(box.size.x, box.size.y, rim))]


static func _longer(a: Vector3, b: Vector3) -> Vector3:
	return b if b.length_squared() > a.length_squared() else a


## A saída da caixa: a que acaba mais perto de `back`. `extra` = o que a inclinação pede a mais por cima; `below` = pode sair por baixo.
static func _leave(box: AABB, q: Vector3, r: float, extra: float, below: bool, back: Vector3) -> Vector3:
	var low := box.position - Vector3(r, r, r)
	var high := box.end + Vector3(r, r + extra, r)
	if q.x <= low.x or q.x >= high.x or q.y <= low.y or q.y >= high.y or q.z <= low.z or q.z >= high.z:
		return Vector3.ZERO
	var best := Vector3(0, high.y - q.y, 0)
	var ways: Array[Vector3] = [Vector3(low.x - q.x, 0, 0), Vector3(high.x - q.x, 0, 0), Vector3(0, 0, low.z - q.z), Vector3(0, 0, high.z - q.z)]
	if below:
		ways.append(Vector3(0, low.y - q.y, 0))
	for way in ways:
		if way.distance_squared_to(back) < best.distance_squared_to(back):
			best = way
	return best


## A ponta do beiral por fora do ponto `at` da parede, no rumo `out`: {reach (quanto passa da parede), top, under}. Sem telhado por cima, o alto da parede.
static func lip(skin: Dictionary, at: Vector2, out: Vector2) -> Dictionary:
	const IN := 0.06
	var best := {"reach": 0.0, "top": skin.base, "under": skin.base}
	var from := at - out * IN
	for tile: Dictionary in skin.tiles:
		var box: AABB = tile.box
		if not _over(box, from.x, from.y):
			continue
		var reach := INF
		if absf(out.x) > 0.001:
			reach = minf(reach, ((box.end.x if out.x > 0.0 else box.position.x) - at.x) / out.x)
		if absf(out.y) > 0.001:
			reach = minf(reach, ((box.end.z if out.y > 0.0 else box.position.z) - at.y) / out.y)
		if reach < best.reach:
			continue
		var tip := at + out * (reach - 0.005)
		var under := _low(tile.downs, tip.x, tip.y)
		best = {"reach": reach, "top": surface(skin, tip.x, tip.y), "under": under if under < INF else box.position.y}
	return best


## A parede de fora mais perto de `point`: {at, out}. De dentro da planta (o corpo já no telhado), a que o motor diz (`hold`, um ponto dela) ou a mais
## perto por que se sai.
static func wall(skin: Dictionary, point: Vector2, hold: Variant = null) -> Dictionary:
	if not skin.cells.has(Vector2i(point.floor())):
		var near := Vector2.INF
		for strip: Rect2 in skin.strips:
			var one := Vector2(clampf(point.x, strip.position.x, strip.end.x), clampf(point.y, strip.position.y, strip.end.y))
			if one.distance_squared_to(point) < near.distance_squared_to(point):
				near = one
		if near.distance_to(point) > 0.0005:
			return {"at": near, "out": (point - near).normalized()}
	if hold is Vector2:
		for dir in DIRS:
			if not skin.cells.has(Vector2i((hold + dir * 0.02).floor())) and skin.cells.has(Vector2i((hold - dir * 0.02).floor())):
				return {"at": hold, "out": dir}
	var best := {}
	var nearest := INF
	for dir in DIRS:
		var cell := Vector2i(point.floor())
		while skin.cells.has(cell):
			cell += Vector2i(dir)
		var edge := Vector2(cell) + Vector2(1.0 if dir.x < 0.0 else 0.0, 1.0 if dir.y < 0.0 else 0.0)
		var gap := absf((edge - point).dot(dir))
		if gap < nearest:
			nearest = gap
			best = {"at": point + dir * gap, "out": dir}
	return best


## O telhado do prédio que cobre o ponto; NAN = nenhum (pouso de um salto).
static func roof_under(buildings: Dictionary, point: Vector3) -> float:
	for node: Node in buildings.values():
		var shell: AABB = node.get_meta("shell", AABB())
		if _over(shell, point.x, point.z) and (node.get_meta("roof", {}) as Dictionary).get("cells", {}).has(Vector2i(floori(point.x), floori(point.z))):
			return surface(of(node), point.x, point.z) + float(node.get_meta("level", 0.0))
	return NAN


## O prédio em fatias, para a câmera de quem está nele por fora: a parede até o telhado e o telhado em degraus que cobrem as águas. O corpo de pé
## no telhado não está dentro de nenhuma, e a câmera não entra em nenhuma.
static func slabs(skin: Dictionary) -> Array:
	if skin.has("slabs"):
		return skin.slabs
	var out: Array = []
	for strip: Rect2 in skin.strips:
		out.append(AABB(Vector3(strip.position.x, 0, strip.position.y), Vector3(strip.size.x, skin.base, strip.size.y)))
	for tile: Dictionary in skin.tiles:
		var box: AABB = tile.box
		if not is_nan(tile.slab):
			out.append(AABB(box.position, Vector3(box.size.x, tile.slab - box.position.y, box.size.z)))
			continue
		var tall := box.size.y / LEVELS
		for level in LEVELS:
			var y := box.position.y + tall * level
			var low := box.position
			var high := box.end
			for plane: Plane in tile.ups: # as águas são retas com a planta: cada uma recua um lado
				var sideways := absf(plane.normal.x) > absf(plane.normal.z)
				var n := plane.normal.x if sideways else plane.normal.z
				var edge := (plane.d - plane.normal.y * y) / n
				var axis := 0 if sideways else 2
				if n > 0.0:
					high[axis] = minf(high[axis], edge)
				else:
					low[axis] = maxf(low[axis], edge)
			if high.x > low.x and high.z > low.z:
				out.append(AABB(Vector3(low.x, y, low.z), Vector3(high.x - low.x, tall, high.z - low.z)))
	if skin.level != 0.0:
		out = out.map(func(box: AABB) -> AABB: return AABB(box.position + Vector3(0, skin.level, 0), box.size))
	skin["slabs"] = out
	return out
