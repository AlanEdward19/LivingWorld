extends RefCounted
## #1371: as peças com que se desenham os lugares do mundo escondido (`arcane_castle.gd`, `arcane_places.gd`, `arcane_wilds.gd`): sólidos simples, com a cor e o tipo
## do material no vértice, e duas malhas no fim: a pintada e a que brilha. Nada é um desenho pronto: quem sorteia é a semente de cada lugar.

const Forms := preload("res://Scenes/render/house_forms.gd")
const Solid := preload("res://Scenes/render/solid_material.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")
const PLASTER_CODE := Detail.PLASTER
const TILE_CODE := Detail.TILES
const STONE_CODE := Detail.STONE
const WOOD_CODE := Detail.PLANKS
const GRASS_CODE := Detail.GRASS

var body_v := PackedVector3Array()
var body_n := PackedVector3Array()
var body_c := PackedColorArray()
var glow_v := PackedVector3Array()
var glow_n := PackedVector3Array()
var glow_c := PackedColorArray()
var rng := RandomNumberGenerator.new()
var paint: Array


func _meshes() -> Dictionary:
	return {"body": _mesh(body_v, body_n, body_c), "glow": _mesh(glow_v, glow_n, glow_c)}


static func _mesh(v: PackedVector3Array, n: PackedVector3Array, c: PackedColorArray) -> ArrayMesh:
	var mesh := ArrayMesh.new()
	if v.is_empty():
		return mesh
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = v
	arrays[Mesh.ARRAY_NORMAL] = n
	arrays[Mesh.ARRAY_COLOR] = c
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return mesh


# --- peças ------------------------------------------------------------------------------------------------------------------------------

static func kind(color: Color, code: int) -> Color:
	return Color(color, Solid.code(code))


func tri(a: Vector3, b: Vector3, c: Vector3, out: Vector3, color: Color, glow := false) -> void:
	var v := glow_v if glow else body_v
	var before := v.size()
	Forms._tri(v, glow_n if glow else body_n, a, b, c, out)
	for _i in v.size() - before:
		(glow_c if glow else body_c).append(color)


func quad(a: Vector3, b: Vector3, c: Vector3, d: Vector3, out: Vector3, color: Color, glow := false) -> void:
	tri(a, b, c, out, color, glow)
	tri(a, c, d, out, color, glow)


func box(xf: Transform3D, size: Vector3, color: Color, glow := false) -> void:
	var h := size / 2.0
	for axis in 3:
		for side: float in [-1.0, 1.0]:
			var out := Vector3.ZERO
			out[axis] = side
			var u := Vector3.ZERO
			u[(axis + 1) % 3] = 1.0
			var w := Vector3.ZERO
			w[(axis + 2) % 3] = 1.0
			var at := out * h
			var pu := u * h
			var pw := w * h
			quad(xf * (at - pu - pw), xf * (at + pu - pw), xf * (at + pu + pw), xf * (at - pu + pw), xf.basis * out, color, glow)


## O sólido de revolução: `profile` = (raio, altura) de baixo para cima; `sides` 4 = quadrado. As cores valem por trecho.
func lathe(xf: Transform3D, profile: Array, colors: Array, sides := 14, turn := 0.0, glow := false) -> void:
	for i in profile.size() - 1:
		var p: Vector2 = profile[i]
		var q: Vector2 = profile[i + 1]
		var color: Color = colors[mini(i, colors.size() - 1)]
		var slope := Vector2(q.y - p.y, p.x - q.x) # para fora, no corte
		for k in sides:
			var a := TAU * k / sides + turn
			var b := TAU * (k + 1) / sides + turn
			var ca := Vector3(cos(a), 0, sin(a))
			var cb := Vector3(cos(b), 0, sin(b))
			var mid := (ca + cb).normalized()
			var out := xf.basis * (mid * slope.x + Vector3.UP * slope.y)
			var low_a := xf * (ca * p.x + Vector3.UP * p.y)
			var low_b := xf * (cb * p.x + Vector3.UP * p.y)
			var top_a := xf * (ca * q.x + Vector3.UP * q.y)
			var top_b := xf * (cb * q.x + Vector3.UP * q.y)
			if p.x > 0.001:
				tri(low_a, low_b, top_b, out, color, glow)
			if q.x > 0.001:
				tri(low_a, top_b, top_a, out, color, glow)


## A roda de vento: aro e pás de pano, de frente para +Z.
func wheel(xf: Transform3D, radius: float, blades: int, cloth: Color, metal: Color) -> void:
	box(xf * Transform3D(Basis(), Vector3(0, 0, -0.7)), Vector3(0.35, 0.35, 1.6), metal)
	for k in blades:
		var spin := xf * Transform3D(Basis(Vector3.BACK, TAU * k / blades), Vector3.ZERO)
		box(spin * Transform3D(Basis(), Vector3(0, radius / 2, 0)), Vector3(0.12, radius, 0.12), metal)
		var a := spin * Vector3(0.08, radius * 0.22, 0)
		var b := spin * Vector3(radius * 0.36, radius * 0.72, 0.35)
		var c := spin * Vector3(0.08, radius * 0.97, 0)
		tri(a, b, c, xf.basis.z, cloth if k % 2 == 0 else cloth.lightened(0.35))
		tri(a, b, c, -xf.basis.z, cloth.darkened(0.12))


