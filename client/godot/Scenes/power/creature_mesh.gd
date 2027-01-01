extends RefCounted
## #1370: o corpo de uma criatura, só com dado (`Presentation.forms[].creature`): juntas, massas de carne que se fundem numa pele só e peças duras
## (olho, chifre, asa, cristal). A malha sai de uma linha de trabalho, uma vez por forma, e todos que a vestem usam a mesma. Medidas em metros de um
## corpo de tamanho 1, de pé: x para a esquerda dele, y para cima (0 = o chão), z para a frente.

const FormMesh := preload("res://Scenes/power/form_mesh.gd")
const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")
const SHADER := preload("res://shaders/power/creature.gdshader")

const SKINS: Array[String] = ["hide", "scales", "rock", "slime", "bark", "crystal", "ember", "shell", "void", "circuit"]
const GAITS: Array[String] = ["two", "four", "none"]
const MOVES: Array[String] = ["sway", "flap", "copy", "still"]
const SHAPES: Array[String] = ["eye", "horn", "crystal", "wing", "petal", "sphere", "box", "ring", "cylinder", "blade"]
const MIDDLE: Array[String] = ["hip", "chest", "neck", "head", "jaw", "eyes"]
const SIDES: Array[String] = ["arm", "elbow", "hand", "leg", "knee", "foot"]
const PARENT := {"chest": "hip", "neck": "chest", "head": "neck", "jaw": "head", "eyes": "head", "arm": "chest", "elbow": "arm", "hand": "elbow", "leg": "hip", "knee": "leg", "foot": "knee"}
const MELT := 0.05 ## m: quanto duas massas vizinhas se fundem
const CELLS := 58.0 ## malha pela medida maior do corpo
const CELL := [0.02, 0.05]

static var _made: Dictionary = {} ## conteúdo -> {mesh, bones, soles, ends, material}
static var _jobs: Dictionary = {} ## conteúdo -> [tarefa, saída]


## A criatura do dado, conferida; {} se não há ou se não serve (o motor já recusou na borda; aqui só se tolera).
static func read(raw: Variant, path: String, errors: Array) -> Dictionary:
	if raw == null:
		return {}
	if not raw is Dictionary or not raw.get("joints") is Dictionary or not raw.get("flesh") is Array or not raw.joints.has("hip"):
		errors.append("%s: precisa de joints (com hip) e flesh" % path)
		return {}
	var out := {"skin": raw.get("skin", "hide"), "gait": raw.get("gait", "two"), "hover": float(raw.get("hover", 0.0)), "colors": [], "joints": {}, "bones": [], "flesh": [], "parts": []}
	if not out.skin in SKINS:
		errors.append("%s.skin: desconhecida '%s'" % [path, out.skin])
		out.skin = "hide"
	if not out.gait in GAITS:
		out.gait = "two"
	for entry in raw.get("colors", []):
		out.colors.append([Color.html(String(entry.get("color", "888888"))), float(entry.get("glow", 0.0))] if entry is Dictionary else [Color.html(String(entry)), 0.0])
	if out.colors.is_empty():
		out.colors.append([Color("888888"), 0.0])
	for key: String in raw.joints:
		if key in MIDDLE or key in SIDES:
			out.joints[key] = _v(raw.joints[key])
	for b in _list(raw.get("bones")):
		out.bones.append({"id": String(b.id), "on": String(b.get("on", "chest")), "at": _v(b.get("at")), "move": String(b.get("move", "sway")), "of": (String(b.of) if b.get("of") != null else ""),
			"swing": float(b.get("swing", 10.0)), "rate": float(b.get("rate", 0.5)), "mirror": b.get("mirror") == true})
	for f in _list(raw.get("flesh")):
		var from := _v(f.get("from"))
		var r: Array = f.get("r", [0.1])
		out.flesh.append({"on": String(f.get("on", "hip")), "from": from, "to": _v(f.get("to"), from), "r0": float(r[0]), "r1": float(r[-1]), "flat": _v(f.get("flat"), Vector3.ONE),
			"color": clampi(int(f.get("color", 0)), 0, out.colors.size() - 1), "mirror": f.get("mirror") == true})
	for p in _list(raw.get("parts")):
		out.parts.append({"on": String(p.get("on", "head")), "shape": String(p.get("shape", "horn")), "at": _v(p.get("at")), "size": _v(p.get("size"), Vector3.ONE * 0.1), "rot": _v(p.get("rot")),
			"bend": float(p.get("bend", 0.0)), "color": clampi(int(p.get("color", 0)), 0, out.colors.size() - 1), "mirror": p.get("mirror") == true})
	out.key = hash(out)
	return out


