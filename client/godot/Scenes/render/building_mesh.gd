extends RefCounted
## #527: o prédio desenhado peça a peça (parede, rodapé, friso, janela, porta, poste, chaminé, enfeite: um nó por peça, 70 a 90 draw
## calls por prédio) vira poucas malhas mescladas, uma por grupo: corpo (cor por vértice, material único da cidade), telhado
## (translucidez própria no raio-x e na casa aberta), janelas (acesas ou apagadas pelo `lit` do motor: troca um material) e lâmpadas
## dos postes. A geometria é a mesma; só o número de nós e de draw calls cai. Quem desenha peças novas (#540) continua criando nós:
## `collapse` mescla qualquer MeshInstance3D que achar. Partículas, rótulos e colisão ficam como estão.

const BODY := "Body"
const ROOF := "Roof"
const WINDOWS := "Windows"
const LAMPS := "Lamps"
const GROUPS: Array[String] = [BODY, ROOF, WINDOWS, LAMPS]

static var _arrays: Dictionary = {} ## chave da forma -> [vértices, normais] já sem índice (a mesma forma em mil prédios gera uma vez)
static var _by_mesh: Dictionary = {} ## malha compartilhada -> as mesmas [vértices, normais]
const SHARED := "shared_shape" ## meta da malha que vive o jogo inteiro (cache de caixas, poste): pode ser chave
static var _body_material: StandardMaterial3D


## Material único do corpo e do telhado de todos os prédios: a cor vem do vértice (a mesma cor que o material da peça tinha).
static func body_material() -> StandardMaterial3D:
	if _body_material == null:
		_body_material = StandardMaterial3D.new()
		_body_material.vertex_color_use_as_albedo = true
		_body_material.vertex_color_is_srgb = true
		_body_material.roughness = 0.9
	return _body_material


## Grupo da peça pelo nome que o desenho já dá (Window/WindowDark, Roof, Lamp); o resto é corpo.
static func group_of(node: Node) -> String:
	var name := String(node.name)
	if name.begins_with("Window"):
		return WINDOWS
	if name.begins_with("Roof"):
		return ROOF
	if name == "Lamp":
		return LAMPS
	return BODY


## Mescla as peças de `root` (ainda fora da árvore) por grupo e libera os nós das peças. Devolve os grupos: {grupo: {v, n, c, material,
## shadow}} (vértices, normais e cores já na posição do prédio). O lote do quadrado junta os grupos de vários prédios; as malhas do
## prédio sozinho (`attach`) só nascem quando ele precisa aparecer fora do lote (translúcido, raio-x).
static func collapse(root: Node3D) -> Dictionary:
	var parts := {}
	for node in root.find_children("*", "MeshInstance3D", true, false):
		var piece := node as MeshInstance3D
		if piece.mesh == null or piece.mesh.get_surface_count() == 0:
			continue
		var group := group_of(piece)
		var material: Material = piece.material_override if piece.material_override != null else piece.mesh.surface_get_material(0)
		var color := (material as BaseMaterial3D).albedo_color if material is BaseMaterial3D else Color.WHITE
		var into: Dictionary = parts.get(group, {})
		if into.is_empty():
			into = {"v": PackedVector3Array(), "n": PackedVector3Array(), "c": PackedColorArray(), "material": material, "shadow": false}
			parts[group] = into
		_append(into, piece.mesh, _relative(piece, root), color)
		if piece.cast_shadow != GeometryInstance3D.SHADOW_CASTING_SETTING_OFF:
			into.shadow = true
		piece.get_parent().remove_child(piece)
		piece.free()
	return parts


