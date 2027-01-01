extends RefCounted
## #1369: a fazenda: a casa amarela de varanda, o celeiro vermelho, o silo, o cata-vento, e as casas de tábua da vila. O trator e a caminhonete são peças de filme (o carro do
## jogo é de outra camada).

const Kit := preload("res://Scenes/render/country_kit.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")
const KINDS := ["farmhouse", "cottage", "barn", "silo", "windmill", "tractor", "pickup", "fence", "corn"]
const WHITE := Color("f2efe6")
const WOOD := Color("8b6f52")
const DARK := Color("26282b")
const STEEL := Color("a9b0b3")


static func draw(kit: Kit, it: Dictionary) -> void:
	match String(it.kind):
		"farmhouse":
			_farmhouse(kit, it)
		"cottage":
			_cottage(kit, it)
		"barn":
			_barn(kit)
		"silo":
			_silo(kit)
		"windmill":
			_windmill(kit)
		"tractor":
			_tractor(kit)
		"pickup":
			_pickup(kit)
		"fence":
			fence(kit, 12.0)
		"corn":
			_corn(kit)


## As tábuas de canto, a barra do pé e a do beiral, brancas.
static func trims(kit: Kit, color := WHITE, floors := 0, story := 2.0) -> void:
	for side in 4:
		var long := kit.face(side)
		for s: float in [-1.0, 1.0]:
			kit.box(Vector3(0.2, kit.high, 0.05), Vector3(s * (long / 2.0 - 0.07), kit.high / 2.0, 0.02), color)
		kit.box(Vector3(long + 0.06, 0.16, 0.06), Vector3(0, kit.high - 0.08, 0.02), color)
		kit.box(Vector3(long + 0.08, 0.24, 0.08), Vector3(0, 0.12, 0.02), Color("8a857b"), Detail.STONE)
		for level in range(1, floors):
			kit.box(Vector3(long + 0.05, 0.1, 0.05), Vector3(0, level * story, 0.02), color)


## A varanda na frente: assoalho, escada na porta, colunas torneadas, guarda-corpo e telhado inclinado. `from`..`to` ao longo da parede, `out` de fundura.
static func porch(kit: Kit, from: float, to: float, out: float, top: float, tiles: Color, gap: float) -> void:
	var long := to - from
	var mid := (from + to) / 2.0
	kit.box(Vector3(long, 0.16, out), Vector3(mid, 0.1, out / 2.0), Color("9a9284"), Detail.PLANKS)
	kit.box(Vector3(long + 0.04, 0.12, 0.05), Vector3(mid, 0.08, out), WHITE)
	var lean := rad_to_deg(atan2(0.42, out))
	kit.box(Vector3(long + 0.3, 0.09, Vector2(out + 0.25, 0.42).length()), Vector3(mid, top + 0.2, out / 2.0 + 0.08), tiles, Detail.TILES, Vector3(lean, 0, 0))
	kit.box(Vector3(long, 0.16, 0.12), Vector3(mid, top - 0.1, out - 0.1), WHITE)
	var posts := maxi(int(long / 1.9), 2)
	for i in posts + 1:
		var x := from + 0.1 + (long - 0.2) * i / posts
		if absf(x - gap) < 0.6:
			x = gap + (0.75 if x >= gap else -0.75)
		kit.box(Vector3(0.13, top - 0.2, 0.13), Vector3(x, 0.18 + (top - 0.3) / 2.0, out - 0.1), WHITE)
		kit.box(Vector3(0.2, 0.1, 0.2), Vector3(x, 0.22, out - 0.1), WHITE)
		for s: float in [-1.0, 1.0]: # a mão-francesa recortada
			kit.box(Vector3(0.28, 0.05, 0.05), Vector3(x + s * 0.13, top - 0.3, out - 0.1), WHITE, 0, Vector3(0, 0, s * 45.0))
	var x := from + 0.25
	while x < to - 0.1: # os balaústres
		if absf(x - gap) > 0.72:
			kit.box(Vector3(0.045, 0.42, 0.045), Vector3(x, 0.42, out - 0.1), WHITE)
		x += 0.2
	for part: Array in [[from, gap - 0.7], [gap + 0.7, to]] if gap < to else [[from, to]]:
		if part[1] - part[0] > 0.3:
			for y: float in [0.27, 0.65]:
				kit.box(Vector3(part[1] - part[0], 0.055, 0.075), Vector3((part[0] + part[1]) / 2.0, y, out - 0.1), WHITE)
	if gap < to: # 99 = varanda sem escada
		kit.box(Vector3(1.3, 0.08, 0.3), Vector3(gap, 0.05, out + 0.14), Color("9a9284"), Detail.PLANKS)


