extends "res://Scenes/render/arcane_places.gd"
## #1371: a casca dos prédios do mundo mágico NO JOGO: a mesma linguagem do castelo e da rua (torres, naves, vidros acesos, telhado íngreme), ajustada à planta que o
## motor deu. Paredes, portas e janelas de baixo são as do prédio de sempre; daqui vem o que sobe delas. Em metros, com a porta para +Z e o chão em y = 0.
## Cada semente, um prédio: planta das torres, remates, cores e sinal da escola são sorteados. Só dados (listas de vértices): pode rodar fora do fio principal.

const SIGNS: Array[String] = ["wands", "brooms", "potions", "books", "coins", "lanterns", "cages", "sweets"] ## a ordem dos ofícios de `_thing`

var wide := 10.0 ## a planta, em metros
var deep := 10.0
var high := 6.0 ## até onde vai a parede do motor
var door := 0.0 ## onde está a porta na fachada (x)
var plain := false ## a versão de longe: sem moldura, ameia nem enfeite
var solids: Array[AABB] = [] ## os volumes que sobem do telhado: quem voa dá a volta neles
var spout := Vector3.INF ## de onde sai a cascata


## `want` = {kind, sign, seed, wide, deep, high, door, fall}: tudo o que decide o desenho. Devolve listas de vértices, prontas para virar malha.
static func fit(want: Dictionary, far := false) -> Dictionary:
	var made := new()
	made.plain = far
	made.wide = want.wide
	made.deep = want.deep
	made.high = want.high
	made.door = want.door
	made._begin(int(want.seed))
	match String(want.kind):
		"castle": made._keep(float(want.get("fall", 0.0)))
		"vault": made._bank()
		"council": made._rotunda()
		"prison": made._basalt()
		"station": made._halt()
		"tavern": made._shopfront(String(want.get("sign", "")), true)
		_: made._shopfront(String(want.get("sign", "")), false)
	made._age()
	return {"body": [made.body_v, made.body_n, made.body_c], "glow": [made.glow_v, made.glow_n, made.glow_c], "solids": made.solids, "spout": made.spout}


## A cor da parede do motor neste prédio, a mesma pedra da casca (sai do primeiro sorteio de `_begin`).
static func wall_of(what: String, seed_value: int) -> Color:
	var dice := RandomNumberGenerator.new()
	dice.seed = seed_value * 7919 + 1371
	var tones: Array = HEAVY[dice.randi() % HEAVY.size()]
	match what:
		"prison": return Color("4a4f55")
		"vault": return Color("c9c0ac")
		"castle", "council": return tones[0]
	return PLASTERS[absi(seed_value) % PLASTERS.size()].darkened(0.08)


# --- de longe, menos peças: o sorteio segue igual, só não se desenha o miúdo --------------------------------------------------------------

func lancet(xf: Transform3D, w: float, h: float, frame: Color, split := false) -> void:
	var dice := rng.state
	if plain:
		var lit := rng.randf() < 0.7
		if lit and w > 0.5:
			quad(xf * Vector3(-w / 2, 0, 0.06), xf * Vector3(w / 2, 0, 0.06), xf * Vector3(w / 2, h, 0.06), xf * Vector3(-w / 2, h, 0.06), xf.basis.z, GLASS[rng.randi() % GLASS.size()], true)
	else:
		super(xf, w, h, frame, split)
	rng.state = dice
	rng.randi()


func panes(xf: Transform3D, w: float, h: float, wood: Color, cols: int, rows: int, bow := 0.0) -> void:
	var dice := rng.state
	if plain:
		quad(xf * Vector3(-w / 2, 0, 0.06 + bow), xf * Vector3(w / 2, 0, 0.06 + bow), xf * Vector3(w / 2, h, 0.06 + bow), xf * Vector3(-w / 2, h, 0.06 + bow), xf.basis.z, GLASS[rng.randi() % GLASS.size()], true)
	else:
		super(xf, w, h, wood, mini(cols, 4), mini(rows, 3), bow)
	rng.state = dice
	rng.randi()


func timbers(xf: Transform3D, w: float, h: float) -> void:
	if not plain:
		super(xf, w, h)


func _needle(xf: Transform3D, r: float, h: float) -> void:
	if not plain:
		super(xf, r, h)


func lamp(at: Vector3, size: float, color := Color("ffc878")) -> void:
	if not plain:
		super(at, size, color)


