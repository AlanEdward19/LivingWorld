extends RefCounted
## #1369: os prédios de todos na cidade pequena: a rua do comércio, o café-cinema, o colégio, o centro médico, a prefeitura, a igreja, a mansão de pedra e a fábrica.
## Quem escolhe a peça pelo nome é `country_front.gd`.

const Kit := preload("res://Scenes/render/country_kit.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")
const Farm := preload("res://Scenes/render/country_farm.gd")
const Urban := preload("res://Scenes/render/urban_front.gd")
const WHITE := Color("f2efe6")
const STONE := Color("cfc7b5")
const DARK := Color("26282b")
const STEEL := Color("a9b0b3")
const STORY := 2.0


static func draw(kit: Kit, it: Dictionary) -> void:
	match String(it.kind):
		"church":
			_church(kit, it)
		"water":
			_water(kit)
		"bleachers":
			_bleachers(kit)
		"welcome":
			_welcome(kit, it)
		"manor":
			_manor(kit, it)
		"rampart":
			_rampart(kit, it)
		"gate":
			_gate(kit, it)
		"wing":
			_wing(kit, it)
		"plant":
			_plant(kit, it)
		"shed":
			_shed(kit)
		"gym":
			_gym(kit)
		"school":
			_school(kit, it)
		"clinic":
			_clinic(kit, it)
		"cinema":
			_cinema(kit, it)
		"hall":
			_hall(kit, it)
		"fuel":
			_fuel(kit, it)
		"fire":
			_fire(kit, it)
		_:
			_store(kit, it)


static func _floors(kit: Kit) -> int:
	return maxi(roundi(kit.high / STORY), 1)


## A platibanda da rua do comércio: a parede que sobe acima do telhado, com a cornija e as mãozinhas.
static func _cornice(kit: Kit, long: float, up: float, wall: Color, trim: Color, step := false) -> void:
	kit.box(Vector3(long, up, 0.22), Vector3(0, kit.high + up / 2.0, -0.1), wall)
	kit.box(Vector3(long + 0.24, 0.13, 0.42), Vector3(0, kit.high + up, 0.02), trim)
	kit.box(Vector3(long + 0.12, 0.1, 0.24), Vector3(0, kit.high + up - 0.38, 0.02), trim)
	for i in int(long / 0.5):
		kit.box(Vector3(0.1, 0.24, 0.2), Vector3((i + 0.5) * 0.5 - int(long / 0.5) * 0.25, kit.high + up - 0.2, 0.08), trim)
	if step:
		kit.box(Vector3(long * 0.4, 0.5, 0.22), Vector3(0, kit.high + up + 0.3, -0.1), wall)
		kit.box(Vector3(long * 0.4 + 0.2, 0.1, 0.34), Vector3(0, kit.high + up + 0.58, -0.02), trim)


## As fiadas do tijolo: linhas finas que marcam a parede de longe, os cantos e a cinta entre os andares.
static func _brick(kit: Kit, wall: Color, trim: Color, floors: int) -> void:
	for side in 4:
		var long := kit.face(side)
		for s: float in [-1.0, 1.0]:
			for i in int(kit.high / 0.4):
				kit.box(Vector3(0.34 if i % 2 == 0 else 0.22, 0.36, 0.05), Vector3(s * (long / 2.0 - (0.16 if i % 2 == 0 else 0.1)), 0.2 + i * 0.4, 0.02), wall.darkened(0.14))
		for i in int(kit.high / 0.25):
			kit.box(Vector3(long, 0.018, 0.012), Vector3(0, 0.25 * (i + 1), 0.004), wall.lightened(0.16))
		for level in range(1, floors + 1):
			kit.box(Vector3(long + 0.06, 0.14, 0.1), Vector3(0, level * STORY - 0.05, 0.03), trim)
		kit.box(Vector3(long + 0.06, 0.3, 0.08), Vector3(0, 0.15, 0.03), Color("7d786e"), Detail.STONE)


## Vitrine de madeira: vidro grande, rodapé de almofadas, bandeira e pilastras; deixa livre o vão da porta.
static func _shopfront(kit: Kit, long: float, paint: Color) -> void:
	var half := long / 2.0 - 0.35
	for part: Array in [[-half, kit.door - 0.65], [kit.door + 0.65, half]]:
		var size: float = part[1] - part[0]
		if size < 0.5:
			continue
		var mid: float = (part[0] + part[1]) / 2.0
		kit.glass.append([kit.base * kit.here * Transform3D(Basis.IDENTITY, Vector3(mid, 1.05, 0.03)), Vector3(size, 1.2, 0.04)])
		kit.box(Vector3(size, 0.4, 0.1), Vector3(mid, 0.22, 0.05), paint)
		var bays := maxi(int(size / 0.95), 1)
		for i in bays + 1:
			kit.box(Vector3(0.07, 1.35, 0.12), Vector3(part[0] + size * i / bays, 1.05, 0.06), paint)
		for i in bays:
			kit.box(Vector3(size / bays - 0.2, 0.22, 0.03), Vector3(part[0] + size * (i + 0.5) / bays, 0.22, 0.11), paint.lightened(0.15))
		kit.box(Vector3(size + 0.1, 0.07, 0.14), Vector3(mid, 0.44, 0.07), paint.darkened(0.2))
		kit.box(Vector3(size + 0.1, 0.07, 0.12), Vector3(mid, 1.65, 0.06), paint)
	for s: float in [-1.0, 1.0]:
		kit.box(Vector3(0.26, STORY - 0.2, 0.16), Vector3(s * (long / 2.0 - 0.14), STORY / 2.0 - 0.1, 0.07), paint.darkened(0.15))
		kit.box(Vector3(0.1, 1.5, 0.12), Vector3(kit.door + s * 0.55, 0.75, 0.06), paint)


static func _awning(kit: Kit, long: float, color: Color, y: float) -> void:
	var count := maxi(int(long / 0.42), 2)
	for i in count:
		var x := (i + 0.5) * long / count - long / 2.0
		var cloth := color if i % 2 == 0 else Color("efe9dc")
		kit.box(Vector3(long / count, 0.035, 0.72), Vector3(x, y, 0.34), cloth, 0, Vector3(20, 0, 0)) # #214: 1 m de toldo, com a saia acima da cabeça
		kit.box(Vector3(long / count, 0.12, 0.025), Vector3(x, y - 0.17, 0.67), cloth)


