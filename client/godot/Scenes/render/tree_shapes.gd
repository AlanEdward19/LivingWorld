extends RefCounted
## #1320: as malhas das árvores, feitas por código e guardadas uma vez. A de longe é UMA para as duas espécies (a folhosa vai nos atributos
## CUSTOM e a instância escolhe): um desenho para a mata inteira. As de perto (`near_trees.gd`) têm galho e folhagem de verdade: a
## conífera em andares de ramos caídos, a folhosa em maços com ramos na borda, o tronco com raiz e galho. Todas cabem no volume do cone de
## `scenery.gd` (a largura e a altura são do motor). A cor do vértice é a sombra própria: fundo escuro, ponta clara.

const Shared := preload("res://Scenes/render/shared_make.gd")
const R := 0.34 ## os de `scenery.gd` (CROWN_RADIUS, CROWN_HEIGHT, TRUNK_RADIUS, TRUNK_HEIGHT)
const H := 0.9
const TRUNK_R := 0.07
const TRUNK_H := 0.5
const SIDES := 7
## Perfil de longe, de baixo para cima: [altura, raio] da conífera e da folhosa, o mesmo número de anéis.
const FIR := [[-0.5, 0.96], [-0.08, 0.46], [-0.12, 0.70]]
const BROAD := [[-0.40, 0.62], [-0.10, 1.0], [0.26, 0.74]]
const FIR_SHADE := [[-0.5, 0.96], [-0.02, 0.58]] ## e os da copa que só faz sombra
const STALK := R * 0.13
const BROAD_SHADE := [[-0.30, 0.88], [0.18, 0.86]]
## Os maços da folhosa: centro (em raios e alturas da copa) e tamanho; dois arranjos.
const PUFFS := [
	[[Vector3(0, -0.02, 0), 0.66], [Vector3(0.46, -0.16, 0.14), 0.46], [Vector3(-0.36, -0.10, 0.34), 0.48], [Vector3(0.10, 0.24, 0.08), 0.50],
		[Vector3(0.02, -0.20, -0.48), 0.46], [Vector3(-0.42, 0.06, -0.26), 0.42], [Vector3(0.30, 0.10, -0.34), 0.42]],
	[[Vector3(0.05, 0.02, 0), 0.62], [Vector3(-0.50, -0.20, 0.05), 0.44], [Vector3(0.36, -0.04, 0.38), 0.46], [Vector3(-0.08, 0.27, -0.10), 0.46],
		[Vector3(0.44, -0.22, -0.28), 0.44], [Vector3(-0.22, -0.02, -0.48), 0.44], [Vector3(-0.20, 0.10, 0.42), 0.42], [Vector3(0.14, -0.28, 0.10), 0.5]],
]


static func _roll(a: int, b: int) -> float:
	var h: int = (a * 73856093) ^ (b * 19349663)
	h = (h ^ (h >> 13)) * 1274126177
	return float(abs(h) % 10000) / 10000.0


static func far() -> ArrayMesh:
	var ready: Variant = Shared.got("tree_far")
	if ready != null:
		return ready
	var places := [_rings(FIR, 0.5, 0.0), _rings(BROAD, 0.47, 1.0)]
	var index := PackedInt32Array()
	for ring in FIR.size() - 1:
		for i in SIDES:
			var a := 1 + ring * SIDES + i
			var b := 1 + ring * SIDES + (i + 1) % SIDES
			index.append_array([a, b, a + SIDES, b, b + SIDES, a + SIDES])
	var last := 1 + (FIR.size() - 1) * SIDES
	for i in SIDES:
		index.append_array([0, 1 + (i + 1) % SIDES, 1 + i]) # por baixo
		index.append_array([last + i, last + (i + 1) % SIDES, last + SIDES]) # a ponta
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = places[0]
	arrays[Mesh.ARRAY_NORMAL] = _smooth(places[0], index)
	arrays[Mesh.ARRAY_CUSTOM0] = _flat(places[1])
	arrays[Mesh.ARRAY_CUSTOM1] = _flat(_smooth(places[1], index))
	var tones := PackedColorArray()
	for v: Vector3 in places[0]:
		tones.append(_tone(0.62 + 0.4 * (v.y / H + 0.5)))
	arrays[Mesh.ARRAY_COLOR] = tones
	arrays[Mesh.ARRAY_INDEX] = index
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays, [], {},
		(Mesh.ARRAY_CUSTOM_RGB_FLOAT << Mesh.ARRAY_FORMAT_CUSTOM0_SHIFT) | (Mesh.ARRAY_CUSTOM_RGB_FLOAT << Mesh.ARRAY_FORMAT_CUSTOM1_SHIFT))
	return Shared.keep("tree_far", mesh)


