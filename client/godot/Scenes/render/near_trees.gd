extends Node3D
## #1320: as árvores perto da vista, com galho, raiz e folhagem (`tree_shapes.gd`). A mata inteira segue nas malhas baratas de `scenery.gd`;
## até `reach` da vista o shader delas se recolhe e entram as daqui, uma instância por árvore, no lugar, tamanho e cor que o cenário já
## tem. Só refaz a lista quando a vista anda `MOVE` ou uma árvore muda; parado, nenhuma conta.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const Shapes := preload("res://Scenes/render/tree_shapes.gd")
const Leaf := preload("res://Scenes/render/leaf_material.gd")
const Bark := preload("res://Scenes/render/bark_material.gd")

const REACH := [0.0, 22.0, 60.0] ## por nível das Opções
const MOST := [0, 80, 300] ## árvores detalhadas ao mesmo tempo: em mata fechada o alcance encolhe até caber
const MIDDLE := [0.0, 60.0, 140.0] ## além delas, a copa média (os maços sem os raminhos), até aqui
const MIDDLE_MOST := [0, 260, 900] ## contadas as de perto
const MOVE := 1.5
const MIDDLE_MOVE := 6.0
const SECTORS := 3 ## fatias em volta da vista: a placa pula inteiras as que estão atrás do olho; mais fatias eram mais desenhos (0,1 ms de processador dentro de casa)
const ZOOM_MAX := 34.0 ## a vista alta demais: todas longe

var scenery ## `scenery.gd`
var dirty := true
var reach := 0.0
var count := 0
var middle := 0.0 ## até onde vai a copa média; daí em diante, a da mata inteira
var _shade_nodes: Array[MultiMeshInstance3D] = [] ## a sombra das copas de perto, com a malha média: a da mata inteira tem a borda reta
var _middle_at := Vector3.INF
var _middle_nodes: Array[MultiMeshInstance3D] = []
var _middle_leaf: ShaderMaterial
var _at := Vector3.INF
var _nodes: Array[MultiMeshInstance3D] = [] ## por setor: conífera, folhosa A, folhosa B; no fim, tronco de conífera e tronco de folhosa


func _init() -> void:
	name = "NearTrees"
	Levels.watch(_on_level)


func _on_level(key: String) -> void:
	if key == "trees":
		dirty = true


func step(at: Vector3, zoom: float) -> void:
	var level := Levels.of("trees")
	if level == 0 or zoom > ZOOM_MAX:
		if reach > 0.0:
			_close(Vector3.ZERO, 0.0)
			for node in _nodes + _middle_nodes + _shade_nodes:
				node.visible = false
			_at = Vector3.INF
			_middle_at = Vector3.INF
		return
	if dirty or at.distance_squared_to(_middle_at) > MIDDLE_MOVE * MIDDLE_MOVE:
		_middle_at = at
		_gather_middle(at, MIDDLE[level], MIDDLE_MOST[level])
	if dirty or at.distance_squared_to(_at) > MOVE * MOVE:
		dirty = false
		_at = at
		_gather(at, REACH[level], MOST[level])


func _close(at: Vector3, far: float) -> void:
	reach = far
	scenery.shade_trunks()
	var far_ones: Array = scenery.far_materials() # copa e tronco
	far_ones[1].set_shader_parameter("near_at", Vector4(at.x, at.z, far, 0.0))
	if scenery.shade_material != null:
		scenery.shade_material.set_shader_parameter("near_at", Vector4(at.x, at.z, far, 0.0))
	if far <= 0.0:
		middle = 0.0
		far_ones[0].set_shader_parameter("near_at", Vector4.ZERO)
	elif _middle_leaf != null:
		_middle_leaf.set_shader_parameter("near_at", Vector4(at.x, at.z, far, 0.0))


## As copas de meia distância, com as de perto dentro: essas se recolhem no shader, então as duas listas se refazem cada uma no seu passo.
func _gather_middle(at: Vector3, far: float, most: int) -> void:
	if _middle_nodes.is_empty():
		_middle_leaf = Leaf.make()
		for n in SECTORS * 3:
			_middle_nodes.append(_made_node([Shapes.fir(true), Shapes.broad(0, true), Shapes.broad(1, true)][n % 3], _middle_leaf, false))
	var found: Array = scenery.trees_near(at, far)
	if found.size() > most:
		found.resize(most + 1)
		far = float(found.pop_back()[0])
	var lists := _empty(_middle_nodes.size())
	for pair: Array in found:
		var i: int = pair[1]
		if scenery.crown_shown(i) > 0.02:
			lists[3 * _sector(i, at) + (0 if scenery.is_evergreen(i) else 1 + i % 2)].append([_crown(i), scenery.shown_color(i)])
	_fill(_middle_nodes, lists)
	middle = far
	scenery.far_materials()[0].set_shader_parameter("near_at", Vector4(at.x, at.z, far, 0.0))


