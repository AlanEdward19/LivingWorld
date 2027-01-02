extends RefCounted
## #1369: a cidade pequena e o campo. O que o prédio é sai do nome do tipo que o cenário escreve (igual a `urban_front.gd`), então quem cria a sua no criador ganha o celeiro, a
## igreja ou o café-cinema só com o nome. A casa de família sem nome na beira da rua vira casa de tábua com varanda; a grande, longe da rua, casa de fazenda.
## As peças são feitas em `country_farm.gd` e `country_town.gd`, com a bancada de `country_kit.gd`; o filme (`film_set.gd`) usa as mesmas (`model`).

const Grid := preload("res://Scenes/grid.gd")
const Kit := preload("res://Scenes/render/country_kit.gd")
const Farm := preload("res://Scenes/render/country_farm.gd")
const Town := preload("res://Scenes/render/country_town.gd")
const Urban := preload("res://Scenes/render/urban_front.gd")
const Marks := preload("res://Scenes/render/city_marks.gd") ## #1505
const Detail := preload("res://Scenes/render/material_detail.gd")
const Merge := preload("res://Scenes/render/building_mesh.gd")
const Look := preload("res://Scenes/npc_look.gd")

## palavras do nome -> [peça, telhado (`house_forms.gd`), altura do telhado pelo vão, parede, matéria, cor do telhado]. Telhado "" = a peça é desenhada inteira (silo, torre d'água).
const LOOKS := [
	[["celeiro"], ["barn", "gambrel", 0.5, "8e2f26", Detail.BOARDS, "4a4d50"]], [["silo"], ["silo", "", 0.0, "c9ccca", 0, ""]], [["moinho de vento", "cata-vento"], ["windmill", "", 0.0, "8d9498", 0, ""]],
	[["caixa d'água", "torre d'água"], ["water", "", 0.0, "dfe5e6", 0, ""]], [["arquibancada"], ["bleachers", "", 0.0, "a9b0b3", 0, ""]], [["bem-vindo", "boas-vindas"], ["welcome", "", 0.0, "6b4a30", 0, ""]],
	[["casa de sítio", "casa de fazenda", "sede da fazenda"], ["farmhouse", "gable", 0.5, "e8e2d2", Detail.PLANKS, "5a4a42"]],
	[["muralha", "muro d"], ["rampart", "", 0.0, "a39c8d", Detail.STONE, ""]], [["portão da mansão (esq", "portão da mansão (dir"], ["gate", "", 0.0, "a39c8d", Detail.STONE, ""]],
	[["ala da mansão"], ["wing", "gable", 0.62, "a39c8d", Detail.STONE, "474d55"]], [["mansão", "castelo"], ["manor", "hipped", 0.5, "a39c8d", Detail.STONE, "474d55"]],
	[["galpão"], ["shed", "gable", 0.2, "8fa0a4", 0, "747d80"]],
	[["igreja", "capela"], ["church", "gable", 0.62, "eeeade", Detail.PLANKS, "4d5358"]], [["fábrica", "usina"], ["plant", "flat", 0.0, "8a5646", 0, "6b7073"]],
	[["ginásio"], ["gym", "gable", 0.22, "8f4f3f", 0, "5d666a"]], [["colégio", "escola"], ["school", "flat", 0.0, "8f4f3f", 0, "77756e"]], [["médico", "hospital", "posto de saúde"], ["clinic", "flat", 0.0, "e4dfd2", Detail.PLASTER, "8b8f8f"]],
	[["cine", "teatro"], ["cinema", "flat", 0.0, "b9674a", 0, "6d6a66"]], [["prefeitura"], ["hall", "hipped", 0.3, "9a5a47", 0, "4d565c"]], [["posto"], ["fuel", "flat", 0.0, "ece7da", Detail.PLASTER, "b5b8b8"]],
	[["bombeiro"], ["fire", "flat", 0.0, "93463a", 0, "77756e"]],
]
const SMALL := 6 ## a cidade cujo prédio mais alto não chega a tantos andares é pequena: o comércio dela é de tijolo, com platibanda
const WALLS := [Color("e8e2d2"), Color("9db2b8"), Color("e3cf9a"), Color("b7c2a4"), Color("d9b9a2"), Color("c9ced1"), Color("a8564a"), Color("8fa39a")]
const ROOFS := [Color("56504b"), Color("6a4a3e"), Color("4a5560"), Color("5b5f58")]
const BRICKS := [Color("8f4f3f"), Color("a9654d"), Color("b89a78"), Color("7a4438"), Color("c4b59a"), Color("8a6a58")]
const VARIED := {"farmhouse": ["f0ece0", "b9c9cc", "d8c690", "c7cfb2", "b25a48", "dcc3ae"], "barn": ["8e2f26", "8d867a", "ebe6da", "4d6650", "a34a2c"]}
const FARMHOUSE := Color("e9c65c")
const BIG := 90 ## células de planta: daí para cima a casa de família é a da fazenda