static func _list(raw: Variant) -> Array:
	return raw if raw is Array else []


static func _v(raw: Variant, fallback := Vector3.ZERO) -> Vector3:
	return Vector3(raw[0], raw[1], raw[2]) if raw is Array and raw.size() == 3 else fallback


## O corpo pronto, ou {} enquanto a malha está sendo feita. `now` espera por ela (fotos e testes).
static func of(data: Dictionary, now := false) -> Dictionary:
	if data.is_empty():
		return {}
	if _made.has(data.key):
		return _made[data.key]
	if not _jobs.has(data.key):
		var hard: Array = [] # as peças duras nascem na linha principal: as malhas delas são compartilhadas
		for part in data.parts:
			hard.append(_shape(part))
		var out := {}
		_jobs[data.key] = [WorkerThreadPool.add_task(_work.bind(data, hard, out)), out]
	var job: Array = _jobs[data.key]
	if not now and not WorkerThreadPool.is_task_completed(job[0]):
		return {}
	WorkerThreadPool.wait_for_task_completion(job[0])
	_jobs.erase(data.key)
	var made: Dictionary = job[1]
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, made.arrays, [], {}, Mesh.ARRAY_CUSTOM_RGBA_FLOAT << Mesh.ARRAY_FORMAT_CUSTOM0_SHIFT)
	made.erase("arrays")
	var material := ShaderMaterial.new()
	material.shader = SHADER
	material.set_shader_parameter("kind", SKINS.find(data.skin))
	mesh.surface_set_material(0, material)
	made.mesh = mesh
	_made[data.key] = made
	return made


## Os ossos em ordem (o pai antes): [{name, up, at, move, ...}].
static func bones_of(data: Dictionary) -> Array:
	var out: Array = []
	var index := {}
	var add := func(name: String, up: String, at: Vector3, more: Dictionary) -> void:
		index[name] = out.size()
		out.append({"name": name, "up": index.get(up, -1), "at": at}.merged(more))
	for name in MIDDLE:
		if data.joints.has(name):
			var up: String = PARENT.get(name, "")
			while up != "" and not index.has(up):
				up = PARENT.get(up, "")
			add.call(name, up, data.joints[name], {})
	for name in SIDES:
		if data.joints.has(name):
			for s: float in [1.0, -1.0]:
				var side := "L" if s > 0.0 else "R"
				var up: String = PARENT[name] + ("" if PARENT[name] in MIDDLE else side)
				add.call(name + side, up if index.has(up) else "hip", data.joints[name] * Vector3(s, 1, 1), {})
	for b in data.bones:
		for s: float in ([1.0, -1.0] if b.mirror else [1.0]):
			var side := ("L" if s > 0.0 else "R") if b.mirror else ""
			var up: String = b.on + side if index.has(b.on + side) else b.on
			add.call(b.id + side, up, b.at * Vector3(s, 1, 1), {"move": b.move, "of": b.of + side if index.has(b.of + side) else b.of, "swing": deg_to_rad(b.swing), "rate": b.rate * TAU, "side": s})
	return out


## --- fora do quadro ------------------------------------------------------------------------------------------------------------

