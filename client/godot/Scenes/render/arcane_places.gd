extends "res://Scenes/render/arcane_castle.gd"
## #1371: os outros lugares do mundo escondido, na mesma receita por semente do castelo: a rua de comércio que termina na Casa do Cofre, a vila da neve ao pé da
## escola, com a estação, e a prisão: um anel de basalto no mar, oco, com um farol frio no meio. Desenho nosso.

const PLASTERS: Array[Color] = [Color("b98a4e"), Color("7c4238"), Color("4d6657"), Color("566b80"), Color("8a7358"), Color("c2ad86"), Color("6d5570"), Color("a8694a")]
const TIMBER := Color("3b2c22")
const TRADES := 8

var bend := 0.0 ## a volta da rua


static func street(seed_value: int, length := 92.0) -> Dictionary:
	var made := new()
	made._begin(seed_value)
	made._alley(length)
	var out := made._made()
	out.bend = made.bend
	return out


static func village(seed_value: int) -> Dictionary:
	var made := new()
	made._begin(seed_value)
	made._village()
	return made._made()


static func prison(seed_value: int) -> Dictionary:
	var made := new()
	made._begin(seed_value)
	made._prison()
	return made._made()


func lamp(at: Vector3, size: float, color := Color("ffc878")) -> void:
	for k in 4: # gaiola de ferro
		var a := TAU * k / 4
		box(Transform3D(Basis(), at + Vector3(cos(a), 0, sin(a)) * size * 0.3), Vector3(size * 0.06, size * 0.9, size * 0.06), kind(Color("2a2623"), Detail.METAL))
	lathe(Transform3D(Basis(), at), [Vector2(0.0, -0.4) * size, Vector2(0.24, -0.36) * size, Vector2(0.27, 0.32) * size, Vector2(0.0, 0.36) * size], [color], 6, 0.0, true)
	lathe(Transform3D(Basis(), at), [Vector2(0.42, 0.4) * size, Vector2(0.14, 0.62) * size, Vector2(0, 0.95) * size], [kind(Color("2f3a36"), Detail.METAL)], 6)
	lights.append(at)


## Janela de caixilho: vidros pequenos, moldura e verga; `bow` = saliente, em três faces.
func panes(xf: Transform3D, w: float, h: float, wood: Color, cols: int, rows: int, bow := 0.0) -> void:
	var glow_color: Color = GLASS[rng.randi() % GLASS.size()] if rng.randf() < 0.82 else Color("3c4c58")
	var cut := [Vector2(-w / 2, 0.04), Vector2(-w * 0.28, 0.04 + bow), Vector2(w * 0.28, 0.04 + bow), Vector2(w / 2, 0.04)] if bow > 0.0 else [Vector2(-w / 2, 0.04), Vector2(w / 2, 0.04)]
	for f in cut.size() - 1:
		var a: Vector2 = cut[f]
		var b: Vector2 = cut[f + 1]
		var along := Vector3(b.x - a.x, 0, b.y - a.y)
		var wide := along.length()
		var face := xf * Transform3D(Basis(Vector3.UP, -atan2(along.z, along.x)), Vector3((a.x + b.x) / 2, 0, (a.y + b.y) / 2))
		quad(face * Vector3(-wide / 2, 0, 0), face * Vector3(wide / 2, 0, 0), face * Vector3(wide / 2, h, 0), face * Vector3(-wide / 2, h, 0), face.basis.z, glow_color, true)
		var n := maxi(1, int(round(cols * wide / w)))
		for i in n + 1:
			box(face * Transform3D(Basis(), Vector3(-wide / 2 + wide * i / n, h / 2, 0.03)), Vector3(0.12 if i in [0, n] else 0.05, h, 0.08), wood)
		for i in rows + 1:
			box(face * Transform3D(Basis(), Vector3(0, h * i / rows, 0.03)), Vector3(wide, 0.12 if i in [0, rows] else 0.05, 0.08), wood)
	box(xf * Transform3D(Basis(), Vector3(0, -0.14, 0.08 + bow / 2)), Vector3(w + 0.3, 0.2, 0.34 + bow), wood)
	box(xf * Transform3D(Basis(), Vector3(0, h + 0.12, 0.08 + bow / 2)), Vector3(w + 0.3, 0.2, 0.34 + bow), wood)


## Parede de enxaimel: quadros de madeira escura com escoras, em z = 0.
func timbers(xf: Transform3D, w: float, h: float) -> void:
	var wood := kind(TIMBER, WOOD_CODE)
	for y: float in [0.1, h - 0.1]:
		box(xf * Transform3D(Basis(), Vector3(0, y, 0.05)), Vector3(w, 0.24, 0.16), wood)
	var n := maxi(2, int(round(w / 1.7)))
	for i in n + 1:
		box(xf * Transform3D(Basis(), Vector3(-w / 2 + w * i / n, h / 2, 0.05)), Vector3(0.2, h, 0.16), wood)
	for i: int in [0, n - 1]:
		box(xf * Transform3D(Basis(Vector3.BACK, (0.55 if i == 0 else -0.55)), Vector3(-w / 2 + w * (i + 0.5) / n, h * 0.5, 0.04)), Vector3(0.16, h * 0.95, 0.12), wood)


