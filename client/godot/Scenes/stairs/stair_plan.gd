extends RefCounted
## #182: a escada de uma célula, em leque em volta de um pilar: de que lado se entra, onde fica cada degrau e a linha por onde o corpo sobe.
## Só conta, sem nós: o desenho é do `stair_mesh.gd` e o passo é do `stair_climb.gd`. Plano em células absolutas (x, z), altura em unidades
## acima do piso do lance. Cada lance sai do piso pelo lado de entrada, dá a volta no pilar e acaba num patamar do mesmo lado, um andar acima.

const Grid := preload("res://Scenes/grid.gd")
const WallPanels := preload("res://Scenes/wall_panels.gd")
const DIRS: Array[Vector2i] = [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]
const RISER_M := 0.185 ## o espelho que se procura; o de verdade divide o andar em partes iguais
const LAND := PI / 4.0 ## o patamar de chegada, em volta do pilar
const WALK := 0.62 ## onde se pisa: fração da meia largura
const OPEN_INSET := 0.03 ## células: o lado aberto, menos a espessura do guarda-corpo
const OUT := 0.17 ## células além da borda onde o corpo já está no cômodo

var cell := Vector2i.ZERO ## célula absoluta
var level := 0 ## o piso de onde o lance sai
var center := Vector2.ZERO
var half := Vector2(0.47, 0.47) ## meia largura do vão livre, das paredes ao guarda-corpo
var side := Vector2i(0, 1) ## por onde se entra, embaixo
var side_up := Vector2i(0, 1) ## e por onde se sai, em cima
var open: Array[Vector2i] = [] ## os lados sem parede embaixo
var open_up: Array[Vector2i] = [] ## e em cima
var cut: Array[Vector2i] = [] ## os lados abertos de onde só se sai passando pela escada, embaixo: ficam livres para o corpo
var cut_up: Array[Vector2i] = [] ## e em cima
var count := 16 ## espelhos
var tall := 2.0
var turn := TAU ## o giro do lance inteiro, com o patamar
var top := true ## não sai outro lance do piso de cima
var points: PackedVector3Array = [] ## a linha do corpo: (x, altura, z)
var lengths := PackedFloat32Array() ## quanto se andou, no plano, até cada ponto
var land_at := 0.0 ## onde, na linha, começa o patamar de cima
var foot_at := 0.0 ## e onde está o primeiro degrau


static func angle_of(dir: Vector2i) -> float:
	return atan2(float(dir.y), float(dir.x))


func riser() -> float:
	return tall / float(count)


func tread_turn() -> float:
	return (turn - LAND) / float(count - 1)


func seam() -> float:
	return angle_of(side)


## A borda do vão livre no rumo `angle`, a partir do pilar.
func edge(angle: float, inset := 0.0) -> Vector2:
	var way := Vector2(cos(angle), sin(angle))
	return way * minf((half.x - inset) / maxf(absf(way.x), 0.00001), (half.y - inset) / maxf(absf(way.y), 0.00001))


## De que lado da célula fica a borda no rumo `angle`.
func side_at(angle: float) -> Vector2i:
	var at := edge(angle)
	if half.x - absf(at.x) < half.y - absf(at.y):
		return Vector2i(int(signf(at.x)), 0)
	return Vector2i(0, int(signf(at.y)))


## Os ângulos entre `from` e `to` com as quinas do vão no meio, na ordem.
func corners(from: float, to: float) -> PackedFloat32Array:
	var out := PackedFloat32Array([from])
	var quina := atan2(half.y, half.x)
	var found: Array[float] = []
	for base: float in [quina, PI - quina, PI + quina, TAU - quina]:
		for lap in range(-2, 4):
			var at := base + TAU * lap
			if at > from + 0.001 and at < to - 0.001:
				found.append(at)
	found.sort()
	for at in found:
		out.append(at)
	out.append(to)
	return out