static func _work(data: Dictionary, hard: Array, out: Dictionary) -> void:
	var bones := bones_of(data)
	var index := {}
	for i in bones.size():
		index[bones[i].name] = i
	var blobs: Array = [] # [osso, a, b, r0, r1, achatado, cor]
	for f in data.flesh:
		for s: float in ([1.0, -1.0] if f.mirror else [1.0]):
			blobs.append([_bone(index, f.on, s, f.mirror), f.from * Vector3(s, 1, 1), f.to * Vector3(s, 1, 1), f.r0, f.r1, f.flat, f.color])
	var flesh := _nets(blobs)
	var verts: PackedVector3Array = flesh[0]
	var normals: PackedVector3Array = flesh[1]
	var tris: PackedInt32Array = flesh[2]
	var colors := PackedColorArray()
	var custom := PackedFloat32Array()
	var uvs := PackedVector2Array()
	var bone_ids := PackedInt32Array()
	var weights := PackedFloat32Array()
	var tints: Array = data.colors.map(func(c: Array) -> Color:
		var tint: Color = (c[0] as Color).srgb_to_linear()
		return Color(tint.r, tint.g, tint.b, c[1] / 4.0))
	for v in verts:
		_bind(v, blobs, tints, colors, bone_ids, weights)
		custom.append_array([v.x, v.y, v.z, 0.0])
		uvs.append(Vector2.ZERO)
	for i in data.parts.size():
		var part: Dictionary = data.parts[i]
		var shape: Array = hard[i]
		var place := Transform3D(Basis.from_euler(part.rot * (PI / 180.0)), part.at)
		var what := 3.0 if part.shape == "eye" else (2.0 if part.shape in ["wing", "petal", "crystal"] else 1.0)
		var tint: Color = tints[part.color]
		for s: float in ([1.0, -1.0] if part.mirror else [1.0]):
			var start := verts.size()
			var bone := _bone(index, part.on, s, part.mirror)
			for k in shape[0].size():
				var local: Vector3 = shape[0][k]
				var at: Vector3 = place * local * Vector3(s, 1, 1)
				verts.append(at)
				normals.append((place.basis * shape[1][k] * Vector3(s, 1, 1)).normalized())
				colors.append(tint)
				custom.append_array([at.x, at.y, at.z, what])
				uvs.append(Vector2(local.x / part.size.x, local.y / part.size.y) * 2.0 if local.z > 0.0 or what != 3.0 else Vector2(2, 2))
				bone_ids.append_array([bone, 0, 0, 0])
				weights.append_array([1.0, 0.0, 0.0, 0.0])
			var list: PackedInt32Array = shape[2]
			for k in range(0, list.size(), 3):
				tris.append_array([start + list[k], start + list[k + (1 if s > 0.0 else 2)], start + list[k + (2 if s > 0.0 else 1)]])
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = verts
	arrays[Mesh.ARRAY_NORMAL] = normals
	arrays[Mesh.ARRAY_COLOR] = colors
	arrays[Mesh.ARRAY_TEX_UV] = uvs
	arrays[Mesh.ARRAY_CUSTOM0] = custom
	arrays[Mesh.ARRAY_BONES] = bone_ids
	arrays[Mesh.ARRAY_WEIGHTS] = weights
	arrays[Mesh.ARRAY_INDEX] = tris
	out.arrays = arrays
	out.bones = bones
	var low := INF
	var tall := 0.0
	var ends: Array = [] # [osso, ponto, raio]: por onde o corpo toca o chão
	for b in blobs:
		for e: Array in [[b[1], b[3]], [b[2], b[4]]]:
			var r: float = e[1] * b[5].y
			ends.append([b[0], e[0], r])
			low = minf(low, e[0].y - r)
	for v in verts:
		tall = maxf(tall, v.y)
	out.ends = ends
	out.soles = ends.filter(func(e: Array) -> bool: return e[1].y - e[2] < low + 0.1)
	out.tall = tall


static func _bone(index: Dictionary, name: String, s: float, mirrored: bool) -> int:
	var side := name + ("L" if s > 0.0 else "R")
	return index[side] if (mirrored or not index.has(name)) and index.has(side) else index.get(name, 0)