func chimney(at: Vector3, h: float) -> void:
	var brick := kind(Color("6b4438"), STONE_CODE)
	var xf := Transform3D(Basis(Vector3.UP, rng.randf_range(-0.2, 0.2)), at)
	box(xf * Transform3D(Basis(Vector3.BACK, rng.randf_range(-0.04, 0.04)), Vector3(0, h / 2, 0)), Vector3(0.9, h, 1.3), brick)
	box(xf * Transform3D(Basis(), Vector3(0, h, 0)), Vector3(1.2, 0.3, 1.6), stone)
	for k: float in [-0.35, 0.35]:
		lathe(xf * Transform3D(Basis(), Vector3(0, h, k)), [Vector2(0.2, 0), Vector2(0.16, 0.9)], [brick], 6)


## O telhado íngreme de testa para a rua (+Z), com barriga, tábua de beiral e janela do sótão.
func steep(xf: Transform3D, w: float, deep: float, rise: float, skin: Color, cover: Color) -> void:
	var cut := [Vector2(w * 0.6, -0.5), Vector2(w * 0.4, rise * 0.3), Vector2(w * 0.17, rise * 0.72), Vector2(0, rise)]
	var z0 := -deep / 2 - 0.3
	var z1 := deep / 2 + 0.7
	for side: float in [-1.0, 1.0]:
		for i in 3:
			var p: Vector2 = cut[i]
			var q: Vector2 = cut[i + 1]
			var out := xf.basis * Vector3((q.y - p.y) * side, p.x - q.x, 0)
			quad(xf * Vector3(p.x * side, p.y, z0), xf * Vector3(q.x * side, q.y, z0), xf * Vector3(q.x * side, q.y, z1), xf * Vector3(p.x * side, p.y, z1), out, cover)
			quad(xf * Vector3(p.x * side, p.y - 0.2, z0), xf * Vector3(q.x * side, q.y - 0.2, z0), xf * Vector3(q.x * side, q.y - 0.2, z1), xf * Vector3(p.x * side, p.y - 0.2, z1), -out, cover.darkened(0.4))
			quad(xf * Vector3(p.x * side, p.y + 0.05, z1), xf * Vector3(q.x * side, q.y + 0.05, z1), xf * Vector3(q.x * side * 0.94, q.y - 0.4, z1), xf * Vector3(p.x * side * 0.94, p.y - 0.4, z1), xf.basis.z, kind(TIMBER, WOOD_CODE))
			for z: float in [deep / 2, -deep / 2]:
				quad(xf * Vector3(p.x * side, p.y, z), xf * Vector3(q.x * side, q.y, z), xf * Vector3(0, q.y, z), xf * Vector3(0, p.y, z), xf.basis.z * signf(z), skin)
	box(xf * Transform3D(Basis(), Vector3(0, rise, (z0 + z1) / 2)), Vector3(0.4, 0.3, z1 - z0), metal)


# --- a rua ---------------------------------------------------------------------------------------------------------------------------------

static func _path(z: float, length: float, sway: float) -> float: # curva e volta: do começo não se vê o fim, mas a cúpula do cofre aparece por cima
	return sin(-z / length * PI * 1.5) * sway * smoothstep(0.0, 25.0, -z)


func _alley(length: float) -> void:
	var sway := rng.randf_range(3.5, 5.5) * (1.0 if rng.randf() < 0.5 else -1.0)
	bend = sway
	var pave := [kind(Color("5c5750"), STONE_CODE), kind(Color("6a645b"), STONE_CODE), kind(Color("4f4c48"), STONE_CODE)]
	var z := 12.0
	while z > -length: # pedra por pedra, em arcos
		var x := _path(z, length, sway)
		for i in 17:
			var t := (i - 8) / 8.0
			box(Transform3D(Basis(Vector3.UP, t * 0.5 + rng.randf_range(-0.05, 0.05)), Vector3(x + t * 4.6, -0.24 + rng.randf_range(-0.02, 0.02) - 0.1 * (1.0 - t * t), z - t * t * 0.7)), Vector3(0.54, 0.5, 0.62), pave[rng.randi() % 3])
		z -= 0.68
	box(Transform3D(Basis(), Vector3(0, -0.8, -length / 2)), Vector3(70, 1.0, length + 60.0), pave[2])
	var trade := rng.randi() % TRADES
	for side: float in [-1.0, 1.0]:
		var at := 9.0
		while at > -length + 6.0:
			var w := rng.randf_range(5.2, 8.6)
			var mid := at - w / 2
			var x := _path(mid, length, sway)
			var yaw := atan2(_path(mid - 1.0, length, sway) - x, -1.0) + PI
			_house(Transform3D(Basis(Vector3.UP, yaw - side * PI / 2), Vector3(x, 0, mid) + Basis(Vector3.UP, yaw) * Vector3(side * 4.9, 0, 0)), w, trade)
			trade += 1
			at -= w + 0.05
	for i in 3: # passadiços cobertos de uma casa à outra
		var bz := -length * (0.24 + 0.27 * i)
		_walkway(Vector3(_path(bz, length, sway), rng.randf_range(8.5, 11.5), bz))
	for i in range(0, int(length / 7.0)): # lampiões na parede e lanternas soltas no ar
		var lz := 4.0 - i * 7.0
		var side := -1.0 if i % 2 == 0 else 1.0
		var x := _path(lz, length, sway)
		lamp(Vector3(x + side * 3.7, 4.6, lz), 1.0)
		box(Transform3D(Basis(), Vector3(x + side * 4.3, 5.5, lz)), Vector3(1.4, 0.08, 0.08), kind(Color("2a2623"), Detail.METAL))
		for _k in 3:
			lathe(Transform3D(Basis(), Vector3(x + rng.randf_range(-3.0, 3.0), rng.randf_range(7.0, 13.0), lz + rng.randf_range(-3, 3))), [Vector2(0, -0.2), Vector2(0.14, 0), Vector2(0, 0.24)], [Color("ffd994")], 6, 0.0, true)
	for _k in 34:
		var pz := rng.randf_range(-length + 6.0, -7.0)
		folk(Vector3(_path(pz, length, sway) + rng.randf_range(-3.0, 3.0), 0.02, pz), [Color("3a2f52"), Color("5a2a2f"), Color("2c4a46"), Color("3d3a36"), Color("7a5a2c")][rng.randi() % 5], rng.randf_range(1.25, 1.85))
	_vault(Vector3(_path(-length, length, sway), 0, -length - 16.0))


