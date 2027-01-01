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
	return Vector3((cell.x + 0.5) * CELL, height + lift_of(cell), (cell.y + 0.5) * CELL)


## O mesmo ponto no plano do lote (#308): as peças de um prédio são montadas no plano e o prédio inteiro sobe para o patamar dele.
static func flat(cell: Vector2i, height: float = 0.0) -> Vector3:
	return Vector3((cell.x + 0.5) * CELL, height, (cell.y + 0.5) * CELL)


## #308 (ADR-0072): o relevo que o motor diz (`GET /world/relief`): a altura do chão em unidades por CANTO de célula, `hill_nx` cantos por
## linha. Vazio = mundo plano: `hilly()` é falso e toda leitura devolve 0 sem conta nenhuma. A lista é trocada inteira, nunca mudada no lugar
## (o terreno a lê de outro fio).
static var hills := PackedFloat32Array()
static var spans: Dictionary = {} ## #1369: célula de ponte -> [eixo, de, até, subida, ...] (`bridges.gd`): o tabuleiro em arco que soma ao chão
static var hill_nx := 0
static var hill_ny := 0
static var hill_top := 0.0 ## #308: o ponto mais alto do relevo (unidades); 0 no mundo plano


## #1427: o mar do motor: o nível dele (unidades), as células, e até onde o corpo afunda (dali em diante nada, com a cabeça de fora). Sem mar, -INF.
const SWIM_M := 1.25
const DEEP_M := 6.0 ## quanto o fundo está abaixo do nível do mar onde o mapa acaba
static var readers: Array[Callable] = [] ## quem lê o relevo noutro fio: é chamado antes de cada troca, e acaba a conta ali
static var sea_level := -INF
static var sea := PackedByteArray()
static var _afloat := -INF


static func use_sea(level_m: float, cells: PackedByteArray) -> void:
	if cells.size() != (hill_nx - 1) * (hill_ny - 1) or hill_nx == 0:
		sea_level = -INF
		_afloat = -INF
		sea = PackedByteArray()
		return
	sea_level = level_m / cell_meters
	_afloat = sea_level - SWIM_M / cell_meters
	sea = cells


static func is_sea(cell: Vector2i) -> bool:
	return not sea.is_empty() and cell.x >= 0 and cell.y >= 0 and cell.x < hill_nx - 1 and cell.y < hill_ny - 1 and sea[cell.y * (hill_nx - 1) + cell.x] > 0


## A altura do chão `far` unidades além de uma borda que está em `edge`: desce (ou sobe) até o plano 0; no mundo com mar, até o fundo dele.
static func beyond(edge: float, far: float) -> float:
	var end := 0.0 if sea.is_empty() else sea_level - DEEP_M / cell_meters
	return end + (edge - end) * apron_fall(far)


static func hilly() -> bool:
	return hill_nx > 0


static func _before_change() -> void:
	for call in readers:
		if call.is_valid():
			call.call()


static func clear_hills() -> void:
	_before_change()
	hills = PackedFloat32Array()
	hill_nx = 0
	hill_ny = 0
	hill_top = 0.0
	use_sea(0.0, PackedByteArray())


## `corners`: metros por canto (Float32 little-endian, linha a linha; `width` × `height` células), como o motor manda.
static func use_hills(corners: PackedByteArray, width: int, height: int) -> void:
	var made := corners.to_float32_array()
	if made.size() != (width + 1) * (height + 1) or width <= 0:
		clear_hills()
		return
	_before_change()
	hill_top = 0.0
	for i in made.size():
		made[i] /= cell_meters
		hill_top = maxf(hill_top, made[i])
	hills = made
	hill_nx = width + 1
	hill_ny = height + 1


## A altura do chão no centro da célula (na malha: o meio da diagonal que a divide); 0 no mundo plano e fora do mapa.
static func lift_of(cell: Vector2i) -> float:
	if not spans.is_empty() and spans.has(cell):
		return lift_at((cell.x + 0.5) * CELL, (cell.y + 0.5) * CELL)
	if hill_nx == 0 or cell.x < 0 or cell.y < 0 or cell.x >= hill_nx - 1 or cell.y >= hill_ny - 1:
		return 0.0
	var i := cell.y * hill_nx + cell.x
	return maxf((hills[i] + hills[i + hill_nx + 1]) * 0.5, _afloat)


## Quanto a encosta segue além da borda do mapa (unidades) até a altura 0, onde o horizonte (`sky_backdrop.gd`) continua o chão.
const APRON: Array[float] = [3.0, 7.0, 12.0, 18.0, 24.0]


## A fração da altura da borda que o chão de fora ainda tem a `far` unidades dela: reta entre os anéis da malha (`hill_mesh.apron`).
static func apron_fall(far: float) -> float:
	var near := 0.0
	for ring in APRON:
		if far <= ring:
			return lerpf(1.0 - smoothstep(0.0, APRON[-1], near), 1.0 - smoothstep(0.0, APRON[-1], ring), (far - near) / (ring - near))
		near = ring
	return 0.0


