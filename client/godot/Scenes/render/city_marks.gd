extends RefCounted
## #1505: os marcos da cidade grande: o laboratório com o anel, o museu do herói, a estação, o aeroporto, o estádio, a penitenciária, a siderúrgica... Cada um inteiro, com a sua
## silhueta. Como em `country_front.gd`, o que o prédio é sai do nome do tipo que o cenário escreve: quem cria a sua cidade no criador ganha o mesmo só com o nome.
## As peças saem da bancada de `country_kit.gd`: x ao longo da frente, z para a rua, y = 0 no chão; a planta e a altura são as do motor.

const Kit := preload("res://Scenes/render/country_kit.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")

## palavras do nome (todas têm de estar nele) -> peça. A primeira que serve vale.
const NAMES := [
	["torre de controle", "control"], ["torre do aeródromo", "control"], ["farol da", "lighthouse"], ["torre de vigia", "watch"], ["penitenciária", "prison"], ["presídio", "prison"], ["terminal", "terminal"], ["hangar", "hangar"],
	["instituto", "lab"], ["laboratório", "lab"], ["museu do", "museum"], ["estádio", "stadium"], ["estação das", "station"], ["estação central", "station"],
	["tribunal", "court"], ["siderúrgica", "steel"], ["usina", "power"], ["montadora", "works"], ["fábrica de espelhos", "mirrors"], ["câmara fria", "cold"],
	["depósito de trens", "depot"], ["quiosque", "kiosk"], ["mirante", "lookout"], ["clube de remo", "boats"], ["centro de treino", "training"], ["observatório", "weather"],
	["brinquedos", "toys"], ["central de polícia", "police"], ["polícia", "police"], ["igreja do relógio", "steeple"], ["igreja", "steeple"],
]
const KINDS := ["control", "lighthouse", "watch", "prison", "terminal", "hangar", "lab", "museum", "stadium", "station", "court", "steel", "power", "works", "mirrors", "cold", "depot", "kiosk", "lookout", "boats",
	"training", "weather", "toys", "police", "steeple"]
const WHITE := Color("e9ecec")
const STONE := Color("cfc6b2")
const STEEL := Color("9aa4a9")
const DARK := Color("2b3136")
const GOLD := Color("d9a63a")
const RED := Color("b32a20")
const GREY := Color("8b8f90")
const BRICK := Color("8a4b3c")


## A peça deste nome, ou "".
static func of(name: String) -> String:
	var said := name.to_lower()
	for entry in NAMES:
		if entry[0] in said:
			return entry[1]
	return ""


static func draw(kit: Kit, it: Dictionary) -> void:
	kit.plot()
	match String(it.kind):
		"control": _control(kit)
		"lighthouse": _lighthouse(kit)
		"watch": _watch(kit)
		"prison": _prison(kit, it.name)
		"terminal": _terminal(kit, it.name)
		"hangar": _hangar(kit)
		"lab": _lab(kit, it.name)
		"museum": _museum(kit, it.name)
		"stadium": _stadium(kit, it.name)
		"station": _station(kit, it.name)
		"court": _court(kit, it.name)
		"steel": _steel(kit, it.name)
		"power": _power(kit)
		"works": _works(kit, it.name, Color("dfe3e4"), Color("1f5fa8"))
		"mirrors": _mirrors(kit, it.name)
		"cold": _cold(kit, it.name)
		"depot": _depot(kit)
		"kiosk": _kiosk(kit)
		"lookout": _lookout(kit)
		"boats": _boats(kit, it.name)
		"training": _training(kit, it.name)
		"weather": _weather(kit)
		"toys": _toys(kit, it.name)
		"police": _police(kit, it.name)
		"steeple": _steeple(kit, it.name)


# --- peças repetidas ----------------------------------------------------------

## Um corpo de prédio: a caixa, a platibanda e uma faixa de vidro por andar nas quatro paredes (`step` > 0: montantes).
static func _body(kit: Kit, size: Vector3, at: Vector3, wall: Color, floors: int, step := 1.6, glass := 0.5, kind := 0) -> void:
	kit.box(size, at + Vector3(0, size.y / 2.0, 0), wall, kind)
	kit.box(Vector3(size.x + 0.16, 0.2, size.z + 0.16), at + Vector3(0, size.y + 0.02, 0), wall.darkened(0.2))
	if floors <= 0:
		return
	var story := size.y / floors
	for level in floors:
		var y := at.y + (level + 0.55) * story
		_pane(kit, Vector3(size.x - 0.8, story * glass, 0.05), Vector3(at.x, y, at.z + size.z / 2.0 + 0.01))
		_pane(kit, Vector3(size.x - 0.8, story * glass, 0.05), Vector3(at.x, y, at.z - size.z / 2.0 - 0.01))
		_pane(kit, Vector3(0.05, story * glass, size.z - 0.8), Vector3(at.x + size.x / 2.0 + 0.01, y, at.z))
		_pane(kit, Vector3(0.05, story * glass, size.z - 0.8), Vector3(at.x - size.x / 2.0 - 0.01, y, at.z))
	if step <= 0.0:
		return
	var tall := size.y - story * 0.2
	for i in int(size.x / step) + 1:
		var x := at.x - size.x / 2.0 + (i + 0.5) * size.x / (int(size.x / step) + 1)
		for s: float in [-1.0, 1.0]:
			kit.box(Vector3(0.12, tall, 0.14), Vector3(x, at.y + tall / 2.0, at.z + s * (size.z / 2.0 + 0.05)), wall)
	for i in int(size.z / step) + 1:
		var z := at.z - size.z / 2.0 + (i + 0.5) * size.z / (int(size.z / step) + 1)
		for s: float in [-1.0, 1.0]:
			kit.box(Vector3(0.14, tall, 0.12), Vector3(at.x + s * (size.x / 2.0 + 0.05), at.y + tall / 2.0, z), wall)


static func _pane(kit: Kit, size: Vector3, at: Vector3, turn := Vector3.ZERO) -> void:
	kit.glass.append([kit.base * kit.here * Transform3D(Basis.from_euler(turn * PI / 180.0), at), size])


## Cobertura em arco de eixo x (`long`), vão z. `ends` fecha as pontas.
static func _vault(kit: Kit, long: float, span: float, rise: float, at: Vector3, color: Color, ends: Variant = null, parts := 12) -> void:
	for i in parts:
		var a := PI * i / parts
		var b := PI * (i + 1) / parts
		var p := Vector3(0, sin(a) * rise, -cos(a) * span / 2.0)
		var q := Vector3(0, sin(b) * rise, -cos(b) * span / 2.0)
		var half := Vector3(long / 2.0, 0, 0)
		var out := Vector3(0, sin((a + b) / 2.0) * span, -cos((a + b) / 2.0) * rise).normalized()
		kit.quad(at + p - half, at + p + half, at + q + half, at + q - half, out, color)
		kit.quad(at + p * 0.97 - half, at + p * 0.97 + half, at + q * 0.97 + half, at + q * 0.97 - half, -out, color.darkened(0.3))
		if ends != null:
			for s: float in [-1.0, 1.0]:
				kit.tri(at + half * s, at + p + half * s, at + q + half * s, Vector3(s, 0, 0), ends)


## Um anel deitado de tubo.
static func _ring(kit: Kit, radius: Vector2, thick: float, at: Vector3, color: Color, sides := 28) -> void:
	for i in sides:
		var a := TAU * i / sides
		var b := TAU * (i + 1) / sides
		kit.bar(at + Vector3(cos(a) * radius.x, 0, sin(a) * radius.y), at + Vector3(cos(b) * radius.x, 0, sin(b) * radius.y), thick, color)


## O nome em letras grandes de frente para a rua, com a tabuleta atrás.
static func _name(kit: Kit, name: String, wide: float, tall: float, at: Vector3, board: Variant = null, color := Color("fbf6e6")) -> void:
	if board != null:
		kit.box(Vector3(wide + 0.5, tall * 1.5, 0.14), at - Vector3(0, 0, 0.08), board)
	kit.sign_text(name.to_upper(), wide, tall, at + Vector3(0, 0, 0.02), color)


