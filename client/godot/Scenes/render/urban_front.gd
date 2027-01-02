extends RefCounted
## #1369: a cara do prédio de cidade asfaltada. O que ele é sai do nome do tipo que o cenário escreve ("Cinema Aurora", "Banco da Baía"), então quem cria uma cidade no criador
## ganha a fachada só com o nome: loja tem vitrine corrida, toldo e letreiro; prédio público, colunas; hospital, cruz; torre, coroa própria. Só o prédio na beira de uma
## avenida (`road.avenue`) muda; a vila de terra fica como era.

const Grid := preload("res://Scenes/grid.gd")
const REACH := 3 ## a quantas células da planta a calçada ainda é a do prédio

## palavras do nome -> [jeito, cor do letreiro, cor do toldo ("" = sem toldo)]
const LOOKS := [
	[["catedral"], "cathedral", "", ""], [["cassino"], "hotel", "8c1c2b", "8c1c2b"],
	[["corporação", "indústrias", "conglomerado"], "corp", "", ""], [["gazeta"], "gazette", "", ""], [["diário", "jornal"], "press", "1d2b3a", ""],
	[["casa", "vila", "sobrado", "celeiro", "sítio", "capela", "igreja"], "home", "", ""],
	[["mercado", "venda", "feira"], "shop", "b3392f", "c9463a"], [["padaria", "confeitaria"], "shop", "8a4f22", "d8963e"],
	[["farmácia", "drogaria"], "shop", "1f7a4d", "2f9a63"], [["restaurante", "lanchonete", "bar"], "shop", "7a2230", "9c2f3f"],
	[["roupa", "galeria", "loja"], "shop", "2b3f66", "3f5c94"], [["oficina", "garagem", "posto"], "garage", "c2571a", ""],
	[["armazém", "depósito", "cooperativa"], "garage", "4d5a63", ""], [["cinema", "teatro"], "marquee", "8c1c2b", ""],
	[["prefeitura", "biblioteca", "museu", "universidade", "escola", "tribunal"], "civic", "3b4650", ""], [["banco"], "bank", "20415c", ""],
	[["hospital", "clínica"], "hospital", "b3221c", ""], [["hotel", "pousada"], "hotel", "8c2f56", "8c2f56"],
	[["delegacia", "polícia"], "civic", "1f3f7a", ""], [["bombeiro"], "garage", "a8231c", ""], [["estação"], "marquee", "2f4b3f", ""],
	[["relógio"], "clock", "3b4650", ""],
]
## a parede de cada prédio, sorteada pelo id: tijolo, pedra, reboco, concreto e vidro. [parede, vidro, cortina, pilares, vão, tijolo]
const FACES := [
	[Color("8a5f50"), Color("2f3d45"), 0.0, 0.0, 1.0, 1.0], [Color("b8ad98"), Color("33414a"), 0.0, 1.0, 1.0, 0.0], [Color("8d9aa2"), Color("2b4f68"), 1.0, 0.0, 1.0, 0.0],
	[Color("a08672"), Color("3a464c"), 0.0, 1.0, 1.0, 1.0], [Color("cdc8bc"), Color("4a6472"), 0.0, 0.0, 1.5, 0.0], [Color("4f5f69"), Color("2e6072"), 1.0, 1.0, 1.0, 0.0],
	[Color("6e4b42"), Color("303a40"), 0.0, 0.0, 1.0, 1.0], [Color("a3a7a6"), Color("3c5a6b"), 0.0, 0.0, 2.0, 0.0], [Color("a89a7c"), Color("35424a"), 0.0, 1.0, 1.5, 0.0],
	[Color("6f8079"), Color("2f5a52"), 1.0, 0.0, 1.5, 0.0], [Color("bcb0a4"), Color("47505a"), 0.0, 1.0, 1.0, 0.0], [Color("8d959b"), Color("5a5648"), 1.0, 1.0, 1.0, 0.0],
	[Color("17211f"), Color("1d4a3e"), 1.0, 1.0, 1.0, 0.0],
	[Color("788892"), Color("35607e"), 1.0, 0.0, 1.0, 0.0], [Color("9ba0a0"), Color("26404f"), 1.0, 1.0, 1.5, 0.0],
]

