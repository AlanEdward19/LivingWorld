extends RefCounted
## #1461: quem já saiu do chão, como o motor o tem (`lying` com `stage`): amortalhado nos braços de quem o leva ou no velório ao ar livre, o túmulo com a marca e o nome,
## e, numa terra sem ninguém, os restos. Malhas simples, uma por tipo, sem nada por quadro a não ser quem está a caminho.

const Grid := preload("res://Scenes/grid.gd")

const SEEN_M := 90.0
const NAME_M := 9.0 ## o nome só se lê de perto
const LINEN := Color(0.86, 0.82, 0.73)
const CORD := Color(0.52, 0.44, 0.33)
const EARTH := Color(0.36, 0.26, 0.17)
const WOOD := Color(0.45, 0.32, 0.2)
const STONE := Color(0.58, 0.58, 0.56)
const BONE := Color(0.83, 0.79, 0.68)
const CLOTH := Color(0.27, 0.25, 0.23)
const HIGH := 0.66 ## a altura do colo e o quanto à frente, em partes do boneco
const AHEAD := 0.34

static var _meshes := {}
static var _material: StandardMaterial3D = null

var layer: Node3D
var ground_of := Callable() ## (Vector3) -> altura do chão
var bearer_of := Callable() ## (id) -> o boneco de quem o leva, ou null
var sights: Dictionary = {} ## id -> {node, key, info, bearer, arms: o boneco que o tem nos braços agora}
var _on_the_way := 0


func busy() -> bool:
	return _on_the_way > 0


func show(id: int, info: Dictionary) -> void:
	var key := "%s|%s|%d" % [info.stage, info.marker, info.building]
	var had: Variant = sights.get(id)
	if had != null and had.key != key:
		forget(id)
		had = null
	if had == null:
		var node := _build(info)
		layer.add_child(node)
		had = {"node": node, "key": key, "info": info, "bearer": -1, "arms": null}
		sights[id] = had
		_on_the_way += int(info.stage == "carried")
	had.info = info
	if int(info.bearer) != int(had.bearer):
		_empty_arms(had)
		had.bearer = int(info.bearer)
	_place(had)


func forget(id: int) -> void:
	var had: Variant = sights.get(id)
	if had == null:
		return
	sights.erase(id)
	_on_the_way -= int(had.info.stage == "carried")
	_empty_arms(had)
	had.node.queue_free()


func clear() -> void:
	for id in sights.keys():
		forget(id)


## A cada quadro, só com alguém a caminho: vai no colo de quem o leva.
func step() -> void:
	for state: Dictionary in sights.values():
		if state.info.stage == "carried":
			_place(state)


func _empty_arms(state: Dictionary) -> void:
	if is_instance_valid(state.arms):
		state.arms.carries = false
	state.arms = null


func _place(state: Dictionary) -> void:
	var node: Node3D = state.node
	var info: Dictionary = state.info
	var bearer = bearer_of.call(state.bearer) if info.stage == "carried" and state.bearer >= 0 and bearer_of.is_valid() else null
	if info.stage == "carried": # dentro de casa, aparece com quem o leva: na casa aberta, sim; na fechada, não
		node.visible = int(info.building) < 0 or bearer != null and bearer.is_visible_in_tree()
	if bearer != state.arms: # entrou ou saiu da casa aberta: quem se vê é outro boneco da mesma pessoa
		_empty_arms(state)
		state.arms = bearer
	if bearer != null:
		bearer.carries = true
		var stand: Transform3D = bearer.global_transform
		var basis: Basis = (stand.basis.orthonormalized() * Basis(Vector3.UP, PI / 2.0)).scaled(node.scale)
		node.global_transform = Transform3D(basis, stand * Vector3(0, HIGH * float(bearer.hip_y) / 0.5, AHEAD))
		return
	var at := Vector3(info.at.x * Grid.CELL, 0.0, info.at.y * Grid.CELL)
	at.y = ground_of.call(at) if ground_of.is_valid() else Grid.lift_at(at.x, at.z)
	node.position = at