static func _door(kit: Kit, z: float, wide := 1.6, color := DARK) -> void:
	kit.box(Vector3(wide + 0.24, 1.9, 0.12), Vector3(kit.door, 0.95, z + 0.02), color)
	_pane(kit, Vector3(wide, 1.7, 0.06), Vector3(kit.door, 0.88, z + 0.1))
	kit.box(Vector3(0.05, 1.7, 0.1), Vector3(kit.door, 0.88, z + 0.12), color)


## Uma pessoa de estátua, correndo, de `tall` unidades.
static func _runner(kit: Kit, at: Vector3, tall: float, color: Color) -> void:
	var t := tall / 1.8
	kit.bar(at + Vector3(0, 0.95, 0) * t, at + Vector3(0.28, 1.5, 0) * t, 0.3 * t, color) # o tronco inclinado para a frente
	kit.dome(0.13 * t, 0.16 * t, at + Vector3(0.38, 1.62, 0) * t, color)
	kit.dome(0.13 * t, -0.14 * t, at + Vector3(0.38, 1.62, 0) * t, color)
	kit.bar(at + Vector3(0, 0.95, 0.08) * t, at + Vector3(0.42, 0.75, 0.08) * t, 0.17 * t, color)
	kit.bar(at + Vector3(0.42, 0.75, 0.08) * t, at + Vector3(0.28, 0.35, 0.08) * t, 0.14 * t, color)
	kit.bar(at + Vector3(0, 0.95, -0.08) * t, at + Vector3(-0.3, 0.55, -0.08) * t, 0.17 * t, color)
	kit.bar(at + Vector3(-0.3, 0.55, -0.08) * t, at + Vector3(-0.75, 0.5, -0.08) * t, 0.14 * t, color)
	kit.bar(at + Vector3(0.24, 1.42, 0.17) * t, at + Vector3(-0.1, 1.2, 0.24) * t, 0.11 * t, color)
	kit.bar(at + Vector3(-0.1, 1.2, 0.24) * t, at + Vector3(0.0, 1.5, 0.28) * t, 0.1 * t, color)
	kit.bar(at + Vector3(0.24, 1.42, -0.17) * t, at + Vector3(0.5, 1.15, -0.24) * t, 0.11 * t, color)
	kit.bar(at + Vector3(0.5, 1.15, -0.24) * t, at + Vector3(0.8, 1.35, -0.24) * t, 0.1 * t, color)


static func _flood(kit: Kit, at: Vector3, tall: float, toward: float) -> void:
	kit.tube(0.22, 0.14, tall, at + Vector3(0, tall / 2.0, 0), STEEL, Detail.METAL, 8)
	kit.box(Vector3(1.9, 1.2, 0.14), at + Vector3(0, tall, 0), DARK, 0, Vector3(20, toward, 0))
	var was := kit.here
	kit.here = kit.here * Transform3D(Basis(Vector3.UP, deg_to_rad(toward)) * Basis(Vector3.RIGHT, deg_to_rad(20)), at + Vector3(0, tall, 0))
	for i in 3:
		for k in 2:
			_pane(kit, Vector3(0.45, 0.42, 0.1), Vector3((i - 1) * 0.6, (k - 0.5) * 0.55, 0.08))
	kit.here = was


static func _stack(kit: Kit, at: Vector3, wide: float, tall: float, color: Color) -> void:
	kit.tube(wide, wide * 0.72, tall, at + Vector3(0, tall / 2.0, 0), color, 0, 16)
	for k in [0.97, 0.82]:
		kit.tube(wide * (1.0 - 0.28 * k) + 0.05, wide * (1.0 - 0.28 * k) + 0.03, tall * 0.07, at + Vector3(0, tall * k, 0), RED, 0, 16)


## O telhado em dente de serra da fábrica, com o vidro virado para os fundos.
static func _saw(kit: Kit, long: float, deep: float, at: Vector3, color: Color, teeth: int, rise := 1.3) -> void:
	var step := long / teeth
	for i in teeth:
		var x := at.x - long / 2.0 + i * step
		var a := Vector3(x, at.y, at.z - deep / 2.0)
		var b := Vector3(x + step, at.y, at.z - deep / 2.0)
		var d := Vector3(0, 0, deep)
		var up := Vector3(0, rise, 0)
		kit.quad(a + up, b, b + d, a + up + d, Vector3(rise, step, 0).normalized(), color)
		kit.quad(a, a + up, a + up + d, a + d, Vector3(-1, 0, 0), color.darkened(0.2))
		_pane(kit, Vector3(0.05, rise * 0.7, deep - 0.8), Vector3(x - 0.03, at.y + rise * 0.5, at.z))
		for s: float in [0.0, 1.0]:
			kit.tri(a + d * s, b + d * s, a + up + d * s, Vector3(0, 0, s * 2.0 - 1.0), color.darkened(0.1))


static func _gate(kit: Kit, x: float, wide: float, tall: float, z: float, color: Color) -> void:
	for slat in int(tall / 0.22):
		kit.box(Vector3(wide, 0.2, 0.06 + 0.03 * (slat % 2)), Vector3(x, 0.11 + slat * 0.22, z + 0.03), color if slat % 2 == 0 else color.darkened(0.1))
	for s: float in [-1.0, 1.0]:
		kit.box(Vector3(0.16, tall + 0.1, 0.16), Vector3(x + s * (wide / 2.0 + 0.08), tall / 2.0, z + 0.05), GOLD if color != DARK else STEEL)


# --- o aeroporto e a prisão -----------------------------------------------------

static func _control(kit: Kit) -> void:
	var r := minf(kit.wide, kit.deep) / 2.0
	var h := kit.high
	kit.box(Vector3(kit.wide, 2.0, kit.deep), Vector3(0, 1.0, 0), WHITE)
	_door(kit, kit.deep / 2.0)
	kit.tube(r * 0.62, r * 0.42, h - 2.0, Vector3(0, (h + 2.0) / 2.0 - 1.0, 0), WHITE, 0, 18)
	for s in 4:
		kit.box(Vector3(0.1, h * 0.72, 0.1), Vector3(cos(s * PI / 2.0) * r * 0.56, h * 0.42, sin(s * PI / 2.0) * r * 0.56), Color("2f6fa8"))
	kit.tube(r * 0.45, r * 1.15, 1.5, Vector3(0, h - 0.75, 0), STEEL, Detail.METAL, 18)
	kit.tube(r * 1.2, r * 1.2, 0.3, Vector3(0, h + 0.1, 0), WHITE, 0, 18)
	for i in 9: # a cabine de vidro inclinado, em toda a volta
		var a := TAU * (i + 0.5) / 9
		_pane(kit, Vector3(r * 0.84, 1.7, 0.06), Vector3(cos(a) * r * 1.13, h + 1.1, sin(a) * r * 1.13), Vector3(0, 90.0 - rad_to_deg(a), 0))
		kit.bar(Vector3(cos(a + TAU / 18) * r * 1.16, h + 0.2, sin(a + TAU / 18) * r * 1.16), Vector3(cos(a + TAU / 18) * r * 1.24, h + 2.0, sin(a + TAU / 18) * r * 1.24), 0.09, DARK)
	kit.tube(r * 1.36, r * 1.2, 0.3, Vector3(0, h + 2.1, 0), WHITE, 0, 18)
	kit.tube(0.6, 0.6, 0.5, Vector3(0, h + 2.5, 0), STEEL, 0, 12)
	kit.box(Vector3(2.2, 0.5, 0.2), Vector3(0, h + 3.1, 0), RED) # o radar
	for x: float in [-0.9, 0.9]:
		kit.box(Vector3(0.06, 2.6, 0.06), Vector3(x, h + 3.5, 0.5), DARK)