# --- o castelo ----------------------------------------------------------------------------------------------------------------------------

func _solid(at: Vector3, size: Vector3) -> void: # `at` = o meio da base
	solids.append(AABB(at - Vector3(size.x / 2, 0, size.z / 2), size))


func _spire(at: Vector3, r: float, tall: float, crown := -1) -> void:
	great_tower(at, r, tall, 0.5, crown)
	_solid(at, Vector3(r * 2.1, tall + r * 1.5, r * 2.1))


func _wing(xf: Transform3D, long: float, tall: float, across: float, pitch := 1.15) -> void:
	hall(xf, long, tall, across, 0.0, pitch)
	var turned := absf(xf.basis.x.z) > 0.5
	_solid(xf.origin, Vector3(across if turned else long, tall + across * pitch * 0.6, long if turned else across))


## Alas em volta de um pátio alto, a nave no meio, a torre-mestra fora do centro e as torres das quinas, que nascem no chão. `fall` = o lado da cascata (-1, 0 ou 1).
func _keep(fall: float) -> void:
	var size := clampf(minf(wide, deep) / 24.0, 0.5, 1.4)
	var turn := Basis(Vector3.UP, PI / 2)
	var plan := rng.randi() % 3
	var front := deep * rng.randf_range(0.26, 0.32)
	_wing(Transform3D(Basis(), Vector3(0, high, deep / 2 - front / 2)), wide * 0.9, rng.randf_range(6.0, 9.0) * size, front)
	_wing(Transform3D(Basis(), Vector3(0, high, -deep / 2 + front / 2)), wide * 0.86, rng.randf_range(9.0, 13.0) * size, front)
	for s: float in [-1.0, 1.0]:
		if plan == 1 and s > 0.0:
			continue
		_wing(Transform3D(turn, Vector3(s * (wide / 2 - front / 2), high, 0)), deep * 0.8, rng.randf_range(7.0, 11.0) * size, front * 0.9)
	var nave := wide * float([0.0, 0.14, -0.16][plan])
	_wing(Transform3D(turn, Vector3(nave, high, 0)), deep * 0.96, rng.randf_range(15.0, 19.0) * size, front * 1.1, 1.5)
	for sx: float in [-1.0, 1.0]: # as quinas: torres que vêm do chão
		for sz: float in [-1.0, 1.0]:
			var r := rng.randf_range(2.1, 3.3) * size
			_spire(Vector3(sx * (wide / 2 - r * 0.35), 0, sz * (deep / 2 - r * 0.35)), r, high + rng.randf_range(13.0, 30.0) * size)
	for _i in rng.randi_range(2, 4): # as de dentro, de alturas soltas
		_spire(Vector3(rng.randf_range(-0.36, 0.36) * wide, high, rng.randf_range(-0.3, 0.3) * deep), rng.randf_range(1.7, 2.8) * size, rng.randf_range(20.0, 34.0) * size)
	var heart := Vector3(-nave * 1.2 + rng.randf_range(-0.08, 0.08) * wide, high, -deep * 0.12)
	var tall := rng.randf_range(44.0, 56.0) * size
	_spire(heart, 4.6 * size, tall, 9)
	_shrunk(heart + Vector3.UP * (tall + 4.0 * size), 0.42 * size, func() -> void: _emblem(Vector3.ZERO, 0.0, rng.randi() % 4))
	_plinth(stone, 5)
	_gate(4.6, 7.4 * size + 1.4)
	if fall != 0.0:
		spout = Vector3(fall * (wide / 2 + 0.2), high + 7.5 * size, 0)
		_mouth(Transform3D(Basis(Vector3.UP, fall * PI / 2), spout), 3.4)


## O que `draw` desenhar em volta da origem, posto em `at` e encolhido.
func _shrunk(at: Vector3, by: float, draw: Callable) -> void:
	var from := body_v.size()
	var lit := glow_v.size()
	draw.call()
	for i in range(from, body_v.size()):
		body_v[i] = at + body_v[i] * by
	for i in range(lit, glow_v.size()):
		glow_v[i] = at + glow_v[i] * by


