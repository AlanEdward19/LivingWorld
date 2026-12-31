extends RefCounted
## #1374: a cidade da introdução: o mesmo vale em quatro épocas (tendas, vila, cidade, futuro), com gente na rua e um poder em cada uma.
## Os prédios de uma época sobem enquanto os da anterior descem. `AGES` é a tabela: mudar uma época é mudar uma linha.

const Pen := preload("res://Scenes/intro/intro_pen.gd")
const GROUND := 230.0
const FIRST := 4.6 ## quando a primeira época já está de pé
const STEP := 1.75 ## segundos de cada época
## céu de cima e de baixo, morros, prédios, luz das janelas, altura mínima e máxima, largura, vão, e a forma do telhado
const AGES := [
	{"sky": [Color("5b3f9a"), Color("ff9d6e")], "hill": Color("8a4a78"), "wall": Color("4b2a5c"), "lit": Color("ffcf66"), "tall": [44, 84], "wide": [70, 104], "gap": 74, "roof": "tent"},
	{"sky": [Color("1f8fb3"), Color("bdf0df")], "hill": Color("4fb3a5"), "wall": Color("14607f"), "lit": Color("ffe08a"), "tall": [80, 170], "wide": [62, 104], "gap": 14, "roof": "gable"},
	{"sky": [Color("3b2a86"), Color("ff7d6b")], "hill": Color("8a3f86"), "wall": Color("33246f"), "lit": Color("ffd061"), "tall": [150, 360], "wide": [64, 116], "gap": 10, "roof": "flat"},
	{"sky": [Color("17153a"), Color("6a4fd0")], "hill": Color("3d349c"), "wall": Color("211c5c"), "lit": Color("6fe3dc"), "tall": [230, 520], "wide": [46, 92], "gap": 26, "roof": "spire"},
]

const SHIRTS := [Color("ff8f6b"), Color("ffd27a"), Color("7fe0d4"), Color("b9a4ff"), Color("fff4d6")]

var _rows: Array = [] ## por época: [x, largura, altura, sorte]
var _walkers: Array[Vector3] = [] ## x de partida, passo, tamanho


func _init() -> void:
	var rng := RandomNumberGenerator.new()
	rng.seed = 74
	for age: Dictionary in AGES:
		var row: Array = []
		for side in [-1, 1]:
			var x := 118.0
			while x < 1500.0:
				var wide := rng.randf_range(age.wide[0], age.wide[1])
				var tall := rng.randf_range(age.tall[0], age.tall[1]) * clampf(x / 420.0, 0.62, 1.0) # a casa do meio respira
				row.append([side * (x + wide * 0.5), wide, tall, rng.randf()])
				x += wide + age.gap * rng.randf_range(0.5, 1.4)
		_rows.append(row)
	for i in 16:
		var way := -1.0 if i % 2 == 0 else 1.0
		_walkers.append(Vector3(rng.randf_range(-1000, 1000), way * rng.randf_range(26, 48), rng.randf_range(0.8, 1.05)))


## O quanto a época `i` está de pé (0 a 1).
static func standing(i: int, at: float) -> float:
	var up := 1.0 if i == 0 else smoothstep(FIRST + STEP * i, FIRST + STEP * i + 0.7, at)
	var down := 0.0 if i == AGES.size() - 1 else smoothstep(FIRST + STEP * (i + 1) - 0.1, FIRST + STEP * (i + 1) + 0.6, at)
	return up * (1.0 - down)


static func _mix(at: float, key: String, slot := -1) -> Color:
	var out: Color = AGES[0][key] if slot < 0 else AGES[0][key][slot]
	for i in range(1, AGES.size()):
		out = out.lerp(AGES[i][key] if slot < 0 else AGES[i][key][slot], smoothstep(FIRST + STEP * i - 0.1, FIRST + STEP * i + 0.7, at))
	return out


