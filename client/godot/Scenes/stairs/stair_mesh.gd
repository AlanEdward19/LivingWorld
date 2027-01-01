extends RefCounted
## #182: a malha de um lance (degraus, patamar, pilar, corrimão) e a do guarda-corpo do vão em cima: duas superfícies cada uma, no máximo.

const Grid := preload("res://Scenes/grid.gd")
const BOARD_M := 0.045 ## a tábua (ou a laje) do degrau
const SLAB_M := 0.12 ## a espessura sob o degrau: o espelho desce até o degrau de baixo
const RAIL_M := 0.9
const GUARD_M := 1.0
const NEWEL := 0.045 ## células: o raio do pilar
const POST := 0.016 ## células: a grossura do balaústre
const GAP := 0.13 ## células entre os do guarda-corpo


class Sheet:
	var spots := PackedVector3Array()
	var normals := PackedVector3Array()

	func tri(a: Vector3, b: Vector3, c: Vector3, out: Vector3) -> void:
		var flat := (b - a).cross(c - a)
		if flat.length_squared() < 0.0000000001:
			return
		if flat.dot(out) > 0.0: # a frente, no Godot, é a do relógio
			var d := b
			b = c
			c = d
		var normal := out.normalized()
		for p: Vector3 in [a, b, c]:
			spots.append(p)
			normals.append(normal)

	func quad(a: Vector3, b: Vector3, c: Vector3, d: Vector3, out: Vector3) -> void:
		tri(a, b, c, out)
		tri(a, c, d, out)

	## Um polígono em pé: o topo, o fundo e as faces. Os pontos vão em volta, no plano.
	func prism(around: PackedVector2Array, low: float, high: float) -> void:
		var mid := Vector2.ZERO
		for p in around:
			mid += p / float(around.size())
		for i in around.size():
			var a := around[i]
			var b := around[(i + 1) % around.size()]
			tri(Vector3(mid.x, high, mid.y), Vector3(a.x, high, a.y), Vector3(b.x, high, b.y), Vector3.UP)
			tri(Vector3(mid.x, low, mid.y), Vector3(a.x, low, a.y), Vector3(b.x, low, b.y), Vector3.DOWN)
			var out := (b - a).orthogonal()
			if out.dot((a + b) * 0.5 - mid) < 0.0:
				out = -out
			quad(Vector3(a.x, low, a.y), Vector3(b.x, low, b.y), Vector3(b.x, high, b.y), Vector3(a.x, high, a.y), Vector3(out.x, 0, out.y))

	## Uma barra de `a` a `b`, com `wide` de grossura.
	func bar(a: Vector3, b: Vector3, wide: float) -> void:
		var along := (b - a).normalized()
		var right := along.cross(Vector3.UP if absf(along.y) < 0.95 else Vector3.RIGHT).normalized() * wide * 0.5
		var up := right.cross(along).normalized() * wide * 0.5
		var ring: Array[Vector3] = [right + up, right - up, -right - up, -right + up]
		for i in 4:
			var p := ring[i]
			var q := ring[(i + 1) % 4]
			quad(a + p, a + q, b + q, b + p, p + q)
		quad(a + ring[0], a + ring[1], a + ring[2], a + ring[3], -along)
		quad(b + ring[0], b + ring[1], b + ring[2], b + ring[3], along)

	func into(mesh: ArrayMesh, material: Material) -> void:
		if spots.is_empty():
			return
		var arrays: Array = []
		arrays.resize(Mesh.ARRAY_MAX)
		arrays[Mesh.ARRAY_VERTEX] = spots
		arrays[Mesh.ARRAY_NORMAL] = normals
		mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
		mesh.surface_set_material(mesh.get_surface_count() - 1, material)