static func _far(p: Vector3, b: Array) -> float:
	var flat: Vector3 = b[5]
	var a: Vector3 = b[1]
	var ab: Vector3 = b[2] - a
	var pa := p - a
	var t := clampf(pa.dot(ab) / maxf(ab.length_squared(), 0.000001), 0.0, 1.0)
	return ((pa - ab * t) / flat).length() * minf(flat.x, minf(flat.y, flat.z)) - lerpf(b[3], b[4], t) * minf(flat.x, minf(flat.y, flat.z))


## A quem cada ponto da pele pertence: até quatro ossos, e a cor da massa mais perto.
static func _bind(v: Vector3, blobs: Array, tints: Array, colors: PackedColorArray, ids: PackedInt32Array, weights: PackedFloat32Array) -> void:
	var per := {}
	var color := Color(0, 0, 0, 0)
	var sum := 0.0
	for b in blobs:
		var d := _far(v, b)
		if d > 0.16:
			continue
		var w := exp(-maxf(d, -0.02) / 0.022)
		per[b[0]] = maxf(per.get(b[0], 0.0), w)
		var c := w * w
		color += tints[b[6]] * c
		sum += c
	var best := per.keys()
	best.sort_custom(func(x, y) -> bool: return per[x] > per[y] if per[x] != per[y] else x < y)
	var total := 0.0
	for i in mini(4, best.size()):
		total += per[best[i]]
	for i in 4:
		ids.append(best[i] if i < best.size() else 0)
		weights.append(per[best[i]] / total if i < best.size() else (1.0 if best.is_empty() and i == 0 else 0.0))
	colors.append(color / maxf(sum, 0.000001) if sum > 0.0 else tints[0])


