extends RefCounted
## #1426: a forma de um veículo, feita das peças que o motor manda em dado (`shape`, docs/domain/vehicle-shapes.md): caixa, roda, cabine, cilindro, esfera. Aqui elas viram uma malha
## só por modelo, em metros, com a frente para +x e a origem no chão: a superfície 0 é a lataria (`vehicle.gdshader`: cor, desgaste e rodas girando por instância) e a 1, os vidros.

const FurnitureModels := preload("res://Scenes/render/furniture_models.gd")
const Body := preload("res://shaders/vehicle.gdshader")

const GLOSS := {"paint": 1.0, "metal": 0.8, "light": 1.0, "plastic": 0.25, "wood": 0.1, "rubber": 0.05, "fabric": 0.0}
const SEGMENTS := 16
const POST_M := 0.055 ## a grossura da coluna da cabine
const ROOF_M := 0.05

static var _models: Dictionary = {} ## as peças -> a malha (uma por modelo na sessão)
static var _paint: ShaderMaterial = null

var _tris: Array[PackedVector3Array] = [PackedVector3Array(), PackedVector3Array()] ## [lataria, vidro]
var _normals: Array[PackedVector3Array] = [PackedVector3Array(), PackedVector3Array()]
var _colors := PackedColorArray()
var _kinds := PackedVector2Array()
var _moves := PackedFloat32Array()
var _xf := Transform3D.IDENTITY
var _tint := Color.WHITE
var _kind := Vector2.ZERO
var _move := Color(0, 0, 0, 0)
var _glass := false


static func has_shape(data: Variant) -> bool:
	return data is Dictionary and data.get("shape") is Array and not (data.shape as Array).is_empty()


static func mesh_of(data: Dictionary) -> ArrayMesh:
	var key := "%s|%d" % [data.get("model", data.get("id", "")), hash(data.shape)]
	if not _models.has(key):
		_models[key] = new()._build(data)
	return _models[key]


## O que é deste veículo e não do modelo: a cor, o desgaste (0 a 1), os metros rodados e o amassado da batida (0 a 1, #1433).
static func dress(node: GeometryInstance3D, color: String, wear: float, dent := 0.0) -> void:
	node.set_instance_shader_parameter("paint", Color(color))
	node.set_instance_shader_parameter("wear", wear)
	node.set_instance_shader_parameter("dent", dent)


static func roll(node: GeometryInstance3D, meters: float) -> void:
	node.set_instance_shader_parameter("roll", meters)


func _build(data: Dictionary) -> ArrayMesh:
	var style: Dictionary = data.get("style") if data.get("style") is Dictionary else {}
	for part in data.shape:
		if part is Dictionary:
			for side in _sides(String(part.get("symmetry", "none"))):
				_part(part, side)
	var mesh := ArrayMesh.new()
	var solid := []
	solid.resize(Mesh.ARRAY_MAX)
	solid[Mesh.ARRAY_VERTEX] = _tris[0]
	solid[Mesh.ARRAY_NORMAL] = _normals[0]
	solid[Mesh.ARRAY_COLOR] = _colors
	solid[Mesh.ARRAY_TEX_UV] = _kinds
	solid[Mesh.ARRAY_CUSTOM0] = _moves
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, solid, [], {}, Mesh.ARRAY_CUSTOM_RGBA_FLOAT << Mesh.ARRAY_FORMAT_CUSTOM0_SHIFT)
	if _paint == null:
		_paint = ShaderMaterial.new()
		_paint.shader = Body
	mesh.surface_set_material(0, _paint)
	if not _tris[1].is_empty():
		var glass := []
		glass.resize(Mesh.ARRAY_MAX)
		glass[Mesh.ARRAY_VERTEX] = _tris[1]
		glass[Mesh.ARRAY_NORMAL] = _normals[1]
		mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, glass)
		mesh.surface_set_material(1, FurnitureModels._mat("glass", FurnitureModels._color(style, "glass", "34495c")))
	return mesh


static func _sides(symmetry: String) -> Array:
	match symmetry:
		"x": return [Vector3.ONE, Vector3(-1, 1, 1)]
		"z": return [Vector3.ONE, Vector3(1, 1, -1)]
		"xz": return [Vector3.ONE, Vector3(-1, 1, 1), Vector3(1, 1, -1), Vector3(-1, 1, -1)]
	return [Vector3.ONE]


static func _v3(raw: Variant) -> Vector3:
	return Vector3(float(raw[0]), float(raw[1]), float(raw[2])) if raw is Array and raw.size() >= 3 else Vector3.ZERO