static func _cottage(kit: Kit, it: Dictionary) -> void:
	var floors := maxi(roundi(kit.high / 2.0), 1)
	var luck := posmod(hash(it.wall), 100)
	var shutter: Color = [Color("2f4a3f"), Color("37506b"), Color("7a2f2a"), Color("3a3a3c")][luck % 4]
	trims(kit, WHITE, floors)
	kit.windows(floors, 2.0, 1.9, Vector2(0.62, 0.86), WHITE, shutter)
	var long := kit.face(0)
	if luck % 3 == 0: # a varandinha só da porta, com frontão
		porch(kit, clampf(kit.door - 1.3, -long / 2.0, long / 2.0), clampf(kit.door + 1.3, -long / 2.0, long / 2.0), 1.1, 1.75, it.tiles, kit.door)
	else:
		porch(kit, -long / 2.0, long / 2.0, 1.25, 1.75, it.tiles, kit.door)
	for i in 5: # o canteiro ao pé da varanda
		var x := (i - 2) * long / 5.5
		if absf(x - kit.door) > 0.9:
			kit.dome(0.24, 0.3, Vector3(x, 0, 1.5), Color("4f7040"), Detail.GRASS, 8)
			kit.dome(0.07, 0.08, Vector3(x + 0.08, 0.27, 1.55), [Color("d9605a"), Color("e8c84a"), Color("d8d4e8")][(i + luck) % 3], 0, 6)
	kit.box(Vector3(0.07, 0.62, 0.07), Vector3(kit.door + 1.15, 0.31, 2.3), WOOD, Detail.PLANKS) # a caixa do correio
	kit.box(Vector3(0.17, 0.17, 0.32), Vector3(kit.door + 1.15, 0.7, 2.3), Color("5d666b"))
	kit.box(Vector3(0.02, 0.14, 0.05), Vector3(kit.door + 1.25, 0.82, 2.25), Color("b8332a"))


static func _farmhouse(kit: Kit, it: Dictionary) -> void:
	var floors := maxi(roundi(kit.high / 2.0), 1)
	trims(kit, WHITE, floors)
	kit.windows(floors, 2.0, 2.1, Vector2(0.72, 1.02), WHITE, Color("3f5a4a"))
	var long := kit.face(0)
	porch(kit, -long / 2.0, long / 2.0 + 1.6, 1.7, 1.85, it.tiles, kit.door)
	var side := kit.face(1) # a varanda vira o canto
	porch(kit, -side / 2.0 - 0.1, side / 2.0 - 2.0, 1.6, 1.85, it.tiles, 99.0)
	kit.face(0)
	for s: float in [-1.0, 1.0]: # o balanço da varanda
		kit.box(Vector3(0.02, 1.15, 0.02), Vector3(-long / 2.0 + 1.6 + s * 0.65, 1.1, 0.9), DARK)
	kit.box(Vector3(1.4, 0.05, 0.45), Vector3(-long / 2.0 + 1.6, 0.52, 0.9), WHITE, Detail.PLANKS)
	kit.box(Vector3(1.4, 0.42, 0.05), Vector3(-long / 2.0 + 1.6, 0.76, 0.68), WHITE, Detail.PLANKS)
	var rise := minf(kit.wide, kit.deep) * 0.5
	for x: float in [-kit.wide * 0.27, kit.wide * 0.27]: # as duas trapeiras do sótão
		_dormer(kit, x, rise, it)
	for e in [1, 3]: # a janela da empena
		kit.face(e)
		kit.window(Vector3(0, kit.high + rise * 0.36, 0), Vector2(0.62, 0.9), WHITE)
	kit.plot()
	var flue := Vector3(kit.wide / 2.0 + 0.32, 0, -kit.deep * 0.18) # a chaminé de tijolo, por fora
	kit.box(Vector3(0.62, kit.high + rise + 0.7, 1.2), flue + Vector3(0, (kit.high + rise + 0.7) / 2.0, 0), Color("8a5040"), Detail.STONE)
	kit.box(Vector3(0.78, 0.18, 1.36), flue + Vector3(0, kit.high + rise + 0.65, 0), Color("a9a294"), Detail.STONE)
	kit.box(Vector3(0.9, 1.5, 1.5), flue + Vector3(0.05, 0.75, 0), Color("8a5040"), Detail.STONE)