static var small := false


## Aprende se a cidade desenhada é pequena (`building_renderer.rebuild`).
static func learn(buildings: Dictionary) -> void:
	var top := 0
	for id in buildings:
		top = maxi(top, int(buildings[id].floors))
	small = not Urban.roads.is_empty() and top < SMALL


## #1616: com duas cidades à vista, cada prédio tem a cara da dele: a pequena ao lado da grande continua pequena, esteja quem olha em qual estiver.
static var _tops: Dictionary = {} ## cidade -> andares do mais alto
static var _city: Dictionary = {} ## prédio -> cidade


static func learn_each(buildings: Dictionary, city_of: Dictionary) -> void:
	_city = city_of
	_tops = {}
	for id in buildings:
		var city = city_of.get(id)
		if city != null:
			_tops[city] = maxi(_tops.get(city, 0), int(buildings[id].floors))


static func in_small(id: int) -> bool:
	return int(_tops[_city[id]]) < SMALL if _city.has(id) and _tops.has(_city[id]) else small


## {kind, roof, pitch, wall, matter, tiles, name} ou vazio: o prédio segue como sempre foi desenhado.
static func look(info: Dictionary, name: String) -> Dictionary:
	if Urban.roads.is_empty() or Look.era != "modern" or info.footprint.is_empty() or info.get("walls", []).is_empty():
		return {}
	var id := int(info.id)
	if int(info.type) == -1:
		if int(info.floors) > 3 or not in_small(id):
			return {}
		if info.footprint.size() >= BIG:
			return {"kind": "farmhouse", "roof": "gable", "pitch": 0.5, "wall": FARMHOUSE, "matter": Detail.PLANKS, "tiles": Color("5a4a42"), "name": ""}
		return {"kind": "cottage", "roof": ["gable", "gable", "hipped", "saltbox"][posmod(hash([id, 1]), 4)], "pitch": 0.42, "wall": WALLS[posmod(hash([id, 2]), WALLS.size())], "matter": Detail.PLANKS,
			"tiles": ROOFS[posmod(hash([id, 3]), ROOFS.size())], "name": ""}
	var mark := "" if in_small(id) or name == "" else Marks.of(name) # #1505: o marco da cidade grande
	if mark != "":
		return {"kind": mark, "roof": "", "pitch": 0.0, "wall": Color.WHITE, "matter": 0, "tiles": Color.WHITE, "name": name}
	if name == "" or int(info.floors) > 3:
		return {}
	var said := name.to_lower()
	for entry in LOOKS:
		for word in entry[0]:
			if word in said:
				if not in_small(id) and entry[1][0] not in ["farmhouse", "barn", "silo", "windmill", "water", "church", "manor", "wing", "rampart", "gate", "bleachers", "welcome"]:
					return {}
				var e: Array = entry[1].duplicate()
				if VARIED.has(e[0]) and not "fazenda" in said: # cada sítio do seu jeito
					e[3] = VARIED[e[0]][posmod(hash([id, 5]), VARIED[e[0]].size())]
					e[5] = ROOFS[posmod(hash([id, 6]), ROOFS.size())].to_html(false)
				return {"kind": e[0], "roof": e[1], "pitch": e[2], "wall": Color(e[3]), "matter": e[4], "tiles": Color(e[5]) if e[5] != "" else Color.WHITE, "name": name}
	if not in_small(id):
		return {}
	return {"kind": "store", "roof": "flat", "pitch": 0.0, "wall": BRICKS[posmod(hash([id, name]), BRICKS.size())], "matter": 0, "tiles": Color("6f6c67"), "name": name, "id": id}


## Põe em `form` a fachada da cidade grande (`urban`) e a da cidade pequena (`country`): só uma vale.
static func fit(info: Dictionary, form: Dictionary) -> void:
	form.country = look(info, String(form.name))
	form.urban = {} if not form.country.is_empty() else Urban.look(info, String(form.name))


