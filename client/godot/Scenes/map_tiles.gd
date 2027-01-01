extends RefCounted
## #1447: o chão dos mapas de quem joga, em quadrados de BLOCK células. Cada quadrado vira uma imagem pequena quando está à vista, e só é refeito se algo dentro
## dele mudou: nem um mapa nem o outro percorre a cidade por quadro. Os que não se veem há mais tempo saem quando o que há vivo passa de MOST_BYTES.
## O mapa grande afastado não usa quadrados: é uma imagem só (`map_overview.gd`).

signal painted()

const Roads := preload("res://Store/road_book.gd")
const BLOCK := 32
const FINE := 4
const SIZES := [FINE, 2, 1] ## pixels por célula: de perto, a meia distância e de longe
const MOST_BYTES := 24 * 1024 * 1024 ## na placa de vídeo
const ROADS_EVERY_MS := 5000 ## a rua que muda sem parar não repinta a vista sem parar
const LAND := Color("5f7350")
const WATER := Color("4a86b8")
const ROAD := Color("c4bca6")
const HOUSE := Color("7a6a5a")
const RIM := Color("2c2722")

var store
var tiles := {} ## Vector3i(quadrado, pixels por célula) -> ImageTexture; do que se vê há mais tempo ao mais recente. Nulo = só terra, nada a guardar
var bytes := 0 ## o que os vivos ocupam
var in_block := {} ## quadrado -> {prédio: true}
var paints := 0 ## quantos quadrados foram pintados (o teste lê)
var _blocks_of := {} ## prédio -> quadrados que ele toca
var _old := {} ## quadrados pintados cujo desenho já não vale: repintam-se quando alguém os vê
var _wanted := {} ## os que a última vista pediu
var _city := ""
var _built := Rect2i() ## os quadrados com prédio, em células
var _built_old := true
var _roads_changed := false
var _roads_at := -ROADS_EVERY_MS


func setup(p_store) -> void:
	store = p_store
	store.reloaded.connect(_on_reloaded)
	store.roads_changed.connect(func(): _roads_changed = true)
	store.buildings_changed.connect(func(ids: Array): ids.map(_place))
	store.building_removed.connect(func(id: int): _take(id))
	reset()


## A planta de uma casa que chega («Interior») não muda a cidade; um retrato novo da mesma cidade repinta aos poucos, sem apagar o que se vê.
func _on_reloaded(kind: String) -> void:
	if kind == "Interior":
		return
	var city := String(store.city.get("id", "")) if kind == "City" else ""
	if city == "" or city != _city:
		_city = city
		reset()
		return
	_index()
	_all_old()


func reset() -> void:
	tiles.clear()
	bytes = 0
	_wanted.clear()
	_old.clear()
	_index()
	painted.emit()


func _index() -> void:
	in_block.clear()
	_blocks_of.clear()
	for id in store.buildings:
		_place(id)


func _all_old() -> void:
	for key in tiles:
		_old[key] = true
	painted.emit()


## Duas vezes por segundo: a rua que mudou (o aviso não diz onde) repinta o que está à vista, com o desenho velho no lugar até lá.
func tick() -> void:
	if _roads_changed and Time.get_ticks_msec() - _roads_at >= ROADS_EVERY_MS:
		_roads_changed = false
		_roads_at = Time.get_ticks_msec()
		_all_old()


func _place(id: int) -> void:
	_take(id)
	if not store.buildings.has(id):
		return
	_blocks_of[id] = blocks_in(Rect2(box_of(store.buildings[id])).grow(-0.01))
	for block in _blocks_of[id]:
		in_block.get_or_add(block, {})[id] = true
		_spoil(block)


func _take(id: int) -> void:
	_built_old = true
	for block in _blocks_of.get(id, []):
		in_block[block].erase(id)
		_spoil(block)
	_blocks_of.erase(id)


func _spoil(block: Vector2i) -> void:
	for px in SIZES:
		var key := Vector3i(block.x, block.y, px)
		if tiles.has(key):
			_old[key] = true
			painted.emit()


## Até onde há cidade, em células: o que ela diz ocupar e os prédios fora disso.
func city_area() -> Rect2i:
	if _built_old:
		_built_old = false
		_built = Rect2i()
		for block in in_block:
			if not in_block[block].is_empty():
				var at := Rect2i(block * BLOCK, Vector2i.ONE * BLOCK)
				_built = _built.merge(at) if _built.has_area() else at
	var area: Rect2i = store.city.get("bounds", Rect2i())
	area = _built if not area.has_area() else area.merge(_built) if _built.has_area() else area
	return area.grow(BLOCK) if area.has_area() else area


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