## `zoom` leva a medida da cidade à tela; `focus` é o ponto dela no meio da tela.
func paint(on: Control, at: float, size: Vector2, focus: Vector2, zoom: float, show: float, crowd := 1.0) -> void:
	var sky := [_mix(at, "sky", 0), _mix(at, "sky", 1)]
	Pen.fade(on, Pen.box(0, 0, size.x, size.y), sky, 0.0, size.y * 0.75, show)
	var half := size.x * 0.5 / zoom + 160.0
	var here := func(depth: float) -> void: on.draw_set_transform(size * 0.5 - focus * zoom * depth, 0.0, Vector2.ONE * zoom)
	here.call(0.35)
	_heavens(on, at, show)
	here.call(0.6)
	_hills(on, _mix(at, "sky", 1).lerp(_mix(at, "hill"), 0.55), 120.0, 90.0, 0.0031, half, show, focus, 0.6)
	here.call(1.0)
	_hills(on, _mix(at, "hill"), 180.0, 50.0, 0.0052, half, show, focus, 1.0)
	_powers(on, at, show)
	for i in AGES.size():
		var up := standing(i, at)
		if up > 0.0:
			for b: Array in _rows[i]:
				if absf(b[0] - focus.x) < half:
					_building(on, AGES[i], b, up, show)
	var floor_of := _mix(at, "wall").darkened(0.25)
	on.draw_colored_polygon(Pen.box(focus.x - half, GROUND, half * 2.0, 900.0), Color(floor_of, show))
	for i in _walkers.size():
		var w := _walkers[i]
		var x := wrapf(w.x + w.y * at, -1000.0, 1000.0)
		if absf(x) > 100.0 and absf(x - focus.x) < half:
			walker(on, Vector2(x, GROUND + 34.0 * w.z), 46.0 * w.z, at * 7.0 + w.x, signf(w.y), Color(SHIRTS[i % SHIRTS.size()], show * crowd))


## O sol que desce, a lua que sobe e, no futuro, outro mundo no céu.
func _heavens(on: Control, at: float, show: float) -> void:
	var t := inverse_lerp(FIRST, FIRST + STEP * 3.4, at)
	on.draw_circle(Vector2(lerpf(-560, 420, t), -250.0 + 620.0 * pow(t - 0.35, 2.0) * 1.6), 46.0, Color(Color("fff0b8"), show * (1.0 - smoothstep(0.62, 0.85, t))))
	var late := standing(3, at) * show
	if late > 0.0:
		for i in 60:
			on.draw_circle(Vector2(fmod(i * 331.7, 1800.0) - 900.0, fmod(i * 97.3, 460.0) - 460.0), 1.6, Color(1, 1, 1, late * 0.8))
		on.draw_circle(Vector2(-430, -240), 92.0, Color(Color("ff8f6b"), late))
		on.draw_circle(Vector2(-404, -222), 78.0, Color(Color("c04d7d"), late))


func _hills(on: Control, color: Color, y: float, swing: float, rate: float, half: float, show: float, focus: Vector2, depth: float) -> void:
	var from := focus.x * depth - half
	var points := PackedVector2Array([Vector2(from, 1200.0)])
	for i in 49:
		var x := from + half * 2.0 * i / 48.0
		points.append(Vector2(x, y - swing * (0.6 + 0.6 * sin(x * rate + depth * 5.0) + 0.25 * sin(x * rate * 2.7))))
	points.append(Vector2(from + half * 2.0, 1200.0))
	on.draw_colored_polygon(points, Color(color, show))


func _building(on: Control, age: Dictionary, b: Array, up: float, show: float) -> void:
	var x: float = b[0]
	var w: float = b[1] * 0.5
	var h: float = b[2]
	var base := GROUND + h * 1.3 * (1.0 - up) # sobe do chão, que é desenhado depois
	var top := base - h
	var wall := Color(age.wall.lerp(age.hill, b[3] * 0.3), show)
	var shape: PackedVector2Array
	match age.roof:
		"tent": shape = [Vector2(x - w, base), Vector2(x - 4, top), Vector2(x + 4, top), Vector2(x + w, base)]
		"gable": shape = [Vector2(x - w, base), Vector2(x - w, top + w * 0.9), Vector2(x, top), Vector2(x + w, top + w * 0.9), Vector2(x + w, base)]
		"spire": shape = [Vector2(x - w, base), Vector2(x - w * 0.55, top + h * 0.3), Vector2(x, top), Vector2(x + w * 0.55, top + h * 0.3), Vector2(x + w, base)]
		_: shape = Pen.box(x - w, top, w * 2.0, h)
	on.draw_colored_polygon(shape, wall)
	var lit := Color(age.lit, show * up)
	match age.roof:
		"tent": on.draw_colored_polygon(PackedVector2Array([Vector2(x - 9, base), Vector2(x, base - h * 0.5), Vector2(x + 9, base)]), lit)
		"spire":
			for i in 4:
				var y := top + h * (0.36 + i * 0.15)
				on.draw_line(Vector2(x - w * 0.4, y), Vector2(x + w * 0.4, y), Color(lit, lit.a * 0.75), 3.0)
		_:
			var floors := int(h / 38.0)
			for r in floors:
				for c in 3:
					if fmod(b[3] * 91.0 + r * 3.7 + c * 5.3, 1.0) > 0.45:
						on.draw_rect(Rect2(x + (c - 1) * w * 0.56 - 5.0, base - 24.0 - r * 36.0, 10.0, 15.0), lit)