## Contrafortes e rodapé em volta da parede do motor, entre uma janela e outra (elas ficam no meio da célula), sem tapar a porta.
func _plinth(color: Color, every: int) -> void:
	var step := 1.5
	for side in 4:
		var along := side % 2 == 0
		var long := wide if along else deep
		var face := Transform3D(Basis(Vector3.UP, PI / 2 * side), Vector3.ZERO) * Transform3D(Basis(), Vector3(0, 0, (deep if along else wide) / 2))
		var cells := int(round(long / step))
		for i in range(every, cells, every):
			var x := -long / 2 + i * step
			if side == 0 and absf(x - door) < 3.4:
				continue
			box(face * Transform3D(Basis(), Vector3(x, high * 0.45, 0.35)), Vector3(0.6, high * 0.9, 0.8), color)
			if not plain:
				box(face * Transform3D(Basis(Vector3.RIGHT, 0.5), Vector3(x, high * 0.93, 0.3)), Vector3(0.7, 0.3, 0.9), lime)
		box(face * Transform3D(Basis(), Vector3(0, high - 0.1, 0.2)), Vector3(long + 0.6, 0.5, 0.6), lime)


## O portal: dois pilares com lanterna e um arco alto por cima da porta do motor, que fica livre.
func _gate(across: float, tall: float) -> void:
	var at := Transform3D(Basis(), Vector3(door, 0, deep / 2 + 0.3))
	for s: float in [-1.0, 1.0]:
		box(at * Transform3D(Basis(), Vector3(s * across / 2, tall * 0.36, 0.2)), Vector3(0.9, tall * 0.72, 1.3), stone)
		box(at * Transform3D(Basis(), Vector3(s * across / 2, tall * 0.74, 0.2)), Vector3(1.3, 0.4, 1.7), lime)
		_needle(at * Transform3D(Basis(), Vector3(s * across / 2, tall * 0.76, 0.2)), 0.5, 3.0)
		lamp(at * Vector3(s * (across / 2 - 0.1), 2.7, 1.2), 0.8)
	var last := Vector2(-across / 2, tall * 0.72)
	for i in range(1, 9):
		var a := PI * i / 8.0
		var next := Vector2(-cos(a) * across / 2, tall * 0.72 + sin(a) * tall * 0.3)
		var mid := (last + next) / 2
		box(at * Transform3D(Basis(Vector3.BACK, (next - last).angle()), Vector3(mid.x, mid.y, 0.2)), Vector3(last.distance_to(next) + 0.15, 0.5, 1.1), lime if i % 2 == 0 else tile)
		last = next
	lancet(at * Transform3D(Basis(), Vector3(0, tall * 0.5, -0.2)), across * 0.4, tall * 0.4, lime, true)


## A boca de pedra por onde a água sai da parede.
func _mouth(at: Transform3D, across: float) -> void:
	for i in 8:
		var a := PI * (i + 0.5) / 8
		box(at * Transform3D(Basis(Vector3.BACK, a + PI / 2), Vector3(cos(a) * across * 0.62, sin(a) * across * 0.62, 0.3)), Vector3(across * 0.26, 0.6, 1.2), lime)
	box(at * Transform3D(Basis(), Vector3(0, -0.3, 0.5)), Vector3(across * 1.5, 0.5, 1.8), stone)
	for i in 6:
		var p := PI * i / 6
		var q := PI * (i + 1) / 6
		tri(at * Vector3(0, 0, 0.1), at * Vector3(cos(p) * across * 0.6, sin(p) * across * 0.6, 0.1), at * Vector3(cos(q) * across * 0.6, sin(q) * across * 0.6, 0.1), at.basis.z, Color("14181b"))


# --- a rua ---------------------------------------------------------------------------------------------------------------------------------