## Quanto um quadrado ocupa na placa: quatro bytes por pixel, mais as versões menores.
static func tile_bytes(px: int) -> int:
	return BLOCK * px * BLOCK * px * 4 * 4 / 3


## O tamanho de quadrado para desenhar `many` deles a `scale` pixels por célula: o mais nítido que não sobra nem passa do teto.
static func fitting(scale: float, many: int) -> int:
	for px in SIZES:
		if px <= maxf(scale * 2.0, 1.0) and many * tile_bytes(px) <= MOST_BYTES:
			return px
	return SIZES[-1]


## Desenha em `canvas`, que mede em células, os quadrados conhecidos da área. O que falta fica pedido, e o que a vista anterior pedia e esta não, esquecido.
func draw_on(canvas: CanvasItem, area: Rect2, knows: Callable, scale: float) -> void:
	_wanted.clear()
	var blocks := blocks_in(area)
	var px := fitting(scale, blocks.size())
	var room := MOST_BYTES / tile_bytes(px) # o que não couber de uma vez fica só terra: pedir mais faria um tirar o outro sem fim
	for block in blocks:
		if not knows.call(block):
			continue
		var at := Rect2(Vector2(block * BLOCK), Vector2.ONE * BLOCK)
		var key := Vector3i(block.x, block.y, px)
		room -= 1
		var picture: ImageTexture = tiles.get(key)
		if picture == null:
			canvas.draw_rect(at, LAND)
		else:
			canvas.draw_texture_rect(picture, at, false)
			tiles.erase(key) # volta para o fim: é o visto por último
			tiles[key] = picture
		if room >= 0 and (not tiles.has(key) or _old.has(key)):
			_wanted[key] = true


func waiting() -> bool:
	return not _wanted.is_empty()


## O mapa fechou: ninguém mais espera por nada.
func forget_wanted() -> void:
	_wanted.clear()


## Pinta o que a vista pediu até gastar `budget_us`; um quadrado por vez, ao menos um.
func step(budget_us: int) -> void:
	if _wanted.is_empty():
		return
	var until := Time.get_ticks_usec() + budget_us
	for key in _wanted.keys():
		_wanted.erase(key)
		_keep(key, _paint(Vector2i(key.x, key.y), key.z))
		paints += 1
		if Time.get_ticks_usec() >= until:
			break
	painted.emit()


func _keep(key: Vector3i, image: Image) -> void:
	_old.erase(key)
	if tiles.get(key) != null:
		bytes -= tile_bytes(key.z)
	tiles.erase(key)
	tiles[key] = null if image == null else ImageTexture.create_from_image(image)
	if image != null:
		bytes += tile_bytes(key.z)
	while bytes > MOST_BYTES:
		var oldest: Vector3i = tiles.keys()[0]
		if tiles[oldest] != null:
			bytes -= tile_bytes(oldest.z)
		tiles.erase(oldest)
		_old.erase(oldest)


## Nulo = não há nada além de terra neste quadrado.
func _paint(block: Vector2i, px := FINE) -> Image:
	var image := Image.create_empty(BLOCK * px, BLOCK * px, false, Image.FORMAT_RGB8)
	image.fill(LAND)
	var from := block * BLOCK
	var bare := true
	for y in BLOCK:
		for x in BLOCK:
			var cell := from + Vector2i(x, y)
			if store.rivers.has(cell):
				image.fill_rect(Rect2i(x * px, y * px, px, px), WATER)
				bare = false
			elif store.roads.has(cell) and not Roads.is_reserve(store.roads[cell]):
				image.fill_rect(Rect2i(x * px, y * px, px, px), ROAD)
				bare = false
	for id in in_block.get(block, {}):
		if not store.buildings.has(id):
			continue
		var box := box_of(store.buildings[id])
		var on_image := Rect2i((box.position - Vector2(from)) * px, box.size * px)
		bare = false
		if px == FINE:
			image.fill_rect(on_image, RIM) # o que sai da imagem o próprio motor recorta
			on_image = on_image.grow(-1)
		image.fill_rect(on_image, HOUSE)
	if bare:
		return null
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