static func _store(kit: Kit, it: Dictionary) -> void:
	var said := String(it.name).to_lower()
	var paint := Color("2f4a3f")
	var cloth := ""
	for entry in Urban.LOOKS:
		for word in entry[0]:
			if word in said and entry[2] != "":
				paint = Color(String(entry[2]))
				cloth = entry[3]
	if "flor" in said:
		paint = Color("6a7f4a")
		cloth = "d98aa0"
	elif "barbearia" in said:
		paint = Color("294a6b")
	var floors := _floors(kit)
	var luck := posmod(hash([int(it.get("id", 0)), said]), 10)
	var trim: Color = [WHITE, STONE, Color("5b6b62"), Color("d8c8a0")][luck % 4]
	_brick(kit, it.wall, trim, floors)
	var public := "banco" in said or "delegacia" in said
	var long := kit.face(0)
	if public:
		for i in 4: # quatro pilastras de pedra
			kit.box(Vector3(0.34, kit.high, 0.2), Vector3((i - 1.5) * (long - 0.5) / 3.0, kit.high / 2.0, 0.1), STONE, Detail.STONE)
	else:
		_shopfront(kit, long, paint)
	for level in range(0 if public else 1, floors):
		var count := maxi(int((long - 0.6) / 1.5), 1)
		for i in count:
			var x := (i - (count - 1) / 2.0) * 1.5
			if level == 0 and absf(x - kit.door) < 1.0:
				continue
			kit.window(Vector3(x, level * STORY + 1.05, 0), Vector2(0.62, 1.05), trim)
			kit.box(Vector3(0.95, 0.2, 0.1), Vector3(x, level * STORY + 1.78, 0.05), trim)
			kit.box(Vector3(0.2, 0.28, 0.14), Vector3(x, level * STORY + 1.8, 0.07), trim)
	for side in [1, 2, 3]:
		var wall := kit.face(side)
		for level in floors:
			for i in int(wall / 2.6):
				kit.window(Vector3((i - (int(wall / 2.6) - 1) / 2.0) * 2.6, level * STORY + 1.1, 0), Vector2(0.6, 0.95), trim, null, Vector2i(1, 2))
	kit.face(0)
	_cornice(kit, long, 0.75, it.wall, trim, luck > 5)
	kit.box(Vector3(long * 0.9, 0.42, 0.1), Vector3(0, STORY + 0.12, 0.12), paint)
	kit.box(Vector3(long * 0.92, 0.04, 0.14), Vector3(0, STORY - 0.1, 0.12), Color("d9b65a"))
	kit.sign_text(String(it.name).to_upper(), long * 0.84, 0.26, Vector3(0, STORY + 0.12, 0.18))
	if cloth != "":
		_awning(kit, long * 0.92, Color(cloth), STORY - 0.25)
	elif not public: # a placa pendurada
		kit.box(Vector3(0.04, 0.04, 0.9), Vector3(long / 2.0 - 0.5, STORY + 0.95, 0.45), DARK)
		kit.box(Vector3(0.06, 0.5, 0.7), Vector3(long / 2.0 - 0.5, STORY + 0.65, 0.5), paint)
	if "barbearia" in said:
		for i in 7:
			kit.tube(0.09, 0.09, 0.12, Vector3(kit.door + 0.85, 0.75 + i * 0.12, 0.2), [Color("c23b35"), WHITE, Color("2f5a9a")][i % 3], 0, 12)
	if "flor" in said or "venda" in said or "mercado" in said: # o que se expõe na calçada
		for i in 6:
			var x := (i - 2.5) * long / 6.6
			if absf(x - kit.door) < 0.7:
				continue
			kit.box(Vector3(0.6, 0.35, 0.4), Vector3(x, 0.18, 0.45), Color("8b6f52"), Detail.PLANKS, Vector3(12, 0, 0))
			for k in 5:
				kit.dome(0.1, 0.13, Vector3(x + (k - 2) * 0.12, 0.35, 0.42 + 0.08 * (k % 2)), [Color("d9605a"), Color("e8c84a"), Color("d58fb8"), Color("e6e2f0"), Color("c8622f"), Color("7f9a48")][(i + k) % 6], 0, 7)
	for s: float in [-1.0, 1.0]: # o banco da calçada
		if absf(s * long * 0.3 - kit.door) > 1.2 and luck % 2 == 0 and cloth == "":
			kit.box(Vector3(1.0, 0.05, 0.3), Vector3(s * long * 0.3, 0.32, 0.4), Farm.WOOD, Detail.PLANKS)
			kit.box(Vector3(0.9, 0.3, 0.05), Vector3(s * long * 0.3, 0.16, 0.4), DARK)


static func _cinema(kit: Kit, it: Dictionary) -> void:
	var floors := _floors(kit)
	var cream := Color("ead9b4")
	var wine := Color("7a1f2b")
	_brick(kit, it.wall, cream, floors)
	var long := kit.face(0)
	kit.box(Vector3(long, kit.high + 1.1, 0.2), Vector3(0, (kit.high + 1.1) / 2.0, 0.02), cream, Detail.PLASTER) # a frente de gala, em degraus
	kit.box(Vector3(long * 0.62, 1.0, 0.24), Vector3(0, kit.high + 1.5, 0.02), cream, Detail.PLASTER)
	kit.box(Vector3(long * 0.3, 0.7, 0.28), Vector3(0, kit.high + 2.3, 0.02), cream, Detail.PLASTER)
	for i in 9: # as nervuras
		var x := (i - 4) * long * 0.068
		kit.box(Vector3(0.12, 2.6 - absf(i - 4) * 0.36, 0.12), Vector3(x, kit.high + 0.95 - absf(i - 4) * 0.18, 0.18), wine if i % 2 == 0 else Color("c9a24a"))
	for s: float in [-1.0, 1.0]:
		kit.box(Vector3(0.3, kit.high + 1.3, 0.3), Vector3(s * (long / 2.0 - 0.1), (kit.high + 1.3) / 2.0, 0.08), wine)
		kit.window(Vector3(s * long * 0.33, STORY + 1.15, 0.12), Vector2(0.9, 1.0), Color("c9a24a"), null, Vector2i(3, 2))
		kit.box(Vector3(0.75, 1.05, 0.08), Vector3(s * (long / 2.0 - 0.8), 0.85, 0.16), Color("c9a24a")) # os cartazes
		kit.box(Vector3(0.62, 0.92, 0.1), Vector3(s * (long / 2.0 - 0.8), 0.85, 0.17), [Color("2f5a78"), Color("8a3a2a")][int(s > 0.0)])
		kit.dome(0.16, 0.18, Vector3(s * (long / 2.0 - 0.8), 0.95, 0.13), Color("e8c08a"), 0, 10)
	_shopfront(kit, long - 2.6, wine)
	kit.box(Vector3(long * 0.86, 0.75, 1.7), Vector3(0, STORY - 0.05, 0.95), Color("f7f2e2")) # a marquise de três lados
	for y: float in [-0.44, 0.36]:
		kit.box(Vector3(long * 0.86 + 0.12, 0.1, 1.82), Vector3(0, STORY + y - 0.01, 0.95), wine)
	for i in int(long * 3.0): # as lâmpadas
		var x := ((i + 0.5) / int(long * 3.0) - 0.5) * long * 0.84
		for y: float in [-0.44, 0.36]:
			kit.glass.append([kit.base * kit.here * Transform3D(Basis.IDENTITY, Vector3(x, STORY + y - 0.01, 1.88)), Vector3(0.08, 0.08, 0.05)])
	kit.sign_text("HOJE: CAFÉ · LIVROS · CINEMA", long * 0.76, 0.24, Vector3(0, STORY + 0.12, 1.815), Color("a02a2a"))
	kit.sign_text("SESSÃO DAS OITO", long * 0.5, 0.2, Vector3(0, STORY - 0.19, 1.815), DARK)
	var name := String(it.name).to_upper().split(" ")
	var word := String(name[name.size() - 1]) if name.size() > 0 else "CINE" # o letreiro em pé com a última palavra do nome
	kit.box(Vector3(0.34, 0.5 * word.length() + 0.7, 0.95), Vector3(0, STORY + 0.75 + 0.25 * word.length(), 0.75), wine)
	for s: float in [-1.0, 1.0]:
		var was := kit.here
		kit.here = kit.here * Transform3D(Basis(Vector3.UP, s * PI / 2.0), Vector3(s * 0.18, 0, 0.75))
		for i in word.length():
			kit.sign_text(word[i], 0.9, 0.42, Vector3(0, STORY + 0.8 + 0.5 * (word.length() - i - 0.5) + 0.2, 0.0), Color("ffe08a"))
		for i in word.length() * 2:
			for e: float in [-1.0, 1.0]:
				kit.glass.append([kit.base * kit.here * Transform3D(Basis.IDENTITY, Vector3(e * 0.44, STORY + 0.7 + i * 0.27, 0.0)), Vector3(0.05, 0.07, 0.05)])
		kit.here = was
	kit.box(Vector3(0.5, 0.16, 1.1), Vector3(0, STORY + 1.1 + 0.5 * word.length(), 0.75), Color("c9a24a"))