## As malhas do prédio sozinho: `Body`, `Roof`, `Windows` e `Lamps` (só os grupos que existem), as primeiras geometrias do nó.
## `window_material` = o das janelas agora (acesas ou apagadas). Já existentes, só troca o material das janelas.
static func attach(root: Node3D, parts: Dictionary, window_material: Material) -> void:
	var index := 0
	for group in GROUPS:
		if not parts.has(group):
			continue
		var instance := root.get_node_or_null(NodePath(group)) as MeshInstance3D
		if instance == null:
			var into: Dictionary = parts[group]
			var arrays := []
			arrays.resize(Mesh.ARRAY_MAX)
			arrays[Mesh.ARRAY_VERTEX] = into.v
			arrays[Mesh.ARRAY_NORMAL] = into.n
			arrays[Mesh.ARRAY_COLOR] = into.c
			var mesh := ArrayMesh.new()
			mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
			instance = MeshInstance3D.new()
			instance.name = group
			instance.mesh = mesh
			instance.material_override = body_material() if group in [BODY, ROOF] else into.material
			# vidro rente à parede e lâmpada de 10 cm não deixam sombra que se veja (a da parede cobre): sem draw call no mapa de sombra
			var casts: bool = into.shadow and group in [BODY, ROOF]
			instance.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if casts else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			instance.set_meta("casts", casts)
			root.add_child(instance)
			root.move_child(instance, index)
		if group == WINDOWS:
			instance.material_override = window_material
		index += 1


## Transformação da peça até a raiz do prédio (os enfeites ficam dentro de `Dress`).
static func _relative(node: Node3D, root: Node3D) -> Transform3D:
	var xf := node.transform
	var parent := node.get_parent()
	while parent != null and parent != root:
		if parent is Node3D:
			xf = (parent as Node3D).transform * xf
		parent = parent.get_parent()
	return xf


static func _append(into: Dictionary, mesh: Mesh, xf: Transform3D, color: Color) -> void:
	var cached: Array = _shape(mesh)
	var vertices: PackedVector3Array = cached[0]
	into.v.append_array(xf * vertices)
	if xf.basis == Basis.IDENTITY: # quase toda peça só anda (parede, janela, friso): a normal é a mesma
		into.n.append_array(cached[1] as PackedVector3Array)
	else:
		into.n.append_array(Transform3D(xf.basis.inverse().transposed(), Vector3.ZERO) * (cached[1] as PackedVector3Array))
	var colors := PackedColorArray()
	colors.resize(vertices.size())
	colors.fill(color)
	into.c.append_array(colors)


## Vértices e normais da forma, sem índice (triângulos soltos), guardados pela chave da forma.
static func _shape(mesh: Mesh) -> Array:
	if mesh.has_meta(SHARED): # malha compartilhada (caixa por tamanho, poste): achada pela própria malha, sem montar a chave
		var known = _by_mesh.get(mesh)
		if known != null:
			return known
	var key := shape_key(mesh)
	if key != "" and _arrays.has(key):
		if mesh.has_meta(SHARED):
			_by_mesh[mesh] = _arrays[key]
		return _arrays[key]
	var vertices := PackedVector3Array()
	var normals := PackedVector3Array()
	for surface in mesh.get_surface_count():
		var arrays := mesh.surface_get_arrays(surface)
		var source: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
		var source_normals: PackedVector3Array = arrays[Mesh.ARRAY_NORMAL]
		var indices = arrays[Mesh.ARRAY_INDEX]
		if indices == null or (indices as PackedInt32Array).is_empty():
			vertices.append_array(source)
			normals.append_array(source_normals)
			continue
		for i in (indices as PackedInt32Array):
			vertices.append(source[i])
			normals.append(source_normals[i])
	var out := [vertices, normals]
	if key != "":
		_arrays[key] = out
	if mesh.has_meta(SHARED):
		_by_mesh[mesh] = out
	return out


## Chave da forma primitiva pelos parâmetros (cada peça cria a sua BoxMesh; o tamanho é o que importa). "" = não guarda.
static func shape_key(mesh: Mesh) -> String:
	if mesh is BoxMesh:
		var box := mesh as BoxMesh
		return "box%s" % box.size
	if mesh is PrismMesh:
		var prism := mesh as PrismMesh
		return "prism%s|%s" % [prism.size, prism.left_to_right]
	if mesh is CylinderMesh:
		var cylinder := mesh as CylinderMesh
		return "cyl%s|%s|%s|%d|%d|%s|%s" % [cylinder.top_radius, cylinder.bottom_radius, cylinder.height, cylinder.radial_segments,
			cylinder.rings, cylinder.cap_top, cylinder.cap_bottom]
	if mesh is SphereMesh:
		var sphere := mesh as SphereMesh
		return "sph%s|%s|%d|%d|%s" % [sphere.radius, sphere.height, sphere.radial_segments, sphere.rings, sphere.is_hemisphere]
	return ""
