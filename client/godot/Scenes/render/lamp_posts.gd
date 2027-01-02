extends RefCounted
## #636: o poste do lampião ao lado da porta. Onde ele fica (`spot`) e onde ele está (`index`, por célula), para que nenhum corpo, de
## jogador ou de morador, o atravesse. Regra de colocação (a mesma para todo prédio): encostado na fachada (o eixo a WALL_GAP_M da parede)
## e a DOOR_AXIS_M do eixo da porta, do lado em que a fachada continua. Assim fica a >= 0,6 m do eixo da porta e da linha da calçada (o
## centro da fileira de células na frente da parede, por onde o motor leva quem passa e onde quem chega para) e nunca no degrau.
## Colisão (quem ainda pode chegar perto: o jogador solto no WASD, o morador desviado de quem está parado ou espalhado numa célula cheia):
## `push_out` e `near` mantêm o centro do corpo a CLEAR_M do eixo do poste (raio do corpo + raio do poste).

const Grid := preload("res://Scenes/grid.gd")

const POLE_M := 0.05 ## raio do poste na base (m)
const POLE_TALL_M := 1.95 ## #214: a altura do poste: o lampião da porta fica acima da cabeça e abaixo do toldo e da varanda (era 1,28 m)
const BULB_M := 0.13 ## raio do globo do lampião (m)
const WALL_GAP_M := 0.14 ## do eixo do poste à face de fora da parede (m): encostado, com o globo inteiro fora dela
const DOOR_AXIS_M := 0.68 ## do eixo do poste ao eixo da porta (m): a porta tem 0,84 m; o poste fica 0,26 m além da ombreira, ainda na célula da porta
const CLEAR_M := 0.35 ## do centro de um corpo ao eixo do poste (m): o raio do corpo (0,3 m) mais o do poste
const WAY_M := 0.6 ## #669: do eixo da porta e da linha da calçada à borda mais perto de um enfeite de chão (m)
const PROP_DEPTH_M := 0.14 ## #669: quanto o enfeite de chão sai da parede (m): a calçada passa a 0,75 m dela
const ROW_STEP_M := 0.15 ## #669: entre os pontos que fazem as vezes de poste na frente de um enfeite comprido (m)

var by_cell: Dictionary = {} ## Vector2i -> PackedVector2Array (x, z em unidades): os postes ao alcance de um corpo nessa célula
var props: Dictionary = {} ## #669: id do prédio -> Array[Rect2], a planta dos enfeites de chão dele (unidades)
var moved: Dictionary = {} ## #673: células em que um ponto entrou ou saiu desde a última conferência (o NpcRenderer lê e limpa)
var _of: Dictionary = {} ## id do prédio -> PackedVector2Array dos pontos dele no índice (os postes e a frente dos enfeites)
var faces: Dictionary = {} ## #540: id do prédio -> para onde a fachada do poste dele olha (a mancha de luz na parede)
var lamps_moved := false ## #540: algum poste de lampião nasceu, mudou ou saiu (`lamp_glow.gd` lê e limpa)
var _lamps: Dictionary = {} ## id do prédio -> PackedVector2Array só dos postes de lampião


## O meio do globo do lampião (unidades acima do chão).
static func bulb_y() -> float:
	return Grid.units(POLE_TALL_M + 0.08)


## Onde fica o poste da porta da célula `cell` (do prédio, `cells` = a planta) que abre para `face` (unitária, no chão). A parede de fora
## fica a meia célula do centro da célula da porta (o vão do motor fica na aresta).
static func spot(cell: Vector2i, face: Vector3, cells: Dictionary) -> Vector3:
	var side := Vector3(face.z, 0, face.x)
	var side_cell := Vector2i(roundi(side.x), roundi(side.z))
	if not cells.has(cell + side_cell) and cells.has(cell - side_cell):
		side = -side # a fachada continua do outro lado (porta na quina do prédio)
	return Grid.flat(cell) + face * (0.5 + Grid.units(WALL_GAP_M)) + side * Grid.units(DOOR_AXIS_M)


static func clearance() -> float:
	return Grid.units(CLEAR_M)


# --- #669: os enfeites de chão da fachada (cerca, barril, caixote, bigorna, pilha do canteiro) ------------------------------------

## O lado da fachada (unitário, no chão) em que as medidas "ao longo" são positivas: o mesmo do poste.
static func side_of(face: Vector3) -> Vector3:
	return Vector3(face.z, 0, face.x)