## #1504: o farol: a torre afinada em faixas brancas e vermelhas, a varanda e a sala de vidro da lanterna (a luz e o facho são de `night_marks.gd`).
static func _lighthouse(kit: Kit) -> void:
	var r := minf(kit.wide, kit.deep) / 2.0
	var h := kit.high
	kit.box(Vector3(kit.wide, 0.5, kit.deep), Vector3(0, 0.25, 0), STONE)
	_door(kit, r * 0.72)
	for i in 5:
		kit.tube(r * (0.72 - i * 0.06), r * (0.72 - (i + 1) * 0.06), h / 5.0, Vector3(0, h / 5.0 * (i + 0.5), 0), WHITE if i % 2 == 0 else RED, 0, 20)
	kit.tube(r * 0.65, r * 0.65, 0.25, Vector3(0, h + 0.1, 0), DARK, 0, 20)
	for i in 8:
		var a := TAU * i / 8
		kit.box(Vector3(0.09, 2.0, 0.09), Vector3(cos(a) * r * 0.36, h + 1.2, sin(a) * r * 0.36), DARK)
	kit.tube(r * 0.52, 0.0, 1.2, Vector3(0, h + 2.8, 0), RED, 0, 20)


static func _watch(kit: Kit) -> void:
	var w := minf(kit.wide, kit.deep)
	var h := kit.high
	kit.box(Vector3(w * 0.7, h, w * 0.7), Vector3(0, h / 2.0, 0), GREY, Detail.PLASTER)
	_door(kit, w * 0.35, 0.9)
	kit.box(Vector3(w + 0.5, 0.2, w + 0.5), Vector3(0, h, 0), DARK)
	kit.box(Vector3(w * 0.8, 0.6, w * 0.8), Vector3(0, h + 0.4, 0), GREY)
	for s: float in [-1.0, 1.0]:
		_pane(kit, Vector3(w * 0.78, 0.9, 0.05), Vector3(0, h + 1.15, s * w * 0.4))
		_pane(kit, Vector3(0.05, 0.9, w * 0.78), Vector3(s * w * 0.4, h + 1.15, 0))
		kit.box(Vector3(w + 0.5, 0.06, 0.06), Vector3(0, h + 0.7, s * (w / 2.0 + 0.24)), DARK)
		kit.box(Vector3(0.06, 0.06, w + 0.5), Vector3(s * (w / 2.0 + 0.24), h + 0.7, 0), DARK)
	kit.tube(w * 0.85, 0.1, 0.8, Vector3(0, h + 2.0, 0), DARK, 0, 4, Vector3(0, 45, 0))
	_flood(kit, Vector3(w * 0.3, h + 0.4, w * 0.5), 0.8, 0)


static func _prison(kit: Kit, name: String) -> void:
	var w := kit.wide
	var d := kit.deep
	var h := kit.high
	var wall := Color("9b9a92")
	for s: float in [-1.0, 1.0]: # duas alas de celas e o bloco do meio, com o pátio entre elas
		kit.box(Vector3(w * 0.27, h, d * 0.72), Vector3(s * w * 0.365, h / 2.0, -d * 0.14), wall, Detail.PLASTER)
		kit.box(Vector3(w * 0.28, 0.3, d * 0.74), Vector3(s * w * 0.365, h, -d * 0.14), wall.darkened(0.35))
		for level in maxi(int(h / 2.0), 1):
			for i in int(d * 0.66 / 1.3):
				var z := -d * 0.47 + i * 1.3
				for side: float in [-1.0, 1.0]:
					var x := s * w * 0.365 + side * w * 0.135
					_pane(kit, Vector3(0.05, 0.9, 0.34), Vector3(x + side * 0.01, level * 2.0 + 1.25, z))
					for bar in 3:
						kit.box(Vector3(0.05, 0.96, 0.04), Vector3(x + side * 0.05, level * 2.0 + 1.25, z + (bar - 1) * 0.12), DARK)
		kit.tube(d * 0.1, d * 0.1, h + 1.6, Vector3(s * w * 0.48, h / 2.0 + 0.8, d * 0.44), wall.darkened(0.1), Detail.PLASTER, 8) # as torres da muralha
		kit.tube(d * 0.13, d * 0.13, 0.9, Vector3(s * w * 0.48, h + 1.9, d * 0.44), DARK, 0, 8)
		_flood(kit, Vector3(s * w * 0.48, h + 2.2, d * 0.44), 0.9, 0)
	_body(kit, Vector3(w * 0.3, h + 1.2, d * 0.5), Vector3(0, 0, -d * 0.24), wall.lightened(0.08), 4, 1.3, 0.3)
	kit.box(Vector3(w * 0.96, 3.0, 0.6), Vector3(0, 1.5, d * 0.46), wall.darkened(0.15), Detail.PLASTER) # a muralha da frente, com a portaria
	kit.box(Vector3(w * 0.26, 4.2, 1.6), Vector3(kit.door, 2.1, d * 0.42), wall, Detail.PLASTER)
	_gate(kit, kit.door, 2.6, 2.4, d * 0.42 + 0.8, DARK)
	_name(kit, name, w * 0.24, 0.5, Vector3(kit.door, 3.5, d * 0.42 + 0.95), DARK)
	for i in int(w * 0.96 / 0.55): # o arame em rolo
		var x := -w * 0.48 + i * 0.55
		kit.bar(Vector3(x, 3.05, d * 0.46 - 0.2), Vector3(x + 0.28, 3.6, d * 0.46 + 0.2), 0.03, STEEL)
		kit.bar(Vector3(x + 0.28, 3.6, d * 0.46 + 0.2), Vector3(x + 0.55, 3.05, d * 0.46 - 0.2), 0.03, STEEL)


static func _terminal(kit: Kit, name: String) -> void:
	var w := kit.wide
	var d := kit.deep
	var h := kit.high
	_body(kit, Vector3(w - 0.6, h * 0.9, d - 2.0), Vector3(0, 0, -0.6), WHITE, 2, 2.0, 0.8)
	var parts := 16
	for i in parts: # a cobertura em onda, em balanço sobre a calçada
		var a := (float(i) / parts - 0.5) * w * 1.04
		var b := (float(i + 1) / parts - 0.5) * w * 1.04
		var ya := h + 0.9 + 0.9 * sin(a * 0.45)
		var yb := h + 0.9 + 0.9 * sin(b * 0.45)
		for lift: float in [0.0, 0.25]:
			kit.quad(Vector3(a, ya + lift, -d / 2.0), Vector3(b, yb + lift, -d / 2.0), Vector3(b, yb + lift - 0.3, d / 2.0 + 1.2), Vector3(a, ya + lift - 0.3, d / 2.0 + 1.2), Vector3.UP if lift > 0.0 else Vector3.DOWN, WHITE if lift > 0.0 else Color("c9b48c"))
		kit.quad(Vector3(a, ya - 0.3, d / 2.0 + 1.2), Vector3(b, yb - 0.3, d / 2.0 + 1.2), Vector3(b, yb - 0.05, d / 2.0 + 1.2), Vector3(a, ya - 0.05, d / 2.0 + 1.2), Vector3(0, 0, 1), Color("2f6fa8"))
	for i in int(w / 4.0): # as colunas em V
		var x := (i - (int(w / 4.0) - 1) / 2.0) * 4.0
		if absf(x - kit.door) < 1.2:
			continue
		for s: float in [-1.0, 1.0]:
			kit.bar(Vector3(x, 0, d / 2.0 + 0.5), Vector3(x + s * 1.0, h + 0.3, d / 2.0 + 0.5), 0.16, STEEL, Detail.METAL)
	_door(kit, d / 2.0 - 1.6, 2.6)
	_name(kit, name, w * 0.6, 0.8, Vector3(0, h * 0.9 + 0.15, d / 2.0 - 1.4), Color("2f6fa8"))
	for s: float in [-0.3, 0.3]: # as pontes de embarque, do lado da pista
		kit.box(Vector3(1.4, 1.5, 3.4), Vector3(s * w, 2.9, -d / 2.0 - 1.2), STEEL, Detail.METAL)
		kit.tube(0.2, 0.2, 2.2, Vector3(s * w, 1.1, -d / 2.0 - 2.2), DARK, 0, 8)


