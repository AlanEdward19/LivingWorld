extends RefCounted
## Instancia objetos do catálogo do cenário (ADR-0034, #47 fatia 1): partes primitivas (box|cylinder|sphere|capsule) com
## simetria e variação. Mesh e material são compartilhados por (id, variação) — nunca um mesh por instância.
## Só apresentação: a forma vem do servidor; a variação (índice) também.

const FurnitureModels := preload("res://Scenes/render/furniture_models.gd")
const FurnitureFootprint := preload("res://Scenes/furniture_footprint.gd")

const SHADE_PER_VARIATION := 0.05 ## variação 0 = cor declarada, sem alteração

var _descriptors: Dictionary = {} ## id -> descritor
var _meshes: Dictionary = {} ## "id|variação|parte" -> Mesh
var _materials: Dictionary = {} ## "id|variação|parte" -> Material
var meshes_built := 0 ## quantos meshes distintos foram criados (teste de compartilhamento)


func _init(catalog: Array = []) -> void:
	for descriptor in catalog:
		_descriptors[String(descriptor.id)] = descriptor


func has(id: String) -> bool:
	return _descriptors.has(id)


## #306: o descritor do catálogo ({} se o id não existe): o efeito do uso sai do modelo dele.
func descriptor_of(id: String) -> Dictionary:
	return _descriptors.get(id, {})


## #266: a pegada do objeto em células (largura, profundidade), do catálogo; 1×1 sem ela.
func footprint_of(id: String) -> Vector2i:
	return FurnitureFootprint.size_of(_descriptors.get(id, {}))


## #260: a luz que o objeto dá (`light` do descritor: cor, alcance em metros, intensidade, altura em metros); {} se não dá luz.
func light_of(id: String) -> Dictionary:
	var light: Variant = _descriptors.get(id, {}).get("light")
	return light if light is Dictionary else {}


## #258: o objeto tem um uso que liga ou desliga a luz (`toggle` "light:on" / "light:off" nos usos do descritor): a luz dele é estado do motor.
func switchable(id: String) -> bool:
	for use in _descriptors.get(id, {}).get("uses", []):
		if use is Dictionary and String(use.get("toggle", "")).begins_with("light:"):
			return true
	return false


## Nó do objeto com a base no chão da célula; null se o id não existe no catálogo.
## Uma parte só sem simetria vira o próprio MeshInstance3D (igual à caixa de antes).
## `colors` (#1505): as do estilo da casa, por material (`wood`) ou por modelo e material (`sofa.fabric`, que vence).
func build(id: String, variation: int = 0, colors: Dictionary = {}) -> Node3D:
	if not _descriptors.has(id):
		return null
	if not colors.is_empty() and FurnitureModels.supports(_descriptors[id]):
		return FurnitureModels.build(styled(_descriptors[id], colors), variation)
	if FurnitureModels.supports(_descriptors[id]): # #266: o modelo procedural do catálogo, centrado na pegada
		return FurnitureModels.build(_descriptors[id], variation)
	var shape: Array = _descriptors[id].shape
	if shape.size() == 1 and String(shape[0].get("symmetry", "none")) == "none":
		return _instance(id, variation, 0, shape[0], _offset(shape[0], 1.0, 1.0))
	var root := Node3D.new()
	for index in shape.size():
		var part: Dictionary = shape[index]
		var symmetry := String(part.get("symmetry", "none"))
		for sx in ([1.0, -1.0] if "x" in symmetry else [1.0]):
			for sz in ([1.0, -1.0] if "z" in symmetry else [1.0]):
				root.add_child(_instance(id, variation, index, part, _offset(part, sx, sz)))
	return root


static func styled(descriptor: Dictionary, colors: Dictionary) -> Dictionary:
	var model: Dictionary = descriptor.model
	var style: Dictionary = model.get("style", {}).duplicate() if model.get("style") is Dictionary else {}
	for role in style:
		style[role] = colors.get("%s.%s" % [model.kind, role], colors.get(role, style[role]))
	var out := descriptor.duplicate()
	out.model = model.duplicate()
	out.model.style = style
	return out


func _offset(part: Dictionary, sx: float, sz: float) -> Vector3:
	var offset: Array = part.offset
	return Vector3(float(offset[0]) * sx, float(offset[1]), float(offset[2]) * sz)


func _instance(id: String, variation: int, index: int, part: Dictionary, position: Vector3) -> MeshInstance3D:
	var key := "%s|%d|%d" % [id, variation, index]
	if not _meshes.has(key):
		_meshes[key] = _mesh_for(part)
		_materials[key] = _material_for(part, variation)
		meshes_built += 1
	var node := MeshInstance3D.new()
	node.name = id
	node.mesh = _meshes[key]
	node.material_override = _materials[key]
	node.position = position
	return node


static func _mesh_for(part: Dictionary) -> Mesh:
	var size: Array = part.size
	match String(part.shape):
		"cylinder":
			var cylinder := CylinderMesh.new()
			cylinder.top_radius = float(size[0])
			cylinder.bottom_radius = float(size[0])
			cylinder.height = float(size[1])
			return cylinder
		"sphere":
			var sphere := SphereMesh.new()
			sphere.radius = float(size[0])
			sphere.height = float(size[0]) * 2.0
			return sphere
		"capsule":
			var capsule := CapsuleMesh.new()
			capsule.radius = float(size[0])
			capsule.height = float(size[1])
			return capsule
	var box := BoxMesh.new()
	box.size = Vector3(float(size[0]), float(size[1]), float(size[2]))
	return box


static func _material_for(part: Dictionary, variation: int) -> Material:
	var color := Color(String(part.color))
	if variation > 0:
		color = color.lightened(SHADE_PER_VARIATION * variation)
	var material := StandardMaterial3D.new()
	material.albedo_color = color
	material.roughness = 0.9
	return material


## Design inventado (AD-141, `GET /designs/{id}`): uma malha por parte, na forma e no tamanho que o servidor mediu; a cor, a
## rugosidade (1 − acabamento) e o metálico (condutividade alta) vêm do material. Nada desenhado à mão por invenção.
## Cilindro e cápsula com `axis` "x" deitam ao longo do comprimento (a malha do Godot nasce em pé).
static func build_design(design: Dictionary) -> Node3D:
	var looks := {}
	for look in design.get("materials", []):
		looks[int(look.id)] = look
	var root := Node3D.new()
	root.name = "design_%d" % int(design.get("id", 0))
	for part in design.get("parts", []):
		var node := MeshInstance3D.new()
		node.mesh = _mesh_for(part)
		node.material_override = _material_from_look(looks.get(int(part.material), {}))
		var offset: Array = part.offset
		node.position = Vector3(float(offset[0]), float(offset[1]), float(offset[2]))
		if String(part.get("axis", "")) == "x":
			node.rotation = Vector3(0.0, 0.0, PI / 2.0)
		root.add_child(node)
	return root


static func _material_from_look(look: Dictionary) -> Material:
	var material := StandardMaterial3D.new()
	material.albedo_color = Color(String(look.get("color", "#808080")))
	material.roughness = clampf(1.0 - float(look.get("finish", 0.1)), 0.0, 1.0)
	material.metallic = 1.0 if float(look.get("conductivity", 0.0)) >= 0.5 else 0.0
	return material