func setup() -> void:
	count = maxi(3, roundi(tall * Grid.cell_meters / RISER_M))
	turn = TAU + wrapf(angle_of(side_up) - angle_of(side), -PI, PI)
	if turn < PI * 1.4:
		turn += TAU # de um lado ao oposto: volta e meia, com a cabeça livre
	var pace := tread_turn()
	var from := seam()
	var raw: PackedVector3Array = []
	var into := Vector2(side)
	var along := into.orthogonal() * -1.0 # o lado para onde o lance gira
	var ring := half * WALK
	var flat := func(at: Vector2, high: float) -> Vector3: return Vector3(center.x + at.x, high, center.y + at.y)
	var gate := absf(into.x) * half.x + absf(into.y) * half.y
	raw.append(flat.call(into * (gate + OUT) + along * 0.1, 0.0))
	raw.append(flat.call(into * (gate + 0.02) + along * 0.11, 0.0))
	var samples := (count - 1) * 2
	var foot := raw.size()
	for k in range(1, samples + 1):
		var a := from + pace * 0.5 * k
		raw.append(flat.call(Vector2(cos(a), sin(a)) * ring, riser() * (0.5 * k + 0.5)))
	var land := raw.size()
	var mid := from + turn - LAND * 0.5
	raw.append(flat.call(Vector2(cos(mid), sin(mid)) * ring, tall))
	var away := Vector2(side_up)
	var back := away.orthogonal()
	var gate_up := absf(away.x) * half.x + absf(away.y) * half.y
	raw.append(flat.call(away * (gate_up + 0.02) + back * 0.12, tall))
	raw.append(flat.call(away * (gate_up + OUT) + back * 0.12, tall))
	points = raw
	lengths = PackedFloat32Array([0.0])
	for i in range(1, points.size()):
		lengths.append(lengths[i - 1] + Vector2(points[i].x - points[i - 1].x, points[i].z - points[i - 1].z).length())
	foot_at = lengths[foot]
	land_at = lengths[land]


func length() -> float:
	return lengths[lengths.size() - 1]


## O corpo a `at` células do começo da linha: (x, altura, z).
func spot(at: float) -> Vector3:
	at = clampf(at, 0.0, length())
	var i := mini(maxi(lengths.bsearch(at), 1), lengths.size() - 1)
	var span := lengths[i] - lengths[i - 1]
	return points[i - 1].lerp(points[i], (at - lengths[i - 1]) / span if span > 0.00001 else 1.0)


## O rumo da linha ali, subindo (alisado: a câmera gira por ele).
func heading(at: float) -> Vector2:
	var a := spot(at - 0.06)
	var b := spot(at + 0.06)
	return Vector2(b.x - a.x, b.z - a.z).normalized()


## O ponto da linha mais perto de `at` (células), só entre `from` e `to`.
func nearest(at: Vector2, from: float, to: float) -> float:
	var best := from
	var near := INF
	var steps := 60
	for k in steps + 1:
		var d := lerpf(from, to, float(k) / steps)
		var p := spot(d)
		var gap := Vector2(p.x, p.z).distance_squared_to(at)
		if gap < near - 0.000001:
			near = gap
			best = d
	return best


