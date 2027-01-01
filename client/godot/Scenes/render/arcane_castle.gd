extends "res://Scenes/render/arcane_forms.gd"
## #1371: o castelo-escola em escala de catedral, sorteado pela semente: um monte de pedra sobre um lago, muralha de alas que desce pelo penhasco, nave,
## torre-mestra com a esfera de anéis, aqueduto de dois andares, cascata que sai de dentro da escola e cais. Pesado e antigo, nada de conto de fadas.
## O desenho é nosso: granito e cal gasta, barra de azulejo, cobre verde e cúpula ao lado de agulha.

const HEAVY: Array[Array] = [ # pedra, cal, telhado, segundo telhado, azulejo, metal
	[Color("9a9080"), Color("cbbfa6"), Color("3f5f5c"), Color("4d4a52"), Color("3b5f8c"), Color("b88f45")],
	[Color("8d8a86"), Color("c4b8a4"), Color("5b4740"), Color("3f5a5a"), Color("35606b"), Color("a98242")],
	[Color("a3917a"), Color("d0bd9c"), Color("44505f"), Color("54706a"), Color("4a5f94"), Color("bb9550")],
	[Color("85877f"), Color("b9b6a4"), Color("4a5b45"), Color("4b4f5c"), Color("2f6660"), Color("b08a48")],
]
const GLASS: Array[Color] = [Color("ffcf82"), Color("ffbf66"), Color("ffe0a8"), Color("f7b25a")]

var lights: Array[Vector3] = [] ## onde há lanterna, para quem quiser acendê-la de verdade
var noise := FastNoiseLite.new()
var stone: Color
var lime: Color
var slate: Color
var copper: Color
var tile: Color
var metal: Color
var reach := 78.0 ## raio do alto do monte
var top := 62.0 ## altura do alto do monte
var wide_land := true
var stretch := 1.0 ## o monte redondo (1) ou comprido, em espinhaço
var lowest := 0.56 ## a altura do patamar, em parte do alto
var road := 0.4 ## rumo do aqueduto


## `alone` = com a terra em volta até a serra; sem isso, só o monte (para pôr ao longe, atrás da vila).
static func castle_school(seed_value: int, alone := true) -> Dictionary:
	var made := new()
	made.wide_land = alone
	made._begin(seed_value)
	made._school()
	return made._made()


func _begin(seed_value: int) -> void:
	rng.seed = seed_value * 7919 + 1371
	noise.seed = seed_value * 31 + 7
	noise.frequency = 0.011
	noise.fractal_octaves = 4
	var tones: Array = HEAVY[rng.randi() % HEAVY.size()]
	stone = kind(tones[0], STONE_CODE)
	lime = kind(tones[1], PLASTER_CODE)
	slate = kind(tones[2], TILE_CODE)
	copper = kind(tones[3], TILE_CODE)
	tile = kind(tones[4], TILE_CODE)
	metal = kind(tones[5], Detail.METAL)
	paint = [tones[1], tones[0], tones[2], tones[3], tones[4], tones[5], Color("8c3f3a")]


func _made() -> Dictionary:
	_age()
	var out := _meshes()
	out.lights = lights
	return out


## O tempo na pedra: manchas largas, escorrido perto do chão e por baixo dos beirais.
func _age() -> void:
	for i in range(0, body_v.size(), 3):
		var p := (body_v[i] + body_v[i + 1] + body_v[i + 2]) / 3.0
		var worn := 0.93 + 0.2 * noise.get_noise_3d(p.x * 5.0, p.y * 3.0, p.z * 5.0) + 0.06 * noise.get_noise_3d(p.x * 40.0, p.y * 40.0, p.z * 40.0)
		if body_n[i].y < -0.3:
			worn *= 0.72
		for k in 3:
			var c := body_c[i + k]
			body_c[i + k] = Color(c.r * worn, c.g * worn, c.b * worn * 0.99, c.a)


# --- fachadas ----------------------------------------------------------------------------------------------------------------------------

## A janela de longe: vidro fundo e moldura saliente; `split` = mainel no meio.
func lancet(xf: Transform3D, w: float, h: float, frame: Color, split := false) -> void:
	var lit := rng.randf() < 0.7
	var glass: Color = GLASS[rng.randi() % GLASS.size()] if lit else Color("33424d")
	var spring := maxf(h - w * 0.62, h * 0.4)
	var points := [Vector2(-w / 2, 0), Vector2(-w / 2, spring), Vector2(-w * 0.3, spring + (h - spring) * 0.68), Vector2(0, h), Vector2(w * 0.3, spring + (h - spring) * 0.68), Vector2(w / 2, spring), Vector2(w / 2, 0)]
	var rim := w * 0.16 + 0.08
	for i in points.size() - 1:
		var a: Vector2 = points[i]
		var b: Vector2 = points[i + 1]
		tri(xf * Vector3(0, h * 0.4, 0.03), xf * Vector3(a.x, a.y, 0.03), xf * Vector3(b.x, b.y, 0.03), xf.basis.z, glass, true)
		var oa := a + Vector2(signf(a.x), 0 if a.y == 0 else 0.7) * rim
		var ob := b + Vector2(signf(b.x), 0 if b.y == 0 else 0.7) * rim
		quad(xf * Vector3(a.x, a.y, 0.22), xf * Vector3(b.x, b.y, 0.22), xf * Vector3(ob.x, ob.y, 0.22), xf * Vector3(oa.x, oa.y, 0.22), xf.basis.z, frame)
		quad(xf * Vector3(a.x, a.y, 0.22), xf * Vector3(b.x, b.y, 0.22), xf * Vector3(b.x, b.y, 0.0), xf * Vector3(a.x, a.y, 0.0), xf.basis * Vector3(-a.x - b.x, -0.3, 0), frame)
	box(xf * Transform3D(Basis(), Vector3(0, -0.12, 0.2)), Vector3(w + rim * 3.0, 0.24, 0.5), frame)
	if split or w > 1.6:
		box(xf * Transform3D(Basis(), Vector3(0, h * 0.45, 0.1)), Vector3(0.14, h * 0.9, 0.12), frame)
		box(xf * Transform3D(Basis(), Vector3(0, spring * 0.6, 0.1)), Vector3(w, 0.12, 0.12), frame)