static func _hangar(kit: Kit) -> void:
	var w := kit.wide
	var d := kit.deep
	var low := 2.4
	kit.box(Vector3(w, low, d), Vector3(0, low / 2.0, 0), Color("c8d0d2"), Detail.METAL)
	var was := kit.here
	kit.plot(Vector3.ZERO, PI / 2.0)
	_vault(kit, d, w, 3.4, Vector3(0, low, 0), Color("9fb0b6"), Color("c8d0d2"), 14)
	kit.here = was
	for i in 6: # as folhas do portão de avião
		kit.box(Vector3(w * 0.13, 4.0, 0.12), Vector3((i - 2.5) * w * 0.135, 2.0, d / 2.0 + 0.1 + 0.08 * (i % 2)), Color("3f6d8e") if i % 2 == 0 else Color("4a7c9f"))
		_pane(kit, Vector3(w * 0.1, 0.5, 0.05), Vector3((i - 2.5) * w * 0.135, 3.1, d / 2.0 + 0.24))
	kit.box(Vector3(w * 0.86, 0.3, 0.3), Vector3(0, 4.15, d / 2.0 + 0.16), GOLD)


# --- o centro cívico --------------------------------------------------------------

static func _lab(kit: Kit, name: String) -> void:
	var w := kit.wide
	var d := kit.deep
	var h := kit.high
	var r := minf(w, d) * 0.3
	_body(kit, Vector3(w, h * 0.4, d), Vector3.ZERO, WHITE, 2, 1.8, 0.62)
	kit.tube(r * 1.05, r * 1.05, h * 0.5, Vector3(0, h * 0.62, 0), Color("b9c6cb"), 0, 28) # o tambor do meio
	for i in 20:
		var a := TAU * i / 20
		_pane(kit, Vector3(r * 0.27, h * 0.36, 0.05), Vector3(cos(a) * r * 1.07, h * 0.63, sin(a) * r * 1.07), Vector3(0, 90.0 - rad_to_deg(a), 0))
	kit.dome(r * 0.98, r * 0.62, Vector3(0, h * 0.87, 0), Color("6fa7b8"), Detail.METAL, 28)
	for i in 8:
		var a := TAU * i / 8
		kit.bar(Vector3(cos(a) * r, h * 0.87, sin(a) * r), Vector3(0, h * 0.87 + r * 0.64, 0), 0.12, WHITE)
	# o anel do acelerador dá a volta no prédio, sobre pernas, e passa por fora das paredes
	var ring := Vector2(w * 0.5 + 0.1, d * 0.5 + 0.1)
	_ring(kit, ring, 0.95, Vector3(0, h * 0.58, 0), Color("dfe5e7"), 36)
	_ring(kit, ring * 1.0, 0.3, Vector3(0, h * 0.58 + 0.56, 0), Color("36c3e0"), 36)
	for i in 12:
		var a := TAU * (i + 0.5) / 12
		var at := Vector3(cos(a) * ring.x, h * 0.58, sin(a) * ring.y)
		kit.box(Vector3(1.3, 1.4, 1.3), at, Color("5d6b73"), Detail.METAL, Vector3(0, -rad_to_deg(a), 0)) # os ímãs
		kit.bar(at, Vector3(at.x * 0.8, h * 0.4, at.z * 0.8), 0.22, STEEL)
	kit.tube(0.5, 0.12, 6.0, Vector3(0, h * 0.87 + r * 0.6 + 2.8, 0), STEEL, Detail.METAL, 10) # o para-raios
	for k in 4:
		kit.tube(0.75 - k * 0.1, 0.75 - k * 0.1, 0.14, Vector3(0, h * 0.87 + r * 0.6 + 1.2 + k * 0.9, 0), Color("c98a3a"), Detail.METAL, 14)
	for s: float in [-1.0, 1.0]: # as antenas
		kit.tube(0.1, 0.1, 1.2, Vector3(s * w * 0.4, h * 0.4 + 0.6, -d * 0.38), DARK, 0, 8)
		kit.dome(1.1, -0.5, Vector3(s * w * 0.4, h * 0.4 + 1.7, -d * 0.38), WHITE)
	kit.box(Vector3(5.0, 0.2, 2.2), Vector3(kit.door, 2.3, d / 2.0 + 1.0), Color("36c3e0"))
	_door(kit, d / 2.0, 2.4)
	_name(kit, name, minf(w * 0.5, 9.0), 0.7, Vector3(0, h * 0.4 + 0.5, d / 2.0 + 0.05), Color("20313a"), Color("9be9f7"))


static func _museum(kit: Kit, name: String) -> void:
	var w := kit.wide
	var d := kit.deep
	var h := kit.high
	kit.box(Vector3(w, 0.5, d), Vector3(0, 0.25, 0), STONE.darkened(0.1), Detail.STONE)
	for s: float in [-1.0, 1.0]: # as duas alas de pedra, com os arcos e os estandartes
		kit.box(Vector3(w * 0.33, h, d - 1.6), Vector3(s * w * 0.33, h / 2.0, -0.8), STONE, Detail.STONE)
		kit.box(Vector3(w * 0.35, 0.34, d - 1.2), Vector3(s * w * 0.33, h, -0.8), STONE.lightened(0.15))
		for i in 3:
			var x := s * w * 0.33 + (i - 1) * w * 0.1
			_pane(kit, Vector3(w * 0.06, h * 0.55, 0.06), Vector3(x, h * 0.42, d / 2.0 - 1.58))
			kit.tube(w * 0.03, w * 0.03, 0.1, Vector3(x, h * 0.7, d / 2.0 - 1.57), DARK, 0, 16, Vector3(90, 0, 0))
			kit.box(Vector3(w * 0.02, h * 0.9, 0.3), Vector3(x + w * 0.05, h * 0.45, d / 2.0 - 1.5), STONE.lightened(0.1), Detail.STONE)
		kit.box(Vector3(1.0, h * 0.6, 0.08), Vector3(s * w * 0.19, h * 0.52, d / 2.0 - 1.3), RED)
		kit.box(Vector3(1.0, 0.24, 0.1), Vector3(s * w * 0.19, h * 0.24, d / 2.0 - 1.29), GOLD)
	var high := h * 1.35 # o átrio de vidro, em cunha para a rua, como quem parte
	kit.box(Vector3(w * 0.33, 0.3, d * 0.8), Vector3(0, high, -d * 0.06), DARK, 0, Vector3(-7, 0, 0))
	for i in 5:
		_pane(kit, Vector3(w * 0.062, high - 0.8, 0.06), Vector3((i - 2) * w * 0.066, high / 2.0, d / 2.0 - 1.1))
		kit.box(Vector3(0.1, high, 0.16), Vector3((i - 2.5) * w * 0.066, high / 2.0, d / 2.0 - 1.06), DARK)
	kit.box(Vector3(w * 0.33, high, d * 0.7), Vector3(0, high / 2.0, -d * 0.12), Color("3c4a52"))
	for k in 3: # o raio que corta a fachada
		kit.bar(Vector3([-1.5, 0.9, -0.5][k], [high * 0.98, high * 0.66, high * 0.62][k], d / 2.0 - 0.95), Vector3([0.9, -0.5, 1.5][k], [high * 0.66, high * 0.62, high * 0.3][k], d / 2.0 - 0.95), 0.34, GOLD, Detail.METAL)
	_door(kit, d / 2.0 - 1.0, 2.2)
	kit.stairs(w * 0.3, 0.5, 4, Vector3(0, 0, d / 2.0 - 0.9), STONE, Detail.STONE)
	_name(kit, name, w * 0.28, 0.62, Vector3(s_of(kit) * w * 0.33, h * 0.9, d / 2.0 - 1.45), null, Color("4a3a1c"))
	# a estátua de quem salvou a cidade, num pedestal, na frente
	var at := Vector3(-s_of(kit) * w * 0.33, 0, d / 2.0 - 0.1)
	kit.box(Vector3(1.8, 1.3, 1.1), at + Vector3(0, 0.65, 0), Color("5b5d5c"), Detail.STONE)
	kit.box(Vector3(2.0, 0.16, 1.3), at + Vector3(0, 1.3, 0), Color("6b6d6b"), Detail.STONE)
	_runner(kit, at + Vector3(-0.1, 1.36, 0), 3.2, GOLD)


