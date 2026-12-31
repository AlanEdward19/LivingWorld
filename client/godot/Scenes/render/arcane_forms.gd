extends RefCounted
## #1371: a receita do castelo-escola e da rua escondida. Nada é um desenho pronto: a semente sorteia a planta, as cores, as torres, os telhados e
## o que as liga, então nenhum castelo é igual a outro, e a mesma semente dá sempre o mesmo. Estilo nosso: parede caiada com barra de azulejo,
## telhado de cobre ou vidrado, torre que alarga no alto para pegar vento, roda de vento, ponte em arco e jardim em degraus.
## `castle(seed)` e `street(seed)` devolvem {body, glow}: duas malhas (a pintada, com a cor e o tipo no vértice, e a que brilha), em metros.

const Forms := preload("res://Scenes/render/house_forms.gd")
const Solid := preload("res://Scenes/render/solid_material.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")

## Cada paleta: parede, segunda parede, telhado, segundo telhado, azulejo, metal, tecido.
const PALETTES: Array[Array] = [
	[Color("efe3cd"), Color("e3b48f"), Color("3f8f83"), Color("2f5f9e"), Color("2c5fa8"), Color("d9a441"), Color("d8573c")],
	[Color("f1ddc4"), Color("d98f73"), Color("2f6a9a"), Color("4aa08c"), Color("1f7f7a"), Color("e0b04c"), Color("8c3f6f")],
	[Color("e6e2d2"), Color("b9c9b0"), Color("b4553a"), Color("3f7f78"), Color("3a6fb0"), Color("c98f35"), Color("3f5fa0")],
	[Color("f3e6da"), Color("c9a4b8"), Color("6a4f93"), Color("3e8a92"), Color("7a4fa0"), Color("e2b75a"), Color("e08a3c")],
	[Color("eadfc0"), Color("d7b35c"), Color("4d7a4f"), Color("a8593b"), Color("2f7d6a"), Color("d2a03c"), Color("2f5f9e")],
]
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


static func castle(seed_value: int) -> Dictionary:
	var made := new()
	made._start(seed_value)
	made._castle()
	return made._meshes()


static func street(seed_value: int, length := 62.0) -> Dictionary:
	var made := new()
	made._start(seed_value)
	made._street(length)
	return made._meshes()


func _start(seed_value: int) -> void:
	rng.seed = seed_value * 7919 + 1371
	paint = PALETTES[rng.randi() % PALETTES.size()]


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


## A janela em arco: vidro que brilha com moldura; `xf` = o meio do peitoril, a frente em +Z.
func window(xf: Transform3D, w: float, h: float, frame: Color, glass := Color("ffcf7a")) -> void:
	var points := _arch(w, h)
	var rim := _arch(w + 0.28, h + 0.16)
	var middle := Vector3(0, h * 0.5, 0.05)
	for i in points.size() - 1:
		tri(xf * (middle), xf * Vector3(points[i].x, points[i].y, 0.05), xf * Vector3(points[i + 1].x, points[i + 1].y, 0.05), xf.basis.z, glass, true)
		var a := Vector3(points[i].x, points[i].y, 0.13)
		var b := Vector3(points[i + 1].x, points[i + 1].y, 0.13)
		var c := Vector3(rim[i + 1].x, rim[i + 1].y - 0.02, 0.13)
		var d := Vector3(rim[i].x, rim[i].y - 0.02, 0.13)
		quad(xf * a, xf * b, xf * c, xf * d, xf.basis.z, frame)
		var out := xf.basis * Vector3(rim[i].x + rim[i + 1].x, rim[i].y + rim[i + 1].y - h, 0)
		quad(xf * d, xf * c, xf * Vector3(c.x, c.y, -0.05), xf * Vector3(d.x, d.y, -0.05), out, frame)
	box(xf * Transform3D(Basis(), Vector3(0, -0.07, 0.12)), Vector3(w + 0.5, 0.14, 0.3), frame)
	box(xf * Transform3D(Basis(), Vector3(0, h * 0.5, 0.07)), Vector3(0.07, h, 0.05), frame)
	box(xf * Transform3D(Basis(), Vector3(0, h * 0.55, 0.07)), Vector3(w, 0.07, 0.05), frame)


static func _arch(w: float, h: float) -> PackedVector2Array:
	var out := PackedVector2Array([Vector2(-w / 2, 0)])
	var spring := maxf(h - w / 2, h * 0.3)
	for i in 9:
		var a := PI - PI * i / 8.0
		out.append(Vector2(cos(a) * w / 2, spring + sin(a) * (h - spring)))
	out.append(Vector2(w / 2, 0))
	out.append(Vector2(-w / 2, 0))
	return out