static func _dormer(kit: Kit, x: float, rise: float, it: Dictionary) -> void:
	var z := kit.deep * 0.27
	var foot := kit.high + rise * (1.0 - z / (kit.deep / 2.0))
	kit.plot(Vector3(x, foot, z), 0.0)
	kit.box(Vector3(1.25, 1.3, 1.5), Vector3(0, 0.45, -0.4), it.wall, Detail.PLANKS)
	for s: float in [-1.0, 1.0]:
		kit.box(Vector3(0.12, 1.1, 0.05), Vector3(s * 0.58, 0.55, 0.36), WHITE)
	kit.window(Vector3(0, 0.55, 0.35), Vector2(0.55, 0.72), WHITE)
	kit.plot(Vector3(x, foot + 1.1, z - 0.55), PI / 2.0)
	kit.roof(1.9, 1.25, 0.55, Vector3.ZERO, it.tiles, it.wall, Detail.TILES, Detail.PLANKS, 0.16)


## O telhado de quatro quedas do celeiro, para o filme (no jogo ele é o de `house_forms.gd`).
static func gambrel(kit: Kit, it: Dictionary) -> void:
	var half := kit.wide / 2.0
	var rise := kit.wide * 0.5
	var line := [Vector2(-half - 0.3, -0.35), Vector2(-half * 0.62, rise * 0.64), Vector2(0, rise), Vector2(half * 0.62, rise * 0.64), Vector2(half + 0.3, -0.35)]
	kit.plot(Vector3(0, kit.high, 0))
	var z := kit.deep / 2.0
	for i in 4:
		var a: Vector2 = line[i]
		var b: Vector2 = line[i + 1]
		var out := Vector3(-(b.y - a.y), b.x - a.x, 0)
		for lift: float in [0.0, 0.14]:
			kit.quad(Vector3(a.x, a.y + lift, -z - 0.3), Vector3(b.x, b.y + lift, -z - 0.3), Vector3(b.x, b.y + lift, z + 0.3), Vector3(a.x, a.y + lift, z + 0.3), out if lift > 0.0 else -out, it.tiles, Detail.TILES)
		for e: float in [-1.0, 1.0]:
			kit.quad(Vector3(a.x, a.y, e * (z + 0.3)), Vector3(b.x, b.y, e * (z + 0.3)), Vector3(b.x, b.y + 0.14, e * (z + 0.3)), Vector3(a.x, a.y + 0.14, e * (z + 0.3)), Vector3(0, 0, e), WHITE)
			kit.quad(Vector3(clampf(a.x, -half, half), 0, e * z), Vector3(clampf(a.x, -half, half), maxf(a.y, 0), e * z), Vector3(clampf(b.x, -half, half), maxf(b.y, 0), e * z), Vector3(clampf(b.x, -half, half), 0, e * z), Vector3(0, 0, e), it.wall, Detail.BOARDS)