## Frontão triangular sobre colunas, na frente da prefeitura e do colégio.
static func _portico(kit: Kit, wide: float, tall: float, out: float, columns: int, wall: Color) -> void:
	kit.box(Vector3(wide + 0.3, 0.3, out + 0.2), Vector3(kit.door, 0.12, out / 2.0), STONE, Detail.STONE)
	kit.stairs(wide * 0.8, 0.24, 3, Vector3(kit.door, 0, out + 0.1), STONE)
	for i in columns:
		var x := kit.door + (i - (columns - 1) / 2.0) * (wide - 0.4) / (columns - 1)
		kit.tube(0.2, 0.16, tall - 0.5, Vector3(x, 0.27 + (tall - 0.5) / 2.0, out - 0.25), WHITE, 0, 16)
		kit.box(Vector3(0.48, 0.12, 0.48), Vector3(x, 0.33, out - 0.25), WHITE)
		kit.box(Vector3(0.46, 0.16, 0.46), Vector3(x, tall - 0.28, out - 0.25), WHITE)
	kit.box(Vector3(wide + 0.1, 0.4, out + 0.05), Vector3(kit.door, tall, out / 2.0), WHITE)
	var was := kit.here
	kit.here = kit.here * Transform3D(Basis(Vector3.UP, PI / 2.0), Vector3(kit.door, tall + 0.2, out / 2.0))
	kit.roof(out + 0.1, wide + 0.1, wide * 0.22, Vector3.ZERO, Color("4d565c"), wall, Detail.TILES, Detail.PLASTER, 0.18)
	kit.here = was


static func _flag(kit: Kit, at: Vector3, tall: float) -> void:
	kit.tube(0.05, 0.03, tall, at + Vector3(0, tall / 2.0, 0), Color("d9dcdc"), 0, 10)
	kit.dome(0.09, 0.09, at + Vector3(0, tall, 0), Color("d9b65a"), 0, 8)
	for i in 6: # azul, creme e verde: a bandeira da cidade, com a onda do vento
		kit.box(Vector3(0.24, 0.85, 0.03), at + Vector3(0.14 + i * 0.23, tall - 0.55, sin(i * 1.1) * 0.06), [Color("2c4f86"), Color("2c4f86"), WHITE, WHITE, Color("4a7f4a"), Color("4a7f4a")][i], 0, Vector3(0, cos(i * 1.1) * -16.0, 0))


static func _school(kit: Kit, it: Dictionary) -> void:
	var floors := _floors(kit)
	_brick(kit, it.wall, STONE, floors)
	for side in 4:
		var long := kit.face(side)
		var count := int((long - 1.0) / 2.6)
		for level in floors:
			for i in count: # as janelas largas das salas, três folhas cada
				var x := (i - (count - 1) / 2.0) * 2.6
				if side == 0 and absf(x - kit.door) < 3.0:
					continue
				kit.window(Vector3(x, level * STORY + 1.1, 0), Vector2(1.9, 1.1), WHITE, null, Vector2i(4, 3))
		_cornice(kit, long, 0.55, it.wall, STONE)
	kit.face(0)
	kit.box(Vector3(5.6, kit.high + 1.5, 0.7), Vector3(kit.door, (kit.high + 1.5) / 2.0, -0.2), it.wall.lightened(0.06)) # o corpo do meio
	for s: float in [-1.0, 1.0]:
		kit.box(Vector3(0.4, kit.high + 1.5, 0.8), Vector3(kit.door + s * 2.7, (kit.high + 1.5) / 2.0, -0.18), STONE, Detail.STONE)
		kit.window(Vector3(kit.door + s * 1.5, STORY + 1.1, 0.15), Vector2(0.9, 1.3), WHITE, null, Vector2i(2, 4))
	kit.window(Vector3(kit.door, STORY + 1.1, 0.15), Vector2(1.2, 1.3), WHITE, null, Vector2i(3, 4))
	kit.box(Vector3(6.0, 0.16, 1.0), Vector3(kit.door, kit.high + 1.5, -0.15), STONE)
	kit.box(Vector3(4.6, 0.5, 0.08), Vector3(kit.door, kit.high + 0.35, 0.17), STONE, Detail.STONE)
	kit.sign_text(String(it.name).to_upper(), 4.3, 0.34, Vector3(kit.door, kit.high + 0.35, 0.22), Color("3b3a36"))
	kit.tube(0.42, 0.42, 0.08, Vector3(kit.door, kit.high + 1.02, 0.18), WHITE, 0, 24, Vector3(90, 0, 0))
	kit.box(Vector3(0.04, 0.3, 0.02), Vector3(kit.door, kit.high + 1.14, 0.24), DARK)
	kit.box(Vector3(0.22, 0.04, 0.02), Vector3(kit.door + 0.1, kit.high + 1.02, 0.24), DARK)
	kit.box(Vector3(4.2, 0.18, 1.6), Vector3(kit.door, STORY - 0.2, 0.9), STONE) # a cobertura da entrada
	for s: float in [-1.0, 1.0]:
		kit.box(Vector3(0.3, STORY - 0.3, 0.3), Vector3(kit.door + s * 1.85, STORY / 2.0 - 0.15, 1.5), it.wall)
		kit.box(Vector3(0.09, 1.55, 0.1), Vector3(kit.door + s * 0.62, 0.78, 0.2), Color("8c2f2a"))
	kit.stairs(4.2, 0.16, 2, Vector3(kit.door, 0, 1.2), STONE)
	_flag(kit, Vector3(kit.door - 4.6, 0, 2.2), 5.6)
	kit.box(Vector3(2.6, 0.95, 0.24), Vector3(kit.door + 4.9, 0.75, 2.3), it.wall) # o quadro do time
	kit.box(Vector3(2.3, 0.7, 0.28), Vector3(kit.door + 4.9, 0.78, 2.3), Color("a8231c"))
	kit.sign_text("LAR DOS CORVOS", 2.1, 0.26, Vector3(kit.door + 4.9, 0.9, 2.45), Color("ffe08a"))
	kit.sign_text("JOGO NA SEXTA", 1.8, 0.2, Vector3(kit.door + 4.9, 0.6, 2.45))


static func _gym(kit: Kit) -> void:
	_brick(kit, Color("8f4f3f"), STONE, 1)
	for side in 4:
		var long := kit.face(side)
		for i in int(long / 1.7):
			var x := (i - (int(long / 1.7) - 1) / 2.0) * 1.7
			kit.window(Vector3(x, kit.high - 0.75, 0), Vector2(1.2, 0.7), WHITE, null, Vector2i(3, 2))
			kit.box(Vector3(0.24, kit.high, 0.16), Vector3(x + 0.85, kit.high / 2.0, 0.06), Color("7a4438"))
	var long := kit.face(0)
	kit.box(Vector3(3.4, 1.7, 0.1), Vector3(kit.door, 0.85, 0.03), Color("3a3f44"))
	for i in 4:
		kit.box(Vector3(0.72, 1.55, 0.08), Vector3(kit.door + (i - 1.5) * 0.8, 0.78, 0.09), Color("8c2f2a"))
	kit.box(Vector3(4.0, 0.14, 1.1), Vector3(kit.door, 1.85, 0.55), STONE)
	kit.box(Vector3(long * 0.62, 0.7, 0.1), Vector3(0, 2.5, 0.08), Color("a8231c"))
	kit.sign_text("GINÁSIO DOS CORVOS", long * 0.56, 0.42, Vector3(0, 2.5, 0.14), Color("ffe08a"))