## A parede em arco entre dois pontos do chão (ponte, aqueduto, portal): vão livre embaixo, passeio em cima.
func bridge(from: Vector3, to: Vector3, wide: float, thick: float, wall: Color, trim: Color, roofed: Color) -> void:
	var span := Vector2(to.x - from.x, to.z - from.z).length()
	if span < 0.5:
		return
	var along := (to - from) / 1.0
	var side := Vector3(-along.z, 0, along.x).normalized() * wide / 2
	const STEPS := 12
	for i in STEPS:
		var s := float(i) / STEPS
		var t := float(i + 1) / STEPS
		var pa := from + along * s + Vector3.UP * sin(PI * s) * span * 0.06
		var pb := from + along * t + Vector3.UP * sin(PI * t) * span * 0.06
		var da := thick + span * 0.22 * pow(absf(s * 2.0 - 1.0), 2.2) # engrossa junto às torres: arco
		var db := thick + span * 0.22 * pow(absf(t * 2.0 - 1.0), 2.2)
		for sign: float in [-1.0, 1.0]:
			var o := side * sign
			quad(pa + o, pb + o, pb + o - Vector3.UP * db, pa + o - Vector3.UP * da, o, wall)
			quad(pa + o, pb + o, pb + o + Vector3.UP * 0.9, pa + o + Vector3.UP * 0.9, o, trim)
			quad(pa + o * 0.86, pb + o * 0.86, pb + o * 0.86 + Vector3.UP * 0.9, pa + o * 0.86 + Vector3.UP * 0.9, -o, trim)
			quad(pa + o * 0.86 + Vector3.UP * 0.9, pb + o * 0.86 + Vector3.UP * 0.9, pb + o + Vector3.UP * 0.9, pa + o + Vector3.UP * 0.9, Vector3.UP, trim)
		quad(pa - side, pb - side, pb + side, pa + side, Vector3.UP, wall)
		quad(pa - side - Vector3.UP * da, pb - side - Vector3.UP * db, pb + side - Vector3.UP * db, pa + side - Vector3.UP * da, Vector3.DOWN, wall.darkened(0.15))
		if roofed.a > 0.0 and i % 3 == 0 and i > 0:
			for sign: float in [-1.0, 1.0]:
				box(Transform3D(Basis(), pa + side * sign * 0.93 + Vector3.UP * 1.9), Vector3(0.22, 2.0, 0.22), trim)
	if roofed.a > 0.0:
		for i in STEPS:
			var s := float(i) / STEPS
			var t := float(i + 1) / STEPS
			var pa := from + along * s + Vector3.UP * (sin(PI * s) * span * 0.06 + 2.9)
			var pb := from + along * t + Vector3.UP * (sin(PI * t) * span * 0.06 + 2.9)
			for sign: float in [-1.0, 1.0]:
				quad(pa + side * sign * 1.25, pb + side * sign * 1.25, pb + Vector3.UP * 1.0, pa + Vector3.UP * 1.0, side * sign + Vector3.UP, roofed)
				quad(pa + side * sign * 1.25, pb + side * sign * 1.25, pb + Vector3.UP * 0.8, pa + Vector3.UP * 0.8, Vector3.DOWN, roofed.darkened(0.3))


## O telhado de abóbada (meio cilindro facetado) de um salão ao longo de X.
func vault(xf: Transform3D, long: float, wide: float, high: float, color: Color, rib: Color, end_wall: Color) -> void:
	const N := 10
	for i in N:
		var a := PI * i / N
		var b := PI * (i + 1) / N
		var p := Vector3(0, sin(a) * high, cos(a) * wide / 2)
		var q := Vector3(0, sin(b) * high, cos(b) * wide / 2)
		var out := xf.basis * Vector3(0, sin((a + b) / 2), cos((a + b) / 2))
		var e := Vector3(long / 2, 0, 0)
		quad(xf * (p - e), xf * (p + e), xf * (q + e), xf * (q - e), out, color)
		for sign: float in [-1.0, 1.0]:
			tri(xf * (Vector3(sign * long / 2 * 0.985, 0, 0)), xf * (Vector3(sign * long / 2 * 0.985, p.y, p.z)), xf * (Vector3(sign * long / 2 * 0.985, q.y, q.z)), xf.basis.x * sign, end_wall)
	var ribs := maxi(2, int(long / 5.0))
	for k in ribs + 1:
		var x := -long / 2 + long * k / ribs
		for i in N:
			var a := PI * i / N
			var b := PI * (i + 1) / N
			var p := Vector3(x, sin(a) * high, cos(a) * wide / 2)
			var q := Vector3(x, sin(b) * high, cos(b) * wide / 2)
			var lift := 1.0 + 0.5 / wide * 2.0
			var out := xf.basis * Vector3(0, sin((a + b) / 2), cos((a + b) / 2))
			for sign: float in [-0.25, 0.25]:
				quad(xf * (p + Vector3(sign, 0, 0)), xf * (q + Vector3(sign, 0, 0)), xf * Vector3(x + sign, q.y * lift, q.z * lift), xf * Vector3(x + sign, p.y * lift, p.z * lift), xf.basis.x * sign, rib)
			quad(xf * Vector3(x - 0.25, p.y * lift, p.z * lift), xf * Vector3(x + 0.25, p.y * lift, p.z * lift), xf * Vector3(x + 0.25, q.y * lift, q.z * lift), xf * Vector3(x - 0.25, q.y * lift, q.z * lift), out, rib)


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


func tree(at: Vector3, size: float, leaf: Color) -> void:
	var xf := Transform3D(Basis(Vector3.UP, rng.randf() * TAU), at)
	lathe(xf, [Vector2(0.16, 0) * size, Vector2(0.1, 1.2) * size], [kind(Color("6b4d36"), WOOD_CODE)], 6)
	for k in 3:
		var off := Vector3(rng.randf_range(-0.5, 0.5), 1.4 + k * 0.45, rng.randf_range(-0.5, 0.5)) * size
		var r := (1.0 - k * 0.2) * size
		lathe(xf * Transform3D(Basis(), off), [Vector2(0, -r * 0.6), Vector2(r * 0.8, -r * 0.3), Vector2(r, r * 0.15), Vector2(r * 0.6, r * 0.6), Vector2(0, r * 0.8)], [kind(leaf.darkened(0.14), GRASS_CODE), kind(leaf, GRASS_CODE), kind(leaf.lightened(0.08), GRASS_CODE)], 8)


func lantern(at: Vector3, size: float, color: Color) -> void:
	lathe(Transform3D(Basis(), at), [Vector2(0, -0.5) * size, Vector2(0.3, -0.3) * size, Vector2(0.4, 0) * size, Vector2(0.3, 0.3) * size, Vector2(0, 0.42) * size], [color], 8, 0.0, true)
	lathe(Transform3D(Basis(), at), [Vector2(0.2, 0.36) * size, Vector2(0.05, 0.6) * size], [paint[5]], 6)