## Uma casa da rua: arcada de pedra com vitrine funda embaixo, andares de enxaimel ou cal que avançam, janela saliente, telhado íngreme e placa.
func _house(xf: Transform3D, w: float, trade: int) -> void:
	var floors := rng.randi_range(3, 5)
	var deep := rng.randf_range(8.0, 10.0)
	var skin := kind(PLASTERS[rng.randi() % PLASTERS.size()].darkened(rng.randf() * 0.15), PLASTER_CODE)
	var wood := kind([Color("3b2c22"), Color("2f4a44"), Color("5a2a26"), Color("2d3b57"), Color("4a3b1f")][rng.randi() % 5], WOOD_CODE)
	var half := rng.randf() < 0.55
	var lean := rng.randf_range(-0.03, 0.03)
	# o térreo
	box(xf * Transform3D(Basis(), Vector3(0, 2.0, -deep / 2 - 0.5)), Vector3(w, 4.4, deep), stone)
	for x: float in [-w / 2 + 0.35, w / 2 - 0.35]:
		box(xf * Transform3D(Basis(), Vector3(x, 2.0, 0.0)), Vector3(0.7, 4.4, 0.9), stone)
	box(xf * Transform3D(Basis(), Vector3(0, 3.75, 0.12)), Vector3(w, 0.9, 0.7), wood) # a tabuleta, com letras de metal
	for i in int(w * 1.3):
		box(xf * Transform3D(Basis(), Vector3(-w * 0.36 + i * w * 0.72 / int(w * 1.3), 3.78, 0.5)), Vector3(0.24, rng.randf_range(0.26, 0.46), 0.06), metal)
	box(xf * Transform3D(Basis(), Vector3(0, 4.3, 0.2)), Vector3(w + 0.1, 0.24, 1.0), lime)
	var door := -1.0 if rng.randf() < 0.5 else 1.0
	panes(xf * Transform3D(Basis(), Vector3(-door * w * 0.16, 0.85, -0.42)), w * 0.52, 2.35, wood, 6, 4, 0.55)
	_goods(xf * Transform3D(Basis(), Vector3(-door * w * 0.16, 0.9, 0.24)), w * 0.36, trade)
	box(xf * Transform3D(Basis(), Vector3(-door * w * 0.16, 0.35, -0.1)), Vector3(w * 0.56, 0.9, 0.8), wood)
	box(xf * Transform3D(Basis(), Vector3(door * w * 0.3, 1.35, -0.44)), Vector3(1.25, 2.7, 0.14), wood)
	panes(xf * Transform3D(Basis(), Vector3(door * w * 0.3, 1.5, -0.36)), 0.8, 1.0, wood, 2, 2)
	for s in 2:
		box(xf * Transform3D(Basis(), Vector3(door * w * 0.3, 0.1 - s * 0.12, 0.05 + s * 0.35)), Vector3(1.7, 0.26, 0.6), stone)
	# os andares
	var y := 4.4
	var out := 0.0
	var at := xf
	for f in floors:
		var h := rng.randf_range(3.0, 3.7)
		out += rng.randf_range(0.25, 0.6)
		at = xf * Transform3D(Basis(Vector3.BACK, lean * (f + 1)), Vector3(0, y, out))
		box(at * Transform3D(Basis(), Vector3(0, h / 2, -deep / 2 - 0.5)), Vector3(w, h, deep), skin)
		for k in int(w / 1.1): # cachorros de madeira sob o balanço
			box(at * Transform3D(Basis(Vector3.RIGHT, 0.6), Vector3(-w / 2 + 0.5 + k * 1.1, -0.2, -0.62)), Vector3(0.2, 0.24, 0.9), kind(TIMBER, WOOD_CODE))
		var front := at * Transform3D(Basis(), Vector3(0, 0, -0.5))
		if half:
			timbers(front, w, h)
		else:
			box(front * Transform3D(Basis(), Vector3(0, 0.05, 0.1)), Vector3(w + 0.1, 0.28, 0.4), lime)
		if f < 2 and w > 6.0 and rng.randf() < 0.6: # a janela saliente, com telhadinho
			panes(front * Transform3D(Basis(), Vector3(0, 0.8, 0.1)), w * 0.56, h - 1.4, wood, 7, 4, 0.8)
			lathe(front * Transform3D(Basis(), Vector3(0, h - 0.5, 0.3)), [Vector2(w * 0.34, 0), Vector2(w * 0.12, 0.5), Vector2(0, 0.6)], [copper], 8)
		else:
			var many := 2 if w < 7.0 else 3
			for k in many:
				panes(front * Transform3D(Basis(), Vector3((k - (many - 1) / 2.0) * w / many, 0.8, 0.08)), 1.15, h - 1.5, wood, 3, 4)
				if rng.randf() < 0.3:
					_flowers(front * Transform3D(Basis(), Vector3((k - (many - 1) / 2.0) * w / many, 0.55, 0.35)))
		y += h
	var roof := xf * Transform3D(Basis(Vector3.BACK, lean * floors), Vector3(0, y, out - deep / 2 - 0.5))
	var rise := w * rng.randf_range(0.95, 1.5)
	var cover := kind([Color("3d3f46"), Color("50403a"), Color("3f524d")][rng.randi() % 3], TILE_CODE)
	if rng.randf() < 0.22: # torrinha de esquina no lugar da empena
		steep(roof, w, deep, rise * 0.7, skin, cover)
		_turret(roof * Transform3D(Basis(), Vector3(w * 0.3, 0.5, deep * 0.45)), w * 0.2, w * 1.3)
	else:
		steep(roof, w, deep, rise, skin, cover)
		panes(roof * Transform3D(Basis(), Vector3(0, 0.5, deep / 2 + 0.06)), w * 0.24, minf(2.2, rise * 0.34), wood, 3, 4)
	for _k in rng.randi_range(1, 2):
		chimney(roof * Vector3(rng.randf_range(-0.3, 0.3) * w, rise * 0.3, -rng.randf_range(0.0, 0.3) * deep), rise * rng.randf_range(0.8, 1.1))
	_sign(xf * Transform3D(Basis(), Vector3(w * 0.5 - 0.3, 5.6, 0.9)), trade)