## #214: o térreo do comércio em metros de verdade. O andar do motor tem 3 m; o prédio de comércio ou público de `LOFTY` andares para cima (o de moradia e o de outra época, não) desenha o térreo `LIFT_M` mais alto e tira
## isso dos três andares seguintes (2,7 m cada), de modo que do quarto andar ao topo nada muda. Altura, planta e colisão seguem as do motor.
const LOFTY := 4
const LIFT_M := 0.9
const LIFTED := 3 ## andares que cedem a altura (o shader `tower.gdshader` faz a mesma conta)
const SIGN_LOW_M := 2.95 ## a borda de baixo do letreiro: acima da vitrine, em cima da laje do primeiro andar ou na platibanda
const LOW_SIGN_M := Vector2(2.72, 3.12) ## a loja de um andar: o letreiro acaba quase no telhado, porque por ali se anda (#953)
const SIGN_DROP := 0.45 ## quanto do térreo mais alto o letreiro acompanha
const SILL := 0.26 ## onde começa a janela do andar, em partes dele (o shader `tower.gdshader`)
const AWNING_OUT_M := 1.0 ## o toldo fica dentro da calçada de 1,5 m, antes do tronco da árvore
const AWNING_LEAN := 0.32
const DARK := 12 ## a fachada negra da corporação
const GLASS: Array[int] = [2, 5, 9, 11, 13, 14, 1]
## o reboco das casas e dos prédios baixos da cidade: sem ele, o dado de parede do motor dava a cidade inteira cinza
const PLASTER := [Color("c9a98a"), Color("d8cdb8"), Color("a9b8b4"), Color("c98f73"), Color("b8a7a0"), Color("dcc48f"), Color("8fa3ab"), Color("b5bfa0")]

const District := preload("res://Scenes/render/urban_district.gd") ## #1504
const Gazette := preload("res://Scenes/render/gazette_front.gd") ## #1504

static var _vitrines := {} ## o que há atrás do vidro (`vitrine.gdshader`) -> material
static var roads: Dictionary = {} ## as ruas do escopo desenhado (`building_renderer.rebuild`)


static func look(info: Dictionary, name: String) -> Dictionary:
	if roads.is_empty():
		return {}
	var beside := _beside(info)
	if beside == "":
		return {}
	var said := name.to_lower()
	for entry in LOOKS:
		for word in entry[0]:
			if word in said:
				if entry[1] == "home" and int(info.floors) < 4:
					return {}
				if entry[1] in ["corp", "press"] and District.at(info.cell) >= 0: # #1504: no bairro com cara própria, torre da pedra de lá com o letreiro: a cunha verde e o globo têm dono
					return {"kind": "stone", "sign": "2a2d31", "awning": "", "name": name}
				return {"kind": entry[1], "sign": entry[2], "awning": entry[3], "name": name}
	return {"kind": "block", "sign": "", "awning": "", "name": name} if beside == "c" else {}


## A avenida à porta: "c" com calçada, "a" só a pista (o posto na estrada), "" longe de avenida.
static func _beside(info: Dictionary) -> String:
	var found := ""
	for entry in info.footprint:
		for dir in [Vector2i(REACH, 0), Vector2i(-REACH, 0), Vector2i(0, REACH), Vector2i(0, -REACH), Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]:
			var kind := String(roads.get(info.cell + entry.cell + dir, {}).get("avenue", ""))
			if kind == "c":
				return kind
			if kind != "":
				found = kind
	return found


static func face_of(info: Dictionary, form: Dictionary) -> int:
	match String(form.get("urban", {}).get("kind", "")):
		"hospital", "civic":
			return 4
		"bank", "clock":
			return 1
		"press":
			return 1
		"corp":
			return DARK
		"gazette":
			return Gazette.FACE
	var own := District.face_of(info) # #1504: o bairro com cara própria
	if own >= 0:
		return own
	if int(info.floors) >= 22: # a torre de escritórios é de vidro
		return GLASS[posmod(hash([int(info.id), 3]), GLASS.size())]
	var luck := posmod(hash([int(info.id), int(info.type)]), FACES.size())
	return 2 if luck == DARK else luck


static func face(index: int) -> Array:
	return District.face(index) if index >= District.FROM else (Gazette.LOOK if index == Gazette.FACE else FACES[index])


