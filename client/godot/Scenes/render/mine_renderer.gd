extends Node3D
## #308 (ADR-0072): na encosta, a boca de cada gruta (`/world/relief`) e a boca de cada mina (`/world/mines`): a armação de madeira com o
## sarilho sobre o poço e o monte de rejeito, do tamanho do que já se cavou. Uma malha só para tudo (uma chamada de desenho); mundo plano
## não tem nenhuma. Só mostra o que o motor diz; nada aqui muda o mundo.

const Grid := preload("res://Scenes/grid.gd")
const NumText := preload("res://Scenes/num_text.gd")
const Scenery := preload("res://Scenes/scenery.gd")

const HOLE := Color("08080a")
const STONE := Color("7d776c")
const SPOIL := Color("86725c")
const TIMBER := Color("7a5634")
const ROPE := Color("cdb98a")
const BULK := 1.4 ## a terra solta ocupa mais que a do lugar

var caves: Dictionary = {} ## índice da boca -> ponto (para o mouse e para entrar)
var mines: Dictionary = {} ## id do local de trabalho -> ponto da boca em uso
var mouths: Array[Vector2i] = [] ## a célula de cada boca de gruta
var mine_list: Array = [] ## a última resposta de `/world/mines`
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
	_mesh.mesh = null
	if not Grid.hilly() or (mouths.is_empty() and mine_list.is_empty()):
		return
	_st = SurfaceTool.new()
	_st.begin(Mesh.PRIMITIVE_TRIANGLES)
	for i in mouths.size():
		_cave(mouths[i])
		caves[i] = Grid.to_world(mouths[i], 0.5)
	for mine in mine_list:
		var dug := 0.0 # m³ tirados: área da célula × profundidade × fração cavada
		for cut in mine.cuts:
			dug += Grid.cell_meters * Grid.cell_meters * float(cut.depthMeters) * float(cut.dug) / 1000.0
		for cut in mine.cuts:
			if bool(cut.shaft):
				var at := Vector2i(int(cut.x), int(cut.y))
				_shaft(at, mine.mouth != null and at == Vector2i(int(mine.mouth.x), int(mine.mouth.y)) and not bool(mine.spent), dug)
				dug = 0.0 # um monte só, no primeiro poço
		if mine.mouth != null:
			mines[int(mine.workplaceId)] = Grid.to_world(Vector2i(int(mine.mouth.x), int(mine.mouth.y)), 0.8)
	_mesh.mesh = _st.commit()
	_st = null


func _mine(id: int) -> Dictionary:
	for mine in mine_list:
		if int(mine.workplaceId) == id:
			return mine
	return {}


## A linha de células da frente de lavra da mina (o corte que a mostra).
func line_of(id: int) -> int:
	var mine := _mine(id)
	return -1 if mine.is_empty() or mine.cuts.is_empty() else int(mine.cuts[mine.cuts.size() - 1].y)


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
	var half := Grid.units(1.1)
	_add("hole", Transform3D(facing * Basis.from_scale(Vector3(half, half * 1.15, half * 0.75)), at + facing * Vector3(0, 0, half * 0.1)), HOLE)
	for i in 7: # as pedras do arco
		var angle := PI * float(i) / 6.0
		var size := Grid.units(0.42 + 0.3 * Scenery.cell_hash(cell, 31 + i))
		var spot := Vector3(cos(angle) * half * 1.12, sin(angle) * half * 1.2, half * 0.35)
		_add("rock", Transform3D(facing * Basis(Vector3(1, 1, 0).normalized(), float(i)) * Basis.from_scale(Vector3.ONE * size), Grid.on_ground(at + facing * Vector3(spot.x, 0, spot.z), spot.y * 0.95)),
			STONE.lightened(0.12 * Scenery.cell_hash(cell, 40 + i)))


## O poço: o buraco, a armação (só na boca em uso) e o rejeito ao lado, encosta abaixo.
func _shaft(cell: Vector2i, working: bool, dug: float) -> void:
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
	if dug > 0.0:
		var volume := dug * BULK / pow(Grid.cell_meters, 3.0) # em unidades³; cone de encosta 35°: h = 0,7 r
		var radius := pow(3.0 * volume / (PI * 0.7), 1.0 / 3.0)
		var tilt := Grid.tilt_at(at.x, at.z)
		var down := Vector2(-tilt.x, -tilt.z)
		down = down.normalized() if down.length() > 0.02 else Vector2(0, 1)
		var heap := Grid.on_ground(at + Vector3(down.x, 0, down.y) * (half * 1.6 + radius))
		_add("cone", Transform3D(Basis.from_scale(Vector3(radius, radius * 0.7, radius)), heap + Vector3(0, radius * 0.25, 0)), SPOIL)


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
			"cone":
				mesh = CylinderMesh.new()
				mesh.top_radius = 0.0
				mesh.bottom_radius = 1.0
				mesh.height = 1.0
				mesh.radial_segments = 14
				mesh.rings = 1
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