func _flowers(xf: Transform3D) -> void:
	box(xf, Vector3(1.2, 0.26, 0.3), kind(TIMBER, WOOD_CODE))
	for q in 6:
		lathe(xf * Transform3D(Basis(), Vector3((q - 2.5) * 0.2, 0.15, 0)), [Vector2(0, -0.12), Vector2(0.17, 0.02), Vector2(0, 0.2)], [kind([Color("8f3a34"), Color("b98a3c"), Color("56703f"), Color("56703f")][q % 4], GRASS_CODE)], 5)


func _walkway(at: Vector3) -> void:
	var wood := kind(TIMBER, WOOD_CODE)
	box(Transform3D(Basis(), at + Vector3(0, 1.5, 0)), Vector3(13.0, 3.0, 3.0), kind(Color("a4906c"), PLASTER_CODE))
	for s: float in [-1.0, 1.0]:
		var face := Transform3D(Basis() if s > 0 else Basis(Vector3.UP, PI), at + Vector3(0, 0, s * 1.5))
		timbers(face, 13.0, 3.0)
		for k in 5:
			panes(face * Transform3D(Basis(), Vector3((k - 2) * 1.7, 0.9, 0.06)), 1.0, 1.4, wood, 3, 3)
	steep(Transform3D(Basis(Vector3.UP, PI / 2), at + Vector3(0, 3.0, 0)), 3.4, 13.0, 2.6, lime, slate)
	for i in 8:
		var a := PI * i / 8
		var b := PI * (i + 1) / 8
		for s: float in [-1.45, 1.45]:
			quad(at + Vector3(-cos(a) * 4.4, sin(a) * 1.6 - 1.7, s), at + Vector3(-cos(b) * 4.4, sin(b) * 1.6 - 1.7, s), at + Vector3(-cos(b) * 4.4, 0.05, s), at + Vector3(-cos(a) * 4.4, 0.05, s), Vector3(0, 0, s), stone)
		quad(at + Vector3(-cos(a) * 4.4, sin(a) * 1.6 - 1.7, -1.45), at + Vector3(-cos(b) * 4.4, sin(b) * 1.6 - 1.7, -1.45), at + Vector3(-cos(b) * 4.4, sin(b) * 1.6 - 1.7, 1.45), at + Vector3(-cos(a) * 4.4, sin(a) * 1.6 - 1.7, 1.45), Vector3.DOWN, stone)
	lamp(at + Vector3(0, -0.9, 0), 1.1)