static func _build(info: Dictionary) -> Node3D:
	var root := Node3D.new()
	var kind: String = {"grave": String(info.marker) if info.marker != "" else "mound", "remains": "remains"}.get(info.stage, "shroud")
	var body := MeshInstance3D.new()
	body.mesh = mesh_of(kind)
	body.visibility_range_end = Grid.units(SEEN_M)
	root.add_child(body)
	root.scale = Vector3.ONE * Grid.units(1.0) * (clampf(float(info.obs.get("height_cm", 165)) / 165.0, 0.3, 1.3) if kind == "shroud" else 1.0)
	root.visible = int(info.building) < 0 # dentro de casa é do interior dela
	if info.stage == "grave" and kind != "mound":
		var label := Label3D.new()
		label.text = String(info.obs.get("name", ""))
		label.font_size = 40
		label.pixel_size = 0.0022
		label.modulate = Color(0.12, 0.1, 0.08)
		label.outline_size = 0
		label.double_sided = false
		label.position = {"wood": Vector3(0, 0.52, -0.955), "stone": Vector3(0, 0.55, -0.93)}.get(kind, Vector3(0, 0.62, -0.85))
		label.visibility_range_end = Grid.units(NAME_M)
		root.add_child(label)
	return root


## As malhas em metros, de cabeça para -Z; o tamanho do mundo vem da escala do nó.
static func mesh_of(kind: String) -> ArrayMesh:
	if _meshes.has(kind):
		return _meshes[kind]
	var st := SurfaceTool.new()
	st.begin(Mesh.PRIMITIVE_TRIANGLES)
	match kind:
		"shroud": _shroud(st)
		"remains":
			_add(st, _ball(0.3, 0.05), Transform3D(Basis().scaled(Vector3(1.0, 1.0, 2.2)), Vector3(0, 0.02, 0.1)), CLOTH)
			_add(st, _ball(0.1, 0.2), Transform3D(Basis(), Vector3(0.05, 0.08, -0.75)), BONE)
			for i in 5:
				var bone := CapsuleMesh.new()
				bone.radius = 0.022
				bone.height = 0.42 - 0.05 * (i % 3)
				bone.radial_segments = 5
				bone.rings = 1
				_add(st, bone, Transform3D(Basis(Vector3.UP, 0.5 * i - 1.1) * Basis(Vector3.RIGHT, PI / 2.0), Vector3(0.16 * (i % 2) - 0.08, 0.07, 0.26 * i - 0.42)), BONE)
		_:
			_add(st, _ball(0.56, 0.16, 18), Transform3D(Basis().scaled(Vector3(1.0, 1.0, 1.95)), Vector3(0, 0.0, 0)), EARTH.lightened(0.22), 0.12) # a terra espalhada na borda
			_add(st, _ball(0.4, 0.62, 18, 9), Transform3D(Basis().scaled(Vector3(1.0, 1.0, 2.2)), Vector3(0, 0.0, 0)), EARTH.lightened(0.1), 0.2)
			for i in 14: # torrões
				var turn := TAU * i / 14.0 + 0.19 * (i % 3)
				_add(st, _ball(0.05 + 0.014 * (i % 4), 0.1 + 0.02 * (i % 3), 6, 3), Transform3D(Basis(Vector3.UP, i * 1.7), Vector3(cos(turn) * (0.38 + 0.05 * (i % 3)), 0.07, sin(turn) * (0.84 + 0.07 * (i % 2)))), EARTH.lightened(0.06 * (i % 5)))
			match kind:
				"wood":
					_box(st, Vector3(0.09, 0.8, 0.05), Vector3(0, 0.38, -1.0), WOOD.darkened(0.15))
					_box(st, Vector3(0.52, 0.24, 0.05), Vector3(0, 0.52, -0.985), WOOD)
				"stone":
					_box(st, Vector3(0.52, 0.62, 0.12), Vector3(0, 0.3, -1.0), STONE)
					var top := CylinderMesh.new()
					top.top_radius = 0.26
					top.bottom_radius = 0.26
					top.height = 0.12
					top.radial_segments = 14
					top.rings = 1
					_add(st, top, Transform3D(Basis(Vector3.RIGHT, PI / 2.0), Vector3(0, 0.61, -1.0)), STONE)
				"cairn":
					for i in 7:
						var turn := TAU * i / 6.0
						var spot := Vector3(cos(turn) * 0.17, 0.12, sin(turn) * 0.15 - 1.0) if i < 6 else Vector3(0, 0.33, -1.0)
						_add(st, _ball(0.15 + 0.02 * (i % 3), 0.22), Transform3D(Basis(Vector3.UP, i * 1.3), spot), STONE.darkened(0.06 * (i % 3)))
	_meshes[kind] = st.commit()
	if _material == null:
		_material = StandardMaterial3D.new()
		_material.vertex_color_use_as_albedo = true
		_material.vertex_color_is_srgb = true
		_material.roughness = 1.0
	_meshes[kind].surface_set_material(0, _material)
	return _meshes[kind]