## Os trechos livres da fachada para enfeite de chão, em metros ao longo de `side_of(face)` a partir do eixo da porta: do que fica a
## WAY_M do eixo até onde a fachada acaba, sem os postes (`lamps`) dela. `door` = a porta no chão, na face de fora da parede.
static func free_runs(cells: Dictionary, door: Vector3, face: Vector3, lamps: PackedVector2Array) -> Array[Vector2]:
	var side := side_of(face)
	var step := Vector2i(roundi(side.x), roundi(side.z))
	var front := Vector2i(roundi(face.x), roundi(face.z))
	var inside := door - face * 0.5
	var from := Vector2i(floori(inside.x), floori(inside.z))
	var out: Array[Vector2] = []
	for way: int in [1, -1]:
		var count := 0
		while cells.has(from + step * way * (count + 1)) and not cells.has(from + step * way * (count + 1) + front):
			count += 1
		var run := Vector2(WAY_M, (0.5 + count) * Grid.cell_meters)
		for lamp in lamps:
			var rel := Vector3(lamp.x, 0, lamp.y) - door
			var along := rel.dot(side) * way * Grid.cell_meters
			if absf(rel.dot(face)) < 0.5 and along > 0.0 and along < run.y:
				run.x = maxf(run.x, along + BULB_M + 0.02)
		if run.y > run.x:
			out.append(run if way == 1 else Vector2(-run.y, -run.x))
	return out


## Reserva em `runs` um pedaço de `least` a `most` metros, o mais perto da porta que couber (`longest`: no maior trecho livre).
## Devolve [de, até] em metros ao longo da fachada; INF se não cabe (fachada de uma célula só).
static func take(runs: Array[Vector2], least: float, most: float, longest := false) -> Vector2:
	var best := -1
	for i in runs.size():
		if runs[i].y - runs[i].x < least - 0.0001:
			continue
		if best < 0 or (runs[i].y - runs[i].x > runs[best].y - runs[best].x if longest else _near_end(runs[i]) < _near_end(runs[best])):
			best = i
	if best < 0:
		return Vector2.INF
	var run := runs[best]
	var width := minf(most, run.y - run.x)
	if run.x >= 0.0:
		runs[best] = Vector2(run.x + width + 0.03, run.y)
		return Vector2(run.x, run.x + width)
	runs[best] = Vector2(run.x, run.y - width - 0.03)
	return Vector2(run.y - width, run.y)


static func _near_end(run: Vector2) -> float:
	return minf(absf(run.x), absf(run.y))


## A planta (unidades) das peças de `root` que tocam o chão, medida na malha desenhada. `only` = só as peças com esses nomes.
static func ground_rects(root: Node3D, only: Array[String] = []) -> Array[Rect2]:
	var out: Array[Rect2] = []
	for piece in root.get_children():
		if not (piece is MeshInstance3D) or not (only.is_empty() or only.any(func(n: String) -> bool: return String(piece.name).trim_prefix("@").begins_with(n))):
			continue
		var box: AABB = (piece as MeshInstance3D).transform * (piece as MeshInstance3D).mesh.get_aabb()
		if box.position.y <= 0.1:
			out.append(Rect2(box.position.x, box.position.z, box.size.x, box.size.z))
	return out


## (do eixo da porta, da linha da calçada), em metros, à borda mais perto da planta `rect`. A linha é o centro da fileira de células na
## frente da parede; `door` e `face` como em `free_runs`.
static func way_gaps(rect: Rect2, door: Vector3, face: Vector3) -> Vector2:
	var side := side_of(face)
	var a := Vector3(rect.position.x, 0, rect.position.y) - door
	var b := Vector3(rect.end.x, 0, rect.end.y) - door
	return Vector2(_gap(a.dot(side), b.dot(side), 0.0), _gap(a.dot(face), b.dot(face), 0.5)) * Grid.cell_meters


static func _gap(a: float, b: float, at: float) -> float:
	return maxf(0.0, maxf(minf(a, b) - at, at - maxf(a, b)))


## Os pontos que fazem as vezes de poste na planta `rect` de um enfeite: a fileira rente à frente dele (`face`); fino, um só no meio.
static func row(rect: Rect2, face: Vector3) -> PackedVector2Array:
	var out := PackedVector2Array()
	var side := side_of(face).abs()
	var width := rect.size.dot(Vector2(side.x, side.z))
	var depth := rect.size.dot(Vector2(absf(face.x), absf(face.z)))
	var pole := Grid.units(POLE_M)
	var middle := rect.get_center() + Vector2(face.x, face.z) * maxf(0.0, depth / 2.0 - pole)
	var span := width - pole * 2.0
	var count := 1 if span <= 0.0 else ceili(span / Grid.units(ROW_STEP_M)) + 1
	for i in count:
		out.append(middle + Vector2(side.x, side.z) * (0.0 if count == 1 else span * (float(i) / (count - 1) - 0.5)))
	return out