## A copa que só faz sombra: o contorno das de longe com menos da metade dos triângulos (a mata inteira passa por aqui uma vez por fatia da
## sombra do sol). Sem o fundo, que a luz do sol não vê; com o tronco junto, que assim não é outro desenho.
static func shade() -> ArrayMesh:
	var ready: Variant = Shared.got("tree_shade")
	if ready != null:
		return ready
	var n := 6
	var places := [_rings(FIR_SHADE, 0.5, 0.0, n), _rings(BROAD_SHADE, 0.47, 0.5, n)]
	var index := PackedInt32Array()
	for i in n:
		var a := 1 + i
		var b := 1 + (i + 1) % n
		index.append_array([a, b, a + n, b, b + n, a + n, a + n, b + n, 1 + 2 * n])
	var foot: int = places[0].size() # o tronco: um talo de três lados até o chão (o que sobra fica debaixo dele)
	for y: float in [-1.7, -0.5]:
		for i in 3:
			var at := Vector3(cos(TAU * i / 3.0) * STALK, y * H, sin(TAU * i / 3.0) * STALK)
			for place: PackedVector3Array in places:
				place.append(at)
	for i in 3:
		var a := foot + i
		var b := foot + (i + 1) % 3
		index.append_array([a, b, a + 3, b, b + 3, a + 3])
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = places[0]
	arrays[Mesh.ARRAY_CUSTOM0] = _flat(places[1])
	arrays[Mesh.ARRAY_INDEX] = index
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays, [], {}, Mesh.ARRAY_CUSTOM_RGB_FLOAT << Mesh.ARRAY_FORMAT_CUSTOM0_SHIFT)
	return Shared.keep("tree_shade", mesh)


## `lumps`: quanto o contorno se dobra em maços (a folhosa); mais faces ou recorte por ponto aqui custam 0,2 ms na mata inteira: o volume é da malha média.
static func _rings(profile: Array, top: float, lumps: float, sides := SIDES) -> PackedVector3Array:
	var out := PackedVector3Array([Vector3(0, float(profile[0][0]) * H + 0.05 * H, 0)])
	for ring in profile.size():
		for i in sides:
			var a := TAU * (i + 0.5 * (ring % 2)) / sides
			var fold := 0.5 + 0.5 * sin(a * 4.0 + ring * 2.1) * cos(a + ring * 0.9)
			var wide: float = profile[ring][1] * R * (0.88 + 0.12 * _roll(i, ring)) * lerpf(1.0, 0.80 + 0.24 * fold, lumps)
			out.append(Vector3(cos(a) * wide, (float(profile[ring][0]) - 0.05 * _roll(i, ring + 9)) * H, sin(a) * wide))
	out.append(Vector3(0, top * H, 0))
	return out


static func _flat(from: PackedVector3Array) -> PackedFloat32Array:
	var out := PackedFloat32Array()
	for v in from:
		out.append_array([v.x, v.y, v.z])
	return out


static func _smooth(at: PackedVector3Array, index: PackedInt32Array) -> PackedVector3Array:
	var out := PackedVector3Array()
	out.resize(at.size())
	for t in range(0, index.size(), 3):
		var face := (at[index[t + 2]] - at[index[t]]).cross(at[index[t + 1]] - at[index[t]])
		for k in 3:
			out[index[t + k]] += face
	for i in out.size():
		out[i] = out[i].normalized()
	return out


static func _tone(v: float) -> Color:
	return Color(v, v, v)