## Os telhados: sino, gomo (cebola baixa), tenda (côncava), flor (aba virada) e tambor de vidro.
func cap(xf: Transform3D, r: float, style: int, color: Color, metal: Color, sides: int, turn: float) -> float:
	var top := 0.0
	var dark := kind(color.darkened(0.12), TILE_CODE)
	var main := kind(color, TILE_CODE)
	var light := kind(color.lightened(0.1), TILE_CODE)
	match style:
		0:
			top = r * 1.7
			lathe(xf, [Vector2(r * 1.32, -0.25), Vector2(r * 1.05, r * 0.2), Vector2(r * 0.86, r * 0.75), Vector2(r * 0.5, r * 1.25), Vector2(r * 0.14, r * 1.5), Vector2(0, top)], [dark, main, light, main, light], sides, turn)
		1:
			top = r * 1.75
			lathe(xf, [Vector2(r * 0.95, 0), Vector2(r * 1.24, r * 0.35), Vector2(r * 1.2, r * 0.75), Vector2(r * 0.75, r * 1.15), Vector2(r * 0.2, r * 1.4), Vector2(0, top)], [main, light, main, light, dark], sides, turn)
		2:
			top = r * 2.3
			lathe(xf, [Vector2(r * 1.45, -0.3), Vector2(r * 0.85, r * 0.45), Vector2(r * 0.45, r * 1.15), Vector2(r * 0.18, r * 1.8), Vector2(0, top)], [main, light, main, light], sides, turn)
		3:
			top = r * 1.5
			lathe(xf, [Vector2(r * 1.6, r * 0.25), Vector2(r * 1.12, 0), Vector2(r * 0.8, r * 0.5), Vector2(r * 0.95, r * 0.7), Vector2(r * 0.55, r * 0.85), Vector2(r * 0.4, r * 1.2), Vector2(0, top)], [light, main, dark, light, main, light], sides, turn)
			lathe(xf, [Vector2(r * 0.9, -0.1), Vector2(r * 1.6, r * 0.25)], [dark], sides, turn)
		_:
			top = r * 1.35
			lathe(xf, [Vector2(r * 1.02, 0), Vector2(r * 0.98, r * 0.35), Vector2(r * 0.75, r * 0.8), Vector2(r * 0.3, r * 1.1), Vector2(0, r * 1.15)], [Color("bfe8d8"), Color("a5dccb"), Color("cdeee0")], sides, turn, true)
			for k in sides:
				var a := TAU * k / sides + turn
				for j in 3:
					var ps := [Vector2(1.04, 0), Vector2(1.0, 0.36), Vector2(0.77, 0.82), Vector2(0.3, 1.14)]
					var p: Vector2 = ps[j] * r
					var q: Vector2 = ps[j + 1] * r
					var c := Vector3(cos(a), 0, sin(a))
					var s := Vector3(-sin(a), 0, cos(a)) * 0.07
					quad(xf * (c * p.x + Vector3.UP * p.y - s), xf * (c * p.x + Vector3.UP * p.y + s), xf * (c * q.x + Vector3.UP * q.y + s), xf * (c * q.x + Vector3.UP * q.y - s), xf.basis * (c + Vector3.UP * 0.5), metal)
	# o remate: haste, bola e andorinha de metal
	var pole := top + r * 0.55
	lathe(xf, [Vector2(0.09, top - 0.4), Vector2(0.06, pole)], [metal], 5)
	lathe(xf * Transform3D(Basis(), Vector3(0, top + 0.2, 0)), [Vector2(0, -0.25), Vector2(0.28, 0), Vector2(0, 0.25)], [metal], 8)
	var bird := xf * Transform3D(Basis(Vector3.UP, rng.randf() * TAU), Vector3(0, pole, 0))
	for sign: float in [-1.0, 1.0]:
		for face: Vector3 in [Vector3.UP, Vector3.DOWN]:
			tri(bird * Vector3(0, 0, 0.35), bird * Vector3(sign * 0.95, 0.4, -0.35), bird * Vector3(0, 0, -0.2), bird.basis * face, metal)
			tri(bird * Vector3(0, 0, -0.1), bird * Vector3(sign * 0.3, 0, -0.9), bird * Vector3(0, 0, -0.45), bird.basis * face, metal)
	return pole


# --- torre ------------------------------------------------------------------------------------------------------------------------------