## As escadas de uma casa: uma por andar que tem outro em cima. `floors[nível]` = {cells: {célula local: material}, shut: {aresta fechada: true},
## busy: {célula local com móvel: true}}; `stair` é o material da escada na planta do motor.
static func of(floors: Array, origin: Vector2i, stair: int) -> Array:
	var out: Array = []
	var sides: Array = []
	var at := Vector2i(-1, -1)
	for entry: Dictionary in floors:
		for local: Vector2i in entry.cells:
			if int(entry.cells[local]) == stair:
				at = local
				break
		if at.x >= 0:
			break
	if at.x < 0 or floors.size() < 2:
		return out
	var common := Vector2i.ZERO
	var best := -INF
	for dir in DIRS: # o mesmo lado em todos os andares, se há um: dá a volta certa
		var worst := INF
		for entry: Dictionary in floors:
			worst = minf(worst, _score(entry, at, dir))
		if worst > best:
			best = worst
			common = dir
	for entry: Dictionary in floors:
		var pick := common
		if best < 0.0:
			var mine := -INF
			for dir in DIRS:
				var score := _score(entry, at, dir)
				if score > mine:
					mine = score
					pick = dir
		sides.append(pick)
	for level in floors.size() - 1:
		if not floors[level].cells.has(at) or not floors[level + 1].cells.has(at):
			continue
		var plan = new()
		plan.cell = origin + at
		plan.level = level
		plan.tall = Grid.floor_height()
		plan.side = sides[level]
		plan.side_up = sides[level + 1]
		plan.top = level + 2 == floors.size()
		plan.open = _open_sides(floors[level], at)
		plan.open_up = _open_sides(floors[level + 1], at)
		plan.cut = _cut_off(floors[level], at, plan.side)
		plan.cut_up = _cut_off(floors[level + 1], at, plan.side_up)
		var lo := Vector2.ZERO
		var hi := Vector2.ONE
		for dir in DIRS:
			var inset := OPEN_INSET
			for entry: Dictionary in [floors[level], floors[level + 1]]:
				if shut(entry, at, dir):
					inset = maxf(inset, WallPanels.THICKNESS * (0.5 if entry.cells.has(at + dir) else 1.0))
			if dir.x > 0: hi.x = 1.0 - inset
			elif dir.x < 0: lo.x = inset
			elif dir.y > 0: hi.y = 1.0 - inset
			else: lo.y = inset
		plan.center = Vector2(plan.cell) + (lo + hi) * 0.5
		plan.half = (hi - lo) * 0.5
		plan.setup()
		out.append(plan)
	return out


static func shut(entry: Dictionary, at: Vector2i, dir: Vector2i) -> bool:
	var next := at + dir
	var first := at.y < next.y or at.y == next.y and at.x < next.x
	return not entry.cells.has(next) or entry.shut.has(WallPanels.edge_key(at if first else next, next if first else at))


static func _open_sides(entry: Dictionary, at: Vector2i) -> Array[Vector2i]:
	var out: Array[Vector2i] = []
	for dir in DIRS:
		if not shut(entry, at, dir):
			out.append(dir)
	return out


## As células a que se chega de `from` sem passar pela escada, por parede ou por móvel.
static func _reach(entry: Dictionary, at: Vector2i, from: Vector2i) -> Dictionary:
	var seen := {}
	if not entry.cells.has(from) or entry.busy.has(from):
		return seen
	seen[from] = true
	var queue: Array[Vector2i] = [from]
	while not queue.is_empty():
		var here: Vector2i = queue.pop_back()
		for dir in DIRS:
			var next := here + dir
			if next != at and not seen.has(next) and not entry.busy.has(next) and not shut(entry, here, dir):
				seen[next] = true
				queue.append(next)
	return seen


static func _cut_off(entry: Dictionary, at: Vector2i, gate: Vector2i) -> Array[Vector2i]:
	var near := _reach(entry, at, at + gate)
	var out: Array[Vector2i] = []
	for dir in _open_sides(entry, at):
		if dir != gate and not near.has(at + dir):
			out.append(dir)
	return out


## Quanto vale entrar por ali: nada com parede; menos com móvel na frente; mais com o cômodo aberto adiante.
static func _score(entry: Dictionary, at: Vector2i, dir: Vector2i) -> float:
	if shut(entry, at, dir):
		return -100.0
	var score := 0.0 if entry.busy.has(at + dir) else 10.0
	score += 6.0 * float(_reach(entry, at, at + dir).size()) / float(entry.cells.size()) # um vão entre a escada e um móvel não é entrada
	var here := at + dir
	for k in 3:
		if shut(entry, here, dir):
			break
		here += dir
		score += 1.0
	return score
