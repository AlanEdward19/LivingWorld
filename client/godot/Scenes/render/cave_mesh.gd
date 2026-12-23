extends RefCounted
## #308 (ADR-0072): a gruta por dentro. As células e o piso são do motor (`/world/relief`: `caveFloors`, em centímetros); a irregularidade da
## pedra é só desenho, tirada do sorteio por célula (a mesma gruta sai sempre igual). O vão baixa perto da parede, como abóbada.

const Grid := preload("res://Scenes/grid.gd")
const Scenery := preload("res://Scenes/scenery.gd")

const NONE := -32768
const DIRS: Array[Vector2i] = [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]
const EDGE_HEIGHT := 0.78 ## altura do vão na parede, da do meio
const ROUGH_M := 0.28 ## quanto a pedra foge da grade
const MARGIN_M := 0.45 ## quem anda não encosta na parede
const STONE := Color("8f8a80")
const FACETS := 3 ## pedaços por lado de cada parede de célula
const BUMP_M := 0.16
const FLOOR_DIP := 0.3
const CHIMNEY_M := 1.1 ## o que a encosta tem de terra e pedra em volta do buraco da boca


## A galeria ligada à célula `start`: célula -> altura do piso em unidades. {} se ali não há gruta.
static func gallery(floors: PackedByteArray, width: int, start: Vector2i) -> Dictionary:
	var out := {}
	var open: Array[Vector2i] = [start]
	while not open.is_empty():
		var cell: Vector2i = open.pop_back()
		if out.has(cell) or cell.x < 0 or cell.y < 0 or cell.x >= width:
			continue
		var at := (cell.y * width + cell.x) * 2
		if at + 1 >= floors.size():
			continue
		var cm := floors.decode_s16(at)
		if cm == NONE:
			continue
		out[cell] = Grid.units(cm / 100.0)
		for dir in DIRS:
			open.append(cell + dir)
	return out


## O canto (x, y) da grade: [piso, teto, desvio] em unidades; o piso é a média das células de gruta em volta.
static func _corner(cells: Dictionary, x: int, y: int, height: float) -> Array:
	var total := 0.0
	var count := 0
	for offset in [Vector2i(-1, -1), Vector2i(0, -1), Vector2i(-1, 0), Vector2i(0, 0)]:
		var cell: Vector2i = Vector2i(x, y) + offset
		if cells.has(cell):
			total += cells[cell]
			count += 1
	var at := Vector2i(x, y)
	var rough := Grid.units(ROUGH_M)
	var floor_y := total / maxf(count, 1.0) # o do motor, sem sorteio: é nele que se pisa e se deita
	var roof := height if count == 4 else height * EDGE_HEIGHT
	return [floor_y, floor_y + roof + (Scenery.cell_hash(at, 22) - 0.3) * rough,
		Vector3((Scenery.cell_hash(at, 23) - 0.5) * rough, 0, (Scenery.cell_hash(at, 24) - 0.5) * rough)]


## A malha da galeria virada para dentro: piso, teto (aberto na boca `mouth`) e paredes, com cor por vértice.
static func build(cells: Dictionary, height_m: float, mouth: Vector2i) -> ArrayMesh:
	var st := SurfaceTool.new()
	st.begin(Mesh.PRIMITIVE_TRIANGLES)
	var height := Grid.units(height_m)
	var corners := {}
	for cell: Vector2i in cells:
		for offset in [Vector2i(0, 0), Vector2i(1, 0), Vector2i(1, 1), Vector2i(0, 1)]:
			var at: Vector2i = cell + offset
			if not corners.has(at):
				corners[at] = _corner(cells, at.x, at.y, height)
	for cell: Vector2i in cells:
		var ring := [cell, cell + Vector2i(1, 0), cell + Vector2i(1, 1), cell + Vector2i(0, 1)]
		var low: Array[Vector3] = []
		var high: Array[Vector3] = []
		for at: Vector2i in ring:
			var c: Array = corners[at]
			low.append(Vector3(at.x * Grid.CELL, c[0], at.y * Grid.CELL) + c[2])
			high.append(Vector3(at.x * Grid.CELL, c[1], at.y * Grid.CELL) + c[2])
		_face(st, low[0], low[1], low[2], low[3], STONE.darkened(0.3), 0.0, 0.0)
		if cell != mouth:
			_face(st, high[3], high[2], high[1], high[0], STONE.darkened(0.1))
		else: # o buraco da boca: a borda sobe até a superfície
			var up := Vector3(0, Grid.units(CHIMNEY_M), 0)
			for side in 4:
				_face(st, high[side] + up, high[(side + 1) % 4] + up, high[(side + 1) % 4], high[side], Color("6b563f"))
		for side in 4: # a parede do lado `side`: do canto `side` ao seguinte
			var dir: Vector2i = [Vector2i(0, -1), Vector2i(1, 0), Vector2i(0, 1), Vector2i(-1, 0)][side]
			if cells.has(cell + dir):
				continue
			var next := (side + 1) % 4
			_face(st, high[side], high[next], low[next], low[side], STONE, 1.0, 0.0)
	st.generate_normals()
	return st.commit()


