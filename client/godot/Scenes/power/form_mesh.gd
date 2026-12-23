extends RefCounted
## #692: malhas das formas de poder (`Presentation.forms`): o cabelo que se ergue e as peças montadas por dado (cinta, pulseira, chifre,
## lâmina, capa). Geradas por código uma vez por medida e compartilhadas, como as do corpo (`npc_mesh.gd`).

const NpcMesh := preload("res://Scenes/npc_mesh.gd")
const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")

## Cortes que só existem aqui; os outros nomes são os cortes do corpo (`NpcMesh.hair`).
const SPIKED: Array[String] = ["spikes", "mane", "flame", "crest"]
const PLAIN: Array[String] = ["none", "short", "buzz", "curly", "fringe", "long", "bob", "ponytail", "bun"]
const LIFT_STEP := 0.2 ## o penteado erguido em degraus: poucas malhas para muitas formas

static var _cache: Dictionary = {}


## O cabelo de uma forma, no espaço da cabeça (centro em 0, raio 0,13). `lift` 0 = penteado para trás, 1 = de pé.
static func hair(style: String, lift: float) -> Mesh:
	if not style in SPIKED:
		return NpcMesh.hair(style)
	var step := snappedf(lift, LIFT_STEP)
	return _cached("hair|%s|%.1f" % [style, step], func():
		var parts: Array = [[NpcMesh._dome(0.143, 0.156, Transform3D(Basis(Vector3.RIGHT, -0.42), Vector3(0, 0.012, -0.008))), Transform3D()]]
		for lock in _locks(style, step):
			parts.append([horn(lock[0], lock[1], lock[2], lock[3], 0.62), Transform3D()])
		return MeshArrays.merge(parts))


## As mechas de cada corte: [raiz, meio, ponta, raio]. O sorteio é fixo (a mesma forma tem sempre o mesmo cabelo).
static func _locks(style: String, lift: float) -> Array:
	var out: Array = []
	var rng := RandomNumberGenerator.new()
	rng.seed = 692
	var up := Vector3(0, 1.0, -0.12).normalized()
	var back := Vector3(0, 0.30, -1.0).normalized()
	var sweep := back.lerp(up, lift).normalized()
	# [elevação, de, até (graus, 0 = testa), quantas, comprimento, raio]
	var rows: Array = [[12.0, 78.0, 282.0, 7, 0.17, 0.052], [38.0, 40.0, 320.0, 8, 0.23, 0.058], [64.0, 0.0, 300.0, 6, 0.29, 0.060], [88.0, 0.0, 0.0, 1, 0.33, 0.062]]
	match style:
		"flame": # poucas e largas, que se juntam numa ponta acima da cabeça
			rows = [[20.0, 70.0, 290.0, 6, 0.24, 0.066], [52.0, 0.0, 288.0, 5, 0.34, 0.074], [86.0, 0.0, 0.0, 1, 0.42, 0.074]]
		"crest": # uma fileira da testa à nuca
			rows = []
			for i in 7:
				var turn := lerpf(48.0, 205.0, i / 6.0)
				out.append(_lock(Vector3(0, sin(deg_to_rad(turn)), cos(deg_to_rad(turn))), Vector3(0, 0.75 + 0.25 * lift, -0.25).normalized(), 0.26 - 0.022 * absf(i - 2.0), 0.052, 0.25))
	for row in rows:
		for i in int(row[3]):
			var az := deg_to_rad(lerpf(row[1], row[2], float(i) / maxf(row[3] - 1, 1)) + rng.randf_range(-7, 7))
			var el := deg_to_rad(float(row[0]) + rng.randf_range(-5, 5))
			var root := Vector3(sin(az) * cos(el), sin(el), cos(az) * cos(el))
			var pull := 0.35 if style == "flame" else 0.52
			out.append(_lock(root, sweep, float(row[4]) * rng.randf_range(0.86, 1.14), row[5], pull))
	if style != "crest": # duas mechas soltas na testa
		for side in [-1.0, 1.0]:
			out.append([Vector3(side * 0.045, 0.112, 0.082), Vector3(side * 0.075, 0.15 + 0.04 * lift, 0.165), Vector3(side * 0.082, 0.052 + 0.07 * lift, 0.172), 0.024])
	if style == "mane": # a juba desce pelas costas
		for i in 9:
			var az := deg_to_rad(lerpf(112.0, 248.0, i / 8.0))
			var root := Vector3(sin(az), 0.15, cos(az)) * 0.12
			var reach := 0.46 - 0.05 * absf(i - 4.0)
			out.append([root, root + Vector3(sin(az) * 0.12, -0.06, cos(az) * 0.15), root + Vector3(sin(az) * 0.10, -reach, cos(az) * 0.10 - 0.03), 0.055])
	return out