## Folha de celeiro: tábuas em pé, moldura e o X brancos.
static func _leaf(kit: Kit, at: Vector3, size: Vector2, color: Color) -> void:
	kit.box(Vector3(size.x, size.y, 0.06), at + Vector3(0, 0, 0.05), color, Detail.BOARDS)
	for s: float in [-1.0, 1.0]:
		kit.box(Vector3(0.13, size.y, 0.05), at + Vector3(s * (size.x / 2.0 - 0.065), 0, 0.1), WHITE)
		kit.box(Vector3(size.x, 0.13, 0.05), at + Vector3(0, s * (size.y / 2.0 - 0.065), 0.1), WHITE)
		kit.box(Vector3(0.11, Vector2(size.x - 0.2, size.y - 0.2).length(), 0.04), at + Vector3(0, 0, 0.1), WHITE, 0, Vector3(0, 0, s * rad_to_deg(atan2(size.x - 0.2, size.y - 0.2))))


static func _barn(kit: Kit) -> void:
	var red := Color("7c2820")
	for side in 4:
		var long := kit.face(side)
		for s: float in [-1.0, 1.0]:
			kit.box(Vector3(0.22, kit.high, 0.06), Vector3(s * (long / 2.0 - 0.09), kit.high / 2.0, 0.03), WHITE)
		kit.box(Vector3(long + 0.1, 0.35, 0.1), Vector3(0, 0.17, 0.03), Color("8a857b"), Detail.STONE)
	var rise := kit.wide * 0.5
	for side in [0, 2]:
		kit.face(side)
		if side == 0:
			kit.box(Vector3(4.6, 2.5, 0.03), Vector3(0, 1.3, 0.02), Color("1d1713")) # o vão escuro
			for s: float in [-1.0, 1.0]:
				_leaf(kit, Vector3(s * 1.95, 1.3, 0.04), Vector2(1.6, 2.3), red)
			kit.box(Vector3(6.0, 0.16, 0.14), Vector3(0, 2.62, 0.1), WHITE)
		kit.box(Vector3(1.7, 1.7, 0.03), Vector3(0, kit.high + rise * 0.42, 0.02), Color("1d1713")) # a porta do feno
		if side == 0:
			kit.box(Vector3(1.5, 0.75, 0.5), Vector3(0, kit.high + rise * 0.42 - 0.42, 0.05), Color("d2ad4c"), Detail.THATCH)
			_leaf(kit, Vector3(1.75, kit.high + rise * 0.42, 0.0), Vector2(0.9, 1.7), red)
			_leaf(kit, Vector3(-1.75, kit.high + rise * 0.42, 0.0), Vector2(0.9, 1.7), red)
			kit.box(Vector3(0.14, 0.14, 1.3), Vector3(0, kit.high + rise * 0.86, 0.6), WOOD, Detail.PLANKS) # a viga da roldana
			kit.box(Vector3(0.03, 1.4, 0.03), Vector3(0, kit.high + rise * 0.86 - 0.75, 1.15), Color("c8b48a"))
		else:
			_leaf(kit, Vector3(0, kit.high + rise * 0.42, 0.0), Vector2(1.6, 1.6), red)
		for s: float in ([-1.0, 1.0] if kit.wide > 9.0 else []):
			kit.window(Vector3(s * kit.wide * 0.38, 1.55, 0), Vector2(0.6, 0.7), WHITE)
	for side in [1, 3]:
		var long := kit.face(side)
		for i in 4:
			kit.window(Vector3((i - 1.5) * long / 4.4, 1.55, 0), Vector2(0.6, 0.7), WHITE)
	for z: float in [-kit.deep * 0.25, kit.deep * 0.25]: # as duas claraboias de ventilação com o galo
		kit.plot(Vector3(0, kit.high + rise + 0.1, z))
		kit.box(Vector3(0.95, 0.9, 0.95), Vector3(0, 0.35, 0), WHITE, Detail.PLANKS)
		for slat in 4:
			for turn in 4:
				var b := Basis(Vector3.UP, turn * PI / 2.0)
				kit.box(Vector3(0.6, 0.05, 0.05) if turn % 2 == 0 else Vector3(0.05, 0.05, 0.6), b * Vector3(0, 0, 0.49) + Vector3(0, 0.2 + slat * 0.14, 0), Color("6a6a66"))
		kit.tube(0.85, 0.0, 0.7, Vector3(0, 1.15, 0), Color("4a4d50"), Detail.TILES, 4, Vector3(0, 45, 0))
		kit.box(Vector3(0.04, 0.7, 0.04), Vector3(0, 1.75, 0), DARK)
		kit.box(Vector3(0.6, 0.04, 0.04), Vector3(0, 1.85, 0), DARK)
		kit.box(Vector3(0.24, 0.2, 0.03), Vector3(0, 2.1, 0), DARK)
	kit.face(0)
	for hay: Array in [[-4.0, 0.0], [-4.0, 1.1], [3.9, 0.3]]: # fardos na porta
		kit.tube(0.5, 0.5, 0.9, Vector3(hay[0], 0.5, 0.9 + hay[1]), Color("cda949"), Detail.THATCH, 18, Vector3(0, 0, 90))