## Do lado contrário ao da porta (1 ou -1).
static func s_of(kit: Kit) -> float:
	return -1.0 if kit.door > 0.0 else 1.0


static func _court(kit: Kit, name: String) -> void:
	var w := kit.wide
	var d := kit.deep
	var h := kit.high
	kit.stairs(w * 0.9, 0.9, 5, Vector3(0, 0, d / 2.0 - 1.5), STONE, Detail.STONE)
	_body(kit, Vector3(w, h, d - 3.0), Vector3(0, 0, -1.5), STONE, 4, 2.2, 0.42, Detail.STONE)
	var many := 8
	for i in many:
		var x := ((i + 0.5) / many - 0.5) * w * 0.92
		kit.tube(0.5, 0.42, h - 1.5, Vector3(x, h / 2.0 + 0.1, d / 2.0 - 1.2), STONE.lightened(0.18), 0, 14)
		kit.box(Vector3(1.2, 0.3, 1.2), Vector3(x, h - 0.6, d / 2.0 - 1.2), STONE.lightened(0.18))
		kit.box(Vector3(1.2, 0.3, 1.2), Vector3(x, 0.95, d / 2.0 - 1.2), STONE.lightened(0.18))
	kit.box(Vector3(w, 1.1, 3.4), Vector3(0, h, d / 2.0 - 1.6), STONE.lightened(0.1))
	_name(kit, name, w * 0.8, 0.62, Vector3(0, h, d / 2.0 + 0.12), null, Color("4a463d"))
	var top := h + 0.55
	kit.tri(Vector3(-w / 2.0, top, d / 2.0), Vector3(w / 2.0, top, d / 2.0), Vector3(0, top + 2.8, d / 2.0), Vector3(0, 0, 1), STONE.lightened(0.14))
	kit.quad(Vector3(-w / 2.0, top, d / 2.0), Vector3(0, top + 2.8, d / 2.0), Vector3(0, top + 2.8, -d / 2.0), Vector3(-w / 2.0, top, -d / 2.0), Vector3(-1, 2, 0), Color("6d7f7a"))
	kit.quad(Vector3(w / 2.0, top, d / 2.0), Vector3(0, top + 2.8, d / 2.0), Vector3(0, top + 2.8, -d / 2.0), Vector3(w / 2.0, top, -d / 2.0), Vector3(1, 2, 0), Color("6d7f7a"))
	kit.tri(Vector3(-w / 2.0, top, -d / 2.0), Vector3(w / 2.0, top, -d / 2.0), Vector3(0, top + 2.8, -d / 2.0), Vector3(0, 0, -1), STONE)
	kit.box(Vector3(0.14, 1.7, 0.1), Vector3(0, top + 1.1, d / 2.0 + 0.06), GOLD) # a balança
	kit.box(Vector3(2.0, 0.12, 0.1), Vector3(0, top + 1.75, d / 2.0 + 0.06), GOLD)
	for s: float in [-1.0, 1.0]:
		kit.dome(0.42, -0.26, Vector3(s * 0.95, top + 1.1, d / 2.0 + 0.1), GOLD)
		kit.bar(Vector3(s * 0.95, top + 1.72, d / 2.0 + 0.08), Vector3(s * 0.95, top + 1.1, d / 2.0 + 0.08), 0.05, GOLD)
	_door(kit, d / 2.0 - 2.95, 2.0, Color("5a3d28"))


static func _station(kit: Kit, name: String) -> void:
	var w := kit.wide
	var d := kit.deep
	var h := maxf(kit.high, 4.0)
	kit.box(Vector3(w, h, d * 0.5), Vector3(0, h / 2.0, d * 0.25), BRICK)
	kit.box(Vector3(w, h * 0.9, 0.4), Vector3(0, h * 0.45, -d / 2.0 + 0.2), BRICK)
	_vault(kit, w, d, 3.6, Vector3(0, h * 0.9, 0), Color("5f7f86"), null, 14)
	for i in int(w / 2.2) + 1: # os arcos de ferro do telhado de vidro
		var x := -w / 2.0 + i * 2.2
		for k in 10:
			var a := PI * k / 10
			var b := PI * (k + 1) / 10
			kit.bar(Vector3(x, h * 0.9 + sin(a) * 3.66, -cos(a) * d / 2.0), Vector3(x, h * 0.9 + sin(b) * 3.66, -cos(b) * d / 2.0), 0.14, DARK)
	for i in 7:
		var x := (i - 3) * w / 7.4
		if absf(x - kit.door) < 1.4:
			continue
		_pane(kit, Vector3(1.7, h * 0.62, 0.06), Vector3(x, h * 0.42, d / 2.0 + 0.01))
		kit.tube(0.85, 0.85, 0.08, Vector3(x, h * 0.73, d / 2.0), DARK, 0, 18, Vector3(90, 0, 0))
		kit.box(Vector3(0.3, h, 0.3), Vector3(x + w / 14.8, h / 2.0, d / 2.0 + 0.1), STONE)
	kit.box(Vector3(w + 0.3, 0.4, 0.6), Vector3(0, h, d / 2.0), STONE)
	kit.box(Vector3(3.2, h + 5.4, 3.0), Vector3(0, (h + 5.4) / 2.0, d / 2.0 - 1.5), BRICK.lightened(0.06)) # a torre do relógio
	kit.tube(2.5, 0.0, 2.4, Vector3(0, h + 6.6, d / 2.0 - 1.5), Color("3f5a55"), 0, 4, Vector3(0, 45, 0))
	_clock(kit, Vector3(0, h + 3.7, d / 2.0 + 0.03), 1.15)
	_name(kit, name, 9.0, 0.6, Vector3(0, h + 0.75, d / 2.0 + 0.3), Color("23363b"))
	_door(kit, d / 2.0 + 0.02, 2.4)
	kit.box(Vector3(7.0, 0.16, 1.8), Vector3(0, 2.4, d / 2.0 + 0.9), DARK)


static func _clock(kit: Kit, at: Vector3, r: float) -> void:
	kit.tube(r, r, 0.12, at, DARK, 0, 24, Vector3(90, 0, 0))
	kit.tube(r * 0.88, r * 0.88, 0.18, at, Color("f6f0dc"), 0, 24, Vector3(90, 0, 0))
	kit.bar(at + Vector3(0, 0, 0.12), at + Vector3(r * 0.3, r * 0.45, 0.12), 0.09, DARK)
	kit.bar(at + Vector3(0, 0, 0.12), at + Vector3(-r * 0.5, r * 0.55, 0.12), 0.07, DARK)


