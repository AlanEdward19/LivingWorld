extends Node3D
## Terreno (#450: superfície contínua, `terrain_surface.gd`), água (#451: `water_renderer.gd`) e a vegetação (Scenery). Rua e lote não são terreno: o chão da cidade que
## o motor expõe (camada `Roads`, `lot` do prédio) é desenhado por cima, em `ground_renderer.gd` (AD-177).

const Grid := preload("res://Scenes/grid.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const Surface := preload("res://Scenes/render/terrain_surface.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")
const Backdrop := preload("res://Scenes/render/sky_backdrop.gd")
const Bridges := preload("res://Scenes/render/bridges.gd") ## #1369
const Sea := preload("res://Scenes/render/sea_renderer.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")
const HillMesh := preload("res://Scenes/render/hill_mesh.gd")
const MistSheets := preload("res://Scenes/render/mist_sheets.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")

const TERRAIN_COLORS: Array[Color] = [
	Color("6aa84f"), Color("c9b777"), Color("7a8a5a"), Color("8a8f98"), Color("4a7fa8"), Color("a67c52"),
]
## #308: a rocha à mostra, pela espécie que o motor diz (`RockKind`: calcário, arenito, folhelho, granito, basalto, gnaisse e ardósia).
const ROCK_COLORS: Array[Color] = [
	Color("b9b3a1"), Color("bd9b72"), Color("77797c"), Color("9d9896"), Color("5b5d63"), Color("8d8a8c"), Color("66707a"),
]

signal land_drawn(land: Dictionary, rect: Rect2) ## #540: chão novo na cena (o horizonte continua a borda dele)
signal season_drawn(tint: Array, water: Vector3) ## #540: a estação do chão (e a cor do rio que sai do mapa) mudou

var store
var terrain_root: Node3D
var scenery
var ground_mesh: MeshInstance3D ## #450: uma malha só para o chão inteiro (um draw call)
var ground_material: ShaderMaterial ## a estação muda só os uniformes daqui: a malha fica
var water ## #451: a água contínua (`water_renderer.gd`)
var _surface: Dictionary = {} ## o que `Surface.build` devolveu (cores de base por canto; testável)
var _blocks: Array = [] ## #308: os blocos da malha da serra (`HillMesh.build`); vazio no mundo plano
## #589: as células de terreno com relevo (algum canto fora do 0: a água do rio, com a margem que desce ao leito, e a quina de terra que ele
## corta). O MESMO dicionário a vida toda (refeito no lugar): os bonecos guardam a referência e só consultam o chão (`height_at`) dentro dele.
var relief: Dictionary = {}
signal attached ## #611: um terreno novo entrou na cena (a trilha some sob a água dele e a quina volta ao plano sob a rua)
var tint: Array = [Vector3.ONE, Vector3.ZERO] ## testável: a estação de agora como [escala, deslocamento] da cor
var _season_key := "-"


var water_far := false ## #537: no mapa-múndi as fontes pequenas somem (vale também para o terreno que ainda está montando)


## #537: o mapa-múndi esconde as fontes (detalhe sem leitura de longe); a cidade e a vista de gente as mostram.
func set_far(on: bool) -> void:
	water_far = on
	if water != null:
		water.set_far(on)


var _drawn_signature := "" ## #249: o que o chão desenhado representa (terreno, rios, tamanho, cidades); igual = nada a refazer


func rebuild(p_store) -> void:
	store = p_store
	Bridges.learn(store) # #1369
	var rects_now: Array = []
	for id in store.cities:
		rects_now.append(store.cities[id].bounds)
	var signature := "%d|%s|%d|%d|%d|%s" % [store.terrain_rev, store.map_size, rects_now.hash(), store.terrain.size(), Bridges.revision, relief_version]
	if signature == _drawn_signature:
		return # troca de escopo (mundo, cidade, reenvio do canal): o terreno é o mesmo, fica como está
	_drawn_signature = signature
	_building += 1 # um terreno que ainda estava sendo montado fica para trás
	if store.terrain.is_empty():
		_drop_root()
		return
	var job := _job(store.terrain, store.rivers, rects_now, Bridges.water_under)
	if FrameCost.unbounded_slices or not is_inside_tree() or not FrameCost.render_off_thread(): # sem placa: nós e malhas só no fio principal
		_attach(job.call())
		return
	# #536: o chão, a água e as árvores do mapa inteiro (170×170 na metrópole: ~600 ms) montam numa tarefa em segundo plano, fora da
	# árvore de cena; o quadro segue e o terreno de antes (se havia) fica até o novo entrar inteiro, num quadro só (`_process`).
	var box: Array = [null]
	Detail.begin()
	_tasks.append({"task": WorkerThreadPool.add_task(func() -> void: box[0] = job.call()), "box": box, "mine": _building})


## O terreno ainda está sendo montado em segundo plano (a tela de entrada espera por ele): só o mais novo conta.
func building() -> bool:
	return not _tasks.is_empty() and int(_tasks.back().mine) == _building


var relief_version := "" ## #308: a versão do relevo do motor já posta em `Grid` (muda quando um prédio novo nivela o lote)
var bare_rock := PackedByteArray() ## #308: a rocha à mostra por célula do mapa (0 = coberta de solo), linha a linha
var treeless := PackedByteArray() ## #308: 1 na célula em que a encosta não sustenta árvore (a mesma regra do motor)


## #308: o relevo que o motor diz (`GET /world/relief`); mundo plano (`width` 0) volta ao chão de sempre. Verdadeiro se mudou: quem chama
## redesenha o que pousa no chão. Nunca no meio de uma montagem (o outro fio lê as alturas): quem chama espera `building()`.
func use_relief(view: Dictionary) -> bool:
	if int(view.get("width", 0)) <= 0: # antes da versão: as alturas são estáticas e podem ter ficado do mundo anterior, com outro desenho
		var had := Grid.hilly() or relief_version != ""
		Grid.clear_hills()
		relief_version = ""
		bare_rock = PackedByteArray()
		treeless = PackedByteArray()
		return had
	var version := String(view.get("version", ""))
	if version == relief_version and Grid.hilly():
		return false
	relief_version = version
	Grid.use_hills(Marshalls.base64_to_raw(String(view.corners)), int(view.width), int(view.height))
	bare_rock = Marshalls.base64_to_raw(String(view.rock))
	treeless = Marshalls.base64_to_raw(String(view.treeless))
	Grid.use_sea(float(view.get("seaLevelMeters", 0.0)), Marshalls.base64_to_raw(String(view.sea)) if view.get("sea") is String else PackedByteArray())
	return true


## A cor de cada célula de rocha à mostra (o resto fica com a cor do terreno).
static func _rock_tones(bare: PackedByteArray, width: int) -> Dictionary:
	var out := {}
	for i in bare.size():
		if bare[i] > 0:
			out[Vector2i(i % width, i / width)] = ROCK_COLORS[(bare[i] - 1) % ROCK_COLORS.size()]
	return out


var fresh_far := PackedFloat32Array() ## #1427: distância de cada célula à água doce e ao mar (unidades); vazias sem relevo (ou sem mar)
var sea_far := PackedFloat32Array()
var _building := 0
var _tasks: Array = [] ## [{task, box, mine}]: toda tarefa é unida (nenhuma fica solta no WorkerThreadPool)


func _process(_delta: float) -> void:
	var i := 0
	while i < _tasks.size():
		var entry: Dictionary = _tasks[i]
		if not WorkerThreadPool.is_task_completed(entry.task):
			i += 1
			continue
		_join(entry)
		_tasks.remove_at(i)
		var started := Time.get_ticks_usec()
		if int(entry.mine) == _building:
			_attach(entry.box[0])
			FrameCost.add("terrain_attach", started)
		else:
			_discard(entry.box[0]) # um terreno mais novo foi pedido enquanto este montava


## Une a tarefa; os materiais nascidos nela passam a receber a textura do relevo e as Opções quando nada mais estiver em montagem.
static func _join(entry: Dictionary) -> void:
	WorkerThreadPool.wait_for_task_completion(entry.task)
	Detail.finish()


## #536: o terreno montado que não vai entrar (superado, ou o desenho saiu da cena) é solto: os nós dele nunca entraram na árvore.
static func _discard(made: Variant) -> void:
	if made is Dictionary and made.get("root") is Node and is_instance_valid(made.root):
		(made.root as Node).free()


## #536: ao sair (troca de cena, fim do jogo) espera as montagens em andamento e solta o que montaram: nenhum fio segue criando nós
## depois que o desenho saiu, e nada fica órfão (vazava malhas e instâncias de desenho no fim do processo).
func _exit_tree() -> void:
	for entry in _tasks:
		_join(entry)
		_discard(entry.box[0])
	_tasks.clear()


## O trabalho do terreno (qualquer fio): só lê o que recebe (o motor troca o dicionário do terreno inteiro, nunca o muda no lugar) e
## monta os nós FORA da árvore de cena. Devolve {root, ground, data, material, water, scenery}.
func _job(cells: Dictionary, river_cells: Dictionary, rects: Array, water_under: Dictionary = {}) -> Callable:
	var zones: Array = clear_zones
	var trees: Array = trees_state
	var hills := Grid.hills # #308: vazio no mundo plano
	var bare := bare_rock
	var no_trees := treeless
	var hill_width := Grid.hill_nx - 1
	var hill_height := Grid.hill_ny - 1
	var ocean := Grid.sea # #1427: vazio sem mar
	var ocean_level := Grid.sea_level
	return func() -> Dictionary:
		var rivers: Dictionary = Bridges.water_of(river_cells, water_under)
		var root := Node3D.new()
		root.name = "Terrain"
		var sweet := rivers # #1427: o mar tem folha própria (`sea_renderer.gd`); o leito dele é o chão do motor, não margem de rio
		if not ocean.is_empty():
			sweet = {}
			for cell: Vector2i in rivers:
				if ocean[cell.y * hill_width + cell.x] == 0:
					sweet[cell] = rivers[cell]
		var parts := Water.split(sweet) # #537: só lago e rio cavam leito e molham a margem; a fonte fica rente ao chão, sem mancha
		parts.bodies = Water.past_edge(parts.bodies, cells) # o rio que chega à borda segue para fora do mapa (só desenho)
		var data := Surface.build(cells, parts.bodies, TERRAIN_COLORS, _rock_tones(bare, hill_width) if not hills.is_empty() else {})
		var made_material := Surface.material(data)
		var ground := MeshInstance3D.new()
		ground.name = "Ground"
		var blocks: Array = []
		var reach := Surface.SKIRT # onde a malha acaba e o horizonte (névoa, mata ao longe) começa
		if not hills.is_empty() and hills.size() == int(data.nx) * int(data.ny) and data.lo == Vector2i.ZERO: # #308: blocos com níveis de detalhe
			blocks = HillMesh.build(data, hills)
			for block in blocks:
				var piece := MeshInstance3D.new()
				piece.mesh = block.mesh
				piece.material_override = made_material
				ground.add_child(piece)
			var apron := MeshInstance3D.new() # a encosta segue além da borda e desce até o horizonte
			apron.name = "Apron"
			apron.mesh = HillMesh.apron(data, hills)
			apron.material_override = made_material
			ground.add_child(apron)
			reach = HillMesh.APRON[-1]
		else:
			ground.mesh = Surface.mesh_of(data)
			ground.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF # #214: o plano não tem em que fazer sombra, e a malha inteira do mapa ia às quatro fatias da sombra do sol
		ground.material_override = made_material
		root.add_child(ground)
		var made_water = Water.new()
		made_water.name = "WaterRenderer"
		root.add_child(made_water)
		if not ocean.is_empty():
			var sheet := Sea.made(hills, hill_width + 1, hill_height + 1, ocean_level)
			if sheet != null:
				root.add_child(sheet)
		made_water.rebuild(sweet, parts, func(at: Vector3) -> float: return Surface.bed_at(data, at))
		if not data.is_empty():
			made_water.set_map(Rect2(Vector2(data.lo) * Grid.CELL, Vector2(data.nx - 1, data.ny - 1) * Grid.CELL))
		var made_scenery = Scenery.new()
		made_scenery.name = "Scenery"
		root.add_child(made_scenery)
		made_scenery.trees_state = trees
		made_scenery.clear_zones = zones
		made_scenery.build(cells, rivers, rects, no_trees, hill_width if not no_trees.is_empty() else 0)
		var land := Backdrop.land_of(data.colors, data.nx, data.ny) if not data.is_empty() else {} # #540: a borda do horizonte, fora do fio principal
		land["skirt"] = reach
		if not blocks.is_empty(): # #926: a névoa baixa segue a encosta
			land["mist"] = MistSheets.build(Rect2(Vector2.ZERO, Vector2(data.nx - 1, data.ny - 1) * Grid.CELL))
		var fresh := PackedByteArray() # #1427: a que distância da água doce e do mar cada célula está: onde o junco e a planta da praia nascem
		fresh.resize(hill_width * hill_height if hill_width > 0 else 0)
		for cell: Vector2i in sweet if not fresh.is_empty() else {}:
			fresh[cell.y * hill_width + cell.x] = 1
		land["fresh_far"] = Sea.distances(fresh, hill_width, hill_height) if not fresh.is_empty() else PackedFloat32Array()
		land["sea_far"] = Sea.distances(ocean, hill_width, hill_height) if not ocean.is_empty() else PackedFloat32Array()
		return {"root": root, "ground": ground, "data": data, "material": made_material, "water": made_water, "scenery": made_scenery, "land": land, "blocks": blocks}


func _drop_root() -> void:
	if terrain_root != null:
		if terrain_root.is_inside_tree():
			terrain_root.queue_free()
		else:
			terrain_root.free()
	terrain_root = null
	ground_mesh = null
	ground_material = null
	water = null
	scenery = null
	_surface = {}
	_blocks = []
	relief.clear()


## Põe na cena o terreno montado (fio principal): troca o de antes no mesmo quadro, sem buraco.
func _attach(made: Dictionary) -> void:
	_drop_root()
	terrain_root = made.root
	ground_mesh = made.ground
	ground_material = made.material
	water = made.water
	water.set_far(water_far)
	water.land = ground_mesh
	scenery = made.scenery
	_surface = made.data
	_blocks = made.blocks
	fresh_far = made.land.get("fresh_far", PackedFloat32Array())
	sea_far = made.land.get("sea_far", PackedFloat32Array())
	_fill_relief()
	var picker := StaticBody3D.new()
	picker.set_meta("ground", true)
	var shape := CollisionShape3D.new()
	if Grid.hilly(): # #308: o clique acerta a encosta, não o plano embaixo dela
		var field := HeightMapShape3D.new()
		field.map_width = Grid.hill_nx
		field.map_depth = Grid.hill_ny
		field.map_data = Grid.hills
		shape.shape = field
		shape.position = Vector3((Grid.hill_nx - 1) / 2.0, 0.0, (Grid.hill_ny - 1) / 2.0)
	else:
		var box := BoxShape3D.new()
		box.size = Vector3(store.map_size.x, 0.3, store.map_size.y)
		shape.shape = box
		shape.position = Vector3(store.map_size.x / 2.0, -0.15, store.map_size.y / 2.0)
	picker.add_child(shape)
	terrain_root.add_child(picker)
	add_child(terrain_root)
	if scenery.clear_zones != clear_zones:
		scenery.apply_clear(clear_zones) # o motor mudou as zonas ou as árvores enquanto o terreno montava
	if scenery.trees_state != trees_state:
		scenery.apply_trees(trees_state)
	_season_key = "-"
	_cut_signature = ""
	if not _surface.is_empty():
		land_drawn.emit(made.land, Rect2(Vector2(_surface.lo) * Grid.CELL, Vector2(_surface.nx - 1, _surface.ny - 1) * Grid.CELL))
	apply_season(store.climate)
	attached.emit()


## #589: as células cujo quadrado tem algum canto fora da altura 0 (fora delas o chão desenhado é plano em 0): a água e, na terra, só a
## célula de uma quina baixada (#611).
func _fill_relief() -> void:
	relief.clear()
	if _surface.is_empty():
		return
	for cell: Vector2i in _surface.centers:
		relief[cell] = true
	var nx: int = _surface.nx
	for i in _surface.quoins:
		if _surface.heights[i] != 0.0:
			for side in Surface.AROUND:
				relief[Vector2i(i % nx, i / nx) + (_surface.lo as Vector2i) + side] = true


## #611: a célula tem água do rio ou do lago desenhada (o leito desce nela); a fonte é rente ao chão (#537) e não conta.
func under_water(cell: Vector2i) -> bool:
	return _surface.has("centers") and _surface.centers.has(cell) and not Grid.spans.has(cell) # #1369: na ponte se anda em cima


func quoin_count() -> int:
	return 0 if _surface.is_empty() else (_surface.quoins as PackedInt32Array).size()


## #611: a rua, o lote ou o prédio que chega à quina do rio a põe de volta no plano (sem degrau na beira do que é construído); a que os
## perde volta a baixar. Confere só as quinas (poucas por mapa) e mexe só nos vértices que mudaram: a malha não é refeita.
func fit_shore(built: Callable) -> void:
	if quoin_count() == 0:
		return
	var cells := Surface.shore_heights(_surface, built)
	if cells.is_empty():
		return
	if _blocks.is_empty():
		Surface.move_vertices(ground_mesh.mesh, _surface, cells)
	else: # #308: na serra o chão são blocos: só os vértices das células tocadas, em cada bloco que as tem
		HillMesh.move_vertices(_blocks, _surface, Grid.hills, cells)
	_fill_relief()


## #1188: os troncos e as pedras em volta da célula (nada enquanto o terreno monta).
func solid_near(cell: Vector2i) -> Array[Rect2]:
	return scenery.solid_near(cell) if is_instance_valid(scenery) else [] as Array[Rect2]


## #589: a altura do chão de terreno desenhado no ponto (unidades do mundo), pelos mesmos triângulos da malha (`Surface.height_in`); NAN
## fora das células com relevo (lá o chão é o plano 0). Além da borda do mapa, só onde o rio chega a ela. #308: no mundo com serra o chão
## inteiro tem altura: a da encosta, mais o que a margem do rio desce nela; nunca NAN.
func height_at(point: Vector3) -> float:
	if not Grid.spans.is_empty() and Grid.spans.has(Grid.to_cell(point)):
		return Grid.lift_at(point.x, point.z)
	var bank := _bank_at(point)
	if not Grid.hilly():
		return bank
	return Grid.lift_at(point.x, point.z) + (0.0 if is_nan(bank) else bank)


func _bank_at(point: Vector3) -> float:
	var cell := Grid.to_cell(point)
	if relief.has(cell):
		return Surface.height_in(_surface, cell, point.x / Grid.CELL - cell.x, point.z / Grid.CELL - cell.y)
	if relief.is_empty() or Rect2i(_surface.lo, Vector2i(_surface.nx - 1, _surface.ny - 1)).has_point(cell):
		return NAN
	var beyond := Surface.skirt_height(_surface, Vector2(point.x, point.z) / Grid.CELL - Vector2(_surface.lo)) # #611, #871: a faixa de fora, com o leito do rio que sai
	return beyond if beyond < 0.0 else NAN


## #243: as árvores cortadas, como o motor diz (`GET /world/trees`); o terreno refeito as reaplica.
var trees_state: Array = []
var clear_zones: Array = [] ## #258: as zonas sem árvore que o motor diz (quintal limpo, rua e calçada)


func apply_clear(zones: Array) -> void:
	clear_zones = zones
	if scenery != null:
		scenery.apply_clear(zones)


func apply_trees(list: Array) -> void:
	trees_state = list
	if scenery != null:
		scenery.apply_trees(list)


static func season_signature(climate: Dictionary) -> String:
	if climate.is_empty():
		return ""
	var weather := Season.weather_of(climate)
	var leaves := Season.foliage_of(climate) # AD-189: a copa muda com a folhagem do motor (uma vez por dia, no máximo)
	return "%s|%.2f|%s|%s|%s|%.2f|%.2f|%s" % [Season.season_key(climate), Season.snow_cover(climate), Season.drought(climate),
		String(weather.get("ground", "")), bool(weather.get("frost", false)), float(leaves.get("fraction", -1.0)),
		float(leaves.get("turning", -1.0)), String(leaves.get("phase", ""))]


## Paleta da estação e do chão do tempo (neve, lama, congelado, geada) no terreno, na água e nas copas: só troca os uniformes
## (o chão não refaz malha) quando a estação, a cobertura de neve, a seca ou o chão mudam (a temperatura da hora não recolore nada).
func apply_season(climate: Dictionary) -> void:
	var signature := season_signature(climate)
	if signature == _season_key or ground_material == null:
		return
	_season_key = signature
	tint = Surface.season_tint(climate)
	ground_material.set_shader_parameter("tint_scale", tint[0])
	ground_material.set_shader_parameter("tint_offset", tint[1])
	if water != null:
		water.apply_climate(climate)
		ground_material.set_shader_parameter("water", Water.edge_color(water.ice))
	season_drawn.emit(tint, Water.edge_color(water.ice if water != null else 0.0))
	if scenery != null:
		scenery.apply_season(climate)


## A cor de base (sem estação nem ruído) no canto de célula `corner` (testável); transparente fora do terreno.
func corner_color(corner: Vector2i) -> Color:
	if _surface.is_empty():
		return Color(0, 0, 0, 0)
	var lo: Vector2i = _surface.lo
	var x := corner.x - lo.x
	var y := corner.y - lo.y
	if x < 0 or y < 0 or x >= int(_surface.nx) or y >= int(_surface.ny):
		return Color(0, 0, 0, 0)
	return _surface.colors[y * int(_surface.nx) + x]


## A cor que o chão mostra no canto (estação de agora aplicada; testável).
func shown_color(corner: Vector2i) -> Color:
	return Surface.shown(corner_color(corner), tint)


const CUT_SHARE := 0.35 ## #448: o raio do chão em foco que nenhuma copa tapa, pela altura da vista isométrica (o povoado de 3×3 cabe inteiro)
var _cut_signature := ""


## #448: recorta da vista as árvores que tapariam o chão em volta de `center` (o alvo da câmera isométrica na cidade); `center` INF devolve
## todas. Só refaz quando o foco muda de célula, o giro muda de grau ou o zoom muda meia unidade: parado, custo zero por quadro.
func cut_view(center: Vector3, zoom_size: float, yaw: float, pitch: float) -> void:
	if scenery == null or not is_instance_valid(scenery):
		return
	var on := center.is_finite() and pitch < 0.0
	var signature := "%d|%d|%d|%d|%d|%d" % [scenery.get_instance_id(), int(on), floori(center.x) if on else 0, floori(center.z) if on else 0,
		roundi(rad_to_deg(yaw)) if on else 0, roundi(zoom_size * 2.0) if on else 0]
	if signature == _cut_signature:
		return
	_cut_signature = signature
	if not on:
		scenery.cut_view(Vector2.ZERO, 0.0, Vector2.ZERO, 0.0)
		return
	scenery.cut_view(Vector2(center.x, center.z), zoom_size * CUT_SHARE, Vector2(sin(yaw), cos(yaw)), tan(-pitch))
