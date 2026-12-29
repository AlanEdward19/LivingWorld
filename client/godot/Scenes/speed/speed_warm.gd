extends RefCounted
## #1361: compilar um desenho novo no meio da corrida engasgaria. Tudo o que ela usa aparece uma vez no aquecimento, atrás da tela de entrada (`prewarm.gd`),
## na forma em que vai ser desenhado; os materiais ficam guardados lá.

const Trail := preload("res://Scenes/speed/speed_trail.gd")
const Gusts := preload("res://Scenes/speed/speed_gusts.gd")


static func steps(holder: Node3D) -> Array[Callable]:
	var out: Array[Callable] = []
	out.append(func() -> void: _show(holder, Gusts.twin(load("res://Scenes/npc_actor.gd")._rim_material(Color("c08a6a"))), BoxMesh.new()))
	out.append(func() -> void: _show(holder, _of(Trail.BODY), BoxMesh.new()))
	out.append(func() -> void: _show(holder, _of(Trail.WAKE), Trail._strips()))
	out.append(func() -> void: _show(holder, _of(Trail.DEBRIS), QuadMesh.new()))
	out.append(func() -> void: _show(holder, _of(Trail.BURST), Trail._rings()))
	return out


static func _of(shader: Shader) -> ShaderMaterial:
	var out := ShaderMaterial.new()
	out.shader = shader
	return out


static func _show(holder: Node3D, material: Material, mesh: Mesh) -> void:
	var node := MeshInstance3D.new()
	node.mesh = mesh
	node.material_override = material
	node.custom_aabb = AABB(-Vector3.ONE, Vector3.ONE * 2.0)
	node.scale = Vector3.ONE * 0.2
	node.position = Vector3(1.6, 0.8, 0)
	holder.add_child(node)