static func _steeple(kit: Kit, name: String) -> void:
	var w := kit.wide
	var d := kit.deep
	var h := kit.high
	var turn := PI / 2.0
	kit.box(Vector3(w, h * 0.7, d - 2.0), Vector3(0, h * 0.35, -1.0), Color("a89a86"), Detail.STONE)
	kit.plot(Vector3(0, h * 0.7, -1.0), turn)
	kit.roof(d - 2.0, w, w * 0.7, Vector3.ZERO, Color("454c55"), Color("a89a86"), Detail.TILES, Detail.STONE)
	kit.plot()
	for i in 4:
		for s: float in [-1.0, 1.0]:
			_pane(kit, Vector3(0.06, h * 0.4, 0.8), Vector3(s * (w / 2.0 + 0.01), h * 0.36, -d * 0.38 + i * d * 0.2))
			kit.box(Vector3(0.7, h * 0.6, 0.4), Vector3(s * (w / 2.0 + 0.2), h * 0.3, -d * 0.28 + i * d * 0.2), Color("93866f"), Detail.STONE)
	kit.box(Vector3(w * 0.46, h * 1.5, 2.6), Vector3(0, h * 0.75, d / 2.0 - 1.4), Color("b3a58f"), Detail.STONE)
	kit.tube(w * 0.36, 0.0, h * 0.9, Vector3(0, h * 1.95, d / 2.0 - 1.4), Color("454c55"), Detail.TILES, 4, Vector3(0, 45, 0))
	_clock(kit, Vector3(0, h * 1.28, d / 2.0 - 0.08), w * 0.17)
	kit.box(Vector3(0.1, 1.2, 0.1), Vector3(0, h * 2.5, d / 2.0 - 1.4), GOLD)
	kit.box(Vector3(0.6, 0.1, 0.1), Vector3(0, h * 2.58, d / 2.0 - 1.4), GOLD)
	_door(kit, d / 2.0 - 0.1, 1.5, Color("5a3d28"))


static func _police(kit: Kit, name: String) -> void:
	var w := kit.wide
	var d := kit.deep
	var h := kit.high
	var blue := Color("1f3f7a")
	_body(kit, Vector3(w, h * 0.38, d), Vector3.ZERO, Color("b9b3a4"), 2, 1.9, 0.5, Detail.STONE)
	_body(kit, Vector3(w * 0.62, h * 0.62, d * 0.8), Vector3(s_of(kit) * w * 0.17, h * 0.38, -d * 0.06), Color("a9b2b8"), 3, 1.5, 0.6)
	kit.box(Vector3(w * 0.64, 0.5, d * 0.82), Vector3(s_of(kit) * w * 0.17, h * 0.4, -d * 0.06), blue)
	_name(kit, name, w * 0.9, 0.55, Vector3(0, h * 0.38 - 0.35, d / 2.0 + 0.2), blue)
	_door(kit, d / 2.0, 2.0)
	kit.stairs(4.0, 0.3, 2, Vector3(kit.door, 0, d / 2.0), STONE, Detail.STONE)
	for s: float in [-1.0, 1.0]: # as duas lanternas azuis da porta
		kit.box(Vector3(0.12, 1.5, 0.12), Vector3(kit.door + s * 1.7, 0.75, d / 2.0 + 0.5), DARK)
		kit.dome(0.24, 0.24, Vector3(kit.door + s * 1.7, 1.6, d / 2.0 + 0.5), Color("3d7be0"))
		kit.dome(0.24, -0.24, Vector3(kit.door + s * 1.7, 1.6, d / 2.0 + 0.5), Color("3d7be0"))
	var at := Vector3(s_of(kit) * w * 0.17, h * 0.84, d * 0.34 + 0.05) # o distintivo
	kit.tube(1.15, 1.15, 0.2, at, GOLD, Detail.METAL, 6, Vector3(90, 0, 0))
	kit.tube(0.75, 0.75, 0.28, at, blue, 0, 20, Vector3(90, 0, 0))
	kit.tube(0.16, 0.05, 6.5, Vector3(-s_of(kit) * w * 0.3, h * 0.38 + 3.2, -d * 0.2), STEEL, Detail.METAL, 8) # a antena do rádio
	for k in 3:
		kit.box(Vector3(1.5 - k * 0.35, 0.06, 0.06), Vector3(-s_of(kit) * w * 0.3, h * 0.38 + 3.0 + k * 1.2, -d * 0.2), STEEL)


# --- o esporte e o rio -------------------------------------------------------------

static func _stadium(kit: Kit, name: String) -> void:
	var r := Vector2(kit.wide, kit.deep) / 2.0
	var h := kit.high
	var sides := 32
	for i in sides:
		var a := TAU * i / sides
		var b := TAU * (i + 1) / sides
		var p := Vector3(cos(a) * r.x, 0, sin(a) * r.y)
		var q := Vector3(cos(b) * r.x, 0, sin(b) * r.y)
		var out := (p + q).normalized()
		var up := Vector3(0, h, 0)
		kit.quad(p * 0.94, q * 0.94, q + up, p + up, out, WHITE if i % 2 == 0 else Color("d5dadb")) # a casca inclinada
		kit.bar(p * 0.95, p * 1.0 + up, 0.24, Color("2f6fa8"))
		for row in 5: # a arquibancada desce até o campo
			var k0 := 0.97 - row * 0.1
			var y := h - 0.4 - row * h * 0.17
			var tone: Color = [RED, Color("e5b13c"), RED, Color("c9ced0"), RED][row]
			kit.quad(p * k0 + Vector3(0, y, 0), q * k0 + Vector3(0, y, 0), q * (k0 - 0.1) + Vector3(0, y, 0), p * (k0 - 0.1) + Vector3(0, y, 0), Vector3.UP, tone.darkened(0.1 * (i % 2)))
			kit.quad(p * (k0 - 0.1) + Vector3(0, y, 0), q * (k0 - 0.1) + Vector3(0, y, 0), q * (k0 - 0.1) + Vector3(0, y - h * 0.17, 0), p * (k0 - 0.1) + Vector3(0, y - h * 0.17, 0), -out, GREY)
		kit.tri(Vector3(0, 0.06, 0), p * 0.48 + Vector3(0, 0.06, 0), q * 0.48 + Vector3(0, 0.06, 0), Vector3.UP, Color("4f8f45") if i % 4 < 2 else Color("5a9c4e")) # o gramado
		kit.quad(p + up, q + up, q * 0.72 + up * 1.18, p * 0.72 + up * 1.18, Vector3.UP, WHITE) # a cobertura
		kit.quad(p + up, q + up, q * 0.72 + up * 1.18, p * 0.72 + up * 1.18, Vector3.DOWN, GREY)
	for s: Vector2 in [Vector2(1, 1), Vector2(-1, 1), Vector2(1, -1), Vector2(-1, -1)]:
		_flood(kit, Vector3(s.x * r.x * 0.82, 0, s.y * r.y * 0.82), h * 1.75, rad_to_deg(atan2(-s.x, -s.y)))
	kit.box(Vector3(6.5, 3.4, 1.6), Vector3(kit.door, 1.7, r.y - 0.9), Color("2f6fa8"))
	_door(kit, r.y - 0.1, 2.6)
	_name(kit, name, 6.0, 0.6, Vector3(kit.door, 2.9, r.y - 0.02))


static func _training(kit: Kit, name: String) -> void:
	kit.box(Vector3(kit.wide, kit.high, kit.deep), Vector3(0, kit.high / 2.0, 0), Color("dfe3e2"))
	_vault(kit, kit.wide, kit.deep, 2.4, Vector3(0, kit.high, 0), Color("c5502f"), Color("dfe3e2"))
	for side in 4:
		var long := kit.face(side)
		for i in int(long / 2.0):
			_pane(kit, Vector3(1.5, 1.1, 0.05), Vector3((i - (int(long / 2.0) - 1) / 2.0) * 2.0, kit.high * 0.72, 0.01))
	kit.plot()
	kit.box(Vector3(kit.wide + 0.1, 0.5, kit.deep + 0.1), Vector3(0, kit.high * 0.42, 0), Color("c5502f"))
	_door(kit, kit.deep / 2.0, 2.0)
	_name(kit, name, kit.wide * 0.8, 0.5, Vector3(0, kit.high * 0.42, kit.deep / 2.0 + 0.1))