## A altura do chão no ponto (x, z), pelos mesmos dois triângulos da malha (`terrain_surface.gd`); além da borda, a encosta que desce até o
## horizonte (a água do rio que sai do mapa e a câmera a acompanham).
static func lift_at(x: float, z: float) -> float:
	if spans.is_empty():
		return land_at(x, z)
	return land_at(x, z) + _arch(x, z).x


## A ponte no ponto: (altura do tabuleiro sobre o chão, quanto sobe por unidade ao longo, eixo). Sobe e desce sem quina.
static func _arch(x: float, z: float) -> Vector3:
	var span = spans.get(Vector2i(floori(x / CELL), floori(z / CELL)))
	if span == null:
		return Vector3.ZERO
	var t := clampf(((x if span[0] == 0 else z) / CELL - span[1]) / (span[2] - span[1]), 0.0, 1.0)
	return Vector3(span[3] * pow(sin(PI * t), 2.0), span[3] * PI * sin(TAU * t) / ((span[2] - span[1]) * CELL), span[0])


## O chão sem a ponte: a encosta e a água por baixo dela.
static func land_at(x: float, z: float) -> float:
	if hill_nx == 0:
		return 0.0
	if x < 0.0 or z < 0.0 or x > (hill_nx - 1) * CELL or z > (hill_ny - 1) * CELL:
		var edge := Vector2(clampf(x, 0.0, (hill_nx - 1) * CELL), clampf(z, 0.0, (hill_ny - 1) * CELL))
		return maxf(beyond(bed_at(edge.x, edge.y), edge.distance_to(Vector2(x, z))), _afloat)
	x = clampf(x / CELL, 0.0, hill_nx - 1.001)
	z = clampf(z / CELL, 0.0, hill_ny - 1.001)
	var cx := int(x)
	var cz := int(z)
	var u := x - cx
	var v := z - cz
	var i := cz * hill_nx + cx
	var h00 := hills[i]
	var h11 := hills[i + hill_nx + 1]
	if u >= v:
		var h10 := hills[i + 1]
		return maxf(h00 + u * (h10 - h00) + v * (h11 - h10), _afloat)
	var h01 := hills[i + hill_nx]
	return maxf(h00 + v * (h01 - h00) + u * (h11 - h01), _afloat)


## O chão de verdade dentro do mapa, com o fundo do mar (`lift_at` é onde um corpo fica: no fundo ele nadaria).
static func bed_at(x: float, z: float) -> float:
	if hill_nx == 0:
		return 0.0
	x = clampf(x / CELL, 0.0, hill_nx - 1.001)
	z = clampf(z / CELL, 0.0, hill_ny - 1.001)
	var i := int(z) * hill_nx + int(x)
	var u := x - int(x)
	var v := z - int(z)
	var corner := hills[i + 1] if u >= v else hills[i + hill_nx]
	return hills[i] + maxf(u, v) * (corner - hills[i]) + minf(u, v) * (hills[i + hill_nx + 1] - corner)


## O ponto na altura do chão dali, mais `above`.
static func on_ground(point: Vector3, above: float = 0.0) -> Vector3:
	return Vector3(point.x, lift_at(point.x, point.z) + above, point.z)


## A inclinação do chão na célula do ponto: quanto sobe por unidade em x e em z (média dos dois triângulos), e a folga que um plano com essa
## inclinação precisa para não ficar sob a malha (z do vetor). ZERO no mundo plano.
static func tilt_at(x: float, z: float) -> Vector3:
	if hill_nx == 0:
		if spans.is_empty():
			return Vector3.ZERO
		var arch := _arch(x, z)
		return Vector3(arch.y, 0.0, 0.0) if arch.z == 0.0 else Vector3(0.0, 0.0, arch.y)
	var cx := clampi(floori(x / CELL), 0, hill_nx - 2)
	var cz := clampi(floori(z / CELL), 0, hill_ny - 2)
	var i := cz * hill_nx + cx
	var h00 := hills[i]
	var h10 := hills[i + 1]
	var h01 := hills[i + hill_nx]
	var h11 := hills[i + hill_nx + 1]
	return Vector3((h10 - h00 + h11 - h01) * 0.5, absf(h00 + h11 - h10 - h01) * 0.25, (h01 - h00 + h11 - h10) * 0.5)


static func to_cell(point: Vector3) -> Vector2i:
	return Vector2i(floori(point.x / CELL), floori(point.z / CELL))


## #308: a base de uma peça de chão deitada na encosta do ponto: as arestas horizontais sobem com ela, a planta continua na grade.
static func laid(basis: Basis, at: Vector3) -> Basis:
	if hill_nx == 0 and spans.is_empty():
		return basis
	var tilt := tilt_at(at.x, at.z)
	for axis in 3:
		basis[axis].y += basis[axis].x * tilt.x + basis[axis].z * tilt.z
	return basis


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