## Uma parede vestida, em z = 0 de `xf`, do meio da base: andares de janelas, frisos, contrafortes e parapeito.
func facade(xf: Transform3D, wide: float, high: float, buttress := true) -> void:
	if wide < 3.0:
		return
	var bays := maxi(1, int(round(wide / rng.randf_range(3.6, 4.6))))
	var step := wide / bays
	var y := 2.6
	var first := true
	while y < high - 3.4:
		var h: float = [3.0, 4.2, 6.4][rng.randi() % 3] if not first else 4.6
		if y + h > high - 1.6:
			h = high - 1.6 - y
		if h < 1.8:
			break
		for i in bays:
			if rng.randf() < 0.08:
				continue
			var x := -wide / 2 + step * (i + 0.5)
			if h > 5.0 or rng.randf() < 0.75:
				lancet(xf * Transform3D(Basis(), Vector3(x, y, 0)), minf(step * 0.36, 1.9), h * 0.82, stone if lime == Color() else lime, h > 5.0)
			else:
				for off: float in [-0.19, 0.19]:
					lancet(xf * Transform3D(Basis(), Vector3(x + off * step, y, 0)), step * 0.2, h * 0.76, lime)
		y += h + 0.9
		box(xf * Transform3D(Basis(), Vector3(0, y - 0.55, 0.12)), Vector3(wide, 0.34, 0.42), tile if first else lime)
		first = false
	if buttress:
		for i in bays + 1:
			if i % 2 == 1 and bays > 3:
				continue
			var x := -wide / 2 + step * i
			box(xf * Transform3D(Basis(), Vector3(x, high * 0.32, 0.6)), Vector3(1.0, high * 0.64, 1.6), stone)
			box(xf * Transform3D(Basis(), Vector3(x, high * 0.74, 0.35)), Vector3(0.8, high * 0.28, 0.9), stone)
			_needle(xf * Transform3D(Basis(), Vector3(x, high + 0.8, 0.3)), 0.62, 3.6)
	box(xf * Transform3D(Basis(), Vector3(0, high - 0.2, 0.3)), Vector3(wide + 0.6, 0.7, 0.9), lime)
	box(xf * Transform3D(Basis(), Vector3(0, high + 0.75, 0.55)), Vector3(wide + 0.6, 1.2, 0.3), stone)


## Agulha de pedra com remate de metal.
func _needle(xf: Transform3D, r: float, h: float) -> void:
	lathe(xf, [Vector2(r, -0.8), Vector2(r, h * 0.3), Vector2(r * 1.3, h * 0.34), Vector2(r * 0.7, h * 0.42), Vector2(0.0, h)], [stone, lime, stone, slate], 4, PI / 4)


## O corpo de um edifício: caixa de pedra que desce `deep` pelo monte, quatro fachadas, telhado alto com mansardas e chaminés.
func hall(xf: Transform3D, long: float, high: float, wide: float, deep: float, pitch := 1.1, skin := Color()) -> void:
	var wall := skin if skin != Color() else (lime if rng.randf() < 0.4 else stone)
	box(xf * Transform3D(Basis(), Vector3(0, high / 2, 0)), Vector3(long, high, wide), wall)
	box(xf * Transform3D(Basis(), Vector3(0, -deep / 2 + 0.6, 0)), Vector3(long + 1.6, deep + 1.2, wide + 1.6), stone)
	for i in int(deep / 9.0): # o paredão que desce pelo penhasco tem fiadas e gigantes
		box(xf * Transform3D(Basis(), Vector3(0, -i * 9.0 - 4.0, 0)), Vector3(long + 2.2, 0.6, wide + 2.2), lime)
	if deep > 12.0:
		var props := maxi(2, int(long / 8.0))
		for i in props + 1:
			for side: float in [-1.0, 1.0]:
				var foot := Vector3(-long / 2 + long * i / props, -deep / 2, side * (wide / 2 + 1.6))
				box(xf * Transform3D(Basis(Vector3.RIGHT, -side * 0.06), foot), Vector3(1.8, deep, 2.6), stone)
	facade(xf * Transform3D(Basis(), Vector3(0, 0, wide / 2)), long, high)
	facade(xf * Transform3D(Basis(Vector3.UP, PI), Vector3(0, 0, -wide / 2)), long, high)
	facade(xf * Transform3D(Basis(Vector3.UP, PI / 2), Vector3(long / 2, 0, 0)), wide, high, false)
	facade(xf * Transform3D(Basis(Vector3.UP, -PI / 2), Vector3(-long / 2, 0, 0)), wide, high, false)
	_gable(xf * Transform3D(Basis(), Vector3(0, high, 0)), long, wide, wide * pitch, wall)


## Telhado de duas águas com quebra, testa alta com óculo, mansardas acesas, cumeeira de metal e chaminés.
func _gable(xf: Transform3D, long: float, wide: float, rise: float, wall: Color) -> void:
	var cover := slate if rng.randf() < 0.75 else copper
	var cut := [Vector2(wide / 2 + 0.7, -0.3), Vector2(wide * 0.36, rise * 0.34), Vector2(0, rise)]
	for side: float in [-1.0, 1.0]:
		for i in 2:
			var p: Vector2 = cut[i]
			var q: Vector2 = cut[i + 1]
			quad(xf * Vector3(-long / 2, p.y, p.x * side), xf * Vector3(long / 2, p.y, p.x * side), xf * Vector3(long / 2, q.y, q.x * side), xf * Vector3(-long / 2, q.y, q.x * side),
				xf.basis * Vector3(0, p.x - q.x, (q.y - p.y) * side), cover if i == 0 else cover.lightened(0.05))
		for k in int(long / 7.0):
			var x := -long / 2 + 7.0 * (k + 0.5) + (long - int(long / 7.0) * 7.0) / 2
			var at := xf * Transform3D(Basis() if side > 0 else Basis(Vector3.UP, PI), Vector3(x, rise * 0.12, side * wide * 0.44))
			box(at * Transform3D(Basis(), Vector3(0, 1.3, -1.2)), Vector3(2.0, 2.6, 2.6), wall)
			lancet(at * Transform3D(Basis(), Vector3(0, 0.4, 0.12)), 1.1, 2.0, lime)
			lathe(at * Transform3D(Basis(), Vector3(0, 2.6, -1.0)), [Vector2(1.9, 0), Vector2(0.9, 1.4), Vector2(0, 3.4)], [copper, slate], 4, PI / 4)
		for i in 2: # as testas
			var p: Vector2 = cut[i]
			var q: Vector2 = cut[i + 1]
			for end: float in [-1.0, 1.0]:
				quad(xf * Vector3(end * long / 2, p.y, p.x * side * 0.98), xf * Vector3(end * long / 2, q.y, q.x * side), xf * Vector3(end * long / 2, q.y, 0), xf * Vector3(end * long / 2, p.y, 0), xf.basis.x * end, wall)
	for end: float in [-1.0, 1.0]:
		lancet(xf * Transform3D(Basis(Vector3.UP, end * PI / 2), Vector3(end * (long / 2 + 0.05), rise * 0.1, 0)), wide * 0.16, rise * 0.5, lime, true)
		_needle(xf * Transform3D(Basis(), Vector3(end * long / 2, rise, 0)), 0.5, 4.0)
	box(xf * Transform3D(Basis(), Vector3(0, rise, 0)), Vector3(long, 0.35, 0.5), metal)
	for _k in rng.randi_range(1, 1 + int(long / 14.0)):
		var at := Vector3(rng.randf_range(-0.4, 0.4) * long, rise * 0.75, rng.randf_range(-0.16, 0.16) * wide)
		box(xf * Transform3D(Basis(), at), Vector3(1.5, rise * 0.9, 1.5), stone)
		box(xf * Transform3D(Basis(), at + Vector3(0, rise * 0.45, 0)), Vector3(2.0, 0.5, 2.0), lime)