## Uma mecha do couro cabeludo: sai reta da cabeça e verga para onde o penteado puxa.
static func _lock(root: Vector3, sweep: Vector3, length: float, radius: float, pull: float) -> Array:
	var from := root * 0.105 + Vector3(0, 0.02, -0.01)
	var mid := from + root.lerp(sweep, 0.25).normalized() * length * 0.55
	return [from, mid, mid + root.lerp(sweep, pull + 0.3).normalized() * length * 0.62, radius]


## Chifre, mecha ou garra: um cone que segue a curva raiz → meio → ponta. `belly` (0..1) engorda o meio.
static func horn(root: Vector3, mid: Vector3, tip: Vector3, radius: float, belly: float = 0.5, sides: int = 6, rings: int = 5) -> ArrayMesh:
	var verts := PackedVector3Array()
	var normals := PackedVector3Array()
	var indices := PackedInt32Array()
	var side := (mid - root).cross(tip - mid)
	if side.length_squared() < 0.0000001:
		side = (tip - root).cross(Vector3.RIGHT if absf((tip - root).normalized().x) < 0.9 else Vector3.UP)
	side = side.normalized()
	for i in rings:
		var t := float(i) / (rings - 1)
		var at := root.lerp(mid, t).lerp(mid.lerp(tip, t), t)
		var along := (mid - root).lerp(tip - mid, t).normalized()
		var other := along.cross(side).normalized()
		var r := radius * pow(1.0 - t, lerpf(1.0, 0.55, belly))
		for k in sides:
			var a := TAU * k / sides
			var out := side * cos(a) + other * sin(a)
			verts.append(at + out * r)
			normals.append((out + along * 0.25).normalized())
	for i in rings - 1:
		for k in sides:
			var k2 := (k + 1) % sides
			var a0 := i * sides + k
			var b0 := i * sides + k2
			indices.append_array([a0, a0 + sides, b0 + sides, a0, b0 + sides, b0])
	# a volta depende do lado para que `side` aponta: a face tem de olhar para fora
	var n := (verts[sides] - verts[0]).cross(verts[sides + 1] - verts[0])
	if n.dot(normals[0]) > 0.0: # o Godot desenha a face no sentido horário
		for i in range(0, indices.size(), 3):
			var keep := indices[i + 1]
			indices[i + 1] = indices[i + 2]
			indices[i + 2] = keep
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = verts
	arrays[Mesh.ARRAY_NORMAL] = normals
	arrays[Mesh.ARRAY_INDEX] = indices
	return MeshArrays.mesh_from(arrays)


