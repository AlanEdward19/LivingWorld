extends Node3D
## #1369: a rua asfaltada (`road.avenue`, `avenue_book.gd`): a pista com faixa, seta e faixa de pedestre, a calçada com guia e o mobiliário (semáforo, placa de PARE, placa de
## velocidade, árvore e lixeira). O traçado sai das células do motor: nada aqui decide rua. O chão inteiro é uma malha só, pintada no shader por uma imagem de um ponto por
## célula; o mobiliário são poucas `MultiMesh`. Filho do `ground_renderer.gd`, que diz a loja e onde há prédio.

const Veil := preload("res://Scenes/render/arm_veil.gd")
const Shared := preload("res://Scenes/render/shared_make.gd")
const Grid := preload("res://Scenes/grid.gd")
const Country := preload("res://Scenes/render/country_front.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const PAINT := preload("res://shaders/world/avenue.gdshader")
const Y := 0.026
const AVENUE := 7 ## #214: desta largura para cima a rua é avenida (o motor diz 8): vaga pintada, semáforo em todo cruzamento e o braço dele até a faixa
const BROAD := 8 ## mais larga que isto nos dois rumos, a célula é um cruzamento
const APRON := 2 ## células de chão livre depois da calçada que também são cimento, no meio da quadra
const OPEN_BALL := 2.6 ## o que `arm_veil.gd` abre: em volta do olho...
const OPEN_TUBE := 1.15 ## ... e no caminho até o corpo
const OPEN_SLACK := 1.5 ## quanto o olho e o corpo andam dentro do passo de uma unidade sem nova escolha
const FAR := 90.0 ## o mobiliário some a esta distância
const KIND := {"": 0, "a": 1, "c": 2, "+": 3}

var kinds: Dictionary = {} ## célula -> "a" | "c" | "+" (cimento de dentro da quadra)
var plan: Dictionary = {} ## testável: célula da pista -> {down, side, wide, ahead, behind}
var _roads: Dictionary = {}
var _taken := -1
var _paved := 0
var _spans := -1
var _highways := 0
var _paint: ShaderMaterial
var _floor: MeshInstance3D
var _eye := Vector3i.MIN ## onde o olho estava na última escolha das peças que se abrem
var _end := Vector3i.MIN ## e onde o caminho dele até o corpo acabava


func _init() -> void:
	name = "Avenues"


var _highway # o roteiro da rodovia, lido uma vez


const QUIET_S := 0.5 ## a cidade que chega muda a rua e os prédios em vários quadros: espera assentar e refaz uma vez só
const SLICE_US := 3000 ## por quadro, enquanto se refaz
const RUSH_US := 40000 ## atrás da tela de entrada: ninguém anda, e a rua precisa ficar pronta logo
static var rushed := false ## a tela de entrada está à frente
var _stale := false
var _quiet := 0.0
var _busy := false
var _twin: Node3D ## o par em que se refaz
static var bare: Dictionary = {} ## células em que a calçada não leva árvore (embaixo do trilho e em volta das estações)
const FrameCost := preload("res://Contract/frame_cost.gd")
var _until := 0 ## µs: até quando este quadro trabalha; 0 = tudo de uma vez


func _process(delta: float) -> void:
	_veil_near()
	var ground = get_parent()
	var store = ground.get("store")
	if store == null:
		return
	if _highway == null:
		_highway = load("res://Scenes/render/highway_layer.gd") # `load`: ela estende esta
	if not is_same(store.roads, _roads) or _highway.version != _highways or _taken != ground.walls.size() or _spans != Grid.spans.size():
		var fresh: bool = kinds.is_empty() or _highway.version != _highways or _spans != Grid.spans.size() # outro mundo, ou o primeiro desenho: já
		var same: bool = not fresh and _paved != 0 and _paved == store.paved and _taken == ground.walls.size() # #1616: o retrato novo traz a mesma avenida
		_paved = store.paved
		_roads = store.roads
		if same and not _stale:
			return
		_highways = _highway.version
		_taken = ground.walls.size()
		_spans = Grid.spans.size()
		_stale = not fresh
		_quiet = QUIET_S
		if fresh and not FrameCost.unbounded_slices: # #1505: a primeira rua da cidade grande parava a entrada por segundos: também vem aos poucos
			_stale = true
			_quiet = 0.0
		elif fresh:
			rebuild(store.roads, ground.walls, func(cell: Vector2i) -> bool: return store.rivers.has(cell))
	if _stale and not _busy:
		_quiet -= delta
		if _quiet <= 0.0:
			_stale = false
			_renew(store.roads.duplicate(), ground.walls.duplicate(), store.rivers)
	if _floor != null:
		var weather: Dictionary = Season.weather_of(store.climate) if not store.climate.is_empty() else {}
		var chao := String(weather.get("ground", "dry"))
		_paint.set_shader_parameter("wet", 1.0 if chao in ["wet", "mud", "heavy-mud"] else 0.0)
		_paint.set_shader_parameter("snow", clampf(float(weather.get("snow_cm", 0.0)) / 6.0, 0.0, 0.85))


## #1505: refaz aos poucos, num par fora da cena; a rua de antes fica na tela até a nova estar pronta. De uma vez, a cidade grande parava o jogo por segundos.
func _renew(roads: Dictionary, walls: Dictionary, rivers: Dictionary) -> void:
	_busy = true
	var drawn := [_highways, _spans]
	var spans := Grid.spans.size()
	var twin: Node3D = get_script().new()
	_twin = twin
	twin._until = _slice()
	await twin.rebuild(roads, walls, func(cell: Vector2i) -> bool: return rivers.has(cell))
	_busy = false
	_twin = null
	if drawn != [_highways, _spans] or Grid.spans.size() != spans: # no meio disso mudou a rodovia ou a ponte, e a de agora começa de novo
		twin.free()
		_stale = _stale or not FrameCost.unbounded_slices
		return
	for child in get_children():
		child.queue_free()
	for child in twin.get_children():
		twin.remove_child(child)
		add_child(child, true)
	kinds = twin.kinds
	plan = twin.plan
	_paint = twin._paint
	_floor = twin._floor
	_eye = Vector3i.MIN
	twin.free()


func _exit_tree() -> void:
	if _twin != null: # o mundo fechou no meio
		_twin.free()
		_twin = null
		_busy = false


static func _slice() -> int:
	return Time.get_ticks_usec() + (RUSH_US if rushed else SLICE_US)


## Ainda há rua por desenhar? (a tela de entrada espera)
func drawing() -> bool:
	return _busy or _stale


## Larga o quadro quando a fatia dele acabou.
func _breathe() -> void:
	if _until > 0 and Time.get_ticks_usec() > _until:
		await Engine.get_main_loop().process_frame
		_until = _slice()


func rebuild(roads: Dictionary, walls: Dictionary, wet := Callable()) -> void:
	for child in get_children():
		child.queue_free()
	_floor = null
	kinds = {}
	var highway: Dictionary = load("res://Scenes/render/highway_layer.gd").covered
	var done := 0
	for cell in roads:
		done += 1
		if done & 255 == 0:
			await _breathe()
		var kind := String(roads[cell].get("avenue", ""))
		if kind != "" and not highway.has(cell):
			kinds[cell] = kind
	if kinds.is_empty():
		return
	await _fill(walls, wet)
	plan = await plan_of(kinds, _breathe if _until > 0 else Callable())
	await _lay()
	await _furnish(walls)


## O miolo da quadra: o chão livre até `APRON` células depois da calçada é cimento também, e não capim na porta da loja.
func _fill(walls: Dictionary, wet: Callable) -> void:
	var highway: Dictionary = load("res://Scenes/render/highway_layer.gd").covered
	var edge: Array = kinds.keys().filter(func(cell: Vector2i) -> bool: return kinds[cell] == "c")
	for _step in APRON:
		await _breathe()
		var next: Array = []
		for cell: Vector2i in edge:
			if next.size() & 63 == 63:
				await _breathe()
			for dir in [Vector2i.RIGHT, Vector2i.LEFT, Vector2i.DOWN, Vector2i.UP]:
				var near: Vector2i = cell + dir
				if not kinds.has(near) and not highway.has(near) and not walls.has(near) and not (wet.is_valid() and wet.call(near)):
					kinds[near] = "+"
					next.append(near)
		edge = next


## Cada célula da pista: o rumo da rua (`down` = norte-sul), a posição na largura, a largura, e a quantas células está o cruzamento à frente e atrás
## (15 = longe). No cruzamento, `wide` é 0. Pura.
static func plan_of(cells: Dictionary, rest := Callable()) -> Dictionary:
	var across: Dictionary = await _runs(cells, Vector2i.RIGHT, rest)
	var along: Dictionary = await _runs(cells, Vector2i.DOWN, rest)
	var out := {}
	var done := 0
	for cell in across:
		done += 1
		if done & 127 == 0 and rest.is_valid():
			await rest.call()
		var row: Vector2i = across[cell] # x = posição no trecho, y = comprimento
		var column: Vector2i = along[cell]
		if row.y > BROAD and column.y > BROAD:
			out[cell] = {"down": false, "side": 0, "wide": 0, "ahead": 0, "behind": 0}
		elif row.y <= column.y:
			out[cell] = {"down": true, "side": row.x, "wide": row.y, "ahead": 15, "behind": 15}
		else:
			out[cell] = {"down": false, "side": column.x, "wide": column.y, "ahead": 15, "behind": 15}
	for cell: Vector2i in out:
		done += 1
		if done & 127 == 0 and rest.is_valid():
			await rest.call()
		if out[cell].wide != 0:
			continue
		for dir in [Vector2i.RIGHT, Vector2i.LEFT, Vector2i.DOWN, Vector2i.UP]:
			for far in range(1, 15):
				var near: Dictionary = out.get(cell + dir * far, {})
				if near.is_empty() or near.wide == 0 or near.down != (dir.x == 0):
					break
				var key := "behind" if dir.x + dir.y > 0 else "ahead"
				near[key] = mini(near[key], far)
	return out


static func _runs(cells: Dictionary, dir: Vector2i, rest: Callable) -> Dictionary:
	var out := {}
	var done := 0
	for cell: Vector2i in cells:
		done += 1
		if done & 255 == 0 and rest.is_valid():
			await rest.call()
		if cells[cell] != "a" or cells.get(cell - dir, "") == "a":
			continue
		var length := 1
		while cells.get(cell + dir * length, "") == "a":
			length += 1
		for i in length:
			out[cell + dir * i] = Vector2i(i, length)
	return out


func _lay() -> void:
	var box := Rect2i(kinds.keys()[0], Vector2i.ONE)
	for cell: Vector2i in kinds:
		box = box.expand(cell).expand(cell + Vector2i.ONE)
	box = box.grow(1)
	var data := PackedByteArray()
	data.resize(box.size.x * box.size.y * 4)
	var done := 0
	for cell: Vector2i in kinds:
		done += 1
		if done & 127 == 0:
			await _breathe()
		var at := ((cell.y - box.position.y) * box.size.x + cell.x - box.position.x) * 4
		var street: Dictionary = plan.get(cell, {})
		data[at] = int(KIND[kinds[cell]]) + (8 if street.get("down", false) else 0)
		if not street.is_empty():
			data[at + 1] = mini(street.side, 15) * 16 + mini(street.wide, 15)
			data[at + 2] = street.ahead * 16 + street.behind
		data[at + 3] = 255
	_paint = ShaderMaterial.new()
	_paint.shader = PAINT
	_paint.set_shader_parameter("cells", ImageTexture.create_from_image(Image.create_from_data(box.size.x, box.size.y, false, Image.FORMAT_RGBA8, data)))
	_paint.set_shader_parameter("origin", Vector2(box.position))
	_paint.set_shader_parameter("cell_size", Grid.CELL)
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	tool.set_normal(Vector3.UP)
	var strips: Array[Rect2i] = await _strips(box)
	for run: Rect2i in strips:
		done += 1
		if done & 63 == 0:
			await _breathe()
		var a := Vector2(run.position) * Grid.CELL
		var b := Vector2(run.end) * Grid.CELL
		var corners := [_at(a.x, a.y), _at(b.x, a.y), _at(b.x, b.y), _at(a.x, b.y)]
		for i in [0, 1, 2, 0, 2, 3]:
			tool.add_vertex(corners[i])
	_floor = MeshInstance3D.new()
	_floor.name = "Asphalt"
	_floor.mesh = tool.commit()
	_floor.material_override = _paint
	_floor.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_floor.layers = preload("res://Scenes/render/planar_mirror.gd").HIDDEN_LAYER
	add_child(_floor)


## As células em faixas de uma linha; onde o mundo é plano, a faixa igual da linha de baixo se junta à de cima.
func _strips(box: Rect2i) -> Array[Rect2i]:
	var out: Array[Rect2i] = []
	var open := {}
	var most := 8 if Grid.hill_nx > 0 else 1 << 20
	for y in range(box.position.y, box.end.y):
		await _breathe()
		var now := {}
		var x := box.position.x
		while x < box.end.x:
			if not kinds.has(Vector2i(x, y)):
				x += 1
				continue
			var from := x
			var arched := Grid.spans.has(Vector2i(x, y)) # a ponte sobe: célula a célula
			while kinds.has(Vector2i(x, y)) and x - from < (1 if arched else most) and (arched or not Grid.spans.has(Vector2i(x, y))):
				x += 1
			var key := Vector2i(from, x)
			if open.has(key) and Grid.hill_nx == 0 and not arched:
				out[open[key]].size.y += 1
				now[key] = open[key]
			else:
				now[key] = out.size()
				out.append(Rect2i(from, y, x - from, 1))
		open = now
	return out


static func _at(x: float, z: float) -> Vector3:
	return Vector3(x, Grid.lift_at(x, z) + Y, z)


# --- mobiliário ---------------------------------------------------------------

const POLE := Color("4a4f54")
## #214: o mobiliário em metros de rua de verdade (`Grid.units` leva à unidade do desenho): escrito direto em unidades, tudo saía 1,5 vez a conta
const TREE_TRUNK_M := Vector2(3.1, 3.7) ## até onde a copa começa: acima do toldo, do ônibus e de quem passa
const TREE_CROWN_M := Vector2(1.9, 2.5) ## meia altura da copa
const TREE_WIDE_M := Vector2(1.5, 1.9) ## raio da copa com a calçada livre atrás
const TREE_TIGHT_M := 1.05 ## ... e com a fachada logo ali: não entra na parede
const PLATE_LOW_M := 2.1 ## da calçada à borda de baixo da placa
const STOP_M := 0.36 ## raio do octógono
const SPEED_M := 0.30
const SIGNAL_LOW_M := 5.0 ## da pista à caixa do semáforo que pende sobre ela
const SIGNAL_SIDE_M := 2.4 ## e da calçada à caixa do poste
const SIGNAL_HEAD_M := 0.93
const BIN_M := Vector3(0.45, 1.0, 0.45)
const BACK := Color("7d8285")
const District := preload("res://Scenes/render/urban_district.gd")
const LEAF := [Color("5d7f3f"), Color("6d8c46"), Color("4f7239")]


func _furnish(walls: Dictionary) -> void:
	for kind: Array in await furniture(walls):
		await _scatter(kind[0], kind[1], kind[2], kind[0] == "Lamps")


## O mobiliário da rua: [nome, malha, [[Transform3D, cor], ...]] de cada espécie.
func furniture(walls: Dictionary) -> Array:
	var boxes: Array = [] # [Transform3D, Color]
	var plates := {"stop": [], "word": [], "round": [], "speed": [], "red": [], "crown": [], "trunk": []}
	await _breathe()
	var corners := _corners()
	for spot in corners:
		if maxi(int(spot.street.wide), int(spot.cross)) >= AVENUE or int(spot.street.wide) >= 4 and int(spot.cross) >= 4 and Scenery.cell_hash(spot.block, 71) < (0.12 if Country.small else 0.45):
			_signal(boxes, plates, spot)
		else:
			_stop(boxes, plates, spot)
	var done := 0
	for cell: Vector2i in kinds:
		done += 1
		if done & 127 == 0:
			await _breathe()
		if kinds[cell] != "c" or walls.has(cell) or Grid.spans.has(cell):
			continue
		var curb := _curb_of(cell)
		if curb == Vector2i.ZERO or _near_corner(cell):
			continue
		var at := _at((cell.x + 0.5 + curb.x * 0.28) * Grid.CELL, (cell.y + 0.5 + curb.y * 0.28) * Grid.CELL)
		var step := cell.y if curb.x != 0 else cell.x
		var luck := Scenery.cell_hash(cell, 72)
		if step % 6 == 0 and luck < 0.8:
			if bare.has(cell) or luck < District.grime_at(cell) * 0.7: # #1504: no bairro sujo, menos árvore
				continue
			var share := luck / 0.8
			var trunk := Grid.units(lerpf(TREE_TRUNK_M.x, TREE_TRUNK_M.y, share))
			var half := Grid.units(lerpf(TREE_CROWN_M.x, TREE_CROWN_M.y, share))
			boxes.append([Transform3D(Basis.from_scale(Vector3(0.62, 0.03, 0.62)), at + Vector3(0, 0.005, 0)), Color("5b4a38")])
			plates.trunk.append([Transform3D(Basis.from_scale(Vector3(0.12, trunk + half * 0.4, 0.12)), at + Vector3(0, (trunk + half * 0.4) / 2.0, 0)), Color("5e4b3a")])
			var wide := Grid.units(TREE_TIGHT_M if walls.has(cell - curb) or walls.has(cell - curb * 2) else lerpf(TREE_WIDE_M.x, TREE_WIDE_M.y, share))
			plates.crown.append([Transform3D(Basis.from_scale(Vector3(wide, half, wide)), at + Vector3(0, trunk + half, 0)), District.soot(LEAF[int(luck * 97.0) % 3], cell)])
		elif step % 23 == 11:
			var bin := BIN_M * Grid.units(1.0)
			boxes.append([Transform3D(Basis.from_scale(bin), at + Vector3(0, bin.y / 2.0, 0)), Color("3f6b52")])
		elif step % 41 == 9 and int(plan.get(cell + curb, {}).get("wide", 0)) >= 4: # a placa de velocidade
			var round := Grid.units(SPEED_M)
			var plate := at + Vector3(0, Grid.units(PLATE_LOW_M) + round, 0)
			_pole(boxes, at, Grid.units(PLATE_LOW_M) + round * 1.8)
			var face := Vector3(0, 0, 1) if curb.x != 0 else Vector3(1, 0, 0)
			_back(boxes, plates.round, plate, face, round)
			plates.round.append([_facing(plate, face, Vector3(round, round, 0.03)), Color("c22a22")])
			plates.round.append([_facing(plate + face * 0.012, face, Vector3(round * 0.8, round * 0.8, 0.03)), Color("f2f2ee")])
			plates.speed.append([_facing(plate + face * 0.032, face, Vector3.ONE), Color("15181b")])
	var cube := BoxMesh.new()
	return [["Poles", cube, boxes], ["StopPlates", _disc(8), plates.stop], ["StopWords", _word("PARE", Grid.units(0.16)), plates.word], ["RoundPlates", _disc(24), plates.round],
		["SpeedWords", _word("40", Grid.units(0.2)), plates.speed], ["Trunks", _tube(), plates.trunk], ["Crowns", _crown(), plates.crown], ["Lamps", cube, plates.red]]


## Os cantos em que uma rua chega a um cruzamento, um por sentido de chegada: a célula de calçada à direita de quem chega.
func _corners() -> Array:
	var out: Array = []
	for cell: Vector2i in plan:
		var street: Dictionary = plan[cell]
		if street.wide < 3 or not (street.ahead == 1 or street.behind == 1):
			continue
		# quem anda para baixo (ou para a direita) tem o cruzamento em `ahead`; mão direita
		for way: int in [1, -1]:
			if (street.ahead if way > 0 else street.behind) != 1:
				continue
			var go := Vector2i(0, way) if street.down else Vector2i(way, 0)
			var right := Vector2i(-go.y, go.x)
			var beside := cell + right
			if kinds.get(beside, "") != "c":
				continue
			var cross := 0 # a largura da rua que se cruza
			while plan.get(cell + go * (cross + 1), {"wide": 1}).wide == 0:
				cross += 1
			out.append({"cell": beside, "go": go, "right": right, "street": street, "cross": cross, "block": (cell + go * 2) / 9})
	return out


func _curb_of(cell: Vector2i) -> Vector2i:
	for dir in [Vector2i.RIGHT, Vector2i.LEFT, Vector2i.DOWN, Vector2i.UP]:
		if kinds.get(cell + dir, "") == "a":
			return dir
	return Vector2i.ZERO


func _near_corner(cell: Vector2i) -> bool:
	var road: Dictionary = plan.get(cell + _curb_of(cell), {})
	return road.is_empty() or int(road.wide) == 0 or int(road.ahead) <= 2 or int(road.behind) <= 2


func _pole(boxes: Array, at: Vector3, tall: float, thick := 0.05) -> void:
	boxes.append([Transform3D(Basis.from_scale(Vector3(thick, tall, thick)), at + Vector3(0, tall / 2.0, 0)), POLE])


static func _facing(at: Vector3, face: Vector3, size: Vector3) -> Transform3D:
	return Transform3D(Basis(Vector3.UP, atan2(face.x, face.z)) * Basis.from_scale(size), at)


func _spot(spot: Dictionary) -> Vector3:
	var cell: Vector2i = spot.cell
	return _at((cell.x + 0.5 - spot.right.x * 0.3 + spot.go.x * 0.2) * Grid.CELL, (cell.y + 0.5 - spot.right.y * 0.3 + spot.go.y * 0.2) * Grid.CELL)


func _stop(boxes: Array, plates: Dictionary, spot: Dictionary) -> void:
	var at := _spot(spot)
	var face := Vector3(-spot.go.x, 0, -spot.go.y)
	var wide := Grid.units(STOP_M)
	var plate := at + Vector3(0, Grid.units(PLATE_LOW_M) + wide, 0)
	_pole(boxes, at, Grid.units(PLATE_LOW_M) + wide * 1.8)
	_back(boxes, plates.stop, plate, face, wide)
	plates.stop.append([_facing(plate, face, Vector3(wide, wide, 0.03)), Color("f2f2ee")])
	plates.stop.append([_facing(plate + face * 0.01, face, Vector3(wide * 0.88, wide * 0.88, 0.03)), Color("b3221c")])
	plates.word.append([_facing(plate + face * 0.03, face, Vector3.ONE), Color("ffffff")])


## O verso da placa: chapa cinza fosca, com as duas travessas que a prendem ao poste.
func _back(boxes: Array, pieces: Array, at: Vector3, face: Vector3, radius: float) -> void:
	pieces.append([_facing(at - face * 0.008, face, Vector3(radius, radius, 0.03)), BACK])
	for up in [-0.4, 0.4]:
		boxes.append([_facing(at - face * 0.03 + Vector3(0, radius * up, 0), face, Vector3(radius * 1.3, 0.025, 0.02)), BACK.darkened(0.25)])


## O semáforo: o poste no canto, o braço sobre a pista e a caixa de três luzes virada para quem chega.
func _signal(boxes: Array, plates: Dictionary, spot: Dictionary) -> void:
	var at := _spot(spot)
	var face := Vector3(-spot.go.x, 0, -spot.go.y)
	var over := Vector3(-spot.right.x, 0, -spot.right.y)
	var head_tall := Grid.units(SIGNAL_HEAD_M)
	var high := Grid.units(SIGNAL_LOW_M) + head_tall
	_pole(boxes, at, high + 0.05, 0.1)
	var reach := 1.7 if int(spot.street.wide) < AVENUE else 3.4 # na avenida a faixa fica depois das vagas
	boxes.append([Transform3D(Basis.from_scale(over.abs() * reach + Vector3(0.06, 0.06, 0.06)), at + Vector3(0, high, 0) + over * reach / 2.0), POLE])
	for head in [at + over * reach + Vector3(0, high - head_tall / 2.0, 0), at + Vector3(0, Grid.units(SIGNAL_SIDE_M) + head_tall / 2.0, 0) + face * 0.11]:
		boxes.append([_facing(head, face, Vector3(0.24, head_tall, 0.14)), Color("1d2023")])
		var stop: bool = spot.street.down
		for i in 3:
			var on: bool = i == (0 if stop else 2)
			var tone: Color = [Color("ff3524"), Color("ffb21e"), Color("2fe06b")][i]
			(plates.red if on else boxes).append([_facing(head + Vector3(0, 0.19 - i * 0.19, 0) + face * 0.075, face, Vector3(0.13, 0.13, 0.02)), tone if on else tone.darkened(0.75)])


## #214: o poste, a placa e a árvore de rua entre a câmera e quem se joga se abrem, como as outras árvores (`arm_veil.gd`). Só a peça que está ali sai do bloco e vai para
## o material que recorta: recortar ponto a ponto tira da placa a rejeição antecipada, mesmo onde nada se abre, e o bloco inteiro pagava por um poste.
func _veil_near() -> void:
	var arm := Veil.told()
	var camera := get_viewport().get_camera_3d() if arm > 0.0 else null
	var from := camera.global_position if camera != null else Vector3.ZERO
	var to := from - camera.global_basis.z * arm if camera != null else Vector3.ZERO
	var eye := Vector3i(from.floor()) if camera != null else Vector3i.MAX
	var end := Vector3i(to.floor())
	if eye == _eye and end == _end:
		return
	_eye = eye
	_end = end
	for child in get_children():
		if child.has_meta("spots"):
			_open_pieces(child, _pieces_at(child, Vector2(from.x, from.z), Vector2(to.x, to.z)) if camera != null else PackedInt32Array())


## As peças do bloco, vistas de cima, na esfera do olho ou no caminho até o corpo.
static func _pieces_at(node: MultiMeshInstance3D, from: Vector2, to: Vector2) -> PackedInt32Array:
	var out := PackedInt32Array()
	var middle := Vector2(node.position.x, node.position.z)
	var wide: float = 16.0 + OPEN_BALL + OPEN_SLACK + float(node.get_meta("reach"))
	if not (Rect2(middle, Vector2.ZERO).grow(wide).has_point(from) or Rect2(middle, Vector2.ZERO).grow(wide).has_point(to)):
		return out
	var spots: PackedVector3Array = node.get_meta("spots") # x, z e raio, no bloco
	from -= middle
	to -= middle
	for i in spots.size():
		var at := Vector2(spots[i].x, spots[i].y)
		var grown := spots[i].z + OPEN_SLACK
		if at.distance_to(from) < OPEN_BALL + grown or at.distance_to(Geometry2D.get_closest_point_to_segment(at, from, to)) < OPEN_TUBE + grown:
			out.append(i)
	return out


## Como a peça `i` fica no bloco: no lugar dela, ou encolhida a nada enquanto está em `picked` (desenhada à parte). Pura.
static func in_block(home: Array, picked: PackedInt32Array, i: int) -> Transform3D:
	return Transform3D(Basis.from_scale(Vector3.ZERO), home[i].origin) if picked.has(i) else home[i]


## Tira do bloco as peças `picked` (e devolve as de antes) e as desenha à parte, com o material que se abre.
func _open_pieces(node: MultiMeshInstance3D, picked: PackedInt32Array) -> void:
	var before: PackedInt32Array = node.get_meta("opened", PackedInt32Array())
	if before == picked:
		return
	node.set_meta("opened", picked)
	var block := node.multimesh
	var home: Array = node.get_meta("home")
	for i in before:
		if not picked.has(i):
			block.set_instance_transform(i, in_block(home, picked, i))
	var apart: MultiMeshInstance3D = node.get_node_or_null("Opened")
	if apart == null:
		apart = MultiMeshInstance3D.new()
		apart.name = "Opened"
		apart.multimesh = MultiMesh.new()
		apart.multimesh.transform_format = MultiMesh.TRANSFORM_3D
		apart.multimesh.use_colors = true
		apart.multimesh.mesh = block.mesh
		apart.material_override = _street_paint(node.get_meta("glowing"), true)
		apart.cast_shadow = node.cast_shadow
		node.add_child(apart)
	apart.visible = not picked.is_empty()
	apart.multimesh.instance_count = picked.size()
	for k in picked.size():
		var i := picked[k]
		apart.multimesh.set_instance_transform(k, home[i])
		apart.multimesh.set_instance_color(k, block.get_instance_color(i))
		if not before.has(i):
			block.set_instance_transform(i, in_block(home, picked, i))


static func _street_paint(glowing: bool, near: bool) -> Material:
	return Shared.once("street%d%d" % [int(glowing), int(near)], func() -> Material:
		if not near:
			var plain := StandardMaterial3D.new()
			plain.vertex_color_use_as_albedo = true
			plain.vertex_color_is_srgb = true
			plain.roughness = 0.75
			if glowing:
				plain.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
			return plain
		var shader := Shader.new()
		shader.code = "shader_type spatial;\n" + ("render_mode unshaded;\n" if glowing else "") + Veil.CHUNK + "void fragment() {\n" + Veil.CUT + """
	ALBEDO = mix(pow((COLOR.rgb + 0.055) / 1.055, vec3(2.4)), COLOR.rgb / 12.92, lessThan(COLOR.rgb, vec3(0.04045)));
	ROUGHNESS = 0.75;
}
"""
		var material := ShaderMaterial.new()
		material.shader = shader
		return material)


func _scatter(label: String, mesh: Mesh, pieces: Array, glowing := false) -> void:
	if pieces.is_empty():
		return
	var chunks := {} # em quadrados de 32 células: cada um some sozinho ao longe e fora do quadro
	for piece in pieces:
		var key := Vector2i((Vector2(piece[0].origin.x, piece[0].origin.z) / 32.0).floor())
		(chunks.get_or_add(key, []) as Array).append(piece)
	var material := _street_paint(glowing, false)
	var bounds := mesh.get_aabb()
	for key in chunks:
		await _breathe()
		var multi := MultiMesh.new()
		multi.transform_format = MultiMesh.TRANSFORM_3D
		multi.use_colors = true
		multi.mesh = mesh
		multi.instance_count = chunks[key].size()
		var middle := Vector3((key.x + 0.5) * 32.0, 0, (key.y + 0.5) * 32.0)
		var spots := PackedVector3Array()
		var home: Array = []
		var reach := 0.0
		for i in chunks[key].size():
			var at: Transform3D = chunks[key][i][0]
			at.origin -= middle
			var box: AABB = at * bounds
			var round := Vector2(box.size.x, box.size.z).length() / 2.0
			spots.append(Vector3(box.get_center().x, box.get_center().z, round))
			home.append(at)
			reach = maxf(reach, round)
			multi.set_instance_transform(i, at)
			multi.set_instance_color(i, chunks[key][i][1])
		var node := MultiMeshInstance3D.new()
		node.name = label
		node.multimesh = multi
		node.material_override = material
		node.set_meta("glowing", glowing)
		node.set_meta("spots", spots)
		node.set_meta("home", home)
		node.set_meta("reach", reach)
		node.position = middle
		node.visibility_range_end = FAR if label != "Crowns" else FAR * 2.0
		if label not in ["Crowns", "Trunks"]:
			node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		add_child(node, true)
		_eye = Vector3i.MIN # a peça nasce aos poucos: `_veil_near` olha de novo


## Um disco (ou octógono) de pé, de raio 1, com a face para +Z.
static func _disc(sides: int) -> Mesh:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	for back in [1.0, -1.0]:
		tool.set_normal(Vector3(0, 0, back))
		for i in sides:
			var a := TAU * (i + 0.5) / sides
			var b := TAU * (i + 1.5) / sides
			var ring := [Vector3(cos(b), sin(b), 0.5 * back), Vector3(cos(a), sin(a), 0.5 * back)]
			if back < 0.0:
				ring.reverse()
			tool.add_vertex(Vector3(0, 0, 0.5 * back))
			tool.add_vertex(ring[0])
			tool.add_vertex(ring[1])
	return tool.commit()


static func _word(text: String, tall: float) -> Mesh:
	var mesh := TextMesh.new()
	mesh.text = text
	mesh.font_size = 32
	mesh.pixel_size = tall / 32.0
	mesh.depth = 0.004
	return mesh


static func _tube() -> Mesh:
	var mesh := CylinderMesh.new()
	mesh.top_radius = 0.38
	mesh.bottom_radius = 0.5
	mesh.height = 1.0
	mesh.radial_segments = 7
	mesh.rings = 1
	return mesh


## A copa: uma esfera de poucos lados com a superfície em gomos, para não parecer uma bola.
static func _crown() -> Mesh:
	var ball := SphereMesh.new()
	ball.radius = 1.0
	ball.height = 2.0
	ball.radial_segments = 14
	ball.rings = 8
	var arrays := ball.get_mesh_arrays()
	var points: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	for i in points.size():
		var p := points[i]
		points[i] = p * (0.88 + 0.13 * sin(p.x * 7.0 + p.y * 3.0) * cos(p.z * 6.0 - p.y * 4.0))
	arrays[Mesh.ARRAY_VERTEX] = points
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return mesh
