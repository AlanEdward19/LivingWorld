extends RefCounted
## #1447: o chão dos mapas de quem joga, em quadrados de BLOCK células. Cada quadrado vira uma imagem pequena quando alguém o pede, e só é refeito se algo
## dentro dele mudou: nem um mapa nem o outro percorre a cidade por quadro.

signal painted()

const Roads := preload("res://Store/road_book.gd")
const BLOCK := 32
const PX := 4 ## pixels por célula
const LAND := Color("5f7350")
const WATER := Color("4a86b8")
const ROAD := Color("c4bca6")
const HOUSE := Color("7a6a5a")
const RIM := Color("2c2722")

var store
var tiles := {} ## quadrado -> ImageTexture
var in_block := {} ## quadrado -> {prédio: true}
var paints := 0 ## quantos quadrados foram pintados (o teste lê)
var _blocks_of := {} ## prédio -> quadrados que ele toca
var _wanted := {} ## quadrados pedidos e ainda não pintados


func setup(p_store) -> void:
	store = p_store
	store.reloaded.connect(func(_kind): reset())
	store.roads_changed.connect(_stale_all)
	store.buildings_changed.connect(func(ids: Array): ids.map(_place))
	store.building_removed.connect(func(id: int): _take(id))
	reset()


func reset() -> void:
	tiles.clear()
	_wanted.clear()
	in_block.clear()
	_blocks_of.clear()
	for id in store.buildings:
		_place(id)
	painted.emit()


## A rua mudou e o aviso não diz onde: o que está à vista se repinta aos poucos, com o desenho velho no lugar até lá.
func _stale_all() -> void:
	for block in tiles:
		_wanted[block] = true


func _place(id: int) -> void:
	_take(id)
	if not store.buildings.has(id):
		return
	var box := Rect2i(box_of(store.buildings[id]))
	var touched: Array = []
	for y in range(block_at(box.position).y, block_at(box.end - Vector2i.ONE).y + 1):
		for x in range(block_at(box.position).x, block_at(box.end - Vector2i.ONE).x + 1):
			var block := Vector2i(x, y)
			touched.append(block)
			in_block.get_or_add(block, {})[id] = true
			if tiles.has(block):
				_wanted[block] = true
	_blocks_of[id] = touched


func _take(id: int) -> void:
	for block in _blocks_of.get(id, []):
		in_block[block].erase(id)
		if tiles.has(block):
			_wanted[block] = true
	_blocks_of.erase(id)


static func block_at(cell: Vector2) -> Vector2i:
	return Vector2i((cell / BLOCK).floor())


static func middle_of(block: Vector2i) -> Vector2:
	return (Vector2(block) + Vector2(0.5, 0.5)) * BLOCK


## Os quadrados que tocam a área (em células).
static func blocks_in(area: Rect2) -> Array:
	var out: Array = []
	var from := block_at(area.position)
	var to := block_at(area.end)
	for y in range(from.y, to.y + 1):
		for x in range(from.x, to.x + 1):
			out.append(Vector2i(x, y))
	return out


## Desenha em `canvas`, que mede em células, os quadrados conhecidos da área; os que faltam ficam pedidos.
func draw_on(canvas: CanvasItem, area: Rect2, knows: Callable) -> void:
	for block in blocks_in(area):
		if not knows.call(block):
			continue
		var at := Rect2(Vector2(block * BLOCK), Vector2.ONE * BLOCK)
		if tiles.has(block):
			canvas.draw_texture_rect(tiles[block], at, false)
		else:
			canvas.draw_rect(at, LAND)
			_wanted[block] = true


func waiting() -> bool:
	return not _wanted.is_empty()


## Pinta o que foi pedido até gastar `budget_us`; um quadrado por vez, ao menos um.
func step(budget_us: int) -> void:
	if _wanted.is_empty():
		return
	var until := Time.get_ticks_usec() + budget_us
	while not _wanted.is_empty():
		var block: Vector2i = _wanted.keys()[0]
		_wanted.erase(block)
		tiles[block] = ImageTexture.create_from_image(_paint(block))
		paints += 1
		if Time.get_ticks_usec() >= until:
			break
	painted.emit()


func _paint(block: Vector2i) -> Image:
	var image := Image.create_empty(BLOCK * PX, BLOCK * PX, false, Image.FORMAT_RGB8)
	image.fill(LAND)
	var from := block * BLOCK
	for y in BLOCK:
		for x in BLOCK:
			var cell := from + Vector2i(x, y)
			if store.rivers.has(cell):
				image.fill_rect(Rect2i(x * PX, y * PX, PX, PX), WATER)
			elif store.roads.has(cell) and not Roads.is_reserve(store.roads[cell]):
				image.fill_rect(Rect2i(x * PX, y * PX, PX, PX), ROAD)
	for id in in_block.get(block, {}):
		var box := box_of(store.buildings[id])
		var on_image := Rect2i((box.position - Vector2(from)) * PX, box.size * PX)
		image.fill_rect(on_image, RIM) # o que sai da imagem o próprio motor recorta
		image.fill_rect(on_image.grow(-1), HOUSE)
	image.generate_mipmaps()
	return image


## O retângulo do prédio, em células.
static func box_of(building: Dictionary) -> Rect2:
	var at := Vector2(building.cell)
	var box := Rect2(at, Vector2.ONE)
	for entry in building.get("footprint", []):
		box = box.merge(Rect2(at + Vector2(entry.cell), Vector2.ONE))
	return box


static func middle(building: Dictionary) -> Vector2:
	return box_of(building).get_center()