static func _silo(kit: Kit) -> void:
	kit.plot()
	var r := minf(kit.wide, kit.deep) * 0.42
	var tall := kit.high * 1.35
	kit.tube(r + 0.12, r + 0.12, 0.4, Vector3(0, 0.2, 0), Color("8f8c84"), Detail.STONE, 28)
	kit.tube(r, r, tall, Vector3(0, tall / 2.0, 0), Color("c6cac9"), Detail.METAL, 28)
	for i in int(tall / 0.55):
		kit.tube(r + 0.03, r + 0.03, 0.05, Vector3(0, 0.6 + i * 0.55, 0), Color("979d9f"), 0, 28)
	kit.dome(r + 0.05, r * 0.62, Vector3(0, tall, 0), Color("b3b9ba"), Detail.METAL, 28)
	kit.tube(0.3, 0.3, 0.3, Vector3(0, tall + r * 0.66, 0), Color("7f8689"), 0, 12)
	kit.box(Vector3(0.7, tall, 0.45), Vector3(0, tall / 2.0, r + 0.12), Color("aab0b1"), Detail.METAL) # o duto de descarga
	for s: float in [-1.0, 1.0]:
		kit.box(Vector3(0.05, tall, 0.05), Vector3(r * 0.72 + s * 0.2, tall / 2.0, r * 0.72 + 0.1 - s * 0.2), STEEL)
	for i in int(tall / 0.3):
		kit.bar(Vector3(r * 0.72 - 0.2, 0.3 + i * 0.3, r * 0.72 + 0.3), Vector3(r * 0.72 + 0.2, 0.3 + i * 0.3, r * 0.72 - 0.1), 0.035, STEEL)


static func _windmill(kit: Kit) -> void:
	kit.plot()
	var tall := kit.high * 1.25
	for s: float in [-1.0, 1.0]:
		for t: float in [-1.0, 1.0]:
			kit.bar(Vector3(s * 1.0, 0, t * 1.0), Vector3(s * 0.16, tall, t * 0.16), 0.08, STEEL)
	for i in 6:
		var a := float(i) / 6.0
		var b := float(i + 1) / 6.0
		var ra := lerpf(1.0, 0.16, a)
		var rb := lerpf(1.0, 0.16, b)
		for turn in 4:
			var q := Basis(Vector3.UP, turn * PI / 2.0)
			kit.bar(q * Vector3(-ra, a * tall, ra), q * Vector3(rb, b * tall, rb), 0.03, STEEL)
			kit.bar(q * Vector3(-rb, b * tall, rb), q * Vector3(rb, b * tall, rb), 0.045, STEEL)
	kit.box(Vector3(0.3, 0.3, 0.8), Vector3(0, tall + 0.1, 0), Color("6d7478"))
	kit.tube(0.14, 0.14, 0.2, Vector3(0, tall + 0.1, 0.5), Color("5a4a3a"), 0, 10, Vector3(90, 0, 0))
	for i in 18: # as pás
		var a := TAU * i / 18.0
		var way := Vector3(cos(a), sin(a), 0)
		kit.box(Vector3(0.3, 0.95, 0.03), Vector3(0, tall + 0.1, 0.55) + way * 0.92, Color("c9cfd0"), 0, Vector3(0, 24, rad_to_deg(a) - 90.0))
	kit.box(Vector3(0.04, 0.05, 1.3), Vector3(0, tall + 0.1, -0.9), STEEL)
	kit.box(Vector3(0.03, 0.75, 0.95), Vector3(0, tall + 0.15, -1.75), Color("a83a2c"))
	kit.tube(0.75, 0.75, 0.55, Vector3(1.6, 0.28, 0.4), Color("8f9799"), Detail.METAL, 18) # o bebedouro
	kit.tube(0.68, 0.68, 0.02, Vector3(1.6, 0.52, 0.4), Color("3f6272"), 0, 18)