static func _tri(tool: SurfaceTool, points: Array, normals: Array, tones: Array) -> void:
	for k in 3:
		tool.set_normal(normals[k])
		tool.set_color(_tone(tones[k]))
		tool.add_vertex(points[k])


## A conífera: andares de ramos que saem do tronco e caem na ponta, cada ramo uma telha com dois raminhos de lado; por dentro um cone escuro.
static func fir(middle := false) -> ArrayMesh:
	var key := "fir%s" % middle
	var ready: Variant = Shared.got("tree_%s" % key)
	if ready != null:
		return ready
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	var tiers := 6 if middle else 10
	for tier in tiers:
		var k := float(tier) / (tiers - 1)
		var y := H * lerpf(-0.42, 0.40, pow(k, 0.92))
		var wide := R * lerpf(1.0, 0.13, pow(k, 0.85))
		var count := roundi(lerpf(8.0, 4.0, k)) if middle else roundi(lerpf(11.0, 5.0, k))
		for i in count:
			var roll := _roll(tier * 31 + i, 7)
			var a := TAU * (i + tier * 0.38 + (roll - 0.5) * 0.5) / count
			var long := wide * (0.74 + 0.26 * _roll(i, tier + 40))
			_bough(tool, Vector3(0, y + H * 0.045, 0), a, long, H * (0.05 + 0.035 * roll) * (1.0 - 0.4 * k), long * lerpf(0.30, 0.42, k) * (1.6 if middle else 1.0), 0.66 + 0.34 * k, not middle)
	for i in 7: # o miolo: ninguém vê o céu pelo meio da árvore
		var a := TAU * i / 7.0
		var b := TAU * (i + 1) / 7.0
		var foot := [Vector3(cos(a), 0, sin(a)), Vector3(cos(b), 0, sin(b))]
		var low := Vector3(0, -H * 0.42, 0)
		_tri(tool, [low + foot[0] * R * 0.6, Vector3(0, H * 0.5, 0), low + foot[1] * R * 0.6], [foot[0], Vector3.UP, foot[1]], [0.34, 0.9, 0.34])
		_tri(tool, [low + foot[0] * R * 0.6, low + foot[1] * R * 0.6, low + Vector3(0, H * 0.03, 0)], [Vector3.DOWN, Vector3.DOWN, Vector3.DOWN], [0.34, 0.34, 0.25])
	return Shared.keep("tree_%s" % key, tool.commit())


static func _bough(tool: SurfaceTool, from: Vector3, angle: float, long: float, fall: float, wide: float, light: float, twigs: bool) -> void:
	var out := Vector3(cos(angle), 0, sin(angle))
	var side := Vector3(-out.z, 0, out.x)
	var mid := from + out * long * 0.58 - Vector3(0, fall * 0.35, 0)
	var tip := from + out * long - Vector3(0, fall, 0)
	var left := mid + side * wide * 0.5 - Vector3(0, fall * 0.45, 0)
	var right := mid - side * wide * 0.5 - Vector3(0, fall * 0.45, 0)
	var up := (out * 0.55 + Vector3.UP).normalized()
	var to_left := (up + side * 0.55).normalized()
	var to_right := (up - side * 0.55).normalized()
	var dark := 0.42 * light
	_tri(tool, [from, left, mid], [up, to_left, up], [dark, 0.72 * light, 0.8 * light])
	_tri(tool, [from, mid, right], [up, up, to_right], [dark, 0.8 * light, 0.72 * light])
	_tri(tool, [mid, left, tip], [up, to_left, up], [0.8 * light, 0.72 * light, 1.12 * light])
	_tri(tool, [mid, tip, right], [up, up, to_right], [0.8 * light, 1.12 * light, 0.72 * light])
	for way: float in ([-1.0, 1.0] if twigs else []): # o raminho que abre o contorno
		var root := from + out * long * 0.42 - Vector3(0, fall * 0.2, 0)
		var end := root + (out * 0.62 + side * way * 0.72) * long * 0.52 - Vector3(0, fall * 0.8, 0)
		var across := (out * 0.72 - side * way * 0.62) * wide * 0.22
		var lean := (up + side * way * 0.7).normalized()
		_tri(tool, [root - across, end, root + across], [lean, lean, lean], [0.6 * light, 1.08 * light, 0.7 * light])