## A loja torta: vitrine no térreo, andares em balanço, telhado íngreme e a placa do ofício. A taverna é mais baixa e larga, com mais chaminés e luz.
func _shopfront(sign: String, inn: bool) -> void:
	var skin := kind(PLASTERS[rng.randi() % PLASTERS.size()].darkened(rng.randf() * 0.12), PLASTER_CODE)
	var wood := kind([Color("3b2c22"), Color("2f4a44"), Color("5a2a26"), Color("2d3b57"), Color("4a3b1f")][rng.randi() % 5], WOOD_CODE)
	var side := -1.0 if door > 0.0 or (door == 0.0 and rng.randf() < 0.5) else 1.0
	var face := Transform3D(Basis(), Vector3(0, 0, deep / 2 + 0.05))
	var free := wide / 2 - side * door - 1.3 # da porta à quina do lado da vitrine
	if free > 1.6:
		var bay := face * Transform3D(Basis(), Vector3(side * (wide / 2 - free / 2), 0, 0))
		panes(bay * Transform3D(Basis(), Vector3(0, 0.8, 0.1)), free * 0.86, 1.7, wood, 5, 3, 0.5)
		box(bay * Transform3D(Basis(), Vector3(0, 0.4, 0.3)), Vector3(free * 0.92, 0.8, 0.6), wood)
		if not plain:
			_wares(bay * Transform3D(Basis(), Vector3(0, 0.84, 0.36)), free * 0.6, sign)
	box(face * Transform3D(Basis(), Vector3(0, 2.86, 0.2)), Vector3(wide, 0.62, 0.5), wood)
	if not plain:
		for i in int(wide * 1.2):
			box(face * Transform3D(Basis(), Vector3(-wide * 0.34 + i * wide * 0.68 / int(wide * 1.2), 2.88, 0.47)), Vector3(0.2, rng.randf_range(0.2, 0.36), 0.05), metal)
	box(face * Transform3D(Basis(), Vector3(0, 3.24, 0.24)), Vector3(wide + 0.1, 0.16, 0.8), lime)
	var y := high
	var out := 0.0
	var lean := rng.randf_range(-0.035, 0.035)
	var floors := rng.randi_range(1, 2) if inn else rng.randi_range(2, 3)
	for f in floors:
		var h := rng.randf_range(2.7, 3.3)
		out += rng.randf_range(0.2, 0.45)
		var at := Transform3D(Basis(Vector3.BACK, lean * (f + 1)), Vector3(0, y, 0))
		box(at * Transform3D(Basis(), Vector3(0, h / 2, 0)), Vector3(wide + out, h, deep + out), skin)
		for turn in 4:
			var along := turn % 2 == 0
			var long := (wide if along else deep) + out
			var front := at * Transform3D(Basis(Vector3.UP, PI / 2 * turn), Vector3.ZERO) * Transform3D(Basis(), Vector3(0, 0, ((deep if along else wide) + out) / 2))
			timbers(front, long, h)
			if turn == 0 and f == 0 and rng.randf() < 0.7:
				panes(front * Transform3D(Basis(), Vector3(0, 0.7, 0.1)), long * 0.5, h - 1.1, wood, 6, 3, 0.7)
				continue
			var many := maxi(2, int(long / 3.6))
			for k in many:
				panes(front * Transform3D(Basis(), Vector3((k - (many - 1) / 2.0) * long / many, 0.8, 0.08)), 1.1, h - 1.4, wood, 3, 3)
				if turn == 0 and not plain and rng.randf() < 0.4:
					_flowers(front * Transform3D(Basis(), Vector3((k - (many - 1) / 2.0) * long / many, 0.55, 0.35)))
		y += h
	var rise := wide * rng.randf_range(0.7, 1.05)
	var roof := Transform3D(Basis(Vector3.BACK, lean * floors), Vector3(0, y, 0))
	steep(roof, wide + out, deep + out, rise, skin, kind([Color("3d3f46"), Color("50403a"), Color("3f524d")][rng.randi() % 3], TILE_CODE))
	_solid(Vector3(0, high, 0), Vector3(wide, y - high + rise * 0.5, deep))
	panes(roof * Transform3D(Basis(), Vector3(0, 0.4, (deep + out) / 2 + 0.06)), wide * 0.2, minf(2.0, rise * 0.3), wood, 3, 3)
	if rng.randf() < 0.45:
		_turret(roof * Transform3D(Basis(), Vector3(-side * wide * 0.38, 0.0, deep * 0.4)), wide * 0.13, wide * 0.8)
	for _k in rng.randi_range(1, 2) + (1 if inn else 0):
		chimney(roof * Vector3(rng.randf_range(-0.32, 0.32) * wide, rise * 0.25, rng.randf_range(-0.36, 0.1) * deep), rise * rng.randf_range(0.8, 1.05))
	lamp(face * Vector3(door + side * 1.1, 2.3, 0.6), 0.6)
	if not plain:
		_board(face * Transform3D(Basis(), Vector3(-side * (wide / 2 - 0.5), 4.6, 0.2)), sign)
		if inn: # varal de lanternas na fachada
			for i in 7:
				lantern(face * Vector3(lerpf(-wide / 2, wide / 2, i / 6.0), 4.4 - sin(PI * i / 6.0) * 0.6, 1.0), 0.34, [Color("ffd27a"), Color("ffb765"), Color("ffe6a6")][i % 3])