static func fence(kit: Kit, long: float) -> void:
	kit.plot()
	var posts := int(long / 1.5)
	for i in posts + 1:
		kit.box(Vector3(0.13, 0.95, 0.13), Vector3(-long / 2.0 + i * long / posts, 0.47, 0), WHITE, Detail.PLANKS)
	for y: float in [0.28, 0.54, 0.8]:
		kit.box(Vector3(long, 0.11, 0.05), Vector3(0, y, 0.06), WHITE, Detail.PLANKS)


static func _corn(kit: Kit) -> void:
	kit.plot()
	var green := Color("5f7f35")
	kit.tube(0.035, 0.02, 1.35, Vector3(0, 0.67, 0), Color("7f9a48"), 0, 6)
	for i in 8:
		var a := i * 2.4
		var way := Vector3(cos(a), 0, sin(a))
		var side := Vector3(-way.z, 0, way.x) * 0.045
		var low := Vector3(0, 0.22 + i * 0.13, 0)
		var bend := low + way * 0.26 + Vector3(0, 0.2, 0)
		var tip := low + way * 0.55 + Vector3(0, 0.02, 0)
		for up: float in [-1.0, 1.0]:
			kit.quad(low - side * 0.6, low + side * 0.6, bend + side, bend - side, Vector3(0, up, 0), green.lightened(0.04 * (i % 3)))
			kit.tri(bend - side, bend + side, tip, Vector3(0, up, 0), green.lightened(0.1))
	kit.tube(0.05, 0.035, 0.26, Vector3(0.07, 0.72, 0.03), Color("a9b45c"), 0, 8, Vector3(0, 0, -18))
	for i in 5:
		var a := TAU * i / 5.0
		kit.bar(Vector3(0, 1.3, 0), Vector3(cos(a) * 0.12, 1.56, sin(a) * 0.12), 0.016, Color("c9ab58"))


## Roda: pneu com garras, aro e cubo; o eixo é x.
static func wheel(kit: Kit, at: Vector3, r: float, thick: float, rim: Color, lugs: int) -> void:
	kit.tube(r * 0.94, r * 0.94, thick, at, Color("1f2022"), 0, 30, Vector3(0, 0, 90))
	for i in lugs:
		var a := TAU * i / lugs
		for s: float in [-1.0, 1.0]: # as garras em espinha
			kit.box(Vector3(thick * 0.5, 0.05 * r + 0.02, r * 0.16), at + Vector3(s * thick * 0.24, sin(a + s * 0.05) * r * 0.96, cos(a + s * 0.05) * r * 0.96), Color("17181a"), 0, Vector3(-rad_to_deg(a) + 90.0, s * 24.0, 0))
	for s: float in [-1.0, 1.0]:
		kit.tube(r * 0.62, r * 0.55, 0.05, at + Vector3(s * (thick / 2.0 + 0.012), 0, 0), rim, 0, 24, Vector3(0, 0, -90 * s))
		kit.tube(r * 0.46, r * 0.46, 0.02, at + Vector3(s * (thick / 2.0 + 0.04), 0, 0), rim.darkened(0.35), 0, 20, Vector3(0, 0, 90))
		kit.tube(r * 0.17, r * 0.13, 0.12, at + Vector3(s * (thick / 2.0 + 0.06), 0, 0), rim, 0, 12, Vector3(0, 0, -90 * s))
		for i in 6:
			var a := TAU * i / 6.0
			kit.tube(0.018, 0.018, 0.05, at + Vector3(s * (thick / 2.0 + 0.06), sin(a) * r * 0.29, cos(a) * r * 0.29), Color("c9ccc9"), 0, 6, Vector3(0, 0, 90))


