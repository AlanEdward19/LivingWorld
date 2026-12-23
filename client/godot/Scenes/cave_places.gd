extends RefCounted
## #308: os lugares de dormir das grutas, como o motor os diz (`/world/relief`: `caveBeds`, um grupo por boca). Quem está parado num deles está
## dentro da gruta: o boneco fica no piso dela, não em cima do morro; quem entra ou sai anda na encosta até a boca, desce por ela e segue a
## galeria. Sem gruta no mundo, tudo aqui responde na hora.

const Grid := preload("res://Scenes/grid.gd")
const CaveMesh := preload("res://Scenes/render/cave_mesh.gd")

const MAT_M := 0.12 ## a cama de palha

static var beds: Dictionary = {} ## célula -> índice da boca
static var _floors: Dictionary = {} ## célula de galeria com lugar -> altura do piso (unidades)
static var _mouths: Array[Vector2i] = []


static func use(view: Dictionary) -> void:
	beds = {}
	_floors = {}
	_mouths = []
	var groups: Array = view.get("caveBeds", [])
	if int(view.get("width", 0)) <= 0 or groups.is_empty():
		return
	var raw := Marshalls.base64_to_raw(String(view.caveFloors))
	for i in groups.size():
		var mouth := Vector2i(int(view.caveMouths[i].x), int(view.caveMouths[i].y))
		_mouths.append(mouth)
		if groups[i].is_empty():
			continue
		_floors.merge(CaveMesh.gallery(raw, int(view.width), mouth))
		for bed in groups[i]:
			beds[Vector2i(int(bed.x), int(bed.y))] = i


## Quanto quem está parado na célula fica abaixo da encosta (negativo); 0 fora de lugar de gruta.
static func sink(cell: Vector2i) -> float:
	return _floors[cell] + Grid.units(MAT_M) - Grid.lift_of(cell) if beds.has(cell) else 0.0


## O rumo de quem se deita: ao longo da galeria.
static func yaw_of(cell: Vector2i) -> float:
	return PI / 2.0 if _floors.has(cell + Vector2i(1, 0)) and _floors.has(cell + Vector2i(-1, 0)) else 0.0


## Quem está parado em algum lugar da gruta `index`: ids, em ordem.
static func sleepers(index: int, npcs: Dictionary) -> Array:
	var out := []
	for id in npcs:
		if beds.get(npcs[id].cell, -1) == index and npcs[id].get("route", []).size() < 2:
			out.append(id)
	out.sort()
	return out


## A rota de quem entra ou sai da gruta, como se anda: [células, alturas a mais por índice]. A célula da boca aparece duas vezes (a encosta e o
## piso, a descida pelo buraco). As outras rotas voltam como vieram.
static func route(cells: Array, heights: Dictionary) -> Array:
	if beds.is_empty() or cells.size() < 2:
		return [cells, heights]
	var from: int = beds.get(cells[0], -1)
	var to: int = beds.get(cells[-1], -1)
	if from < 0 and to < 0:
		return [cells, heights]
	var first := cells.find(_mouths[from]) if from >= 0 else -1 # até aqui, dentro
	var last := cells.rfind(_mouths[to]) if to >= 0 else cells.size() # daqui em diante, dentro
	var inside: bool = from >= 0 and from == to and cells.all(func(cell: Vector2i) -> bool: return _floors.has(cell))
	var out_cells := []
	var out_heights := {}
	for i in cells.size():
		var cell: Vector2i = cells[i]
		var deep: float = _floors.get(cell, 0.0) - Grid.lift_of(cell)
		if inside or i <= first or i >= last:
			if not inside and i == last:
				out_cells.append(cell)
			out_heights[out_cells.size()] = deep + (Grid.units(MAT_M) if beds.has(cell) and i in [0, cells.size() - 1] else 0.0)
			out_cells.append(cell)
			if not inside and i == first:
				out_cells.append(cell)
		else:
			if heights.has(i):
				out_heights[out_cells.size()] = heights[i]
			out_cells.append(cell)
	return [out_cells, out_heights]