## Desenha a peça em volta do prédio que o motor deu: `span` = a planta em células, `corner` o canto dela. Devolve os vidros.
static func raise(root: Node3D, form: Dictionary, corner: Vector2i, span: Vector2i, high: float, door: Vector3, out: Vector3, glass: Material) -> Array:
	if not door.is_finite():
		door = Vector3(corner.x + span.x / 2.0, 0, corner.y + span.y)
		out = Vector3(0, 0, 1)
	var kit := Kit.new()
	kit.base = Transform3D(Basis(Vector3.UP, atan2(out.x, out.z)), Vector3(corner.x + span.x / 2.0, 0, corner.y + span.y / 2.0))
	kit.wide = float(span.x if out.x == 0.0 else span.y)
	kit.deep = float(span.y if out.x == 0.0 else span.x)
	kit.high = high
	kit.door = (kit.base.affine_inverse() * door).x
	if form.country.roof == "": # o silo e a torre d'água não são casa: a caixa do motor some
		for node in root.get_children():
			if node is MeshInstance3D:
				root.remove_child(node)
				node.free()
	_draw(kit, form.country)
	return kit.build(root, glass)


static func _draw(kit: Kit, it: Dictionary) -> void:
	if it.kind in Marks.KINDS:
		Marks.draw(kit, it)
	elif it.kind in Farm.KINDS:
		Farm.draw(kit, it)
	else:
		Town.draw(kit, it)


## A peça inteira, solta, para o filme: a casa da fazenda, o celeiro, o silo, o trator... O meio da planta fica na origem.
const MODELS := {"farmhouse": Vector3(12, 4.0, 9), "barn": Vector3(10, 2.9, 12), "silo": Vector3(5, 6, 5), "windmill": Vector3(3, 6, 3), "tractor": Vector3.ONE, "pickup": Vector3.ONE, "fence": Vector3(12, 1, 1),
	"church": Vector3(8, 4, 13), "water": Vector3(5, 6, 5), "store": Vector3(8, 4, 8), "cottage": Vector3(7, 2, 6), "corn": Vector3.ONE}


static var _models := {}


## A mesma peça numa malha só (a cor vai no vértice; os vidros são a segunda superfície), guardada: o filme a repete quantas vezes quiser.
static func mesh_of(kind: String) -> ArrayMesh:
	if not _models.has(kind):
		var root := model(kind, StandardMaterial3D.new())
		var parts := Merge.collapse(root)
		root.free()
		var mesh := ArrayMesh.new()
		for group: String in parts:
			var arrays := []
			arrays.resize(Mesh.ARRAY_MAX)
			arrays[Mesh.ARRAY_VERTEX] = parts[group].v
			arrays[Mesh.ARRAY_NORMAL] = parts[group].n
			arrays[Mesh.ARRAY_COLOR] = parts[group].c
			mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
			var pane := StandardMaterial3D.new()
			pane.albedo_color = Color("34454f")
			pane.roughness = 0.15
			pane.emission_enabled = true
			pane.emission = Color("ffcf85")
			pane.emission_energy_multiplier = 0.0
			mesh.surface_set_material(mesh.get_surface_count() - 1, pane if group == Merge.WINDOWS else Merge.body_material())
		_models[kind] = mesh
	return _models[kind]


static func model(kind: String, glass: Material, name := "") -> Node3D:
	var root := Node3D.new()
	var kit := Kit.new()
	var size: Vector3 = MODELS[kind]
	kit.wide = size.x
	kit.high = size.y
	kit.deep = size.z
	var it := {"kind": kind, "wall": Color.WHITE, "tiles": Color("5a4a42"), "name": name, "matter": Detail.PLANKS, "id": 3}
	match kind:
		"farmhouse":
			it.wall = FARMHOUSE
		"barn":
			it.wall = Color("8e2f26")
			it.tiles = Color("4a4d50")
		"church":
			it.wall = Color("eeeade")
		"cottage", "store":
			it.wall = WALLS[1]
	if kind in ["farmhouse", "barn", "church", "store", "cottage"]: # a caixa que no jogo é a do motor
		kit.box(Vector3(size.x, size.y, size.z), Vector3(0, size.y / 2.0, 0), it.wall, it.matter)
		if kind == "barn":
			Farm.gambrel(kit, it)
		elif kind != "store":
			var turn := 0.0 if size.x >= size.z else PI / 2.0
			kit.plot(Vector3(0, size.y, 0), turn)
			kit.roof(maxf(size.x, size.z), minf(size.x, size.z), minf(size.x, size.z) * 0.5, Vector3.ZERO, it.tiles, it.wall)
	_draw(kit, it)
	kit.build(root, glass)
	return root