## Torre em andares que recuam: base que desce o penhasco, contrafortes, galeria em balanço, torrinhas e o remate (cúpula com lanternim, agulha ou sino).
func great_tower(at: Vector3, r: float, high: float, deep: float, crown := -1) -> void:
	var sides: int = [8, 8, 12, 4][rng.randi() % 4]
	if crown == 9:
		sides = 8
	var turn := PI / sides
	var xf := Transform3D(Basis(Vector3.UP, rng.randf() * TAU if sides > 4 else rng.randf_range(-0.2, 0.2)), at)
	var wall := lime if rng.randf() < 0.45 else stone
	var k := 1.25 if sides == 4 else 1.0
	r *= k
	lathe(xf, [Vector2(r * 1.5, -deep), Vector2(r * 1.18, 0), Vector2(r * 1.12, 2.4), Vector2(r, 3.2)], [stone, tile, lime], sides, turn)
	var levels := clampi(int(high / 17.0) + 1, 2, 5)
	var y := 3.2
	var girth := r
	for i in levels:
		var h := (high - 3.2) / levels
		var last := i == levels - 1
		lathe(xf, [Vector2(girth, y), Vector2(girth * 0.97, y + h)], [wall if i % 2 == 0 or last else stone], sides, turn)
		var apothem := girth * 0.985 * cos(PI / sides)
		var face := 2.0 * girth * sin(PI / sides)
		for s in sides:
			var a := TAU * (s + 0.5) / sides + turn
			var out := Vector3(cos(a), 0, sin(a))
			var wing := xf * Transform3D(Basis.looking_at(-out, Vector3.UP), out * apothem + Vector3.UP * y)
			var across := maxi(1, int(face / 4.2))
			for w in across:
				var x := (w - (across - 1) / 2.0) * face / across
				if last:
					lancet(wing * Transform3D(Basis(), Vector3(x, h * 0.2, 0.04)), minf(face / across * 0.46, 2.4), h * 0.6, lime, true)
				else:
					for row in maxi(1, int(h / 7.0)):
						if (s + row + i) % 2 == 0 or rng.randf() < 0.3:
							lancet(wing * Transform3D(Basis(), Vector3(x, 1.4 + row * 6.4, 0.04)), minf(face / across * 0.34, 1.4), 3.6, lime)
			var b := TAU * s / sides + turn # a quina: contraforte fino que sobe
			var edge := Vector3(cos(b), 0, sin(b))
			box(xf * Transform3D(Basis.looking_at(-edge, Vector3.UP), edge * girth + Vector3.UP * (y + h * 0.45)), Vector3(r * 0.16, h * 0.9, r * 0.2), stone)
		y += h
		if last:
			break
		lathe(xf, [Vector2(girth * 0.97, y - 0.9), Vector2(girth * 1.09, y - 0.2), Vector2(girth * 1.09, y + 0.5), Vector2(girth * 0.9, y + 0.6)], [lime, tile if i == 0 else lime, stone], sides, turn)
		if i == levels - 2 and r > 4.0: # torrinhas nas quinas do último recuo
			for s in range(0, sides, maxi(1, sides / 4)):
				var a := TAU * s / sides + turn
				_turret(xf * Transform3D(Basis(), Vector3(cos(a), 0, sin(a)) * girth * 1.02 + Vector3.UP * (y - 3.0)), r * 0.2, (high - y) * 0.62 + 5.0)
		girth *= 0.88
	lathe(xf, [Vector2(girth * 0.97, y - 1.6), Vector2(girth * 1.2, y - 0.2), Vector2(girth * 1.2, y + 1.1), Vector2(girth * 1.08, y + 1.1), Vector2(girth * 1.08, y)], [lime, stone, lime, stone], sides, turn)
	for s in sides * 2: # ameias baixas
		var a := TAU * (s + 0.5) / (sides * 2) + turn
		box(xf * Transform3D(Basis.looking_at(-Vector3(cos(a), 0, sin(a)), Vector3.UP), Vector3(cos(a), 0, sin(a)) * girth * 1.12 + Vector3.UP * (y + 1.4)), Vector3(girth * 0.24, 1.1, 0.5), stone)
	_crown(xf * Transform3D(Basis(), Vector3(0, y, 0)), girth, sides, turn, crown if crown >= 0 else rng.randi() % 4)


func _turret(xf: Transform3D, r: float, h: float) -> void:
	lathe(xf, [Vector2(0.1, -r * 2.4), Vector2(r, 0), Vector2(r, h * 0.55), Vector2(r * 1.25, h * 0.6), Vector2(r * 1.25, h * 0.66)], [stone, lime, stone, lime], 8)
	lathe(xf, [Vector2(r * 1.4, h * 0.65), Vector2(r * 0.7, h * 0.85), Vector2(0, h * 1.35)], [slate, copper], 8)
	for s in 4:
		var a := TAU * (s + 0.5) / 4
		var out := Vector3(cos(a), 0, sin(a))
		lancet(xf * Transform3D(Basis.looking_at(-out, Vector3.UP), out * r * 0.95 + Vector3.UP * h * 0.2), r * 0.5, h * 0.26, lime)