## O lance, com a origem no centro do vão e no piso de onde ele sai.
static func flight(plan, steps: Material, frame: Material) -> ArrayMesh:
	var wood := Sheet.new()
	var iron := Sheet.new()
	var pace: float = plan.tread_turn()
	var rise: float = plan.riser()
	var board := Grid.units(BOARD_M)
	for k in plan.count:
		var from: float = plan.seam() + pace * k
		var to: float = from + (pace if k < plan.count - 1 else plan.LAND)
		var high: float = rise * (k + 1)
		wood.prism(_wedge(plan, from, to), maxf(0.0, high - rise - Grid.units(SLAB_M) + board), high - board)
		wood.prism(_wedge(plan, from - (0.06 if k > 0 else 0.0), to), high - board, high + (0.004 if k == plan.count - 1 else 0.0)) # o focinho passa do espelho
	var pole := PackedVector2Array()
	for k in 8:
		pole.append(Vector2.from_angle(TAU * k / 8.0) * NEWEL)
	iron.prism(pole, 0.0, plan.tall + (Grid.units(GUARD_M) if plan.top else 0.0))
	# o corrimão do lado aberto, com um balaústre por degrau
	var rail := Grid.units(RAIL_M)
	var turns: PackedFloat32Array = plan.corners(plan.seam(), plan.seam() + pace * (plan.count - 1))
	for i in turns.size() - 1:
		var where: Vector2i = plan.side_at((turns[i] + turns[i + 1]) * 0.5)
		var low := maxf(turns[i], plan.seam())
		if where == plan.side and turns[i] < plan.seam() + PI / 2.0 or not where in plan.open and not where in plan.open_up:
			continue
		var a := _rim(plan, low, rise * ((low - plan.seam()) / pace + 0.5) + rail)
		var b := _rim(plan, turns[i + 1], rise * ((turns[i + 1] - plan.seam()) / pace + 0.5) + rail)
		if a.y >= plan.tall: # dali para cima é a laje e o guarda-corpo dela
			continue
		if b.y > plan.tall:
			b = a.lerp(b, (plan.tall - a.y) / (b.y - a.y))
		iron.bar(a, b, 0.03)
	for k in plan.count - 1:
		var a: float = plan.seam() + pace * (k + 0.5)
		var where: Vector2i = plan.side_at(a)
		if where == plan.side and a < plan.seam() + PI / 2.0 or not where in plan.open and not where in plan.open_up:
			continue
		var foot := _rim(plan, a, rise * (k + 1))
		iron.bar(foot, Vector3(foot.x, minf(foot.y + rail, plan.tall), foot.z), POST)
	var mesh := ArrayMesh.new()
	wood.into(mesh, steps)
	iron.into(mesh, frame)
	return mesh


## O guarda-corpo do vão, com a origem no piso de cima. Não passa na frente do patamar nem do lance que segue dali.
static func guard(plan, frame: Material) -> ArrayMesh:
	var iron := Sheet.new()
	var high := Grid.units(GUARD_M)
	var exit: float = plan.angle_of(plan.side_up)
	var turns: PackedFloat32Array = plan.corners(exit, exit + TAU - plan.LAND)
	for i in turns.size() - 1:
		var where: Vector2i = plan.side_at((turns[i] + turns[i + 1]) * 0.5)
		if not where in plan.open_up or not plan.top and where == plan.side_up:
			continue
		var a := _rim(plan, turns[i], 0.0)
		var b := _rim(plan, turns[i + 1], 0.0)
		iron.bar(a + Vector3.UP * high, b + Vector3.UP * high, 0.034)
		iron.bar(a + Vector3.UP * 0.05, b + Vector3.UP * 0.05, 0.02)
		iron.bar(a, a + Vector3.UP * high, 0.028)
		iron.bar(b, b + Vector3.UP * high, 0.028)
		var posts := maxi(1, roundi(a.distance_to(b) / GAP))
		for k in range(1, posts):
			var foot := a.lerp(b, float(k) / posts)
			iron.bar(foot, foot + Vector3.UP * high, POST)
	var mesh := ArrayMesh.new()
	iron.into(mesh, frame)
	return mesh


## O poço do vão visto do andar debaixo enquanto o de cima não está desenhado: quatro paredes e uma tampa (`lid` em cima; senão, embaixo).
static func well(tall: float, lid: bool, material: Material) -> ArrayMesh:
	var sheet := Sheet.new()
	var h := 0.5
	for dir: Vector3 in [Vector3.RIGHT, Vector3.LEFT, Vector3.BACK, Vector3.FORWARD]:
		var along := dir.cross(Vector3.UP)
		sheet.quad(dir * h - along * h, dir * h + along * h, dir * h + along * h + Vector3.UP * tall, dir * h - along * h + Vector3.UP * tall, -dir)
	var at := tall if lid else 0.0
	sheet.quad(Vector3(-h, at, -h), Vector3(h, at, -h), Vector3(h, at, h), Vector3(-h, at, h), Vector3.DOWN if lid else Vector3.UP)
	var mesh := ArrayMesh.new()
	sheet.into(mesh, material)
	return mesh


static func _rim(plan, angle: float, high: float) -> Vector3:
	var at: Vector2 = plan.edge(angle, 0.015)
	return Vector3(at.x, high, at.y)


static func _wedge(plan, from: float, to: float) -> PackedVector2Array:
	var out := PackedVector2Array([Vector2.from_angle(from) * NEWEL * 0.8])
	for a in plan.corners(from, to):
		out.append(plan.edge(a))
	out.append(Vector2.from_angle(to) * NEWEL * 0.8)
	return out
