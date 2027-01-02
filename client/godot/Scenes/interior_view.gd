extends Node3D
## Interior de um prédio: um nó por andar, empilhados; o andar visível corta teto e andares acima.
## A planta vem pronta do servidor (layout por andar); o cliente nunca inventa parede nem escada.

signal furniture_outdated ## #516: alguém se deitou numa cama que o motor pôs depois do retrato da casa: quem ouve relê a casa

const Grid := preload("res://Scenes/grid.gd")
const WallPanels := preload("res://Scenes/wall_panels.gd")
const InteriorCamera := preload("res://Scenes/interior_camera.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const SwingRoom := preload("res://Scenes/render/swing_room.gd")
const LoadSpot := preload("res://Scenes/load_spot.gd")
const NpcFigure := preload("res://Scenes/npc_figure.gd")
const CombatPose := preload("res://Scenes/combat_pose.gd")
const WorldStore := preload("res://Store/world_store.gd")
const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const ObjectFactory := preload("res://Scenes/object_factory.gd")
const FurnitureFootprint := preload("res://Scenes/furniture_footprint.gd")
const AnimationCatalog := preload("res://Scenes/animation_catalog.gd")
const BodyBusy := preload("res://Scenes/body_busy.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const UseFx := preload("res://Scenes/render/use_fx.gd")
const SurfaceTextures := preload("res://Scenes/render/surface_textures.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")
const UseAnchor := preload("res://Scenes/use_anchor.gd")
const FurnitureModels := preload("res://Scenes/render/furniture_models.gd")
const HomeFoodMarks := preload("res://Scenes/render/home_food_marks.gd")
const HomeWearMarks := preload("res://Scenes/render/home_wear_marks.gd")
const PowerRoom := preload("res://Scenes/power/power_room.gd")
const ClotheslineRack := preload("res://Scenes/render/clothesline_rack.gd")
const LiftCabin := preload("res://Scenes/render/lift_cabin.gd")
const LAZY_FROM := 4 ## #1369: a partir de tantos andares só se monta o andar em que se entra (e os de baixo não aparecem)
const DIRS: Array[Vector2i] = [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)] ## a mesma ordem da fachada (building_renderer.gd): a janela de dentro é a de fora
const WET_KINDS := ["shower", "bathtub", "toilet", "sink", "stove", "fridge", "freezer"] ## #306: cômodo com uma destas peças (o motor as pôs ali) tem piso de azulejo
const BASEBOARD := Color("5e4630")
## #306: a camada (11) das paredes e vergas: só elas fazem sombra da luz do abajur (a luz não atravessa a parede para o cômodo ao lado). Móveis
## e corpos de fora da máscara deixam a sombra da luminária barata (medido: com tudo fazendo sombra, duas luzes acesas custavam ~12% do quadro).
const LightShafts := preload("res://Scenes/render/light_shafts.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")
const LAMP_SHADOW_LAYER := 1 << 10
const IDLE_ACTION := 5 ## #271: `ActionType.Idle` no contrato do motor: à toa não leva balão de ação (o humor sim)
const BED_SIDE_M := 0.27 ## #315: dois na mesma cama de casal: cada um deita no seu lado (o de menor id à esquerda), a esta distância do meio
const ANCHOR_REACH := 1.2 ## #589: unidades além da meia diagonal da peça: até onde as peças contam para o corpo em uso (a mesa da cadeira, o vaso ao lado)
const WALK_MPS := 1.4 ## #627: o passo de referência do motor (`WorldScale.ReferenceWalkMps`), sem o relógio do NpcRenderer
const FLOOR_TOP := 0.004 ## #592: o topo do piso desenhado (células): no plano em que o corpo pisa e o móvel assenta (estava 6 cm acima e comia as solas e o tapete)
const FLOOR_SLAB := 0.04 ## espessura do piso (células)
const USE_EDGE := 0.04 ## células: o lugar do uso fica dentro da pegada da peça com esta folga (a mesma conta do motor, ObjectUsage)
const SOCIAL_SIDE := 0.6 ## células: quanto o corpo que ninguém conduz fica ao lado do outro quando os dois caem na mesma célula (0,9 m)

## #222: a parede tem a altura do andar (o motor diz os metros); antes 0,9 unidade = 1,35 m, mais baixa que uma pessoa
static func wall_height() -> float: return Grid.floor_height() * 0.99 ## #227: quase o andar inteiro: a câmera do jogador (dentro da caixa do andar) fica sob o forro, sem fresta de céu
static func cutaway_height() -> float: return Grid.units(0.45) ## as voltadas para a câmera ficam na altura do joelho
const WALL_HEIGHT := 0.9 ## (legado: só para mundos sem escala; use wall_height())
const WALL_STONE := 0
const WALL_WOOD := 1
const DOOR := 2
const STAIR := 4
const CUTAWAY_HEIGHT := 0.22 ## paredes voltadas para a câmera ficam baixas para ver dentro

var origin := Vector2i.ZERO ## célula do mundo onde começa a planta do prédio
var floor_count := 0
var current_floor := 0
var floor_nodes: Dictionary = {} ## nível -> Node3D
var roof: Node3D
var ceiling: Node3D ## #227: forro do andar visível: só aparece com a câmera do jogador dentro da casa e abaixo dele (sem céu por cima das paredes)
var figure_context: Dictionary = {} ## #247: o mesmo dado que veste o boneco na rua (store, catálogo, modelo); o app injeta
## #315/#627 (AD-407): segundos REAIS para o corpo `id` ir de `from` ao lugar do uso andando: o app injeta o do NpcRenderer (o passo da
## pessoa no ritmo do relógio; antes 0,5 s fixos, até 9 m/s a 1×); sem ele, o passo de referência a 1×.
var pace_seconds: Callable = func(_id: int, from: Vector3, to: Vector3) -> float:
	return Vector2(to.x - from.x, to.z - from.z).length() * Grid.cell_meters / WALK_MPS
var catalog = AssetCatalog.new() ## mobília por tipo de prédio; o app injeta o catálogo carregado
var furniture: Node3D
var _use_slots: Dictionary = {} ## #237: id do catálogo -> [{base: Vector3, yaw: float, level: int}] cada peça colocada, com o andar e o giro que o motor deu (alvos de uso)
var _use_points: Dictionary = {} ## id do catálogo -> pontos de uso do descritor
var _planned := false ## #516: a mobília na tela tem o lugar dado pelo motor
var _asked_beds: Dictionary = {} ## #516: camas sem peça na tela (casa, andar e célula) que já pediram a releitura: uma vez só cada
var _beds: Dictionary = {} ## #315: ids do catálogo desenhados como cama (`model.kind`): quem deita nelas fica sobre o colchão
var _footprints: Dictionary = {} ## #315: id do catálogo -> pegada (células) para o lugar do uso caber nela, como o motor faz
var _use_totals: Dictionary = {} ## #315: id do NPC -> quantos usam a mesma peça no andar (a cama de casal com dois)
var _uses: Dictionary = {} ## #255: id do catálogo -> usos (`uses`) do descritor: o que se faz, a pose e o lugar do corpo
var occupant_nodes: Dictionary = {} ## npc_id -> NpcActor
var object_points: Array = [] ## [{id, level, position}] cada peça de mobília, para clique e dica (ADR-0047)
var _occupants: Array = []
var _labels
var _walls: Array = [] ## [{node, mesh, cell}]
var _lamps: Array = [] ## #260: as luzes dos objetos do catálogo que dão luz (abajur)
var _lamp_level := -1.0
var _lit_key := "" ## #258: a última lista de luzes ligadas aplicada
var _lit_piece := -1 ## #258: o índice da peça que está sendo posta (para a luz saber qual é)
var _lit_snapshot := false ## #258: se o retrato da casa diz que a luz da peça que está sendo posta está ligada
var _pieces: Array = [] ## #250: [{node, bounds, xf, meshes, fade}] cada peça de mobília: o que fica entre a câmera e o corpo vira translúcido
var _center := Vector3.ZERO
var _span := 0.0
var walls_by_level: Dictionary = {} ## #869: nível -> [{a, b}] (as paredes do motor, de fora e de dentro): por onde o fogo e a fumaça não passam
var rooms_by_level: Dictionary = {} ## #869: nível -> [[células locais de um cômodo]]
var _waiting: Dictionary = {} ## #1369: nível -> planta do andar do prédio alto que ainda não foi montado
var _info: Dictionary = {} ## o retrato da casa aberta, para montar esses andares
var _factory = null
var _lifts: Array = [] ## as cabines montadas (`lift_cabin.gd`)
var _plans: Dictionary = {} ## nível -> {célula local: material} (a planta do motor, para saber se uma célula é parede)
var _panels: Dictionary = {} ## nível -> [Rect2] painéis finos de parede (células absolutas) para a colisão do corpo (#226)
var _view_dir := Vector3.ZERO
var beside_of: Callable = func(_id: int) -> Dictionary: return {} ## #913: o palco liga: as janelas que os prédios colados tapam (`party_walls.gd`, `blind`: (célula absoluta, lado) -> primeiro andar livre)
const Looks := preload("res://Scenes/home_build/home_looks.gd")
const StairPlan := preload("res://Scenes/stairs/stair_plan.gd")
const StairClimb := preload("res://Scenes/stairs/stair_climb.gd")
const StairMesh := preload("res://Scenes/stairs/stair_mesh.gd")
var stairs: Array = [] ## #182: os lances da casa (`stair_plan.gd`), um por andar que tem outro em cima; vazio com elevador
var _top_drawn := 0 ## o andar mais alto desenhado agora
var _seen_from_above := false ## a câmera está acima do andar do corpo
var _flights: Dictionary = {} ## nível de onde o lance sai -> a malha dele
var _well: MeshInstance3D ## o vão visto de baixo, com o andar de cima fora da tela
var _pit: MeshInstance3D ## e o de baixo, no prédio que só mostra um andar
var climb_height := NAN ## #182: a altura do corpo na escada, acima do térreo (unidades); NAN fora dela
var _windows: Dictionary = {} ## #1365: as que o morador abriu ou fechou
var _beside: Dictionary = {} ## as da casa aberta, lidas uma vez ao abrir
var _tint: Dictionary = {} ## célula local -> cor do piso do cômodo (#226: só apresentação: o cômodo e o tipo são do motor)
var _paint_floor: Dictionary = {} ## #264: "andar|x|y" -> cor que o morador deu ao piso (o motor diz; o cliente só pinta)
var _style: Dictionary = {} ## #1505: as cores do estilo da casa para a peça que se desenha agora
var _wall_tones: Dictionary = {} ## #1505: Vector3i(célula local, andar) -> cor da parede do cômodo
var _paint_wall: Dictionary = {} ## #264: "andar|ax,ay,bx,by" -> cor da parede
var _room_rects := {} ## #268: por andar, o retângulo de cada cômodo do motor em células absolutas (para a câmera do jogador enquadrar o cômodo do corpo)
var _bounds := Rect2() ## planta do térreo em células absolutas (para a caixa da câmera do jogador)
var _immersive_applied := false
var _fx: Array = [] ## #306: os efeitos de uso das peças (vapor, fumaça, tela), apagados até o motor dizer que alguém usa a peça
var _piece_nodes: Dictionary = {} ## #306: índice da peça na mobília do motor -> nó desenhado (onde sai a partícula de fim de uso)
var _kind_nodes: Dictionary = {} ## #322: `model.kind` -> a primeira peça desse tipo (mesa, pia, geladeira): onde a comida estragada e o lixo aparecem
var _food_state: Dictionary = {} ## #322: o último estado da comida aplicado (só refaz quando muda)
var _line_colors: Array = [] ## #316: as cores das peças no varal agora (só refaz quando muda)
var _line_rack: Node3D = null ## #316: o varal de chão (nasce uma vez por casa)
var _food_nodes: Dictionary = {} ## #322: o prato, o saco de lixo, o LED e a poça da geladeira (nascem uma vez por casa)
var _wear_state: Dictionary = {} ## #424: índice da peça -> "worn" | "broken", como o motor disse por último (`food.account.wear`)
var _wear_nodes: Dictionary = {} ## #424: a etiqueta do conserto e as marcas do uso de cada peça (nascem uma vez por peça)
var _in_use: Dictionary = {} ## #306: índice da peça -> uso em curso, como o motor disse por último (`inUse`)
var _in_use_key := "" ## a última lista aplicada (só refaz quando muda)
var _in_use_raw: Variant = null ## a lista do store aplicada por último (o mesmo objeto = nada mudou)
var _sparkles: Array = [] ## #306: as partículas de fim de uso (poucas, reaproveitadas)
var _next_sparkle := 0
var sparkles_shown := 0 ## quantas vezes a partícula de fim de uso saiu (testável)
var _materials: Dictionary = {} ## #306: material por cor e superfície, compartilhado (antes um material novo por célula)
var _pane_material: StandardMaterial3D ## #306: a janela por dentro: o céu do dia ou da noite que o relógio do motor dá
var _daylight := -1.0
var _laid: Dictionary = {} ## #1369: célula com o andar -> o tipo de piso que o cenário deu ao cômodo
var _wet: Dictionary = {} ## #306: células locais do andar em construção com piso de azulejo
var _room_cells := {} ## #722: por andar, célula absoluta -> número do cômodo do motor (0 no andar sem cômodos)
var _spaces := {} ## #722: célula com o andar -> o espaço livre em volta dela (feito na primeira pergunta)
var thrown_told := Callable() ## #1192: (id, boneco, `thrown` do motor): quem um impacto move nesta casa
var powers_told := Callable() ## #722: (id, boneco ou null, `power` do motor ou null): quem está à vista nesta casa; sem o bloco `Presentation`, ninguém liga
var _shafts: LightShafts ## #1320: o sol pela janela; nasce no primeiro dia claro dentro de casa
var _shafts_key: Array = []
var immersive := false ## #227: o jogador está na casa: nada de corte de maquete, as paredes ficam na altura inteira


## `info` = WorldStore.interior: {building, floors, layout:[{level, cells:[{cell, material}]}], occupants}
## #237: a casa deixa de existir no desenho (pisos, paredes, forro, teto e ocupantes); `show_interior` a monta de novo.
func close() -> void:
	release_guided() # #249: o corpo adotado volta ao térreo do mundo (a figura é a mesma e não é da casa)
	_clear()
	visible = false


func show_interior(info: Dictionary, p_origin: Vector2i, labels, building_type: int = -1, lodging_units: int = 0) -> void:
	_clear()
	visible = true
	origin = p_origin
	position.y = Grid.lift_of(p_origin) # #308: a casa em foco é montada no plano e fica no patamar do lote
	if _adopted != null and is_instance_valid(_adopted): # #1243: o corpo é adotado antes de a casa ter a altura dela: sobe ou desce com ela
		place_guided(int(_adopted.get_meta("floor", 0)))
	_windows = Looks.marks(info.get("windows"))
	_beside = beside_of.call(int(info.get("building", -1)))
	_labels = labels
	floor_count = int(info.floors)
	_info = info
	_read_paint(info)
	_read_rooms(info)
	_plan_stairs(info)
	for floor_layout in info.layout:
		var level := int(floor_layout.level)
		var node := Node3D.new()
		node.name = "Floor_%d" % level
		node.position.y = level * Grid.floor_height()
		walls_by_level[level] = _walls_of(floor_layout, info, level)
		rooms_by_level[level] = _rooms_of(info, level).get("rooms", []).map(func(room): return room.get("cells", []).map(func(cell): return Vector2i(int(cell.x), int(cell.y))))
		if floor_count >= LAZY_FROM:
			_waiting[level] = floor_layout
		else:
			_draw_floor(node, floor_layout, level)
		add_child(node)
		floor_nodes[level] = node
	roof = Node3D.new()
	roof.name = "Roof"
	ceiling = Node3D.new()
	ceiling.name = "Ceiling"
	ceiling.visible = false
	roof.position.y = floor_count * Grid.floor_height()
	var seen := {}
	_compute_center(info)
	for entry in info.layout[0].cells if info.layout.size() > 0 else []:
		var cell: Vector2i = origin + Vector2i(int(entry.cell.x), int(entry.cell.y))
		if seen.has(cell):
			continue
		seen[cell] = true
		var slab := MeshInstance3D.new()
		var mesh := BoxMesh.new()
		mesh.size = Vector3(Grid.CELL, 0.1, Grid.CELL)
		slab.mesh = mesh
		slab.material_override = _material(Color("8a4b3c"))
		slab.position = Grid.flat(cell)
		roof.add_child(slab)
		var lid := MeshInstance3D.new()
		var lid_mesh := BoxMesh.new()
		lid_mesh.size = Vector3(Grid.CELL, 0.1, Grid.CELL)
		lid.mesh = lid_mesh
		lid.material_override = _material(Color("c8bba2"))
		lid.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF # o forro não escurece a casa: o sol segue o do mundo
		lid.position = Grid.flat(cell)
		if not stairs.is_empty() and stairs[0].cell == cell:
			lid.set_meta("stair", true)
		ceiling.add_child(lid)
	add_child(roof)
	add_child(ceiling)
	_draw_stairs()
	_place_furniture(info, building_type, lodging_units)
	set_occupants(info.occupants)
	set_floor(floor_count - 1 if current_floor >= floor_count else current_floor)


## O chão, as paredes e as janelas de um andar.
func _draw_floor(node: Node3D, floor_layout: Dictionary, level: int) -> void:
	var plan := {}
	_tint = _tints_of(_info, level)
	_wet = _wet_cells(_info, level)
	for entry in floor_layout.cells:
		plan[Vector2i(int(entry.cell.x), int(entry.cell.y))] = int(entry.material)
		_add_cell(node, entry, level)
	_add_panels(node, plan, level, walls_by_level[level], _doors_of(floor_layout, _info, level))


## #1369: o andar do prédio alto, montado quando o corpo (ou a vista) chega nele: o chão, as paredes, os móveis e quem está lá.
func _raise_floor(level: int) -> void:
	if not _waiting.has(level):
		return
	var floor_layout: Dictionary = _waiting[level]
	_waiting.erase(level)
	_draw_floor(floor_nodes[level], floor_layout, level)
	if _factory != null:
		_place_planned(_info, _info.objects, _factory, level)
	_add_lifts(floor_layout, level)
	_lit_key = "" # as luzes, as peças em uso e a hora valem também para as peças que chegaram agora
	_in_use_key = ""
	_in_use_raw = null
	_lamp_level = -1.0
	_view_dir = Vector3.ZERO
	_apply_daylight()
	set_occupants(_occupants)


## A chave da aresta entre duas células vizinhas, na ordem do motor (por linha e coluna).
static func _edge(a: Vector2i, b: Vector2i) -> String:
	var first := a.y < b.y or a.y == b.y and a.x < b.x
	return WallPanels.edge_key(a if first else b, b if first else a)


## #1369: a cabine do elevador na célula da escada, com a porta para o lado por onde se chega (sem parede nem móvel).
func _add_lifts(floor_layout: Dictionary, level: int) -> void:
	if _info.get("elevator") != true:
		return
	for entry in floor_layout.cells:
		if int(entry.material) != STAIR:
			continue
		var local := Vector2i(int(entry.cell.x), int(entry.cell.y))
		var blocked := {}
		for wall in walls_by_level[level]:
			blocked[WallPanels.edge_key(wall.a, wall.b)] = true
		var side := Vector2i.ZERO
		for dir in DIRS:
			var next := local + dir
			if not _plans[level].has(next) or blocked.has(_edge(local, next)):
				continue
			if side == Vector2i.ZERO or furniture_near(Vector2(origin + next), 0.3, wall_height(), level).is_empty() and not furniture_near(Vector2(origin + local + side), 0.3, wall_height(), level).is_empty():
				side = dir
		if side == Vector2i.ZERO:
			side = Vector2i(0, 1)
		var lift := LiftCabin.new()
		lift.position = Grid.flat(origin + local)
		lift.rotation.y = atan2(float(side.x), float(side.y))
		floor_nodes[level].add_child(lift)
		lift.setup(level, floor_count, wall_height())
		_lifts.append(lift)
		for dir in DIRS: # os lados abertos da cabine: parede de aço, que some na frente da câmera como as outras
			var next := local + dir
			if dir == side or not _plans[level].has(next) or blocked.has(_edge(local, next)):
				continue
			var node := MeshInstance3D.new()
			var box := BoxMesh.new()
			box.size = Vector3(0.05 if dir.x != 0 else 1.0, wall_height(), 0.05 if dir.y != 0 else 1.0)
			node.mesh = box
			node.material_override = _material(Color(LiftCabin.STEEL))
			node.position = Grid.flat(origin + local, wall_height() / 2.0) + Vector3(dir.x, 0, dir.y) * 0.475
			floor_nodes[level].add_child(node)
			_walls.append({"node": node, "mesh": box, "cell": origin + local, "edge": Vector3(dir.x, 0, dir.y) * 0.475, "level": level})
			_panels[level].append(Rect2(Vector2(origin + local) + Vector2(dir) * 0.475 - Vector2(box.size.x, box.size.z) / 2.0, Vector2(box.size.x, box.size.z)))


## #182: os lances da casa, pela planta, pelas paredes e pelos móveis que o motor deu.
func _plan_stairs(info: Dictionary) -> void:
	stairs = []
	climb_height = NAN
	if info.get("elevator") == true or floor_count < 2:
		return
	var sizes := {}
	var objects = info.get("objects")
	if objects is Dictionary:
		for descriptor in objects.get("catalog", []):
			sizes[String(descriptor.id)] = FurnitureFootprint.size_of(descriptor)
	var floors: Array = []
	for floor_layout in info.layout:
		var level := int(floor_layout.level)
		var entry := {"cells": {}, "shut": {}, "busy": {}}
		for cell in floor_layout.cells:
			entry.cells[Vector2i(int(cell.cell.x), int(cell.cell.y))] = int(cell.material)
		for wall in _walls_of(floor_layout, info, level):
			entry.shut[_edge(WallPanels.cell(wall.a), WallPanels.cell(wall.b))] = true
		for placed in objects.get("furniture", []) if objects is Dictionary else []:
			if placed is Dictionary and placed.get("cell") != null and int(placed.get("floor", 0)) == level:
				for taken in FurnitureFootprint.cells(Vector2i(int(placed.cell.x), int(placed.cell.y)), sizes.get(String(placed.id), Vector2i.ONE), int(placed.get("facing", 0))):
					entry.busy[taken] = true
		floors.append(entry)
	stairs = StairPlan.of(floors, origin, STAIR)


## #182: madeira na casa de madeira e na de hoje; pedra, com a guarda de madeira, na de pedra dos tempos antigos. O corrimão de hoje é de metal.
func _draw_stairs() -> void:
	_flights = {}
	_well = null
	_pit = null
	if stairs.is_empty():
		return
	var old: bool = preload("res://Scenes/npc_look.gd").era != "modern"
	var stone := false
	for entry in _info.layout[0].cells:
		if int(entry.material) == WALL_STONE:
			stone = true
			break
	var steps := _material(Color("a9a59b"), "plaster") if old and stone else _material(Color("8f6a42") if old else Color("b98d5f"), "wood")
	var frame := _material(Color("5f4329"), "wood") if old else _material(Color("3b3f45"))
	for plan in stairs:
		var node := MeshInstance3D.new()
		node.name = "Stairs_%d" % plan.level
		node.mesh = StairMesh.flight(plan, steps, frame)
		node.position = Vector3(plan.center.x * Grid.CELL, plan.level * Grid.floor_height(), plan.center.y * Grid.CELL)
		add_child(node)
		_flights[plan.level] = node
		var guard := MeshInstance3D.new()
		guard.name = "StairGuard"
		guard.mesh = StairMesh.guard(plan, frame)
		guard.position = Vector3(plan.center.x * Grid.CELL, FLOOR_TOP, plan.center.y * Grid.CELL)
		floor_nodes[plan.level + 1].add_child(guard)
	var middle := Grid.flat(stairs[0].cell)
	_well = MeshInstance3D.new()
	_well.name = "StairWell"
	_well.mesh = StairMesh.well(Grid.floor_height() * 0.95, true, _material(Color("b9ad97")))
	_well.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_well.position = middle
	add_child(_well)
	if floor_count >= LAZY_FROM:
		_pit = MeshInstance3D.new()
		_pit.mesh = StairMesh.well(Grid.floor_height(), false, _material(Color("b9ad97")))
		_pit.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		_pit.position = middle
		add_child(_pit)


## #182: o corpo na escada, à altura `height` do térreo (NAN = saiu): ele pisa o degrau, o andar de cima aparece e a caixa da câmera sobe junto.
func climb_to(height: float) -> void:
	climb_height = height
	if _top_shown() != _top_drawn:
		_show_floors()
		_apply_occupant_visibility()
	if _adopted != null and is_instance_valid(_adopted):
		_set_height(_adopted, position.y + (height if not is_nan(height) else int(_adopted.get_meta("floor", current_floor)) * Grid.floor_height()))


## O piso em que a câmera se apoia, em andares: inteiro, ou no meio do lance com o corpo.
func stand_level() -> float:
	return float(current_floor) if is_nan(climb_height) else climb_height / Grid.floor_height()


## #182: quem está no andar à vista, no outro de que a escada já mostra o vão, ou no meio do lance entre os dois.
func _floor_seen(actor) -> bool:
	var level := int(actor.get_meta("floor", 0))
	var ride: Dictionary = _riders.get(actor.npc_id, {})
	return level == current_floor or not ride.is_empty() and ride.plan.level in [current_floor, current_floor - 1] or not is_nan(climb_height) and level == _top_shown()


const RIDE_LEAST_S := 0.5 ## com o tempo depressa o lance inteiro passa num piscar: quem muda de andar aparece lá, como antes
var _riders: Dictionary = {} ## #182: id -> {plan, at, way, mps}: quem está nos degraus agora


## O morador que trocou de andar vai pelos degraus; verdade enquanto ele está neles.
func _rides(actor, id: int, level: int) -> bool:
	if _riders.has(id):
		return int(actor.get_meta("floor", 0)) == level
	var from := int(actor.get_meta("floor", level))
	if absi(from - level) != 1 or not immersive or actor.driven:
		return false
	for plan in stairs:
		if plan.level != mini(from, level):
			continue
		var span := Vector3(plan.length() * Grid.CELL, 0, 0)
		var seconds: float = pace_seconds.call(id, Vector3.ZERO, span) / StairClimb.SPEED
		if seconds < RIDE_LEAST_S:
			return false
		_riders[id] = {"plan": plan, "at": 0.0 if level > from else plan.length(), "way": 1 if level > from else -1, "pace": plan.length() / seconds}
		actor.routed = false
		return true
	return false


func _step_riders(delta: float) -> void:
	var done := false
	for id in _riders.keys():
		var ride: Dictionary = _riders[id]
		var actor = occupant_nodes.get(id)
		if actor == null:
			_riders.erase(id)
			continue
		ride.at += ride.way * ride.pace * delta
		var on: Vector3 = ride.plan.spot(ride.at)
		actor.set_fine(Vector2(on.x, on.z))
		_set_height(actor, on.y + ride.plan.level * ride.plan.tall)
		if ride.at <= 0.0 or ride.at >= ride.plan.length():
			_riders.erase(id)
			done = true
	if done:
		set_occupants(_occupants) # dali cada um segue para o lugar que o motor deu
		_apply_occupant_visibility()


## O andar mais alto à vista: o de cima aparece assim que o corpo sai do chão da escada.
func _top_shown() -> int:
	if is_nan(climb_height):
		return current_floor
	var at := climb_height / Grid.floor_height()
	if _seen_from_above and at - floorf(at + 0.001) < 0.6: # a laje de cima taparia o corpo de quem olha por cima da casa
		return clampi(floori(at + 0.001), 0, maxi(floor_count - 1, 0))
	return clampi(ceili(at - 0.001), 0, maxi(floor_count - 1, 0))


func _show_floors() -> void:
	var top := _top_shown()
	_top_drawn = top
	var lazy := floor_count >= LAZY_FROM
	var low := current_floor if is_nan(climb_height) else mini(current_floor, floori(climb_height / Grid.floor_height() + 0.001))
	for level in range(low, top + 1):
		_raise_floor(level)
	for key in floor_nodes:
		floor_nodes[key].visible = key <= top and (not lazy or key >= low)
	for key in _flights:
		_flights[key].visible = key <= top and (not lazy or key >= low - 1)
	if _well != null:
		_well.position.y = top * Grid.floor_height() + wall_height()
		_well.visible = false # `update_ceiling` diz, com o forro
	if _pit != null:
		_pit.position.y = (low - 1) * Grid.floor_height()
		_pit.visible = low > 0
	if ceiling != null:
		ceiling.position.y = top * Grid.floor_height() + wall_height() + 0.05 # assenta sobre as paredes do andar
		if not stairs.is_empty():
			for lid in ceiling.get_children():
				if lid.has_meta("stair"):
					lid.visible = top >= floor_count - 1


## Os lados abertos da escada, do tamanho do guarda-corpo: o corpo contorna, não atravessa.
func _stair_sides(level: int) -> Array:
	var out: Array = []
	for plan in stairs:
		if plan.level != level and not (plan.top and plan.level + 1 == level):
			continue
		var gate: Vector2i = plan.side if plan.level == level else plan.side_up
		var middle := Vector2(plan.cell) + Vector2(0.5, 0.5)
		for dir: Vector2i in plan.open if plan.level == level else plan.open_up:
			if dir != gate and not dir in (plan.cut if plan.level == level else plan.cut_up):
				var size := Vector2(0.06, 1.0) if dir.x != 0 else Vector2(1.0, 0.06)
				out.append(Rect2(middle + Vector2(dir) * 0.47 - size * 0.5, size))
	return out


## Leitos usam o piso livre de todos os andares; outras peças do catálogo ficam no térreo.
## Nunca ocupa parede, porta ou escada. Cada peça pertence ao andar para respeitar o corte de visão.
func _place_furniture(info: Dictionary, building_type: int, lodging_units: int = 0) -> void:
	var objects = info.get("objects")
	var factory = ObjectFactory.new(objects.catalog) if objects is Dictionary else null
	if factory != null:
		for descriptor in objects.catalog:
			_use_points[String(descriptor.id)] = descriptor.get("usePoints", [])
			_uses[String(descriptor.id)] = descriptor.get("uses", [])
			_footprints[String(descriptor.id)] = FurnitureFootprint.size_of(descriptor)
			if descriptor.get("model") is Dictionary and String(descriptor.model.get("kind", "")) in ["bed", "pallet"]:
				_beds[String(descriptor.id)] = true
	if objects is Dictionary and factory != null and _any_planned(objects):
		_planned = true
		_factory = factory
		for level in floor_nodes:
			if not _waiting.has(level):
				_place_planned(info, objects, factory, level)
		if _waiting.is_empty():
			for floor_layout in info.layout:
				_add_lifts(floor_layout, int(floor_layout.level))
		# #237: o motor diz onde cada peça fica; o cliente só desenha
		return
	var remaining := lodging_units
	for floor_layout in info.layout:
		var level := int(floor_layout.level)
		var floor_node: Node3D = floor_nodes.get(level)
		if floor_node == null or (level != 0 and remaining <= 0):
			continue
		var free_cells: Array[Vector2i] = []
		var plan_cells := {}
		for entry in floor_layout.cells:
			plan_cells[Vector2i(int(entry.cell.x), int(entry.cell.y))] = int(entry.material)
		for entry in floor_layout.cells:
			var local := Vector2i(int(entry.cell.x), int(entry.cell.y))
			if int(entry.material) not in [WALL_STONE, WALL_WOOD, DOOR, STAIR] and not _in_front_of_door(plan_cells, local):
				free_cells.append(local)
		free_cells.sort_custom(func(a: Vector2i, b: Vector2i) -> bool: return a.y < b.y or (a.y == b.y and a.x < b.x))
		if free_cells.is_empty():
			continue
		var floor_furniture := Node3D.new()
		floor_furniture.name = "Furniture"
		floor_node.add_child(floor_furniture)
		if level == 0:
			furniture = floor_furniture
		var seed_value := origin.x * 31 + origin.y
		var stride := maxi(free_cells.size() / 5, 1)
		var used := {}
		var index := 0
		var pieces: Array = []
		var beds := mini(remaining, free_cells.size())
		remaining -= beds
		for i in beds:
			pieces.append(["bed", 0])
		if level == 0:
			if factory != null:
				for placed in objects.furniture:
					pieces.append([String(placed.id), int(placed.variation)])
			else:
				for piece_id in catalog.furniture_for(building_type):
					pieces.append([String(piece_id), 0])
		for piece in pieces:
			if used.size() >= free_cells.size():
				break
			var slot := (seed_value + index * stride) % free_cells.size()
			while used.has(slot) and used.size() < free_cells.size():
				slot = (slot + 1) % free_cells.size()
			used[slot] = true
			if factory != null and factory.has(piece[0]):
				_add_object(factory, piece[0], piece[1], origin + free_cells[slot], floor_furniture)
				if level == 0: # só o térreo recebe uso (o servidor não diz o andar da peça)
					_register_base(piece[0], origin + free_cells[slot])
			else:
				_add_piece(piece[0], origin + free_cells[slot], floor_furniture)
			index += 1


## #237: a célula logo à frente da porta (por dentro) nunca recebe peça (servidor antigo, sem lugar dado pelo motor).
func _in_front_of_door(plan_cells: Dictionary, cell: Vector2i) -> bool:
	for side in [Vector2i(0, -1), Vector2i(-1, 0), Vector2i(1, 0), Vector2i(0, 1)]:
		if plan_cells.get(cell + side, -1) == DOOR:
			return true
	return false


## #237: o servidor deu `cell` a alguma peça (mobília posta pelo motor).
func _any_planned(objects: Dictionary) -> bool:
	for placed in objects.get("furniture", []):
		if placed is Dictionary and placed.get("cell") != null:
			return true
	return false


## #237: desenha cada peça no andar, célula e giro que o motor deu; peça sem `cell` não coube (o motor não a pôs). O uso (cama etc.) vale em qualquer andar.
func _place_planned(info: Dictionary, objects: Dictionary, factory, only: int) -> void:
	var containers := {}
	var styles: Array = objects.get("styles") if objects.get("styles") is Array else []
	var piece_index := -1
	for placed in objects.furniture:
		piece_index += 1
		if placed.get("cell") == null or not factory.has(String(placed.id)):
			continue
		var level := int(placed.get("floor", 0))
		var floor_node: Node3D = floor_nodes.get(level)
		if floor_node == null or level != only:
			continue
		if not containers.has(level):
			var container := Node3D.new()
			container.name = "Furniture"
			floor_node.add_child(container)
			containers[level] = container
			if level == 0:
				furniture = container
		var cell: Vector2i = origin + Vector2i(int(placed.cell.x), int(placed.cell.y))
		var yaw := deg_to_rad(float(placed.get("facing", 0)))
		_lit_piece = piece_index
		_lit_snapshot = bool(placed.get("lit", false))
		_style = styles[level] if level < styles.size() and styles[level] is Dictionary else {}
		var node := _add_object(factory, String(placed.id), int(placed.variation), cell, containers[level], yaw)
		_style = {}
		_piece_nodes[piece_index] = node
		_lit_piece = -1
		_register_slot(String(placed.id), cell, yaw, level, _footprint_center(factory, String(placed.id), yaw), node.get_meta("fx") if node != null and node.has_meta("fx") else null, true)


## #266: onde fica o centro da pegada em relação ao centro da célula de origem (células), no giro dado: o modelo é desenhado centrado na pegada que o motor deu.
func _footprint_center(factory, piece_id: String, yaw: float) -> Vector2:
	return FurnitureFootprint.center_offset(factory.footprint_of(piece_id), roundi(rad_to_deg(yaw)))


func _add_object(factory, piece_id: String, variation: int, cell: Vector2i, parent: Node3D, yaw: float = 0.0) -> Node3D:
	var node: Node3D = factory.build(piece_id, variation, _style)
	var center := _footprint_center(factory, piece_id, yaw)
	node.position += Grid.flat(cell) + Vector3(center.x, 0.0, center.y) * Grid.CELL
	node.rotation.y = yaw
	var made: Variant = factory.descriptor_of(piece_id).get("model")
	if made is Dictionary and String(made.get("kind", "")) == "parts": # #1369: a parede de fora fica toda para dentro da célula (a de dentro, só meia): a peça encosta na face dela
		var behind := Vector2i(roundi(-sin(yaw)), roundi(-cos(yaw)))
		var plan: Dictionary = _plans.get(int(round(parent.get_parent().position.y / Grid.floor_height())) if parent.get_parent() is Node3D else 0, {})
		if not plan.is_empty() and not plan.has(cell - origin + behind):
			node.position -= Vector3(behind.x, 0, behind.y) * WallPanels.THICKNESS * 0.5
	parent.add_child(node)
	var light: Dictionary = factory.light_of(piece_id)
	if not light.is_empty():
		_add_lamp(node, light, factory.switchable(piece_id)) # #260: a luz é do objeto do catálogo (abajur): o cliente só a desenha
	_register_point(piece_id, cell, parent, center)
	_register_piece(node)
	var model: Variant = factory.descriptor_of(piece_id).get("model")
	if model is Dictionary:
		node.set_meta("model_kind", String(model.get("kind", ""))) # #428: a marca do desgaste é do modelo (sofá rasgado, colchão afundado, fogão sem chama)
	if model is Dictionary and not _kind_nodes.has(String(model.get("kind", ""))):
		_kind_nodes[String(model.get("kind", ""))] = node
	var fx := UseFx.attach(node, factory.descriptor_of(piece_id)) # #306: o efeito do uso (apagado até o motor dizer que alguém usa a peça)
	if fx != null:
		node.set_meta("fx", fx)
		_fx.append(fx)
	return node


## #260: a luz de um objeto do catálogo: um ponto de luz quente na altura que o descritor diz, apagado até `set_lamp_level` acendê-lo.
func _add_lamp(node: Node3D, light: Dictionary, switchable: bool = false) -> void:
	var lamp := OmniLight3D.new()
	lamp.name = "Lamp"
	lamp.set_meta("piece", _lit_piece) # #258: o índice da peça na mobília do motor (o motor diz quais luzes estão ligadas)
	lamp.set_meta("switch", switchable)
	lamp.set_meta("lit", _lit_snapshot)
	lamp.light_color = Color(String(light.get("color", "ffd9a0")))
	lamp.omni_range = Grid.units(float(light.get("rangeM", 6.0)))
	lamp.set_meta("energy", float(light.get("energy", 1.0)))
	lamp.light_energy = 0.0
	lamp.visible = false
	lamp.position = Vector3(0, Grid.units(float(light.get("heightM", 1.3))), 0)
	lamp.shadow_enabled = true # #306: a luz do abajur não atravessa a parede para o cômodo ao lado (sombra barata, de dois hemisférios)
	lamp.omni_shadow_mode = OmniLight3D.SHADOW_DUAL_PARABOLOID
	lamp.shadow_bias = 0.08
	lamp.shadow_caster_mask = LAMP_SHADOW_LAYER # só a parede faz sombra desta luz (ver LAMP_SHADOW_LAYER)
	var shades: Array = []
	for found in node.find_children("*", "MeshInstance3D", true, false):
		if found.has_meta("lit_material"):
			found.set_meta("unlit_material", found.material_override)
			shades.append(found)
	lamp.set_meta("shades", shades) # #306: a cúpula brilha só com a luz acesa
	node.add_child(lamp)
	_lamps.append(lamp)


## #260: 0 apaga as luzes das peças e 1 acende por inteiro (o app dá o nível pela hora que o motor diz e pela casa estar ocupada).
func set_lamp_level(level: float) -> void:
	level = clampf(level, 0.0, 1.0)
	if is_equal_approx(level, _lamp_level):
		return
	_lamp_level = level
	for lamp in _lamps:
		if is_instance_valid(lamp) and not bool(lamp.get_meta("switch", false)): # só o objeto sem uso de ligar acende pelo escurecer (servidor antigo)
			lamp.light_energy = float(lamp.get_meta("energy", 1.0)) * level
			lamp.visible = level > 0.01
			_glow_shades(lamp)


## #258: as luzes que o motor diz estarem ligadas (índices das peças na mobília): o abajur com uso de ligar e desligar acende só se está nesta lista;
## `null` (nenhum delta ainda) vale o que o retrato da casa disse. O cliente não decide por hora nem por quem está em casa.
func set_lit(indices: Variant) -> void:
	var wanted: Array = []
	if indices is Array:
		for index in indices:
			wanted.append(int(index)) # o JSON traz número como real (11.0): compara por inteiro
	var key := JSON.stringify(wanted) if indices is Array else "snapshot"
	if key == _lit_key:
		return
	_lit_key = key
	for lamp in _lamps:
		if not is_instance_valid(lamp) or not bool(lamp.get_meta("switch", false)):
			continue
		var on: bool = (int(lamp.get_meta("piece", -1)) in wanted) if indices is Array else bool(lamp.get_meta("lit", false))
		lamp.light_energy = float(lamp.get_meta("energy", 1.0)) if on else 0.0
		lamp.visible = on
		_glow_shades(lamp)


## #306: a cúpula do abajur aceso brilha (material aceso do modelo); apagado volta ao de sempre.
func _glow_shades(lamp: OmniLight3D) -> void:
	for shade in lamp.get_meta("shades", []):
		if is_instance_valid(shade):
			(shade as MeshInstance3D).material_override = shade.get_meta("lit_material") if lamp.visible else shade.get_meta("unlit_material")


## Quantas luzes ligáveis estão acesas agora (testável).
func lit_count() -> int:
	var n := 0
	for lamp in _lamps:
		if is_instance_valid(lamp) and bool(lamp.get_meta("switch", false)) and lamp.visible:
			n += 1
	return n


func lamp_count() -> int:
	return _lamps.size()


## #250: guarda a caixa da peça (no espaço dela) e a malha para a translucidez quando ela cobre o corpo.
func _register_piece(node: Node3D) -> void:
	var out := AABB()
	var first := true
	var meshes: Array = []
	for found in ([node] if node is GeometryInstance3D else []) + node.find_children("*", "GeometryInstance3D", true, false):
		meshes.append(found)
		if found is MeshInstance3D and (found as MeshInstance3D).mesh != null:
			var box: AABB = _relative(found, node) * (found as MeshInstance3D).mesh.get_aabb()
			out = box if first else out.merge(box)
			first = false
	if not first:
		_pieces.append({"node": node, "bounds": out, "xf": _relative(node, self), "meshes": meshes, "fade": 0.0})


## A transformada de `node` até o ancestral `root` (só Node3D no caminho).
static func _relative(node: Node, root: Node) -> Transform3D:
	var xf := Transform3D.IDENTITY
	var cur: Node = node
	while cur != null and cur != root and cur is Node3D:
		xf = (cur as Node3D).transform * xf
		cur = cur.get_parent()
	return xf


func _register_point(piece_id: String, cell: Vector2i, parent: Node3D, center: Vector2 = Vector2.ZERO) -> void:
	var level := int(parent.get_parent().position.y / Grid.floor_height()) if parent.get_parent() is Node3D else 0
	object_points.append({"id": piece_id, "level": level, "position": Grid.flat(cell, position.y + level * Grid.floor_height() + 0.35) + Vector3(center.x, 0.0, center.y) * Grid.CELL})


## Peças do andar visível (para a seleção): [{id, level, position}].
## #1504: a caixa (no mundo) da peça `index` da mobília do motor; vazia se ela não está desenhada.
func piece_box(index: int) -> AABB:
	var node = _piece_nodes.get(index)
	for piece in _pieces:
		if node != null and piece.node == node and is_instance_valid(node) and node.is_visible_in_tree():
			return global_transform * (piece.bounds as AABB)
	return AABB()


func visible_objects() -> Array:
	return object_points.filter(func(point): return int(point.level) == current_floor)


## Guarda a base (chão) da peça do catálogo para o NPC que a usa ser posto no ponto de uso.
func _register_base(piece_id: String, cell: Vector2i) -> void:
	_register_slot(piece_id, cell, 0.0, 0)


## #237: lugar de uso de uma peça: base no chão do andar `level` e giro `yaw` (rad) em torno de Y.
func _register_slot(piece_id: String, cell: Vector2i, yaw: float, level: int, center: Vector2 = Vector2.ZERO, fx: Variant = null, planned: bool = false) -> void:
	if not _use_slots.has(piece_id):
		_use_slots[piece_id] = []
	# #266: o ponto de uso é medido a partir do centro da pegada (o corpo deita no meio da cama de duas células)
	_use_slots[piece_id].append({"base": Grid.flat(cell, level * Grid.floor_height()) + Vector3(center.x, 0.0, center.y) * Grid.CELL, "yaw": yaw, "level": level, "fx": fx,
		"cells": FurnitureFootprint.cells(cell, _footprints.get(piece_id, Vector2i(1, 1)), roundi(rad_to_deg(yaw))) if planned else []}) # #516: só a peça que o motor pôs diz quem está nela


func _add_piece(piece_id: String, cell: Vector2i, parent: Node3D) -> void:
	var spec: Dictionary = catalog.piece(piece_id)
	var size: Array = spec.size
	var node := MeshInstance3D.new()
	node.name = piece_id
	var mesh := BoxMesh.new()
	mesh.size = Vector3(size[0], size[1], size[2])
	node.mesh = mesh
	node.material_override = _material(Color(String(spec.color)))
	node.position = Grid.flat(cell, size[1] / 2.0)
	parent.add_child(node)
	_register_point(piece_id, cell, parent)
	_register_piece(node)


func _add_cell(parent: Node3D, entry: Dictionary, level: int) -> void:
	var cell: Vector2i = origin + Vector2i(int(entry.cell.x), int(entry.cell.y))
	var material: int = int(entry.material)
	var node := MeshInstance3D.new()
	var mesh := BoxMesh.new()
	match material:
		WALL_STONE, WALL_WOOD: # #226: a parede é painel fino (ver _add_panels); a célula dela é piso útil, como o resto do cômodo
			mesh.size = Vector3(Grid.CELL, FLOOR_SLAB, Grid.CELL)
			node.material_override = _floor_material(Vector2i(int(entry.cell.x), int(entry.cell.y)), level)
			node.position = Grid.flat(cell, FLOOR_TOP - FLOOR_SLAB / 2.0)
		STAIR: # #182: o lance é uma malha só (`_draw_stairs`); em cima dele a laje é o vão. #1369: com elevador a célula é a cabine (`_add_lifts`)
			if level > 0 and not stairs.is_empty():
				node.free()
				return
			mesh.size = Vector3(Grid.CELL, FLOOR_SLAB, Grid.CELL)
			node.material_override = _floor_material(Vector2i(int(entry.cell.x), int(entry.cell.y)), level) if not stairs.is_empty() else _material(Color("c9b896"), "planks")
			node.position = Grid.flat(cell, FLOOR_TOP - FLOOR_SLAB / 2.0)
		DOOR: # #226: a célula da porta é piso inteiro (a abertura e a verga ficam na aresta, ver _add_panels)
			mesh.size = Vector3(Grid.CELL, FLOOR_SLAB, Grid.CELL)
			node.material_override = _material(Color("8a6a43"), "planks")
			node.position = Grid.flat(cell, FLOOR_TOP - FLOOR_SLAB / 2.0)
		_:
			mesh.size = Vector3(Grid.CELL, FLOOR_SLAB, Grid.CELL)
			node.material_override = _floor_material(Vector2i(int(entry.cell.x), int(entry.cell.y)), level)
			node.position = Grid.flat(cell, FLOOR_TOP - FLOOR_SLAB / 2.0)
	node.mesh = mesh
	parent.add_child(node)


## #268: os cômodos de cada andar como retângulos de células absolutas (o motor diz as células; o retângulo é o que as cobre).
func _read_rooms(info: Dictionary) -> void:
	_room_rects = {}
	_room_cells = {}
	_spaces = {}
	for level in floor_count:
		var rects: Array = []
		for room in _rooms_of(info, level).get("rooms", []):
			var lo := Vector2(INF, INF)
			var hi := Vector2(-INF, -INF)
			for cell in room.get("cells", []):
				lo = Vector2(minf(lo.x, float(cell.x)), minf(lo.y, float(cell.y)))
				hi = Vector2(maxf(hi.x, float(cell.x)), maxf(hi.y, float(cell.y)))
			if lo.x <= hi.x:
				rects.append(Rect2(Vector2(origin) + lo, hi - lo + Vector2.ONE))
		_room_rects[level] = rects
		var cells := {}
		var rooms: Array = _rooms_of(info, level).get("rooms", [])
		for i in rooms.size():
			for cell in rooms[i].get("cells", []):
				cells[origin + Vector2i(int(cell.x), int(cell.y))] = i
		_room_cells[level] = cells


## #226: o piso de cada cômodo ganha um tom pelo tipo que o motor deu (o mesmo tipo, o mesmo tom); sem cômodos, o piso de sempre.
func _tints_of(info: Dictionary, level: int) -> Dictionary:
	var tints := {}
	var rooms: Array = _rooms_of(info, level).get("rooms", [])
	for room in rooms:
		if room.get("wall") is String:
			for cell in room.cells:
				_wall_tones[Vector3i(int(cell.x), int(cell.y), level)] = Color(String(room.wall))
	if rooms.size() < 2 and (rooms.is_empty() or not rooms[0].get("floor") is Dictionary):
		return tints
	for room in rooms:
		if room.get("floor") is Dictionary: # #1369: o piso que o cenário deu ao cômodo
			for cell in room.cells:
				tints[Vector2i(int(cell.x), int(cell.y))] = Color(String(room.floor.color))
				_laid[Vector3i(int(cell.x), int(cell.y), level)] = String(room.floor.kind)
			continue
		var tone := floor_tone(String(room.get("kind", "")), _wet_room(info, room, level))
		for cell in room.cells:
			tints[Vector2i(int(cell.x), int(cell.y))] = tone
	return tints


## #264: a pintura do piso e das paredes que o morador deu (`paint` do retrato da casa: marcas e a cor de cada tinta).
func _read_paint(info: Dictionary) -> void:
	_paint_floor = {}
	_paint_wall = {}
	var paint = info.get("paint")
	if not paint is Dictionary:
		return
	var colors: Dictionary = paint.get("colors", {})
	for mark in paint.get("marks", []):
		var hex := String(colors.get(String(mark.paint), ""))
		if hex == "":
			continue
		if String(mark.kind) == "floor":
			_paint_floor["%d|%d|%d" % [int(mark.floor), int(mark.x), int(mark.y)]] = Color(hex)
		else:
			_paint_wall["%d|%d,%d,%d,%d" % [int(mark.floor), int(mark.x), int(mark.y), int(mark.bx), int(mark.by)]] = Color(hex)


## #306: o tom do piso do cômodo pelo tipo que o motor deu (o mesmo tipo, o mesmo tom): madeira (ou azulejo claro, no cômodo molhado) com o
## matiz e o valor deslocados pelo tipo, sem as cores saturadas de antes.
static func floor_tone(kind: String, wet: bool) -> Color:
	var h := absi(kind.hash())
	var base := Color("d8d4cb") if wet else Color("a67c52")
	var hue := base.h + (float(h % 61) - 30.0) / 1000.0
	var value := clampf(base.v + (float((h / 61) % 41) - 20.0) / 220.0, 0.0, 1.0)
	return Color.from_hsv(fposmod(hue, 1.0), base.s * (0.6 if wet else 1.0) + float((h / 2501) % 9) / 200.0, value)


## #306: as células locais do andar que ficam em cômodo "molhado" (banheiro, cozinha): o motor pôs ali chuveiro, banheira, vaso, pia, fogão
## ou geladeira (`model.kind` do catálogo). Sem cômodos nem mobília posta pelo motor, nenhuma.
func _wet_cells(info: Dictionary, level: int) -> Dictionary:
	var wet := {}
	for room in _rooms_of(info, level).get("rooms", []):
		if _wet_room(info, room, level):
			for cell in room.get("cells", []):
				wet[Vector2i(int(cell.x), int(cell.y))] = true
	return wet


func _wet_room(info: Dictionary, room: Dictionary, level: int) -> bool:
	var objects = info.get("objects")
	if not objects is Dictionary:
		return false
	var kinds := {}
	for descriptor in objects.get("catalog", []):
		if descriptor.get("model") is Dictionary:
			kinds[String(descriptor.id)] = String(descriptor.model.get("kind", ""))
	var cells := {}
	for cell in room.get("cells", []):
		cells[Vector2i(int(cell.x), int(cell.y))] = true
	for placed in objects.get("furniture", []):
		if placed is Dictionary and placed.get("cell") != null and int(placed.get("floor", 0)) == level \
				and String(kinds.get(String(placed.id), "")) in WET_KINDS and cells.has(Vector2i(int(placed.cell.x), int(placed.cell.y))):
			return true
	return false


## #306: o material do piso da célula: a cor do cômodo (ou a tinta do morador) em tábuas de madeira, ou azulejo no cômodo molhado.
func _floor_material(local: Vector2i, level: int) -> StandardMaterial3D:
	return _material(_floor_color(local, true, level), String(_laid.get(Vector3i(local.x, local.y, level), "tiles" if _wet.has(local) else "planks")))


func _floor_color(local: Vector2i, even: bool, level: int = 0) -> Color:
	var painted: Variant = _paint_floor.get("%d|%d|%d" % [level, local.x, local.y])
	if painted is Color:
		return painted if even else (painted as Color).darkened(0.04)
	var base: Color = _tint.get(local, Color("c9b896") if even else Color("bfae8c"))
	return base if even or not _tint.has(local) else base.darkened(0.05)


## #226: as paredes de fora do andar (`walls` da planta) mais as de dentro (cômodos, `rooms[level].walls`): o motor diz em que aresta fica cada uma.
func _walls_of(floor_layout: Dictionary, info: Dictionary, level: int) -> Array:
	var walls: Array = []
	walls.append_array(floor_layout.get("walls", []) if floor_layout.get("walls") != null else [])
	walls.append_array(_rooms_of(info, level).get("walls", []))
	return walls


## As aberturas de porta do andar: a da rua (térreo) e as portas entre cômodos.
func _doors_of(floor_layout: Dictionary, info: Dictionary, level: int) -> Array:
	var doors: Array = []
	doors.append_array(floor_layout.get("doors", []) if floor_layout.get("doors") != null else [])
	doors.append_array(_rooms_of(info, level).get("doors", []))
	return doors


## Os cômodos do andar (`rooms` do motor, na ordem dos andares); vazio em mundo sem cômodos.
func _rooms_of(info: Dictionary, level: int) -> Dictionary:
	var rooms = info.get("rooms")
	if rooms is Array and level < rooms.size() and rooms[level] is Dictionary:
		return rooms[level]
	return {}


## #226: painéis finos a partir das arestas de parede do motor: os de fora rentes à borda por dentro, os de dentro no meio da aresta; a
## porta é só o vão (verga em cima), sem painel.
func _add_panels(parent: Node3D, plan: Dictionary, level: int, walls: Array, doors: Array) -> void:
	_plans[level] = plan
	var rects: Array = []
	for opening in WallPanels.openings(doors, plan):
		var span: Rect2 = opening.rect
		var door_h := Grid.units(Grid.door_meters)
		var lintel := MeshInstance3D.new()
		var top := BoxMesh.new()
		top.size = Vector3(span.size.x * Grid.CELL, maxf(0.05, wall_height() - door_h), span.size.y * Grid.CELL)
		lintel.mesh = top
		lintel.material_override = _material(Color("6b4a2b"))
		var middle := Vector2(origin) + span.get_center()
		lintel.position = Vector3(middle.x * Grid.CELL, door_h + top.size.y / 2.0, middle.y * Grid.CELL)
		lintel.layers = 1 | LAMP_SHADOW_LAYER
		parent.add_child(lintel)
		var lintel_cell: Vector2i = origin + Vector2i(opening.cell)
		_walls.append({"node": lintel, "mesh": top, "cell": lintel_cell, "lintel": true, "level": level})
	for panel in WallPanels.panels(walls, plan):
		var rect: Rect2 = panel.rect
		var absolute := Rect2(Vector2(origin) + rect.position, rect.size)
		rects.append(absolute)
		var node := MeshInstance3D.new()
		var box := BoxMesh.new()
		box.size = Vector3(rect.size.x * Grid.CELL, wall_height(), rect.size.y * Grid.CELL)
		node.mesh = box
		var base_wall := Color("9a948a") if int(panel.material) == WALL_STONE else Color("a27b52")
		var painted_wall: Variant = _paint_wall.get("%d|%s" % [level, String(panel.get("edge", ""))])
		node.material_override = _material(painted_wall if painted_wall is Color else _wall_tones.get(Vector3i(int(panel.cell.x), int(panel.cell.y), level), base_wall), "plaster") # #264: a cor da parede é a tinta que o motor diz
		var center := absolute.get_center()
		node.position = Vector3(center.x * Grid.CELL, wall_height() / 2.0, center.y * Grid.CELL)
		node.layers = 1 | LAMP_SHADOW_LAYER
		parent.add_child(node)
		var cell: Vector2i = origin + Vector2i(panel.cell)
		var trim := MeshInstance3D.new() # #306: rodapé dos dois lados da parede
		var trim_box := BoxMesh.new()
		trim_box.size = Vector3(box.size.x + 0.03, Grid.units(0.1), box.size.z + 0.03)
		trim.mesh = trim_box
		trim.material_override = _material(BASEBOARD, "wood")
		trim.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		trim.position = Vector3(node.position.x, trim_box.size.y / 2.0, node.position.z)
		parent.add_child(trim)
		var panes := _add_window(parent, panel, level, center, box.size)
		_walls.append({"node": node, "mesh": box, "cell": cell, "edge": node.position - Grid.flat(cell, wall_height() / 2.0), "trim": trim, "panes": panes, "level": level})
	_panels[level] = rects


## #306: a janela vista de dentro, na parede de fora, no mesmo lugar da fachada (mesma regra de building_renderer.gd: célula, andar e lado): o vidro
## mostra o céu da hora do motor (`set_daylight`). #913, #965: onde o prédio colado cobre a janela não há nenhuma, como na fachada. Devolve o vidro e o peitoril (somem com a parede baixa, ficam translúcidos com ela).
func _add_window(parent: Node3D, panel: Dictionary, level: int, center: Vector2, size: Vector3) -> Array:
	var outward: Vector2i = panel.get("outward", Vector2i.ZERO)
	if outward == Vector2i.ZERO or not Looks.wants(_windows, level, String(panel.get("edge", "")), Scenery.cell_hash(origin + Vector2i(panel.cell), level * 4 + DIRS.find(outward) + 11) < 0.5): # #1365
		return []
	var cell := origin + Vector2i(panel.cell)
	if level < int(_beside.get(Vector4i(cell.x, cell.y, outward.x, outward.y), 0)):
		return []
	var pane := Grid.units(Grid.window_meters)
	var thickness: float = size.x if outward.x != 0 else size.z
	var glass := MeshInstance3D.new()
	glass.name = "WindowInside"
	var mesh := BoxMesh.new()
	mesh.size = Vector3(pane if outward.x == 0 else 0.02, pane, pane if outward.y == 0 else 0.02)
	glass.mesh = mesh
	glass.material_override = _pane()
	glass.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var inward := -Vector3(outward.x, 0, outward.y)
	glass.position = Vector3(center.x * Grid.CELL, Grid.units(Grid.window_sill_meters) + pane / 2.0, center.y * Grid.CELL) + inward * (thickness / 2.0 + 0.008)
	glass.set_meta("out", Vector3(outward.x, 0, outward.y))
	parent.add_child(glass)
	var frame := MeshInstance3D.new() # o caixilho em volta do vidro
	var frame_box := BoxMesh.new()
	frame_box.size = Vector3(pane + 0.07 if outward.x == 0 else 0.012, pane + 0.07, pane + 0.07 if outward.y == 0 else 0.012)
	frame.mesh = frame_box
	frame.material_override = _material(Color("e8e2d4"), "wood")
	frame.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	frame.position = glass.position - inward * 0.006
	parent.add_child(frame)
	var sill := MeshInstance3D.new()
	var sill_box := BoxMesh.new()
	sill_box.size = Vector3(pane + 0.08 if outward.x == 0 else 0.07, 0.035, pane + 0.08 if outward.y == 0 else 0.07)
	sill.mesh = sill_box
	sill.material_override = _material(Color("e8e2d4"), "wood")
	sill.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	sill.position = Vector3(glass.position.x, Grid.units(Grid.window_sill_meters) - 0.0175, glass.position.z) + inward * 0.025
	parent.add_child(sill)
	return [glass, frame, sill]


func _pane() -> StandardMaterial3D:
	if _pane_material == null:
		_pane_material = StandardMaterial3D.new()
		_pane_material.albedo_color = Color("1d2733")
		_pane_material.roughness = 0.1
		_pane_material.emission_enabled = true
		_apply_daylight()
	return _pane_material


## #306: a luz do dia (0–1, do sol e do pôr do sol do motor, `day_cycle.daylight`) na janela de dentro: céu claro de dia, azul fundo à noite.
func set_daylight(light: float) -> void:
	light = snappedf(clampf(light, 0.0, 1.0), 0.01)
	if is_equal_approx(light, _daylight):
		return
	_daylight = light
	_apply_daylight()


func _apply_daylight() -> void:
	if _pane_material == null:
		return
	var light := maxf(_daylight, 0.0)
	_pane_material.emission = Color("0f1a33").lerp(Color("bcd9f2"), light)
	_pane_material.emission_energy_multiplier = 0.25 + 0.6 * light


## #1320: o feixe do sol pelas janelas do andar à vista. Só refaz as lâminas quando o sol anda, o andar muda ou a casa é outra.
func shine_windows(air: Dictionary) -> void:
	var strength: float = smoothstep(0.05, 0.5, float(air.light)) * (1.0 - smoothstep(0.45, 0.75, float(air.cover))) * 0.055 * smoothstep(0.25, 0.5, float(air.sun.y)) if Levels.on("rays") else 0.0
	var eye := get_viewport().get_camera_3d() if is_inside_tree() else null
	if eye != null and eye.global_position.y > global_position.y + (current_floor + 1) * Grid.floor_height():
		strength = 0.0 # vista de cima, sem telhado, o feixe boiaria sobre a parede cortada
	if strength <= 0.004 or _walls.is_empty():
		if _shafts != null:
			_shafts.shine(0.0, Color.WHITE)
		return
	var key := [current_floor, _walls.size(), _walls[0].node.get_instance_id(), snappedf(air.sun.x, 0.03), snappedf(air.sun.y, 0.03), snappedf(air.sun.z, 0.03)]
	if _shafts == null or not is_instance_valid(_shafts):
		_shafts = LightShafts.new()
		_shafts.name = "WindowShafts"
		add_child(_shafts)
		_shafts_key = []
	if key != _shafts_key:
		_shafts_key = key
		var panes: Array = []
		for wall in _walls:
			if int(wall.get("level", 0)) == current_floor and not (wall.get("panes", []) as Array).is_empty():
				var glass: MeshInstance3D = wall.panes[0]
				panes.append([_shafts.to_local(glass.global_position) if is_inside_tree() else glass.position, glass.get_meta("out"), Grid.units(Grid.window_meters), Grid.units(Grid.window_meters)])
		_shafts.through_windows(panes, air.sun)
	_shafts.shine(strength, Color(1.0, 0.94, 0.82).lerp(Color(1.0, 0.72, 0.42), float(air.golden)))


func window_count() -> int:
	var n := 0
	for wall in _walls:
		n += (wall.get("panes", []) as Array).size() / 3
	return n


## #227: a célula absoluta `cell` é parede na planta do motor? (o corpo que o motor põe numa parede não sai dela: o motor veda)
func is_wall_cell(cell: Vector2i, level: int = 0) -> bool:
	var plan: Dictionary = _plans.get(level, {})
	var local := cell - origin
	return plan.has(local) and WallPanels.is_wall(int(plan[local]))


## #237: a célula absoluta `cell` é da planta do motor naquele andar (parede ou piso)? Fora dela é rua, não a casa.
func covers(cell: Vector2i, level: int = 0) -> bool:
	return _plans.get(level, {}).has(cell - origin)


## #226/#229: o que o corpo do jogador toca no andar visível ao redor de `center` (células): [[Rect2, altura]].
func obstacles_near(center: Vector2, reach: float, level: int = -1) -> Array:
	var out: Array = []
	var area := Rect2(center - Vector2(reach, reach), Vector2(reach, reach) * 2.0)
	for rect: Rect2 in _panels.get(current_floor if level < 0 else level, []):
		if area.intersects(rect):
			out.append([rect, wall_height()])
	return out


## #538: a planta (células, absolutas) das peças do andar `level` em que o corpo do jogador bate: a mesa, a escrivaninha, a cama. Só as
## que ocupam a altura do corpo (do tornozelo, `STEP_M`, até `top` unidades acima do piso: a altura de quem anda): o tapete se pisa e a
## prateleira alta passa por cima da cabeça. A caixa é a da peça desenhada (os mesmos `_pieces` de `anchor_boxes`), não um tamanho solto.
const STEP_M := 0.12
func furniture_near(center: Vector2, reach: float, top: float, level: int = -1) -> Array:
	var out: Array = []
	var base := Grid.floor_height() * float(current_floor if level < 0 else level)
	var area := Rect2(center - Vector2(reach, reach), Vector2(reach, reach) * 2.0)
	for piece in _pieces:
		var node: Node3D = piece.node
		if not is_instance_valid(node) or not node.is_visible_in_tree():
			continue
		var box: AABB = piece.xf * piece.bounds
		if box.end.y < base + Grid.units(STEP_M) or box.position.y > base + top or box.position.y < base - Grid.units(0.5):
			continue
		var rect := Rect2(box.position.x / Grid.CELL, box.position.z / Grid.CELL, box.size.x / Grid.CELL, box.size.z / Grid.CELL)
		if area.intersects(rect):
			out.append(rect)
	for rect: Rect2 in _stair_sides(current_floor if level < 0 else level):
		if area.intersects(rect):
			out.append(rect)
	return out


const FACE_NEAR := 1.6 ## #260: se o olhar bate numa parede a menos disto (células), o corpo está "de nariz na parede"
const FACE_MAX := 8.0
const FACE_STEP := 0.1
const FACE_RAYS := 16


## #260: até onde (células, no máximo FACE_MAX) se vê em linha reta de `from` na direção `dir` antes de bater numa parede do andar visível.
func free_distance(from: Vector2, dir: Vector2) -> float:
	var rects: Array = _panels.get(current_floor, [])
	var t := 0.0
	while t < FACE_MAX:
		t += FACE_STEP
		var point := from + dir * t
		if _bounds.size != Vector2.ZERO and not _bounds.has_point(point):
			return t # a rua é de fora: olhar para dentro da casa é olhar até o limite dela
		for rect: Rect2 in rects:
			if rect.has_point(point):
				return t
	return FACE_MAX


## #260: para onde olhar ao entrar na casa: o olhar de agora fica se há espaço à frente; se bate na parede a menos de FACE_NEAR, vai para a direção mais livre
## (a mais perto do olhar entre as que têm ao menos 85% da maior distância: gira o menos possível). ZERO = não mexe.
func open_direction(from: Vector2, heading: Vector2) -> Vector2:
	if heading == Vector2.ZERO or free_distance(from, heading.normalized()) >= FACE_NEAR:
		return Vector2.ZERO
	var best := Vector2.ZERO
	var best_distance := 0.0
	var distances: Array = []
	for i in FACE_RAYS:
		var angle := TAU * float(i) / float(FACE_RAYS)
		var dir := Vector2(cos(angle), sin(angle))
		var distance := free_distance(from, dir)
		distances.append([dir, distance])
		best_distance = maxf(best_distance, distance)
	var closest := -2.0
	for entry in distances:
		if float(entry[1]) < best_distance * 0.85:
			continue
		var align: float = (entry[0] as Vector2).dot(heading.normalized())
		if align > closest:
			closest = align
			best = entry[0]
	return best


## #227: a caixa do andar visível no mundo (a câmera do jogador não sai dela) e as caixas dos painéis finos desse andar.
func floor_box() -> AABB:
	var base := position.y + stand_level() * Grid.floor_height()
	return AABB(Vector3(_bounds.position.x * Grid.CELL, base, _bounds.position.y * Grid.CELL),
		Vector3(_bounds.size.x * Grid.CELL, Grid.floor_height(), _bounds.size.y * Grid.CELL))


## #268: as caixas dos cômodos do andar visível (a planta do motor: o retângulo que cobre as células de cada um), no mesmo espaço de `floor_box`.
func room_boxes() -> Array:
	var out: Array = []
	var base := position.y + stand_level() * Grid.floor_height()
	for rect: Rect2 in _room_rects.get(roundi(stand_level()), []):
		out.append(AABB(Vector3(rect.position.x * Grid.CELL, base, rect.position.y * Grid.CELL), Vector3(rect.size.x * Grid.CELL, Grid.floor_height(), rect.size.y * Grid.CELL)))
	return out


## #722: o andar da casa em que o ponto (do mundo) está, ou -1 fora dela. O térreo fica no patamar do lote (#308), não na altura zero.
func level_at(at: Vector3) -> int:
	var level := floori((at.y - position.y) / Grid.floor_height() + 0.02)
	return level if covers(Grid.to_cell(at), level) else -1


## O piso debaixo do ponto (u), ou NAN fora da casa.
func floor_under(at: Vector3) -> float:
	var level := level_at(at)
	return position.y + level * Grid.floor_height() if level >= 0 else NAN


## O espaço livre do cômodo em volta do ponto, do piso ao forro (vazio fora da casa).
func room_at(at: Vector3) -> AABB:
	var level := level_at(at)
	if level < 0:
		return AABB()
	var cell := Grid.to_cell(at)
	var key := Vector3i(cell.x, level, cell.y)
	if not _spaces.has(key):
		var rooms: Dictionary = _room_cells.get(level, {})
		var mine: int = rooms.get(cell, 0)
		var base := position.y + level * Grid.floor_height()
		_spaces[key] = PowerRoom.space(PowerRoom.free_rect(cell, func(c: Vector2i) -> bool: return covers(c, level) and rooms.get(c, 0) == mine), base, base + wall_height())
	return _spaces[key]


## As paredes do andar do ponto a até `reach` (u) dele.
func panels_near(at: Vector3, reach: float) -> Array:
	var level := level_at(at)
	var area := Rect2(Vector2(at.x, at.z) - Vector2.ONE * reach, Vector2.ONE * reach * 2.0)
	return _level_walls(level).filter(func(box: AABB) -> bool: return area.intersects(Rect2(box.position.x, box.position.z, box.size.x, box.size.z)))


func _level_walls(level: int) -> Array:
	var base := position.y + level * Grid.floor_height()
	return _panels.get(level, []).map(func(rect: Rect2) -> AABB:
		return AABB(Vector3(rect.position.x * Grid.CELL, base, rect.position.y * Grid.CELL), Vector3(rect.size.x * Grid.CELL, wall_height(), rect.size.y * Grid.CELL)))


## Quantas paredes e lajes o som atravessa de um ponto ao outro; pelo vão da porta, nenhuma.
func walls_between(ear: Vector3, at: Vector3) -> int:
	var from := level_at(ear)
	var to := level_at(at)
	if from < 0 and to < 0:
		return 0
	var level := from if from >= 0 else to
	var flat := Vector3(at.x, ear.y, at.z) if from >= 0 else at
	var start := ear if from >= 0 else Vector3(ear.x, at.y, ear.z)
	var count := absi(from - to) if from >= 0 and to >= 0 else 0
	for box: AABB in _level_walls(level):
		if box.intersects_segment(start, flat) != null:
			count += 1
	return count


func wall_boxes() -> Array:
	var out: Array = []
	var base := position.y + stand_level() * Grid.floor_height()
	for rect: Rect2 in _panels.get(roundi(stand_level()), []):
		out.append(AABB(Vector3(rect.position.x * Grid.CELL, base, rect.position.y * Grid.CELL), Vector3(rect.size.x * Grid.CELL, wall_height(), rect.size.y * Grid.CELL)))
	return out


## Quem está no andar visível (posição fina em células) fora `except_id`: o corpo empurra de leve.
func people_near(center: Vector2, reach: float, except_id: int = -1) -> Array:
	var out: Array = []
	for id in occupant_nodes:
		var actor: Node3D = occupant_nodes[id]
		if id == except_id or not actor.visible:
			continue
		var at := Vector2(actor.position.x, actor.position.z) / Grid.CELL
		if at.distance_to(center) <= reach:
			out.append(at)
	return out


## #306: material compartilhado por cor e superfície (`planks`, `tiles`, `plaster`, `wood`: textura procedural em projeção triplanar no mundo, que
## emenda de uma célula para a outra); "" = cor lisa. A translucidez é por instância (`transparency`), então dividir o material não a mistura.
func _material(color: Color, surface: String = "") -> StandardMaterial3D:
	var key := "%s|%s" % [color.to_html(), surface]
	if _materials.has(key):
		return _materials[key]
	var material := surface_material(color, surface)
	_materials[key] = material
	return material


## #561: o material da casa (cor lisa ou textura de piso, tábua, reboco e madeira no espaço do mundo); estático para o pré-aquecimento
## compilar o mesmo tipo atrás da tela de entrada (a 1ª casa aberta compilava e gerava as texturas no quadro em que aparecia).
static func surface_material(color: Color, surface: String = "") -> StandardMaterial3D:
	var material := StandardMaterial3D.new()
	material.albedo_color = color
	material.roughness = 0.9
	match surface:
		"tiles":
			material.roughness = 0.35
			SurfaceTextures.apply(material, "tiles", 1.0, true)
		"planks":
			material.roughness = 0.7
			SurfaceTextures.apply(material, "planks", 1.0, true)
		"carpet": # #1369
			material.roughness = 1.0
			SurfaceTextures.apply(material, "fabric", 2.0, true)
		"plaster":
			SurfaceTextures.apply(material, "plaster", 0.8, true)
		"wood":
			material.roughness = 0.6
			SurfaceTextures.apply(material, "wood", 1.2, true)
	return material


func _clear() -> void:
	for id in occupant_nodes:
		_untell(id)
	object_points.clear()
	_use_slots.clear()
	_use_points.clear()
	_uses.clear()
	_footprints.clear()
	_beds.clear()
	_planned = false
	_walls.clear()
	_pieces.clear()
	_lamps.clear()
	_fx.clear()
	_piece_nodes.clear()
	_kind_nodes.clear()
	_food_state = {}
	_food_nodes = {}
	_wear_state = {}
	_wear_nodes = {}
	_line_colors = []
	_line_rack = null
	_in_use.clear()
	_in_use_key = ""
	_in_use_raw = null
	_lamp_level = -1.0
	_lit_key = ""
	_waiting.clear()
	_laid.clear()
	_wall_tones.clear()
	_info = {}
	_factory = null
	_lifts.clear()
	_panels.clear()
	_plans.clear()
	walls_by_level.clear()
	rooms_by_level.clear()
	_view_dir = Vector3.ZERO
	_immersive_applied = false
	_last_fade_at = Vector3(INF, INF, INF)
	_last_chest = Vector3(INF, INF, INF)
	for node in floor_nodes.values():
		node.free()
	floor_nodes.clear()
	for node in _flights.values() + [_well, _pit]:
		if node != null:
			node.free()
	_flights = {}
	_well = null
	_pit = null
	stairs = []
	_riders.clear()
	if roof != null:
		roof.free()
		roof = null
	if ceiling != null:
		ceiling.free()
		ceiling = null
	for actor in occupant_nodes.values():
		actor.free()
	occupant_nodes.clear()
	furniture = null # filho do térreo, já liberado com ele


## Andar visível = `level`: andares acima e o teto somem; só os ocupantes desse andar aparecem.
func set_floor(level: int) -> void:
	current_floor = clampi(level, 0, maxi(floor_count - 1, 0))
	_show_floors()
	if roof != null:
		roof.visible = false
	_apply_occupant_visibility()


## #227: o forro aparece só com o jogador dentro e a câmera abaixo dele; de cima (maquete ou câmera alta) some e a casa se vê aberta.
func update_ceiling(camera_y: float) -> void:
	if ceiling != null:
		_seen_from_above = not is_nan(climb_height) and camera_y > position.y + climb_height + Grid.units(2.4) # os olhos de quem está na casa ficam abaixo disto
		ceiling.visible = immersive and camera_y < position.y + ceiling.position.y # #308: a câmera vem em altura do mundo; a casa, no patamar do lote
		if _well != null:
			_well.visible = ceiling.visible and _top_drawn < floor_count - 1


const FADE_WALL_NEAR := 0.5 ## unidades: parede mais perto que isto da câmera some; some por inteiro e volta opaca até FADE_WALL_FAR
const FADE_WALL_FAR := 1.3
const FADE_LID_NEAR := 0.9 ## forro em volta da câmera: o círculo de baixo dela some, o resto fica
const FADE_LID_FAR := 1.8
const WALLS_CUT := 0 ## #260: o corte do The Sims: as paredes do lado da câmera ficam baixas (padrão)
const WALLS_UP := 1 ## paredes inteiras (translúcidas só onde tapam o corpo)
const WALLS_DOWN := 2 ## todas baixas
const WALL_MODE_TEXT := ["Paredes: cortadas do lado da câmera", "Paredes: inteiras", "Paredes: todas baixas"]
var wall_mode := WALLS_CUT
var _last_fade_at := Vector3(INF, INF, INF)
var _last_chest := Vector3(INF, INF, INF)
var also_seen: Node3D = null ## #665: quem conversa com o corpo: parede e móvel entre a câmera e ele também ficam translúcidos
var _last_also := Vector3.INF
const WALL_BETWEEN := 0.88 ## `transparency` da parede entre a câmera e o corpo
const CUT_BEHIND_COS := -0.35 ## #453: no corte, a parede fica inteira só se o ponto dela mais perto do corpo está atrás dele (cosseno corpo→parede × corpo→câmera abaixo disto)
const CUT_HYSTERESIS := 0.12 ## e a parede que já caiu só volta inteira com esta folga a mais (andar rente a ela não a faz piscar)
const CUT_LEAN := 1.0 ## unidades: no corte, a distância de lado até a parede conta como no mínimo isto (rente a ela, o lado em que está decide)
const FIRST_PERSON_REACH := 0.5 ## unidades: câmera a menos disto do corpo (no plano) é o olho dele: nada se corta


## #260: V troca o modo das paredes (cortadas, inteiras, baixas); devolve o novo modo.
func cycle_wall_mode() -> int:
	wall_mode = (wall_mode + 1) % WALL_MODE_TEXT.size()
	_last_fade_at = Vector3(INF, INF, INF) # refaz já, mesmo com a câmera parada
	return wall_mode


## Esta parede (`wall` de `_walls`, no espaço da casa) fica baixa agora? No corte (#453, o corte de cômodo do The Sims), só fica inteira a parede que está
## ATRÁS do corpo visto da câmera (o fundo e o trecho das laterais além dele): a do lado da câmera e a lateral até a altura do corpo caem. `was_low` dá a folga
## (`CUT_HYSTERESIS`) que evita a parede piscar com o corpo andando rente a ela. Fora da vista de dentro (sem corpo adotado) ou com o olho no corpo (1ª pessoa), nenhuma.
func wall_is_low(at: Vector3, chest: Vector3, wall: Dictionary, was_low: bool = false) -> bool:
	if wall_mode == WALLS_DOWN:
		return true
	if wall_mode == WALLS_UP or chest == Vector3.INF:
		return false
	var side := _cut_cos(at, chest, wall)
	if is_nan(side):
		return false
	if _cut_room.size != Vector2.ZERO and int(wall.get("level", -1)) == current_floor and not _edges_room(wall, _cut_room):
		return true
	return side > CUT_BEHIND_COS - (CUT_HYSTERESIS if was_low else 0.0)


## #517: o cômodo do corpo (planta em unidades; vazio na casa de um cômodo só, que não tem vizinho). A parede de pé é a dele: a do cômodo vizinho, vista
## por cima da parede do fundo, tapava até metade da tela numa casa de cômodos de 3 m.
var _cut_room := Rect2()
const ROOM_EDGE := 0.2 ## unidades: a parede do cômodo fica a até isto da caixa dele (painel no meio da aresta)
const ROOM_SHARE := 0.4 ## e corre ao lado dele por mais que isto (a do vizinho só encosta a ponta)


func _room_of(chest: Vector3) -> Rect2:
	var rooms := room_boxes()
	if chest == Vector3.INF or rooms.size() < 2:
		return Rect2()
	var room := InteriorCamera.focus(chest, [-1, rooms[0], rooms[0], [], true, rooms])
	return Rect2(room.position.x, room.position.z, room.size.x, room.size.z)


static func _edges_room(wall: Dictionary, room: Rect2) -> bool:
	var node: Node3D = wall.node
	var size: Vector3 = (wall.mesh as BoxMesh).size
	var plan := Rect2(node.position.x - size.x * 0.5, node.position.z - size.z * 0.5, size.x, size.z)
	var shared := plan.intersection(room.grow(ROOM_EDGE))
	return maxf(shared.size.x, shared.size.y) > ROOM_SHARE


## #453: cosseno (no plano do chão) entre corpo→câmera e corpo→ponto da parede mais perto dele, com a componente pela espessura da parede de no
## mínimo `CUT_LEAN` (e o sinal do lado em que ela está): rente à parede, o lado dela decide, não o deslocamento ao longo dela (a parede em que o
## corpo encosta pelas costas segue inteira de ponta a ponta; a do lado da câmera cai). NAN com a câmera no corpo (1ª pessoa).
static func _cut_cos(at: Vector3, chest: Vector3, wall: Dictionary) -> float:
	var to_cam := Vector2(at.x - chest.x, at.z - chest.z)
	if to_cam.length() < FIRST_PERSON_REACH:
		return NAN
	var node: Node3D = wall.node
	var half: Vector3 = (wall.mesh as BoxMesh).size * 0.5
	var thin := 0 if half.x < half.z else 2 # o eixo da espessura (painel fino alinhado à grade)
	var body_off: float = chest[thin] - node.position[thin]
	var near := _nearest_on(wall, chest)
	var to_wall := Vector2(near.x - chest.x, near.z - chest.z)
	var across: float = -signf(body_off) * maxf(absf(body_off), CUT_LEAN)
	if thin == 0:
		to_wall.x = across
	else:
		to_wall.y = across
	return to_cam.normalized().dot(to_wall.normalized())


func _set_wall_low(wall: Dictionary, low: bool) -> void:
	if bool(wall.get("low", false)) == low:
		return
	wall["low"] = low
	var node: MeshInstance3D = wall.node
	var box: BoxMesh = wall.mesh
	var height := cutaway_height() if low else wall_height()
	box.size = Vector3(box.size.x, height, box.size.z)
	node.position = Vector3(node.position.x, height / 2.0, node.position.z)
	_show_panes(wall, not low)


## #306: o vidro e o peitoril da janela seguem a parede: somem com ela baixa e ficam tão translúcidos quanto ela.
func _show_panes(wall: Dictionary, shown: bool) -> void:
	for pane in wall.get("panes", []):
		if is_instance_valid(pane):
			(pane as Node3D).visible = shown


func _wall_fade(wall: Dictionary, fade: float) -> void:
	(wall.node as GeometryInstance3D).transparency = fade
	var trim: Variant = wall.get("trim")
	if trim is GeometryInstance3D and is_instance_valid(trim):
		(trim as GeometryInstance3D).transparency = fade
	for pane in wall.get("panes", []):
		if is_instance_valid(pane):
			(pane as GeometryInstance3D).transparency = fade


## #227: com a câmera do jogador dentro da casa, paredes e forro perto dela ficam translúcidos (nada opaco tampa a tela); fora, tudo opaco.
func update_near(camera_pos: Vector3) -> void:
	if not immersive:
		if _last_fade_at.x != INF:
			_last_fade_at = Vector3(INF, INF, INF)
			_last_chest = Vector3(INF, INF, INF)
			_set_fade(_walls, 1.0)
			for wall in _walls:
				if bool(wall.get("low", false)) and not wall.get("lintel", false):
					_set_wall_low(wall, false) # #260: saiu da vista de dentro: o corte de maquete volta a mandar
			for piece in _pieces:
				piece.fade = 0.0
				for mesh in piece.meshes:
					if is_instance_valid(mesh):
						(mesh as GeometryInstance3D).transparency = 0.0
			if ceiling != null:
				for lid in ceiling.get_children():
					(lid as GeometryInstance3D).transparency = 0.0
		return
	var at := to_local(camera_pos)
	var chest := Vector3.INF # #249: o peito do corpo adotado: a parede entre a câmera e ele fica translúcida (a rua e a casa se veem dos dois lados)
	if _adopted != null and is_instance_valid(_adopted) and _adopted.is_inside_tree():
		chest = to_local(_adopted.global_position) + Vector3(0, wall_height() * 0.55, 0)
	var feet := chest - Vector3(0, wall_height() * 0.5, 0) if chest != Vector3.INF else Vector3.INF
	var also := Vector3.INF
	if chest != Vector3.INF and is_instance_valid(also_seen) and also_seen.is_inside_tree():
		also = to_local(also_seen.global_position) + Vector3(0, wall_height() * 0.55, 0)
	var also_feet := also - Vector3(0, wall_height() * 0.5, 0) if also != Vector3.INF else Vector3.INF
	var same_also: bool = also == _last_also or (also != Vector3.INF and _last_also != Vector3.INF and also.distance_to(_last_also) < 0.01)
	var same_chest: bool = (chest == Vector3.INF and _last_chest == Vector3.INF) \
		or (chest != Vector3.INF and _last_chest != Vector3.INF and _last_chest.distance_to(chest) < 0.01)
	if same_chest and same_also and _last_fade_at.distance_to(at) < 0.01:
		return
	_last_fade_at = at
	_last_chest = chest
	_cut_room = _room_of(chest)
	_last_also = also
	for wall in _walls:
		var node: MeshInstance3D = wall.node
		if wall.get("lintel", false):
			node.visible = not wall_is_low(at, chest, wall) and not _lintel_at_lens(at, node, wall) # a verga some onde a parede foi cortada (#260) e rente à lente (#655)
			var lintel: Vector3 = (wall.mesh as BoxMesh).size * 0.5
			_wall_fade(wall, WALL_BETWEEN if also != Vector3.INF and _segment_hits_box(at, also, node.position, lintel) else 0.0) # #665: a da porta entre a câmera e quem conversa, do outro lado dela
			continue
		var low := wall_is_low(at, chest, wall, bool(wall.get("low", false))) # #268: a parede comprida conta pelo ponto mais perto do corpo, não pelo centro
		_set_wall_low(wall, low)
		var half: Vector3 = (wall.mesh as BoxMesh).size * 0.5
		if low: # baixa e opaca: lê-se a planta e vê-se por cima; #453: só translúcida se ainda tapa os pés do corpo encostado nela
			_wall_fade(wall, WALL_BETWEEN if (feet != Vector3.INF and _segment_hits_box(at, feet, node.position, half))
				or (also != Vector3.INF and _segment_hits_box(at, also_feet, node.position, half)) else 0.0)
			continue
		var closest := Vector3(clampf(at.x, node.position.x - half.x, node.position.x + half.x), clampf(at.y, node.position.y - half.y, node.position.y + half.y),
			clampf(at.z, node.position.z - half.z, node.position.z + half.z))
		var fade := 1.0 - smoothstep(FADE_WALL_NEAR, FADE_WALL_FAR, closest.distance_to(at))
		if chest != Vector3.INF and (_segment_hits_box(at, chest, node.position, half) or _segment_hits_box(at, feet, node.position, half)):
			fade = maxf(fade, WALL_BETWEEN) # entre a câmera e o corpo: translúcida (não some: ainda se lê a planta)
		if also != Vector3.INF and (_segment_hits_box(at, also, node.position, half) or _segment_hits_box(at, also_feet, node.position, half)):
			fade = maxf(fade, WALL_BETWEEN)
		if chest != Vector3.INF:
			fade = maxf(fade, WALL_BETWEEN * _camera_side(at, chest, node.position))
		_wall_fade(wall, fade)
	_fade_pieces(at, chest, also)
	if ceiling != null:
		for lid in ceiling.get_children():
			var node := lid as MeshInstance3D
			var flat := Vector2(node.position.x - at.x, node.position.z - at.z).length()
			node.transparency = 1.0 - smoothstep(FADE_LID_NEAR, FADE_LID_FAR, flat)


const LINTEL_NEAR := 0.3 ## #655: unidades: a verga mais perto que isto da câmera some (quem entra em casa passa a câmera pelo vão da porta)


## A câmera toca a verga? A que já sumiu só volta com um terço a mais de distância (não pisca no limite).
static func _lintel_at_lens(at: Vector3, node: MeshInstance3D, wall: Dictionary) -> bool:
	var half: Vector3 = (wall.mesh as BoxMesh).size * 0.5
	var near := LINTEL_NEAR if node.visible else LINTEL_NEAR * 1.33
	return AABB(node.position - half, half * 2.0).grow(near).has_point(at)


const CUT_COS_FAR := -0.2 ## #250: parede do lado da câmera (cosseno do ângulo corpo→parede × corpo→câmera): a partir daqui começa a recortar
const CUT_COS_NEAR := 0.45 ## e daqui fica inteira translúcida (o corte de cômodo do The Sims: a vista entra por cima da parede de perto)


## #268: o ponto da parede (no plano do chão) mais perto do corpo `chest`; sem corpo, o centro.
static func _nearest_on(wall: Dictionary, chest: Vector3) -> Vector3:
	var node: MeshInstance3D = wall.node
	if chest == Vector3.INF:
		return node.position
	var half: Vector3 = (wall.mesh as BoxMesh).size * 0.5
	return Vector3(clampf(chest.x, node.position.x - half.x, node.position.x + half.x), node.position.y, clampf(chest.z, node.position.z - half.z, node.position.z + half.z))



## 0..1: quanto a parede em `wall` está do lado da câmera `at` em relação ao corpo `chest` (no plano do chão).
static func _camera_side(at: Vector3, chest: Vector3, wall: Vector3) -> float:
	var to_cam := Vector2(at.x - chest.x, at.z - chest.z)
	var to_wall := Vector2(wall.x - chest.x, wall.z - chest.z)
	if to_cam.length() < 0.01 or to_wall.length() < 0.01:
		return 0.0
	return smoothstep(CUT_COS_FAR, CUT_COS_NEAR, to_cam.normalized().dot(to_wall.normalized()))


## #250: móvel entre a câmera e o corpo (ou colado na câmera) fica translúcido como a parede; nada opaco cobre a tela.
func _fade_pieces(at: Vector3, chest: Vector3, also: Vector3 = Vector3.INF) -> void:
	for piece in _pieces:
		var node: Node3D = piece.node
		if not is_instance_valid(node):
			continue
		var inverse: Transform3D = (piece.xf as Transform3D).affine_inverse()
		var box: AABB = piece.bounds
		var local_at := inverse * at
		var closest := Vector3(clampf(local_at.x, box.position.x, box.end.x), clampf(local_at.y, box.position.y, box.end.y), clampf(local_at.z, box.position.z, box.end.z))
		var fade := 1.0 - smoothstep(FADE_WALL_NEAR, FADE_WALL_FAR, ((piece.xf as Transform3D) * closest).distance_to(at))
		if (chest != Vector3.INF and box.intersects_segment(local_at, inverse * chest) != null) or (also != Vector3.INF and box.intersects_segment(local_at, inverse * also) != null):
			fade = maxf(fade, WALL_BETWEEN)
		if absf(fade - float(piece.fade)) > 0.01:
			piece.fade = fade
			for mesh in piece.meshes:
				if is_instance_valid(mesh):
					(mesh as GeometryInstance3D).transparency = fade


## O segmento `a`→`b` cruza a caixa de centro `center` e meia-medida `half`? (teste de lajes)
static func _segment_hits_box(a: Vector3, b: Vector3, center: Vector3, half: Vector3) -> bool:
	var d := b - a
	var t0 := 0.0
	var t1 := 1.0
	for axis in 3:
		var lo: float = center[axis] - half[axis]
		var hi: float = center[axis] + half[axis]
		if absf(d[axis]) < 0.000001:
			if a[axis] < lo or a[axis] > hi:
				return false
			continue
		var ta: float = (lo - a[axis]) / d[axis]
		var tb: float = (hi - a[axis]) / d[axis]
		t0 = maxf(t0, minf(ta, tb))
		t1 = minf(t1, maxf(ta, tb))
		if t0 > t1:
			return false
	return true


## #453: as paredes opacas agora (transparência < 0,5, visíveis), cada uma como caixa no mundo com a altura que tem (baixa ou inteira).
func opaque_wall_boxes() -> Array:
	var out: Array = []
	for wall in _walls:
		var node: MeshInstance3D = wall.node
		if not is_instance_valid(node) or not node.is_visible_in_tree() or node.transparency >= 0.5:
			continue
		var size: Vector3 = (wall.mesh as BoxMesh).size
		out.append(node.global_transform * AABB(-size * 0.5, size))
	return out


## #453: o segmento `a`→`b` (mundo) cruza parede opaca?
func opaque_between(a: Vector3, b: Vector3) -> bool:
	for box: AABB in opaque_wall_boxes():
		if _segment_hits_box(a, b, box.get_center(), box.size * 0.5):
			return true
	return false


## #453: fração da tela em que o primeiro obstáculo antes do chão do andar é parede opaca (amostra de `cols`×`rows` raios do frustum da
## câmera `camera`, campo vertical `fov_deg`, proporção `aspect`). A medida do critério "a parede nunca cobre a maior parte da tela".
func opaque_cover(camera: Transform3D, fov_deg: float, aspect: float, cols: int = 32, rows: int = 18) -> float:
	var boxes := opaque_wall_boxes()
	var floor_y := global_position.y + current_floor * Grid.floor_height()
	var tan_v := tan(deg_to_rad(fov_deg) * 0.5)
	var covered := 0
	for row in rows:
		for col in cols:
			var u := ((col + 0.5) / cols * 2.0 - 1.0) * tan_v * aspect
			var v := (1.0 - (row + 0.5) / rows * 2.0) * tan_v
			var dir := (camera.basis * Vector3(u, v, -1.0)).normalized()
			var far := camera.origin + dir * 60.0
			if dir.y < -0.0001:
				far = camera.origin + dir * minf(60.0, (floor_y - camera.origin.y) / dir.y)
			for box: AABB in boxes:
				if _segment_hits_box(camera.origin, far, box.get_center(), box.size * 0.5):
					covered += 1
					break
	return float(covered) / float(cols * rows)


func _set_fade(walls: Array, opacity: float) -> void:
	for wall in walls:
		_wall_fade(wall, 1.0 - opacity)


## #227/#249: o corpo do jogador anda pela planta do prédio no mundo; a casa em foco ADOTA o boneco dele (o mesmo da rua, a mesma
## instância: nenhuma figura nova, nenhuma troca de roupa, escala ou câmera) e o põe no andar `level`. O motor continua dizendo onde ele está.
## O boneco segue filho do mundo e movido por ele; a casa só mexe na altura e nunca o libera (`free`).
var guided_id := -1
var _adopted: Node3D = null
var _guided_use: Dictionary = {} ## #678: a peça que o corpo do jogador usa (`_use_of`)


func guide_body(id: int, from_actor: Node3D, level: int) -> Node3D:
	if guided_id >= 0 and guided_id != id:
		release_guided()
	guided_id = id
	_adopted = from_actor
	from_actor.driven = true
	from_actor.house_near = _around_guided # #678
	from_actor.house_around = _around_person # #1188
	from_actor.set_self(true)
	from_actor.show_if(true)
	place_guided(level)
	return from_actor


## #261: trocou de corpo (G) com a casa em foco: a figura do outro morador, que a casa desenhava como ocupante, vira o corpo adotado (a mesma instância do mundo): sem ela
## a casa não sabe onde o corpo está (as paredes do lado da câmera não baixam e o corpo novo fica atrás de parede).
func adopt_switched(id: int, actor: Node3D, level: int) -> void:
	if occupant_nodes.has(id):
		_untell(id)
		occupant_nodes[id].free()
		occupant_nodes.erase(id)
	guide_body(id, actor, level)


## O corpo adotado volta a ser só do mundo: ao chão de onde ele está (a altura que a casa deu some com ela).
func release_guided() -> void:
	if _adopted != null and is_instance_valid(_adopted):
		_set_height(_adopted, Grid.lift_at(_adopted.position.x, _adopted.position.z)) # #1243: o da casa já não serve na encosta
		_adopted.house_near = Callable()
		_adopted.house_around = Callable()
		_adopted.forget_near()
	_adopted = null
	guided_id = -1


func place_guided(level: int) -> void:
	if _adopted == null or not is_instance_valid(_adopted):
		return
	_set_height(_adopted, position.y + (climb_height if not is_nan(climb_height) else level * Grid.floor_height()))
	_adopted.set_meta("floor", level)


## Altura do boneco (e a que a interpolação do passo usa): subir a escada muda só o y.
func _set_height(actor: Node3D, height: float) -> void:
	actor.position.y = height
	actor._from.y = height
	actor._to.y = height


## #1460: quem apanha, ou vê, dentro de casa reage como na rua: o retrato da casa não traz a briga, o do mundo sim.
func _on_observed(id: int) -> void:
	var actor = occupant_nodes.get(id)
	var npc = figure_context.store.npcs.get(id)
	if actor == null or npc == null:
		return
	var obs: Dictionary = npc.get("obs", {})
	if String(obs.get("combat", "")) == "" and actor.combat_reaction == "":
		return
	var people := occupant_nodes.duplicate()
	if _adopted != null and is_instance_valid(_adopted):
		people[int(_adopted.npc_id)] = _adopted
	CombatPose.tell(actor, obs, people)


var left_at: Dictionary = {} ## #1460: id -> onde estava, nesta casa, quem acabou de sair dela: o boneco da rua segue dali


## Abalada por um golpe, a pessoa vai correndo (ou andando, na volta ao posto) de uma célula à outra. Falso para quem não está abalado e para o que não é um passo.
func _runs_to(actor, id: int, to: Vector3) -> bool:
	var store = figure_context.get("store")
	if store == null or actor.routed or actor.position.distance_to(to) > Grid.CELL * 3.0 or not _same_level(actor, to):
		return false
	var obs: Dictionary = store.npcs.get(id, {}).get("obs", {})
	if String(obs.get("combat", "")) == "":
		return false
	var hurry := CombatPose.hurry(obs) # quem volta ao posto depois do susto anda; quem foge ou acode corre
	if not actor.is_moving() or actor._to.distance_to(to) > 0.02:
		actor.glide_to(to, pace_seconds.call(id, actor.position, to) * hurry)
	return true


func set_occupants(occupants: Array) -> void:
	left_at.clear()
	_occupants = occupants
	var store = figure_context.get("store")
	if store != null and not store.npc_observed.is_connected(_on_observed):
		store.npc_observed.connect(_on_observed)
	var wanted := {}
	var rank := _use_ranks(occupants)
	var bodies: Array = [] # #320: caídos e quem acode, postos depois de todos (quem acode se ajoelha ao lado de quem caiu)
	for occupant in occupants:
		var id: int = int(occupant.npc.value) if occupant.npc is Dictionary else int(occupant.npc)
		wanted[id] = occupant
		if id == guided_id:
			if _adopted != null and is_instance_valid(_adopted):
				_guided_use = _use_of(occupant, id, -1 if occupant.get("action") == null else int(occupant.action), _floor_of(occupant), rank)
				_adopted.forget_near()
				_apply_thought(_adopted, occupant) # #271: o balão do corpo do jogador também vem do motor
				if _adopted.has_method("apply_outfit"):
					_adopted.apply_outfit(occupant.get("outfit")) # #316: a roupa que o corpo do jogador veste (trocou no guarda-roupa: muda aqui)
			continue # #249: é o corpo do jogador, adotado: já é a figura do mundo, a casa não faz outra
		var cell: Vector2i = origin + Vector2i(int(occupant.localCell.x), int(occupant.localCell.y))
		var level: int = int(occupant.floor.value) if occupant.floor is Dictionary else int(occupant.floor)
		var action: int = -1 if occupant.get("action") == null else int(occupant.action)
		var use := _use_of(occupant, id, action, level, rank)
		var body := _body_of(occupant)
		if not body.is_empty(): # #320: o corpo caído ou ajoelhado manda na pose (não há peça em uso)
			use = {"active": false, "position": Vector3.ZERO, "facing": 0.0, "pose": body.pose, "object": ""}
		var actor = occupant_nodes.get(id)
		var fresh: bool = actor == null
		if actor == null:
			actor = NpcFigure.create(self, id, cell, action, _labels, WorldStore.look_of(occupant.get("appearance")), figure_context)
			actor.house_around = _around_person # #1188
			actor.on_hills = false # #308: a casa já está no patamar do lote; dentro dela o chão é o piso
			actor.position = Grid.flat(cell)
			actor.set_detail(true) # #315: dentro da casa o corpo é o de perto (joelhos, cotovelos, rosto): sentar, deitar e as mãos no móvel
			occupant_nodes[id] = actor
		elif actor.spec.is_empty(): # o dado do motor chegou depois do boneco
			NpcFigure.dress(actor, id, figure_context)
		actor.apply_outfit(occupant.get("outfit")) # #316: a peça vestida, suja ou surrada; o fim do uso "dress" troca o tipo e a cor na hora
		var entering: bool = actor.use_pose != String(use.pose)
		if actor.action != action or actor.use_pose != String(use.pose):
			actor.set_action(action, _labels, String(use.pose))
		if use.active and actor.base_pose() == "work" and actor._tool_kind != "" and not actor.driven:
			use.position += _step_aside(actor, level, use)
		actor.enable_bed(not use.active) # a cama do catálogo substitui a do NPC
		actor.use_boxes = anchor_boxes(use.position, use.facing) if use.active else [] # #589: senta, deita e se apoia no que a peça mede
		_apply_thought(actor, occupant)
		if body.is_empty() and not fresh and _rides(actor, id, level): # #182
			actor.rest_yaw = NAN
			actor.set_meta("floor", level)
			continue
		_riders.erase(id)
		if actor.driven: # #226: o corpo do jogador anda pela posição fina (colisão nos painéis); a célula do motor só corrige o andar
			actor.position.y = level * Grid.floor_height()
		elif not body.is_empty():
			bodies.append([actor, body, Grid.flat(cell, level * Grid.floor_height()), fresh, entering])
		else:
			var arriving: bool = use.active and not fresh and is_nan(actor.rest_yaw) and actor.position.distance_to(use.position) < 2.5 and _same_level(actor, use.position)
			# #627: ainda a caminho da mesma peça (o retrato da casa chegou de novo no meio da ida): segue andando, não aparece nela
			var on_the_way: bool = use.active and actor.is_moving() and actor._to.distance_to(use.position) < 0.02
			if arriving: # #315: entra no uso andando até a peça; ao parar vira para onde ela manda e a pose mistura (sentar, deitar)
				actor.glide_to(use.position, pace_seconds.call(id, actor.position, use.position))
			elif not on_the_way and not use.active and not fresh and _runs_to(actor, id, Grid.flat(cell, level * Grid.floor_height())):
				pass # #1460: quem foge ou acode corre até a célula nova, não aparece nela
			elif not on_the_way:
				actor.place(use.position if use.active else Grid.flat(cell, level * Grid.floor_height()))
				actor.rotation.y = use.facing if use.active else actor.rotation.y
			actor.rest_yaw = use.facing if use.active else NAN
			if actor.has_meta("fell_at"): # levantou-se: se cair de novo, mesmo ali, procura lugar outra vez
				actor.remove_meta("fell_at")
			_fit_work(actor, cell, level, use)
			_apply_social(actor, occupant.get("social"))
		actor.set_meta("floor", level)
	bodies.sort_custom(func(a, b): return String(a[1].pose) == "fallen" and String(b[1].pose) != "fallen") # quem caiu primeiro: quem acode mira nele
	for entry in bodies:
		_place_body(entry[0], entry[1], entry[2], entry[3], entry[4])
	for id in occupant_nodes.keys():
		if not wanted.has(id):
			_untell(id)
			left_at[id] = occupant_nodes[id].position
			occupant_nodes[id].free()
			occupant_nodes.erase(id)
	_apply_occupant_visibility()


## #673: dentro da casa a regra é a da rua: quem trabalha com ferramenta sem peça própria vira (ou dá um passo na célula) para o golpe não
## entrar em parede nem móvel; na peça do ofício (a bigorna, a bancada) o lugar e o rumo são os dela: o arco encurta, ou a ferramenta fica de lado, se a parede ou o móvel
## vizinho está perto (#678).
func _fit_work(actor, cell: Vector2i, level: int, use: Dictionary) -> void:
	actor.work_yaw = NAN
	actor.work_arc = SwingRoom.FULL
	if actor.base_pose() != "work" or actor._tool_kind == "":
		return
	var here := Vector2(actor.spot().x, actor.spot().z)
	if use.active and actor.is_moving():
		here = Vector2(actor._to.x, actor._to.z)
	var rects := _obstacles(here, actor.body_top(), level, use)
	if rects.is_empty():
		return
	if use.active:
		actor.work_yaw = actor.rest_yaw # só levanta a ferramenta depois de chegar e virar
		actor.work_arc = SwingRoom.arc_at(actor.swing(), here, actor.rest_yaw, actor.scale.x, rects)
		return
	var stance := SwingRoom.stance(actor.swing(), here, wrapf(actor.npc_id * 2.4, -PI, PI), actor.scale.x, rects, SwingRoom.steps_of(cell))
	actor.work_yaw = stance.yaw
	actor.work_arc = stance.arc
	actor.place(Vector3(stance.spot.x, actor.spot().y, stance.spot.y))


## #678: na peça do ofício encostada num canto, o passo de lado (poucos centímetros, ainda de frente para ela) em que o golpe maior cabe.
const ASIDE: Array[float] = [0.0, 0.06, -0.06, 0.12, -0.12]
func _step_aside(actor, level: int, use: Dictionary) -> Vector3:
	var here := Vector2(use.position.x, use.position.z)
	var rects := _obstacles(here, actor.body_top(), level, use)
	var side := Vector2(cos(use.facing), -sin(use.facing))
	var best := 0.0
	var best_arc := SwingRoom.HANDS + 1
	for step in ASIDE:
		var at := here + side * step
		var arc := SwingRoom.arc_at(actor.swing(), at, use.facing, actor.scale.x, rects)
		if arc < best_arc and (step == 0.0 or not SwingRoom.hits(SwingRoom.BODY, at, use.facing, actor.scale.x, rects)):
			best = step
			best_arc = arc
	return Vector3(side.x, 0.0, side.y) * best


## #678: as paredes e os móveis do andar `level` em volta de `here`, menos a peça em uso (`use`): nela a ferramenta bate de propósito.
func _obstacles(here: Vector2, top: float, level: int, use: Dictionary) -> Array[Rect2]:
	var near := Rect2(here - Vector2(1.5, 1.5), Vector2(3, 3))
	var rects: Array[Rect2] = []
	for rect: Rect2 in _panels.get(level, []):
		if near.intersects(rect):
			rects.append(rect)
	for rect: Rect2 in furniture_near(here, 1.5, top, level):
		if not (use.get("active", false) and rect.grow(0.01).has_point(Vector2(use.base.x, use.base.z))):
			rects.append(rect)
	return rects


## #678: o mesmo em volta do corpo do jogador na casa em foco, no chão do mundo (ele segue filho do mundo).
func _around_guided(at: Vector2) -> Array[Rect2]:
	var shift := Vector2(global_position.x, global_position.z)
	var rects := _obstacles(at - shift, _adopted.body_top(), int(_adopted.get_meta("floor", 0)), _guided_use)
	for i in rects.size():
		rects[i].position += shift
	return rects


## #1188: em volta da pessoa `who`, no andar dela e no chão em que ela se move (o morador é da casa, o corpo do jogador é do mundo): as paredes, os
## móveis e quem mais está ali, para a carga que ela pousa.
const SET_DOWN_REACH := 3.0
func _around_person(who) -> Dictionary:
	var level := int(who.get_meta("floor", 0))
	var shift := Vector2(global_position.x, global_position.z) if who == _adopted else Vector2.ZERO
	var here := Vector2(who.position.x, who.position.z) - shift
	var walls: Array[Rect2] = []
	var things: Array[Rect2] = []
	for entry in obstacles_near(here, SET_DOWN_REACH, level):
		walls.append(entry[0])
	for rect: Rect2 in furniture_near(here, SET_DOWN_REACH, who.body_top(), level):
		things.append(rect)
	for id in occupant_nodes:
		var other = occupant_nodes[id]
		if other != who and int(other.get_meta("floor", 0)) == level:
			things.append_array(LoadSpot.taken_by(other))
	if _adopted != null and is_instance_valid(_adopted) and _adopted != who and int(_adopted.get_meta("floor", 0)) == level:
		for rect in LoadSpot.taken_by(_adopted):
			things.append(Rect2(rect.position - Vector2(global_position.x, global_position.z), rect.size))
	if shift != Vector2.ZERO:
		for list: Array[Rect2] in [walls, things]:
			for i in list.size():
				list[i].position += shift
	return {"walls": walls, "things": things}


## #589: as peças perto do lugar do uso `at` (local da casa, no chão do andar) medidas no referencial dele (giro `yaw`, +z à frente de quem
## usa), em metros (use_anchor.gd): a altura do assento, o topo da cama, a face do fogão vêm do modelo desenhado, não de constante solta.
func anchor_boxes(at: Vector3, yaw: float) -> Array:
	var near: Array = []
	for piece in _pieces:
		var node: Node3D = piece.node
		if not is_instance_valid(node) or not node.is_visible_in_tree():
			continue
		var box: AABB = piece.xf * piece.bounds
		if absf(box.position.y - at.y) > 0.5:
			continue # outro andar
		var center := box.get_center()
		if Vector2(center.x - at.x, center.z - at.z).length() <= Vector2(box.size.x, box.size.z).length() * 0.5 + ANCHOR_REACH:
			near.append(node)
	return UseAnchor.measure(near, global_transform * Transform3D(Basis(Vector3.UP, yaw), at), Grid.cell_meters)


## #306: as peças em uso agora, como o motor diz (`inUse`: [{piece, use}], o índice da peça na mobília, como em `lights`; só a fase de fazer). O
## efeito da peça (vapor, fumaça, tela acesa) liga só enquanto ela está na lista; a peça que sai dela solta a partícula discreta de "terminou" no
## lugar do uso. A primeira lista depois de montar a casa é a base (nada "termina" ao entrar). `null` = nada dito ainda: tudo apagado.
func set_in_use(entries: Variant) -> void:
	if _in_use_key != "" and is_same(entries, _in_use_raw):
		return # chamado a cada quadro: a mesma lista do store (sem delta novo) não refaz nada
	_in_use_raw = entries
	var now := {}
	if entries is Array:
		for entry in entries:
			if entry is Dictionary:
				now[int(entry.get("piece", -1))] = String(entry.get("use", ""))
	var keys := now.keys()
	keys.sort()
	var key := JSON.stringify(keys.map(func(k): return "%d:%s" % [k, now[k]]))
	if key == _in_use_key:
		return
	var first := _in_use_key == ""
	_in_use_key = key
	if not first:
		for piece in _in_use:
			if not now.has(piece) and _piece_nodes.has(piece) and is_instance_valid(_piece_nodes[piece]):
				var node: Node3D = _piece_nodes[piece]
				sparkle(to_local(node.global_position) + Vector3(0, Grid.units(1.0), 0) if node.is_inside_tree() else node.position)
	_in_use = now
	for piece in _piece_nodes:
		var node: Node3D = _piece_nodes[piece]
		if is_instance_valid(node) and node.has_meta("fx"):
			UseFx.set_active(node.get_meta("fx"), now.has(piece) and _wear_state.get(piece) != HomeWearMarks.BROKEN) # #424: a peça quebrada não solta o efeito (o chuveiro queimado: banho frio, sem vapor)


## #322: a comida da casa que o motor diz (`food` da ficha de um morador desta casa, os avisos dela e a hora do mundo): o prato passando ou estragado
## (com moscas), o saco de lixo depois de jogar comida fora e a geladeira apagada sem luz. Chamado quando a ficha é relida; o mesmo estado não refaz nada.
func set_food(food: Variant, notices: Variant, now_ms: float) -> void:
	var wear := HomeWearMarks.state_of(food) # #424: o móvel gasto ou quebrado pelo uso
	if wear != _wear_state:
		_wear_state = wear
		_wear_nodes = HomeWearMarks.apply(wear, _piece_nodes, _wear_nodes)
		for piece in _piece_nodes:
			var node: Node3D = _piece_nodes[piece]
			if is_instance_valid(node) and node.has_meta("fx"):
				UseFx.set_active(node.get_meta("fx"), _in_use.has(piece) and wear.get(piece) != HomeWearMarks.BROKEN)
	var state := HomeFoodMarks.state_of(food, notices, now_ms)
	if state == _food_state:
		return
	_food_state = state
	_food_nodes = HomeFoodMarks.apply(state, _kind_nodes, _food_nodes)


## #316: o varal da casa que o motor diz (`clothesline` da ficha de um morador desta casa: as peças que ainda secam e a hora de cada uma) na hora do mundo
## `now_ms`. Chamado quando a ficha é relida e a cada passada do relógio; o mesmo varal não refaz nada.
func set_clothesline(line: Variant, now_ms: float) -> void:
	var colors := ClotheslineRack.state_of(line, now_ms)
	if colors == _line_colors and (_line_rack != null or colors.is_empty()):
		return
	_line_colors = colors
	_line_rack = ClotheslineRack.apply(colors, _kind_nodes, _line_rack, _rack_blockers() if _line_rack == null and not colors.is_empty() else [])


## #316: o que o varal não pode atravessar ao nascer (uma vez por casa): as paredes e os móveis desenhados, em caixas globais.
func _rack_blockers() -> Array:
	var out: Array = []
	for wall in _walls:
		var node: Node3D = wall.node
		if is_instance_valid(node):
			out.append(node.global_transform * (wall.mesh as Mesh).get_aabb())
	for piece in _piece_nodes.values():
		if is_instance_valid(piece):
			out.append((piece as Node3D).global_transform * FurnitureModels.node_bounds(piece))
	return out


## #316: quantas peças estão penduradas no varal agora (testável).
func clothesline_shown() -> int:
	if _line_rack == null or not is_instance_valid(_line_rack) or not _line_rack.visible:
		return 0
	return (_line_rack.get_meta("cloths") as Array).filter(func(c): return c.visible).size()


## #424: o que está desenhado do desgaste agora (testável): {"<índice>:tag" | "<índice>:worn": visível}.
func wear_marks() -> Dictionary:
	var out := {}
	for key in _wear_nodes:
		var node: Node3D = _wear_nodes[key]
		if is_instance_valid(node):
			out[key] = node.visible
	return out


## #322: o que está desenhado da comida agora (testável).
func food_marks() -> Dictionary:
	var out := {}
	for key in _food_nodes:
		var node: Node3D = _food_nodes[key]
		if is_instance_valid(node):
			out[key] = node.visible
	if _food_nodes.has("plate") and is_instance_valid(_food_nodes.plate):
		var flies := _food_nodes.plate.get_node_or_null("Flies") as CPUParticles3D
		out["flies"] = flies != null and flies.emitting
	if _food_nodes.has("led") and is_instance_valid(_food_nodes.led):
		out["led_on"] = (_food_nodes.led.material_override as StandardMaterial3D).emission_enabled
	if _food_nodes.has("freezer_led") and is_instance_valid(_food_nodes.freezer_led): # #298
		out["freezer_led_on"] = (_food_nodes.freezer_led.material_override as StandardMaterial3D).emission_enabled
	return out


## #306: a partícula de fim de uso (um punhado de pontos claros subindo e sumindo), reaproveitada de um pool pequeno.
func sparkle(at: Vector3) -> void:
	sparkles_shown += 1
	if _sparkles.is_empty():
		for i in 2:
			_sparkles.append(_make_sparkle())
	var p: CPUParticles3D = _sparkles[_next_sparkle]
	_next_sparkle = (_next_sparkle + 1) % _sparkles.size()
	p.position = at
	p.restart()
	p.emitting = true


func _make_sparkle() -> CPUParticles3D:
	var p := CPUParticles3D.new()
	p.name = "UseDone"
	p.one_shot = true
	p.emitting = false
	p.amount = 12
	p.lifetime = 0.9
	p.explosiveness = 0.85
	var mesh := QuadMesh.new()
	mesh.size = Vector2(0.07, 0.07)
	var material := StandardMaterial3D.new()
	material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	material.billboard_mode = BaseMaterial3D.BILLBOARD_PARTICLES
	material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	material.vertex_color_use_as_albedo = true
	material.albedo_texture = UseFx._soft_dot()
	mesh.material = material
	p.mesh = mesh
	p.emission_shape = CPUParticles3D.EMISSION_SHAPE_SPHERE
	p.emission_sphere_radius = 0.25
	p.direction = Vector3.UP
	p.spread = 35.0
	p.initial_velocity_min = 0.35
	p.initial_velocity_max = 0.7
	p.gravity = Vector3(0, -0.2, 0)
	var fade := Gradient.new()
	fade.set_color(0, Color(1.0, 0.95, 0.7, 0.95))
	fade.set_color(1, Color(1.0, 0.9, 0.6, 0.0))
	p.color_ramp = fade
	add_child(p)
	return p


## Quantos efeitos de uso estão ligados agora (testável).
func active_fx() -> Array:
	return _fx.filter(func(fx): return UseFx.is_active(fx)).map(func(fx): return String(fx.get_meta("kind", "")))


## #271: o balão sobre a cabeça: o que o motor diz que a pessoa faz (`thought`: uso, conversa, "ir até"; sem tarefa, o rótulo que o motor serve para a ação, fora o "à toa") e o humor
## (`mood`: emoção dominante do catálogo). Nada é decidido aqui: sem o que dizer o balão some.
func _apply_thought(actor: Node3D, occupant: Dictionary) -> void:
	if not actor.has_method("set_thought"):
		return
	var text := String(occupant.get("thought", "")) if occupant.get("thought") != null else ""
	if text == "" and occupant.get("body") is Dictionary and occupant.body.get("label") != null: # #320/#322: caído, acudindo, vomitando: o rótulo do motor
		text = String(occupant.body.label)
	if text == "" and occupant.get("action") != null and _labels != null and int(occupant.action) != IDLE_ACTION:
		text = _labels.label_for(int(occupant.action))
	var mood: Variant = occupant.get("mood")
	if mood is Dictionary:
		actor.set_thought(text, String(mood.get("name", "")), String(mood.get("color", "")) if mood.get("color") != null else "")
	else:
		actor.set_thought(text)


## #259: o ocupante numa interação social (o motor diz com quem, o gesto, a fase e quem começou): vira-se para o outro, fica ao lado dele (quem começou, se
## caíram na mesma célula) e faz o gesto do papel dele em laço enquanto dura; sem interação, solta o gesto que era dela.
func _apply_social(actor: Node3D, social: Variant) -> void:
	if not social is Dictionary:
		if actor.has_meta("social_key"):
			actor.remove_meta("social_key")
			actor.stop_gesture()
		return
	var other: Node3D = occupant_nodes.get(int(social.with))
	if other == null and int(social.with) == guided_id:
		other = _adopted
	if other != null and is_instance_valid(other):
		var away: Vector3 = other.spot() - actor.spot()
		if bool(social.get("initiator", false)) and Vector2(away.x, away.z).length() < SOCIAL_SIDE * 0.5 and not actor.is_moving():
			actor.place(other.spot() + Vector3(SOCIAL_SIDE, 0, 0)) # na mesma célula: ao lado, não em cima
			away = other.spot() - actor.spot()
		if Vector2(away.x, away.z).length() > 0.01:
			actor.rotation.y = atan2(away.x, away.z)
	var key := "%s:%s" % [String(social.get("id", "")), String(social.get("phase", ""))]
	if String(actor.get_meta("social_key", "")) == key:
		return
	actor.set_meta("social_key", key)
	var gesture := BodyBusy.gesture_for("social:" + String(social.get("pose", ""))) if String(social.get("phase", "")) == "do" and social.get("pose") != null else ""
	if gesture != "":
		actor.play_loop(gesture, 90.0)
	else:
		actor.stop_gesture()


## Posição na fila de cada objeto em uso (por id do NPC), por andar: o 1º usa a 1ª peça do andar, o 2º a 2ª, voltando ao começo se faltar peça.
## #315: guarda também quantos usam o mesmo objeto no andar (`_use_totals`), para dois na mesma cama de casal deitarem cada um num lado.
func _use_ranks(occupants: Array) -> Dictionary:
	var by_object := {}
	for occupant in occupants:
		var object_id = occupant.get("usingObject")
		if object_id != null:
			var npc_id: int = int(occupant.npc.value) if occupant.npc is Dictionary else int(occupant.npc)
			var under := _slot_under(occupant, String(object_id))
			if under < 0 and _planned and _beds.has(String(object_id)):
				_ask_for_bed(occupant)
			var key := "%s@%d#%d" % [String(object_id), _floor_of(occupant), under] # #516: a fila é de cada peça
			by_object[key] = by_object.get(key, []) + [npc_id]
	var ranks := {}
	for key in by_object:
		var ids: Array = by_object[key]
		ids.sort()
		for i in ids.size():
			ranks[ids[i]] = i
			_use_totals[ids[i]] = ids.size()
	return ranks


func _ask_for_bed(occupant: Dictionary) -> void:
	var key := "%s@%d@%s,%s" % [origin, _floor_of(occupant), occupant.localCell.x, occupant.localCell.y]
	if not _asked_beds.has(key):
		_asked_beds[key] = true
		furniture_outdated.emit()


## #516: a peça (índice entre as do mesmo id no andar) em cuja pegada o motor pôs o corpo, ou -1: cada um dorme na cama dele, não na do primeiro da fila.
func _slot_under(occupant: Dictionary, object_id: String) -> int:
	var cell: Vector2i = origin + Vector2i(int(occupant.localCell.x), int(occupant.localCell.y))
	var slots: Array = _use_slots.get(object_id, []).filter(func(slot): return int(slot.level) == _floor_of(occupant))
	for i in slots.size():
		if cell in slots[i].cells:
			return i
	return -1


func _floor_of(occupant: Dictionary) -> int:
	return int(occupant.floor.value) if occupant.floor is Dictionary else int(occupant.floor)


## {active, position, facing, pose}: onde o NPC fica e que pose faz usando o objeto que o servidor apontou; inativo
## (sem objeto, sem peça colocada neste andar ou sem ponto de uso) = posição e pose de sempre. #237: o ponto de uso gira com a peça
## (o motor a vira para a parede) e o corpo deitado fica centrado nele, sobre a cama.
func _use_of(occupant: Dictionary, npc_id: int, action: int, level: int, rank: Dictionary) -> Dictionary:
	var none := {"active": false, "position": Vector3.ZERO, "facing": 0.0, "pose": "", "object": "", "base": Vector3.ZERO}
	var object_id = occupant.get("usingObject")
	if object_id == null or not _use_slots.has(String(object_id)):
		return none
	var point := _use_point(String(object_id), action)
	if occupant.get("usingUse") != null: # #255: o uso do catálogo manda (pose declarada, ou a mais próxima que o cliente sabe, e o lugar do corpo)
		point = _catalog_use_point(String(object_id), String(occupant.usingUse), action)
	elif _catalog_use_by_action(String(object_id), action) != "": # #315: dormir na cama (o motor não manda o uso): o lugar e a pose do uso do catálogo
		point = _catalog_use_point(String(object_id), _catalog_use_by_action(String(object_id), action), action)
	if point.is_empty():
		return none
	var slots: Array = _use_slots[String(object_id)].filter(func(slot): return int(slot.level) == level)
	if slots.is_empty():
		return none
	var order := int(rank.get(npc_id, 0))
	var under := _slot_under(occupant, String(object_id))
	var slot: Dictionary = slots[under] if under >= 0 else slots[order % slots.size()]
	var offset: Array = point.offset
	var side := _bed_side(String(object_id), order, int(_use_totals.get(npc_id, 1)), 1 if under >= 0 else slots.size())
	var base: Vector3 = slot.base + Basis(Vector3.UP, float(slot.yaw)) * Vector3(float(offset[0]) + side, float(offset[1]), float(offset[2]))
	return {"active": true, "position": base, "facing": float(slot.yaw) + deg_to_rad(float(point.get("facing", 0.0))), "pose": point.get("pose", ""), "object": String(object_id), "base": slot.base}


## #320: o estado do corpo que o motor serve (`body`: {state: fainted|aiding|retching, label, pose: fallen|kneel|retch, with}); {} sem estado ou com pose
## que o cliente não desenha (cai na pose da ação).
func _body_of(occupant: Dictionary) -> Dictionary:
	var body: Variant = occupant.get("body")
	if not body is Dictionary or not UseMotion.has(String(body.get("pose", ""))):
		return {}
	return {"pose": String(body.pose), "with": int(body.with) if body.get("with") != null else -1}


## #600: o corpo está no andar do ponto `at`? De outro andar ele não desliza até lá (atravessaria o piso): aparece no andar dele.
static func _same_level(actor: Node3D, at: Vector3) -> bool:
	return absf(actor.position.y - at.y) < Grid.floor_height() * 0.5


## #1461: quem cai onde há um móvel (o posto de trabalho é a célula da peça) fica no chão livre mais perto, ao lado dela: dentro da peça o corpo sumia.
## Verdadeiro se o lugar dele é esse. Conta uma vez por lugar: o retrato da casa que chega de novo não o mexe.
const FALL_REACH: Array[float] = [0.0, 0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 2.0]
func _beside_furniture(actor: Node3D, spot: Vector3, fresh: bool) -> bool:
	var key := [actor.npc_id, spot, _pieces.size(), current_floor, is_visible_in_tree()] # só conta a peça à vista: noutro andar, ou com a casa fechada, a resposta é outra
	if actor.get_meta("fell_at", []) == key and not fresh:
		return actor.get_meta("fell_beside", false)
	actor.set_meta("fell_at", key)
	actor.set_meta("fell_beside", false)
	var level := roundi(spot.y / Grid.floor_height())
	var lies: Vector3 = spot if fresh or not _same_level(actor, spot) else actor.spot()
	var here := Vector2(lies.x, lies.z)
	var things := furniture_near(here, 3.0, Grid.units(0.6), level)
	var covered := func(at: Vector2, yaw: float, rects: Array) -> bool:
		var body := LoadSpot.ground(LoadSpot.body_part("fallen"), at, yaw, actor.scale.x)
		return rects.any(func(rect: Rect2) -> bool: return rect.intersects(body))
	var walls: Array = obstacles_near(here, 3.0, level).map(func(entry: Array) -> Rect2: return entry[0])
	if not covered.call(here, actor.rotation.y, things) and not covered.call(here, actor.rotation.y, walls):
		return false
	for reach in FALL_REACH:
		for side in 8 if reach > 0.0 else 1:
			var at := here + Vector2.RIGHT.rotated(side * PI / 4.0) * reach
			if not covers(Vector2i((at / Grid.CELL).floor()), level):
				continue
			for turn in 4:
				var yaw: float = actor.rotation.y if turn == 0 else turn * PI / 2.0
				if covered.call(at, yaw, things) or covered.call(at, yaw, walls):
					continue
				actor.place(Vector3(at.x, spot.y, at.y))
				actor.rotation.y = yaw
				actor.rest_yaw = yaw
				actor.set_meta("fell_beside", true)
				return true
	return false


## #320: quem caiu fica no chão onde estava (sem saltar para o meio da célula, virado como vinha); quem acode se ajoelha ao lado do peito de
## quem caiu (pelo lado em que chegou), de frente para ele, e chega andando. Sem o caído à vista, ajoelha na própria célula.
func _place_body(actor: Node3D, body: Dictionary, spot: Vector3, fresh: bool, entering: bool) -> void:
	actor.breathless = String(body.get("state", "")) == "dead" # #1188
	if body.pose != "kneel":
		if _beside_furniture(actor, spot, fresh):
			return
		if fresh or not _same_level(actor, spot) or Vector2(actor.spot().x - spot.x, actor.spot().z - spot.z).length() > 0.75:
			actor.place(spot)
		if entering or fresh:
			actor.glide_to(actor.spot(), 0.05) # para onde está (a passada em curso não continua)
			actor.rest_yaw = actor.rotation.y
		return
	var other: Node3D = occupant_nodes.get(int(body.with))
	if other == null and int(body.with) == guided_id:
		other = _adopted
	if other == null or not is_instance_valid(other) or absf(to_local(other.global_position).y - spot.y) > 0.5: # #1243: o corpo do jogador é do mundo; o lugar, da casa
		if fresh:
			actor.place(spot)
		actor.rest_yaw = actor.rotation.y if is_nan(actor.rest_yaw) else actor.rest_yaw
		return
	var chest: Vector3 = Transform3D(other.transform.basis, other.spot()) * UseMotion.FALLEN_CHEST
	var across: Vector3 = other.transform.basis.x.normalized()
	var side := 1.0 if (actor.spot() - chest).dot(across) >= 0.0 else -1.0
	var at: Vector3 = chest + across * side * UseMotion.KNEEL_REACH * actor.scale.y
	at.y = spot.y
	actor.rest_yaw = atan2(chest.x - at.x, chest.z - at.z)
	if actor.spot().distance_to(at) < 0.02 or (actor.is_moving() and actor._to.distance_to(at) < 0.02):
		return
	if not fresh and actor.veil == null and actor.position.distance_to(at) < 2.5 and _same_level(actor, at):
		actor.glide_to(at, pace_seconds.call(actor.npc_id, actor.position, at)) # vai acudir no passo dele
	else:
		actor.place(at)
		actor.rotation.y = actor.rest_yaw


## #315: o uso do catálogo que atende a ação do motor (`action` do uso: dormir na cama), "" se nenhum.
func _catalog_use_by_action(object_id: String, action: int) -> String:
	for use in _uses.get(object_id, []):
		if use.get("action") != null and int(use.action) == action:
			return String(use.id)
	return ""


## #255: o uso do catálogo como ponto de uso: o lugar (x, z em metros no referencial da peça) vira o deslocamento, a pose declarada cai na mais próxima.
## #315: metros viram unidades da grade e o lugar fica dentro da pegada (a mesma conta do motor: o corpo do NPC fica onde o do jogador fica);
## a pose é a animação do uso (use_motion.gd), dormindo num assento cochila.
func _catalog_use_point(object_id: String, use_id: String, action: int = -1) -> Dictionary:
	for use in _uses.get(object_id, []):
		if String(use.id) == use_id:
			var slot: Array = use.get("slot", [0.0, 0.0])
			var pose_name := UseMotion.resolve(String(use.get("pose", "")), String(use.get("poseFallback", "")), action, AnimationCatalog.POSES)
			var size: Vector2i = _footprints.get(object_id, Vector2i(1, 1))
			var half := Vector2(size.x / 2.0 - USE_EDGE, size.y / 2.0 - USE_EDGE)
			var x := clampf(Grid.units(float(slot[0])), -half.x, half.x)
			var z := clampf(Grid.units(float(slot[1])), -half.y, half.y)
			return {"offset": [x, 0.0, z], "facing": float(use.get("facing", 0.0)), "pose": pose_name}
	return {}


## #315: deslocamento lateral (unidades, no referencial da peça) de quem divide a mesma cama de casal: o 1º da fila (menor id) à esquerda, o 2º à
## direita; só quando a peça dorme dois (`sleeps` do catálogo) e os dois caíram na mesma peça.
func _bed_side(object_id: String, order: int, total: int, pieces: int) -> float:
	var capacity := 1
	for use in _uses.get(object_id, []):
		capacity = maxi(capacity, int(use.get("sleeps", 1)) if use.get("sleeps") != null else 1)
	var sharing := 0
	for j in total:
		if j % pieces == order % pieces:
			sharing += 1
	if capacity < 2 or sharing < 2 or order / pieces > 1:
		return 0.0
	return Grid.units(BED_SIDE_M) * (-1.0 if order / pieces == 0 else 1.0)


func _use_point(object_id: String, action: int) -> Dictionary:
	for point in _use_points.get(object_id, []):
		if point.get("action") != null and int(point.action) == action:
			return point
	return {}


func _apply_occupant_visibility() -> void:
	for actor in occupant_nodes.values():
		actor.show_if(_floor_seen(actor))
	tell_powers()
	for occupant in _occupants:
		if arms_told.is_valid() and (occupant.get("heldBy") != null or occupant_nodes.get(_id_of(occupant)) != null and occupant_nodes[_id_of(occupant)].seated):
			arms_told.call(_id_of(occupant), int(occupant.heldBy) if occupant.get("heldBy") != null else -1)
		if thrown_told.is_valid() and (occupant.get("thrown") != null or _thrown_ids.has(_id_of(occupant))):
			_tell_thrown(_id_of(occupant), occupant.get("thrown"))


var arms_told := Callable() ## #1361: (id, quem o leva nos braços; -1 = ninguém)
var _thrown_ids: Dictionary = {}
static func _id_of(occupant: Dictionary) -> int:
	return int(occupant.npc.value) if occupant.npc is Dictionary else int(occupant.npc)


func _tell_thrown(id: int, raw: Variant) -> void:
	var actor = occupant_nodes.get(id)
	if actor == null or id == guided_id:
		return
	if raw == null:
		_thrown_ids.erase(id)
	else:
		_thrown_ids[id] = true
	actor.set_meta("indoors", true)
	thrown_told.call(id, actor, raw)


## #722: o poder de cada ocupante no andar à vista, pelo mesmo caminho de quem está na rua; o corpo do jogador é o da rua e já veio por lá.
func tell_powers() -> void:
	if not powers_told.is_valid():
		return
	for occupant in _occupants:
		var id: int = int(occupant.npc.value) if occupant.npc is Dictionary else int(occupant.npc)
		var actor = occupant_nodes.get(id)
		if actor != null and id != guided_id:
			powers_told.call(id, actor, occupant.get("power") if actor.wanted else null) # `wanted`: quem o pulo (#782) tirou do desenho por um instante não perde o poder


func _untell(id: int) -> void:
	if powers_told.is_valid():
		powers_told.call(id, null, null)


func visible_occupant_ids() -> Array:
	var ids: Array = []
	for id in occupant_nodes:
		if occupant_nodes[id].visible:
			ids.append(id)
	ids.sort()
	return ids


## Centro da planta do térreo no mundo (unidades), para o foco da câmera e o fundo.
func center() -> Vector3:
	return _center * Grid.CELL


## Maior lado da planta do térreo, em células.
func span_cells() -> float:
	return _span


func _compute_center(info: Dictionary) -> void:
	var lo := Vector2(1e9, 1e9)
	var hi := Vector2(-1e9, -1e9)
	for entry in info.layout[0].cells if info.layout.size() > 0 else []:
		lo = Vector2(minf(lo.x, entry.cell.x), minf(lo.y, entry.cell.y))
		hi = Vector2(maxf(hi.x, entry.cell.x), maxf(hi.y, entry.cell.y))
	_span = maxf(hi.x - lo.x, hi.y - lo.y) + 1.0 if hi.x >= lo.x else 0.0
	_bounds = Rect2(Vector2(origin) + lo, hi - lo + Vector2.ONE) if hi.x >= lo.x else Rect2()
	_center = Vector3(origin.x + (lo.x + hi.x) / 2.0 + 0.5, 0, origin.y + (lo.y + hi.y) / 2.0 + 0.5)


## Corte de maquete: paredes entre a câmera e o centro ficam baixas; as do fundo seguem altas.
## `direction` = direção horizontal do centro para a câmera.
func set_view_direction(direction: Vector3) -> void:
	var flat := Vector3(direction.x, 0, direction.z)
	if immersive: # a câmera está dentro da casa: nenhuma parede baixa (aplica uma vez)
		if _immersive_applied:
			return
		_immersive_applied = true
		flat = Vector3.ZERO
	else:
		if flat.length() < 0.001:
			return
		flat = flat.normalized()
		if _immersive_applied:
			_immersive_applied = false
			_view_dir = Vector3.ZERO # voltou ao corte de maquete: refaz
		if flat.is_equal_approx(_view_dir):
			return
	_view_dir = flat
	for wall in _walls:
		var cell: Vector2i = wall.cell
		var offset := Grid.flat(cell) + Vector3(wall.get("edge", Vector3.ZERO)) * 2.0 - _center
		var near: bool = not immersive and offset.dot(flat) > 0.4
		var wall_node: Node3D = wall.node
		if wall.get("lintel", false): # a verga some no lado cortado (a parede ali está na altura do joelho)
			wall_node.visible = not near
			continue
		var height := cutaway_height() if near else wall_height()
		var box: BoxMesh = wall.mesh
		box.size = Vector3(box.size.x, height, box.size.z)
		wall_node.position = Vector3(wall_node.position.x, height / 2.0, wall_node.position.z)
		_show_panes(wall, not near)


func apply_names(names: Dictionary) -> void:
	for id in occupant_nodes:
		if names.has(id):
			occupant_nodes[id].set_display_name(names[id])


func _process(delta: float) -> void:
	if not _riders.is_empty():
		_step_riders(delta)
	for actor in occupant_nodes.values():
		actor.advance_motion(delta)
		if actor.visible:
			actor.animate(delta)
	for lift in _lifts:
		if is_instance_valid(lift) and lift.is_visible_in_tree():
			var people: Array = occupant_nodes.values().filter(func(actor) -> bool: return actor.visible).map(func(actor) -> Vector3: return actor.position)
			if _adopted != null and is_instance_valid(_adopted) and _adopted.is_inside_tree():
				people.append(to_local(_adopted.global_position))
			lift.tick(delta, people)
	if not _fx.is_empty():
		var seconds := Time.get_ticks_msec() / 1000.0
		for fx in _fx:
			if is_instance_valid(fx) and fx.visible:
				UseFx.flicker(fx, seconds)