static func _clinic(kit: Kit, it: Dictionary) -> void:
	var floors := _floors(kit)
	var blue := Color("2f6f8a")
	for side in 4:
		var long := kit.face(side)
		for level in floors: # fitas de janela com a testeira azul
			kit.box(Vector3(long + 0.08, 0.22, 0.1), Vector3(0, (level + 1) * STORY - 0.1, 0.03), blue if level == floors - 1 else Color("c9c3b4"))
			var count := int((long - 0.8) / 1.55)
			for i in count:
				var x := (i - (count - 1) / 2.0) * 1.55
				if side == 0 and level == 0 and absf(x - kit.door) < 2.6:
					continue
				kit.window(Vector3(x, level * STORY + 1.1, 0), Vector2(1.3, 0.95), Color("e9ecec"), null, Vector2i(2, 1))
			kit.box(Vector3(long, 0.5, 0.04), Vector3(0, level * STORY + 0.32, 0.01), Color("a9654d"))
		_cornice(kit, long, 0.4, it.wall, Color("c9c3b4"))
	var long := kit.face(0)
	kit.glass.append([kit.base * kit.here * Transform3D(Basis.IDENTITY, Vector3(kit.door, 0.9, 0.03)), Vector3(3.8, 1.6, 0.05)])
	for i in 6:
		if absf(i - 2.5) > 1.0:
			kit.box(Vector3(0.07, 1.7, 0.1), Vector3(kit.door + (i - 2.5) * 0.76, 0.85, 0.06), Color("e9ecec"))
	kit.box(Vector3(5.2, 0.34, 2.6), Vector3(kit.door, STORY + 0.02, 1.35), WHITE) # a cobertura da ambulância
	kit.box(Vector3(5.24, 0.14, 2.64), Vector3(kit.door, STORY + 0.02, 1.35), Color("b3221c"))
	for s: float in [-1.0, 1.0]:
		kit.box(Vector3(0.24, STORY - 0.1, 0.24), Vector3(kit.door + s * 2.35, STORY / 2.0 - 0.05, 2.45), Color("c9c3b4"))
	kit.sign_text("EMERGÊNCIA", 3.4, 0.24, Vector3(kit.door, STORY + 0.02, 2.69))
	kit.box(Vector3(long * 0.8, 0.62, 0.08), Vector3(0, kit.high - 0.72, 0.1), WHITE)
	kit.sign_text(String(it.name).to_upper(), long * 0.74, 0.4, Vector3(0.4, kit.high - 0.72, 0.16), Color("2f4d5c"))
	for bar: Vector3 in [Vector3(1.5, 0.5, 0.14), Vector3(0.5, 1.5, 0.14)]: # a cruz no alto
		kit.box(bar, Vector3(long * 0.36, kit.high + 1.15, 0.05), Color("b3221c"))
	kit.plot(Vector3(0, kit.high, 0))
	for unit: Array in [[-3.0, -2.0], [2.5, -3.0]]:
		kit.box(Vector3(1.6, 0.8, 1.2), Vector3(unit[0], 0.5, unit[1]), STEEL, Detail.METAL)


static func _hall(kit: Kit, it: Dictionary) -> void:
	var floors := _floors(kit)
	_brick(kit, it.wall, WHITE, floors)
	kit.windows(floors, STORY, 2.0, Vector2(0.8, 1.25), WHITE, null, [], Vector2i(3, 4))
	kit.face(0)
	_portico(kit, 6.4, kit.high, 1.7, 4, WHITE)
	kit.sign_text(String(it.name).to_upper(), 5.6, 0.3, Vector3(kit.door, kit.high, 1.76), Color("3b3a36"))
	var top := kit.high + minf(kit.wide, kit.deep) * 0.3 - 0.3 # a torre do relógio com a cúpula
	kit.plot(Vector3(0, top, 0))
	kit.box(Vector3(2.0, 1.5, 2.0), Vector3(0, 0.5, 0), WHITE, Detail.PLANKS)
	kit.box(Vector3(2.3, 0.14, 2.3), Vector3(0, 1.28, 0), WHITE)
	for turn in 4:
		kit.plot(Vector3(0, top, 0), turn * PI / 2.0)
		kit.tube(0.52, 0.52, 0.06, Vector3(0, 0.72, 1.02), Color("f7f2e2"), 0, 24, Vector3(90, 0, 0))
		kit.tube(0.58, 0.58, 0.04, Vector3(0, 0.72, 1.0), DARK, 0, 24, Vector3(90, 0, 0))
		for h in 12:
			kit.box(Vector3(0.03, 0.09, 0.02), Vector3(sin(TAU * h / 12.0) * 0.42, 0.72 + cos(TAU * h / 12.0) * 0.42, 1.06), DARK, 0, Vector3(0, 0, -30.0 * h))
		kit.box(Vector3(0.04, 0.36, 0.02), Vector3(0.0, 0.88, 1.065), DARK)
		kit.box(Vector3(0.26, 0.045, 0.02), Vector3(0.12, 0.72, 1.065), DARK)
	kit.plot(Vector3(0, top, 0))
	for i in 8:
		var a := TAU * i / 8.0
		kit.tube(0.08, 0.08, 1.0, Vector3(cos(a) * 0.75, 1.85, sin(a) * 0.75), WHITE, 0, 8)
	kit.tube(0.95, 0.95, 0.12, Vector3(0, 2.4, 0), WHITE, 0, 20)
	kit.dome(0.9, 0.95, Vector3(0, 2.46, 0), Color("5f8a7a"), Detail.METAL, 20)
	kit.tube(0.05, 0.02, 0.9, Vector3(0, 3.8, 0), Color("d9b65a"), 0, 8)
	kit.face(0)
	_flag(kit, Vector3(kit.door - 4.6, 0, 2.6), 5.2)


static func _church(kit: Kit, it: Dictionary) -> void:
	Farm.trims(kit)
	for side in [1, 3]: # os vitrais em ogiva
		var long := kit.face(side)
		for i in 5:
			_ogive(kit, Vector3((i - 2) * long / 5.4, 1.9, 0), Vector2(0.75, 1.9))
	var long := kit.face(0)
	var x := kit.door
	kit.box(Vector3(2.8, kit.high + 3.4, 1.6), Vector3(x, (kit.high + 3.4) / 2.0, 0.55), it.wall, Detail.PLANKS) # a torre na frente
	for s: float in [-1.0, 1.0]:
		kit.box(Vector3(0.18, kit.high + 3.4, 0.06), Vector3(x + s * 1.33, (kit.high + 3.4) / 2.0, 1.36), WHITE)
		kit.box(Vector3(0.78, 1.6, 0.07), Vector3(x + s * 0.4, 0.98, 1.37), Color("6e2a22"), Detail.BOARDS)
		kit.box(Vector3(0.05, 0.3, 0.05), Vector3(x + s * 0.1, 0.95, 1.43), Color("d9b65a"))
		_ogive(kit, Vector3(x + s * (long / 2.0 - 0.75), 1.9, 0), Vector2(0.6, 1.5))
	kit.stairs(3.0, 0.3, 3, Vector3(x, 0, 1.35), STONE)
	kit.box(Vector3(2.0, 0.12, 0.5), Vector3(x, 1.95, 1.55), WHITE)
	var was := kit.here
	kit.here = kit.here * Transform3D(Basis(Vector3.UP, PI / 2.0), Vector3(x, 2.0, 1.55))
	kit.roof(0.6, 2.0, 0.7, Vector3.ZERO, it.tiles, it.wall, Detail.TILES, Detail.PLANKS, 0.12)
	kit.here = was
	kit.tube(0.6, 0.6, 0.06, Vector3(x, kit.high - 0.35, 1.37), WHITE, 0, 24, Vector3(90, 0, 0)) # a rosácea
	kit.glass.append([kit.base * kit.here * Transform3D(Basis.IDENTITY, Vector3(x, kit.high - 0.35, 1.4)), Vector3(0.7, 0.7, 0.05)])
	for i in 4:
		kit.box(Vector3(0.05, 1.0, 0.05), Vector3(x, kit.high - 0.35, 1.44), WHITE, 0, Vector3(0, 0, 45.0 * i))
	for y: float in [kit.high + 1.2, kit.high + 3.4]:
		kit.box(Vector3(3.05, 0.14, 1.85), Vector3(x, y, 0.55), WHITE)
	for s in 3: # o sino atrás das palhetas
		for e: float in [-1.0, 1.0]:
			kit.box(Vector3(0.85, 1.6, 0.05), Vector3(x + e * 0.6, kit.high + 2.3, 1.36), Color("3f4448"))
	for i in 8:
		for e: float in [-1.0, 1.0]:
			kit.box(Vector3(0.8, 0.06, 0.12), Vector3(x + e * 0.6, kit.high + 1.6 + i * 0.2, 1.4), WHITE, 0, Vector3(30, 0, 0))
	kit.tube(1.95, 0.0, 4.6, Vector3(x, kit.high + 5.75, 0.55), it.tiles, Detail.TILES, 8) # a agulha
	kit.box(Vector3(0.09, 1.1, 0.09), Vector3(x, kit.high + 8.4, 0.55), Color("d9b65a"))
	kit.box(Vector3(0.6, 0.09, 0.09), Vector3(x, kit.high + 8.6, 0.55), Color("d9b65a"))