## `middle`: a de meia distância, os mesmos maços sem os raminhos.
## A folhosa: maços irregulares que se atravessam e, na face de cada um, raminhos de folha que quebram o contorno.
static func broad(kind: int, middle := false) -> ArrayMesh:
	var key := "broad%d%s" % [kind, middle]
	return Shared.once("tree_%s" % key, func() -> ArrayMesh: return _leafy(PUFFS[kind], 0 if middle else 2, kind))


## O arbusto: três maços baixos, no mesmo desenho da copa.
static func bush() -> ArrayMesh:
	return Shared.once("tree_bush", func() -> ArrayMesh: return _leafy([[Vector3(0, 0, 0), 0.62], [Vector3(0.48, -0.16, 0.2), 0.46], [Vector3(-0.4, -0.12, -0.28), 0.5]], 2, 5))


static func _leafy(puffs: Array, sprigs: int, kind: int) -> ArrayMesh:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	var ball := SphereMesh.new()
	ball.radial_segments = 8
	ball.rings = 4
	var arrays := ball.get_mesh_arrays()
	var points: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var index: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
	for p in puffs.size():
		var center: Vector3 = puffs[p][0]
		var size: float = puffs[p][1]
		var turn := Basis(Vector3(0.6, 0.2, 0.7).normalized(), p * 1.7)
		var places: Array[Vector3] = []
		for v in points:
			var spot := turn * v * 2.0
			var rough := 0.88 + 0.24 * _roll(roundi(spot.x * 9) + roundi(spot.y * 9) * 31, roundi(spot.z * 9) + p * 7)
			places.append(center * Vector3(1, 2, 1) + spot * size * rough) # em raios (x, z) e meias alturas (y)
		for t in range(0, index.size(), 3):
			var corner: Array = [places[index[t]], places[index[t + 1]], places[index[t + 2]]]
			if (corner[1] - corner[0]).cross(corner[2] - corner[0]).length() < 0.0001 or _inside(corner, puffs, p):
				continue
			var face: Array = []
			var normals: Array = []
			var tones: Array = []
			for at: Vector3 in corner:
				face.append(_fit(at))
				normals.append(_out(at, center))
				tones.append(_depth(at))
			_tri(tool, face, normals, tones)
			var middle: Vector3 = (corner[0] + corner[1] + corner[2]) / 3.0
			for n in sprigs:
				_sprig(tool, middle.lerp(corner[n], 0.5), center, t * 5 + n + p * 977 + kind * 71)
	return tool.commit()


static func _fit(at: Vector3) -> Vector3:
	var side := Vector2(at.x, at.z).limit_length(1.05) # nunca além da copa que o motor conta (a que não entra em prédio), nem mais alta
	return Vector3(side.x * R, clampf(at.y, -1.1, 1.0) * H * 0.5, side.y * R)


## A normal: a do maço com a da copa inteira, para a luz correr macia sem apagar o volume.
static func _out(at: Vector3, center: Vector3) -> Vector3:
	return ((at - center * Vector3(1, 2, 1)).normalized() * 0.7 + at.normalized() * 0.3 + Vector3(0, 0.12, 0)).normalized()


static func _depth(at: Vector3) -> float:
	return clampf(0.40 + 0.34 * at.length() + 0.26 * at.y, 0.34, 1.05)


static func _inside(corner: Array, puffs: Array, but: int) -> bool:
	for p in puffs.size():
		if p == but:
			continue
		var hidden := true
		for at: Vector3 in corner:
			if at.distance_to(puffs[p][0] * Vector3(1, 2, 1)) > float(puffs[p][1]) * 0.86:
				hidden = false
				break
		if hidden:
			return true
	return false


