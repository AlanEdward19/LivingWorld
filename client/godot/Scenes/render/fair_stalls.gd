extends Node3D
## #788: as barracas da feira de rua, só enquanto o motor diz que ela está aberta (`store.fairs`). Cada barraca é uma mesa rasa encostada na parede do lado que
## o motor mandou, com cavalete, caixotes, toldo listrado e, se há estoque, a mercadoria. Todas repartem UMA malha (as cores vão no vértice) num MultiMesh: um
## desenho por feira, um nó, nada por quadro. A mesa sai DEPTH_M da parede: quem passa pelo meio da célula, a 0,75 m, não encosta nela; e entra no índice de quem
## desvia (`posts`), como os enfeites de fachada (#669).

const Grid := preload("res://Scenes/grid.gd")
const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")

const WIDTH_M := 1.2 ## a frente da barraca (m)
const DEPTH_M := 0.4 ## quanto a mesa sai da parede (m)
const GAP_M := 0.03 ## da parede às costas da mesa (m)
const TOP_M := 0.82 ## altura do tampo (m)
const ROOF_M := 2.15 ## altura do toldo junto à parede (m): cai para a frente e passa acima da cabeça
const ROOF_OUT_M := 0.55 ## até onde o toldo avança (m): a cabeça de quem compra fica à vista
const STRIPES := 6
const WOOD := Color("8a6440")
const CRATE := Color("b08a5a")
const CANVAS := [Color("b8473a"), Color("efe6d2")]
const PRODUCE := [Color("c4432f"), Color("d98b2b"), Color("5d8a3a"), Color("d9b93b")]
const DIRS := [Vector3(0, 0, -1), Vector3(1, 0, 0), Vector3(0, 0, 1), Vector3(-1, 0, 0)] ## norte, leste, sul, oeste: o lado da parede

static var _meshes: Dictionary = {} ## com e sem mercadoria -> malha (uma por sessão)
static var _material: StandardMaterial3D

var posts = null ## LampPosts do building_renderer: quem anda desvia da mesa
var _posted: Array = []


## Troca as barracas desenhadas pelas das feiras abertas (`fairs`: id -> FairBook.parse). Sem feira, sem nó.
func rebuild(fairs: Dictionary) -> void:
	for child in get_children():
		remove_child(child)
		child.queue_free()
	if posts != null:
		for id in _posted:
			posts.drop(id)
	_posted.clear()
	for id in fairs:
		var fair: Dictionary = fairs[id]
		if fair.stalls.is_empty():
			continue
		var many := MultiMesh.new()
		many.transform_format = MultiMesh.TRANSFORM_3D
		many.mesh = mesh_of(fair.stocked)
		many.instance_count = fair.stalls.size()
		for i in fair.stalls.size():
			var stall: Dictionary = fair.stalls[i]
			many.set_instance_transform(i, place(stall))
			if posts != null:
				var key: int = -(int(id) * 100 + i + 1) # os prédios têm id positivo
				posts.put(key, PackedVector2Array(), [ground_rect(stall)], -DIRS[clampi(int(stall.side), 0, 3)])
				_posted.append(key)
		var node := MultiMeshInstance3D.new()
		node.name = "Fair%d" % int(id)
		node.multimesh = many
		node.material_override = _paint()
		add_child(node)


## Onde a barraca fica: a origem da malha é o pé da parede, no meio da frente; +z sai para o largo.
static func place(stall: Dictionary) -> Transform3D:
	var back: Vector3 = DIRS[clampi(int(stall.side), 0, 3)]
	var turned := Basis(Vector3.UP, atan2(-back.x, -back.z)).scaled(Vector3.ONE * Grid.units(1.0))
	var foot := Grid.flat(stall.cell) + back * 0.5
	if Grid.hilly(): # #308: a mesa fica de nível, no ponto mais baixo do chão dela: nenhum pé no ar
		var low := INF
		for corner in [Vector3(-WIDTH_M / 2.0, 0, GAP_M), Vector3(WIDTH_M / 2.0, 0, GAP_M), Vector3(-WIDTH_M / 2.0, 0, GAP_M + DEPTH_M), Vector3(WIDTH_M / 2.0, 0, GAP_M + DEPTH_M)]:
			var at: Vector3 = foot + turned * corner
			low = minf(low, Grid.lift_at(at.x, at.z))
		foot.y = low
	return Transform3D(turned, foot)