## Um quadrado de quatro pontos no sentido horário de quem o vê, picado em pedaços que fogem do plano (`_rough`: o vizinho que divide a
## aresta foge igual, então não há fresta). `top` e `base`: quanto a pedra pode subir em a-b e em d-c (0 no piso).
static func _face(st: SurfaceTool, a: Vector3, b: Vector3, c: Vector3, d: Vector3, color: Color, top := 1.0, base := 1.0) -> void:
	st.set_smooth_group(-1)
	for j in FACETS:
		for i in FACETS:
			var p: Array[Vector3] = []
			for corner in [Vector2(i, j), Vector2(i + 1, j), Vector2(i + 1, j + 1), Vector2(i, j + 1)]:
				var uv: Vector2 = corner / FACETS
				var spot := a.lerp(b, uv.x).lerp(d.lerp(c, uv.x), uv.y)
				p.append(spot + _rough(spot, lerpf(top, base, uv.y)))
			for tri in [[0, 1, 2], [0, 2, 3]]:
				var middle: Vector3 = (p[tri[0]] + p[tri[1]] + p[tri[2]]) / 3.0
				var tone := color.lightened(0.16 * Scenery.cell_hash(Vector2i(int(middle.x * 40.0), int(middle.z * 40.0) + int(middle.y * 700.0)), 25))
				for k: int in tri:
					st.set_color(tone)
					st.add_vertex(p[k])


## Quanto a pedra foge do plano no ponto: ondas de comprimentos que não casam, contínuas (o mesmo ponto foge sempre igual).
## `rise` 0 (o piso e o pé da parede): só afunda, FLOOR_DIP do que fugiria; a pedra não sobe por dentro da cama nem do pé de quem anda.
static func _rough(p: Vector3, rise: float) -> Vector3:
	var size := Grid.units(BUMP_M)
	var out := Vector3(sin(p.x * 5.3 + p.y * 7.1) + sin(p.z * 8.7 - p.y * 3.9), sin(p.x * 6.1 - p.z * 4.7) + sin(p.z * 9.3 + p.x * 2.2),
		sin(p.z * 5.9 + p.y * 6.7) + sin(p.x * 8.3 + p.y * 4.3)) * size * 0.5
	out.y = lerpf(-absf(out.y) * FLOOR_DIP, out.y, rise)
	return out


## O passo de quem anda na galeria: de `from` por `step` (células, x e z), deslizando na parede. Nunca sai das células de gruta.
static func slide(cells: Dictionary, from: Vector2, step: Vector2) -> Vector2:
	var out := from
	for axis in [Vector2(step.x, 0), Vector2(0, step.y)]:
		if _free(cells, out + axis):
			out += axis
	return out


static func _free(cells: Dictionary, at: Vector2) -> bool:
	var margin := MARGIN_M / Grid.cell_meters
	for corner in [Vector2(-margin, -margin), Vector2(margin, -margin), Vector2(-margin, margin), Vector2(margin, margin)]:
		if not cells.has(Vector2i((at + corner).floor())):
			return false
	return true


## A altura do piso em `at` (células), entre os centros das células vizinhas que são gruta.
static func floor_at(cells: Dictionary, at: Vector2) -> float:
	var base := Vector2i((at - Vector2(0.5, 0.5)).floor())
	var f := at - Vector2(0.5, 0.5) - Vector2(base)
	var total := 0.0
	var weight := 0.0
	for offset in [Vector2i(0, 0), Vector2i(1, 0), Vector2i(0, 1), Vector2i(1, 1)]:
		if cells.has(base + offset):
			var w: float = (f.x if offset.x == 1 else 1.0 - f.x) * (f.y if offset.y == 1 else 1.0 - f.y) + 0.0001
			total += cells[base + offset] * w
			weight += w
	return total / weight if weight > 0.0 else 0.0
