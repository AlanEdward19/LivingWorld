extends RefCounted
## #1427: a malha de cada forma de planta (`Form` do dado): cabe numa caixa de 1×1×1 com o pé na origem; a instância a estica pela altura e pela
## largura da planta. `UV.y`: do pé (0) à ponta (1); `UV.x` 1: folhagem com volume; `UV2.x` 1: flor, espiga ou fruto, que só existe na floração.

const Cover := preload("res://Scenes/render/ground_cover.gd")
const FORMS: Array[String] = ["grass", "flower", "fern", "bush", "reed", "creeper"]

static var _made := {}


static func of(form: String) -> ArrayMesh:
	if not _made.has(form):
		match form:
			"flower": _made[form] = _flower()
			"fern": _made[form] = _fitted(Cover.fern())
			"bush": _made[form] = _bush()
			"reed": _made[form] = _reed()
			"creeper": _made[form] = _creeper()
			"far": _made[form] = _far()
			"far_bush": _made[form] = _far_bush()
			_: _made[form] = _grass()
	return _made[form]


static func _tool() -> SurfaceTool:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	return tool


static func _put(tool: SurfaceTool, at: Vector3, high: float, accent := 0.0, solid := 0.0, normal := Vector3.UP) -> void:
	tool.set_uv(Vector2(solid, high))
	tool.set_uv2(Vector2(accent, 0))
	tool.set_normal(normal)
	tool.add_vertex(at)


## Uma folha fina que sobe e verga: dois pedaços. Devolve a ponta.
static func _leaf(tool: SurfaceTool, foot: Vector3, out: Vector3, tall: float, lean: float, wide: float) -> Vector3:
	var side := out.cross(Vector3.UP) * wide
	var bend := foot + out * lean * 0.35 + Vector3.UP * tall * 0.62
	var end := foot + out * lean + Vector3.UP * tall
	for v: Array in [[foot - side, 0.0], [foot + side, 0.0], [bend + side * 0.7, 0.6], [foot - side, 0.0], [bend + side * 0.7, 0.6], [bend - side * 0.7, 0.6], [bend - side * 0.7, 0.6], [bend + side * 0.7, 0.6], [end, 1.0]]:
		_put(tool, v[0], v[1])
	return end


static func _out(k: int) -> Vector3:
	return Vector3.RIGHT.rotated(Vector3.UP, k * 2.4)


static func _grass() -> ArrayMesh:
	var tool := _tool()
	for k in 10:
		var foot := _out(k) * 0.020 * k
		var end := _leaf(tool, foot, _out(k + 1), 0.62 + 0.30 * fmod(k * 0.37, 1.0), 0.12 + 0.02 * k, 0.022)
		if k % 4 == 1: # a espiga
			var side := _out(k + 3) * 0.022
			for v: Array in [[end - Vector3.UP * 0.10, 0.8], [end + side + Vector3.UP * 0.02, 0.9], [end + Vector3.UP * 0.16, 1.0], [end - Vector3.UP * 0.10, 0.8], [end + Vector3.UP * 0.16, 1.0], [end - side + Vector3.UP * 0.02, 0.9]]:
				_put(tool, v[0], v[1], 1.0)
	return tool.commit()


## De longe, qualquer planta que não é arbusto: cinco folhas de um triângulo e três pontos de flor.
static func _far() -> ArrayMesh:
	var tool := _tool()
	for k in 5:
		var foot := _out(k) * 0.07 * k
		var side := _out(k + 1).cross(Vector3.UP) * 0.05
		for v: Array in [[foot - side, 0.0], [foot + side, 0.0], [foot + _out(k + 1) * 0.16 + Vector3.UP * (0.70 + 0.06 * k), 1.0]]:
			_put(tool, v[0], v[1])
	for k in 3:
		var at := _out(k * 2) * 0.12 * (k + 1) + Vector3.UP * (0.72 + 0.1 * k)
		for v: Vector3 in [at + _out(k) * 0.13, at + _out(k + 1) * 0.13, at + _out(k + 2) * 0.13 + Vector3.UP * 0.1]:
			_put(tool, v, 1.0, 1.0)
	return tool.commit()


## O arbusto de longe: uma copa de seis lados, com quatro pontos de flor.
static func _far_bush() -> ArrayMesh:
	var tool := _tool()
	var rows: Array = []
	for ring: Vector2 in [Vector2(0.34, 0.04), Vector2(0.50, 0.42), Vector2(0.30, 0.86)]: # raio, altura
		var row: Array = []
		for k in 6:
			row.append(Vector3(cos(TAU * k / 6.0) * ring.x, ring.y, sin(TAU * k / 6.0) * ring.x))
		rows.append(row)
	for r in 2:
		for k in 6:
			var n := (k + 1) % 6
			for v: Vector3 in [rows[r][k], rows[r + 1][k], rows[r + 1][n], rows[r][k], rows[r + 1][n], rows[r][n]]:
				_put(tool, v, v.y, 0.0, 1.0, Vector3(v.x, 0.25, v.z).normalized())
	for k in 6:
		for v: Vector3 in [rows[2][k], Vector3(0, 1, 0), rows[2][(k + 1) % 6]]:
			_put(tool, v, v.y, 0.0, 1.0, Vector3(v.x, 0.8, v.z).normalized())
	for k in 4:
		var at := _out(k) * 0.46 + Vector3.UP * (0.42 + 0.12 * k)
		for v: Vector3 in [at + Vector3(0, 0.05, 0), at + _out(k + 1) * 0.06, at - _out(k + 1) * 0.06]:
			_put(tool, v, 1.0, 1.0)
	return tool.commit()


