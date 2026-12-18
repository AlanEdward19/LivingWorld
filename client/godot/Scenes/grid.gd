extends RefCounted
## Células do servidor <-> espaço 3D. Uma célula = 1 unidade; Y é altura.

const CELL := 1.0

## ADR-0052: a escala que o motor diz (`GET /world/info`, `scale`); sem ela (servidor antigo), as medidas de antes.
static var cell_meters := 1.5
static var floor_meters := 1.5 ## antes do motor dizer: um andar de uma célula (o desenho de antes)
static var door_meters := 1.17
static var door_width_meters := 0.84
static var window_sill_meters := 0.6
static var window_meters := 0.54
static var trees: Dictionary = {} ## #214: a tabela de espécies do motor (`scale.trees`: youngShare, oldYears, species); vazia = o desenho de antes


## Aplica a escala do motor: metros de cada medida viram unidades da grade (uma célula = uma unidade).
static func use_scale(scale: Dictionary) -> void:
	if scale.is_empty():
		return
	cell_meters = maxf(float(scale.get("cellMeters", cell_meters)), 0.01)
	floor_meters = float(scale.get("floorMeters", floor_meters))
	door_meters = float(scale.get("doorMeters", door_meters))
	door_width_meters = float(scale.get("doorWidthMeters", door_width_meters))
	window_sill_meters = float(scale.get("windowSillMeters", window_sill_meters))
	window_meters = float(scale.get("windowMeters", window_meters))
	trees = scale.get("trees", {}) if scale.get("trees") is Dictionary else trees


## Metros em unidades da grade.
static func units(meters: float) -> float:
	return meters / cell_meters


## Altura de um andar em unidades (o motor diz; 2 unidades com 3 m por andar e 1,5 m por célula).
static func floor_height() -> float:
	return units(floor_meters)


static func to_world(cell: Vector2i, height: float = 0.0) -> Vector3:
	return Vector3((cell.x + 0.5) * CELL, height, (cell.y + 0.5) * CELL)


static func to_cell(point: Vector3) -> Vector2i:
	return Vector2i(floori(point.x / CELL), floori(point.z / CELL))


## #536: do mais perto do centro para o mais longe (empate: a ordem de antes). A ordenação nativa de pares [distância², posição] em vez
## de `sort_custom` com duas consultas por comparação (centenas de pessoas ou prédios na cidade grande: 10–20 ms no quadro da troca de vista).
static func nearest_first(ids: Array, by_id: Dictionary, center: Vector2) -> Array: ## `by_id[id].cell`
	var keyed: Array = []
	keyed.resize(ids.size())
	for i in ids.size():
		keyed[i] = Vector2(Vector2(by_id[ids[i]].cell).distance_squared_to(center), i)
	keyed.sort()
	var out: Array = []
	out.resize(ids.size())
	for i in keyed.size():
		out[i] = ids[int((keyed[i] as Vector2).y)]
	return out
