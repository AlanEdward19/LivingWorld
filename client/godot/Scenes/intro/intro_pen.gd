extends RefCounted
## #1374: as formas da logo desenhadas por código, nas mesmas medidas de `icon/icon.svg` (1024 de lado): a porta da casa na cidade e a
## porta da logo são a mesma, e a troca de uma pela outra não se vê. Mudou o SVG, mude aqui (tests/test_intro_1374.gd confere as cores).

const VIOLET := [Color("4a3fb5"), Color("7d5be0")]
const TEAL := [Color("1f8fb3"), Color("7fe0d4")]
const CORAL := [Color("e8506b"), Color("ffb35c")]
const LIGHT := [Color("fffbe9"), Color("ffe08a")]
const SHADE := Color("2c2478")
const STARS := [Vector3(196, 330, 11), Vector3(330, 152, 9), Vector3(148, 520, 8), Vector3(560, 104, 8), Vector3(872, 520, 10), Vector3(668, 150, 7)]


## Porta em arco: o meio, a soleira, a largura e a altura.
static func arch(x: float, base: float, wide: float, tall: float) -> PackedVector2Array:
	var points := PackedVector2Array([Vector2(x - wide * 0.5, base)])
	for i in 33:
		points.append(Vector2(x, base - tall + wide * 0.5) + Vector2.from_angle(PI + PI * i / 32.0) * wide * 0.5)
	points.append(Vector2(x + wide * 0.5, base))
	return points


## Polígono com a cor mudando de cima (`y0`) para baixo (`y1`).
static func fade(on: CanvasItem, points: PackedVector2Array, pair: Array, y0: float, y1: float, alpha := 1.0) -> void:
	var colors := PackedColorArray()
	for p in points:
		colors.append(Color(pair[0].lerp(pair[1], clampf(inverse_lerp(y0, y1, p.y), 0.0, 1.0)), alpha))
	on.draw_polygon(points, colors)


static func box(x: float, y: float, wide: float, tall: float) -> PackedVector2Array:
	return PackedVector2Array([Vector2(x, y), Vector2(x + wide, y), Vector2(x + wide, y + tall), Vector2(x, y + tall)])


## A parede em volta da porta, a luz no chão e a porta acesa.
static func home(on: CanvasItem, alpha := 1.0) -> void:
	fade(on, arch(512, 848, 424, 500), CORAL, 348, 848, alpha)
	on.draw_colored_polygon(box(300, 806, 424, 42), Color(Color("a5305c"), alpha))
	fade(on, PackedVector2Array([Vector2(404, 806), Vector2(620, 806), Vector2(760, 964), Vector2(264, 964)]), LIGHT, 806, 964, alpha)
	fade(on, arch(512, 808, 216, 316), LIGHT, 492, 808, alpha)


## Quem mora ali: parado, mas vivo (respira e olha em volta).
static func person(on: CanvasItem, size_of: float, alpha: float, at: float) -> void:
	var breath := sin(at * 2.2) * 1.6
	var look := sin(at * 0.9) * 3.0
	on.draw_circle(Vector2(512 + look, 640 - breath), 37.0 * size_of, Color(SHADE, alpha), true, -1.0, true)
	on.draw_colored_polygon(arch(512, 808, 114, 123 + breath), Color(SHADE, alpha))


static func symbol(on: CanvasItem, at: float) -> void:
	fade(on, arch(512, 964, 872, 904), VIOLET, 60, 964)
	for s: Vector3 in STARS:
		on.draw_circle(Vector2(s.x, s.y), s.z, Color(1, 1, 1, 0.75 + 0.25 * sin(at * 3.0 + s.x)), true, -1.0, true)
	var ring := PackedVector2Array()
	for i in 41:
		ring.append(Vector2(812, 292) + (Vector2(cos(TAU * i / 40.0) * 62.0, sin(TAU * i / 40.0) * 15.0)).rotated(deg_to_rad(-24)))
	on.draw_polyline(ring.slice(20, 41), Color("fff4d6"), 11.0)
	on.draw_circle(Vector2(812, 292), 36.0, Color("ffc861"), true, -1.0, true)
	on.draw_polyline(ring.slice(0, 21), Color("fff4d6"), 11.0)
	on.draw_colored_polygon(box(76, 900, 872, 64), SHADE)
	fade(on, arch(512, 900, 636, 700), TEAL, 200, 900)
	var town := Color("14708f")
	on.draw_colored_polygon(PackedVector2Array([Vector2(194, 848), Vector2(194, 634), Vector2(236, 570), Vector2(282, 640), Vector2(282, 848)]), town)
	on.draw_colored_polygon(box(282, 590, 40, 258), town)
	on.draw_colored_polygon(box(700, 600, 50, 248), town)
	on.draw_colored_polygon(PackedVector2Array([Vector2(750, 848), Vector2(750, 534), Vector2(786, 494), Vector2(822, 534), Vector2(822, 848)]), town)
	on.draw_colored_polygon(box(194, 848, 636, 52), Color("0f4f6e"))
	home(on)