static func _kiosk(kit: Kit) -> void:
	var w := kit.wide
	var d := kit.deep
	kit.box(Vector3(w * 0.8, 1.0, d * 0.7), Vector3(0, 0.5, 0), Color("2f6b6f"), Detail.PLANKS)
	kit.box(Vector3(w * 0.86, 0.1, d * 0.8), Vector3(0, 1.04, 0), Color("d9c49a"), Detail.PLANKS)
	kit.box(Vector3(w * 0.72, 1.2, d * 0.3), Vector3(0, 1.6, -d * 0.18), Color("e8e0cc"), Detail.PLANKS)
	for x: float in [-1.0, 1.0]:
		for z: float in [-1.0, 1.0]:
			kit.box(Vector3(0.1, 2.3, 0.1), Vector3(x * w * 0.4, 1.15, z * d * 0.36), WHITE)
	for i in 8:
		var x := (i - 3.5) * w / 7.4
		kit.box(Vector3(w / 7.4, 0.06, d * 0.72), Vector3(x, 2.5, d * 0.28), RED if i % 2 == 0 else WHITE, 0, Vector3(16, 0, 0))
		kit.box(Vector3(w / 7.4, 0.06, d * 0.72), Vector3(x, 2.5, -d * 0.28), RED if i % 2 == 0 else WHITE, 0, Vector3(-16, 0, 0))
	for s: float in [-1.0, 1.0]: # as mesas
		kit.tube(0.05, 0.05, 0.9, Vector3(s * w * 0.3, 0.45, d * 0.46), DARK, 0, 8)
		kit.tube(0.42, 0.42, 0.06, Vector3(s * w * 0.3, 0.9, d * 0.46), WHITE, 0, 14)


static func _lookout(kit: Kit) -> void:
	var r := minf(kit.wide, kit.deep) / 2.0
	var h := kit.high * 1.5
	for i in 6: # as pernas que se abraçam
		var a := TAU * i / 6
		var b := a + 1.5
		kit.bar(Vector3(cos(a) * r * 0.95, 0, sin(a) * r * 0.95), Vector3(cos(b) * r * 0.42, h * 0.6, sin(b) * r * 0.42), 0.26, WHITE)
		kit.bar(Vector3(cos(b) * r * 0.42, h * 0.6, sin(b) * r * 0.42), Vector3(cos(b + 0.8) * r * 0.8, h, sin(b + 0.8) * r * 0.8), 0.24, WHITE)
	kit.tube(0.7, 0.7, h, Vector3(0, h / 2.0, 0), Color("7fa9b8"), Detail.METAL, 14)
	kit.tube(r * 0.7, r * 1.3, 0.8, Vector3(0, h + 0.2, 0), STEEL, 0, 24)
	for i in 14:
		var a := TAU * i / 14
		_pane(kit, Vector3(r * 0.56, 1.4, 0.05), Vector3(cos(a) * r * 1.22, h + 1.3, sin(a) * r * 1.22), Vector3(0, 90.0 - rad_to_deg(a), 0))
	kit.tube(r * 1.4, r * 0.9, 0.5, Vector3(0, h + 2.3, 0), WHITE, 0, 24)
	kit.tube(0.18, 0.04, 5.0, Vector3(0, h + 5.0, 0), STEEL, 0, 8)
	_door(kit, 0.72, 0.9)


static func _boats(kit: Kit, name: String) -> void:
	var w := kit.wide
	var d := kit.deep
	kit.box(Vector3(w, kit.high * 0.8, d), Vector3(0, kit.high * 0.4, 0), Color("37566b"), Detail.PLANKS)
	kit.roof(w, d, d * 0.42, Vector3(0, kit.high * 0.8, 0), Color("6a4a3e"), Color("e9e4d8"), Detail.TILES, Detail.PLANKS, 0.7)
	for i in 3:
		var x := (i - 1) * w * 0.3
		if absf(x - kit.door) < 1.5:
			continue
		_gate(kit, x, w * 0.22, 1.8, d / 2.0, WHITE)
		kit.tube(0.28, 0.06, 3.6, Vector3(x, 0.4, d / 2.0 + 0.7), [RED, GOLD, Color("2f6fa8")][i], 0, 10, Vector3(0, 0, 90)) # os barcos na porta
	_door(kit, d / 2.0, 1.3)
	_name(kit, name, w * 0.5, 0.5, Vector3(0, kit.high * 0.8 + 0.1, d / 2.0 + 0.55), WHITE, Color("23414f"))


static func _weather(kit: Kit) -> void:
	var r := minf(kit.wide, kit.deep) / 2.0
	kit.tube(r, r, kit.high, Vector3(0, kit.high / 2.0, 0), WHITE, Detail.PLASTER, 24)
	kit.dome(r * 0.98, r * 0.95, Vector3(0, kit.high, 0), Color("b9c6cb"), Detail.METAL, 24)
	kit.box(Vector3(r * 0.36, 0.14, r * 1.2), Vector3(0, kit.high + r * 0.72, r * 0.5), DARK, 0, Vector3(42, 0, 0)) # a fenda do telescópio
	_door(kit, r)
	for i in 3:
		kit.box(Vector3(0.1, 4.5, 0.1), Vector3(-r + i * r, 2.25, -r - 0.3), STEEL)
		kit.box(Vector3(1.0, 0.08, 0.08), Vector3(-r + i * r, 4.4, -r - 0.3), RED)


# --- a margem que faz -----------------------------------------------------------------

static func _steel(kit: Kit, name: String) -> void:
	var w := kit.wide
	var d := kit.deep
	var h := kit.high
	var rust := Color("7a4a35")
	kit.box(Vector3(w, h * 0.55, d * 0.62), Vector3(0, h * 0.275, d * 0.19), Color("6f5a50"), Detail.METAL)
	_saw(kit, w, d * 0.62, Vector3(0, h * 0.55, d * 0.19), Color("555a5c"), 6)
	for i in 5:
		_gate(kit, (i - 2) * w / 5.3, 2.4, 2.6, d / 2.0, Color("8a8f90") if absf((i - 2) * w / 5.3 - kit.door) > 2.0 else DARK)
	# o alto-forno, com os tubos grossos e a esteira que sobe
	var at := Vector3(-w * 0.28, 0, -d * 0.28)
	kit.tube(2.3, 2.6, h * 0.8, at + Vector3(0, h * 0.4, 0), rust, Detail.METAL, 18)
	kit.tube(2.6, 1.2, h * 0.7, at + Vector3(0, h * 1.15, 0), rust.darkened(0.12), Detail.METAL, 18)
	kit.tube(1.3, 1.5, 1.6, at + Vector3(0, h * 1.5 + 0.8, 0), DARK, 0, 14)
	for k in 4:
		kit.tube(2.75, 2.75, 0.16, at + Vector3(0, h * (0.2 + k * 0.2), 0), DARK, 0, 18)
	_pane(kit, Vector3(1.5, 0.8, 0.1), at + Vector3(0, 0.9, 2.3))
	kit.bar(at + Vector3(0, h * 1.5, 0), at + Vector3(w * 0.3, h * 0.9, 0), 0.9, rust.lightened(0.06), Detail.METAL)
	kit.bar(at + Vector3(w * 0.3, h * 0.9, 0), at + Vector3(w * 0.3, 0.4, 0), 0.9, rust.lightened(0.06), Detail.METAL)
	kit.bar(at + Vector3(w * 0.72, 0.6, 0.6), at + Vector3(0.8, h * 1.4, 0.6), 0.8, Color("5b6366"), Detail.METAL)
	for k in 5:
		kit.bar(at + Vector3(w * (0.62 - k * 0.11), 0, 0.6), at + Vector3(w * (0.62 - k * 0.11), h * (0.18 + k * 0.22), 0.6), 0.16, DARK)
	for i in 3:
		_stack(kit, Vector3(w * (0.16 + i * 0.13), 0, -d * 0.36), 0.95, h * 2.3 - i * 1.6, Color("a8a298"))
		kit.tube(1.1, 1.1, h * 0.7, Vector3(w * (0.1 + i * 0.13), h * 0.35, -d * 0.2), STEEL, Detail.METAL, 14)
		kit.dome(1.1, 0.7, Vector3(w * (0.1 + i * 0.13), h * 0.7, -d * 0.2), STEEL, Detail.METAL, 14)
	_name(kit, name, w * 0.6, 0.9, Vector3(0, h * 0.55 - 0.2, d / 2.0 + 0.12), DARK, GOLD)