## Uma torre em `at` (o chão dela): fuste, barra de azulejo, janelas em caracol, o alto que alarga e um remate. Devolve a altura da galeria.
func tower(at: Vector3, r: float, high: float, wall: Color, roof: Color, style: int, square := false) -> float:
	var sides: int = 4 if square else [10, 12, 16][rng.randi() % 3]
	var turn := PI / 4 if square else 0.0
	var xf := Transform3D(Basis(Vector3.UP, rng.randf_range(-0.12, 0.12) if square else 0.0), at)
	var k := 1.3 if square else 1.0 # o quadrado é medido pela quina
	var w := kind(wall, PLASTER_CODE)
	var stone := kind(Color("a99b86"), STONE_CODE)
	var tile := kind(paint[4], TILE_CODE)
	var trim := kind(wall.lightened(0.25), PLASTER_CODE)
	var flare := rng.randf_range(1.2, 1.5)
	var neck := high * rng.randf_range(0.66, 0.78)
	lathe(xf, [Vector2(r * 1.22, -7.0) * Vector2(k, 1), Vector2(r * 1.16, high * 0.08) * Vector2(k, 1), Vector2(r * 1.0, high * 0.11) * Vector2(k, 1), Vector2(r * 0.94, neck * 0.55) * Vector2(k, 1),
		Vector2(r * 0.94, neck * 0.55 + 0.9) * Vector2(k, 1), Vector2(r * 0.88, neck) * Vector2(k, 1), Vector2(r * flare, neck + r * 0.9) * Vector2(k, 1), Vector2(r * flare, high) * Vector2(k, 1)],
		[stone, stone, w, tile, w, trim, w], sides, turn)
	lathe(xf, [Vector2(r * flare * k * 1.08, neck + r * 0.9 - 0.15), Vector2(r * flare * k * 1.08, neck + r * 0.9 + 0.35), Vector2(r * flare * k, neck + r * 0.9 + 0.36)], [tile, trim], sides, turn)
	lathe(xf, [Vector2(r * flare * k, high - 0.5), Vector2(r * flare * k * 1.1, high - 0.3), Vector2(r * flare * k * 1.1, high), Vector2(0, high + 0.01)], [trim, trim, trim], sides, turn)
	# janelas: sobem em caracol no fuste, e a galeria acesa em volta do alto
	var face := (r * 0.92 if square else r * 0.9 * cos(PI / sides))
	var floors := maxi(2, int(neck / 4.2))
	for i in range(1, floors):
		var y := neck * i / floors
		var a: float = (i % 4) * PI / 2 if square else TAU * (floorf(i * 1.7) + 0.5) / sides
		var out := Vector3(sin(a), 0, cos(a)) if square else Vector3(cos(a), 0, sin(a))
		if absf(y - neck * 0.55) > 1.4 and y > high * 0.13:
			window(xf * Transform3D(Basis.looking_at(-out, Vector3.UP), out * (lerpf(1.0, 0.9, y / neck) * r * (1.0 if square else cos(PI / sides)) + 0.02) + Vector3.UP * y), minf(r * 0.42, 1.3), minf(r * 0.9, 2.4), trim)
	var gallery: int = 4 if square else sides
	var room := high - neck - r * 0.9 - 1.0
	if room > 1.2:
		for i in gallery:
			var a: float = i * PI / 2 if square else TAU * (i + 0.5) / sides
			var out := Vector3(sin(a), 0, cos(a)) if square else Vector3(cos(a), 0, sin(a))
			for off: float in ([-0.45, 0.45] if square else [0.0]):
				var base := out * (r * flare * k * cos(PI / (4 if square else sides)) + 0.02) + Vector3(out.z, 0, -out.x) * off * r
				window(xf * Transform3D(Basis.looking_at(-out, Vector3.UP), base + Vector3.UP * (neck + r * 0.9 + 0.55)), r * flare * (0.36 if square else 1.15 * sin(PI / sides)), minf(room, r * 1.1), trim)
	cap(xf * Transform3D(Basis(), Vector3(0, high, 0)), r * flare * (1.24 if square else 1.0), style, roof, paint[5], sides, turn)
	if face > 0.0 and rng.randf() < 0.4: # a roda de vento na barriga da torre
		var a := rng.randf_range(0.2, 0.9) * PI
		var out := Vector3(cos(a), 0, sin(a))
		wheel(xf * Transform3D(Basis.looking_at(-out, Vector3.UP), out * (r * flare * k + 1.2) + Vector3.UP * (neck + r * 1.1)), r * rng.randf_range(1.3, 1.8), rng.randi_range(6, 9), paint[6], paint[5])
	return neck


# --- castelo ----------------------------------------------------------------------------------------------------------------------------