static func _ogive(kit: Kit, at: Vector3, size: Vector2) -> void:
	kit.window(at, size, WHITE, null, Vector2i(2, 4))
	for s: float in [-1.0, 1.0]:
		kit.box(Vector3(0.11, size.x * 0.95, 0.1), at + Vector3(s * size.x * 0.3, size.y / 2.0 + size.x * 0.36, 0.06), WHITE, 0, Vector3(0, 0, s * 38.0))
	kit.tri(at + Vector3(-size.x / 2.0, size.y / 2.0, 0.05), at + Vector3(size.x / 2.0, size.y / 2.0, 0.05), at + Vector3(0, size.y / 2.0 + size.x * 0.7, 0.05), Vector3(0, 0, 1), Color("4a6f8f"))


static func _water(kit: Kit) -> void:
	kit.plot()
	var tall := kit.high * 1.4
	var r := 2.5
	for i in 6:
		var a := TAU * i / 6.0
		var b := TAU * (i + 1) / 6.0
		var foot := Vector3(cos(a) * 2.35, 0, sin(a) * 2.35)
		var top := Vector3(cos(a) * 1.7, tall, sin(a) * 1.7)
		var foot2 := Vector3(cos(b) * 2.35, 0, sin(b) * 2.35)
		var top2 := Vector3(cos(b) * 1.7, tall, sin(b) * 1.7)
		kit.bar(foot, top, 0.17, Color("8fa3a6"))
		kit.box(Vector3(0.5, 0.3, 0.5), foot + Vector3(0, 0.15, 0), Color("8f8c84"), Detail.STONE)
		for level in 3:
			var u := level / 3.0
			var v := (level + 1) / 3.0
			kit.bar(foot.lerp(top, u), foot2.lerp(top2, v), 0.045, STEEL)
			kit.bar(foot2.lerp(top2, u), foot.lerp(top, v), 0.045, STEEL)
			kit.bar(foot.lerp(top, v), foot2.lerp(top2, v), 0.09, Color("8fa3a6"))
	kit.tube(0.28, 0.28, tall, Vector3(0, tall / 2.0, 0), Color("8fa3a6"), 0, 14)
	kit.dome(r, -0.9, Vector3(0, tall + 0.9, 0), Color("dfe5e6"), Detail.METAL, 28)
	kit.tube(r, r, 2.6, Vector3(0, tall + 2.2, 0), Color("dfe5e6"), Detail.METAL, 28)
	kit.tube(r + 0.02, r + 0.02, 0.5, Vector3(0, tall + 1.35, 0), Color("a8231c"), 0, 28)
	kit.tube(r + 0.25, 0.0, 1.3, Vector3(0, tall + 4.15, 0), Color("a8231c"), Detail.METAL, 28)
	kit.dome(0.2, 0.25, Vector3(0, tall + 4.75, 0), Color("ff5a4a"), 0, 10)
	kit.tube(r + 0.55, r + 0.55, 0.08, Vector3(0, tall + 0.92, 0), STEEL, 0, 28) # o passadiço
	for i in 28:
		var a := TAU * i / 28.0
		var b := TAU * (i + 1) / 28.0
		kit.box(Vector3(0.03, 0.5, 0.03), Vector3(cos(a) * (r + 0.5), tall + 1.2, sin(a) * (r + 0.5)), STEEL)
		kit.bar(Vector3(cos(a) * (r + 0.5), tall + 1.45, sin(a) * (r + 0.5)), Vector3(cos(b) * (r + 0.5), tall + 1.45, sin(b) * (r + 0.5)), 0.035, STEEL)
	for turn in 3: # o nome da cidade em volta do tanque, letra a letra
		var word := String(preload("res://lang/lang.gd").say("MIUDÓPOLIS"))
		for i in word.length():
			kit.plot(Vector3.ZERO, turn * TAU / 3.0 + (i - (word.length() - 1) / 2.0) * 0.195)
			kit.sign_text(word[i], 1.0, 0.6, Vector3(0, tall + 2.6, r + 0.04), Color("23415a"))


static func _bleachers(kit: Kit) -> void:
	kit.plot()
	for i in 5:
		kit.box(Vector3(kit.wide, 0.07, 0.42), Vector3(0, 0.35 + i * 0.36, kit.deep / 2.0 - 0.3 - i * 0.55), Color("b9bfc1"), Detail.METAL)
		kit.box(Vector3(kit.wide, 0.05, 0.3), Vector3(0, 0.14 + i * 0.36, kit.deep / 2.0 - i * 0.55), Color("8d9498"), Detail.METAL)
	for i in 6:
		var x := (i - 2.5) * kit.wide / 5.1
		kit.bar(Vector3(x, 0.05, kit.deep / 2.0), Vector3(x, 1.8, -kit.deep / 2.0 + 0.2), 0.07, Color("6d7478"))
		kit.box(Vector3(0.07, 2.5, 0.07), Vector3(x, 1.25, -kit.deep / 2.0 + 0.1), Color("6d7478"))
	for y: float in [2.15, 2.45]:
		kit.box(Vector3(kit.wide, 0.05, 0.05), Vector3(0, y, -kit.deep / 2.0 + 0.1), Color("6d7478"))
	for s: float in [-1.0, 1.0]: # os refletores do campo
		var x := s * (kit.wide / 2.0 - 0.3)
		kit.tube(0.14, 0.09, 8.0, Vector3(x, 4.0, -kit.deep / 2.0 - 0.3), STEEL, 0, 10)
		kit.box(Vector3(2.0, 1.1, 0.16), Vector3(x, 8.1, -kit.deep / 2.0 - 0.2), Color("55595c"))
		for i in 8:
			kit.glass.append([kit.base * kit.here * Transform3D(Basis.IDENTITY, Vector3(x + (i % 4 - 1.5) * 0.46, 7.85 + int(i / 4) * 0.5, -kit.deep / 2.0 - 0.1)), Vector3(0.36, 0.36, 0.06)])


## A muralha: pedra com base larga, pilares, ameias e, dos dois lados, a cerca viva.
static func _rampart(kit: Kit, it: Dictionary) -> void:
	var across := kit.deep > kit.wide
	kit.plot(Vector3.ZERO, PI / 2.0 if across else 0.0)
	_curtain(kit, it, 0.0, maxf(kit.wide, kit.deep))