## A Casa do Cofre: escadaria, colunas de dois andares, porta de bronze e a cúpula que se vê da rua toda.
func _vault(at: Vector3) -> void:
	var pale := kind(Color("c9c0ac"), PLASTER_CODE)
	for i in 9:
		box(Transform3D(Basis(), at + Vector3(0, i * 0.34, 14.0 - i * 0.6)), Vector3(24.0 - i * 0.7, 0.36, 9.0), pale)
	box(Transform3D(Basis(), at + Vector3(0, 11.0, -4.0)), Vector3(30.0, 22.0, 20.0), pale)
	for i in 6:
		var x := -10.5 + i * 4.2
		lathe(Transform3D(Basis(), at + Vector3(x, 3.0, 9.0)), [Vector2(1.25, 0), Vector2(1.25, 0.7), Vector2(0.95, 0.9), Vector2(0.86, 13.0), Vector2(1.3, 13.6), Vector2(1.45, 14.4)], [pale, metal, pale, metal, pale], 14)
	box(Transform3D(Basis(), at + Vector3(0, 18.6, 7.6)), Vector3(27.0, 2.4, 6.0), pale)
	box(Transform3D(Basis(), at + Vector3(0, 18.6, 10.7)), Vector3(24.0, 0.9, 0.2), tile)
	for s: float in [-1.0, 1.0]:
		tri(at + Vector3(-14.0, 19.8, 7.6 + s * 3.0), at + Vector3(14.0, 19.8, 7.6 + s * 3.0), at + Vector3(0, 26.0, 7.6 + s * 3.0), Vector3(0, 0, s), pale)
		quad(at + Vector3(s * 14.6, 19.6, 4.4), at + Vector3(s * 14.6, 19.6, 11.0), at + Vector3(0, 26.6, 11.0), at + Vector3(0, 26.6, 4.4), Vector3(s * 0.4, 1, 0), slate)
		great_tower(at + Vector3(s * 16.0, 0, -2.0), 4.2, 31.0, 3.0, 0)
		lamp(at + Vector3(s * 9.0, 6.0, 15.5), 2.2)
		box(Transform3D(Basis(), at + Vector3(s * 9.0, 3.4, 15.5)), Vector3(1.5, 3.4, 1.5), pale)
	var door := Transform3D(Basis(), at + Vector3(0, 3.0, 6.1))
	lancet(door, 4.6, 10.0, metal)
	for i in 3:
		for s: float in [-1.0, 1.0]:
			lancet(Transform3D(Basis(), at + Vector3(s * (5.4 + i * 3.2), 5.0, 6.1)), 1.5, 8.0, tile)
	lathe(Transform3D(Basis(), at + Vector3(0, 21.6, -4.0)), [Vector2(11.4, 0), Vector2(11.4, 1.6), Vector2(10.0, 1.8)], [pale, metal], 24)
	_crown(Transform3D(Basis(), at + Vector3(0, 23.2, -4.0)), 9.6, 16, 0.0, 0)


# --- a vila da neve ------------------------------------------------------------------------------------------------------------------------

func _village() -> void:
	bend = rng.randf_range(5.0, 9.0) * (1.0 if rng.randf() < 0.5 else -1.0)
	var way := func(z: float) -> float: return sin(z / 100.0 * PI) * bend
	var white := kind(Color("dfe6ee"), PLASTER_CODE)
	var worn := kind(Color("6d6963"), STONE_CODE)
	const CELL := 6.0
	var deep := func(x: float, z: float) -> float: # o vale: a rua no fundo, encostas dos lados e a serra
		var off := absf(x - way.call(z) as float)
		return maxf(0.0, off - 24.0) * 0.16 + smoothstep(90.0, 420.0, off) * 150.0 * (1.0 - absf(noise.get_noise_2d(x * 0.5, z * 0.5)) * 1.6) + noise.get_noise_2d(x * 3.0, z * 3.0) * minf(2.0, maxf(0.0, off - 14.0) * 0.1)
	for i in 110:
		for k in 110:
			var at := [Vector2(-330 + i * CELL, 60 - k * CELL), Vector2(-324 + i * CELL, 60 - k * CELL), Vector2(-324 + i * CELL, 54 - k * CELL), Vector2(-330 + i * CELL, 54 - k * CELL)]
			var p: Array[Vector3] = []
			for c: Vector2 in at:
				p.append(Vector3(c.x, deep.call(c.x, c.y), c.y))
			quad(p[0], p[1], p[2], p[3], Vector3.UP, white)
	for i in 80: # a rua calçada, pisada, no meio da neve
		var z := 30.0 - i * 2.0
		box(Transform3D(Basis(Vector3.UP, rng.randf_range(-0.1, 0.1)), Vector3(way.call(z), -0.36, z)), Vector3(8.4 + rng.randf_range(-0.8, 0.8), 1.0, 2.3), worn)
	var trade := rng.randi() % TRADES
	for side: float in [-1.0, 1.0]:
		var at := 24.0
		while at > -112.0:
			var w := rng.randf_range(7.0, 11.0)
			var mid := at - w / 2
			_cottage(Transform3D(Basis(Vector3.UP, -side * PI / 2 + rng.randf_range(-0.12, 0.12)), Vector3((way.call(mid) as float) + side * rng.randf_range(6.4, 7.4), 0, mid)), w, trade, true)
			trade += 1
			at -= w + rng.randf_range(0.6, 3.2)
		for _k in 16: # as casas de trás, subindo a encosta
			var z := rng.randf_range(-150.0, 20.0)
			var x := (way.call(z) as float) + side * rng.randf_range(28.0, 62.0)
			_cottage(Transform3D(Basis(Vector3.UP, rng.randf() * TAU), Vector3(x, deep.call(x, z), z)), rng.randf_range(6.0, 9.0), 0, false)
	for i in 13:
		var z := 20.0 - i * 10.0
		var x := (way.call(z) as float) + (3.9 if i % 2 == 0 else -3.9)
		box(Transform3D(Basis(), Vector3(x, 1.8, z)), Vector3(0.16, 3.8, 0.16), kind(Color("2a2623"), Detail.METAL))
		lamp(Vector3(x, 4.2, z), 1.1)
	for _k in 26:
		var pz := rng.randf_range(-104.0, 4.0)
		folk(Vector3((way.call(pz) as float) + rng.randf_range(-3.4, 3.4), 0.15, pz), [Color("3a2f52"), Color("5a2a2f"), Color("2c4a46"), Color("3d3a36"), Color("7a5a2c")][rng.randi() % 5], rng.randf_range(1.3, 1.85))
	for _k in 420:
		var z := rng.randf_range(-540.0, 40.0)
		var off := rng.randf_range(24.0, 190.0) * (1.0 if rng.randf() < 0.5 else -1.0)
		var x := (way.call(z) as float) + off
		pine(Vector3(x, deep.call(x, z), z), rng.randf_range(8.0, 17.0))
	for s: float in [-1.0, 1.0]: # o pinheiro grande da praça, com velas acesas nos galhos
		var foot := Vector3((way.call(-52.0) as float) + s * 0.0, 0, -118.0)
		if s < 0:
			pine(foot, 19.0)
			for k in 60:
				var t := rng.randf()
				var a := rng.randf() * TAU
				lathe(Transform3D(Basis(), foot + Vector3(cos(a), 0, sin(a)) * 3.9 * (1.0 - t) + Vector3.UP * (3.4 + t * 14.0)), [Vector2(0, -0.16), Vector2(0.14, 0), Vector2(0, 0.22)], [Color("ffd994")], 5, 0.0, true)
	_station(Vector3((way.call(-20.0) as float) - 46.0, deep.call((way.call(-20.0) as float) - 46.0, -20.0), -20.0))