func _crown(xf: Transform3D, r: float, sides: int, turn: float, style: int) -> void:
	match style:
		0, 9: # cúpula nervurada sobre tambor, com lanternim aceso
			lathe(xf, [Vector2(r * 0.95, 0), Vector2(r * 0.95, r * 0.7), Vector2(r * 1.04, r * 0.75)], [stone, lime], sides, turn)
			for s in sides:
				var a := TAU * (s + 0.5) / sides + turn
				var out := Vector3(cos(a), 0, sin(a))
				lancet(xf * Transform3D(Basis.looking_at(-out, Vector3.UP), out * r * 0.95 * cos(PI / sides) + Vector3.UP * r * 0.1), r * 0.34, r * 0.5, lime)
			var curve: Array = []
			for i in 8:
				var t := i / 7.0 * PI * 0.46
				curve.append(Vector2(cos(t) * r, r * 0.75 + sin(t) * r * 1.25))
			lathe(xf, curve, [copper, copper.lightened(0.05), copper], maxi(sides, 12), turn)
			for s in maxi(sides, 8):
				var a := TAU * s / maxi(sides, 8) + turn
				for i in 7:
					var p: Vector2 = curve[i]
					var q: Vector2 = curve[i + 1]
					var c := Vector3(cos(a), 0, sin(a))
					var w := Vector3(-sin(a), 0, cos(a)) * r * 0.035
					quad(xf * (c * p.x * 1.03 + Vector3.UP * p.y - w), xf * (c * p.x * 1.03 + Vector3.UP * p.y + w), xf * (c * q.x * 1.03 + Vector3.UP * (q.y + 0.1) + w), xf * (c * q.x * 1.03 + Vector3.UP * (q.y + 0.1) - w), xf.basis * (c + Vector3.UP * 0.4), metal)
			var y := r * 1.98
			lathe(xf, [Vector2(r * 0.26, y), Vector2(r * 0.26, y + r * 0.5)], [GLASS[0]], 8, 0.0, true)
			lathe(xf, [Vector2(r * 0.36, y + r * 0.5), Vector2(r * 0.2, y + r * 0.75), Vector2(0, y + r * 1.5)], [copper, metal], 8)
		1: # agulha alta, de aba larga
			lathe(xf, [Vector2(r * 1.24, 0.6), Vector2(r * 0.92, r * 0.55), Vector2(r * 0.55, r * 1.9), Vector2(r * 0.2, r * 3.4), Vector2(0, r * 4.3)], [slate, slate.lightened(0.04), slate, metal], sides, turn)
			for s in 4:
				var a := TAU * s / 4 + PI / sides + turn
				var out := Vector3(cos(a), 0, sin(a))
				var at := xf * Transform3D(Basis.looking_at(-out, Vector3.UP), out * r * 0.86 + Vector3.UP * r * 0.55)
				box(at * Transform3D(Basis(), Vector3(0, r * 0.2, -r * 0.2)), Vector3(r * 0.4, r * 0.5, r * 0.5), stone)
				lancet(at * Transform3D(Basis(), Vector3(0, r * 0.02, r * 0.06)), r * 0.24, r * 0.36, lime)
				lathe(at * Transform3D(Basis(), Vector3(0, r * 0.45, -r * 0.2)), [Vector2(r * 0.36, 0), Vector2(0, r * 0.7)], [copper], 4, PI / 4)
		2: # dois sinos, um sobre o outro
			lathe(xf, [Vector2(r * 1.22, 0.6), Vector2(r * 0.95, r * 0.4), Vector2(r * 0.8, r * 1.0), Vector2(r * 0.42, r * 1.35)], [copper, copper.lightened(0.04), copper], sides, turn)
			lathe(xf, [Vector2(r * 0.4, r * 1.3), Vector2(r * 0.4, r * 1.85)], [GLASS[1]], sides, turn, true)
			for s in sides:
				var a := TAU * s / sides + turn
				box(xf * Transform3D(Basis(Vector3.UP, -a), Vector3(cos(a), 0, sin(a)) * r * 0.41 + Vector3.UP * r * 1.58), Vector3(r * 0.08, r * 0.58, r * 0.08), lime)
			lathe(xf, [Vector2(r * 0.58, r * 1.84), Vector2(r * 0.36, r * 2.2), Vector2(r * 0.12, r * 2.9), Vector2(0, r * 3.6)], [copper, slate, metal], sides, turn)
		_: # telhado de quatro panos, com cumeeira de metal
			lathe(xf, [Vector2(r * 1.16, 0.6), Vector2(r * 0.8, r * 0.8), Vector2(r * 0.34, r * 2.0), Vector2(r * 0.3, r * 2.05), Vector2(r * 0.3, r * 2.35), Vector2(0, r * 3.2)], [slate, slate.lightened(0.04), lime, stone, copper], sides, turn)


## Uma pessoa de manto e chapéu, para dar a medida do lugar nas fotos.
func folk(at: Vector3, cloth: Color, tall := 1.7) -> void:
	var xf := Transform3D(Basis(Vector3.UP, rng.randf() * TAU), at)
	var c := kind(cloth, Detail.FABRIC)
	var t := tall / 1.7
	lathe(xf, [Vector2(0.34, 0) * t, Vector2(0.21, 0.85) * t, Vector2(0.25, 1.25) * t, Vector2(0.2, 1.4) * t, Vector2(0.06, 1.46) * t], [c, c.darkened(0.12), c], 9)
	for s: float in [-1.0, 1.0]: # as mangas largas
		lathe(xf * Transform3D(Basis(Vector3.RIGHT, rng.randf_range(-0.5, 0.3)) * Basis(Vector3.BACK, s * 0.2), Vector3(s * 0.21, 1.36, 0) * t), [Vector2(0.11, -0.62) * t, Vector2(0.07, 0.0) * t, Vector2(0, 0.05) * t], [c.darkened(0.08)], 6)
	lathe(xf, [Vector2(0.05, 1.42) * t, Vector2(0.12, 1.53) * t, Vector2(0.125, 1.63) * t, Vector2(0.0, 1.76) * t], [Color("c69a78")], 8)
	if rng.randf() < 0.45:
		lathe(xf, [Vector2(0.25, 1.67) * t, Vector2(0.13, 1.7) * t, Vector2(0.09, 1.84) * t, Vector2(0.0, 1.95) * t], [c.darkened(0.3)], 9)
	else:
		lathe(xf * Transform3D(Basis(), Vector3(0, 0, 0.025)), [Vector2(0.135, 1.54) * t, Vector2(0.14, 1.67) * t, Vector2(0.0, 1.79) * t], [[Color("2b211b"), Color("6b4326"), Color("b8b3aa"), Color("8a3f22")][rng.randi() % 4]], 8)