static func _curtain(kit: Kit, it: Dictionary, mid: float, long: float) -> void:
	var stone: Color = it.wall
	kit.box(Vector3(long, 0.4, 0.95), Vector3(mid, 0.2, 0), stone.darkened(0.22), Detail.STONE)
	kit.box(Vector3(long, 1.9, 0.62), Vector3(mid, 1.15, 0), stone, Detail.STONE)
	kit.box(Vector3(long, 0.12, 0.82), Vector3(mid, 2.1, 0), stone.lightened(0.14), Detail.STONE)
	var teeth := maxi(int(long / 0.85), 1)
	for i in teeth:
		kit.box(Vector3(0.46, 0.34, 0.62), Vector3(mid + (i - (teeth - 1) / 2.0) * long / teeth, 2.33, 0), stone, Detail.STONE)
	var bays := maxi(roundi(long / 5.0), 1)
	for i in bays + 1:
		var x := mid + (float(i) / bays - 0.5) * (long - 0.8)
		kit.box(Vector3(0.8, 2.6, 1.0), Vector3(x, 1.3, 0), stone.darkened(0.06), Detail.STONE)
		kit.box(Vector3(0.98, 0.16, 1.18), Vector3(x, 2.66, 0), stone.lightened(0.14), Detail.STONE)
		kit.tube(0.42, 0.0, 0.42, Vector3(x, 2.95, 0), stone.lightened(0.05), Detail.STONE, 4)
	if long < 4.0:
		return
	for i in bays:
		for s: float in [-1.0, 1.0]:
			kit.box(Vector3(long / bays - 1.2, 0.7, 0.5), Vector3(mid + ((i + 0.5) / bays - 0.5) * (long - 0.8), 0.35, s * 0.95), Color("3f6638"), Detail.GRASS)


## Metade do portão: o pilar com lampião e a placa, a folha de ferro trabalhado aberta para dentro e meio arco por cima da rua. O nome diz o lado de quem olha de fora.
static func _gate(kit: Kit, it: Dictionary) -> void:
	kit.plot()
	var stone: Color = it.wall
	var iron := Color("1d2023")
	var gold := Color("c9a24a")
	var s := -1.0 if "direita" in String(it.name).to_lower() else 1.0 # para que lado fica a rua
	_curtain(kit, it, -s * 0.65, 1.7)
	var x := s * 0.85
	kit.box(Vector3(1.35, 0.5, 1.35), Vector3(x, 0.25, 0), stone.darkened(0.2), Detail.STONE)
	kit.box(Vector3(1.05, 3.3, 1.05), Vector3(x, 1.9, 0), stone, Detail.STONE)
	for y: float in [1.0, 2.9]:
		kit.box(Vector3(1.15, 0.1, 1.15), Vector3(x, y, 0), stone.lightened(0.16), Detail.STONE)
	kit.box(Vector3(1.4, 0.2, 1.4), Vector3(x, 3.6, 0), stone.lightened(0.16), Detail.STONE)
	kit.box(Vector3(0.7, 0.3, 0.7), Vector3(x, 3.85, 0), stone, Detail.STONE)
	kit.dome(0.34, 0.34, Vector3(x, 4.2, 0), stone.lightened(0.1), Detail.STONE, 14)
	kit.dome(0.34, -0.2, Vector3(x, 4.2, 0), stone.lightened(0.1), Detail.STONE, 14)
	kit.box(Vector3(0.74, 0.46, 0.05), Vector3(x, 2.0, 0.55), gold)
	kit.box(Vector3(0.66, 0.38, 0.05), Vector3(x, 2.0, 0.57), iron)
	kit.sign_text("MANSÃO", 0.54, 0.13, Vector3(x, 2.08, 0.61), Color("f0d48a"))
	kit.sign_text("LACERDA", 0.54, 0.13, Vector3(x, 1.92, 0.61), Color("f0d48a"))
	kit.bar(Vector3(x, 2.75, 0.5), Vector3(x, 2.75, 0.95), 0.05, iron) # o lampião
	kit.box(Vector3(0.22, 0.34, 0.22), Vector3(x, 2.5, 0.92), Color("ffe3a0"))
	kit.tube(0.2, 0.04, 0.16, Vector3(x, 2.75, 0.92), iron, 0, 8)
	var hinge := s * 1.42 # a folha, aberta para dentro da propriedade
	for i in 9:
		var z := -0.62 - i * 0.215
		var tall := 2.1 + 0.55 * sin((i + 0.5) / 9.0 * PI / 2.0)
		kit.bar(Vector3(hinge, 0.12, z), Vector3(hinge, tall, z), 0.05 if i % 4 else 0.08, iron)
		kit.tube(0.055, 0.0, 0.2, Vector3(hinge, tall + 0.08, z), gold, 0, 6)
	for y: float in [0.2, 0.95, 1.95]:
		kit.box(Vector3(0.06, 0.07, 1.86), Vector3(hinge, y, -1.48), iron)
	_ring(kit, Vector3(hinge, 1.45, -1.48), 0.36, Vector3(0, 1, 0), Vector3(0, 0, 1), iron, 16)
	_ring(kit, Vector3(hinge, 1.45, -1.48), 0.22, Vector3(0, 1, 0), Vector3(0, 0, 1), gold, 12)
	var middle := s * 3.5 # o meio da rua: aqui a outra metade se encontra
	var last := [Vector3.ZERO, Vector3.ZERO]
	for i in 11: # o meio arco, com a grade entre as duas barras
		var part := i / 10.0
		var at := [Vector3(lerpf(x + s * 0.4, middle, part), 3.25 + 0.95 * sin(part * PI / 2.0), 0), Vector3(lerpf(x + s * 0.4, middle, part), 3.0 + 0.72 * sin(part * PI / 2.0), 0)]
		if i > 0:
			kit.bar(last[0], at[0], 0.09, iron)
			kit.bar(last[1], at[1], 0.06, iron)
			kit.bar(at[1], at[0], 0.04, iron)
			kit.tube(0.05, 0.0, 0.18, at[0] + Vector3(0, 0.1, 0), gold, 0, 6)
		last = at
	if s > 0.0: # o brasão, no alto do arco
		_ring(kit, Vector3(middle, 4.05, 0), 0.5, Vector3(0, 1, 0), Vector3(1, 0, 0), gold, 20)
		kit.tube(0.46, 0.46, 0.08, Vector3(middle, 4.05, 0), Color("20303c"), 0, 20, Vector3(90, 0, 0))
		kit.sign_text("L", 0.5, 0.62, Vector3(middle, 4.05, 0.07), Color("f0d48a"))


static func _ring(kit: Kit, at: Vector3, radius: float, up: Vector3, side: Vector3, color: Color, count: int) -> void:
	for i in count:
		var a := TAU * i / count
		var b := TAU * (i + 1) / count
		kit.bar(at + (up * sin(a) + side * cos(a)) * radius, at + (up * sin(b) + side * cos(b)) * radius, 0.05, color)


static func _welcome(kit: Kit, it: Dictionary) -> void:
	kit.plot()
	for s: float in [-1.0, 1.0]:
		kit.box(Vector3(0.6, 1.7, 0.6), Vector3(s * 2.0, 0.85, 0), Color("a39c8d"), Detail.STONE)
		kit.box(Vector3(0.75, 0.14, 0.75), Vector3(s * 2.0, 1.75, 0), STONE, Detail.STONE)
	kit.box(Vector3(3.5, 1.35, 0.16), Vector3(0, 1.15, 0), Color("2f5a46"), Detail.PLANKS)
	kit.box(Vector3(3.6, 0.1, 0.22), Vector3(0, 1.85, 0), WHITE)
	kit.box(Vector3(3.6, 0.1, 0.22), Vector3(0, 0.45, 0), WHITE)
	var name := String(it.name)
	kit.sign_text(name, 3.2, 0.34, Vector3(0, 1.45, 0.1))
	kit.sign_text("A capital do milho", 2.4, 0.24, Vector3(0, 0.98, 0.1), Color("ffe08a"))
	for i in 9:
		kit.dome(0.22, 0.26, Vector3((i - 4) * 0.45, 0, 0.45), Color("4f7040"), Detail.GRASS, 8)
		kit.dome(0.08, 0.09, Vector3((i - 4) * 0.45, 0.24, 0.5), [Color("d9605a"), Color("e8c84a"), Color("e6e2f0")][i % 3], 0, 6)