## Casa da vila: pedra embaixo, enxaimel em cima, telhado que quase toca o chão, chaminé, e a loja quando dá para a rua.
func _cottage(xf: Transform3D, w: float, trade: int, shop: bool) -> void:
	var deep := rng.randf_range(7.0, 9.0)
	var floors := rng.randi_range(1, 2) if shop else 1
	var skin := kind([Color("b7a284"), Color("a98d6d"), Color("8f8a80"), Color("9c7a5c")][rng.randi() % 4], PLASTER_CODE)
	var wood := kind([Color("3b2c22"), Color("5a2a26"), Color("2f4a44")][rng.randi() % 3], WOOD_CODE)
	box(xf * Transform3D(Basis(), Vector3(0, 0.8, -deep / 2)), Vector3(w, 5.0, deep), stone)
	var y := 3.3
	if shop:
		panes(xf * Transform3D(Basis(), Vector3(-w * 0.18, 0.8, 0.05)), w * 0.42, 1.9, wood, 6, 3, 0.7)
		_goods(xf * Transform3D(Basis(), Vector3(-w * 0.18, 0.86, 0.95)), w * 0.24, trade)
		_sign(xf * Transform3D(Basis(), Vector3(w * 0.44, 4.2, 0.4)), trade)
		lamp(xf * Vector3(w * 0.12, 2.9, 0.7), 0.7)
	else:
		panes(xf * Transform3D(Basis(), Vector3(-w * 0.2, 1.0, 0.05)), 1.5, 1.4, wood, 3, 3)
	box(xf * Transform3D(Basis(), Vector3(w * 0.28, 1.2, 0.05)), Vector3(1.2, 2.4, 0.2), wood)
	for f in floors:
		var h := 2.8
		var out := 0.5 * (f + 1)
		var at := xf * Transform3D(Basis(Vector3.BACK, rng.randf_range(-0.02, 0.02)), Vector3(0, y, out))
		box(at * Transform3D(Basis(), Vector3(0, h / 2, -deep / 2)), Vector3(w + 0.3 * f, h, deep), skin)
		timbers(at, w, h)
		for k: float in [-0.27, 0.27]:
			panes(at * Transform3D(Basis(), Vector3(k * w, 0.7, 0.06)), 1.2, 1.4, wood, 3, 3)
		for s: float in [-1.0, 1.0]:
			panes(at * Transform3D(Basis(Vector3.UP, s * PI / 2), Vector3(s * (w / 2 + 0.05), 0.7, -deep * 0.5)), 1.2, 1.4, wood, 3, 3)
		y += h
	var rise := w * rng.randf_range(0.85, 1.25)
	var roof := xf * Transform3D(Basis(), Vector3(0, y, -deep / 2 + 0.5 * floors))
	steep(roof, w * 1.06, deep + 0.6, rise, skin, kind(Color("dde5ee"), PLASTER_CODE) if rng.randf() < 0.86 else kind(Color("4b4440"), TILE_CODE))
	box(roof * Transform3D(Basis(), Vector3(0, rise + 0.12, 0)), Vector3(0.9, 0.34, deep + 1.6), kind(Color("e6edf4"), PLASTER_CODE))
	panes(roof * Transform3D(Basis(), Vector3(0, 0.5, deep / 2 + 0.36)), w * 0.2, rise * 0.28, wood, 3, 3)
	chimney(roof * Vector3(w * 0.24, rise * 0.2, -deep * 0.2), rise * 1.05)