## A pele das massas fundidas: campo de distância numa grade e uma malha lisa por cima ("surface nets").
static func _nets(blobs: Array) -> Array:
	var box := AABB()
	for i in blobs.size():
		var b: Array = blobs[i]
		var r: Vector3 = Vector3.ONE * maxf(b[3], b[4]) * maxf(b[5].x, maxf(b[5].y, b[5].z))
		var mine := AABB(b[1] - r, r * 2.0).merge(AABB(b[2] - r, r * 2.0))
		box = mine if i == 0 else box.merge(mine)
	var step := clampf(maxf(box.size.x, maxf(box.size.y, box.size.z)) / CELLS, CELL[0], CELL[1])
	box = box.grow(step * 2.5)
	var nx := int(ceil(box.size.x / step)) + 1
	var ny := int(ceil(box.size.y / step)) + 1
	var nz := int(ceil(box.size.z / step)) + 1
	var o := box.position
	var field := PackedFloat32Array()
	field.resize(nx * ny * nz)
	field.fill(1.0)
	for b in blobs:
		var grown: Vector3 = Vector3.ONE * (maxf(b[3], b[4]) * maxf(b[5].x, maxf(b[5].y, b[5].z)) + MELT + step * 2.0)
		var low: Vector3 = ((b[1] as Vector3).min(b[2]) - grown - o) / step
		var high: Vector3 = ((b[1] as Vector3).max(b[2]) + grown - o) / step
		var flat: Vector3 = b[5]
		var least := minf(flat.x, minf(flat.y, flat.z))
		var a: Vector3 = b[1]
		var ab: Vector3 = b[2] - a
		var along := ab / maxf(ab.length_squared(), 0.000001)
		var r0: float = b[3] * least
		var dr: float = b[4] * least - r0
		var thin := Vector3.ONE / flat * least
		for z in range(maxi(0, int(low.z)), mini(nz, int(high.z) + 2)):
			for y in range(maxi(0, int(low.y)), mini(ny, int(high.y) + 2)):
				var at := nx * (y + ny * z)
				for x in range(maxi(0, int(low.x)), mini(nx, int(high.x) + 2)):
					var pa := o + Vector3(x, y, z) * step - a
					var t := clampf(pa.dot(along), 0.0, 1.0)
					var d := ((pa - ab * t) * thin).length() - r0 - dr * t
					var old := field[at + x]
					var h := maxf(MELT - absf(d - old), 0.0) / MELT
					field[at + x] = minf(d, old) - h * h * MELT * 0.25
	var verts := PackedVector3Array()
	var normals := PackedVector3Array()
	var tris := PackedInt32Array()
	var cell := PackedInt32Array()
	cell.resize(nx * ny * nz)
	cell.fill(-1)
	var sx := 1
	var sy := nx
	var sz := nx * ny
	var edges := [[0, 1], [2, 3], [4, 5], [6, 7], [0, 2], [1, 3], [4, 6], [5, 7], [0, 4], [1, 5], [2, 6], [3, 7]]
	var corner := [Vector3(0, 0, 0), Vector3(1, 0, 0), Vector3(0, 1, 0), Vector3(1, 1, 0), Vector3(0, 0, 1), Vector3(1, 0, 1), Vector3(0, 1, 1), Vector3(1, 1, 1)]
	var off := [0, sx, sy, sx + sy, sz, sx + sz, sy + sz, sx + sy + sz]
	for z in nz - 1:
		for y in ny - 1:
			var at := nx * (y + ny * z)
			for x in nx - 1:
				var i := at + x
				var first := field[i] < 0.0
				if (field[i + sx] < 0.0) == first and (field[i + sy] < 0.0) == first and (field[i + sx + sy] < 0.0) == first and (field[i + sz] < 0.0) == first \
						and (field[i + sx + sz] < 0.0) == first and (field[i + sy + sz] < 0.0) == first and (field[i + sx + sy + sz] < 0.0) == first:
					continue
				var sum := Vector3.ZERO
				var count := 0
				for e: Array in edges:
					var d0 := field[i + off[e[0]]]
					var d1 := field[i + off[e[1]]]
					if (d0 < 0.0) != (d1 < 0.0):
						sum += (corner[e[0]] as Vector3).lerp(corner[e[1]], d0 / (d0 - d1))
						count += 1
				var steep := Vector3.ZERO # para onde o campo cresce: a normal
				for c in 8:
					steep += ((corner[c] as Vector3) * 2.0 - Vector3.ONE) * field[i + off[c]]
				cell[i] = verts.size()
				verts.append(o + (Vector3(x, y, z) + sum / count) * step)
				normals.append(steep.normalized())
	for z in range(1, nz - 1):
		for y in range(1, ny - 1):
			var at := nx * (y + ny * z)
			for x in range(1, nx - 1):
				var i := at + x
				var inside := field[i] < 0.0
				if (field[i + sx] < 0.0) != inside:
					_quad(tris, cell[i - sy - sz], cell[i - sz], cell[i], cell[i - sy], inside)
				if (field[i + sy] < 0.0) != inside:
					_quad(tris, cell[i - sx - sz], cell[i - sx], cell[i], cell[i - sz], inside)
				if (field[i + sz] < 0.0) != inside:
					_quad(tris, cell[i - sx - sy], cell[i - sy], cell[i], cell[i - sx], inside)
	return [verts, normals, tris]


static func _quad(tris: PackedInt32Array, a: int, b: int, c: int, d: int, inside: bool) -> void:
	if inside: # o Godot desenha a face no sentido horário
		tris.append_array([a, c, b, a, d, c])
	else:
		tris.append_array([a, b, c, a, c, d])


## --- peças duras ---------------------------------------------------------------------------------------------------------------

## [pontos, normais, índices] de uma peça, na base dela.
static func _shape(part: Dictionary) -> Array:
	var size: Vector3 = part.size
	match part.shape:
		"eye":
			return MeshArrays.indexed(FormMesh.part("sphere", size))
		"horn":
			return MeshArrays.indexed(FormMesh.horn(Vector3.ZERO, Vector3(0, size.y * 0.55, 0), Vector3(0, size.y * (1.0 - 0.35 * absf(part.bend)), size.y * part.bend), size.x * 0.5, 0.45, 10, 8))
		"crystal":
			return _facets(size)
		"wing":
			return _wing(size, 4, 0.16)
		"petal":
			return _petal(size)
	return MeshArrays.indexed(FormMesh.part(part.shape, size))


