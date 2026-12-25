extends RefCounted
## #926: a malha dos lençóis da névoa baixa (`dawn_mist.gd`). No mundo plano são dois retângulos. Com relevo (#308) os lençóis seguem o chão do
## motor (`Grid.lift_at`), e a névoa junta no fundo do vale, onde corre o rio, e rareia encosta acima: o ar frio da madrugada escorre para
## baixo. A encosta alta nem tem malha. Com relevo roda no fio do terreno (`terrain_renderer._job`): só lê as alturas.
## Cada ponto leva: UV = (lençol 0..1, quanto junta ali 0..1), UV2.x = a altura do lençol sobre o chão, NORMAL = a do chão.

const Grid := preload("res://Scenes/grid.gd")

const LAYERS: Array[float] = [0.18, 0.62] ## a altura de cada lençol sobre o chão (unidades): a névoa morre abaixo do beiral
const REACH := 9.0 ## unidades além da borda do mapa em que ela some
const SIDE := 96 ## no máximo tantos quadros por lado do mapa: o de 180 células fica com um a cada duas
const VALLEY := 36.0 ## metros em volta em que se procura o fundo do vale
const POOL := Vector2(3.0, 14.0) ## metros acima desse fundo: até o primeiro valor a névoa é inteira; do segundo em diante, nenhuma


static func build(rect: Rect2) -> ArrayMesh:
	return _hilly(rect) if Grid.hilly() else _flat(rect)


static func _flat(rect: Rect2) -> ArrayMesh:
	var at := rect.grow(REACH)
	return _mesh(PackedFloat32Array([at.position.x, at.end.x]), PackedFloat32Array([at.position.y, at.end.y]), PackedFloat32Array(), PackedFloat32Array([1, 1, 1, 1]))


static func _hilly(rect: Rect2) -> ArrayMesh:
	var step := maxf(ceilf(maxf(rect.size.x, rect.size.y) / SIDE), 1.0)
	var xs := _lines(rect.position.x, rect.end.x, step)
	var zs := _lines(rect.position.y, rect.end.y, step)
	var lifts := PackedFloat32Array()
	lifts.resize(xs.size() * zs.size())
	for j in zs.size():
		for i in xs.size():
			lifts[j * xs.size() + i] = Grid.lift_at(xs[i], zs[j])
	return _mesh(xs, zs, lifts, pooled(lifts, xs.size(), ceili(Grid.units(VALLEY) / step)))


## As linhas da malha num eixo: a faixa de fora desce com a encosta até o horizonte, então ganha pontos seus.
static func _lines(from: float, to: float, step: float) -> PackedFloat32Array:
	var out := PackedFloat32Array([from - REACH, from - REACH * 0.6, from - REACH * 0.25])
	var at := from
	while at < to - 0.01:
		out.append(at)
		at += step
	out.append_array([to, to + REACH * 0.25, to + REACH * 0.6, to + REACH])
	return out


## Quanto a névoa junta em cada ponto (0..1), pela altura dele acima do fundo do vale: o ponto mais baixo a até `around` pontos, alisado.
static func pooled(lifts: PackedFloat32Array, nx: int, around: int) -> PackedFloat32Array:
	var ny := lifts.size() / nx
	var bottom := _sweep(_sweep(lifts, nx, ny, around, true), ny, nx, around, true) # `_sweep` devolve a grade deitada: duas vezes, de pé outra vez
	bottom = _sweep(_sweep(bottom, nx, ny, around, false), ny, nx, around, false)
	var full := Grid.units(POOL.x)
	var none := Grid.units(POOL.y)
	var out := PackedFloat32Array()
	out.resize(lifts.size())
	for i in lifts.size():
		out[i] = 1.0 - smoothstep(full, none, lifts[i] - bottom[i])
	return out


## Uma passada por linha, com a janela de `around` para cada lado: o menor valor (`lowest`) ou a média. A saída vem transposta.
static func _sweep(grid: PackedFloat32Array, nx: int, ny: int, around: int, lowest: bool) -> PackedFloat32Array:
	var out := PackedFloat32Array()
	out.resize(grid.size())
	for y in ny:
		var row := grid.slice(y * nx, (y + 1) * nx)
		var sums := PackedFloat64Array([0.0])
		if not lowest:
			for value in row:
				sums.append(sums[-1] + value)
		var queue := PackedInt32Array() # os candidatos a menor da janela, em ordem crescente
		var head := 0
		var next := 0
		for x in nx:
			var last := mini(x + around, nx - 1)
			var first := maxi(x - around, 0)
			if not lowest:
				out[x * ny + y] = (sums[last + 1] - sums[first]) / (last + 1 - first)
				continue
			while next <= last:
				while queue.size() > head and row[queue[-1]] >= row[next]:
					queue.remove_at(queue.size() - 1)
				queue.append(next)
				next += 1
			while queue[head] < first:
				head += 1
			out[x * ny + y] = row[queue[head]]
	return out


static func _mesh(xs: PackedFloat32Array, zs: PackedFloat32Array, lifts: PackedFloat32Array, pool: PackedFloat32Array) -> ArrayMesh:
	var nx := xs.size()
	var vertices := PackedVector3Array()
	var normals := PackedVector3Array()
	var uvs := PackedVector2Array()
	var heights := PackedVector2Array()
	var indices := PackedInt32Array()
	for layer in LAYERS.size():
		var first := vertices.size()
		for j in zs.size():
			for i in nx:
				var at := j * nx + i
				var up := Vector3.UP
				if not lifts.is_empty():
					var west := maxi(i - 1, 0)
					var east := mini(i + 1, nx - 1)
					var north := maxi(j - 1, 0)
					var south := mini(j + 1, zs.size() - 1)
					up = Vector3((lifts[j * nx + west] - lifts[j * nx + east]) / (xs[east] - xs[west]), 1.0, (lifts[north * nx + i] - lifts[south * nx + i]) / (zs[south] - zs[north])).normalized()
				vertices.append(Vector3(xs[i], LAYERS[layer] + (0.0 if lifts.is_empty() else lifts[at]), zs[j]))
				normals.append(up)
				uvs.append(Vector2(float(layer) / (LAYERS.size() - 1), pool[at]))
				heights.append(Vector2(LAYERS[layer], 0.0))
		for j in zs.size() - 1:
			for i in nx - 1:
				var a := j * nx + i
				if pool[a] + pool[a + 1] + pool[a + nx] + pool[a + nx + 1] <= 0.0:
					continue # encosta alta: sem névoa, sem malha
				for corner: int in [a, a + 1, a + nx, a + 1, a + nx + 1, a + nx]:
					indices.append(first + corner)
	var made := ArrayMesh.new()
	if indices.is_empty():
		return made
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = vertices
	arrays[Mesh.ARRAY_NORMAL] = normals
	arrays[Mesh.ARRAY_TEX_UV] = uvs
	arrays[Mesh.ARRAY_TEX_UV2] = heights
	arrays[Mesh.ARRAY_INDEX] = indices
	made.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return made