## O pano enrolado, dos pés à cabeça, com três voltas de cordão.
static func _shroud(st: SurfaceTool) -> void:
	var cuts := [[-0.86, 0.02, 0.03], [-0.82, 0.09, 0.1], [-0.72, 0.115, 0.125], [-0.6, 0.095, 0.1], [-0.5, 0.2, 0.125], [-0.3, 0.215, 0.14], [0.0, 0.185, 0.125], [0.3, 0.15, 0.11],
		[0.6, 0.115, 0.09], [0.76, 0.1, 0.1], [0.84, 0.075, 0.12], [0.87, 0.02, 0.05]]
	var sides := 10
	for i in cuts.size() - 1:
		for s in sides:
			var q := [_ring(cuts[i], s, sides), _ring(cuts[i], s + 1, sides), _ring(cuts[i + 1], s + 1, sides), _ring(cuts[i + 1], s, sides)]
			var normal: Vector3 = (q[2] - q[0]).cross(q[1] - q[0]).normalized()
			var middle: Vector3 = (q[0] + q[2]) * 0.5 - Vector3(0, 0.13, (q[0].z + q[2].z) * 0.5)
			var order := [0, 1, 2, 0, 2, 3]
			if normal.dot(middle) < 0.0:
				normal = -normal
				order = [0, 2, 1, 0, 3, 2]
			for k in order:
				st.set_normal(normal)
				st.set_color(LINEN.darkened(0.05 * ((i + s) % 2)))
				st.add_vertex(q[k])
	for z: float in [-0.6, 0.05, 0.6]:
		var cord := TorusMesh.new()
		var wide: float = {-0.6: 0.098, 0.05: 0.182, 0.6: 0.118}[z]
		cord.inner_radius = wide - 0.012
		cord.outer_radius = wide + 0.014
		cord.rings = 10
		cord.ring_segments = 4
		_add(st, cord, Transform3D(Basis(Vector3.RIGHT, PI / 2.0).scaled(Vector3(1.0, 0.72 if z == 0.05 else 0.95, 1.0)), Vector3(0, 0.13, z)), CORD)


static func _ring(cut: Array, side: int, sides: int) -> Vector3:
	var turn := TAU * side / sides
	return Vector3(cos(turn) * cut[1], 0.13 + sin(turn) * cut[2], cut[0])


static func _ball(radius: float, flat: float, around := 10, rings := 5) -> SphereMesh:
	var ball := SphereMesh.new()
	ball.radius = radius
	ball.height = flat
	ball.radial_segments = around
	ball.rings = rings
	return ball


static func _box(st: SurfaceTool, size: Vector3, at: Vector3, color: Color) -> void:
	var box := BoxMesh.new()
	box.size = size
	_add(st, box, Transform3D(Basis(), at), color)


static func _add(st: SurfaceTool, mesh: PrimitiveMesh, where: Transform3D, color: Color, grain := 0.0) -> void: ## `grain`: quanto o tom varia de um ponto a outro
	var arrays := mesh.get_mesh_arrays()
	var turn := where.basis.inverse().transposed()
	for index: int in arrays[Mesh.ARRAY_INDEX]:
		st.set_normal((turn * arrays[Mesh.ARRAY_NORMAL][index]).normalized())
		st.set_color(color.lightened(grain * fposmod(sin(index * 12.9898) * 43758.5453, 1.0)) if grain > 0.0 else color)
		st.add_vertex(where * arrays[Mesh.ARRAY_VERTEX][index])
