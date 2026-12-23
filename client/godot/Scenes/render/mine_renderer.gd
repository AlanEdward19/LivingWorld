extends Node3D
## #308 (ADR-0072): na encosta, a boca de cada gruta (`/world/relief`) e a boca de cada mina (`/world/mines`): a armação de madeira com o
## sarilho sobre o poço e o monte de rejeito, do tamanho do que já se cavou. Uma malha só para tudo (uma chamada de desenho); mundo plano
## não tem nenhuma. Só mostra o que o motor diz; nada aqui muda o mundo.

const Grid := preload("res://Scenes/grid.gd")
const NumText := preload("res://Scenes/num_text.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const CavePlaces := preload("res://Scenes/cave_places.gd")

const HOLE := Color("08080a")
const STONE := Color("7d776c")
const SPOIL := Color("86725c")
const TIMBER := Color("7a5634")
const ROPE := Color("cdb98a")
const HEAP_RINGS := 4
const HEAP_SIDES := 16
const HOLE_HALF_M := 1.1
const HOLE_TALL_M := 2.2 ## quem entra some no escuro antes de descer

var caves: Dictionary = {} ## índice da boca -> ponto (para o mouse e para entrar)
var mines: Dictionary = {} ## id do local de trabalho -> ponto da boca em uso
var mouths: Array[Vector2i] = [] ## a célula de cada boca de gruta
var mine_list: Array = [] ## a última resposta de `/world/mines`
var pits: Array[Vector3] = [] ## onde não se pisa: (x, z, raio) de cada poço, monte e boca; a MESMA lista sempre (`npc_renderer.pits`)
var _mesh: MeshInstance3D
var _st: SurfaceTool
var _parts := {}


func _init() -> void:
	name = "Mines"
	_mesh = MeshInstance3D.new()
	var material := StandardMaterial3D.new()
	material.vertex_color_use_as_albedo = true
	material.roughness = 1.0
	_mesh.material_override = material
	add_child(_mesh)


func show_caves(list: Array) -> void:
	mouths.clear()
	for mouth in list:
		mouths.append(Vector2i(int(mouth.x), int(mouth.y)))
	redraw()


func show_mines(list: Array) -> void:
	if list == mine_list:
		return
	mine_list = list
	redraw()


func redraw() -> void:
	caves.clear()
	mines.clear()
	pits.clear()
	_mesh.mesh = null
	if not Grid.hilly() or (mouths.is_empty() and mine_list.is_empty()):
		return
	_st = SurfaceTool.new()
	_st.begin(Mesh.PRIMITIVE_TRIANGLES)
	for i in mouths.size():
		_cave(mouths[i])
		caves[i] = Grid.to_world(mouths[i], 0.5)
		_pit(mouths[i], Grid.units(HOLE_HALF_M))
	for mine in mine_list:
		for cut in mine.cuts:
			if bool(cut.shaft):
				var at := Vector2i(int(cut.x), int(cut.y))
				_shaft(at, mine.mouth != null and at == Vector2i(int(mine.mouth.x), int(mine.mouth.y)) and not bool(mine.spent))
				_pit(at, Grid.units(0.6))
				var heap = cut.get("heap")
				if heap != null:
					_pit(Vector2i(int(heap.x), int(heap.y)), Grid.units(float(heap.radiusMeters)))
					_heap(Vector2i(int(heap.x), int(heap.y)), Grid.units(float(heap.radiusMeters)), Grid.units(float(heap.heightMeters)))
		if mine.mouth != null:
			mines[int(mine.workplaceId)] = Grid.to_world(Vector2i(int(mine.mouth.x), int(mine.mouth.y)), 0.8)
	_mesh.mesh = _st.commit()
	_st = null


func _pit(cell: Vector2i, radius: float) -> void:
	var at := Grid.flat(cell)
	pits.append(Vector3(at.x, at.z, radius))


func _mine(id: int) -> Dictionary:
	for mine in mine_list:
		if int(mine.workplaceId) == id:
			return mine
	return {}


## A linha de células da frente de lavra da mina (o corte que a mostra).
func line_of(id: int) -> int:
	var mine := _mine(id)
	return -1 if mine.is_empty() or mine.cuts.is_empty() else int(mine.cuts[mine.cuts.size() - 1].y)


## Quem dorme na gruta `index` e quantos lugares há nela.
func shelter_text(index: int, npcs: Dictionary, names: Dictionary) -> String:
	var places: int = CavePlaces.beds.values().count(index)
	var here := CavePlaces.sleepers(index, npcs)
	if places == 0:
		return "sem lugar para dormir"
	if here.is_empty():
		return "%d lugares para dormir, todos vagos" % places if places > 1 else "1 lugar para dormir, vago"
	var who: Array = here.slice(0, 4).map(func(id) -> String: return String(names.get(id, "NPC %d" % int(id))))
	return "%d de %d lugares tomados: %s%s" % [here.size(), places, ", ".join(who), "…" if here.size() > 4 else ""]


## A mina em palavras: o que tira, a que fundura está a frente e quanto resta nela.
func describe(id: int) -> String:
	var mine := _mine(id)
	if mine.is_empty() or mine.cuts.is_empty():
		return "Mina"
	var face: Dictionary = mine.cuts[mine.cuts.size() - 1]
	var given = face.get("resourceName")
	var ore := String(given) if given != null else "minério"
	if bool(mine.spent):
		return "Mina esgotada · %d frentes abertas" % mine.cuts.size()
	if int(face.dug) < 1000:
		return "Mina de %s · cavando até o veio (%d%%), a %s m" % [ore, int(face.dug) / 10, NumText.decimal(float(face.depthMeters))]
	return "Mina de %s · %d frentes abertas · a de agora a %s m, com %d por tirar" % [ore, mine.cuts.size(), NumText.decimal(float(face.depthMeters)), int(face.left)]


## A boca da gruta: o vão escuro entre pedras, virado para baixo da encosta.
func _cave(cell: Vector2i) -> void:
	var at := Grid.to_world(cell)
	var tilt := Grid.tilt_at(at.x, at.z)
	var down := Vector2(-tilt.x, -tilt.z)
	down = down.normalized() if down.length() > 0.02 else Vector2(0, 1)
	var facing := Basis.looking_at(Vector3(-down.x, 0, -down.y), Vector3.UP) # +z local aponta para baixo da encosta
	var half := Grid.units(HOLE_HALF_M)
	var tall := Grid.units(HOLE_TALL_M)
	_add("hole", Transform3D(facing * Basis.from_scale(Vector3(half, tall, half * 0.75)), at + facing * Vector3(0, 0, half * 0.1)), HOLE)
	for i in 9: # as pedras do arco
		var angle := PI * float(i) / 8.0
		var size := Grid.units(0.42 + 0.3 * Scenery.cell_hash(cell, 31 + i))
		var spot := Vector3(cos(angle) * half * 1.12, sin(angle) * tall * 1.03, half * 0.35)
		_add("rock", Transform3D(facing * Basis(Vector3(1, 1, 0).normalized(), float(i)) * Basis.from_scale(Vector3.ONE * size), Grid.on_ground(at + facing * Vector3(spot.x, 0, spot.z), spot.y * 0.95)),
			STONE.lightened(0.12 * Scenery.cell_hash(cell, 40 + i)))


## O poço: o buraco e a armação (só na boca em uso).
func _shaft(cell: Vector2i, working: bool) -> void:
	var at := Grid.to_world(cell)
	var half := Grid.units(0.6)
	_add("box", Transform3D(Basis.from_scale(Vector3(half * 2.0, 0.05, half * 2.0)), at + Vector3(0, 0.05, 0)), HOLE)
	for side in [-1.0, 1.0]: # a moldura de madeira do buraco
		_add("box", Transform3D(Basis.from_scale(Vector3(half * 2.3, 0.14, 0.09)), at + Vector3(0, 0.06, side * half)), TIMBER)
		_add("box", Transform3D(Basis.from_scale(Vector3(0.09, 0.14, half * 2.3)), at + Vector3(side * half, 0.06, 0)), TIMBER)
	if working:
		var tall := Grid.units(2.2)
		for side in [-1.0, 1.0]:
			for lean in [-1.0, 1.0]:
				var foot := Vector3(side * half * 1.1, 0, lean * half * 0.9)
				var head := Vector3(side * half * 1.1, tall, 0)
				_beam(at + foot, at + head, 0.09, TIMBER)
		_beam(at + Vector3(-half * 1.35, tall, 0), at + Vector3(half * 1.35, tall, 0), 0.13, TIMBER.lightened(0.1)) # o sarilho
		_beam(at + Vector3(0, tall, 0), at + Vector3(0, 0.1, 0), 0.03, ROPE)

## O monte de rejeito, onde e do tamanho que o motor diz: um cone de terra solta deitado na encosta, com a borda no chão em toda a volta.
func _heap(cell: Vector2i, radius: float, height: float) -> void:
	var middle := Grid.to_world(cell)
	var rings: Array = []
	for r in HEAP_RINGS + 1:
		var share := float(r) / HEAP_RINGS
		var ring: Array[Vector3] = []
		for k in HEAP_SIDES:
			var angle := TAU * k / HEAP_SIDES
			var bump := (Scenery.cell_hash(cell + Vector2i(r, k), 51) - 0.5) * 0.14 * share * (1.0 - share) * 4.0
			var spot := middle + Vector3(cos(angle), 0, sin(angle)) * radius * (share + bump * 0.5)
			ring.append(Grid.on_ground(spot, height * (1.0 - share) * (1.0 + bump) if r < HEAP_RINGS else -0.03))
		rings.append(ring)
	for r in HEAP_RINGS:
		for k in HEAP_SIDES:
			var next := (k + 1) % HEAP_SIDES
			var tone := SPOIL.lightened(0.14 * Scenery.cell_hash(cell + Vector2i(k, r), 52)).darkened(0.1 * float(r) / HEAP_RINGS)
			_face([rings[r][k], rings[r][next], rings[r + 1][next]], tone)
			_face([rings[r][k], rings[r + 1][next], rings[r + 1][k]], tone)


## Um triângulo virado para cima, com a cor nos vértices.
func _face(points: Array, color: Color) -> void:
	var normal: Vector3 = (points[2] - points[0]).cross(points[1] - points[0])
	if normal.length_squared() < 0.0000001:
		return
	if normal.y < 0.0:
		normal = -normal
		points = [points[0], points[2], points[1]]
	for point: Vector3 in points:
		_st.set_color(color)
		_st.set_normal(normal.normalized())
		_st.add_vertex(point)


func _beam(a: Vector3, b: Vector3, thick: float, color: Color) -> void:
	var along := b - a
	var up := Vector3.RIGHT if absf(along.normalized().y) > 0.9 else Vector3.UP
	_add("box", Transform3D(Basis.looking_at(along.normalized(), up) * Basis.from_scale(Vector3(thick, thick, along.length())), (a + b) * 0.5), color)


## Uma peça de lado 1 (ou raio 1) na malha comum, com a cor nos vértices.
func _add(kind: String, xf: Transform3D, color: Color) -> void:
	if not _parts.has(kind):
		var mesh: PrimitiveMesh
		match kind:
			"box":
				mesh = BoxMesh.new()
				mesh.size = Vector3.ONE
			_:
				mesh = SphereMesh.new()
				mesh.radius = 1.0
				mesh.height = 2.0
				mesh.radial_segments = 7 if kind == "rock" else 14
				mesh.rings = 4 if kind == "rock" else 7
		_parts[kind] = mesh.get_mesh_arrays()
	var arrays: Array = _parts[kind]
	var points: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var normals: PackedVector3Array = arrays[Mesh.ARRAY_NORMAL]
	var turn := xf.basis.inverse().transposed()
	for i: int in arrays[Mesh.ARRAY_INDEX]:
		_st.set_color(color)
		_st.set_normal((turn * normals[i]).normalized())
		_st.add_vertex(xf * points[i])