func _part(part: Dictionary, side: Vector3) -> void:
	var size: Array = part.get("size", [])
	var at := _v3(part.get("offset"))
	var turn := _v3(part.get("rotation")) * (PI / 180.0)
	_xf = Transform3D(Basis.from_scale(side), Vector3.ZERO) * Transform3D(Basis.from_euler(turn), at)
	var material := String(part.get("material", "plastic"))
	_glass = material == "glass"
	_ink(part.get("color", "9aa5b1"), material)
	_move = Color(0, 0, 0, 0)
	var motion: Variant = part.get("motion")
	if motion is Dictionary:
		var pivot: Array = motion.get("pivot", [at.x, at.y])
		_move = Color(float(pivot[0]) * side.x, float(pivot[1]), float(motion.get("radPerM", 0.0)), deg_to_rad(float(motion.get("deg", 0.0))) if motion.get("kind") == "swing" else 0.0)
		_kind.y = deg_to_rad(float(motion.get("phaseDeg", 0.0)))
	match String(part.get("shape", "")):
		"box": _block(Vector3(size[0], size[1], size[2]), _v3(part.get("taper")))
		"cylinder": _drum(float(size[0]), float(size[1]), SEGMENTS if float(size[0]) > 0.15 else 10 if float(size[0]) > 0.04 else 6)
		"capsule", "sphere": _ball(float(size[0]), float(size[1]) if size.size() > 1 else 0.0)
		"wheel": _wheel(float(size[0]), float(size[1]), Color(String(part.get("accent", "b9bfc7"))), int(part.get("spokes", 0)), at * side)
		"cabin": _cabin(Vector3(size[0], size[1], size[2]), _v3(part.get("taper")), int(part.get("posts", 1)))


func _ink(color: String, material: String) -> void:
	_tint = Color.WHITE if material == "paint" else Color(color).srgb_to_linear()
	_tint.a = float(GLOSS.get(material, 0.25))
	_kind = Vector2(1.0 if material == "paint" else 2.0 if material == "light" else 0.0, 0.0)


## Um triângulo do plano `n` (referencial da peça), com a frente para onde `n` aponta.
func _tri(a: Vector3, b: Vector3, c: Vector3, n: Vector3) -> void:
	a = _xf * a
	b = _xf * b
	c = _xf * c
	n = (_xf.basis * n).normalized() # só gira e espelha
	if (b - a).cross(c - a).dot(n) > 0.0:
		var swap := b
		b = c
		c = swap
	var into := 1 if _glass else 0
	for v in [a, b, c]:
		_tris[into].append(v)
		_normals[into].append(n)
		if not _glass:
			_colors.append(_tint)
			_kinds.append(_kind)
			_moves.append_array([_move.r, _move.g, _move.b, _move.a])


## Um quadrilátero de um corpo convexo em volta de `center`.
func _quad(q: Array, center := Vector3.ZERO) -> void:
	var n: Vector3 = (q[2] - q[0]).cross(q[3] - q[1])
	if n.length_squared() < 1e-12:
		return
	if n.dot((q[0] + q[1] + q[2] + q[3]) * 0.25 - center) < 0.0:
		n = -n
	_tri(q[0], q[1], q[2], n)
	_tri(q[0], q[2], q[3], n)


## Os oito cantos: os quatro de baixo e os quatro de cima, estes recolhidos por `taper` [frente, trás, lados] (m).
static func _corners(size: Vector3, taper: Vector3) -> Array:
	var h := size * 0.5
	return [Vector3(h.x, -h.y, h.z), Vector3(h.x, -h.y, -h.z), Vector3(-h.x, -h.y, -h.z), Vector3(-h.x, -h.y, h.z),
		Vector3(h.x - taper.x, h.y, h.z - taper.z), Vector3(h.x - taper.x, h.y, -h.z + taper.z), Vector3(-h.x + taper.y, h.y, -h.z + taper.z), Vector3(-h.x + taper.y, h.y, h.z - taper.z)]


func _block(size: Vector3, taper: Vector3, center := Vector3.ZERO) -> void:
	var c := _corners(size, taper)
	for i in 8:
		c[i] += center
	_hull(c, center)


func _hull(c: Array, center: Vector3) -> void:
	_quad([c[4], c[5], c[6], c[7]], center)
	_quad([c[0], c[1], c[2], c[3]], center)
	for i in 4:
		var k := (i + 1) % 4
		_quad([c[i], c[k], c[k + 4], c[i + 4]], center)


## A coluna de `from` a `to`, quadrada.
func _beam(from: Vector3, to: Vector3, thick: float) -> void:
	var h := thick * 0.5
	var c := []
	for end in [from, to]:
		for s in [Vector2(h, h), Vector2(h, -h), Vector2(-h, -h), Vector2(-h, h)]:
			c.append(end + Vector3(s.x, 0.0, s.y))
	_hull(c, (from + to) * 0.5)