## A copa de perto e a média giram igual: na troca de uma pela outra a árvore é a mesma.
func _crown(i: int) -> Transform3D:
	var full: Transform3D = scenery.crown_at(scenery._crown_transforms[i], scenery.crown_shown(i))
	full.basis = full.basis * Basis(Vector3.UP, float(i) * 2.4)
	return full


func _sector(i: int, at: Vector3) -> int:
	var foot: Vector3 = scenery._crown_transforms[i].origin - at
	return int((atan2(foot.z, foot.x) / TAU + 1.0) * SECTORS) % SECTORS


func _empty(size: int) -> Array:
	var lists: Array = []
	for n in size:
		lists.append([])
	return lists


func _made_node(mesh: Mesh, material: Material, shadow: bool) -> MultiMeshInstance3D:
	var node := MultiMeshInstance3D.new()
	node.multimesh = MultiMesh.new()
	node.multimesh.transform_format = MultiMesh.TRANSFORM_3D
	node.multimesh.use_colors = true
	node.multimesh.mesh = mesh
	node.material_override = material
	if not shadow: # a sombra da copa é a da malha barata (`scenery.shade`): a de folhas quadruplicava os triângulos da sombra
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(node)
	return node


func _gather(at: Vector3, far: float, most: int) -> void:
	if _nodes.is_empty():
		var leaf := Leaf.make(true)
		var bark := Bark.make()
		var meshes: Array[Mesh] = [Shapes.fir(), Shapes.broad(0), Shapes.broad(1), Shapes.trunk(false), Shapes.trunk(true)]
		for n in 3 * SECTORS:
			_nodes.append(_made_node(meshes[n % 3], leaf, false))
		for n in 2: # o tronco é leve e faz sombra: em fatias, cada uma seria mais um desenho em cada fatia da sombra do sol
			_nodes.append(_made_node(meshes[3 + n], bark, true))
		var dark := Leaf.shade(0.9)
		for mesh: Mesh in [Shapes.fir(true), Shapes.broad(0, true), Shapes.broad(1, true)]:
			var node := _made_node(mesh, dark, true)
			node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_SHADOWS_ONLY
			_shade_nodes.append(node)
		var stump := _made_node(scenery.trunk_mesh(), Bark.make(), true) # o toco e o recortado são os de longe, que não fazem sombra
		stump.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_SHADOWS_ONLY
		_shade_nodes.append(stump)
	var found: Array = scenery.trees_near(at, far)
	if found.size() > most:
		found.resize(most + 1)
		far = float(found.pop_back()[0]) # as que couberam vão até aqui
	count = found.size()
	var lists := _empty(_nodes.size())
	var dark_lists := _empty(3)
	var stumps: Array = []
	for pair: Array in found:
		var i: int = pair[1]
		var fir: bool = scenery.is_evergreen(i)
		var first := 3 * _sector(i, at)
		if scenery.crown_shown(i) > 0.02:
			var crown := [_crown(i), scenery.shown_color(i)]
			lists[first + (0 if fir else 1 + i % 2)].append(crown)
			dark_lists[0 if fir else 1 + i % 2].append(crown)
		if scenery.trunk_whole(i):
			var trunk: Transform3D = scenery.trunk_at(i, false)
			trunk.basis = trunk.basis * Basis(Vector3.UP, float(i) * 1.3)
			lists[3 * SECTORS + (0 if fir else 1)].append([trunk, scenery.trunk_color(i)])
		else:
			stumps.append([scenery.trunk_at(i, scenery.cut_of(i) == "stump"), Color.WHITE])
	_fill(_nodes, lists)
	_fill(_shade_nodes, dark_lists + [stumps])
	_close(at, far)


func _fill(nodes: Array[MultiMeshInstance3D], lists: Array) -> void:
	for n in nodes.size():
		var list: Array = lists[n]
		var multi := nodes[n].multimesh
		if multi.instance_count < list.size():
			multi.instance_count = list.size() + 24
		multi.visible_instance_count = list.size()
		nodes[n].visible = not list.is_empty()
		if list.is_empty():
			continue
		var shape := multi.mesh.get_aabb()
		var room: AABB = list[0][0] * shape
		for i in list.size():
			multi.set_instance_transform(i, list[i][0])
			multi.set_instance_color(i, list[i][1])
			room = room.merge((list[i][0] as Transform3D) * shape)
		nodes[n].custom_aabb = room.grow(0.1) # só as de agora: a lista guarda lugar para mais
