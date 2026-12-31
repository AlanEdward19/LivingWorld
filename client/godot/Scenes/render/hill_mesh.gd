extends RefCounted
## #308 (ADR-0072): a malha do chão com relevo, em blocos de CHUNK × CHUNK células. Cada bloco guarda uma lista só de vértices (um por canto
## de célula) e níveis de detalhe que pulam cantos (1, 2, 4, 8…): a placa recebe os níveis prontos e escolhe pelo erro em pixels
## (`Viewport.mesh_lod_threshold`), então a serra ao longe custa poucos triângulos e a de perto é a do motor. A chave de cada nível é o maior
## desvio de altura que ele causa. Uma saia desce das bordas e tapa a fresta entre blocos de níveis diferentes. Só usada em mundo com
## relevo: o mundo plano segue com a malha única de `terrain_surface.gd`.

const Grid := preload("res://Scenes/grid.gd")
const Surface := preload("res://Scenes/render/terrain_surface.gd")

const CHUNK := 32
const STEPS: Array[int] = [2, 4, 8, 16]


## As malhas dos blocos: [{mesh: ArrayMesh, lods: quantos níveis além do cheio, rect: as células dele, fans: célula -> vértice do centro}].
## #611: a célula com água (o leito desce no centro dela) e a da quina baixada têm um vértice no meio e quatro triângulos: a encosta e a margem
## se somam sem erro, e o quadro que as contém fica inteiro em todo nível (de longe o rio estreito não some sob a terra). `data` é o que `terrain_surface.build` devolveu (com as
## margens em `heights`), `hills` as alturas por canto do motor. Roda em qualquer fio.
static func build(data: Dictionary, hills: PackedFloat32Array) -> Array:
	var nx: int = data.nx
	var ny: int = data.ny
	var total := PackedFloat32Array() # relevo + margem do rio
	total.resize(nx * ny)
	var banks: PackedFloat32Array = data.heights # os cantos, e depois deles os centros das células com água
	for i in total.size():
		total[i] = hills[i] + banks[i]
	var out: Array = []
	for cy in range(0, ny - 1, CHUNK):
		for cx in range(0, nx - 1, CHUNK):
			out.append(_chunk(total, data, hills, cx, cy, mini(CHUNK, nx - 1 - cx), mini(CHUNK, ny - 1 - cy)))
	return out


const APRON := Grid.APRON


## A altura do meio da célula: a encosta (o meio da diagonal, como em `Grid.lift_at`) mais a margem ali.
static func _center(data: Dictionary, hills: PackedFloat32Array, cell: Vector2i) -> float:
	var i: int = cell.y * int(data.nx) + cell.x
	return (hills[i] + hills[i + int(data.nx) + 1]) * 0.5 + Surface.height_in(data, cell, 0.5, 0.5)


## #611: a quina do rio subiu ou desceu (`Surface.shore_heights`): leva a altura nova aos vértices das células `cells`, em cada bloco que os
## tem (a posição é o primeiro atributo do buffer, 12 bytes por vértice). A saia de cada bloco começa mais fundo que uma quina: fica.
static func move_vertices(blocks: Array, data: Dictionary, hills: PackedFloat32Array, cells: Array[Vector2i]) -> void:
	var nx: int = data.nx
	var across := ceili((nx - 1) / float(CHUNK))
	var done := {}
	for cell in cells:
		var at := cell / CHUNK
		if cell.x >= 0 and cell.y >= 0 and cell.x < nx - 1 and cell.y < int(data.ny) - 1:
			var home: Dictionary = blocks[at.y * across + at.x]
			if home.fans.has(cell):
				_put(home.mesh, home.fans[cell], Vector3(cell.x + 0.5, _center(data, hills, cell), cell.y + 0.5))
		for corner in 4:
			var spot := cell + Vector2i(corner & 1, corner >> 1)
			if done.has(spot) or spot.x < 0 or spot.y < 0 or spot.x >= nx or spot.y >= int(data.ny):
				continue
			done[spot] = true
			var i := spot.y * nx + spot.x
			for side in Surface.AROUND: # o canto na divisa é de até quatro blocos
				var near := spot + side
				if near.x < 0 or near.y < 0 or near.x >= nx - 1 or near.y >= int(data.ny) - 1:
					continue
				var block: Dictionary = blocks[near.y / CHUNK * across + near.x / CHUNK]
				var rect: Rect2i = block.rect
				_put(block.mesh, (spot.y - rect.position.y) * (rect.size.x + 1) + spot.x - rect.position.x, Vector3(spot.x, hills[i] + data.heights[i], spot.y))