# --- a terra ------------------------------------------------------------------------------------------------------------------------------

## A altura do chão em volta: o monte da escola com penhasco e um patamar, o outro lado do aqueduto, o lago na frente e a serra atrás.
func land(x: float, z: float) -> float:
	var r := sqrt(x * x + z * z)
	var a := atan2(z, x)
	var near := sqrt(x * x / (stretch * stretch) + z * z)
	var bump := noise.get_noise_2d(x * 1.6, z * 1.6)
	var edge := reach * (1.0 + 0.16 * noise.get_noise_2d(cos(a) * 90.0, sin(a) * 90.0))
	var past := near - edge
	var hill := top + 1.5 * bump
	if past > 0.0: # penhasco, patamar, penhasco
		var t := past / 62.0
		var drop := smoothstep(0.0, 0.3, t) * (1.0 - lowest) + smoothstep(0.55, 1.0, t) * lowest
		hill = lerpf(top, -9.0, drop) + bump * 16.0 * minf(1.0, t * 3.0)
	var far := smoothstep(380.0, 1350.0, r)
	var ridge := 1.0 - absf(noise.get_noise_2d(x * 0.13 + 300.0, z * 0.13)) * 2.4 + 0.12 * noise.get_noise_2d(x * 0.9, z * 0.9)
	var back := clampf(0.4 - sin(a) * 0.75, 0.0, 1.0)
	var range_h := far * (70.0 + 300.0 * maxf(0.0, ridge)) * back
	var other := Vector2(cos(road), sin(road)) * (reach * stretch + 205.0) # a outra ponta do aqueduto
	var mound := -12.0 + (top + 3.0) * (1.0 - smoothstep(34.0, 120.0, Vector2(x, z).distance_to(other) + bump * 18.0))
	var shore := -10.0 + bump * 3.0 + maxf(0.0, -z - 90.0) * 0.12
	return maxf(maxf(hill if past < 62.0 else -9.0, shore), maxf(range_h - 9.0, mound))


func _land() -> void:
	const AROUND := 200
	var rings: Array[float] = []
	var r := 0.0
	while r < (2300.0 if wide_land else reach * stretch + 75.0):
		rings.append(r)
		r += 13.0 if r < reach * 0.8 else 4.2 if r < reach * stretch + 75.0 else maxf(9.0, r * 0.034)
	var rock := kind(Color("6c6d6a"), Detail.ROCK)
	var moss := kind(Color("66733f"), GRASS_CODE)
	var snow := kind(Color("dfe5ea"), PLASTER_CODE)
	for i in rings.size() - 1:
		for k in AROUND:
			var a := TAU * k / AROUND
			var b := TAU * (k + 1) / AROUND
			var p: Array[Vector3] = []
			for corner: Vector2 in [Vector2(rings[i], a), Vector2(rings[i + 1], a), Vector2(rings[i + 1], b), Vector2(rings[i], b)]:
				var x := cos(corner.y) * corner.x
				var z := sin(corner.y) * corner.x
				p.append(Vector3(x, land(x, z), z))
			if maxf(maxf(p[0].y, p[1].y), maxf(p[2].y, p[3].y)) < -7.0:
				continue
			for t: Array in [[p[0], p[1], p[2]], [p[0], p[2], p[3]]]:
				var up := ((t[1] - t[0]) as Vector3).cross(t[2] - t[0]).normalized()
				var steep := absf(up.y)
				var high: float = (t[0].y + t[1].y + t[2].y) / 3.0
				tri(t[0], t[1], t[2], Vector3.UP, snow if high > 235.0 + 40.0 * noise.get_noise_2d(t[0].x, t[0].z) and steep > 0.5 else (moss if steep > 0.74 else rock).darkened(clampf(0.1 + 0.3 * noise.get_noise_3d(t[0].x * 3.0, t[0].y * 9.0, t[0].z * 3.0), 0.0, 0.35)))


func pine(at: Vector3, h: float) -> void:
	var xf := Transform3D(Basis(Vector3.UP, rng.randf() * TAU), at)
	var leaf := kind(Color("2f4a38").lerp(Color("4a5f38"), rng.randf()), GRASS_CODE)
	lathe(xf, [Vector2(h * 0.03, -1), Vector2(h * 0.02, h * 0.3)], [kind(Color("4a382a"), WOOD_CODE)], 4)
	for k in 3:
		lathe(xf, [Vector2(h * (0.2 - k * 0.05), h * (0.16 + k * 0.24)), Vector2(0, h * (0.54 + k * 0.23))], [leaf], 6, k * 0.5)


# --- a escola -----------------------------------------------------------------------------------------------------------------------------