static func _bloom(tool: SurfaceTool, at: Vector3, size: float, tilt: Vector3, petals := 5) -> void:
	var up := (Vector3.UP + tilt).normalized()
	var across := up.cross(Vector3.RIGHT if absf(up.x) < 0.9 else Vector3.FORWARD).normalized()
	for p in petals:
		var a := across.rotated(up, TAU * p / petals) * size
		var b := across.rotated(up, TAU * (p + 0.9) / petals) * size
		_put(tool, at, 0.55, 1.0)
		_put(tool, at + a + up * size * 0.35, 1.0, 1.0)
		_put(tool, at + b + up * size * 0.35, 1.0, 1.0)


static func _flower() -> ArrayMesh:
	var tool := _tool()
	for k in 7:
		_leaf(tool, _out(k) * 0.03 * k, _out(k + 2), 0.30 + 0.05 * (k % 4), 0.16, 0.030)
	for k in 5:
		var out := _out(k)
		var end := _leaf(tool, out * 0.05 * k, out, 0.70 + 0.27 * fmod(k * 0.43, 1.0), 0.10 + 0.05 * k, 0.012)
		_bloom(tool, end, 0.125, out * 0.5)
	return tool.commit()


static func _creeper() -> ArrayMesh:
	var tool := _tool()
	for k in 15:
		var out := _out(k)
		var side := out.cross(Vector3.UP) * 0.10
		var foot := out * (0.05 + 0.024 * k) + Vector3.UP * 0.25
		var tip := foot + out * 0.17 + Vector3.UP * (0.25 + 0.3 * fmod(k * 0.37, 1.0))
		var mid := foot.lerp(tip, 0.5) + Vector3.UP * 0.12
		for v: Array in [[foot, 0.2], [mid + side, 0.7], [tip, 1.0], [foot, 0.2], [tip, 1.0], [mid - side, 0.7]]:
			_put(tool, v[0], v[1])
		if k % 4 == 2:
			_bloom(tool, tip + Vector3.UP * 0.2, 0.075, out * 0.3, 4)
	return tool.commit()


static func _reed() -> ArrayMesh:
	var tool := _tool()
	for k in 9:
		var out := _out(k)
		var end := _leaf(tool, out * 0.035 * k, _out(k + 1), 0.66 + 0.26 * fmod(k * 0.37, 1.0), 0.05 + 0.03 * (k % 4), 0.024)
		if k % 3 == 0: # a taboa
			for s in 3:
				var a := _out(s) * 0.030
				var b := _out(s + 1) * 0.030
				var low := end - Vector3.UP * 0.12
				for v: Vector3 in [low + a, low + b, end + b, low + a, end + b, end + a]:
					_put(tool, v, 0.8, 1.0)
	return tool.commit()


## O arbusto das árvores do jogo, com as flores (ou frutos) por fora da copa.
static func _bush() -> ArrayMesh:
	var body := _fitted(Cover.bush())
	var tool := _tool()
	tool.append_from(body, 0, Transform3D.IDENTITY)
	for k in 34: # espiral: espalhadas por igual
		var y := 1.0 - (k + 0.5) / 38.0
		var way := Vector3(cos(k * 2.4) * sqrt(1.0 - y * y), y, sin(k * 2.4) * sqrt(1.0 - y * y))
		_bloom(tool, Vector3(way.x * 0.44, 0.30 + way.y * 0.62, way.z * 0.44), 0.034, way * 3.0, 4)
	return tool.commit()


## A mesma malha na caixa de 1×1×1, com o pé na origem.
static func _fitted(from: ArrayMesh) -> ArrayMesh:
	var arrays := from.surface_get_arrays(0)
	var at: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var box := AABB(at[0], Vector3.ZERO)
	for v in at:
		box = box.expand(v)
	var wide := maxf(box.size.x, box.size.z)
	var uv2 := PackedVector2Array()
	uv2.resize(at.size())
	for i in at.size():
		at[i] = Vector3((at[i].x - box.get_center().x) / wide, (at[i].y - box.position.y) / box.size.y, (at[i].z - box.get_center().z) / wide)
	arrays[Mesh.ARRAY_VERTEX] = at
	arrays[Mesh.ARRAY_TEX_UV2] = uv2
	var out := ArrayMesh.new()
	out.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return out
