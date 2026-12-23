extends RefCounted
## #308 (ADR-0072): a malha do chão com relevo, em blocos de CHUNK × CHUNK células. Cada bloco guarda uma lista só de vértices (um por canto
## de célula) e níveis de detalhe que pulam cantos (1, 2, 4, 8…): a placa recebe os níveis prontos e escolhe pelo erro em pixels
## (`Viewport.mesh_lod_threshold`), então a serra ao longe custa poucos triângulos e a de perto é a do motor. A chave de cada nível é o maior
## desvio de altura que ele causa. Uma saia desce das bordas e tapa a fresta entre blocos de níveis diferentes. Só usada em mundo com
## relevo: o mundo plano segue com a malha única de `terrain_surface.gd`.

const Grid := preload("res://Scenes/grid.gd")

const CHUNK := 32
const STEPS: Array[int] = [2, 4, 8, 16]


## As malhas dos blocos: [{mesh: ArrayMesh, lods: quantos níveis além do cheio}]. `data` é o que `terrain_surface.build` devolveu (com as
## margens em `heights`), `hills` as alturas por canto do motor. Roda em qualquer fio.
static func build(data: Dictionary, hills: PackedFloat32Array) -> Array:
	var nx: int = data.nx
	var ny: int = data.ny
	var total := PackedFloat32Array() # relevo + margem do rio
	total.resize(nx * ny)
	var banks: PackedFloat32Array = data.heights
	for i in total.size():
		total[i] = hills[i] + banks[i]
	var out: Array = []
	for cy in range(0, ny - 1, CHUNK):
		for cx in range(0, nx - 1, CHUNK):
			out.append(_chunk(total, data.colors, nx, ny, cx, cy, mini(CHUNK, nx - 1 - cx), mini(CHUNK, ny - 1 - cy)))
	return out


static func _chunk(total: PackedFloat32Array, colors: PackedColorArray, nx: int, ny: int, x0: int, y0: int, w: int, h: int) -> Dictionary:
	var row := w + 1
	var count := row * (h + 1)
	var vertices := PackedVector3Array()
	vertices.resize(count)
	var normals := PackedVector3Array()
	normals.resize(count)
	var tones := PackedColorArray()
	tones.resize(count)
	for y in h + 1:
		for x in row:
			var i := (y0 + y) * nx + x0 + x
			var k := y * row + x
			vertices[k] = Vector3((x0 + x) * Grid.CELL, total[i], (y0 + y) * Grid.CELL)
			var left := total[i - 1] if x0 + x > 0 else total[i]
			var right := total[i + 1] if x0 + x < nx - 1 else total[i]
			var up := total[i - nx] if y0 + y > 0 else total[i]
			var down := total[i + nx] if y0 + y < ny - 1 else total[i]
			normals[k] = Vector3(left - right, 2.0 * Grid.CELL, up - down).normalized()
			tones[k] = colors[i]
	var errors: Array[float] = []
	var steps: Array[int] = []
	for step in STEPS:
		if w % step != 0 or h % step != 0:
			break # o último bloco, de tamanho quebrado, fica com menos níveis
		steps.append(step)
		errors.append(maxf(_error(vertices, row, w, h, step), (errors.back() if not errors.is_empty() else 0.0) + 0.001))
	var skirt: float = (errors.back() if not errors.is_empty() else 0.0) + 0.5
	var rim := _rim(row, w, h)
	for k in rim: # a saia: o contorno repetido mais embaixo, com a mesma cor e luz
		vertices.append(vertices[k] - Vector3(0, skirt, 0))
		normals.append(normals[k])
		tones.append(tones[k])
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = vertices
	arrays[Mesh.ARRAY_NORMAL] = normals
	arrays[Mesh.ARRAY_COLOR] = tones
	arrays[Mesh.ARRAY_INDEX] = _indices(row, w, h, 1, rim, count)
	var lods := {}
	for i in steps.size():
		lods[errors[i]] = _indices(row, w, h, steps[i], rim, count)
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays, [], lods)
	return {"mesh": mesh, "lods": steps.size()}


## O contorno do bloco em volta (horário visto de cima), sem repetir o primeiro.
static func _rim(row: int, w: int, h: int) -> PackedInt32Array:
	var rim := PackedInt32Array()
	for x in w:
		rim.append(x)
	for y in h:
		rim.append(y * row + w)
	for x in w:
		rim.append(h * row + w - x)
	for y in h:
		rim.append((h - y) * row)
	return rim


static func _indices(row: int, w: int, h: int, step: int, rim: PackedInt32Array, first_skirt: int) -> PackedInt32Array:
	var out := PackedInt32Array()
	out.resize((w / step) * (h / step) * 6 + rim.size() / step * 6)
	var n := 0
	for y in range(0, h, step):
		for x in range(0, w, step):
			var i := y * row + x
			var far := i + step * row
			out[n] = i
			out[n + 1] = i + step
			out[n + 2] = far + step
			out[n + 3] = i
			out[n + 4] = far + step
			out[n + 5] = far
			n += 6
	for k in range(0, rim.size(), step):
		var next := (k + step) % rim.size()
		out[n] = rim[k]
		out[n + 1] = first_skirt + k
		out[n + 2] = rim[next]
		out[n + 3] = rim[next]
		out[n + 4] = first_skirt + k
		out[n + 5] = first_skirt + next
		n += 6
	return out


## O maior desvio de altura do nível que pula `step` cantos, contra a malha cheia (amostra os cantos pulados no meio das arestas e do quadrado).
static func _error(vertices: PackedVector3Array, row: int, w: int, h: int, step: int) -> float:
	var worst := 0.0
	for y in range(0, h, step):
		for x in range(0, w, step):
			var i := y * row + x
			var h00 := vertices[i].y
			var h10 := vertices[i + step].y
			var h01 := vertices[i + step * row].y
			var h11 := vertices[i + step * row + step].y
			for dy in range(0, step + 1, maxi(step / 4, 1)):
				for dx in range(0, step + 1, maxi(step / 4, 1)):
					var u := float(dx) / step
					var v := float(dy) / step
					var flat := h00 + u * (h10 - h00) + v * (h11 - h10) if u >= v else h00 + v * (h01 - h00) + u * (h11 - h01)
					worst = maxf(worst, absf(vertices[i + dy * row + dx].y - flat))
	return worst