func _school() -> void:
	road = rng.randf_range(-0.12, 0.2) if rng.randf() < 0.5 else PI + rng.randf_range(-0.2, 0.12)
	reach = rng.randf_range(72.0, 84.0)
	top = rng.randf_range(48.0, 74.0)
	stretch = [1.0, 1.3, 1.65][rng.randi() % 3]
	lowest = rng.randf_range(0.46, 0.7)
	_land()
	var count := int(rng.randi_range(8, 11) * lerpf(1.0, stretch, 0.6))
	_ring(count, reach * 0.8, top, 17.0, 27.0, 34.0, 62.0, 30.0, 0.0, TAU)
	# o patamar do lado do lago: uma segunda muralha, mais baixa, com jardins
	_ring(int(rng.randi_range(5, 7) * lerpf(1.0, stretch, 0.6)), reach * 1.24, top * lowest, 11.0, 17.0, 22.0, 36.0, 34.0, PI * 0.08, PI * 0.84)
	# a nave, com duas torres na testa
	var nave_long := reach * rng.randf_range(0.92, 1.08)
	var nave := Transform3D(Basis(Vector3.UP, rng.randf_range(-0.22, 0.22) + (0.0 if rng.randf() < 0.6 else PI)), Vector3(rng.randf_range(-0.3, 0.3) * reach * (stretch - 0.8), top, reach * 0.26))
	_nave(nave, nave_long, rng.randf_range(32.0, 38.0), 23.0)
	# a torre-mestra e a esfera de anéis
	var heart := Vector3(rng.randf_range(-0.42, 0.42) * reach * stretch, top, -reach * rng.randf_range(0.16, 0.34))
	var tall := rng.randf_range(104.0, 126.0)
	great_tower(heart, 11.5, tall, 8.0, 9)
	_emblem(heart, tall, rng.randi() % 4)
	if stretch > 1.2: # no monte comprido, a segunda grande torre responde do outro lado
		great_tower(Vector3(-signf(heart.x) * reach * stretch * rng.randf_range(0.4, 0.6), top, -reach * 0.1), 9.0, tall * rng.randf_range(0.62, 0.84), 8.0)
	# miolo: pátios fechados por alas e torres de alturas várias
	for i in int(rng.randi_range(6, 8) * stretch):
		var a := TAU * i / (7.0 * stretch) + rng.randf_range(-0.25, 0.25)
		var at := Vector3(cos(a) * reach * stretch * rng.randf_range(0.36, 0.56), top, sin(a) * reach * rng.randf_range(0.3, 0.5) - reach * 0.12)
		if at.distance_to(heart) < 20.0:
			continue
		if rng.randf() < 0.5:
			hall(Transform3D(Basis(Vector3.UP, a + rng.randf_range(-0.3, 0.3)), at), rng.randf_range(18.0, 30.0), rng.randf_range(24.0, 36.0), rng.randf_range(11.0, 14.0), 4.0, rng.randf_range(1.1, 1.5))
		else:
			great_tower(at, rng.randf_range(4.2, 6.4), rng.randf_range(48.0, 82.0), 4.0)
	_aqueduct()
	_fall()
	_landing()
	for _i in 3400 if wide_land else 260: # a mata, onde o chão deixa
		var a := rng.randf() * TAU
		var d := reach + 12.0 + 460.0 * pow(rng.randf(), 0.9) if wide_land else reach + rng.randf_range(6.0, 40.0)
		var x := cos(a) * d * stretch
		var z := sin(a) * d
		var y := land(x, z)
		if y > 2.0 and y < 130.0 and absf(land(x + 3.0, z) - y) + absf(land(x, z + 3.0) - y) < 5.5:
			pine(Vector3(x, y, z), rng.randf_range(9.0, 19.0))


## Uma muralha de alas entre torres, em volta do monte.
func _ring(count: int, far: float, base: float, low: float, high: float, tower_low: float, tower_high: float, deep: float, from: float, span: float) -> void:
	var spots: Array[Vector3] = []
	var open := span > TAU - 0.01
	for i in count:
		var a := from + span * i / (count if open else count - 1) + rng.randf_range(-0.09, 0.09)
		var d := far * rng.randf_range(0.93, 1.05)
		spots.append(Vector3(cos(a) * d * stretch, base, sin(a) * d))
	for i in count:
		var fat := rng.randf() < 0.35
		great_tower(spots[i], rng.randf_range(6.4, 8.2) if fat else rng.randf_range(4.2, 5.8), rng.randf_range(tower_low, tower_high) * (0.8 if fat else 1.0), deep)
		if not open and i == count - 1:
			break
		var next := spots[(i + 1) % count]
		var gap := spots[i].distance_to(next)
		var yaw := -atan2(next.z - spots[i].z, next.x - spots[i].x)
		hall(Transform3D(Basis(Vector3.UP, yaw), (spots[i] + next) / 2), gap - 4.0, rng.randf_range(low, high), rng.randf_range(11.0, 14.0), deep, rng.randf_range(0.75, 1.2))


## A nave: corpo alto, naves laterais, arcobotantes, a testa com a rosácea e as duas torres.
func _nave(xf: Transform3D, long: float, high: float, wide: float) -> void:
	hall(xf, long, high, wide, 6.0, 0.95, lime)
	for side: float in [-1.0, 1.0]:
		var aisle := xf * Transform3D(Basis() if side > 0 else Basis(Vector3.UP, PI), Vector3(0, 0, side * (wide / 2 + 4.5)))
		box(aisle * Transform3D(Basis(), Vector3(0, high * 0.2, 0)), Vector3(long, high * 0.4, 9.0), stone)
		facade(aisle * Transform3D(Basis(), Vector3(0, 0, 4.5)), long, high * 0.4)
		quad(aisle * Vector3(-long / 2, high * 0.4, 5.0), aisle * Vector3(long / 2, high * 0.4, 5.0), aisle * Vector3(long / 2, high * 0.56, -4.6), aisle * Vector3(-long / 2, high * 0.56, -4.6), aisle.basis * Vector3(0, 1, 0.4), slate)
		var props := int(long / 9.0)
		for i in props + 1: # arcobotante
			var x := -long / 2 + long * i / props
			box(aisle * Transform3D(Basis(), Vector3(x, high * 0.34, 5.6)), Vector3(1.4, high * 0.68, 2.4), stone)
			_needle(aisle * Transform3D(Basis(), Vector3(x, high * 0.7, 5.6)), 1.0, 7.0)
			for s in 5:
				var t := s / 5.0
				var u := (s + 1) / 5.0
				var p := Vector3(x, high * (0.6 + 0.26 * sin(t * PI / 2)), lerpf(5.4, -4.4, t))
				var q := Vector3(x, high * (0.6 + 0.26 * sin(u * PI / 2)), lerpf(5.4, -4.4, u))
				box(aisle * Transform3D(Basis(Vector3.RIGHT, atan2(q.y - p.y, p.z - q.z)), (p + q) / 2), Vector3(0.9, 1.0, p.distance_to(q) + 0.3), lime)
	for end: float in [-1.0, 1.0]:
		var front := xf * Transform3D(Basis(Vector3.UP, end * PI / 2), Vector3(end * (long / 2 + 0.3), 0, 0))
		var heart := front * Vector3(0, high * 0.74, 0.3)
		var r := wide * 0.27
		var petals := rng.randi_range(8, 14)
		for k in petals * 2:
			var a := TAU * k / (petals * 2)
			var b := TAU * (k + 1) / (petals * 2)
			var va := front.basis * Vector3(cos(a), sin(a), 0)
			var vb := front.basis * Vector3(cos(b), sin(b), 0)
			tri(heart, heart + va * r * 0.55, heart + vb * r * 0.55, front.basis.z, [Color("ffd98a"), Color("e98f5a")][k % 2], true)
			quad(heart + va * r * 0.6, heart + vb * r * 0.6, heart + vb * r, heart + va * r, front.basis.z, [Color("7fb8d8"), Color("4f7fc0"), Color("e9b45a"), Color("c0605a")][k % 4], true)
			quad(heart + va * r, heart + vb * r, heart + vb * r * 1.18 + front.basis.z * 0.5, heart + va * r * 1.18 + front.basis.z * 0.5, front.basis.z, lime)
		for s: float in [-1.0, 1.0]:
			great_tower(front * Vector3(s * (wide / 2 + 3.0), 0, 1.0), 5.6, high * rng.randf_range(1.7, 2.1), 6.0, 1 if end > 0 else 0)


