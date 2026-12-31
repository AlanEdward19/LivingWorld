extends RefCounted
## #689: o chão em volta do mapa, para o planeta e o jogo falarem da mesma terra: tamanho das árvores, por onde os rios saem, até onde vai a
## lavoura e que árvores continuam além da borda. Contas puras; o desenho é de `cosmos_fringe.gd` (3D) e `shaders/cosmos/country.gdshaderinc`.

const Scenery := preload("res://Scenes/scenery.gd")
const Surface := preload("res://Scenes/render/terrain_surface.gd")
const FIELD_M2 := 24000.0 ## terra lavrada, em pousio e de pasto por pessoa
const FARM_MIN := 260.0
const FARM_MAX := 3200.0
const MOUTHS := 2 ## no máximo tantos rios seguem para fora do mapa
const FRINGE_SHARE := 0.8 ## a faixa de árvores 3D além da borda, em larguras do mapa
const FRINGE_M := Vector2(50.0, 150.0)
const FRINGE_TREES := 4000 ## e nunca mais que isto: num mapa grande a faixa é mais estreita
const THIN_FROM := 0.25 ## fração da faixa em que a mata começa a rarear, até sumir no fim dela
const ROAD_CLEAR := 6.0 ## metros livres de cada lado do meio da estrada
const SAMPLE := 400

static var _trees := {}
static var _trees_of := 0


## {tree_tall: Vector2(baixa, alta) em metros, tree_wide: raio da copa pela altura, tree_trunk: fração sem galho}, da mesma conta do mapa.
static func trees() -> Dictionary:
	var table: Dictionary = Scenery.Grid.trees
	if _trees.is_empty() or _trees_of != table.hash():
		_trees_of = table.hash()
		_trees = _measure()
	return _trees


static func _measure() -> Dictionary:
	var tall: Array[float] = []
	var wide := 0.0
	var trunk := 0.0
	for i in SAMPLE:
		var cell := Vector2i(i % 20, i / 20)
		var made: Array = Scenery.tree_transforms(cell, Vector3.ZERO)
		var crown: Transform3D = made[1]
		var half: float = Scenery.CROWN_HEIGHT * 0.5 * crown.basis.y.length()
		var top: float = crown.origin.y + half
		tall.append(top * Scenery.Grid.cell_meters)
		wide += Scenery.CROWN_RADIUS * crown.basis.x.length() / top
		trunk += maxf(crown.origin.y - half, 0.0) / top
	tall.sort()
	return {"tree_tall": Vector2(tall[SAMPLE / 10], tall[SAMPLE * 9 / 10]), "tree_wide": wide / SAMPLE, "tree_trunk": trunk / SAMPLE}


## Raio (m) da terra trabalhada em volta das cidades do mapa.
static func farm_reach(cities: Dictionary) -> float:
	var people := 0.0
	for id in cities:
		people += float(cities[id].get("population", 0))
	return clampf(sqrt(people * FIELD_M2 / PI), FARM_MIN, FARM_MAX)


## Onde os rios do mapa cruzam a borda: {river_out: [Vector4(leste, sul do meio do mapa em metros, direção para fora)], river_half: meia largura}.
static func river_mouths(rivers: Dictionary, size: Vector2i, cell_m: float) -> Dictionary:
	var rows := []
	for side in 4:
		var long: int = size.x if side < 2 else size.y
		var from := -1
		for i in long + 1:
			var cell := Vector2i(i, 0 if side == 0 else size.y - 1) if side < 2 else Vector2i(0 if side == 2 else size.x - 1, i)
			var wet: bool = i < long and rivers.has(cell)
			if wet and from < 0:
				from = i
			elif not wet and from >= 0:
				rows.append({"side": side, "at": (from + i) * 0.5, "wide": i - from})
				from = -1
	rows.sort_custom(func(a, b) -> bool: return a.wide > b.wide)
	var out: Array[Vector4] = []
	var half := 0.0
	for row in rows.slice(0, MOUTHS):
		var at := Vector2(row.at, 0.0 if row.side == 0 else float(size.y)) if row.side < 2 else Vector2(0.0 if row.side == 2 else float(size.x), row.at)
		var way: Vector2 = [Vector2(0, -1), Vector2(0, 1), Vector2(-1, 0), Vector2(1, 0)][row.side]
		way = (way + (at - Vector2(size) * 0.5).normalized() * 0.6).normalized()
		at = (at - Vector2(size) * 0.5) * cell_m
		out.append(Vector4(at.x, at.y, way.x, way.y))
		half = maxf(half, minf(row.wide * 0.5, 4.0) * cell_m)
	return {"river_out": out, "river_half": half}


## O leito fora do mapa: quanto ele se afasta para o lado a `s` metros da borda. A MESMA conta de `course` em `country.gdshaderinc`.
static func course(s: float, seed: float) -> float:
	return (1.0 - exp(-s / 60.0)) * (8.0 * sin(s / 34.0 + seed) + 32.0 * sin(s / 150.0 + seed * 2.3)) + (1.0 - exp(-s / 700.0)) * 210.0 * sin(s / 900.0 + seed * 1.7)