## A distância (m) de `at` (unidades) à borda da planta mais perto; 0 em cima dela, INF sem nenhuma.
static func nearest_prop_m(at: Vector2, rects: Array) -> float:
	var best := INF
	for rect: Rect2 in rects:
		best = minf(best, at.distance_to(at.clamp(rect.position, rect.end)))
	return best * Grid.cell_meters if best < INF else INF


## Guarda os postes do prédio `id` (troca os de antes) e os enfeites de chão dele (`rects`, virados para `face`). Cada ponto entra em toda
## célula que um corpo ao alcance dele pode ocupar.
func put(id: int, lamps: PackedVector2Array, rects: Array = [], face := Vector3(0, 0, 1)) -> void:
	drop(id)
	if not lamps.is_empty():
		_lamps[id] = lamps
		faces[id] = face
		lamps_moved = true
	if not rects.is_empty():
		props[id] = rects
	var posts := lamps.duplicate()
	for rect: Rect2 in rects:
		posts.append_array(row(rect, face))
	if posts.is_empty():
		return
	_of[id] = posts
	var reach := clearance()
	for post in posts:
		for cell in _cells_around(post, reach):
			var list: PackedVector2Array = by_cell.get(cell, PackedVector2Array())
			list.append(post)
			by_cell[cell] = list
			moved[cell] = true


## A cidade saiu da vista (mapa-múndi): nenhum poste fica.
func clear() -> void:
	for cell in by_cell:
		moved[cell] = true
	for index: Dictionary in [by_cell, props, faces, _of, _lamps]:
		index.clear()
	lamps_moved = true


func drop(id: int) -> void:
	lamps_moved = _lamps.erase(id) or lamps_moved
	faces.erase(id)
	props.erase(id)
	var posts: PackedVector2Array = _of.get(id, PackedVector2Array())
	if posts.is_empty():
		return
	_of.erase(id)
	var reach := clearance()
	for post in posts:
		for cell in _cells_around(post, reach):
			var list: PackedVector2Array = by_cell.get(cell, PackedVector2Array())
			moved[cell] = true
			var at := list.find(post)
			if at >= 0:
				list.remove_at(at)
			if list.is_empty():
				by_cell.erase(cell)
			else:
				by_cell[cell] = list


## Os postes a até `reach` (unidades) de `at`, sem repetir (a vizinhança do corpo do jogador).
func around(at: Vector2, reach: float) -> PackedVector2Array:
	var out := PackedVector2Array()
	for x in range(floori(at.x - reach), floori(at.x + reach) + 1):
		for y in range(floori(at.y - reach), floori(at.y + reach) + 1):
			for post in by_cell.get(Vector2i(x, y), PackedVector2Array()):
				if not out.has(post) and post.distance_to(at) <= reach:
					out.append(post)
	return out


## Os postes como plantas quadradas para o rumo do corpo do jogador (`player_body.steer`, que mantém o centro a `body_reach` da borda):
## o meio lado é o que falta para o centro ficar a CLEAR_M do eixo.
static func obstacles(posts: PackedVector2Array, body_reach: float) -> Array[Rect2]:
	var half := maxf(clearance() - body_reach, Grid.units(POLE_M))
	var out: Array[Rect2] = []
	for post in posts:
		out.append(Rect2(post - Vector2(half, half), Vector2(half, half) * 2.0))
	return out


## Todos os postes de lampião (o relatório da gravação mede o mais perto do corpo).
func all() -> PackedVector2Array:
	var out := PackedVector2Array()
	for id in _lamps:
		out.append_array(_lamps[id])
	return out


## Os postes ao alcance de um corpo em `at` (unidades, x/z).
func near(at: Vector2) -> PackedVector2Array:
	return by_cell.get(Vector2i(floori(at.x), floori(at.y)), PackedVector2Array())


## `at` fora do alcance de cada poste de `posts` (empurrado na direção de quem está, a `clear` do eixo). Sem poste perto, o mesmo ponto.
static func push_out(at: Vector2, posts: PackedVector2Array, clear: float) -> Vector2:
	var out := at
	for post in posts:
		var away := out - post
		var gap := away.length()
		if gap >= clear:
			continue
		out = post + (away / gap if gap > 0.0001 else Vector2.RIGHT) * clear
	return out


## A distância (m, no chão) do ponto `at` (unidades) ao poste mais perto de `posts`; INF sem poste.
static func nearest_m(at: Vector2, posts: PackedVector2Array) -> float:
	var best := INF
	for post in posts:
		best = minf(best, at.distance_to(post))
	return best * Grid.cell_meters if best < INF else INF


static func _cells_around(post: Vector2, reach: float) -> Array[Vector2i]:
	var out: Array[Vector2i] = []
	for x in range(floori(post.x - reach), floori(post.x + reach) + 1):
		for y in range(floori(post.y - reach), floori(post.y + reach) + 1):
			out.append(Vector2i(x, y))
	return out