## A planta (unidades) da mesa no chão, para quem desvia.
static func ground_rect(stall: Dictionary) -> Rect2:
	var xf := place(stall)
	var a := xf * Vector3(-WIDTH_M / 2.0, 0, GAP_M)
	var b := xf * Vector3(WIDTH_M / 2.0, 0, GAP_M + DEPTH_M)
	return Rect2(Vector2(a.x, a.z), Vector2.ZERO).expand(Vector2(b.x, b.z))


static func _paint() -> StandardMaterial3D:
	if _material == null:
		_material = StandardMaterial3D.new()
		_material.vertex_color_use_as_albedo = true
		_material.vertex_color_is_srgb = true
		_material.roughness = 0.9
		_material.cull_mode = BaseMaterial3D.CULL_DISABLED # o toldo se vê por baixo
	return _material


## A malha da barraca, em metros, com a cor no vértice.
static func mesh_of(stocked: bool) -> ArrayMesh:
	if _meshes.has(stocked):
		return _meshes[stocked]
	var parts: Array = [] # [malha, transform, cor]
	var mid := GAP_M + DEPTH_M / 2.0
	_box(parts, Vector3(WIDTH_M, 0.04, DEPTH_M), Vector3(0, TOP_M, mid), WOOD)
	_box(parts, Vector3(WIDTH_M - 0.04, 0.34, 0.02), Vector3(0, TOP_M - 0.19, GAP_M + DEPTH_M - 0.02), CANVAS[1])
	for x: float in [-1.0, 1.0]:
		_box(parts, Vector3(0.05, TOP_M, DEPTH_M - 0.06), Vector3(x * (WIDTH_M / 2.0 - 0.08), TOP_M / 2.0, mid), WOOD.darkened(0.15))
		_box(parts, Vector3(0.04, ROOF_M, 0.04), Vector3(x * (WIDTH_M / 2.0 - 0.02), ROOF_M / 2.0, GAP_M + 0.02), WOOD.darkened(0.25))
	var drop := 0.22
	var tilt := Basis(Vector3.RIGHT, atan2(drop, ROOF_OUT_M))
	for i in STRIPES:
		var x := (float(i) + 0.5) / STRIPES * (WIDTH_M + 0.1) - (WIDTH_M + 0.1) / 2.0
		_box(parts, Vector3((WIDTH_M + 0.1) / STRIPES, 0.025, sqrt(ROOF_OUT_M * ROOF_OUT_M + drop * drop)), Vector3(x, ROOF_M - drop / 2.0, GAP_M + ROOF_OUT_M / 2.0), CANVAS[i % 2], tilt)
	for i in PRODUCE.size():
		var x := (float(i) + 0.5) / PRODUCE.size() * (WIDTH_M - 0.08) - (WIDTH_M - 0.08) / 2.0
		_box(parts, Vector3(0.25, 0.1, DEPTH_M - 0.08), Vector3(x, TOP_M + 0.07, mid), CRATE)
		if stocked:
			for k in 6:
				var at := Vector3(x + (float(k % 2) - 0.5) * 0.11, TOP_M + 0.14 + 0.02 * (k % 3), mid + (float(k / 2) - 1.0) * 0.1)
				_box(parts, Vector3.ONE * 0.085, at, PRODUCE[i].lightened(0.06 * (k % 3)), Basis(Vector3(1, 1, 0).normalized(), 0.7 + k))
	var out: Array = []
	var colors := PackedColorArray()
	var pairs: Array = []
	for part in parts:
		pairs.append([part[0], part[1]])
		var count: int = (MeshArrays.indexed(part[0])[0] as PackedVector3Array).size()
		for k in count:
			colors.append(part[2])
	out = MeshArrays.merged_arrays(pairs)
	out[Mesh.ARRAY_COLOR] = colors
	_meshes[stocked] = MeshArrays.mesh_from(out)
	return _meshes[stocked]


static func _box(parts: Array, size: Vector3, at: Vector3, color: Color, basis := Basis.IDENTITY) -> void:
	var box := BoxMesh.new()
	box.size = size
	parts.append([box, Transform3D(basis, at), color])