static func _put(mesh: ArrayMesh, vertex: int, at: Vector3) -> void:
	mesh.surface_update_vertex_region(0, vertex * 12, PackedVector3Array([Vector3(at.x * Grid.CELL, at.y, at.z * Grid.CELL)]).to_byte_array())


## O chão de fora da borda: sai da altura da borda e desce (ou sobe) macio até 0, na cor que vai da borda para a média dela, como a saia do
## mundo plano. Só desenho: não há célula do motor ali, e o clique não pega.
static func apron(data: Dictionary, hills: PackedFloat32Array) -> ArrayMesh:
	var nx: int = data.nx
	var ny: int = data.ny
	var rings := APRON.size()
	var wide := nx + rings * 2
	var tall := ny + rings * 2
	var average := Surface.edge_average(data.colors, nx, ny)
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	var index := PackedInt32Array()
	index.resize(wide * tall)
	var made := 0
	for gy in tall:
		for gx in wide:
			var x := clampi(gx - rings, 0, nx - 1)
			var y := clampi(gy - rings, 0, ny - 1)
			if gx > rings and gx < rings + nx - 1 and gy > rings and gy < rings + ny - 1:
				continue # o miolo é dos blocos; a borda entra repetida aqui
			var out := Vector2(_beyond(gx - rings, nx), _beyond(gy - rings, ny))
			if out.x != 0.0 and out.y != 0.0:
				out = out.normalized() * maxf(absf(out.x), absf(out.y)) # canto redondo: acaba à mesma distância da borda em que o horizonte assume
			var edge := y * nx + x
			var far := out.length()
			index[gy * wide + gx] = made
			made += 1
			var tint := Color(data.colors[edge]).lerp(Color(average, 1.0), smoothstep(0.0, Surface.BLEND, far))
			if data.colors[edge].a < 0.5:
				tint.a = data.colors[edge].a # #871: onde o rio sai do mapa a faixa segue molhada
			tool.set_color(tint)
			var bank: float = float(data.heights[edge]) * clampf((APRON[-1] - far) / (APRON[-1] - Surface.SKIRT), 0.0, 1.0) # e o leito, cavado até onde a água acaba
			tool.add_vertex(Vector3(x * Grid.CELL + out.x, hills[edge] * Grid.apron_fall(far) + bank, y * Grid.CELL + out.y))
	for gy in tall - 1:
		for gx in wide - 1:
			if gx >= rings and gx < rings + nx - 1 and gy >= rings and gy < rings + ny - 1:
				continue
			var a := index[gy * wide + gx]
			var b := index[gy * wide + gx + 1]
			var c := index[(gy + 1) * wide + gx]
			var d := index[(gy + 1) * wide + gx + 1]
			for i: int in [a, b, c, b, d, c]:
				tool.add_index(i)
	tool.generate_normals()
	return tool.commit()


static func _beyond(at: int, count: int) -> float:
	if at < 0:
		return -APRON[-at - 1]
	return APRON[at - count] if at >= count else 0.0


const BANK := Vector2(0.08, 0.3) ## a queda (por duas células) em que a luz lisa do barranco começa e está cheia


## A luz de um barranco: a queda pela média das vizinhas. Pela diferença de um canto só, a margem em diagonal sai em cortina; e é a queda larga
## que diz se ali há barranco, para o canto de cima e o de baixo de uma dobra entrarem juntos. Pura.
static func _bank(lean: Vector2, wide: Vector2) -> Vector2:
	return lean.lerp(wide, smoothstep(BANK.x, BANK.y, maxf(lean.length(), wide.length())))