func _wares(xf: Transform3D, w: float, sign: String) -> void:
	var many := maxi(3, int(w / 0.5))
	for i in many:
		_ware(xf * Transform3D(Basis(), Vector3(-w / 2 + w * (i + 0.5) / many, 0, 0)), sign, 0.42, i)


func _board(xf: Transform3D, sign: String) -> void:
	box(xf * Transform3D(Basis(), Vector3(0, 0.75, 0.5)), Vector3(0.08, 0.08, 1.7), Color("4a3c30"))
	box(xf * Transform3D(Basis(), Vector3(0, 0.55, 0.9)), Vector3(0.04, 0.4, 0.04), paint[5])
	_ware(xf * Transform3D(Basis(Vector3.UP, PI / 2), Vector3(0, -0.7, 0.9)), sign, 1.1, 0)


func _ware(xf: Transform3D, sign: String, s: float, i: int) -> void:
	var cloth := kind([Color("3a2f55"), Color("7a2f38"), Color("2f4a44"), Color("23385c")][i % 4], Detail.FABRIC)
	match sign:
		"robes": # manto no cabide e chapéu
			lathe(xf, [Vector2(0.34, 0) * s, Vector2(0.2, 0.5) * s, Vector2(0.22, 0.68) * s, Vector2(0.05, 0.76) * s], [cloth, cloth.lightened(0.06), cloth], 8)
			lathe(xf, [Vector2(0.26, 0.8) * s, Vector2(0.12, 0.83) * s, Vector2(0.07, 1.0) * s, Vector2(0, 1.12) * s], [cloth.darkened(0.2)], 8)
		"mugs": # caneca com espuma
			lathe(xf, [Vector2(0, 0) * s, Vector2(0.28, 0) * s, Vector2(0.3, 0.1) * s, Vector2(0.27, 0.7) * s], [metal, kind(Color("8a5a34"), WOOD_CODE), metal], 10)
			lathe(xf, [Vector2(0.27, 0.7) * s, Vector2(0.3, 0.84) * s, Vector2(0, 0.92) * s], [Color("f2ead6")], 10)
			box(xf * Transform3D(Basis(), Vector3(0.38, 0.38, 0) * s), Vector3(0.12, 0.42, 0.1) * s, metal)
		_:
			_thing(xf, maxi(0, SIGNS.find(sign)), s, i)


# --- o cofre, o conselho, a prisão e a parada ------------------------------------------------------------------------------------------------

func _bank() -> void:
	var pale := kind(Color("c9c0ac"), PLASTER_CODE)
	var size := minf(wide, deep)
	var porch := deep / 2 + 0.9
	for i in 6: # colunas, longe da porta
		var x := -wide / 2 + 0.9 + i * (wide - 1.8) / 5.0
		if absf(x - door) < 1.5:
			continue
		lathe(Transform3D(Basis(), Vector3(x, 0, porch)), [Vector2(0.75, 0), Vector2(0.75, 0.5), Vector2(0.55, 0.65), Vector2(0.5, high - 0.6), Vector2(0.8, high - 0.2), Vector2(0.85, high + 0.2)], [pale, metal, pale, metal, pale], 6 if plain else 12)
	box(Transform3D(Basis(), Vector3(0, high + 0.9, porch - 0.6)), Vector3(wide + 0.8, 1.5, 3.0), pale)
	box(Transform3D(Basis(), Vector3(0, high + 0.9, porch + 0.95)), Vector3(wide * 0.8, 0.6, 0.14), tile)
	for s: float in [-1.0, 1.0]:
		tri(Vector3(-wide / 2 - 0.5, high + 1.6, porch - 0.6 + s * 1.5), Vector3(wide / 2 + 0.5, high + 1.6, porch - 0.6 + s * 1.5), Vector3(0, high + 5.0, porch - 0.6 + s * 1.5), Vector3(0, 0, s), pale)
		quad(Vector3(s * (wide / 2 + 0.8), high + 1.5, porch - 2.4), Vector3(s * (wide / 2 + 0.8), high + 1.5, porch + 1.1), Vector3(0, high + 5.3, porch + 1.1), Vector3(0, high + 5.3, porch - 2.4), Vector3(s * 0.4, 1, 0), slate)
		_spire(Vector3(s * (wide / 2 - 1.2), high, -deep * 0.3), 1.7, 13.0, 0)
		lamp(Vector3(door + s * 1.9, 2.8, deep / 2 + 0.7), 0.8)
	box(Transform3D(Basis(), Vector3(0, high + 2.6, -0.4)), Vector3(wide * 0.98, 5.2, deep * 0.94), pale)
	facade(Transform3D(Basis(Vector3.UP, PI / 2), Vector3(wide * 0.49, high - 1.0, -0.4)), deep * 0.9, 7.6, false)
	facade(Transform3D(Basis(Vector3.UP, -PI / 2), Vector3(-wide * 0.49, high - 1.0, -0.4)), deep * 0.9, 7.6, false)
	lathe(Transform3D(Basis(), Vector3(0, high + 5.0, -0.4)), [Vector2(size * 0.44, 0), Vector2(size * 0.44, 1.2), Vector2(size * 0.38, 1.4)], [pale, metal], 20)
	_crown(Transform3D(Basis(), Vector3(0, high + 6.2, -0.4)), size * 0.36, 12, 0.0, 0)
	_solid(Vector3(0, high, -0.4), Vector3(wide * 0.9, 6.0 + size * 0.7, deep * 0.9))