## A malha de uma peça (`Presentation.SHAPES`), `size` em unidades do boneco (1,15 de altura), centrada; lâmina, chifre e cone nascem na
## base (y 0) e apontam para cima; a capa pende da gola (y 0) para baixo.
static func part(shape: String, size: Vector3) -> Mesh:
	return _cached("%s|%s" % [shape, size], func():
		var half := size * 0.5
		match shape:
			"box":
				var box := BoxMesh.new()
				box.size = size
				return box
			"cylinder":
				return NpcMesh.lathe([Vector2(0, -half.y), Vector2(half.x, -half.y), Vector2(half.x, half.y), Vector2(0, half.y)], 12, Vector2(1, size.z / size.x))
			"sphere", "capsule":
				var profile: Array = []
				var straight := maxf(0.0, half.y - half.x) if shape == "capsule" else 0.0
				var cap := half.y - straight
				for k in 9:
					var a := PI * (float(k) / 8.0 - 0.5)
					profile.append(Vector2(cos(a) * half.x, sin(a) * cap + signf(a) * straight))
				return NpcMesh.lathe(profile, 12, Vector2(1, size.z / size.x))
			"cone":
				return NpcMesh.lathe([Vector2(0, 0), Vector2(half.x, 0), Vector2(0, size.y)], 10, Vector2(1, size.z / size.x))
			"horn":
				return horn(Vector3.ZERO, Vector3(size.z * 0.2, size.y * 0.6, 0), Vector3(-size.z, size.y, 0), half.x, 0.8, 7, 6)
			"blade":
				return NpcMesh.lathe([Vector2(0, 0), Vector2(half.x, size.y * 0.06), Vector2(half.x * 0.86, size.y * 0.55), Vector2(0, size.y)], 4, Vector2(1, clampf(size.z / size.x, 0.05, 1.0) * 0.5))
			"ring": # a faixa que abraça o corpo: por fora e por dentro
				var r := half.x
				var thick := minf(0.018, r * 0.25)
				return NpcMesh.lathe([Vector2(r - thick, -half.y), Vector2(r, -half.y * 0.8), Vector2(r, half.y * 0.8), Vector2(r - thick, half.y)], 16, Vector2(1, size.z / size.x))
		return _cape(size.x, size.y))


## A capa: pano com pregas, justo nos ombros e aberto na barra. Pende de y 0 para baixo, atrás (−z).
static func _cape(width: float, length: float) -> ArrayMesh:
	const COLUMNS := 14
	const ROWS := 7
	var verts := PackedVector3Array()
	var normals := PackedVector3Array()
	var indices := PackedInt32Array()
	for r in ROWS:
		var v := float(r) / (ROWS - 1)
		for c in COLUMNS:
			var u := float(c) / (COLUMNS - 1) * 2.0 - 1.0
			var wide := width * 0.5 * lerpf(0.72, 1.0, sqrt(v))
			var wrap := (1.0 - u * u) * 0.05 * (1.0 - v * 0.4) # abraça as costas em cima
			var fold := cos(u * 13.0) * 0.016 * smoothstep(0.05, 0.8, v)
			verts.append(Vector3(u * wide, -length * v + 0.02 * u * u * (1.0 - v), -wrap - fold - 0.03 * v))
	for r in ROWS:
		for c in COLUMNS:
			var dx := verts[r * COLUMNS + mini(c + 1, COLUMNS - 1)] - verts[r * COLUMNS + maxi(c - 1, 0)]
			var dy := verts[mini(r + 1, ROWS - 1) * COLUMNS + c] - verts[maxi(r - 1, 0) * COLUMNS + c]
			normals.append(dy.cross(dx).normalized() * (1.0 if dy.cross(dx).z < 0.0 else -1.0))
	for r in ROWS - 1:
		for c in COLUMNS - 1:
			var a := r * COLUMNS + c
			indices.append_array([a, a + 1, a + COLUMNS, a + 1, a + COLUMNS + 1, a + COLUMNS])
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = verts
	arrays[Mesh.ARRAY_NORMAL] = normals
	arrays[Mesh.ARRAY_INDEX] = indices
	return MeshArrays.mesh_from(arrays)


static func _cached(key: String, factory: Callable) -> Mesh:
	if not _cache.has(key):
		_cache[key] = factory.call()
	return _cache[key]
