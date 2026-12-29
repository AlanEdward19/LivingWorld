extends Node3D
## #1320: as árvores perto da vista, com galho, raiz e folhagem (`tree_shapes.gd`). A mata inteira segue nas malhas baratas de `scenery.gd`;
## até `reach` da vista o shader delas se recolhe e entram as daqui, uma instância por árvore, no lugar, tamanho e cor que o cenário já
## tem. Só refaz a lista quando a vista anda `MOVE` ou uma árvore muda; parado, nenhuma conta.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const Shapes := preload("res://Scenes/render/tree_shapes.gd")
const Leaf := preload("res://Scenes/render/leaf_material.gd")
const Bark := preload("res://Scenes/render/bark_material.gd")

const REACH := [0.0, 42.0, 80.0] ## por nível das Opções
const MOST := [0, 150, 360] ## árvores detalhadas ao mesmo tempo: em mata fechada o alcance encolhe até caber
const MOVE := 1.5
const SECTORS := 6 ## fatias em volta da vista: a placa pula inteiras as que estão atrás do olho
const ZOOM_MAX := 34.0 ## a vista alta demais: todas longe

var scenery ## `scenery.gd`
var dirty := true
var reach := 0.0
var count := 0
var _at := Vector3.INF
var _nodes: Array[MultiMeshInstance3D] = [] ## por setor: conífera, folhosa A, folhosa B, tronco de conífera, tronco de folhosa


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
			for node in _nodes:
				node.visible = false
			_at = Vector3.INF
		return
	if dirty or at.distance_squared_to(_at) > MOVE * MOVE:
		dirty = false
		_at = at
		_gather(at, REACH[level], MOST[level])


func _close(at: Vector3, far: float) -> void:
	reach = far
	for material: ShaderMaterial in scenery.far_materials():
		material.set_shader_parameter("near_at", Vector4(at.x, at.z, far, 0.0))


func _gather(at: Vector3, far: float, most: int) -> void:
	if _nodes.is_empty():
		var leaf := Leaf.make(true)
		var bark := Bark.make()
		var meshes: Array[Mesh] = [Shapes.fir(), Shapes.broad(0), Shapes.broad(1), Shapes.trunk(false), Shapes.trunk(true)]
		for n in meshes.size() * SECTORS:
			var kind := n % meshes.size()
			var node := MultiMeshInstance3D.new()
			node.multimesh = MultiMesh.new()
			node.multimesh.transform_format = MultiMesh.TRANSFORM_3D
			node.multimesh.use_colors = true
			node.multimesh.mesh = meshes[kind]
			node.material_override = leaf if kind < 3 else bark
			if kind < 3: # a sombra da copa é a da malha barata (`scenery.shade`): a de folhas quadruplicava os triângulos da sombra
				node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			add_child(node)
			_nodes.append(node)
	var found: Array = scenery.trees_near(at, far)
	if found.size() > most:
		found.resize(most + 1)
		far = float(found.pop_back()[0]) # as que couberam vão até aqui
	count = found.size()
	var lists: Array = []
	for n in _nodes.size():
		lists.append([])
	for pair: Array in found:
		var i: int = pair[1]
		var fir: bool = scenery.is_evergreen(i)
		var foot: Vector3 = scenery._crown_transforms[i].origin - at
		var first := 5 * (int((atan2(foot.z, foot.x) / TAU + 1.0) * SECTORS) % SECTORS)
		if scenery.crown_shown(i) > 0.02:
			var full: Transform3D = scenery.crown_at(scenery._crown_transforms[i], scenery.crown_shown(i))
			full.basis = full.basis * Basis(Vector3.UP, float(i) * 2.4)
			lists[first + (0 if fir else 1 + i % 2)].append([full, scenery.shown_color(i)])
		if scenery.trunk_whole(i):
			var trunk: Transform3D = scenery.trunk_at(i, false)
			trunk.basis = trunk.basis * Basis(Vector3.UP, float(i) * 1.3)
			lists[first + (3 if fir else 4)].append([trunk, scenery.trunk_color(i)])
	for n in _nodes.size():
		var list: Array = lists[n]
		var multi := _nodes[n].multimesh
		if multi.instance_count < list.size():
			multi.instance_count = mini(list.size() + 24, MOST[-1])
		multi.visible_instance_count = list.size()
		_nodes[n].visible = not list.is_empty()
		for i in list.size():
			multi.set_instance_transform(i, list[i][0])
			multi.set_instance_color(i, list[i][1])
		if not list.is_empty():
			var shape := multi.mesh.get_aabb()
			var room: AABB = list[0][0] * shape
			for one: Array in list:
				room = room.merge((one[0] as Transform3D) * shape)
			_nodes[n].custom_aabb = room.grow(0.1) # só as de agora: a lista guarda lugar para mais
	_close(at, far)