## Torre redonda de castelo com ameias e telhado em cone.
static func _tower(kit: Kit, at: Vector3, r: float, tall: float, it: Dictionary) -> void:
	kit.plot()
	kit.tube(r + 0.12, r, 0.7, at + Vector3(0, 0.35, 0), it.wall.darkened(0.12), Detail.STONE, 20)
	kit.tube(r, r, tall, at + Vector3(0, tall / 2.0, 0), it.wall, Detail.STONE, 20)
	kit.tube(r + 0.02, r + 0.28, 0.4, at + Vector3(0, tall, 0), it.wall.lightened(0.08), Detail.STONE, 20)
	for i in 12:
		var a := TAU * i / 12.0
		kit.box(Vector3(0.3, 0.42, 0.22), at + Vector3(sin(a) * (r + 0.16), tall + 0.4, cos(a) * (r + 0.16)), it.wall.lightened(0.08), Detail.STONE, Vector3(0, rad_to_deg(a), 0))
	kit.tube(r + 0.1, 0.0, r * 2.3, at + Vector3(0, tall + 0.25 + r * 1.15, 0), it.tiles, Detail.TILES, 20)
	kit.tube(0.04, 0.02, 0.9, at + Vector3(0, tall + 0.6 + r * 2.3, 0), Color("d9b65a"), 0, 6)
	for level in int(tall / 2.0):
		for i in 4:
			kit.plot(at, i * PI / 2.0 + PI / 4.0 * (level % 2))
			kit.window(Vector3(0, 1.2 + level * 2.0, r - 0.02), Vector2(0.34, 1.0), it.wall.lightened(0.15), null, Vector2i(1, 3))
	kit.plot()


static func _stonework(kit: Kit, it: Dictionary, skip: Array) -> void:
	var floors := _floors(kit)
	for side in 4:
		var long := kit.face(side)
		for level in range(0, floors + 1):
			kit.box(Vector3(long + 0.14, 0.16, 0.14), Vector3(0, level * STORY + (0.2 if level == 0 else -0.06), 0.04), it.wall.lightened(0.14), Detail.STONE)
		for i in int(long / 0.9): # as ameias
			kit.box(Vector3(0.45, 0.4, 0.24), Vector3((i - (int(long / 0.9) - 1) / 2.0) * 0.9, kit.high + 0.2, 0.0), it.wall.lightened(0.08), Detail.STONE)
	kit.windows(floors, STORY, 2.3, Vector2(1.0, 1.2), it.wall.lightened(0.22), null, skip, Vector2i(3, 3))


static func _manor(kit: Kit, it: Dictionary) -> void:
	_stonework(kit, it, [])
	var w := kit.wide / 2.0
	var d := kit.deep / 2.0
	for corner: Array in [[-w, d, 8.0, 1.5], [w, d, 8.0, 1.5], [-w, -d, 7.0, 1.3], [w, -d, 10.5, 1.7]]:
		_tower(kit, Vector3(corner[0], 0, corner[1]), corner[3], corner[2], it)
	kit.face(0)
	var x := kit.door
	kit.box(Vector3(4.6, kit.high + 0.8, 1.4), Vector3(x, (kit.high + 0.8) / 2.0, 0.55), it.wall, Detail.STONE) # o corpo da entrada, com a empena
	var was := kit.here
	kit.here = kit.here * Transform3D(Basis(Vector3.UP, PI / 2.0), Vector3(x, kit.high + 0.8, 0.0))
	kit.roof(2.5, 4.6, 2.8, Vector3.ZERO, it.tiles, it.wall, Detail.TILES, Detail.STONE, 0.15)
	kit.here = was
	kit.box(Vector3(2.1, 2.1, 0.3), Vector3(x, 1.05, 1.25), it.wall.lightened(0.18), Detail.STONE) # o portão em arco
	kit.box(Vector3(1.5, 1.6, 0.12), Vector3(x, 0.9, 1.4), Color("4a3020"), Detail.BOARDS)
	kit.tube(0.75, 0.75, 0.12, Vector3(x, 1.7, 1.4), Color("4a3020"), Detail.BOARDS, 20, Vector3(90, 0, 0))
	for y: float in [0.6, 1.3]:
		kit.box(Vector3(1.4, 0.07, 0.04), Vector3(x, y, 1.48), DARK)
	kit.window(Vector3(x, STORY * 2.0 - 0.4, 1.25), Vector2(2.2, 2.0), it.wall.lightened(0.22), null, Vector2i(5, 5))
	kit.window(Vector3(x, kit.high + 1.4, 1.25), Vector2(0.9, 1.0), it.wall.lightened(0.22), null, Vector2i(3, 3))
	kit.stairs(4.4, 0.4, 4, Vector3(x, 0, 1.3), STONE)
	for s: float in [-1.0, 1.0]: # os leões de pedra e os ciprestes
		kit.box(Vector3(0.7, 0.8, 0.9), Vector3(x + s * 2.7, 0.4, 2.0), STONE, Detail.STONE)
		kit.dome(0.3, 0.5, Vector3(x + s * 2.7, 0.8, 1.9), STONE, Detail.STONE, 10)
		kit.dome(0.2, 0.3, Vector3(x + s * 2.7, 1.15, 2.15), STONE, Detail.STONE, 10)
		for i in 2:
			kit.tube(0.42, 0.0, 2.8, Vector3(x + s * (4.2 + i * 1.7), 1.45, 1.3), Color("2f4a33"), Detail.GRASS, 10)
	kit.plot(Vector3(0, kit.high, 0))
	for flue: Array in [[-3.0, -2.0], [3.4, 1.0], [0.5, -3.5]]:
		kit.box(Vector3(0.8, 4.4, 1.2), Vector3(flue[0], 2.0, flue[1]), it.wall.darkened(0.1), Detail.STONE)
		for s: float in [-1.0, 1.0]:
			kit.tube(0.16, 0.13, 0.5, Vector3(flue[0], 4.4, flue[1] + s * 0.3), Color("9a5a44"), 0, 10)


static func _wing(kit: Kit, it: Dictionary) -> void:
	_stonework(kit, it, [])
	_tower(kit, Vector3(-kit.wide / 2.0, 0, kit.deep / 2.0), 1.1, 5.6, it)
	var long := kit.face(0)
	for i in 3:
		kit.box(Vector3(0.4, kit.high * 0.8, 0.5), Vector3((i - 0.5) * long / 2.6, kit.high * 0.4, 0.2), it.wall.lightened(0.05), Detail.STONE)