## A estação: plataforma, cobertura de ferro, relógio e o trem noturno parado, com as janelas acesas.
func _station(at: Vector3) -> void:
	var iron := kind(Color("2f3d3a"), Detail.METAL)
	var coat := kind(Color("24486b"), Detail.METAL)
	box(Transform3D(Basis(), at + Vector3(0, -0.6, 0)), Vector3(9.0, 3.0, 80.0), stone)
	for i in 9:
		var z := -36.0 + i * 9.0
		box(Transform3D(Basis(), at + Vector3(1.0, 3.2, z)), Vector3(0.25, 5.0, 0.25), iron)
		lamp(at + Vector3(1.0, 4.6, z + 2.0), 0.9)
	for s: float in [-1.0, 1.0]:
		quad(at + Vector3(1.0, 6.6, -38), at + Vector3(1.0, 6.6, 38), at + Vector3(1.0 + s * 4.6, 5.4, 38), at + Vector3(1.0 + s * 4.6, 5.4, -38), Vector3(s * 0.3, 1, 0), slate)
	_cottage(Transform3D(Basis(Vector3.UP, -PI / 2), at + Vector3(3.6, 0.9, 0)), 10.0, 5, true)
	great_tower(at + Vector3(9.0, 0, 12.0), 2.6, 17.0, 2.0, 1)
	for c in 6: # os carros e a máquina
		var z := -30.0 + c * 11.6
		var mid := at + Vector3(-7.4, 2.4, z)
		if c < 5:
			box(Transform3D(Basis(), mid), Vector3(3.0, 2.9, 10.8), coat)
			lathe(Transform3D(Basis(Vector3.RIGHT, PI / 2), mid + Vector3(0, 1.2, -5.4)), [Vector2(0, 0), Vector2(1.75, 0), Vector2(1.75, 10.8), Vector2(0, 10.8)], [iron], 12)
			for k in 6:
				for s: float in [-1.0, 1.0]:
					panes(Transform3D(Basis(Vector3.UP, s * PI / 2), mid + Vector3(s * 1.52, -0.1, -4.4 + k * 1.75)), 1.1, 1.1, metal, 1, 2)
		else:
			lathe(Transform3D(Basis(Vector3.RIGHT, PI / 2), mid + Vector3(0, 0.3, -5.0)), [Vector2(0, 0), Vector2(1.6, 0), Vector2(1.6, 9.0), Vector2(1.2, 9.6), Vector2(0, 9.7)], [coat, coat, metal, iron], 14)
			lathe(Transform3D(Basis(), mid + Vector3(0, 1.6, 3.0)), [Vector2(0.4, 0), Vector2(0.35, 1.4), Vector2(0.7, 2.2)], [iron, metal], 10)
			box(Transform3D(Basis(), mid + Vector3(0, 0.9, -4.0)), Vector3(3.2, 3.6, 3.0), coat)
			lamp(mid + Vector3(0, 1.4, 5.0), 1.0)
		for k in 4:
			for s: float in [-1.0, 1.0]:
				lathe(Transform3D(Basis(Vector3.BACK, PI / 2), mid + Vector3(s * 1.3, -1.7, -4.0 + k * 2.6)), [Vector2(0, -0.1), Vector2(0.75, -0.1), Vector2(0.75, 0.1), Vector2(0, 0.1)], [iron], 12)


# --- a prisão ------------------------------------------------------------------------------------------------------------------------------