static func _power(kit: Kit) -> void:
	var w := kit.wide
	var d := kit.deep
	var h := kit.high
	_body(kit, Vector3(w * 0.46, h, d * 0.9), Vector3(w * 0.26, 0, 0), BRICK, 3, 1.9, 0.5)
	for i in 2: # as torres de resfriamento, de cintura fina
		var at := Vector3(-w * (0.34 - i * 0.02), 0, d * (i - 0.5) * 0.52)
		var prev := d * 0.245
		for k in 7:
			var t := (k + 1) / 7.0
			var now := d * (0.245 - 0.1 * sin(minf(t * 1.25, 1.0) * PI / 2.0) + 0.035 * maxf(t - 0.7, 0.0) * 3.0)
			kit.tube(prev, now, h * 1.5 / 7.0, at + Vector3(0, h * 1.5 * (k + 0.5) / 7.0, 0), Color("c3c2ba") if k != 5 else RED, Detail.PLASTER, 24)
			prev = now
	for i in 2:
		_stack(kit, Vector3(w * (0.14 + i * 0.22), h, -d * 0.2), 0.8, h * 1.1, Color("a8a298"))
	for i in 3: # os transformadores e os cabos
		kit.box(Vector3(1.0, 1.4, 1.0), Vector3(-w * 0.04, 0.7, d * (i - 1) * 0.28), STEEL, Detail.METAL)
		for k in 3:
			kit.tube(0.1, 0.07, 0.7, Vector3(-w * 0.04 + (k - 1) * 0.3, 1.7, d * (i - 1) * 0.28), Color("7a4a35"), 0, 8)
		kit.bar(Vector3(-w * 0.04, 2.0, d * (i - 1) * 0.28), Vector3(w * 0.03, h * 0.8, d * (i - 1) * 0.28), 0.05, DARK)
	_door(kit, d * 0.45, 1.6)


static func _works(kit: Kit, name: String, wall: Color, band: Color) -> void:
	var w := kit.wide
	var d := kit.deep
	var h := kit.high
	kit.box(Vector3(w, h, d), Vector3(0, h / 2.0, 0), wall, Detail.METAL)
	_saw(kit, w, d, Vector3(0, h, 0), Color("8b9497"), 8, 1.5)
	kit.box(Vector3(w + 0.1, 0.9, d + 0.1), Vector3(0, h - 0.6, 0), band)
	_body(kit, Vector3(w * 0.3, h + 1.2, 1.4), Vector3(s_of(kit) * w * 0.33, 0, d / 2.0 - 0.4), WHITE, 2, 1.4, 0.66)
	for i in 4:
		var x := -s_of(kit) * w * (0.42 - i * 0.16)
		if absf(x - kit.door) > 2.2:
			_gate(kit, x, 2.8, 2.5, d / 2.0, Color("c3c9cb"))
	_door(kit, d / 2.0, 1.8)
	_name(kit, name, w * 0.5, 0.95, Vector3(-s_of(kit) * w * 0.16, h + 1.5, d / 2.0), band)
	for s: float in [-0.25, 0.25]:
		kit.box(Vector3(0.14, 1.6, 0.14), Vector3(-s_of(kit) * w * 0.16 + s * w, h + 0.8, d / 2.0 - 0.3), DARK)


static func _mirrors(kit: Kit, name: String) -> void:
	_works(kit, name, Color("7f8f96"), Color("5b3f7a"))
	var high := kit.high
	for side in 4: # a parede inteira de espelhos, cada um num ângulo
		var long := kit.face(side)
		for i in int(long / 1.5):
			for k in 2:
				var x := (i - (int(long / 1.5) - 1) / 2.0) * 1.5
				if side == 0 and k == 0 and absf(x - kit.door) < 1.8:
					continue
				kit.box(Vector3(1.2, high * 0.3, 0.06), Vector3(x, high * (0.24 + k * 0.36), 0.12), Color("cfe3ea") if (i + k) % 3 != 0 else Color("9fc3d2"), Detail.METAL, Vector3(5 * ((i % 3) - 1), 6 * ((k + i) % 3 - 1), 0))
	kit.plot()


static func _cold(kit: Kit, name: String) -> void:
	var w := kit.wide
	var d := kit.deep
	var h := kit.high + 0.8
	kit.box(Vector3(w, h, d), Vector3(0, h / 2.0, 0), Color("e4eef1"), Detail.METAL)
	for i in int(w / 0.7):
		kit.box(Vector3(0.08, h, 0.1), Vector3(-w / 2.0 + 0.35 + i * 0.7, h / 2.0, d / 2.0), Color("cbdde3"))
	kit.box(Vector3(w + 0.12, 0.5, d + 0.12), Vector3(0, h - 0.2, 0), Color("3f8fc0"))
	for i in 3:
		kit.box(Vector3(1.6, 0.8, 1.6), Vector3((i - 1) * w * 0.28, h + 0.4, -d * 0.1), STEEL, Detail.METAL)
		kit.tube(0.6, 0.6, 0.14, Vector3((i - 1) * w * 0.28, h + 0.86, -d * 0.1), DARK, 0, 16)
		if absf((i - 1) * w * 0.3 - kit.door) > 1.8:
			_gate(kit, (i - 1) * w * 0.3, 2.0, 1.8, d / 2.0 + 0.04, Color("9fb9c4"))
	_door(kit, d / 2.0, 1.2)
	_name(kit, name, w * 0.7, 0.5, Vector3(0, h - 0.2, d / 2.0 + 0.16))


static func _depot(kit: Kit) -> void:
	var w := kit.wide
	var d := kit.deep
	kit.box(Vector3(w, 2.2, d), Vector3(0, 1.1, 0), BRICK)
	_vault(kit, w, d, 2.6, Vector3(0, 2.2, 0), Color("4c5558"), BRICK)
	for i in 5:
		var x := (i - 2) * w / 5.2
		_gate(kit, x, 2.6, 2.0, d / 2.0, Color("3f6b52") if i % 2 == 0 else Color("4d7c61"))
		kit.box(Vector3(0.1, 0.06, 2.0), Vector3(x - 0.45, 0.04, d / 2.0 + 0.8), STEEL) # os trilhos saem do portão
		kit.box(Vector3(0.1, 0.06, 2.0), Vector3(x + 0.45, 0.04, d / 2.0 + 0.8), STEEL)


static func _toys(kit: Kit, name: String) -> void:
	var w := kit.wide
	var d := kit.deep
	var h := kit.high
	var tones := [Color("d9483b"), Color("f0b93a"), Color("3f8fc0"), Color("4f9c5a")]
	_body(kit, Vector3(w, h, d), Vector3.ZERO, Color("f0e3c8"), 2, 0.0, 0.5)
	for i in 8:
		kit.box(Vector3(w / 8.0, 0.8, 0.12), Vector3((i - 3.5) * w / 8.0, h - 0.1 + 0.25 * (i % 2), d / 2.0 + 0.08), tones[i % 4])
		kit.box(Vector3(w / 8.4, 0.05, 0.9), Vector3((i - 3.5) * w / 8.0, 1.85, d / 2.0 + 0.45), tones[i % 4] if i % 2 == 0 else WHITE, 0, Vector3(18, 0, 0))
	_name(kit, name, w * 0.9, 0.42, Vector3(0, 2.25, d / 2.0 + 0.14), Color("5b2f6b"))
	_door(kit, d / 2.0, 1.1)
	var at := Vector3(w * 0.3, h + 0.2, d * 0.2) # o pião gigante no telhado
	kit.tube(0.05, 1.5, 1.5, at + Vector3(0, 0.9, 0), tones[0], 0, 20)
	kit.tube(1.5, 1.0, 0.6, at + Vector3(0, 1.95, 0), tones[1], 0, 20)
	kit.tube(1.0, 0.1, 0.6, at + Vector3(0, 2.55, 0), tones[2], 0, 20)
	kit.tube(0.1, 0.1, 0.8, at + Vector3(0, 3.2, 0), DARK, 0, 8)