static func _plant(kit: Kit, it: Dictionary) -> void:
	var floors := _floors(kit)
	_brick(kit, it.wall, Color("6d6a62"), floors)
	for side in 4:
		var long := kit.face(side)
		var count := int(long / 2.4)
		for level in floors:
			for i in count:
				var x := (i - (count - 1) / 2.0) * 2.4
				if side == 0 and level == 0 and absf(x - kit.door) < 2.2:
					continue
				kit.window(Vector3(x, level * STORY + 1.1, 0), Vector2(1.7, 1.25), Color("3f4a4a"), null, Vector2i(5, 4))
	var long := kit.face(0)
	kit.box(Vector3(3.6, 0.2, 1.3), Vector3(kit.door, 1.85, 0.6), Color("4d5a63"), Detail.METAL)
	kit.box(Vector3(long * 0.9, 1.15, 0.16), Vector3(0, kit.high + 0.85, 0.05), Color("1f4a3a"))
	kit.sign_text(String(it.name).to_upper(), long * 0.84, 0.6, Vector3(0, kit.high + 0.85, 0.14))
	kit.plot(Vector3(0, kit.high, 0))
	for i in 5: # o telhado de serra
		var z := (i - 2) * kit.deep / 5.0
		var span := kit.deep / 5.0
		var x := kit.wide / 2.0 - 0.1
		kit.quad(Vector3(-x, 0.05, z - span / 2.0), Vector3(x, 0.05, z - span / 2.0), Vector3(x, 1.4, z + span / 2.0), Vector3(-x, 1.4, z + span / 2.0), Vector3(0, 1, -0.5), Color("6b7073"), Detail.METAL)
		kit.quad(Vector3(-x, 0, z + span / 2.0), Vector3(x, 0, z + span / 2.0), Vector3(x, 1.4, z + span / 2.0), Vector3(-x, 1.4, z + span / 2.0), Vector3(0, 0, 1), Color("5c7480"))
		for s: float in [-1.0, 1.0]:
			kit.tri(Vector3(s * x, 0, z - span / 2.0), Vector3(s * x, 0, z + span / 2.0), Vector3(s * x, 1.4, z + span / 2.0), Vector3(s, 0, 0), it.wall)
	for x: float in [-4.6, -1.6]: # as chaminés listradas
		kit.plot(Vector3(x, 0, -kit.deep / 2.0 - 1.3))
		kit.box(Vector3(2.0, 1.0, 2.0), Vector3(0, 0.5, 0), it.wall)
		for i in 10:
			kit.tube(0.85 - i * 0.035, 0.85 - (i + 1) * 0.035, 1.5, Vector3(0, 1.7 + i * 1.5, 0), [it.wall, it.wall, it.wall, it.wall, it.wall, it.wall, WHITE, Color("a8231c"), WHITE, Color("a8231c")][i], 0, 18)
	for i in 3: # os tanques de adubo e os canos
		kit.plot(Vector3(kit.wide / 2.0 + 2.3, 0, (i - 1) * 4.2))
		kit.tube(1.6, 1.6, 4.4, Vector3(0, 2.7, 0), Color("d3d7d5"), Detail.METAL, 22)
		kit.dome(1.6, 0.8, Vector3(0, 4.9, 0), Color("c0c6c5"), Detail.METAL, 22)
		kit.tube(1.62, 1.62, 0.5, Vector3(0, 3.9, 0), Color("1f4a3a"), 0, 22)
		for a in 4:
			kit.box(Vector3(0.2, 0.6, 0.2), Vector3(cos(a * PI / 2.0 + 0.7) * 1.3, 0.3, sin(a * PI / 2.0 + 0.7) * 1.3), DARK)
		kit.bar(Vector3(-1.2, 5.4, 0), Vector3(-3.0, 5.4, 0), 0.3, Color("c2571a"))
		kit.bar(Vector3(0, 5.5, 0), Vector3(0, 5.5, 4.2 if i < 2 else 0.01), 0.24, Color("c2571a"))


static func _shed(kit: Kit) -> void:
	for side in 4:
		var long := kit.face(side)
		for i in int(long / 0.32): # a chapa ondulada
			kit.box(Vector3(0.12, kit.high, 0.05), Vector3((i + 0.5) * 0.32 - long / 2.0, kit.high / 2.0, 0.02), Color("9db0b4"), Detail.METAL)
	var long := kit.face(0)
	for i in 3:
		var x := (i - 1) * long / 3.2
		if absf(x - kit.door) < 1.3:
			continue
		for slat in 7:
			kit.box(Vector3(2.6, 0.23, 0.08 + 0.03 * (slat % 2)), Vector3(x, 0.12 + slat * 0.23, 0.06), Color("c2571a").darkened(0.05 * (slat % 2)))
		kit.box(Vector3(2.8, 0.7, 1.1), Vector3(x, 0.02, 0.6), Color("8f8c84"), Detail.STONE)


static func _fuel(kit: Kit, it: Dictionary) -> void:
	var red := Color("b3322a")
	var long := kit.face(0)
	_shopfront(kit, long, Color("d8d4c8"))
	for side in 4:
		var wall := kit.face(side)
		kit.box(Vector3(wall + 0.1, 0.34, 0.1), Vector3(0, kit.high - 0.17, 0.04), red)
		kit.box(Vector3(wall + 0.1, 0.1, 0.12), Vector3(0, kit.high - 0.42, 0.04), Color("e8c84a"))
		kit.box(Vector3(wall + 0.12, 0.4, 0.2), Vector3(0, kit.high + 0.2, -0.05), it.wall, Detail.PLASTER)
	kit.face(0)
	kit.sign_text(String(it.name).to_upper(), long * 0.8, 0.26, Vector3(0, kit.high - 0.17, 0.11))
	kit.box(Vector3(long, 0.4, 4.4), Vector3(0, 3.0, 3.1), WHITE) # a cobertura das bombas
	kit.box(Vector3(long + 0.06, 0.16, 4.46), Vector3(0, 3.0, 3.1), red)
	for s: float in [-1.0, 1.0]:
		var x := s * long * 0.26
		kit.box(Vector3(0.26, 2.9, 0.26), Vector3(x, 1.45, 3.4), Color("d9dcdc"))
		kit.box(Vector3(1.5, 0.16, 0.8), Vector3(x, 0.08, 3.4), Color("a9a69c"), Detail.STONE)
		for e: float in [-1.0, 1.0]: # as bombas
			var at := Vector3(x + e * 0.48, 0, 3.4)
			kit.box(Vector3(0.36, 1.0, 0.3), at + Vector3(0, 0.62, 0), red)
			kit.box(Vector3(0.3, 0.3, 0.32), at + Vector3(0, 0.92, 0), WHITE)
			kit.tube(0.18, 0.18, 0.12, at + Vector3(0, 1.28, 0), Color("fbf6e6"), 0, 16, Vector3(90, 0, 0))
			kit.bar(at + Vector3(0.2, 0.9, 0), at + Vector3(0.28, 0.3, 0.14), 0.035, DARK)
			kit.bar(at + Vector3(0.28, 0.3, 0.14), at + Vector3(0.2, 0.7, 0.16), 0.035, DARK)
	kit.box(Vector3(0.18, 4.6, 0.18), Vector3(long / 2.0 + 0.8, 2.3, 4.6), Color("d9dcdc")) # o letreiro alto
	kit.box(Vector3(1.8, 1.2, 0.2), Vector3(long / 2.0 + 0.8, 4.3, 4.6), red)
	kit.sign_text("POSTO", 1.5, 0.4, Vector3(long / 2.0 + 0.8, 4.45, 4.72))
	kit.sign_text("24 HORAS", 1.3, 0.24, Vector3(long / 2.0 + 0.8, 4.0, 4.72), Color("ffe08a"))


static func _fire(kit: Kit, it: Dictionary) -> void:
	_brick(kit, it.wall, STONE, 1)
	var long := kit.face(0)
	for i in 3:
		var x := (i - 1) * long / 3.05
		if absf(x - kit.door) < 1.45:
			continue
		for slat in 6:
			kit.box(Vector3(2.5, 0.26, 0.07 + 0.03 * (slat % 2)), Vector3(x, 0.13 + slat * 0.26, 0.05), Color("c2302a"))
		for k in 4:
			kit.glass.append([kit.base * kit.here * Transform3D(Basis.IDENTITY, Vector3(x + (k - 1.5) * 0.55, 1.2, 0.12)), Vector3(0.42, 0.26, 0.04)])
		kit.box(Vector3(2.8, 0.16, 0.14), Vector3(x, 1.68, 0.05), STONE)
	_cornice(kit, long, 0.9, it.wall, STONE, true)
	kit.sign_text(String(it.name).to_upper(), long * 0.7, 0.34, Vector3(0, kit.high + 0.25, 0.04), WHITE)
	kit.box(Vector3(1.9, 6.0, 1.9), Vector3(long / 2.0 - 0.95, 3.0, -1.2), it.wall) # a torre das mangueiras
	kit.box(Vector3(2.15, 0.2, 2.15), Vector3(long / 2.0 - 0.95, 6.0, -1.2), STONE)
	kit.box(Vector3(0.8, 1.0, 0.1), Vector3(long / 2.0 - 0.95, 5.0, -0.23), Color("3f4448"))
	kit.dome(0.32, 0.4, Vector3(long / 2.0 - 0.95, 6.1, -1.2), Color("d9b65a"), 0, 12)
