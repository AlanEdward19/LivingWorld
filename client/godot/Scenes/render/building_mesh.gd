extends RefCounted
## #527: o prédio desenhado peça a peça (parede, rodapé, friso, janela, porta, poste, chaminé, enfeite: um nó por peça, 70 a 90 draw
## calls por prédio) vira poucas malhas mescladas, uma por grupo: corpo (cor por vértice, material único da cidade), telhado
## (translucidez própria no raio-x e na casa aberta), janelas (acesas ou apagadas pelo `lit` do motor: troca um material) e lâmpadas
## dos postes. A geometria é a mesma; só o número de nós e de draw calls cai. Quem desenha peças novas (#540) continua criando nós:
## `collapse` mescla qualquer MeshInstance3D que achar. Partículas, rótulos e colisão ficam como estão.

const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")

const BODY := "Body"
const ROOF := "Roof"
const WINDOWS := "Windows"
const LAMPS := "Lamps"
const GROUPS: Array[String] = [BODY, ROOF, WINDOWS, LAMPS]

static var _arrays: Dictionary = {} ## chave da forma -> [vértices, normais] já sem índice (a mesma forma em mil prédios gera uma vez)
static var _by_mesh: Dictionary = {} ## malha compartilhada -> as mesmas [vértices, normais]
const OWN := "own_paint" ## #1369: meta do material que o lote guarda como é (fachada, vitrine, luz da torre): a peça vai num grupo só dele
const KEEP := "keep_piece" ## meta da peça que se mexe sozinha e fica fora do lote
const SHARED := "shared_shape" ## meta da malha que vive o jogo inteiro (cache de caixas, poste): pode ser chave
const Solid := preload("res://Scenes/render/solid_material.gd")
static var _body_material: ShaderMaterial


## Material único do corpo e do telhado de todos os prédios: a cor vem do vértice (a mesma cor que o material da peça tinha).
## #1320: o alfa do vértice diz o tipo (pedra, tábua, reboco, telha, palha…), que dá o relevo.
static func body_material() -> ShaderMaterial:
	if _body_material == null:
		_body_material = Solid.make()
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
		if piece.has_meta(KEEP) or piece.mesh == null or piece.mesh.get_surface_count() == 0:
			continue
		var group := group_of(piece)
		var material: Material = piece.material_override if piece.material_override != null else piece.mesh.surface_get_material(0)
		var own := material != null and material.has_meta(OWN)
		if own:
			group = "%s%d" % [OWN, material.get_instance_id()]
		var color := Color.WHITE if own else Solid.paint_of(material)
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
	for group: String in GROUPS + own_groups(parts):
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
			var solid := group in [BODY, ROOF] or group.begins_with(OWN)
			# vidro rente à parede e lâmpada de 10 cm não deixam sombra que se veja (a da parede cobre): sem draw call no mapa de sombra
			var casts: bool = into.shadow and solid
			instance.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if casts else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			instance.set_meta("casts", casts)
			root.add_child(instance)
			root.move_child(instance, index)
		if group == WINDOWS:
			instance.material_override = window_material
		index += 1


static func own_groups(parts: Dictionary) -> Array[String]:
	var out: Array[String] = []
	for group: String in parts:
		if group.begins_with(OWN):
			out.append(group)
	return out


## Os grupos de material próprio de um prédio, somados aos do lote: {material: [partes]}.
static func gather_own(into: Dictionary, parts: Dictionary) -> void:
	for group in own_groups(parts):
		(into.get_or_add(parts[group].material, []) as Array).append(parts[group])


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
	var out := MeshArrays.loose(mesh) # #561: sem ler da placa (caixa e prisma pelo molde; o resto uma vez por forma)
	if key != "":
		_arrays[key] = out
	if mesh.has_meta(SHARED):
		_by_mesh[mesh] = out
	return out


## Chave da forma primitiva pelos parâmetros (cada peça cria a sua BoxMesh; o tamanho é o que importa). "" = não guarda.
static func shape_key(mesh: Mesh) -> String:
	return MeshArrays.shape_key(mesh)