func _castle() -> void:
	var plan := rng.randi() % 3 # 0 roda em volta do pátio, 1 espinha que sobe, 2 cacho
	var count := rng.randi_range(6, 10)
	var core := rng.randf_range(15.0, 20.0)
	var spots: Array[Vector3] = []
	var steps := rng.randi_range(3, 4)
	# o morro em degraus, com muro e jardim
	var tops: Array[float] = []
	for i in steps:
		tops.append(3.2 * i + rng.randf_range(0.0, 1.0))
	var grass := kind(Color("7f9f58"), GRASS_CODE)
	var stone := kind(Color("b7a78d"), STONE_CODE)
	var radii: Array[float] = []
	for i in steps:
		radii.append(core * (2.15 - 1.05 * i / maxf(steps - 1, 1)))
	for i in steps:
		var low := -2.0 if i == 0 else tops[i - 1]
		lathe(Transform3D(Basis(Vector3.UP, i * 0.4), Vector3.ZERO), [Vector2(radii[i] * 1.03, low - 1.0), Vector2(radii[i], tops[i]), Vector2(radii[i], tops[i] + 0.7), Vector2(radii[i] - 0.6, tops[i] + 0.7), Vector2(radii[i] - 0.6, tops[i]), Vector2(0.0, tops[i])],
			[stone, kind(paint[4], TILE_CODE), stone, stone, grass], 26)
		if i < steps - 1:
			for _t in 9 + 4 * (steps - i):
				var a := rng.randf() * TAU
				if absf(angle_difference(a, PI / 2)) < 0.3:
					continue
				var d := lerpf(radii[i + 1] + 1.6, radii[i] - 1.8, rng.randf())
				tree(Vector3(cos(a) * d, tops[i], sin(a) * d), rng.randf_range(1.0, 1.9), [Color("5f8f4e"), Color("86a34a"), Color("d08a4a"), Color("c96f7f")][rng.randi() % 4])
	var ground: float = tops[-1]
	# a escadaria da frente (+Z)
	for i in steps:
		var z: float = radii[i]
		var low := -0.4 if i == 0 else tops[i - 1]
		var rise: float = tops[i] - low + 0.1
		var n := maxi(3, int(rise / 0.35))
		for s in n:
			box(Transform3D(Basis(), Vector3(0, low + rise * (s + 0.5) / n - rise / 2.0, z + 0.2 + (n - s) * 0.42 - 0.5)), Vector3(6.0, rise + rise / n, 0.44), kind(Color("cdbfa6"), STONE_CODE))
		for sign: float in [-1.0, 1.0]:
			box(Transform3D(Basis(), Vector3(sign * 3.4, low + 1.2, z + n * 0.42)), Vector3(0.7, 2.6, 0.7), stone)
			lantern(Vector3(sign * 3.4, low + 3.1, z + n * 0.42), 1.0, Color("ffd68a"))
	# o salão, com abóbada e a rosácea
	var long := core * rng.randf_range(1.0, 1.25)
	var wide := core * rng.randf_range(0.55, 0.7)
	var tall := rng.randf_range(9.0, 13.0)
	var crown := wide * rng.randf_range(0.46, 0.62)
	var hall_at := Vector3(0, ground, -core * 0.12)
	var wall := kind(paint[0], PLASTER_CODE)
	var trim := kind(paint[0].lightened(0.3), PLASTER_CODE)
	var hall := Transform3D(Basis(Vector3.UP, PI / 2 if rng.randf() < 0.65 else 0.0), hall_at)
	box(hall * Transform3D(Basis(), Vector3(0, tall / 2, 0)), Vector3(long, tall, wide), wall)
	box(hall * Transform3D(Basis(), Vector3(0, 1.0, 0)), Vector3(long + 0.3, 2.0, wide + 0.3), kind(paint[4], TILE_CODE))
	box(hall * Transform3D(Basis(), Vector3(0, tall, 0)), Vector3(long + 0.8, 0.6, wide + 0.8), trim)
	vault(hall * Transform3D(Basis(), Vector3(0, tall + 0.25, 0)), long, wide + 0.4, crown, kind(paint[2], TILE_CODE), paint[5], wall)
	var bays := int(long / 3.4)
	for i in bays:
		for sign: float in [-1.0, 1.0]:
			var x := -long / 2 + long * (i + 0.5) / bays
			window(hall * Transform3D(Basis() if sign > 0 else Basis(Vector3.UP, PI), Vector3(x, 3.2, sign * wide / 2 + 0.02)), 1.7, tall - 5.0, trim)
			box(hall * Transform3D(Basis(), Vector3(-long / 2 + long * i / bays, tall / 2 - 0.5, sign * (wide / 2 + 0.35))), Vector3(0.6, tall - 1.0, 0.9), trim)
	for sign: float in [-1.0, 1.0]: # as duas testas: porta, rosácea de vidro colorido
		var front := hall * Transform3D(Basis(Vector3.UP, sign * PI / 2), Vector3(sign * (long / 2 + 0.03), 0, 0))
		window(front, 3.0, 5.2, kind(paint[5], PLASTER_CODE), Color("e9a35a"))
		var eye := front * Transform3D(Basis(), Vector3(0, tall + 0.6 + crown * 0.42, 0.15))
		var r := crown * 0.36
		var petals := rng.randi_range(6, 10)
		for k in petals * 2:
			var a := TAU * k / (petals * 2)
			var b := TAU * (k + 1) / (petals * 2)
			tri(eye.origin, eye * (Vector3(cos(a), sin(a), 0) * r), eye * (Vector3(cos(b), sin(b), 0) * r), eye.basis.z, [paint[6], Color("ffd98a"), paint[4], Color("8fd6c4")][k % 4].lightened(0.15), true)
			quad(eye * (Vector3(cos(a), sin(a), 0.05) * r), eye * (Vector3(cos(b), sin(b), 0.05) * r), eye * (Vector3(cos(b), sin(b), 0.05) * r * 1.16), eye * (Vector3(cos(a), sin(a), 0.05) * r * 1.16), eye.basis.z, trim)
	# as torres
	for i in count:
		var a := TAU * i / count + rng.randf_range(-0.2, 0.2) + 0.3
		var d := core * rng.randf_range(0.86, 1.0)
		match plan:
			1:
				var side := -1.0 if i % 2 == 0 else 1.0
				spots.append(Vector3(side * core * rng.randf_range(0.5, 0.72), ground, lerpf(core * 0.75, -core * 0.9, float(i) / (count - 1))))
			2:
				spots.append(Vector3(cos(a) * d * 0.92, ground, sin(a) * d * 0.55 - core * 0.38))
			_:
				spots.append(Vector3(cos(a) * d, ground, sin(a) * d))
	spots = spots.filter(func(p: Vector3) -> bool: return not (absf(p.x) < 4.5 and p.z > 0.0)) # a entrada fica livre
	var necks: Array[float] = []
	var highs: Array[float] = []
	var big := rng.randi() % spots.size()
	for i in spots.size():
		var main: bool = i == big
		var r := rng.randf_range(3.6, 4.6) if main else rng.randf_range(1.9, 3.2)
		var back := clampf(0.5 - spots[i].z / (core * 2.0), 0.0, 1.0) # as de trás são mais altas: todas se veem
		var high := (rng.randf_range(34.0, 42.0) if main else rng.randf_range(15.0, 23.0) + back * 13.0)
		var roof: Color = paint[2] if rng.randf() < 0.65 else paint[3]
		highs.append(high)
		necks.append(tower(spots[i], r, high, paint[0] if rng.randf() < 0.7 else paint[1], roof, rng.randi() % 5, rng.randf() < 0.22))
	# muros entre as vizinhas e pontes no alto
	for i in spots.size():
		var j := (i + 1) % spots.size()
		if plan == 1:
			j = i + 2
			if j >= spots.size():
				continue
		var gap := spots[i].distance_to(spots[j])
		var at_front := spots[i].z > 0.0 and spots[j].z > 0.0 and signf(spots[i].x) != signf(spots[j].x)
		if gap > core * 1.5 or at_front:
			continue
		var mid := (spots[i] + spots[j]) / 2
		var facing := Basis(Vector3.UP, -atan2(spots[j].z - spots[i].z, spots[j].x - spots[i].x))
		var h := rng.randf_range(6.0, 9.5)
		box(Transform3D(facing, mid + Vector3.UP * (h / 2 - 1.0)), Vector3(gap, h + 2.0, 2.6), kind(paint[1], PLASTER_CODE))
		box(Transform3D(facing, mid + Vector3.UP * (h + 0.2)), Vector3(gap, 0.45, 3.2), trim)
		for sign: float in [-1.0, 1.0]:
			for k in int(gap / 3.6):
				window(Transform3D(facing if sign > 0 else facing * Basis(Vector3.UP, PI), mid + facing * Vector3(-gap / 2 + gap * (k + 0.5) / int(gap / 3.6), 1.8, sign * 1.32)), 1.3, h - 3.6, trim)
		for sign: float in [-1.0, 1.0]:
			var p := facing * Vector3(gap / 2, 0, 0)
			var o := facing * Vector3(0, 0, sign * 2.0)
			quad(mid - p + o + Vector3.UP * (h + 0.3), mid + p + o + Vector3.UP * (h + 0.3), mid + p + Vector3.UP * (h + 2.3), mid - p + Vector3.UP * (h + 2.3), o + Vector3.UP * 2.0, kind(paint[3], TILE_CODE))
		if rng.randf() < 0.6:
			var y := minf(necks[i], necks[j]) * rng.randf_range(0.72, 0.9)
			if y > h + 5.0:
				bridge(spots[i] + Vector3.UP * y, spots[j] + Vector3.UP * (y + rng.randf_range(-1.0, 1.0)), 2.2, 0.7, kind(paint[0], PLASTER_CODE), trim, kind(paint[3], TILE_CODE) if rng.randf() < 0.5 else Color(0, 0, 0, 0))
	bridge(spots[big] + Vector3.UP * minf(necks[big] * 0.62, tall + wide * 0.55), hall_at + Vector3.UP * (tall + wide * 0.4), 2.4, 0.8, kind(paint[0], PLASTER_CODE), trim, Color(0, 0, 0, 0))
	for sign: float in [-1.0, 1.0]: # o portão: duas torrinhas
		tower(Vector3(sign * 5.2, ground, core * 1.0), 1.5, rng.randf_range(9.0, 11.0), paint[1], paint[2], rng.randi() % 4)