## O trator de roda grande atrás, capô comprido, grade, escapamento em pé, para-lamas, banco e volante. Frente em +z; 2,6 de comprido.
static func _tractor(kit: Kit) -> void:
	kit.plot()
	var red := Color("b5261e")
	var cream := Color("e9dfc4")
	var iron := Color("3a3d40")
	for s: float in [-1.0, 1.0]:
		wheel(kit, Vector3(s * 0.72, 0.72, -0.72), 0.72, 0.36, cream, 20)
		wheel(kit, Vector3(s * 0.5, 0.36, 1.02), 0.36, 0.2, cream, 0)
		for i in 7: # o para-lama em arco
			var a := deg_to_rad(20.0 + i * 24.0)
			kit.box(Vector3(0.42, 0.03, 0.34), Vector3(s * 0.7, 0.72 + sin(a) * 0.82, -0.72 + cos(a) * 0.82), red, 0, Vector3(-rad_to_deg(a) + 90.0, 0, 0))
		kit.tube(0.075, 0.075, 0.1, Vector3(s * 0.3, 1.06, 0.98), Color("d8dadb"), 0, 14, Vector3(90, 0, 0)) # o farol
		kit.tube(0.06, 0.06, 0.02, Vector3(s * 0.3, 1.06, 1.04), Color("fff2c8"), 0, 14, Vector3(90, 0, 0))
		kit.box(Vector3(0.02, 0.07, 1.1), Vector3(s * 0.232, 1.06, 0.5), cream) # a faixa do capô
		for i in 5:
			kit.box(Vector3(0.02, 0.2, 0.035), Vector3(s * 0.225, 0.86, 0.2 + i * 0.1), iron)
		kit.bar(Vector3(s * 0.45, 0.36, 1.02), Vector3(0, 0.45, 1.02), 0.07, iron)
	kit.tube(0.09, 0.09, 1.3, Vector3(0, 0.72, -0.72), iron, 0, 12, Vector3(0, 0, 90))
	kit.box(Vector3(0.44, 0.42, 1.25), Vector3(0, 0.95, 0.45), red) # o capô
	kit.tube(0.22, 0.22, 1.25, Vector3(0, 1.14, 0.45), red, 0, 20, Vector3(90, 0, 0))
	kit.box(Vector3(0.36, 0.34, 1.3), Vector3(0, 0.62, 0.35), iron) # o motor
	for i in 4:
		kit.tube(0.05, 0.05, 0.3, Vector3(0.2, 0.62, 0.0 + i * 0.2), Color("55595c"), 0, 8)
	kit.box(Vector3(0.42, 0.62, 0.05), Vector3(0, 0.98, 1.09), cream) # a grade
	for i in 7:
		kit.box(Vector3(0.36, 0.03, 0.03), Vector3(0, 0.74 + i * 0.08, 1.125), iron)
	kit.box(Vector3(0.5, 0.45, 0.75), Vector3(0, 0.72, -0.5), iron) # o câmbio
	kit.box(Vector3(0.9, 0.04, 0.5), Vector3(0, 0.6, -0.22), Color("55595c")) # o estribo
	kit.tube(0.035, 0.035, 0.75, Vector3(0.13, 1.7, 0.62), Color("5a5d60"), 0, 10) # o escapamento com a tampa
	kit.tube(0.06, 0.06, 0.32, Vector3(0.13, 1.6, 0.62), Color("6c7073"), 0, 12)
	kit.box(Vector3(0.09, 0.015, 0.09), Vector3(0.13, 2.09, 0.6), iron, 0, Vector3(-25, 0, 0))
	kit.tube(0.05, 0.05, 0.25, Vector3(-0.12, 1.45, 0.72), iron, 0, 10)
	kit.box(Vector3(0.36, 0.3, 0.1), Vector3(0, 1.22, -0.2), red) # o painel
	kit.bar(Vector3(0, 1.2, -0.24), Vector3(0, 1.48, -0.42), 0.035, iron)
	for i in 14: # o volante
		var a := TAU * i / 14.0
		var b := TAU * (i + 1) / 14.0
		var tilt := Basis(Vector3.RIGHT, -0.6)
		kit.bar(Vector3(0, 1.49, -0.43) + tilt * Vector3(cos(a) * 0.19, 0, sin(a) * 0.19), Vector3(0, 1.49, -0.43) + tilt * Vector3(cos(b) * 0.19, 0, sin(b) * 0.19), 0.03, DARK)
	kit.box(Vector3(0.03, 0.02, 0.36), Vector3(0, 1.49, -0.43), DARK, 0, Vector3(-34, 0, 0))
	kit.box(Vector3(0.46, 0.07, 0.4), Vector3(0, 1.12, -0.86), Color("2b2522")) # o banco
	kit.box(Vector3(0.46, 0.3, 0.06), Vector3(0, 1.28, -1.05), Color("2b2522"), 0, Vector3(-12, 0, 0))
	kit.box(Vector3(0.08, 0.25, 0.08), Vector3(0, 1.0, -0.86), iron)
	kit.box(Vector3(0.12, 0.06, 0.4), Vector3(0, 0.5, -1.2), iron) # o engate