## A casa do conselho: um tambor de janelas altas sob uma cúpula larga, cercado de sete agulhas, uma para cada cadeira.
func _rotunda() -> void:
	var r := minf(wide, deep) * 0.5
	var at := Transform3D(Basis(), Vector3(0, high, 0))
	_plinth(stone, 4)
	_gate(4.0, 7.0)
	var tall := rng.randf_range(9.0, 12.0)
	lathe(at, [Vector2(r * 1.02, 0), Vector2(r * 0.98, 1.0), Vector2(r * 0.94, tall)], [tile, lime], 14)
	for s in 14:
		var a := TAU * (s + 0.5) / 14
		var out := Vector3(cos(a), 0, sin(a))
		lancet(at * Transform3D(Basis.looking_at(-out, Vector3.UP), out * r * 0.945 + Vector3.UP * 1.6), 1.5, tall - 3.0, lime, true)
	lathe(at, [Vector2(r * 0.94, tall - 0.5), Vector2(r * 1.08, tall), Vector2(r * 1.08, tall + 0.8), Vector2(r * 0.96, tall + 0.8)], [lime, stone], 14)
	_crown(at * Transform3D(Basis(), Vector3(0, tall + 0.4, 0)), r * 0.94, 14, 0.0, 0)
	for k in 7:
		var a := TAU * (k + 0.5) / 7 + PI / 2
		_turret(at * Transform3D(Basis(), Vector3(cos(a) * r * 1.04, tall * 0.3, sin(a) * r * 1.04)), 0.9, tall * rng.randf_range(1.0, 1.4))
	_solid(Vector3(0, high, 0), Vector3(r * 2, tall + r * 1.8, r * 2))