# --- rua --------------------------------------------------------------------------------------------------------------------------------

## O eixo da rua em `z`: curva suave, para nunca se ver o fim.
func _bend(z: float, length: float, sway: float, turn: float) -> float:
	return sin(z / length * PI * turn) * sway


func _street(length: float) -> void:
	var sway := rng.randf_range(4.0, 7.0)
	var turn := rng.randf_range(1.2, 1.9)
	var stone := kind(Color("a89a86"), STONE_CODE)
	const STEP := 2.0
	var n := int(length / STEP)
	var climb := rng.randf_range(0.045, 0.075) # a rua sobe
	for i in n: # o chão: lajes com um fio de azulejo no meio, em degraus rasos
		var z := -i * STEP
		var x := _bend(z, length, sway, turn)
		var yaw := atan2(_bend(z - STEP, length, sway, turn) - x, -STEP) + PI
		var xf := Transform3D(Basis(Vector3.UP, yaw), Vector3(x, i * STEP * climb, z))
		box(xf * Transform3D(Basis(), Vector3(0, -1.0, 0)), Vector3(10.5, 2.0, STEP * 1.25), stone if i % 2 == 0 else kind(Color("b5a791"), STONE_CODE))
		box(xf * Transform3D(Basis(), Vector3(0, 0.01, 0)), Vector3(0.7, 0.03, STEP * 1.15), kind(paint[4], TILE_CODE))
		for sign: float in [-1.0, 1.0]:
			box(xf * Transform3D(Basis(), Vector3(sign * 0.46, 0.02, 0)), Vector3(0.14, 0.05, STEP * 1.15), kind(paint[5], PLASTER_CODE))
	var shop := rng.randi() % 8
	for sign: float in [-1.0, 1.0]:
		var z := -4.0
		while z > -length + 6.0:
			var w := rng.randf_range(4.2, 6.6)
			var mid := z - w / 2
			var x := _bend(mid, length, sway, turn)
			var yaw := atan2(_bend(mid - 1.0, length, sway, turn) - x, -1.0) + PI
			_shop(Transform3D(Basis(Vector3.UP, yaw - sign * PI / 2), Vector3(x, -mid * climb, mid) + Basis(Vector3.UP, yaw) * Vector3(sign * 4.1, 0, 0)), w, shop, z > -5.0 or z - w <= -length + 6.0)
			shop += 1
			z -= w + (rng.randf_range(0.15, 0.5) if rng.randf() < 0.8 else 1.6)
	for i in range(1, int(length / 9.0)): # cordões de lanternas de um lado ao outro
		var z := -i * 9.0
		var x := _bend(z, length, sway, turn)
		var y := -z * climb + rng.randf_range(6.0, 7.5)
		for k in 9:
			var t := (k + 0.5) / 9.0 * 2.0 - 1.0
			var at := Vector3(x + t * 4.2, y - (1.0 - t * t) * 1.1, z + t * 0.6)
			box(Transform3D(Basis(), at + Vector3.UP * 0.32), Vector3(1.0, 0.03, 0.03), Color("4a3c30"))
			if k % 2 == 1:
				lantern(at, 0.62, [Color("ffd27a"), Color("ff9f6a"), Color("9fe0cf"), Color("f0a8c8")][(i + k) % 4])
	_gate(Transform3D(Basis(), Vector3(_bend(0, length, sway, turn), 0, 1.0)))


