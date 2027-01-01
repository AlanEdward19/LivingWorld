extends Node3D
## Cenário decorativo do mundo: árvores e pedras (a água é do `render/water_renderer.gd`, #451). Determinístico por célula (mesma
## célula, mesma árvore). A altura da árvore é do motor (#214: espécie e idade em metros, `scale.trees` de `GET /world/info`).

const Leaf := preload("res://Scenes/render/leaf_material.gd")
const Bark := preload("res://Scenes/render/bark_material.gd")
const Shapes := preload("res://Scenes/render/tree_shapes.gd")
const NearTrees := preload("res://Scenes/render/near_trees.gd")
const Solid := preload("res://Scenes/render/solid_material.gd")
const Grid := preload("res://Scenes/grid.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const Palette := preload("res://Scenes/render/palette.gd")
const TREE_CHANCE := 0.16 ## #241: o motor (PlayerNature.TreeAt) usa o mesmo sorteio e o mesmo cell_hash: a oferta de cortar madeira só existe onde se desenha árvore
const ROCK_CHANCE := 0.2
const TREE_JITTER := 0.6 ## deslocamento do tronco na célula (±0,3)
const TRUNK_RADIUS := 0.07 ## a malha do tronco (unidades); a árvore a escala até os metros do motor (#214)
const TRUNK_HEIGHT := 0.5
const ROOT_SPREAD := 2.2 ## quanto a raiz do tronco de perto (`tree_shapes.gd`) abre além do raio dele
const ROCK_RADIUS := 0.16
const CROWN_RADIUS := 0.34 ## a malha da copa (cone)
const CROWN_HEIGHT := 0.9
const BROADLEAF_SPREAD := 0.3 ## raio da copa da folhosa pela altura (copa de ~0,6 da altura de largura)
const CONIFER_SPREAD := 0.18 ## raio da copa da conífera pela altura (cone estreito)
const STUMP_METERS := 0.5 ## #243/#214: o toco fica a meio metro do chão, qualquer que seja a árvore

var _sunk := PackedFloat32Array() ## #1427: quanto cada árvore desceu na encosta (unidades)
var _crown_colors: Array = [] ## cor de verão de cada copa (a estação recolore a partir dela)
var _crown_transforms: Array = [] ## AD-189: a copa cheia de cada árvore (a folhagem do motor encolhe a partir dela)
var _evergreen: PackedByteArray = PackedByteArray() ## #639: 1 na conífera (a espécie do motor): a agulha fica no inverno, a folhagem não a encolhe
var crown_scale := 1.0 ## testável: tamanho da copa agora (folhagem do motor)
var _leaves := 1.0 ## #871: quanto de folha a folhosa tem agora (a folhagem do motor); abaixo de `Season.THIN` os galhos aparecem
var _bare: PackedInt32Array = PackedInt32Array() ## #871: árvore -> instância dela em "Branches" (-1 na conífera); vazio até a primeira copa rala
const BOUGHS := 9 ## #871: galhos do esqueleto da folhosa (cada um com um ramo): pirâmides de três lados, menos triângulos que o cone de folhas
const TRUNK_LIFT := 0.25 ## o tronco é desenhado com o pé no chão: a malha sobe meia altura
const STUMP_HEIGHT := 0.22 ## #243: o toco é este tanto da altura do tronco
const CUT_CROWN_MIN := 0.4 ## #243: copa da árvore quase toda cortada (a fração do que resta a leva até 1)
var _trunk_raw: Array = [] ## #243: o tronco de cada árvore sem a elevação (para encolher até o toco)
var _tree_index: Dictionary = {} ## célula -> índice da árvore nas malhas (as que o cliente desenha pela regra do motor)
var _crown_factor: PackedFloat32Array = PackedFloat32Array() ## #243: quanto da copa resta (1 inteira, 0 sem copa), do estado do motor
var _stage_of: Dictionary = {} ## índice -> "cut" | "stump" aplicados agora
var clear_zones: Array = [] ## #258: onde o motor diz que não há árvore (quintal limpo, rua e calçada): [{x, y, w, h}]
var _hidden: Dictionary = {} ## índice da árvore -> true: a árvore que a regra do cliente poria mas o motor não aceita (em zona limpa)
var _cut: Dictionary = {} ## #448: índice -> true: a árvore recortada da vista (só desenho; o motor não sabe dela)
var _foot: PackedVector2Array = PackedVector2Array() ## #448: o pé de cada árvore (x, z), para o recorte da vista
var _top: PackedFloat32Array = PackedFloat32Array() ## #448: a altura da ponta da copa de cada árvore (unidades)
var _base: PackedFloat32Array = PackedFloat32Array() ## #448: a altura onde a copa começa (o tronco fino abaixo não tapa nada)
var _spread: PackedFloat32Array = PackedFloat32Array() ## #448: o raio da copa de cada árvore (unidades)
var _chunks: Dictionary = {} ## #448: pedaço de CHUNK×CHUNK células -> índices das árvores nele (o recorte só olha os pedaços perto)
var _tallest := 0.0
var _stone_cells: Array[Vector2i] = [] ## #1369: a célula de cada pedra, na ordem da malha
var _stones: Dictionary = {} ## #1188: célula -> a planta da pedra dela (x/z do mundo)
const CHUNK := 8
const CUT_TRUNK_METERS := 1.0 ## #448: a árvore recortada fica com um metro de tronco (como a parede recortada da casa): o lugar dela segue à vista
var trees_state: Array = [] ## #243: o que o motor diz das árvores tocadas ({x, y, left, capacity, stage}), reaplicado quando o terreno se refaz


static func cell_hash(cell: Vector2i, salt: int = 0) -> float:
	var h: int = (cell.x * 73856093) ^ (cell.y * 19349663) ^ (salt * 83492791)
	h = (h ^ (h >> 13)) * 1274126177
	return float(abs(h) % 10000) / 10000.0


## #214 (AD-343): a espécie da árvore pelo sorteio `pick` (sal 7 da célula), pelos pesos da tabela do motor (`scale.trees.species`, em
## ordem): a mesma conta de `TreeGrowthRules.SpeciesFor`. Vazio sem tabela (servidor antigo).
static func tree_species(pick: float) -> Dictionary:
	var species: Array = Grid.trees.get("species", []) if Grid.trees.get("species") is Array else []
	if species.is_empty():
		return {}
	var total := 0
	for s in species:
		total += maxi(0, int(s.get("weight", 0)))
	var at := pick * total
	var sum := 0.0
	for s in species:
		sum += maxi(0, int(s.get("weight", 0)))
		if at < sum:
			return s
	return species[species.size() - 1]


## #214 (AD-343): a altura em metros da árvore da célula pela espécie e pela idade, a mesma conta de `PlayerNature.HeightMeters` (porte = sal 3,
## o mesmo sorteio da madeira). -1 sem a tabela do motor. Travada por teste de paridade com o motor.
static func tree_height_meters(cell: Vector2i) -> float:
	var s := tree_species(cell_hash(cell, 7))
	if s.is_empty():
		return -1.0
	var size := cell_hash(cell, 3)
	var young := float(Grid.trees.get("youngShare", 0.2))
	var old := float(Grid.trees.get("oldYears", 150))
	var adult := float(s.get("adultYears", 1))
	var lo := float(s.get("adultMinMeters", 1))
	var hi := float(s.get("adultMaxMeters", lo))
	var age := adult * size / young if size < young else adult + (old - adult) * (size - young) / (1.0 - young)
	if age < adult:
		return lo * maxf(0.1, age / adult)
	return lo + (hi - lo) * minf(1.0, (age - adult) / maxf(1.0, old - adult))


## O tronco e a copa da árvore da célula, com o pé em `foot`. Com a tabela do motor, em metros: tronco pela fração sem galho da espécie,
## copa do resto (cone estreito na conífera, larga na folhosa), grossura pela altura. Sem tabela, o desenho de antes (pelo porte).
static func tree_transforms(cell: Vector2i, foot: Vector3) -> Array:
	var meters := tree_height_meters(cell)
	if meters <= 0.0:
		var scale := 0.8 + cell_hash(cell, 3) * 0.7
		return [Transform3D(Basis().scaled(Vector3(1, scale, 1)), foot), Transform3D(Basis().scaled(Vector3.ONE * scale), foot + Vector3(0, 0.55 * scale, 0))]
	var s := tree_species(cell_hash(cell, 7))
	var trunk_m := meters * clampf(float(s.get("trunkFraction", 0.5)), 0.1, 0.9)
	var crown_m := meters - trunk_m
	var conifer := bool(s.get("conifer", false))
	var trunk_units := Grid.units(trunk_m)
	var crown_units := Grid.units(crown_m * 1.1) # a copa abraça o alto do tronco
	var girth := Grid.units(clampf(meters / 40.0, 0.08, 0.6)) / TRUNK_RADIUS # raio do tronco: ~0,5 m de diâmetro numa árvore de 20 m
	# #639 (AD-411): a largura da copa é a do motor (`scale.trees`: broadleafSpread, coniferSpread), a mesma que tira a árvore cuja copa entra num prédio
	var spread_of := float(Grid.trees.get("coniferSpread", CONIFER_SPREAD)) if conifer else float(Grid.trees.get("broadleafSpread", BROADLEAF_SPREAD))
	var spread := Grid.units(meters * spread_of) / CROWN_RADIUS
	var trunk := Transform3D(Basis().scaled(Vector3(girth, trunk_units / TRUNK_HEIGHT, girth)), foot)
	var crown := Transform3D(Basis().scaled(Vector3(spread, crown_units / CROWN_HEIGHT, spread)),
		foot + Vector3(0, trunk_units - Grid.units(crown_m * 0.1) + crown_units * 0.5, 0))
	return [trunk, crown]


## O pé da árvore ou da pedra: o lugar sorteado na célula, na altura do chão dali (#308: a encosta).
static func _foot_of(cell: Vector2i, jitter: Vector3) -> Vector3:
	var at := Grid.flat(cell) + jitter
	return Grid.on_ground(at) if Grid.hilly() else at


## #1427: quanto a árvore desce na encosta para a raiz não ficar no ar: até o chão mais baixo em volta da base.
static func _sink(trunk: Transform3D) -> float:
	var wide := TRUNK_RADIUS * trunk.basis.x.length() * ROOT_SPREAD
	var low := trunk.origin.y
	for k in 8:
		low = minf(low, Grid.lift_at(trunk.origin.x + cos(TAU * k / 8.0) * wide, trunk.origin.z + sin(TAU * k / 8.0) * wide))
	return trunk.origin.y - low


## `terrain`: Vector2i -> id; `rivers`: Vector2i -> true; `cities`: Array[Rect2i] (sem árvores dentro).
## `treeless` (#308): por célula do mapa de `width`, 1 onde o motor diz que a encosta não sustenta árvore; vazio no mundo plano.
func build(terrain: Dictionary, rivers: Dictionary, cities: Array, treeless := PackedByteArray(), width := 0) -> void:
	for child in get_children():
		child.free()
	var trunks: Array = []
	var crowns: Array = []
	var barks: Array = []
	near = null # saiu com os outros filhos
	_tree_index = {}
	_sunk = PackedFloat32Array()
	_evergreen = PackedByteArray()
	_stage_of = {}
	_hidden = {}
	_cut = {}
	_chunks = {}
	_bare = PackedInt32Array()
	_stones = {}
	_stone_cells = []
	var rocks: Array = []
	for cell in terrain:
		if rivers.has(cell):
			continue # a água é do `water_renderer.gd` (#451)
		var roll := cell_hash(cell)
		if roll >= TREE_CHANCE and roll >= ROCK_CHANCE:
			continue # nada nasce aqui: nem pergunta pelas cidades
		var inside_city := false
		for rect in cities:
			if (rect as Rect2i).grow(1).has_point(cell):
				inside_city = true
				break
		if inside_city:
			continue
		var jitter := Vector3((cell_hash(cell, 1) - 0.5) * TREE_JITTER, 0, (cell_hash(cell, 2) - 0.5) * TREE_JITTER)
		if roll < TREE_CHANCE:
			if width > 0 and treeless[cell.y * width + cell.x] == 1:
				continue
			_tree_index[cell] = trunks.size()
			_chunks.get_or_add(Vector2i(floori(cell.x / float(CHUNK)), floori(cell.y / float(CHUNK))), []).append(trunks.size())
			var conifer := bool(tree_species(cell_hash(cell, 7)).get("conifer", false))
			var color := leaf_color(cell, conifer)
			var made := tree_transforms(cell, _foot_of(cell, jitter))
			var sunk := _sink(made[0]) if Grid.hilly() else 0.0
			made[0].origin.y -= sunk
			made[1].origin.y -= sunk
			_sunk.append(sunk)
			_evergreen.append(1 if conifer else 0)
			barks.append(Bark.tone(conifer, species_place(cell_hash(cell, 7)), cell_hash(cell, 8)))
			trunks.append(made[0])
			crowns.append([made[1], color])
		elif roll < ROCK_CHANCE:
			rocks.append(Transform3D(Basis().scaled(Vector3.ONE * (0.6 + cell_hash(cell, 6))), _foot_of(cell, jitter) + Vector3(0, 0.04, 0)))
			_stones[cell] = _plan(rocks[-1], ROCK_RADIUS)
			_stone_cells.append(cell)
	_trunk_raw = trunks.duplicate()
	_crown_factor = PackedFloat32Array()
	_crown_factor.resize(trunks.size())
	_crown_factor.fill(1.0)
	_foot = PackedVector2Array()
	_top = PackedFloat32Array()
	_base = PackedFloat32Array()
	_spread = PackedFloat32Array()
	_tallest = 0.0
	for c in crowns:
		var xf: Transform3D = c[0]
		_foot.append(Vector2(xf.origin.x, xf.origin.z))
		_top.append(xf.origin.y + CROWN_HEIGHT * 0.5 * xf.basis.y.length())
		_base.append(maxf(xf.origin.y - CROWN_HEIGHT * 0.5 * xf.basis.y.length(), Grid.lift_at(xf.origin.x, xf.origin.z)))
		_spread.append(CROWN_RADIUS * xf.basis.x.length())
		_tallest = maxf(_tallest, _top[_top.size() - 1])
	_multi("Trunks", _cylinder(TRUNK_RADIUS, TRUNK_HEIGHT), Palette.TRUNK, trunks.map(func(t): return t), barks, TRUNK_LIFT)
	_bark_colors = barks
	_crown_colors = crowns.map(func(c): return c[1])
	_crown_transforms = crowns.map(func(c): return c[0])
	_leaf_colors = _crown_colors.duplicate()
	_multi("Crowns", Shapes.far(), Color.WHITE, crowns.map(func(c): return c[0]), _crown_colors, 0.0)
	var drawn := get_node_or_null("Crowns") as MultiMeshInstance3D
	for i in _evergreen.size() if drawn != null else 0:
		drawn.multimesh.set_instance_custom_data(i, Color(0.0 if is_evergreen(i) else 1.0, 0, 0))
	_told = false
	crown_scale = 1.0 # a malha nova nasce cheia
	_leaves = 1.0
	_multi("Rocks", _rock(), Palette.ROCK, rocks, [], 0.0)
	apply_clear(clear_zones) # #258: e a que o motor não aceita (zona limpa) segue escondida
	apply_trees(trees_state) # #243: o terreno refeito volta a mostrar as árvores cortadas


## Copas pela folhagem do motor (AD-189: cor do outono pelo quanto virou, copa rala e nua pela fração; neve; seca amarelada).
func apply_season(climate: Dictionary) -> void:
	var node := get_node_or_null("Crowns") as MultiMeshInstance3D
	if node == null:
		return
	var scale := Season.crown_scale(climate)
	var leaves := Season.leaf_fraction(climate)
	var resize := not is_equal_approx(scale, crown_scale) or not is_equal_approx(leaves, _leaves)
	crown_scale = scale
	_leaves = leaves
	_show_branches(Season.branch(climate))
	for i in _crown_colors.size():
		_leaf_colors[i] = crown_color(i, climate)
		node.multimesh.set_instance_color(i, _leaf_colors[i])
		if resize and i < _crown_transforms.size():
			_place_crown(node.multimesh, i)
	_touched()


func crown_color(i: int, climate: Dictionary) -> Color:
	return Season.crown(_crown_colors[i], climate, fmod(float(i) * 0.618, 1.0), is_evergreen(i))


func is_evergreen(i: int) -> bool:
	return i < _evergreen.size() and _evergreen[i] == 1


## #871: os galhos das folhosas: UMA malha instanciada para todas, que só existe da primeira copa rala em diante e só se desenha enquanto a
## copa está rala ou nua (no verão, custo zero). Cada árvore gira a dela, para o bosque não repetir a mesma silhueta.
func _show_branches(color: Color) -> void:
	var node := get_node_or_null("Branches") as MultiMeshInstance3D
	var on := _leaves < Season.THIN
	if node == null and on:
		_bare.resize(_crown_transforms.size())
		var transforms: Array = []
		for i in _crown_transforms.size():
			_bare[i] = -1 if is_evergreen(i) else transforms.size()
			if not is_evergreen(i):
				transforms.append(branches_at(i))
		_multi("Branches", _skeleton(CROWN_RADIUS, CROWN_HEIGHT), color, transforms, [], 0.0)
		node = get_node_or_null("Branches") as MultiMeshInstance3D
	if node == null:
		return
	node.visible = on
	(node.material_override as ShaderMaterial).set_shader_parameter("tint", color)


## Os galhos da árvore `i`: no lugar e no volume da copa cheia, vezes o que resta da árvore cortada; some no toco, na recortada e na escondida.
func branches_at(i: int) -> Transform3D:
	var full: Transform3D = _crown_transforms[i]
	var turned := Transform3D(full.basis * Basis(Vector3.UP, float(i) * 2.4), full.origin)
	return crown_at(turned, 0.0 if _cut.has(i) else _crown_factor[i])


## A copa `i` pelo tamanho da folhagem do motor e pelo que resta da árvore cortada (#243). #639: a conífera não perde a agulha no inverno.
func _place_crown(multi: MultiMesh, i: int) -> void:
	multi.set_instance_transform(i, crown_at(_crown_transforms[i], crown_shown(i)))
	_touched()
	if i < _bare.size() and _bare[i] >= 0:
		(get_node("Branches") as MultiMeshInstance3D).multimesh.set_instance_transform(_bare[i], branches_at(i))


## #639: quanto da copa cheia da árvore `i` aparece agora: a folhagem do motor (só na folhosa: a conífera é sempre-verde) vezes o que resta
## da árvore cortada; 0 na recortada da vista (#448) e na que o motor não aceita.
func crown_shown(i: int) -> float:
	if _cut.has(i):
		return 0.0
	var leaves := 1.0 if is_evergreen(i) else 0.0 if _leaves <= Season.LEAFLESS else crown_scale # #871: nua, não há copa: só os galhos
	return leaves * (_crown_factor[i] if i < _crown_factor.size() else 1.0)


## #639: a copa encolhida pousa no alto do tronco: a escala é a partir da base da copa (antes era do centro, e a copa menor do inverno ou da
## árvore cortada ficava solta no ar, acima do tronco). A base da copa cheia não sai do lugar; só a largura e a altura encolhem.
static func crown_at(full: Transform3D, shown: float) -> Transform3D:
	var s := maxf(shown, 0.0001)
	var half := CROWN_HEIGHT * 0.5 * full.basis.y.length()
	var base := full.origin.y - half
	return Transform3D(full.basis.scaled(Vector3.ONE * s), Vector3(full.origin.x, base + half * s, full.origin.z))


## #1188: a planta dos troncos (o toco também) e das pedras em volta da célula, para nada pousar dentro deles. Só olha as nove células.
func solid_near(cell: Vector2i) -> Array[Rect2]:
	var out: Array[Rect2] = []
	for dy in [-1, 0, 1]:
		for dx in [-1, 0, 1]:
			var at := cell + Vector2i(dx, dy)
			var i: int = _tree_index.get(at, -1)
			if i >= 0 and not _hidden.has(i):
				out.append(_plan(_trunk_raw[i], TRUNK_RADIUS))
			elif _stones.has(at):
				out.append(_stones[at])
	return out


static func _plan(at: Transform3D, radius: float) -> Rect2:
	var half := Vector2.ONE * radius * at.basis.x.length()
	return Rect2(Vector2(at.origin.x, at.origin.z) - half, half * 2.0)


## #243: o estado das árvores tocadas, como o motor o diz (`GET /world/trees`: x, y, left, capacity, stage). A árvore inteira segue a regra
## do cliente (nada a desenhar); a cortada ganha copa menor, na proporção do que resta; o toco perde a copa e o tronco encolhe. O que
## deixou de estar na lista (cresceu de volta) volta inteiro. Só mexe nas instâncias que mudaram: custo por quadro zero.
func apply_trees(list: Array) -> void:
	trees_state = list
	var crowns := get_node_or_null("Crowns") as MultiMeshInstance3D
	var trunks := get_node_or_null("Trunks") as MultiMeshInstance3D
	var wanted: Dictionary = {}
	for tree in list:
		if not tree is Dictionary:
			continue
		var cell := Vector2i(int(tree.get("x", 0)), int(tree.get("y", 0)))
		if not _tree_index.has(cell) or _hidden.has(int(_tree_index[cell])):
			continue # a regra do cliente não põe árvore aqui (ou o motor a tirou): nada a mudar
		wanted[int(_tree_index[cell])] = tree
	for i in _stage_of.keys():
		if not wanted.has(i):
			_restore_tree(i, crowns, trunks)
	for i in wanted:
		var tree: Dictionary = wanted[i]
		var stage := String(tree.get("stage", "whole"))
		var capacity := maxf(float(tree.get("capacity", 1)), 1.0)
		var factor := 1.0
		if stage == "stump":
			factor = 0.0
		elif stage == "cut":
			factor = lerpf(CUT_CROWN_MIN, 1.0, clampf(float(tree.get("left", capacity)) / capacity, 0.0, 1.0))
		if _crown_factor[i] == factor and String(_stage_of.get(i, "")) == stage:
			continue
		if _told and factor < _crown_factor[i]:
			chopped.emit(Vector3(_foot[i].x, _base[i], _foot[i].y), _spread[i], stage == "stump")
		_crown_factor[i] = factor
		_stage_of[i] = stage
		if crowns != null:
			_place_crown(crowns.multimesh, i)
		if trunks != null:
			_place_trunk(trunks.multimesh, i, stage == "stump")
	_told = true


signal chopped(at: Vector3, spread: float, felled: bool) ## #1320: o motor cortou uma árvore à vista (lascas e folhas que caem)
var _told := false ## o primeiro estado é o mundo como estava: nada salta dele


## #258: as zonas sem árvore que o motor diz (`GET /world/trees`: `clear`). A árvore que a regra do cliente poria dentro de uma zona some (copa e tronco); a que
## deixou de estar numa zona volta. Sem zonas, nada a fazer: o mundo de antes não paga nada.
func apply_clear(zones: Array) -> void:
	clear_zones = zones
	var crowns := get_node_or_null("Crowns") as MultiMeshInstance3D
	var trunks := get_node_or_null("Trunks") as MultiMeshInstance3D
	var want: Dictionary = {}
	if not zones.is_empty():
		var rects := _zones_by_block(zones) # #639: a zona de uma célula só (a árvore cuja copa entra num prédio) vai direto ao índice, sem varrer a lista
		for zone in zones:
			if zone is Dictionary and int(zone.get("w", 0)) == 1 and int(zone.get("h", 0)) == 1:
				var one := Vector2i(int(zone.get("x", 0)), int(zone.get("y", 0)))
				if _tree_index.has(one):
					want[int(_tree_index[one])] = true
		for cell: Vector2i in _tree_index:
			if _in_zone(rects, cell):
				want[int(_tree_index[cell])] = true
	_clear_stones(zones)
	for i in _hidden.keys():
		if not want.has(i):
			_hidden.erase(i)
			_restore_tree(i, crowns, trunks)
	for i in want:
		if _hidden.has(i):
			continue
		_hidden[i] = true
		_crown_factor[i] = 0.0
		if crowns != null:
			_place_crown(crowns.multimesh, i)
		if trunks != null:
			_place_trunk(trunks.multimesh, i, false)


const ZONE_BLOCK := 5 ## lado do quadrado do índice de zonas, em potência de 2 (32 células)
static var zone_checks := 0 ## #1505: quantas vezes uma célula foi conferida contra uma zona (o teste limita a conta, não o relógio)


## #1505: as zonas maiores que `skip` células, por quadrado do mapa. Num mapa de várias cidades são milhares de zonas e de árvores: conferir todas contra todas congelava o jogo por minutos.
static func _zones_by_block(zones: Array, skip := 1) -> Dictionary:
	var out := {}
	for zone in zones:
		if not zone is Dictionary:
			continue
		var rect := Rect2i(int(zone.get("x", 0)), int(zone.get("y", 0)), int(zone.get("w", 0)), int(zone.get("h", 0)))
		if rect.size.x <= 0 or rect.size.y <= 0 or rect.size.x * rect.size.y <= skip:
			continue
		for x in range(rect.position.x >> ZONE_BLOCK, ((rect.end.x - 1) >> ZONE_BLOCK) + 1):
			for y in range(rect.position.y >> ZONE_BLOCK, ((rect.end.y - 1) >> ZONE_BLOCK) + 1):
				out.get_or_add(Vector2i(x, y), []).append(rect)
	return out


static func _in_zone(by_block: Dictionary, cell: Vector2i) -> bool:
	for rect: Rect2i in by_block.get(Vector2i(cell.x >> ZONE_BLOCK, cell.y >> ZONE_BLOCK), []):
		zone_checks += 1
		if rect.has_point(cell):
			return true
	return false


## #1369: nem pedra no meio da rua, do quintal ou da estrada: a da zona limpa some (e não volta: o chão continua limpo até o terreno ser refeito).
func _clear_stones(zones: Array) -> void:
	var rocks := get_node_or_null("Rocks") as MultiMeshInstance3D
	if rocks == null or _stones.is_empty() or zones.is_empty():
		return
	var rects := _zones_by_block(zones, 0)
	for i in _stone_cells.size():
		if _in_zone(rects, _stone_cells[i]) and _stones.erase(_stone_cells[i]):
			rocks.multimesh.set_instance_transform(i, Transform3D(Basis.from_scale(Vector3.ONE * 0.0001), Vector3(0, -5, 0)))


## Quantas árvores da regra do cliente o motor deixou de aceitar (zona limpa) (testável).
func hidden_count() -> int:
	return _hidden.size()


func _restore_tree(i: int, crowns: MultiMeshInstance3D, trunks: MultiMeshInstance3D) -> void:
	_crown_factor[i] = 1.0
	_stage_of.erase(i)
	if crowns != null:
		_place_crown(crowns.multimesh, i)
	if trunks != null:
		_place_trunk(trunks.multimesh, i, false)


func _place_trunk(multi: MultiMesh, i: int, stump: bool) -> void:
	multi.set_instance_transform(i, trunk_at(i, stump))
	multi.set_instance_custom_data(i, Color(0.0 if trunk_whole(i) else 1.0, 0, 0)) # o toco e o recortado não têm versão de perto
	_touched()


## Onde e de que tamanho o tronco `i` se desenha agora.
func trunk_at(i: int, stump: bool) -> Transform3D:
	var xf: Transform3D = _trunk_raw[i]
	if _hidden.has(i):
		xf.basis = xf.basis.scaled(Vector3.ONE * 0.0001) # #258: o motor não aceita árvore aqui
	elif stump or _cut.has(i):
		var tall := TRUNK_HEIGHT * xf.basis.y.y # a altura do tronco agora, em unidades
		var shown := minf(STUMP_HEIGHT, Grid.units(STUMP_METERS) / maxf(tall, 0.001)) if stump \
			else minf(1.0, Grid.units(CUT_TRUNK_METERS) / maxf(tall, 0.001)) # #448: recortada da vista: um metro de tronco
		shown = minf(1.0, shown + _sunk[i] / maxf(tall, 0.001)) # #1427: na encosta, o que está enterrado não conta na altura do toco
		xf.basis = xf.basis.scaled(Vector3(1.0, shown, 1.0))
	xf.origin.y += TRUNK_LIFT * xf.basis.y.y
	return xf


## #1320: a árvore está inteira (nem toco, nem cortada, nem recortada da vista, nem escondida): só essa ganha tronco de perto.
func trunk_whole(i: int) -> bool:
	return not _hidden.has(i) and not _cut.has(i) and _crown_factor[i] >= 1.0


## #1320: as árvores perto da vista (`near_trees.gd`), que nascem na primeira vez que a vista pousa ao ar livre.
var near: NearTrees
var shade_material: ShaderMaterial
var _shade_old := false
var _bark_colors: Array = []
var _leaf_colors: Array = [] ## a cor de agora de cada copa


func look_from(at: Vector3, zoom: float) -> void:
	if near == null:
		if _foot.is_empty():
			return
		near = NearTrees.new()
		near.scenery = self
		add_child(near)
		_shade()
	near.step(at, zoom)
	if _shade_old:
		_copy_shade()


## A sombra das copas quando há árvore de perto: as mesmas árvores, com a malha de poucos lados, só na passada da sombra.
func _shade() -> void:
	var crowns := get_node("Crowns") as MultiMeshInstance3D
	crowns.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var shade := MultiMeshInstance3D.new()
	shade.name = "CrownShade"
	var from := crowns.multimesh
	var multi := MultiMesh.new()
	multi.transform_format = from.transform_format
	multi.use_colors = from.use_colors
	multi.use_custom_data = from.use_custom_data
	multi.mesh = Shapes.shade()
	multi.instance_count = from.instance_count
	shade.multimesh = multi
	shade.material_override = Leaf.shade(0.86)
	shade.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_SHADOWS_ONLY
	shade_material = shade.material_override
	add_child(shade)
	_shade_old = true


## As árvores da sombra são uma cópia inteira da lista das copas, refeita quando alguma mudou.
func _copy_shade() -> void:
	_shade_old = false
	var from := (get_node("Crowns") as MultiMeshInstance3D).multimesh.buffer
	if not from.is_empty(): # sem placa (testes) não há lista a copiar
		(get_node("CrownShade") as MultiMeshInstance3D).multimesh.buffer = from


## O tronco da mata só faz a própria sombra quando a copa não a leva junto: sem árvore de perto (vista alta) ou com as copas ralas.
func shade_trunks() -> void:
	(get_node("Trunks") as MultiMeshInstance3D).cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF if near.reach > 0.0 and _leaves >= Season.THIN \
		else GeometryInstance3D.SHADOW_CASTING_SETTING_ON


func trunk_mesh() -> Mesh:
	return (get_node("Trunks") as MultiMeshInstance3D).multimesh.mesh


## O corte que o motor já fez na árvore `i`: "", "cut" ou "stump".
func cut_of(i: int) -> String:
	return String(_stage_of.get(i, ""))


func _touched() -> void:
	_shade_old = true
	if near != null:
		near.dirty = true


## Há árvore em pé na célula?
func has_tree(cell: Vector2i) -> bool:
	return _tree_index.has(cell) and not _hidden.has(int(_tree_index[cell]))


func shown_color(i: int) -> Color:
	return _leaf_colors[i]


func trunk_color(i: int) -> Color:
	return _bark_colors[i]


func far_materials() -> Array:
	return ["Crowns", "Trunks"].map(func(n: String) -> Material: return (get_node(n) as MultiMeshInstance3D).material_override)


## #1320: as árvores a até `reach` de `center`: [[distância, índice]], da mais perto para a mais longe.
func trees_near(center: Vector3, reach: float) -> Array:
	var at := Vector2(center.x, center.z)
	var size := CHUNK * Grid.CELL
	var found: Array = []
	for cx in range(floori((at.x - reach) / size), floori((at.x + reach) / size) + 1):
		for cy in range(floori((at.y - reach) / size), floori((at.y + reach) / size) + 1):
			for i in _chunks.get(Vector2i(cx, cy), []):
				var far := at.distance_to(_foot[i])
				if far < reach:
					found.append([far, i])
	found.sort()
	return found


## A posição da espécie na tabela do motor (0..1): varia o tom sem saber o nome dela.
static func species_place(pick: float) -> float:
	var list: Array = Grid.trees.get("species", []) if Grid.trees.get("species") is Array else []
	return float(list.find(tree_species(pick))) / maxi(list.size() - 1, 1) if not list.is_empty() else pick


## O verde da copa: azulado e fundo na conífera; na folhosa vai do oliva ao verde vivo, pela espécie e pela árvore.
static func leaf_color(cell: Vector2i, conifer: bool) -> Color:
	var a := cell_hash(cell, 4)
	var b := cell_hash(cell, 5)
	if conifer:
		return Color.from_hsv(0.34 + a * 0.07, 0.46 + b * 0.1, 0.40 + b * 0.16)
	return Color.from_hsv(0.235 + species_place(cell_hash(cell, 7)) * 0.045 + a * 0.045, 0.56 + a * 0.1, 0.44 + b * 0.18)


## #448: o recorte da vista isométrica. Do alto e de lado, a árvore de 20 m tapa o chão até H/tg(elevação) atrás dela (no povoado de
## 3×3 numa floresta, a vista inteira virava copa). A árvore cuja sombra de vista (o segmento de onde a base e a ponta da copa caem no
## chão, com a largura da copa; o tronco fino não tapa nada) cobre o disco `radius` em volta de `center` (x, z) perde a copa e fica com um metro de tronco, como a parede recortada
## da casa. `toward`: a direção (x, z) do foco para a câmera; `rise`: tg(elevação). `radius` <= 0 devolve todas. Só desenho: o motor não
## sabe do recorte. Só as instâncias que mudaram são tocadas; só os pedaços perto do foco são olhados.
func cut_view(center: Vector2, radius: float, toward: Vector2, rise: float) -> void:
	var want: Dictionary = {}
	if radius > 0.0 and rise > 0.0 and not _foot.is_empty():
		var reach := _tallest / rise + CROWN_RADIUS * 4.0 + radius
		var lo := Vector2i(floori((center.x - reach) / (CHUNK * Grid.CELL)), floori((center.y - reach) / (CHUNK * Grid.CELL)))
		var hi := Vector2i(floori((center.x + reach) / (CHUNK * Grid.CELL)), floori((center.y + reach) / (CHUNK * Grid.CELL)))
		for cx in range(lo.x, hi.x + 1):
			for cy in range(lo.y, hi.y + 1):
				for i in _chunks.get(Vector2i(cx, cy), []):
					if _hidden.has(i):
						continue
					var foot: Vector2 = _foot[i]
					var low := foot - toward * (_base[i] / rise) # onde a base e a ponta da copa caem no chão, visto da câmera
					var high := foot - toward * (_top[i] / rise)
					if Geometry2D.get_closest_point_to_segment(center, low, high).distance_to(center) <= radius + _spread[i]:
						want[i] = true
	var crowns := get_node_or_null("Crowns") as MultiMeshInstance3D
	var trunks := get_node_or_null("Trunks") as MultiMeshInstance3D
	var changed: Array = []
	for i in _cut.keys():
		if not want.has(i):
			_cut.erase(i)
			changed.append(i)
	for i in want:
		if not _cut.has(i):
			_cut[i] = true
			changed.append(i)
	for i in changed:
		if crowns != null:
			_place_crown(crowns.multimesh, i)
		if trunks != null:
			_place_trunk(trunks.multimesh, i, String(_stage_of.get(i, "")) == "stump")


## #1320: o alto das copas inteiras a até `reach` de `center`, da mais perto para a mais longe, no máximo `most` (o feixe de luz da mata).
func crowns_near(center: Vector3, reach: float, most: int) -> PackedVector3Array:
	var found := trees_near(center, reach).filter(func(pair: Array) -> bool: return not _hidden.has(pair[1]) and crown_shown(pair[1]) > 0.3)
	var out := PackedVector3Array()
	for pair in found.slice(0, most):
		out.append(Vector3(_foot[pair[1]].x, _top[pair[1]], _foot[pair[1]].y))
	return out


## Quantas árvores estão recortadas da vista agora (testável).
func cut_count() -> int:
	return _cut.size()


## A árvore da célula está recortada da vista (testável).
func is_cut(cell: Vector2i) -> bool:
	return _tree_index.has(cell) and _cut.has(int(_tree_index[cell]))


## O estágio desenhado da árvore da célula ("whole", "cut", "stump"), ou "" se o cliente não põe árvore ali (testável).
func stage_at(cell: Vector2i) -> String:
	if not _tree_index.has(cell):
		return ""
	if _hidden.has(int(_tree_index[cell])):
		return "cleared"
	return String(_stage_of.get(int(_tree_index[cell]), "whole"))


## O fator de copa da árvore da célula (1 inteira, 0 toco), ou -1 sem árvore (testável).
func crown_factor_at(cell: Vector2i) -> float:
	return float(_crown_factor[int(_tree_index[cell])]) if _tree_index.has(cell) else -1.0


## Quantas árvores o cliente desenha pela regra (testável).
func tree_count() -> int:
	return _tree_index.size()


func _cylinder(radius: float, height: float) -> Mesh:
	var mesh := CylinderMesh.new()
	mesh.top_radius = radius * 0.8
	mesh.bottom_radius = radius
	mesh.height = height
	mesh.radial_segments = 12 # #575: o tronco com o padrão do motor (64 lados, 4 anéis) eram 768 triângulos por árvore; assim são 36
	mesh.rings = 0
	mesh.cap_bottom = false # enterrado
	return mesh


## #871: o esqueleto da folhosa sem folha, no volume da copa: a guia (continuação do tronco) e `BOUGHS` galhos que sobem abrindo em leque, cada
## um com um ramo. Tudo pirâmide de três lados numa superfície só.
func _skeleton(radius: float, height: float) -> Mesh:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	var foot := -height * 0.5
	_spike(tool, Vector3(0, foot, 0), Vector3(0, height * 0.46, 0), radius * 0.075)
	for k in BOUGHS:
		var t := float(k) / (BOUGHS - 1)
		var out := Vector3.RIGHT.rotated(Vector3.UP, k * 2.4)
		var from := Vector3(0, foot + height * lerpf(0.05, 0.62, t), 0)
		var tip := out * radius * lerpf(0.95, 0.5, t) + Vector3(0, foot + height * lerpf(0.5, 0.95, t), 0)
		_spike(tool, from, tip, radius * lerpf(0.055, 0.035, t))
		var fork := from.lerp(tip, 0.45)
		_spike(tool, fork, fork + (tip - from).rotated(Vector3.UP, 0.9 if k % 2 == 0 else -0.9) * 0.5, radius * 0.03)
	return tool.commit()


## Um galho: pirâmide de três lados de `from` até a ponta `tip`, com a face para fora (sentido horário, o do Godot).
static func _spike(tool: SurfaceTool, from: Vector3, tip: Vector3, thick: float) -> void:
	var along := (tip - from).normalized()
	var side := along.cross(Vector3.FORWARD if absf(along.z) < 0.9 else Vector3.RIGHT).normalized() * thick
	for k in 3:
		var a := side.rotated(along, TAU * k / 3.0)
		var b := side.rotated(along, TAU * (k + 1) / 3.0)
		tool.set_normal((a + b).normalized())
		tool.add_vertex(from + b)
		tool.add_vertex(from + a)
		tool.add_vertex(tip)


func _rock() -> Mesh:
	var mesh := SphereMesh.new()
	mesh.radius = ROCK_RADIUS
	mesh.height = 0.22
	mesh.radial_segments = 6
	mesh.rings = 3
	return mesh


func _multi(node_name: String, mesh: Mesh, color: Color, transforms: Array, colors: Array, lift: float) -> void:
	if transforms.is_empty():
		return
	var multi := MultiMesh.new()
	multi.transform_format = MultiMesh.TRANSFORM_3D
	multi.use_colors = not colors.is_empty()
	multi.use_custom_data = not colors.is_empty() # copa: a espécie; tronco: sem versão de perto
	multi.mesh = mesh
	multi.instance_count = transforms.size()
	for i in transforms.size():
		var xf: Transform3D = transforms[i]
		xf.origin.y += lift * xf.basis.y.y
		multi.set_instance_transform(i, xf)
		if not colors.is_empty():
			multi.set_instance_color(i, colors[i])
	var instance := MultiMeshInstance3D.new()
	instance.name = node_name
	instance.multimesh = multi
	# #1320: a copa é folha (luz de trás, tufos, neve), o tronco é casca; galho e pedra têm o relevo e o molhado do resto do mundo
	instance.material_override = Leaf.make() if node_name == "Crowns" else Bark.make() if node_name == "Trunks" else Solid.make(Solid.Detail.ROCK if node_name == "Rocks" else Solid.Detail.PLANKS, color)
	add_child(instance)