## O sinal da escola no alto da torre-mestra, cada uma com o seu: a esfera de anéis, a coroa de pedras soltas, a roda de vento ou a chama guardada.
func _emblem(foot: Vector3, tall: float, style: int) -> void:
	var peak := foot + Vector3.UP * tall
	match style:
		0:
			_rings(peak + Vector3.UP * 17.0, 17.0)
		1: # lascas do próprio monte, que ficaram no ar
			for i in 16:
				var a := TAU * i / 16
				var big := rng.randf_range(2.0, 5.2)
				lathe(Transform3D(Basis.from_euler(Vector3(rng.randf_range(-0.3, 0.3), a, rng.randf_range(-0.3, 0.3))), peak + Vector3(cos(a) * 19.0, rng.randf_range(-7.0, 9.0), sin(a) * 19.0)),
					[Vector2(0, -big * 1.7), Vector2(big * 0.62, -big * 0.2), Vector2(big * 0.5, big * 0.35), Vector2(0, big * 0.8)], [stone, lime, stone], 6)
				lathe(Transform3D(Basis(), peak + Vector3(cos(a) * 15.0, 4.0 + sin(a * 3.0) * 4.0, sin(a) * 15.0)), [Vector2(0, -0.9), Vector2(0.6, 0), Vector2(0, 0.9)], [Color("ffe6a6")], 5, 0.0, true)
		2: # quatro rodas de pano, uma para cada vento
			for i in 4:
				var out := Vector3(cos(PI / 2 * i + 0.4), 0, sin(PI / 2 * i + 0.4))
				wheel(Transform3D(Basis.looking_at(-out, Vector3.UP), peak - Vector3.UP * 15.0 + out * 14.5), 10.5, 10, kind([Color("a8453f"), Color("d9c9a0")][i % 2], Detail.FABRIC), metal)
				box(Transform3D(Basis.looking_at(-out, Vector3.UP), peak - Vector3.UP * 15.0 + out * 11.0), Vector3(1.0, 1.0, 7.0), stone)
		_: # a chama, numa gaiola de hastes que se fecha em cima
			for i in 9:
				var a := TAU * i / 9
				var last := Vector3.ZERO
				for s in 9:
					var t := s / 8.0
					var p := peak + Vector3(cos(a + t * 1.2), 0, sin(a + t * 1.2)) * (11.0 * sin(PI * (0.3 + t * 0.7)) + 0.4) + Vector3.UP * (t * 44.0)
					if s > 0:
						box(Transform3D(Basis.looking_at(p - last, Vector3.RIGHT), (p + last) / 2), Vector3(0.8, 0.8, p.distance_to(last) + 0.4), metal)
					last = p
			lathe(Transform3D(Basis(), peak + Vector3.UP * 19.0), [Vector2(0, -6), Vector2(4.2, 0), Vector2(3.0, 6), Vector2(0, 15)], [Color("ff9a4a"), Color("ffc864"), Color("ffe6a6")], 8, 0.0, true)


## A esfera de anéis que gira em volta do alto da torre-mestra, solta no ar: o sinal da escola, visto de longe.
func _rings(heart: Vector3, r: float) -> void:
	for i in 3:
		var tilt := Basis.from_euler(Vector3(0.5 + i * 0.95 + rng.randf_range(-0.2, 0.2), i * 1.1, i * 0.7))
		var big := r * (1.0 - i * 0.13)
		const N := 56
		for k in N:
			var a := TAU * k / N
			var b := TAU * (k + 1) / N
			var ca := tilt * Vector3(cos(a), 0, sin(a))
			var cb := tilt * Vector3(cos(b), 0, sin(b))
			var up := tilt * Vector3.UP * 0.75
			for face: Array in [[1.0, 1.0], [0.94, -1.0]]:
				quad(heart + ca * big * face[0] - up, heart + cb * big * face[0] - up, heart + cb * big * face[0] + up, heart + ca * big * face[0] + up, ca * face[1], metal)
			for s: float in [-1.0, 1.0]:
				quad(heart + ca * big + up * s, heart + cb * big + up * s, heart + cb * big * 0.94 + up * s, heart + ca * big * 0.94 + up * s, up * s, metal.lightened(0.1))
			if k % 7 == 0:
				lathe(Transform3D(tilt, heart + ca * big), [Vector2(0, -1.3), Vector2(1.0, 0), Vector2(0, 1.3)], [Color("ffe6a6")], 6, 0.0, true)