## O arco da entrada: duas asas de andorinha que se encontram no alto.
func _gate(xf: Transform3D) -> void:
	var stone := kind(paint[0], PLASTER_CODE)
	for sign: float in [-1.0, 1.0]:
		lathe(xf * Transform3D(Basis(), Vector3(sign * 4.6, 0, 0)), [Vector2(1.1, -1), Vector2(1.0, 1.2), Vector2(0.75, 1.3), Vector2(0.7, 5.0), Vector2(1.0, 5.6), Vector2(1.0, 6.0), Vector2(0, 6.1)], [kind(paint[4], TILE_CODE), stone, stone, stone, kind(paint[5], PLASTER_CODE)], 10)
		lantern((xf * Vector3(sign * 4.6, 7.0, 0)), 1.5, Color("ffd27a"))
		const N := 10
		for i in N:
			var a := float(i) / N
			var b := float(i + 1) / N
			var pa := Vector3(sign * lerpf(4.4, 0.0, a), 5.2 + sin(a * PI * 0.62) * 3.4, 0)
			var pb := Vector3(sign * lerpf(4.4, 0.0, b), 5.2 + sin(b * PI * 0.62) * 3.4, 0)
			for f in 3: # as penas
				var drop := (1.5 - f * 0.4) * (1.0 - a * 0.45)
				var color := kind([paint[2], paint[3], paint[5]][f], TILE_CODE)
				var lift := Vector3(0, f * 0.35, 0.2 - f * 0.12)
				for face: float in [-1.0, 1.0]:
					quad(pa + lift, pb + lift, pb + lift - Vector3(0, drop * 0.75, 0), pa + lift - Vector3(-sign * 0.25, drop, 0), Vector3(0, 0, face), color)