static func _chunk(total: PackedFloat32Array, data: Dictionary, hills: PackedFloat32Array, x0: int, y0: int, w: int, h: int) -> Dictionary:
	var nx: int = data.nx
	var ny: int = data.ny
	var colors: PackedColorArray = data.colors
	var row := w + 1
	var grid := row * (h + 1)
	var centers: Dictionary = data.get("centers", {})
	var flipped: Dictionary = data.get("flipped", {})
	var fans := {} # célula do mapa -> o vértice do meio dela
	for y in range(y0, y0 + h):
		for x in range(x0, x0 + w):
			var cell := Vector2i(x, y)
			if centers.has(cell) or flipped.has(cell):
				fans[cell] = grid + fans.size()
	var count := grid + fans.size()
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
			var lean := Vector2(left - right, up - down)
			if lean.length() > BANK.x:
				lean = _bank(lean, _wide_lean(total, nx, ny, x0 + x, y0 + y))
			normals[k] = Vector3(lean.x, 2.0 * Grid.CELL, lean.y).normalized()
			tones[k] = colors[i]
	var middles := {} # o mesmo, pelo quadrado do bloco (y * w + x)
	for cell: Vector2i in fans:
		var k: int = fans[cell]
		var i := cell.y * nx + cell.x
		middles[(cell.y - y0) * w + cell.x - x0] = k
		vertices[k] = Vector3((cell.x + 0.5) * Grid.CELL, _center(data, hills, cell), (cell.y + 0.5) * Grid.CELL)
		var lean := Vector2(total[i] + total[i + nx] - total[i + 1] - total[i + nx + 1], total[i] + total[i + 1] - total[i + nx] - total[i + nx + 1])
		if lean.length() > BANK.x: # a mesma regra dos cantos: o meio com outra luz era uma listra por célula
			lean = _bank(lean, (_wide_lean(total, nx, ny, cell.x, cell.y) + _wide_lean(total, nx, ny, cell.x + 1, cell.y + 1)) * 0.5)
		normals[k] = Vector3(lean.x, 2.0 * Grid.CELL, lean.y).normalized()
		tones[k] = colors[centers[cell]] if centers.has(cell) else colors[i].lerp(colors[i + nx + 1], 0.5)
	var errors: Array[float] = []
	var steps: Array[int] = []
	for step in STEPS:
		if w % step != 0 or h % step != 0:
			break # o último bloco, de tamanho quebrado, fica com menos níveis
		steps.append(step)
		errors.append(maxf(_error(vertices, row, w, h, step, middles), (errors.back() if not errors.is_empty() else 0.0) + 0.001))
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
	arrays[Mesh.ARRAY_INDEX] = _indices(row, w, h, 1, rim, count, middles)
	var lods := {}
	for i in steps.size():
		lods[errors[i]] = _indices(row, w, h, steps[i], rim, count, middles)
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays, [], lods)
	return {"mesh": mesh, "lods": steps.size(), "rect": Rect2i(x0, y0, w, h), "fans": fans}


## A inclinação do canto por uma janela de 7×7, com mais peso no meio (a mesma escala de `esquerda - direita`).
static func _wide_lean(total: PackedFloat32Array, nx: int, ny: int, x: int, y: int) -> Vector2:
	var out := Vector2.ZERO
	var weight := 0.0
	for dy in range(-3, 4):
		var row := clampi(y + dy, 0, ny - 1) * nx
		for dx in range(-3, 4):
			var near := 1.0 / (4.0 + dx * dx + dy * dy)
			out -= Vector2(dx, dy) * total[row + clampi(x + dx, 0, nx - 1)] * near
			weight += dx * dx * near
	return out * 2.0 / weight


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


static func _indices(row: int, w: int, h: int, step: int, rim: PackedInt32Array, first_skirt: int, middles: Dictionary = {}) -> PackedInt32Array:
	var out := PackedInt32Array()
	var whole := _whole(middles, w, step)
	out.resize((w / step) * (h / step) * 6 + rim.size() / step * 6 + whole.size() * (step * step - 1) * 6 + middles.size() * 6)
	var n := 0
	for y in range(0, h, step):
		for x in range(0, w, step):
			var i := y * row + x
			if whole.has(Vector2i(x, y)):
				for dy in step:
					for dx in step:
						var a := i + dy * row + dx
						var middle: int = middles.get((y + dy) * w + x + dx, -1)
						var ring := [a, a + 1, a + row + 1, a + row]
						if middle < 0:
							for k: int in [0, 1, 2, 0, 2, 3]:
								out[n] = ring[k]
								n += 1
							continue
						for k in 4:
							out[n] = ring[k]
							out[n + 1] = ring[(k + 1) % 4]
							out[n + 2] = middle
							n += 3
				continue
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


## Os quadros do nível `step` que têm alguma célula com vértice no meio: ficam inteiros.
static func _whole(middles: Dictionary, w: int, step: int) -> Dictionary:
	var out := {}
	for at: int in middles:
		out[Vector2i(at % w / step, at / w / step) * step] = true
	return out


## O maior desvio de altura do nível que pula `step` cantos, contra a malha cheia (amostra os cantos pulados no meio das arestas e do quadrado).
static func _error(vertices: PackedVector3Array, row: int, w: int, h: int, step: int, middles: Dictionary) -> float:
	var worst := 0.0
	var whole := _whole(middles, w, step)
	for y in range(0, h, step):
		for x in range(0, w, step):
			if whole.has(Vector2i(x, y)):
				continue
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