func _drum(radius: float, height: float, segments: int) -> void:
	for i in segments:
		var a := Vector3(cos(TAU * i / segments), 0, sin(TAU * i / segments))
		var b := Vector3(cos(TAU * (i + 1) / segments), 0, sin(TAU * (i + 1) / segments))
		var up := Vector3(0, height * 0.5, 0)
		_quad([a * radius - up, b * radius - up, b * radius + up, a * radius + up])
		_tri(up, a * radius + up, b * radius + up, Vector3.UP)
		_tri(-up, a * radius - up, b * radius - up, Vector3.DOWN)


func _ball(radius: float, height: float) -> void:
	var stretch := Vector3(0, maxf(height * 0.5 - radius, 0.0), 0)
	var ring := func(j: int, i: int) -> Vector3:
		var lat := -PI / 2.0 + PI * j / 6.0
		return Vector3(cos(lat) * cos(TAU * i / 10.0), sin(lat), cos(lat) * sin(TAU * i / 10.0)) * radius + (stretch if j > 3 else -stretch if j < 3 else Vector3.ZERO)
	for j in 6:
		for i in 10:
			_quad([ring.call(j, i), ring.call(j, i + 1), ring.call(j + 1, i + 1), ring.call(j + 1, i)])


## A roda, com o eixo em z: cheia (pneu, aro e calota) ou de raios. Gira com o que o veículo anda.
func _wheel(radius: float, width: float, accent: Color, spokes: int, at: Vector3) -> void:
	_move = Color(at.x, at.y, 1.0 / radius, 0.0)
	var tire := _tint
	var kind := _kind
	var rim := accent.srgb_to_linear()
	rim.a = 0.7
	var inner := radius * (0.62 if spokes == 0 else 0.88)
	var face := Vector3(0, 0, width * 0.5)
	for i in SEGMENTS:
		var a := Vector3(cos(TAU * i / SEGMENTS), sin(TAU * i / SEGMENTS), 0)
		var b := Vector3(cos(TAU * (i + 1) / SEGMENTS), sin(TAU * (i + 1) / SEGMENTS), 0)
		_tint = tire
		_quad([a * radius - face, b * radius - face, b * radius + face, a * radius + face])
		for s in [-1.0, 1.0]:
			_tri(a * radius + face * s, b * radius + face * s, b * inner + face * s, Vector3(0, 0, s))
			_tri(a * radius + face * s, b * inner + face * s, a * inner + face * s, Vector3(0, 0, s))
		if spokes == 0:
			_tint = rim if i % 4 != 3 else Color(rim.r * 0.25, rim.g * 0.25, rim.b * 0.25, 0.3) # o aro vazado: vê-se que gira
			for s in [-1.0, 1.0]:
				_tri(Vector3(0, 0, width * 0.42 * s), a * inner + face * s, b * inner + face * s, Vector3(0, 0, s))
		else:
			_quad([a * inner - face, b * inner - face, b * inner + face, a * inner + face], (a + b) * radius) # por dentro do aro
	_tint = rim
	for i in spokes:
		var out := Vector3(cos(TAU * i / spokes), sin(TAU * i / spokes), 0)
		_beam_flat(out * radius * 0.06, out * inner, maxf(width * 0.22, 0.007))
	if spokes > 0:
		var hold := _xf
		_xf = _xf * Transform3D(Basis.from_euler(Vector3(PI / 2.0, 0, 0)), Vector3.ZERO)
		_drum(radius * 0.13, width * 1.3, 8)
		_xf = hold
	_tint = tire
	_kind = kind


func _beam_flat(from: Vector3, to: Vector3, thick: float) -> void:
	var across := Vector3(0, 0, 1).cross(to - from).normalized() * thick * 0.5
	var deep := Vector3(0, 0, thick * 0.5)
	var c := []
	for end in [from, to]:
		c.append_array([end + across + deep, end + across - deep, end - across - deep, end - across + deep])
	_hull(c, (from + to) * 0.5)


## A cabine: vidros em volta, colunas nos cantos e `posts` a mais de cada lado, peitoril e teto na cor da pintura.
func _cabin(size: Vector3, taper: Vector3, posts: int) -> void:
	var c := _corners(size - Vector3(0, ROOF_M, 0), taper)
	for i in 8:
		c[i].y -= ROOF_M * 0.5
	_glass = true
	for i in 4:
		var k := (i + 1) % 4
		_quad([c[i], c[k], c[k + 4], c[i + 4]])
	_glass = false
	for i in 4:
		_beam(c[i], c[i + 4], POST_M)
	for n in posts:
		var f := float(n + 1) / float(posts + 1)
		_beam(c[0].lerp(c[3], f), c[4].lerp(c[7], f), POST_M)
		_beam(c[1].lerp(c[2], f), c[5].lerp(c[6], f), POST_M)
	var top := Vector3(size.x - taper.x - taper.y + POST_M, ROOF_M, size.z - taper.z * 2.0 + POST_M)
	_block(top, Vector3(0.03, 0.03, 0.03), Vector3((taper.y - taper.x) * 0.5, (size.y - ROOF_M) * 0.5, 0))