## O aqueduto de dois andares de arcos: o caminho de quem chega a pé.
func _aqueduct() -> void:
	var way := Vector3(cos(road), 0, sin(road))
	var from := way * reach * stretch * 0.84
	var long := 215.0
	var y := top - 5.0
	var yaw := Basis(Vector3.UP, -road)
	const SPAN := 15.0
	var n := int(long / SPAN)
	for i in n + 1:
		var at := from + way * SPAN * i
		var ground := land(at.x, at.z) - 3.0
		var tall := y - 3.0 - ground
		if tall > 0.0:
			box(Transform3D(yaw, Vector3(at.x, ground + tall / 2, at.z)), Vector3(3.6, tall, 8.0), stone)
			box(Transform3D(yaw, Vector3(at.x, ground + minf(tall, 16.0) / 2, at.z)), Vector3(5.2, minf(tall, 16.0), 10.0), stone)
		if i == n:
			break
		for tier in 2:
			var crown := y - 2.4 - tier * 25.0
			if crown - 8.0 < ground and tier == 1:
				continue
			for s in 8:
				var a := PI * s / 8
				var b := PI * (s + 1) / 8
				var p := at + way * (SPAN / 2 - cos(a) * (SPAN / 2 - 1.6)) + Vector3.UP * (crown - 6.0 + sin(a) * 6.0 - at.y)
				var q := at + way * (SPAN / 2 - cos(b) * (SPAN / 2 - 1.6)) + Vector3.UP * (crown - 6.0 + sin(b) * 6.0 - at.y)
				var side := yaw * Vector3(0, 0, 3.4)
				var lid := crown + 1.6
				quad(p - side, q - side, q + side, p + side, Vector3.DOWN, stone)
				for sign: float in [-1.0, 1.0]:
					quad(p + side * sign, q + side * sign, Vector3(q.x, lid, q.z) + side * sign, Vector3(p.x, lid, p.z) + side * sign, side * sign, lime if tier == 0 else stone)
			box(Transform3D(yaw, at + way * SPAN / 2 + Vector3.UP * (crown + 1.7 - at.y)), Vector3(SPAN, 0.8, 8.0), lime)
		for sign: float in [-1.0, 1.0]:
			box(Transform3D(yaw, at + way * SPAN / 2 + yaw * Vector3(0, 0, sign * 3.7) + Vector3.UP * (y + 0.6)), Vector3(SPAN, 1.5, 0.5), stone)
			var lamp := at + yaw * Vector3(0, 0, sign * 3.7) + Vector3.UP * (y + 4.0)
			_needle(Transform3D(yaw, lamp - Vector3.UP * 3.2), 0.4, 3.0)
			lantern(lamp, 1.2, Color("ffd27a"))
	for sign: float in [-1.0, 1.0]: # a casa do portão, na outra margem
		great_tower(from + way * (long + 4.0) + yaw * Vector3(0, 0, sign * 9.0) + Vector3.UP * (y - 3.0), 4.6, 30.0, 30.0)
	hall(Transform3D(yaw * Basis(Vector3.UP, PI / 2), from + way * (long + 4.0) + Vector3.UP * (y + 9.0)), 14.0, 9.0, 8.0, 0.0)


## A água que corre por baixo da escola e sai de um arco no penhasco.
func _fall() -> void:
	var a := PI * rng.randf_range(0.36, 0.64)
	var out := Vector3(cos(a), 0, sin(a))
	var side := Vector3(-out.z, 0, out.x)
	var white := Color("dcecf2")
	var start := reach
	var reachout := 26.0
	while land(out.x * start, out.z * start) > top * 0.44:
		start += 1.0
	var y0 := land(out.x * start, out.z * start) + 4.0
	while land(out.x * (start + reachout), out.z * (start + reachout)) > -3.0:
		reachout += 1.0
	for lane in 5:
		var last := Vector3.ZERO
		for i in 15:
			var t := i / 14.0
			var p := out * (start + reachout * t + rng.randf_range(0.0, 0.8)) + side * (lane - 2.0) * (2.3 + t * 1.5)
			p.y = maxf(land(p.x, p.z) + 2.4, lerpf(y0, -2.0, pow(t, 1.8)) if t < 1.0 else -2.0)
			if i > 0:
				var w := side * (1.3 + t * 0.9)
				quad(last - w, last + w, p + w, p - w, out + Vector3.UP * 0.4, white.darkened(rng.randf() * 0.16))
			last = p
	for s in 9:
		var p := PI * s / 9
		var q := PI * (s + 1) / 9
		var mouth := out * (start + 1.5) + Vector3.UP * (y0 - 1.0)
		quad(mouth + side * cos(p) * 7.0 + Vector3.UP * sin(p) * 9.0, mouth + side * cos(q) * 7.0 + Vector3.UP * sin(q) * 9.0, mouth + side * cos(q) * 9.0 + Vector3.UP * sin(q) * 11.4, mouth + side * cos(p) * 9.0 + Vector3.UP * sin(p) * 11.4, out, lime)
		tri(mouth - out + Vector3.UP * 2.0, mouth - out + side * cos(p) * 7.0 + Vector3.UP * sin(p) * 9.0, mouth - out + side * cos(q) * 7.0 + Vector3.UP * sin(q) * 9.0, out, Color("14181b"))


## O cais: casa dos barcos ao pé do penhasco e a escada de lanternas que sobe em voltas.
func _landing() -> void:
	var a := PI * (0.24 if rng.randf() < 0.5 else 0.76)
	var out := Vector3(cos(a), 0, sin(a))
	var yaw := Basis(Vector3.UP, -a)
	var shore := reach
	while land(out.x * shore, out.z * shore) > -1.0:
		shore += 1.0
	var foot := out * (shore + 6.0)
	box(Transform3D(yaw, foot + Vector3.UP * -1.0), Vector3(34.0, 5.0, 26.0), stone)
	hall(Transform3D(yaw, foot + Vector3.UP * 1.5 - out * 4.0), 20.0, 9.0, 12.0, 4.0, 1.3)
	great_tower(foot + yaw * Vector3(-4, 1.5, 11), 3.2, 20.0, 5.0, 0)
	for i in 5:
		lantern(foot + yaw * Vector3(16.5, 3.4, -11.0 + i * 5.5), 1.4, Color("ffd27a"))
	var side := Vector3(-out.z, 0, out.x)
	for i in 34:
		var t := i / 33.0
		var swing := sin(t * PI * 3.0) * 13.0
		var d := lerpf(shore - 8.0, shore - 54.0, t)
		var p := out * d + side * swing
		var y := maxf(land(p.x, p.z), lerpf(3.0, top * 0.95, t) - 6.0)
		box(Transform3D(yaw, Vector3(p.x, y - 1.5, p.z)), Vector3(3.6, 5.0, 5.0), stone)
		if i % 3 == 0:
			lantern(Vector3(p.x, y + 3.2, p.z), 1.1, Color("ffd27a"))