## Uma loja: `xf` = o meio da fachada no chão, com a frente em +Z. Cada andar avança e torce um pouco; a placa é o objeto que ela vende.
## `open_side`: a primeira e a última da fila mostram os lados, que então têm janela e hera.
func _shop(xf: Transform3D, w: float, trade: int, open_side := false) -> void:
	var floors := rng.randi_range(2, 4)
	var deep := rng.randf_range(6.0, 8.0)
	var tones := [paint[0], paint[1], paint[4].lightened(0.45), paint[2].lightened(0.4), paint[6].lightened(0.35), Color("f0cf86")]
	var wall: Color = tones[rng.randi() % tones.size()]
	var skin := kind(wall, PLASTER_CODE)
	var trim := kind(Color("f5ecd9"), PLASTER_CODE)
	var wood := kind(paint[[2, 3, 4, 6][rng.randi() % 4]].darkened(0.25), WOOD_CODE)
	var lean := rng.randf_range(-0.035, 0.035)
	var y := 0.0
	var at := xf
	for f in floors:
		var h := 3.6 if f == 0 else rng.randf_range(2.8, 3.3)
		var out := 0.0 if f == 0 else 0.34 * f
		at = xf * Transform3D(Basis(Vector3.BACK, lean * f) * Basis(Vector3.UP, rng.randf_range(-0.035, 0.035) * f), Vector3(0, y, out))
		box(at * Transform3D(Basis(), Vector3(0, h / 2, -deep / 2)), Vector3(w, h, deep), skin)
		box(at * Transform3D(Basis(), Vector3(0, h - 0.1, 0.06)), Vector3(w + 0.16, 0.24, 0.2), trim)
		window(at * Transform3D(Basis(Vector3.UP, PI), Vector3(0, 0.9, -deep - 0.02)), w * 0.26, h * 0.5, trim)
		for side: float in ([-1.0, 1.0] if open_side else []):
			var flank := at * Transform3D(Basis(Vector3.UP, side * PI / 2), Vector3(side * (w / 2 + 0.02), 0, -deep / 2))
			for k: float in [-0.27, 0.27]:
				window(flank * Transform3D(Basis(), Vector3(k * deep, 0.9, 0)), 1.1, h * 0.55, trim)
			box(flank * Transform3D(Basis(), Vector3(0, h - 0.1, 0.02)), Vector3(deep + 0.1, 0.24, 0.16), trim)
			if f == 0:
				box(flank * Transform3D(Basis(), Vector3(0, 0.4, 0.02)), Vector3(deep + 0.1, 0.8, 0.12), kind(paint[4], TILE_CODE))
			for _k in 7:
				var leaf := flank * Vector3(rng.randf_range(-0.12, 0.12) * deep, rng.randf_range(0.0, h), 0.0)
				lathe(Transform3D(Basis(), leaf), [Vector2(0, -0.35), Vector2(0.38, 0), Vector2(0, 0.4)], [kind(Color("6f9f4a").darkened(rng.randf() * 0.25), GRASS_CODE)], 6)
		if f == 0:
			box(at * Transform3D(Basis(), Vector3(0, 0.4, 0.04)), Vector3(w + 0.04, 0.8, 0.16), kind(paint[4], TILE_CODE))
			var door := -1.0 if rng.randf() < 0.5 else 1.0
			window(at * Transform3D(Basis(), Vector3(-door * w * 0.17, 0.75, 0.1)), w * 0.5, 2.3, wood)
			_goods(at * Transform3D(Basis(), Vector3(-door * w * 0.17, 0.82, 0.3)), w * 0.44, trade)
			window(at * Transform3D(Basis(), Vector3(door * w * 0.32, 0.08, 0.1)), w * 0.2, 2.6, wood, Color("8a5a34"))
			_awning(at * Transform3D(Basis(), Vector3(0, 3.15, 0.1)), w * 0.96, [paint[6], paint[2], paint[4], paint[5]][rng.randi() % 4])
		else:
			var many := 2 if w > 5.0 else rng.randi_range(1, 2)
			for k in many:
				var bay := Vector3((k - (many - 1) / 2.0) * w * 0.44, 0.7, 0.02)
				window(at * Transform3D(Basis(), bay), w * (0.24 if many == 2 else 0.4), h * 0.6, wood, Color("ffcf7a") if rng.randf() < 0.75 else Color("8fb9c9"))
				if rng.randf() < 0.6: # floreira
					box(at * Transform3D(Basis(), bay + Vector3(0, -0.12, 0.32)), Vector3(w * 0.28, 0.24, 0.3), wood)
					for q in 5:
						lathe(at * Transform3D(Basis(), bay + Vector3((q - 2) * w * 0.055, 0.08, 0.34)), [Vector2(0, -0.12), Vector2(0.15, 0.02), Vector2(0, 0.17)], [kind([Color("d8573c"), Color("e8b33c"), Color("c96f9f"), Color("6f9f4a")][(q + k) % 4], GRASS_CODE)], 6)
		y += h
	var top := at * Transform3D(Basis(), Vector3(0, y - (at.origin - xf.origin).dot(xf.basis.y), -deep / 2))
	var roof := kind(paint[2] if rng.randf() < 0.55 else paint[3], TILE_CODE)
	match rng.randi() % 4:
		0: # abóbada de frente para a rua
			vault(top * Transform3D(Basis(Vector3.UP, PI / 2), Vector3.ZERO), deep + 0.5, w + 0.3, w * 0.5, roof, paint[5], skin)
			window(top * Transform3D(Basis(), Vector3(0, 0.25, deep / 2 + 0.28)), w * 0.3, w * 0.33, trim)
		1: # empena alta, de curva quebrada
			var hh := w * rng.randf_range(0.75, 1.05)
			var cut := [Vector2(-w * 0.56, -0.1), Vector2(-w * 0.34, hh * 0.38), Vector2(-w * 0.26, hh * 0.7), Vector2(0, hh), Vector2(w * 0.26, hh * 0.7), Vector2(w * 0.34, hh * 0.38), Vector2(w * 0.56, -0.1)]
			for i in cut.size() - 1:
				var p: Vector2 = cut[i]
				var q: Vector2 = cut[i + 1]
				var z0 := -deep / 2 - 0.2
				var z1 := deep / 2 + 0.35
				var out := top.basis * Vector3(p.y - q.y, q.x - p.x, 0)
				quad(top * Vector3(p.x, p.y, z0), top * Vector3(q.x, q.y, z0), top * Vector3(q.x, q.y, z1), top * Vector3(p.x, p.y, z1), out, roof)
				tri(top * Vector3(0, 0, z1 - 0.3), top * Vector3(p.x, p.y, z1 - 0.3), top * Vector3(q.x, q.y, z1 - 0.3), top.basis.z, skin)
				quad(top * Vector3(p.x, p.y, z1), top * Vector3(q.x, q.y, z1), top * Vector3(q.x * 0.9, q.y * 0.92, z1), top * Vector3(p.x * 0.9, p.y * 0.92, z1), top.basis.z, trim)
			window(top * Transform3D(Basis(), Vector3(0, hh * 0.14, deep / 2 + 0.07)), w * 0.24, hh * 0.42, trim)
		2: # torrinha no canto, laje com jardim
			box(top * Transform3D(Basis(), Vector3(0, 0.3, 0)), Vector3(w + 0.3, 0.7, deep + 0.3), trim)
			var r := w * 0.27
			var corner := top * Transform3D(Basis(), Vector3((w / 2 - r) * (1.0 if rng.randf() < 0.5 else -1.0), 0.6, deep / 2 - r * 0.7))
			lathe(corner, [Vector2(r, 0), Vector2(r * 1.1, 2.2)], [skin], 10)
			for k in 10:
				var a := TAU * (k + 0.5) / 10
				var o := Vector3(cos(a), 0, sin(a))
				window(corner * Transform3D(Basis.looking_at(-o, Vector3.UP), o * r * 1.0 + Vector3.UP * 0.6), r * 0.42, 1.2, trim)
			cap(corner * Transform3D(Basis(), Vector3(0, 2.2, 0)), r * 1.1, rng.randi() % 4, paint[3], paint[5], 10, 0.0)
			tree(top * Vector3(0, 0.6, -deep * 0.15), 0.9, Color("6f9f4a"))
		_: # sino sobre a casa inteira
			cap(top, w * 0.62, [0, 2, 3][rng.randi() % 3], paint[2] if rng.randf() < 0.5 else paint[3], paint[5], 4, PI / 4)
	_sign(xf * Transform3D(Basis(), Vector3(w * 0.5 - 0.5, 4.3, 0.55)), trade)


func _awning(xf: Transform3D, w: float, cloth: Color) -> void:
	const N := 8
	for i in N:
		var a := -w / 2 + w * i / N
		var b := a + w / N
		var c := cloth if i % 2 == 0 else Color("f6ecd8")
		quad(xf * Vector3(a, 0, 0), xf * Vector3(b, 0, 0), xf * Vector3(b, -0.45, 1.05), xf * Vector3(a, -0.45, 1.05), xf.basis * Vector3(0, 1, 0.5), c)
		quad(xf * Vector3(a, -0.02, 0), xf * Vector3(b, -0.02, 0), xf * Vector3(b, -0.47, 1.05), xf * Vector3(a, -0.47, 1.05), xf.basis * Vector3(0, -1, -0.5), c.darkened(0.25))
		tri(xf * Vector3(a, -0.45, 1.05), xf * Vector3(b, -0.45, 1.05), xf * Vector3((a + b) / 2, -0.75, 1.06), xf.basis.z, c)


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