func lantern(at: Vector3, size: float, color: Color) -> void:
	lathe(Transform3D(Basis(), at), [Vector2(0, -0.5) * size, Vector2(0.3, -0.3) * size, Vector2(0.4, 0) * size, Vector2(0.3, 0.3) * size, Vector2(0, 0.42) * size], [color], 8, 0.0, true)
	lathe(Transform3D(Basis(), at), [Vector2(0.2, 0.36) * size, Vector2(0.05, 0.6) * size], [paint[5]], 6)


## O que a loja vende, em miniatura (0 varinhas, 1 vassouras, 2 poções, 3 livros, 4 moedas, 5 lanternas, 6 bichos em gaiola, 7 doces).
func _goods(xf: Transform3D, w: float, trade: int) -> void:
	var count := maxi(3, int(w / 0.42))
	for i in count:
		_thing(xf * Transform3D(Basis(), Vector3(-w / 2 + w * (i + 0.5) / count, 0, 0)), trade % 8, 0.42, i)


func _sign(xf: Transform3D, trade: int) -> void:
	box(xf * Transform3D(Basis(), Vector3(0, 0.75, 0.2)), Vector3(0.08, 0.08, 1.7), Color("4a3c30"))
	box(xf * Transform3D(Basis(), Vector3(0, 0.55, 0.6)), Vector3(0.04, 0.4, 0.04), paint[5])
	_thing(xf * Transform3D(Basis(Vector3.UP, PI / 2), Vector3(0, -0.75, 0.6)), trade % 8, 1.15, trade)


## Um objeto do ofício, com `s` metros de altura, apoiado em y = 0.
func _thing(xf: Transform3D, trade: int, s: float, i: int) -> void:
	var metal := kind(paint[5], PLASTER_CODE)
	var wood := kind([Color("8a5a34"), Color("5d3c28"), Color("b07a45")][i % 3], WOOD_CODE)
	var tone: Color = [Color("d8573c"), Color("3f8f83"), Color("7a4fa0"), Color("e0a13c"), Color("2f6a9a")][i % 5]
	match trade:
		0:
			for k in 3:
				lathe(xf * Transform3D(Basis(Vector3.BACK, (k - 1) * 0.35), Vector3(0, 0, k * 0.02)), [Vector2(0.05, 0) * s, Vector2(0.06, 0.22) * s, Vector2(0.03, 0.26) * s, Vector2(0.015, 1.0) * s], [metal, metal, wood], 6)
		1:
			lathe(xf, [Vector2(0.0, 0) * s, Vector2(0.17, 0.03) * s, Vector2(0.1, 0.34) * s, Vector2(0.03, 0.4) * s, Vector2(0.025, 1.1) * s], [wood, kind(Color("d2a55a"), GRASS_CODE), metal, wood], 7)
		2:
			lathe(xf, [Vector2(0.1, 0) * s, Vector2(0.3, 0.16) * s, Vector2(0.3, 0.38) * s, Vector2(0.09, 0.62) * s], [tone.lightened(0.2)], 9, 0.0, true)
			lathe(xf, [Vector2(0.09, 0.62) * s, Vector2(0.09, 0.8) * s, Vector2(0.13, 0.82) * s, Vector2(0, 0.95) * s], [Color("e8e2d2"), wood, wood], 8)
		3:
			for k in 3:
				box(xf * Transform3D(Basis(Vector3.UP, (k + i) * 0.25), Vector3(0, (0.12 + k * 0.23) * s, 0)), Vector3(0.75, 0.2, 0.55) * s, [tone, paint[4], paint[6]][k])
		4:
			lathe(xf * Transform3D(Basis(Vector3.RIGHT, PI / 2), Vector3(0, 0.42 * s, 0)), [Vector2(0, -0.05) * s, Vector2(0.4, -0.05) * s, Vector2(0.4, 0.05) * s, Vector2(0.28, 0.05) * s, Vector2(0.28, 0.02) * s, Vector2(0, 0.02) * s], [metal], 14)
		5:
			lantern(xf * Vector3(0, 0.45 * s, 0), s, [Color("ffd27a"), Color("9fe0cf"), Color("f0a8c8")][i % 3])
		6:
			for k in 8:
				var a := TAU * k / 8
				box(xf * Transform3D(Basis(), Vector3(cos(a) * 0.3, 0.38, sin(a) * 0.3) * s), Vector3(0.02, 0.62, 0.02) * s, metal)
			lathe(xf, [Vector2(0.33, 0) * s, Vector2(0.33, 0.07) * s, Vector2(0, 0.08) * s], [metal], 10)
			lathe(xf, [Vector2(0.33, 0.68) * s, Vector2(0.2, 0.9) * s, Vector2(0, 1.0) * s], [metal], 10)
			lathe(xf, [Vector2(0, 0.1) * s, Vector2(0.15, 0.22) * s, Vector2(0.11, 0.42) * s, Vector2(0, 0.52) * s], [tone], 7)
		_:
			lathe(xf, [Vector2(0.2, 0) * s, Vector2(0.28, 0.3) * s, Vector2(0.3, 0.3) * s, Vector2(0.24, 0.55) * s, Vector2(0.08, 0.72) * s, Vector2(0, 0.8) * s], [kind(Color("c98f4a"), WOOD_CODE), tone.lightened(0.5), tone.lightened(0.45), tone.lightened(0.6), tone], 9)