## Um cristal de seis lados com a ponta torta; cada face com a normal dela.
static func _facets(size: Vector3) -> Array:
	var verts := PackedVector3Array()
	var normals := PackedVector3Array()
	var tris := PackedInt32Array()
	var ring := func(k: int, y: float, r: float) -> Vector3: return Vector3(cos(TAU * k / 6.0) * size.x * r, size.y * y, sin(TAU * k / 6.0) * size.z * r)
	var tip := Vector3(size.x * 0.1, size.y, 0)
	for k in 6:
		for f: Array in [[ring.call(k, 0.0, 0.4), ring.call(k + 1, 0.0, 0.4), ring.call(k + 1, 0.68, 0.5), ring.call(k, 0.74, 0.5)], [ring.call(k, 0.74, 0.5), ring.call(k + 1, 0.68, 0.5), tip]]:
			var n: Vector3 = (f[2] - f[0]).cross(f[1] - f[0]).normalized()
			var start := verts.size()
			for p in f:
				verts.append(p)
				normals.append(n)
			for t in range(1, f.size() - 1):
				tris.append_array([start, start + t, start + t + 1])
	return [verts, normals, tris]


## Uma asa de pele esticada em dedos: a raiz na origem, aberta para +x; `size` = envergadura, altura, grossura do dedo.
static func _wing(size: Vector3, fingers: int, scallop: float) -> Array:
	var verts := PackedVector3Array()
	var normals := PackedVector3Array()
	var tris := PackedInt32Array()
	var wrist := Vector3(size.x * 0.34, size.y * 0.52, 0)
	var tips: Array = [Vector3(size.x, size.y * 0.46, -size.x * 0.10)]
	for i in range(1, fingers + 1):
		var k := float(i) / fingers
		tips.append(Vector3(size.x * lerpf(1.0, 0.06, k), -size.y * 0.5 * sin(k * PI * 0.62), -size.x * 0.10 * (1.0 - k)))
	const N := 6
	for f in tips.size() - 1:
		var start := verts.size()
		for i in N + 1:
			for j in N + 1:
				var u := float(i) / N
				var v := float(j) / N
				var edge: Vector3 = (tips[f] as Vector3).lerp(tips[f + 1], v)
				edge = edge.lerp(wrist, scallop * sin(v * PI))
				var root: Vector3 = wrist if f < tips.size() - 2 else wrist.lerp(Vector3.ZERO, v)
				var p := root.lerp(edge, u)
				p.z += sin(v * PI) * u * (1.0 - u * 0.5) * size.x * 0.07
				verts.append(p)
				normals.append(Vector3(0, 0.1, 1).normalized())
		for i in N:
			for j in N:
				var a := start + i * (N + 1) + j
				tris.append_array([a, a + N + 1, a + N + 2, a, a + N + 2, a + 1])
	var bones: Array = [[Vector3.ZERO, wrist]]
	for t in tips.size() - 1:
		bones.append([wrist, tips[t]])
	for b in bones:
		var bone := MeshArrays.indexed(FormMesh.horn(b[0], (b[0] as Vector3).lerp(b[1], 0.5) + Vector3(0, size.y * 0.03, 0), b[1], size.z, 0.9, 6, 5))
		var start := verts.size()
		verts.append_array(bone[0])
		normals.append_array(bone[1])
		for i in bone[2]:
			tris.append(start + i)
	return [verts, normals, tris]


## Uma folha ou asa de inseto: a raiz na origem, comprida para +y.
static func _petal(size: Vector3) -> Array:
	var verts := PackedVector3Array()
	var normals := PackedVector3Array()
	var tris := PackedInt32Array()
	const N := 10
	for i in N + 1:
		var v := float(i) / N
		var half := size.x * 0.5 * pow(sin(PI * pow(v, 0.75)), 0.7)
		for j in 3:
			verts.append(Vector3((j - 1) * half, size.y * v, size.z * sin(v * PI) + absf(j - 1) * half * 0.18))
			normals.append(Vector3((j - 1) * -0.18, 0, 1).normalized())
	for i in N:
		for j in 2:
			var a := i * 3 + j
			tris.append_array([a, a + 3, a + 4, a, a + 4, a + 1])
	return [verts, normals, tris]