static func _pickup(kit: Kit) -> void:
	kit.plot()
	var paint := Color("a8362b")
	var chrome := Color("c9cdce")
	for s: float in [-1.0, 1.0]:
		for z: float in [-1.05, 1.1]:
			wheel(kit, Vector3(s * 0.6, 0.27, z), 0.27, 0.18, chrome, 0)
			for i in 6:
				var a := deg_to_rad(15.0 + i * 30.0)
				kit.box(Vector3(0.24, 0.03, 0.18), Vector3(s * 0.62, 0.27 + sin(a) * 0.34, z + cos(a) * 0.34), paint, 0, Vector3(-rad_to_deg(a) + 90.0, 0, 0))
		kit.box(Vector3(0.05, 0.36, 1.5), Vector3(s * 0.62, 0.68, -1.1), paint)
		kit.tube(0.08, 0.08, 0.05, Vector3(s * 0.45, 0.62, 1.71), Color("fff2c8"), 0, 14, Vector3(90, 0, 0))
		kit.box(Vector3(0.04, 0.035, 0.12), Vector3(s * 0.65, 0.72, 0.05), chrome)
		kit.box(Vector3(0.12, 0.1, 0.03), Vector3(s * 0.74, 0.98, 0.42), chrome)
	kit.box(Vector3(1.1, 0.2, 3.3), Vector3(0, 0.42, 0), Color("2f3133"))
	kit.box(Vector3(1.25, 0.05, 1.5), Vector3(0, 0.52, -1.1), WOOD, Detail.PLANKS)
	kit.box(Vector3(1.25, 0.36, 0.05), Vector3(0, 0.68, -1.84), paint)
	kit.box(Vector3(1.25, 0.42, 0.95), Vector3(0, 0.7, 0.12), paint) # a cabine
	kit.box(Vector3(1.0, 0.32, 1.0), Vector3(0, 0.68, 1.15), paint)
	kit.tube(0.5, 0.5, 1.0, Vector3(0, 0.56, 1.15), paint, 0, 20, Vector3(90, 0, 0))
	kit.box(Vector3(1.12, 0.08, 0.85), Vector3(0, 1.34, 0.08), paint)
	kit.box(Vector3(1.06, 0.4, 0.78), Vector3(0, 1.1, 0.08), Color("33454f"))
	for s: float in [-1.0, 1.0]:
		for z: float in [-0.3, 0.46]:
			kit.box(Vector3(0.06, 0.44, 0.06), Vector3(s * 0.54, 1.1, z), paint)
	kit.box(Vector3(0.8, 0.34, 0.05), Vector3(0, 0.64, 1.67), chrome)
	for i in 5:
		kit.box(Vector3(0.7, 0.03, 0.03), Vector3(0, 0.52 + i * 0.06, 1.71), Color("3a3d40"))
	for z: float in [1.78, -1.92]:
		kit.box(Vector3(1.35, 0.12, 0.08), Vector3(0, 0.36, z), chrome)
