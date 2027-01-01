extends RefCounted
## #1447: a cidade inteira numa imagem só, para o mapa grande afastado: no máximo SIDE pixels de lado, com uma ou mais células por pixel. Pinta aos poucos, só
## o que o corpo conhece, e só enquanto o mapa grande está aberto.

const Tiles := preload("res://Scenes/map_tiles.gd")
const SIDE := 1024
const BYTES := SIDE * SIDE * 4 * 4 / 3 ## o máximo que ela ocupa na placa de vídeo, com as versões menores
const CHECK_EVERY := 64 ## quantos itens entre uma olhada no relógio e outra

var store
var unknown: Color
var texture: ImageTexture ## nulo até ficar pronta
var area := Rect2i() ## em células
var per_px := 1 ## células por pixel
var _image: Image
var _known := {} ## quadrado -> true
var _stages: Array = [] ## [lista, função]
var _at := 0


func start(p_area: Rect2i, knows: Callable) -> void:
	drop()
	if not p_area.has_area():
		return
	area = p_area
	per_px = maxi(ceili(maxi(area.size.x, area.size.y) / float(SIDE)), 1)
	_image = Image.create_empty(ceili(area.size.x / float(per_px)), ceili(area.size.y / float(per_px)), false, Image.FORMAT_RGB8)
	_image.fill(unknown)
	_stages = [
		[Tiles.blocks_in(Rect2(area.position, area.size - Vector2i.ONE)), func(block: Vector2i) -> void:
			if knows.call(block):
				_known[block] = true
				_fill(Rect2i(block * Tiles.BLOCK, Vector2i.ONE * Tiles.BLOCK), Tiles.LAND)],
		[store.roads.keys(), func(cell: Vector2i) -> void:
			if _known.has(Tiles.block_at(cell)) and store.roads.has(cell) and not Tiles.Roads.is_reserve(store.roads[cell]):
				_fill(Rect2i(cell, Vector2i.ONE), Tiles.ROAD)],
		[store.rivers.keys(), func(cell: Vector2i) -> void:
			if _known.has(Tiles.block_at(cell)):
				_fill(Rect2i(cell, Vector2i.ONE), Tiles.WATER)],
		[store.buildings.keys(), func(id: int) -> void:
			if store.buildings.has(id):
				var box := Rect2i(Tiles.box_of(store.buildings[id]))
				if _known.has(Tiles.block_at(box.get_center())):
					_fill(box, Tiles.HOUSE)]]


func _fill(cells: Rect2i, color: Color) -> void:
	var from := (cells.position - area.position) / per_px
	_image.fill_rect(Rect2i(from, (cells.size / per_px).max(Vector2i.ONE)), color)


func working() -> bool:
	return _image != null


## Verdadeiro = acaba de ficar pronta.
func step(budget_us: int) -> bool:
	if _image == null:
		return false
	var until := Time.get_ticks_usec() + budget_us
	while not _stages.is_empty():
		var items: Array = _stages[0][0]
		var work: Callable = _stages[0][1]
		while _at < items.size():
			for _i in mini(CHECK_EVERY, items.size() - _at):
				work.call(items[_at])
				_at += 1
			if Time.get_ticks_usec() >= until:
				return false
		_stages.pop_front()
		_at = 0
	_image.generate_mipmaps()
	texture = ImageTexture.create_from_image(_image)
	_image = null
	_known.clear()
	return true


func drop() -> void:
	texture = null
	_image = null
	_stages.clear()
	_known.clear()
	_at = 0