## A prisão: colunas de basalto rachadas em volta das celas, espigões e um farol frio que nunca apaga.
func _basalt() -> void:
	var black := [kind(Color("4a4f55"), Detail.ROCK), kind(Color("5b6067"), Detail.ROCK), kind(Color("3d4147"), Detail.ROCK)]
	var iron := kind(Color("1e2022"), Detail.METAL)
	var cold := Color("a9d6d2")
	for ring in 2:
		var many := 26 if ring == 0 else 18
		for i in many:
			var a := TAU * (i + rng.randf_range(-0.2, 0.2)) / many
			var out := Vector2(cos(a), sin(a))
			var edge := out / maxf(absf(out.x) / (wide / 2), absf(out.y) / (deep / 2)) # na linha da parede
			var foot := edge + out * 0.5 if ring == 0 else edge * 0.62
			var lift := high + (rng.randf_range(3.0, 16.0) if ring == 0 else rng.randf_range(12.0, 24.0))
			if ring == 0 and absf(foot.x - door) < 2.2 and foot.y > 0.0:
				continue
			lathe(Transform3D(Basis(Vector3.UP, a), Vector3(foot.x, 0.0 if ring == 0 else high, foot.y)), [Vector2(1.25, 0), Vector2(1.15, lift - 0.8), Vector2(0.95, lift), Vector2(0, lift + rng.randf_range(-0.3, 0.7))], [black[rng.randi() % 3]], 6)
			if rng.randf() < 0.3:
				box(Transform3D(Basis(Vector3.UP, -a), Vector3(foot.x, lift - 3.0, foot.y) + Vector3(out.x, 0, out.y) * 1.02), Vector3(0.3, 1.4, 0.4), cold, true)
			if rng.randf() < 0.35 and not plain:
				lathe(Transform3D(Basis(Vector3(-out.y, 0, out.x), 0.3), Vector3(foot.x, lift - 0.8, foot.y)), [Vector2(0.4, 0), Vector2(0.25, 2.0), Vector2(0, 5.5)], [iron], 4)
	lathe(Transform3D(Basis(), Vector3(0, high, 0)), [Vector2(3.0, 0), Vector2(1.6, 6), Vector2(1.2, 27), Vector2(2.2, 30), Vector2(2.2, 31)], [black[0], black[1], black[2], iron], 6)
	lathe(Transform3D(Basis(), Vector3(0, high + 31.0, 0)), [Vector2(1.2, 0), Vector2(1.6, 1.6), Vector2(1.2, 3.2)], [Color("d8fff8")], 6, 0.0, true)
	lathe(Transform3D(Basis(), Vector3(0, high + 34.4, 0)), [Vector2(2.0, 0), Vector2(0.7, 1.4), Vector2(0, 7.0)], [iron], 6)
	_solid(Vector3(0, high, 0), Vector3(wide * 0.8, 22.0, deep * 0.8))


## A estação: telhado de ferro e vidro, relógio e torre baixa.
func _halt() -> void:
	var iron := kind(Color("2f3d3a"), Detail.METAL)
	var skin := kind(Color("8c4a3a"), STONE_CODE)
	box(Transform3D(Basis(), Vector3(0, high + 0.5, 0)), Vector3(wide + 0.3, 1.0, deep + 0.3), lime)
	steep(Transform3D(Basis(Vector3.UP, PI / 2), Vector3(0, high + 0.9, 0)), deep, wide, deep * 0.55, skin, slate)
	var tower := Vector3(-signf(door + 0.01) * (wide / 2 - 1.7), 0, 0)
	var tall := rng.randf_range(8.4, 13.0)
	box(Transform3D(Basis(), tower + Vector3.UP * (high + tall / 2)), Vector3(3.0, tall, 3.0), skin)
	lathe(Transform3D(Basis(), tower + Vector3.UP * (high + tall)), [Vector2(2.6, 0), Vector2(1.2, 1.8), Vector2(0, 5.4)], [copper, slate], 4, PI / 4)
	for turn in 4: # o relógio, nas quatro faces
		var face := Transform3D(Basis(Vector3.UP, PI / 2 * turn), tower + Vector3.UP * (high + tall - 2.2)) * Transform3D(Basis(Vector3.RIGHT, PI / 2), Vector3(0, 0, 1.52))
		lathe(face, [Vector2(0, 0.0), Vector2(1.0, 0.0), Vector2(1.0, 0.08), Vector2(0, 0.08)], [Color("fff0cc")], 14, 0.0, true)
		lathe(face, [Vector2(1.2, -0.05), Vector2(1.2, 0.16), Vector2(1.0, 0.16)], [iron], 14)
		for hand: Array in [[0.62, 0.6], [0.86, -1.9]]:
			box(face * Transform3D(Basis(Vector3.UP, hand[1]), Vector3(0, 0.12, 0)) * Transform3D(Basis(), Vector3(0, 0, -hand[0] / 2)), Vector3(0.09, 0.05, hand[0]), iron)
	for s: float in [-1.0, 1.0]: # a marquise do lado da porta
		quad(Vector3(s * wide / 2, high - 0.3, deep / 2), Vector3(0, high - 0.3, deep / 2), Vector3(0, high - 0.7, deep / 2 + 1.7), Vector3(s * wide / 2, high - 0.7, deep / 2 + 1.7), Vector3.UP, slate)
		lamp(Vector3(door + s * 1.6, high - 0.9, deep / 2 + 0.8), 0.6)
	_solid(Vector3(0, high, 0), Vector3(wide, 3.4, deep))