static func _sprig(tool: SurfaceTool, at: Vector3, center: Vector3, salt: int) -> void:
	var normal := _out(at, center)
	var side := normal.cross(Vector3.UP if absf(normal.y) < 0.9 else Vector3.RIGHT).normalized().rotated(normal, _roll(salt, 1) * TAU)
	var long := 0.11 + 0.08 * _roll(salt, 2)
	var way := (normal * 0.5 + side * 0.8 + Vector3(0, -0.15, 0)).normalized()
	var across := way.cross(normal).normalized() * long * 0.30
	var foot := at - normal * 0.03
	var tip := at + way * long
	var mid := at + way * long * 0.42 + normal * 0.02
	var tone := _depth(at)
	var lit := tone * (1.05 + 0.25 * _roll(salt, 3))
	_tri(tool, [_fit(foot), _fit(mid + across), _fit(mid - across)], [normal, normal, normal], [tone * 0.7, lit, lit])
	_tri(tool, [_fit(mid - across), _fit(mid + across), _fit(tip)], [normal, normal, normal], [lit, lit, lit * 1.08])


## O tronco de perto: raiz que se abre no chão, fuste que afina e segue por dentro da copa, galhos que a sustentam. A malha é a do cilindro de
## longe (raio e altura) mais o que entra na copa.
static func trunk(boughs: bool) -> ArrayMesh:
	var key := "trunk%s" % boughs
	var ready: Variant = Shared.got("tree_%s" % key)
	if ready != null:
		return ready
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	var sides := 10
	var rings := [[-0.04, 1.9], [0.03, 1.38], [0.12, 1.08], [0.5, 0.92], [1.0, 0.72], [1.55, 0.34]] if boughs else [[-0.04, 1.7], [0.04, 1.28], [0.16, 1.05], [0.5, 0.92], [1.0, 0.74], [1.5, 0.3]]
	for r in rings.size() - 1:
		for i in sides:
			var face: Array = []
			for corner: Array in [[r, i], [r + 1, i], [r + 1, i + 1], [r, i + 1]]:
				face.append(_ring_point(rings[corner[0]], corner[1], sides))
			for k: int in [0, 2, 1, 0, 3, 2]:
				tool.set_uv(face[k][1])
				tool.set_normal(face[k][2])
				tool.set_color(_tone(face[k][3]))
				tool.add_vertex(face[k][0])
	for k in 6 if boughs else 0:
		var a := k * 2.4 + 0.4
		var from := Vector3(0, TRUNK_H * (0.80 + 0.09 * k), 0)
		_limb(tool, from, from + Vector3(cos(a) * TRUNK_R * 7.0, TRUNK_H * (0.34 + 0.05 * (k % 3)), sin(a) * TRUNK_R * 7.0), TRUNK_R * (0.36 - 0.03 * k))
	return Shared.keep("tree_%s" % key, tool.commit())


static func _ring_point(ring: Array, i: int, sides: int) -> Array:
	var a := TAU * i / sides
	var lobe: float = 1.0 + 0.16 * maxf(float(ring[1]) - 1.0, 0.0) * sin(a * 5.0) + 0.04 * sin(a * 2.0 + float(ring[0]) * 4.0) # a raiz abre em dedos
	var out := Vector3(cos(a), 0, sin(a))
	return [out * TRUNK_R * float(ring[1]) * lobe + Vector3(0, TRUNK_H * (float(ring[0]) - 0.5), 0), Vector2(float(i) / sides, 0), (out + Vector3(0, 0.12, 0)).normalized(), 1.0 if ring[0] > 0.0 else 0.6]


static func _limb(tool: SurfaceTool, from: Vector3, to: Vector3, thick: float) -> void:
	var along := (to - from).normalized()
	var side := along.cross(Vector3.UP).normalized() * thick
	var drop := Vector3(0, -TRUNK_H * 0.5, 0)
	for k in 4:
		var a := side.rotated(along, TAU * k / 4.0)
		var b := side.rotated(along, TAU * (k + 1) / 4.0)
		for corner: Array in [[from + b, b, 1.0], [from + a, a, 0.0], [to, along, 0.5]]:
			tool.set_uv(Vector2(corner[2], 0))
			tool.set_normal((corner[1] as Vector3).normalized())
			tool.set_color(_tone(0.8))
			tool.add_vertex(corner[0] + drop)