## Distância (m) de um ponto (metros do meio do mapa) ao leito mais próximo fora do mapa.
static func to_river(g: Vector2, mouths: Array) -> float:
	var best := INF
	for m: Vector4 in mouths:
		var d := g - Vector2(m.x, m.y)
		var way := Vector2(m.z, m.w)
		var s := d.dot(way)
		if s > 0.0:
			best = minf(best, absf(d.dot(Vector2(-way.y, way.x)) - course(s, river_seed(m))))
	return best


## Distância (m) ao meio da estrada mais perto das três que saem do mapa: a MESMA conta de `to_road` em `country.gdshaderinc`.
static func to_road(g: Vector2, half_x: float, mouths: Array) -> float:
	var best := INF
	var turn: float = atan2(mouths[0].w, mouths[0].z) + 0.9 if not mouths.is_empty() else 0.4
	for i in 3:
		var a := turn + i * 2.1
		var way := Vector2.from_angle(a)
		var s := g.dot(way) - half_x
		if s > 0.0:
			best = minf(best, absf(g.dot(Vector2(-way.y, way.x)) - course(s, a * 3.0) * 0.7))
	return best


static func river_seed(m: Vector4) -> float:
	return fposmod(m.x * 0.013 + m.y * 0.029, TAU)


## Quantos metros de faixa além da borda.
static func fringe_m(size: Vector2i, cell_m: float) -> float:
	var wide := clampf(minf(size.x, size.y) * cell_m * FRINGE_SHARE, FRINGE_M.x, FRINGE_M.y)
	while wide > 12.0:
		var units := wide / cell_m
		var cells := (size.x + 2.0 * units) * (size.y + 2.0 * units) - float(size.x * size.y)
		if cells * Scenery.TREE_CHANCE * 0.6 <= FRINGE_TREES:
			break
		wide *= 0.85
	return wide


## Quanto da mata do mapa ainda há a `off` metros da borda: cheia junto dele, nenhuma no fim da faixa, com um dente que não deixa linha reta.
static func thinning(off: float, wide: float, ragged: float) -> float:
	return 1.0 - smoothstep(THIN_FROM, 1.0, off / maxf(wide, 1.0) + (ragged - 0.5) * 0.7)


## As células com árvore além da borda, das mais perto para as mais longe: {célula: 0} para `Scenery.build`. O sorteio é o do mapa.
static func fringe_cells(size: Vector2i, cell_m: float, mouths: Dictionary) -> Dictionary:
	var wide := fringe_m(size, cell_m)
	var reach := int(ceil(wide / cell_m))
	var found := []
	var noise := FastNoiseLite.new()
	noise.seed = 689
	noise.frequency = cell_m / 34.0
	var bank: float = float(mouths.get("river_half", 0.0)) + 2.5
	for y in range(-reach, size.y + reach):
		for x in range(-reach, size.x + reach):
			if x >= 0 and y >= 0 and x < size.x and y < size.y:
				continue
			var cell := Vector2i(x, y)
			if Scenery.cell_hash(cell) >= Scenery.TREE_CHANCE:
				continue
			var off := Vector2(maxf(maxf(-x, x - size.x + 1), 0.0), maxf(maxf(-y, y - size.y + 1), 0.0)).length() * cell_m
			var ragged := noise.get_noise_2d(x, y) * 0.7 + 0.5
			if off > wide or Scenery.cell_hash(cell, 11) > thinning(off, wide, ragged):
				continue
			var g := (Vector2(cell) + Vector2(0.5, 0.5) - Vector2(size) * 0.5) * cell_m
			if not mouths.get("river_out", []).is_empty() and to_river(g, mouths.river_out) < bank:
				continue
			if to_road(g, size.x * cell_m * 0.5, mouths.get("river_out", [])) < ROAD_CLEAR:
				continue
			found.append([off + Scenery.cell_hash(cell, 12) * wide * 0.3, cell])
	found.sort_custom(func(a, b) -> bool: return a[0] < b[0])
	var out := {}
	for f in found.slice(0, FRINGE_TREES):
		out[f[1]] = 0
	return out


## A cor do chão da borda na estação de agora (a mesma conta do terreno: `muted(cor * escala + deslocamento)`), sem o ruído.
static func edge_color(land: Dictionary) -> Vector3:
	var c: Vector3 = land.average * land.get("tint_scale", Vector3.ONE) + land.get("tint_offset", Vector3.ZERO)
	var v := maxf(c.x, maxf(c.y, c.z))
	var s := (v - minf(c.x, minf(c.y, c.z))) / v if v > 0.0 else 0.0
	return Vector3.ONE * v - (Vector3.ONE * v - c) * (0.55 / s) if s > 0.55 else c
