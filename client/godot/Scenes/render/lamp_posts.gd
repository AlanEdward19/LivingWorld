extends RefCounted
## #636: o poste do lampião ao lado da porta. Onde ele fica (`spot`) e onde ele está (`index`, por célula), para que nenhum corpo, de
## jogador ou de morador, o atravesse. Regra de colocação (a mesma para todo prédio): encostado na fachada (o eixo a WALL_GAP_M da parede)
## e a DOOR_AXIS_M do eixo da porta, do lado em que a fachada continua. Assim fica a >= 0,6 m do eixo da porta e da linha da calçada (o
## centro da fileira de células na frente da parede, por onde o motor leva quem passa e onde quem chega para) e nunca no degrau.
## Colisão (quem ainda pode chegar perto: o jogador solto no WASD, o morador desviado de quem está parado ou espalhado numa célula cheia):
## `push_out` e `near` mantêm o centro do corpo a CLEAR_M do eixo do poste (raio do corpo + raio do poste).

const Grid := preload("res://Scenes/grid.gd")

const POLE_M := 0.05 ## raio do poste na base (m)
const BULB_M := 0.13 ## raio do globo do lampião (m)
const WALL_GAP_M := 0.14 ## do eixo do poste à face de fora da parede (m): encostado, com o globo inteiro fora dela
const DOOR_AXIS_M := 0.68 ## do eixo do poste ao eixo da porta (m): a porta tem 0,84 m; o poste fica 0,26 m além da ombreira, ainda na célula da porta
const CLEAR_M := 0.35 ## do centro de um corpo ao eixo do poste (m): o raio do corpo (0,3 m) mais o do poste

var by_cell: Dictionary = {} ## Vector2i -> PackedVector2Array (x, z em unidades): os postes ao alcance de um corpo nessa célula
var _of: Dictionary = {} ## id do prédio -> PackedVector2Array dos postes dele


## Onde fica o poste da porta da célula `cell` (do prédio, `cells` = a planta) que abre para `face` (unitária, no chão). A parede de fora
## fica a meia célula do centro da célula da porta (o vão do motor fica na aresta).
static func spot(cell: Vector2i, face: Vector3, cells: Dictionary) -> Vector3:
	var side := Vector3(face.z, 0, face.x)
	var side_cell := Vector2i(roundi(side.x), roundi(side.z))
	if not cells.has(cell + side_cell) and cells.has(cell - side_cell):
		side = -side # a fachada continua do outro lado (porta na quina do prédio)
	return Grid.to_world(cell) + face * (0.5 + Grid.units(WALL_GAP_M)) + side * Grid.units(DOOR_AXIS_M)


static func clearance() -> float:
	return Grid.units(CLEAR_M)


## Guarda os postes do prédio `id` (troca os de antes). Cada poste entra em toda célula que um corpo ao alcance dele pode ocupar.
func put(id: int, posts: PackedVector2Array) -> void:
	drop(id)
	if posts.is_empty():
		return
	_of[id] = posts
	var reach := clearance()
	for post in posts:
		for cell in _cells_around(post, reach):
			var list: PackedVector2Array = by_cell.get(cell, PackedVector2Array())
			list.append(post)
			by_cell[cell] = list


func drop(id: int) -> void:
	var posts: PackedVector2Array = _of.get(id, PackedVector2Array())
	if posts.is_empty():
		return
	_of.erase(id)
	var reach := clearance()
	for post in posts:
		for cell in _cells_around(post, reach):
			var list: PackedVector2Array = by_cell.get(cell, PackedVector2Array())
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


## Todos os postes (o relatório da gravação mede o mais perto do corpo).
func all() -> PackedVector2Array:
	var out := PackedVector2Array()
	for id in _of:
		out.append_array(_of[id])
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