## O vidro do térreo: a loja mostra mercadoria; o teatro e o cinema, os cartazes; o banco, o hotel, o jornal e a estação, o saguão.
static func vitrine(form := {}) -> ShaderMaterial:
	var urban: Dictionary = form.get("urban", {})
	var said := String(urban.get("name", "")).to_lower()
	var inside := 0 if String(urban.get("kind", "shop")) == "shop" else (1 if "teatro" in said or "cinema" in said else 2)
	if not _vitrines.has(inside):
		var made := ShaderMaterial.new()
		made.set_meta("own_paint", true)
		made.shader = preload("res://shaders/world/vitrine.gdshader")
		made.set_shader_parameter("inside", inside)
		made.set_shader_parameter("glow", _night)
		_vitrines[inside] = made
	return _vitrines[inside]


static var _night := 0.0


static func night(glow: float) -> void:
	_night = glow
	for inside in _vitrines:
		(_vitrines[inside] as ShaderMaterial).set_shader_parameter("glow", glow)


## A parede do térreo: a da fachada de cima; na casa da cidade, um reboco sorteado; longe de avenida, a de sempre.
static func wall_of(info: Dictionary, form: Dictionary) -> Variant:
	if not form.urban.is_empty():
		return face(face_of(info, form))[0]
	var own := District.face_of(info)
	if own >= 0:
		return face(own)[0]
	return PLASTER[posmod(hash([int(info.id), 9]), PLASTER.size())] if not roads.is_empty() and _beside(info) != "" else form.wall


static func sells(form: Dictionary) -> bool:
	return String(form.get("urban", {}).get("kind", "")) in ["shop", "hotel", "marquee", "press", "stone", "bank"]


## A altura do térreo desenhado (unidades).
static func ground(floors: int, kind: String) -> float:
	return Grid.floor_height() + (Grid.units(LIFT_M) if lofty(floors, kind) else 0.0)


static func lofty(floors: int, kind: String) -> bool:
	return floors >= LOFTY and kind not in ["", "block", "home"]


## A borda de baixo do letreiro (unidades): a vitrine e o toldo ficam abaixo dela.
static func sign_low(floors: int, kind: String) -> float:
	return Grid.units(LOW_SIGN_M.x) if floors == 1 else Grid.units(SIGN_LOW_M) + (ground(floors, kind) - Grid.floor_height()) * SIGN_DROP


## A altura do letreiro (unidades): até logo abaixo do peitoril do primeiro andar, para não tapar janela.
static func sign_high(floors: int, kind: String) -> float:
	var wanted := 0.46 if kind != "marquee" else 0.7
	if floors == 1:
		return Grid.units(LOW_SIGN_M.y - LOW_SIGN_M.x)
	var above := (Grid.floor_height() * (LIFTED + 1) - ground(floors, kind)) / LIFTED if lofty(floors, kind) else Grid.floor_height()
	return minf(wanted, ground(floors, kind) + above * SILL - 0.05 - sign_low(floors, kind))