## A Ilha Calada: um anel de colunas de basalto rachado de um lado, oco até a água; celas em espiral por dentro e um farol frio preso por correntes.
func _prison() -> void:
	var black := [kind(Color("4a4f55"), Detail.ROCK), kind(Color("5b6067"), Detail.ROCK), kind(Color("3d4147"), Detail.ROCK)]
	var iron := kind(Color("1e2022"), Detail.METAL)
	var cold := Color("a9d6d2")
	var gap := PI / 2 + rng.randf_range(-0.12, 0.12) # a fenda, do lado de quem chega
	const INNER := 44.0
	for ring in 5:
		var d := INNER + 5.0 + ring * 9.0
		var n := int(TAU * d / 8.6)
		for i in n:
			var a := TAU * (i + 0.5 * (ring % 2)) / n
			var near := absf(angle_difference(a, gap))
			if near < 0.2:
				continue
			var lift: float = [104.0, 92.0, 62.0, 34.0, 13.0][ring] * (0.78 + 0.22 * sin(a * 2.0 + seed_turn()) - 0.42 * smoothstep(0.7, 0.2, near)) * rng.randf_range(0.82, 1.12)
			var at := Vector3(cos(a) * d, 0, sin(a) * d)
			lathe(Transform3D(Basis(Vector3.UP, 0.2), at), [Vector2(5.3, -12.0), Vector2(5.2, lift - 1.2), Vector2(4.7, lift), Vector2(0, lift + rng.randf_range(-0.5, 0.9))], [black[rng.randi() % 3]], 6)
			if ring in [1, 2] and lift > 40.0 and rng.randf() < 0.5: # fenda de vigia, cravada na coluna
				var out := Vector3(cos(a), 0, sin(a))
				box(Transform3D(Basis.looking_at(-out, Vector3.UP), at + out * 4.7 + Vector3.UP * (lift - 7.0)), Vector3(0.8, 3.0, 0.8), cold, true)
			if ring == 0 and i % 4 == 0: # espigões no alto, presos ao basalto
				lathe(Transform3D(Basis(Vector3(-sin(a), 0, cos(a)), 0.32), at + Vector3.UP * (lift - 2.0)), [Vector2(1.6, 0), Vector2(1.0, 8.0), Vector2(0, 22.0)], [iron], 4)
	for _i in 120: # destroços de coluna no mar
		var a := rng.randf() * TAU
		var d := rng.randf_range(98.0, 165.0)
		lathe(Transform3D(Basis(Vector3(rng.randf(), 0, rng.randf()).normalized(), rng.randf_range(0.0, 0.3)), Vector3(cos(a) * d, 0, sin(a) * d)), [Vector2(3.4, -10), Vector2(3.2, rng.randf_range(1.0, 26.0) * (1.3 - d / 165.0) + 1.0), Vector2(0, 2.0)], [black[1]], 6)
	# por dentro: a parede de celas, em espiral, com a passarela
	const TURNS := 7
	const PER := 44
	for i in TURNS * PER:
		var a := gap + 0.24 + TAU * i / PER
		if absf(angle_difference(a, gap)) < 0.22:
			continue
		var y := 6.0 + 84.0 * i / (TURNS * PER)
		var out := Vector3(cos(a), 0, sin(a))
		var facing := Transform3D(Basis.looking_at(out, Vector3.UP), out * (INNER + 0.4) + Vector3.UP * y)
		box(facing * Transform3D(Basis(), Vector3(0, 5.6, -1.2)), Vector3(6.6, 12.6, 2.0), black[i % 3])
		box(facing * Transform3D(Basis(), Vector3(0, 0, 1.4)), Vector3(6.6, 0.5, 3.0), iron)
		box(facing * Transform3D(Basis(), Vector3(0, 1.3, 2.8)), Vector3(6.6, 0.12, 0.12), iron)
		var lit := rng.randf() < 0.24
		quad(facing * Vector3(-0.8, 0.5, -0.15), facing * Vector3(0.8, 0.5, -0.15), facing * Vector3(0.8, 3.2, -0.15), facing * Vector3(-0.8, 3.2, -0.15), facing.basis.z, cold.darkened(0.25) if lit else Color("0a0d10"), true)
		for k in 5:
			box(facing * Transform3D(Basis(), Vector3(-0.8 + k * 0.4, 1.85, 0.0)), Vector3(0.08, 2.7, 0.08), iron)
	# o farol: agulha fina, sem janela, com a luz que nunca apaga
	lathe(Transform3D.IDENTITY, [Vector2(13, -10), Vector2(8.0, 4), Vector2(4.6, 22), Vector2(3.4, 98), Vector2(6.4, 107), Vector2(6.4, 109)], [black[0], black[1], black[2], black[0], iron], 6)
	lathe(Transform3D.IDENTITY, [Vector2(3.6, 109), Vector2(4.6, 114), Vector2(3.6, 119)], [Color("d8fff8")], 6, 0.0, true)
	for k in 6:
		var a := TAU * k / 6
		var claw := Vector3(cos(a), 0, sin(a))
		box(Transform3D(Basis(Vector3(-sin(a), 0, cos(a)), 0.12), claw * 5.6 + Vector3.UP * 116.0), Vector3(0.7, 17.0, 0.7), iron)
	lathe(Transform3D.IDENTITY, [Vector2(6.0, 122), Vector2(2.0, 126), Vector2(0, 142)], [iron], 6)
	lights.append(Vector3(0, 114, 0))
	for k in 5: # as correntes
		var a := gap + TAU * (k + 0.5) / 5
		var from := Vector3(cos(a) * 4.0, 100.0, sin(a) * 4.0)
		var to := Vector3(cos(a) * INNER, 74.0, sin(a) * INNER)
		for i in 26:
			var t := (i + 0.5) / 26.0
			var p := from.lerp(to, t) - Vector3.UP * sin(PI * t) * 9.0
			var ahead := from.lerp(to, t + 0.02) - Vector3.UP * sin(PI * (t + 0.02)) * 9.0
			var link := Transform3D(Basis.looking_at(ahead - p, Vector3.UP) * Basis(Vector3.BACK, PI / 2 * (i % 2)), p)
			for s: float in [-0.5, 0.5]:
				box(link * Transform3D(Basis(), Vector3(s, 0, 0)), Vector3(0.3, 0.3, 2.2), iron)
				box(link * Transform3D(Basis(), Vector3(0, 0, s * 2.0)), Vector3(1.2, 0.3, 0.3), iron)
	# o cais e a escada, na fenda
	var way := Vector3(cos(gap), 0, sin(gap))
	for i in 20:
		var d := 116.0 - i * 3.6
		box(Transform3D(Basis(Vector3.UP, -gap), way * d + Vector3.UP * (0.4 + i * 0.3)), Vector3(3.8, 1.2, 5.0), black[i % 3])
		if i % 5 == 0:
			for s: float in [-1.0, 1.0]:
				var post := way * d + Vector3(-way.z, 0, way.x) * s * 3.0 + Vector3.UP * (3.4 + i * 0.3)
				box(Transform3D(Basis(), post), Vector3(0.5, 6.0, 0.5), iron)
				lamp(post + Vector3.UP * 3.8, 1.6, cold)


func seed_turn() -> float:
	return float(rng.seed % 628) / 100.0