## Um poder por época: o fogo que alguém chama, o feitiço na torre, quem voa sobre os prédios e a porta para outro mundo.
func _powers(on: Control, at: float, show: float) -> void:
	var fire := standing(0, at) * show
	if fire > 0.0:
		for i in 60:
			var t := fmod(i * 0.137 + at * 0.6, 1.0)
			on.draw_circle(Vector2(-300.0 + sin(i * 2.4 + t * 5.0) * 46.0 * (1.0 - t), GROUND - 14.0 - t * 330.0), 17.0 * (1.0 - t) + 1.5, Color(Color("ffd061").lerp(Color("ff5a4c"), t), fire * (1.0 - t)))
	var spell := standing(1, at) * show
	if spell > 0.0:
		for i in 150:
			var t := i / 150.0
			var spot := Vector2(330, -130) + Vector2.from_angle(t * 14.0 - at * 3.0) * (14.0 + t * 250.0) * Vector2(1.0, 0.55)
			on.draw_circle(spot, 9.0 * (1.0 - t) + 2.5, Color(Color("fffbe9").lerp(Color("7d5be0"), t), spell * (1.0 - t * 0.6)))
	var flight := standing(2, at) * show
	if flight > 0.0:
		var t := inverse_lerp(FIRST + STEP * 2.0 + 0.1, FIRST + STEP * 3.0 + 0.5, at)
		var path := func(k: float) -> Vector2: return Vector2(lerpf(-900, 900, k), -150.0 - 170.0 * sin(k * PI))
		for i in 30:
			on.draw_line(path.call(t - i * 0.009), path.call(t - (i + 1) * 0.009), Color(Color("ffe08a"), flight * (1.0 - i / 30.0) * 0.8), 9.0 * (1.0 - i / 30.0) + 1.0)
		var head: Vector2 = path.call(t)
		var way: float = (path.call(t + 0.01) - head).angle()
		on.draw_line(head, head - Vector2.from_angle(way) * 34.0, Color(Pen.SHADE, flight), 11.0)
		on.draw_circle(head + Vector2.from_angle(way) * 8.0, 8.0, Color(Pen.SHADE, flight))
	var gate := standing(3, at) * show
	var open := smoothstep(FIRST + STEP * 3.0 + 0.2, FIRST + STEP * 3.0 + 1.2, at)
	if gate > 0.0 and open > 0.03: # antes disso seria só um risco
		Pen.fade(on, Pen.arch(400, 40.0, 190.0 * open + 1.0, 300.0), Pen.CORAL, -260, 40, gate * 0.9)
		Pen.fade(on, Pen.arch(400, 40.0, 160.0 * open + 1.0, 278.0), Pen.TEAL, -238, 40, gate)
		on.draw_circle(Vector2(400, -120), 30.0 * open, Color(Color("fffbe9"), gate))


## Gente andando: cabeça, corpo e pernas que se alternam.
static func walker(on: Control, foot: Vector2, tall: float, step: float, way: float, color: Color) -> void:
	var hip := foot - Vector2(0, tall * 0.42)
	for leg in [0.0, PI]:
		on.draw_line(hip, foot + Vector2(sin(step + leg) * tall * 0.17 * way, -maxf(cos(step + leg), 0.0) * tall * 0.07), color, tall * 0.11)
	on.draw_line(hip + Vector2(0, tall * 0.04), hip - Vector2(0, tall * 0.28), color, tall * 0.24)
	on.draw_line(hip - Vector2(0, tall * 0.26), hip + Vector2(sin(step) * tall * 0.16, -tall * 0.02), color, tall * 0.08)
	on.draw_circle(hip - Vector2(-way * tall * 0.02, tall * 0.44), tall * 0.12, color)