## O letreiro corrido e o toldo, na fachada da porta e nas outras que dão para a avenida. `box` = a planta (células).
static func hang(renderer: Node, root: Node3D, form: Dictionary, corner: Vector2i, span: Vector2i, door: Vector3, out: Vector3, floors := 1) -> void:
	var urban: Dictionary = form.get("urban", {})
	if urban.is_empty() or not door.is_finite():
		return
	var floor_y := ground(floors, String(urban.kind))
	var low := sign_low(floors, String(urban.kind))
	var along := Vector3(absf(out.z), 0, absf(out.x))
	var wide := float(span.x if out.x == 0.0 else span.y)
	var middle := Vector3(corner.x + span.x / 2.0, 0, corner.y + span.y / 2.0)
	var front := middle + out * float(span.x if out.x != 0.0 else span.y) / 2.0
	var flat := func(color: Color) -> Material: return renderer._shared_flat(color)
	if urban.sign != "" and urban.kind not in ["civic", "bank"]:
		var board := Color(String(urban.sign))
		var high := sign_high(floors, String(urban.kind))
		var y := low + high / 2.0
		renderer._box(root, along * wide * 0.94 + out.abs() * 0.1 + Vector3(0, high, 0), front + out * 0.09 + Vector3(0, y, 0), flat.call(board), 0, "Trim")
		renderer._box(root, along * wide * 0.96 + out.abs() * 0.12 + Vector3(0, 0.04, 0), front + out * 0.09 + Vector3(0, y - high / 2.0, 0), flat.call(board.lightened(0.45)), 0, "Trim")
		root.add_child(_letters(String(urban.name).to_upper(), wide * 0.86, high * 0.62, front + out * 0.155 + Vector3(0, y, 0), out))
	if urban.awning != "":
		var cloth := Color(String(urban.awning))
		var reach := Grid.units(AWNING_OUT_M)
		var stripes := maxi(int(wide / 0.5), 2)
		for i in stripes:
			var strip: MeshInstance3D = renderer._box(root, Vector3(wide * 0.9 / stripes, 0.035, reach / cos(AWNING_LEAN)), front + out * reach / 2.0 + along * (float(i) + 0.5 - stripes / 2.0) * wide * 0.9 / stripes
				+ Vector3(0, low - 0.04 - reach / 2.0 * tan(AWNING_LEAN), 0), flat.call(cloth if i % 2 == 0 else Color("efe9dc")), 0, "Trim")
			strip.rotation = Vector3(AWNING_LEAN, atan2(out.x, out.z), 0)
	match String(urban.kind):
		"gazette":
			Gazette.portal(root, flat, door, out, low)
		"civic", "bank":
			var stone: Material = flat.call(Color("d9d2c2"))
			var columns := maxi(int(wide / 1.7), 4)
			for i in columns: # as colunas da frente, com a escada e a viga
				var at := front + out * 0.55 + along * ((float(i) + 0.5) / columns - 0.5) * wide * 0.9
				if absf((at - door).dot(along)) < 0.6:
					continue
				renderer._box(root, Vector3(0.22, floor_y * 0.96, 0.22), at + Vector3(0, floor_y * 0.48, 0), stone, 0, "Trim")
				renderer._box(root, Vector3(0.32, 0.1, 0.32), at + Vector3(0, floor_y * 0.92, 0), stone, 0, "Trim")
			renderer._box(root, along * wide * 0.96 + out.abs() * 0.9 + Vector3(0, 0.46, 0), front + out * 0.42 + Vector3(0, floor_y + 0.1, 0), stone, 0, "Trim")
			var carved := _letters(String(urban.name).to_upper(), wide * 0.8, 0.3, front + out * 0.885 + Vector3(0, floor_y + 0.1, 0), out)
			carved.modulate = Color("4a463d")
			root.add_child(carved)
			for step in 2:
				renderer._box(root, along * wide * 0.92 + out.abs() * (0.95 - step * 0.2) + Vector3(0, 0.04, 0), front + out * (0.48 - step * 0.1) + Vector3(0, 0.04 + step * 0.04, 0), stone, 0, "Trim")
		"marquee": # a marquise com a fileira de lâmpadas
			renderer._box(root, along * wide * 0.7 + out.abs() * 0.72 + Vector3(0, 0.16, 0), front + out * 0.36 + Vector3(0, low - 0.09, 0), flat.call(Color("2a2a2e")), 0, "Trim")
			for i in int(wide * 1.4):
				renderer._box(root, Vector3(0.07, 0.07, 0.07), front + out * 0.74 + along * ((float(i) + 0.5) / int(wide * 1.4) - 0.5) * wide * 0.68 + Vector3(0, low - 0.09, 0), renderer.window_material, 0, "Window")
		"garage": # os portões de enrolar
			var gates := maxi(int(wide / 3.2), 1)
			for i in gates:
				var at := front + along * ((float(i) + 0.5) / gates - 0.5) * wide
				if absf((at - door).dot(along)) < 1.35:
					continue
				for slat in 9: # 2,6 m: entra uma caminhonete
					renderer._box(root, along * 2.1 + out.abs() * (0.05 + 0.02 * (slat % 2)) + Vector3(0, 0.19, 0), at + out * 0.03 + Vector3(0, 0.12 + slat * 0.19, 0), flat.call(Color("9aa1a4") if slat % 2 == 0 else Color("868e92")), 0, "Trim")


static func _letters(text: String, wide: float, tall: float, at: Vector3, out: Vector3) -> Label3D:
	var label := Label3D.new()
	label.name = "SignLetters"
	label.text = text
	label.font_size = 64
	label.outline_size = 0
	label.modulate = Color("fbf6e6")
	label.pixel_size = minf(tall / 48.0, wide / (text.length() * 40.0))
	label.position = at
	label.rotation.y = atan2(out.x, out.z)
	label.double_sided = false
	label.visibility_range_end = 70.0
	return label
