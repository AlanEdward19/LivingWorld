extends Node3D
## #689: o que as camadas do cosmos têm em comum: nó com shader próprio, ordem de desenho e fita de linhas num desenho só.

var noise: Texture3D
var parts: Array[GeometryInstance3D] = []


func part(mesh_or_multi: Resource, shader: Shader, order: int) -> GeometryInstance3D:
	var node: GeometryInstance3D
	if mesh_or_multi is MultiMesh:
		node = MultiMeshInstance3D.new()
		node.multimesh = mesh_or_multi
		mesh_or_multi.custom_aabb = AABB(Vector3.ONE * -1e6, Vector3.ONE * 2e6)
	else:
		node = MeshInstance3D.new()
		node.mesh = mesh_or_multi
	node.custom_aabb = AABB(Vector3.ONE * -1e6, Vector3.ONE * 2e6)
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var material := ShaderMaterial.new()
	material.shader = shader
	material.render_priority = order
	material.set_shader_parameter("noise_tex", noise)
	node.material_override = material
	node.visible = false
	add_child(node)
	parts.append(node)
	return node


static func quad() -> QuadMesh:
	var mesh := QuadMesh.new()
	mesh.size = Vector2(2.0, 2.0)
	return mesh


static func crowd(mesh: Mesh, count: int, colors := false, custom := false) -> MultiMesh:
	var multi := MultiMesh.new()
	multi.transform_format = MultiMesh.TRANSFORM_3D
	multi.use_colors = colors
	multi.use_custom_data = custom
	multi.mesh = mesh
	multi.instance_count = count
	return multi


## Mostra ou esconde pela presença: quem não aparece não custa desenho.
static func appear(node: GeometryInstance3D, presence: float) -> bool:
	node.visible = presence > 0.003
	if node.visible:
		node.material_override.set_shader_parameter("presence", presence)
	return node.visible


static func put(node: GeometryInstance3D, values: Dictionary) -> void:
	for key in values:
		node.material_override.set_shader_parameter(key, values[key])


## Fita: `lines` = [{points: PackedVector3Array, color: Color, tag: float}]. O vértice leva o ponto e o seguinte (CUSTOM0); a largura
## é dada na tela pelo shader. UV = (lado, fração do caminho), UV2.x = etiqueta.
static func ribbon(lines: Array) -> ArrayMesh:
	var at := PackedVector3Array()
	var next := PackedFloat32Array()
	var uv := PackedVector2Array()
	var tags := PackedVector2Array()
	var tint := PackedColorArray()
	var index := PackedInt32Array()
	for line in lines:
		var n: int = line.points.size()
		for i in n:
			var p: Vector3 = line.points[i]
			var q: Vector3 = line.points[i + 1] if i < n - 1 else p * 2.0 - line.points[i - 1]
			var base := at.size()
			for side in [-1.0, 1.0]:
				at.append(p)
				next.append_array(PackedFloat32Array([q.x, q.y, q.z]))
				uv.append(Vector2(side, float(i) / (n - 1)))
				tags.append(Vector2(line.tag, 0.0))
				tint.append(line.color)
			if i < n - 1:
				index.append_array(PackedInt32Array([base, base + 1, base + 2, base + 1, base + 3, base + 2]))
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = at
	arrays[Mesh.ARRAY_CUSTOM0] = next
	arrays[Mesh.ARRAY_TEX_UV] = uv
	arrays[Mesh.ARRAY_TEX_UV2] = tags
	arrays[Mesh.ARRAY_COLOR] = tint
	arrays[Mesh.ARRAY_INDEX] = index
	var mesh := ArrayMesh.new()
	if not at.is_empty():
		mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays, [], {}, Mesh.ARRAY_CUSTOM_RGB_FLOAT << Mesh.ARRAY_FORMAT_CUSTOM0_SHIFT)
	return mesh
