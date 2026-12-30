extends MultiMeshInstance3D
## #1361: a marca barata de quem corre demais e não tem silhueta à vista: um risco por pessoa, todos num desenho só. Ninguém some sem deixar nada.

const Grid := preload("res://Scenes/grid.gd")
const SHADER := preload("res://shaders/speed/mark.gdshader")
const MOST := 64
const TALL := 1.1 ## u de uma pessoa
const PALE := Color(0.86, 0.91, 0.97, 0.75) ## sem poder com aparência: só o ar

var _count := 0


func _init() -> void:
	name = "SpeedMarks"
	top_level = true
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	extra_cull_margin = 16384.0
	material_override = ShaderMaterial.new()
	material_override.shader = SHADER
	multimesh = MultiMesh.new()
	multimesh.transform_format = MultiMesh.TRANSFORM_3D
	multimesh.use_colors = true
	multimesh.mesh = shape()
	multimesh.instance_count = MOST
	multimesh.visible_instance_count = 0


func begin() -> void:
	_count = 0


func put(actor, way: Vector3, mps: float, look) -> void:
	if _count >= MOST:
		return
	var tall: float = TALL * actor.scale.y
	var back := -way if way.length() > 0.5 else Vector3.BACK
	var across := back.cross(Vector3.UP).normalized()
	multimesh.set_instance_transform(_count, Transform3D(Basis(back * clampf(mps * 0.06, 0.8, 4.0), Vector3.UP * tall, across * tall), actor.position + Vector3.UP * tall * 0.5))
	multimesh.set_instance_color(_count, Color(look.colors[0], 0.85) if look != null else PALE)
	_count += 1


func end() -> int:
	multimesh.visible_instance_count = _count
	visible = _count > 0
	return _count


## Três planos: de lado, de cima e, para quem está bem no caminho, de frente.
static func shape() -> ArrayMesh:
	var v := PackedVector3Array()
	var uv := PackedVector2Array()
	var order := PackedInt32Array()
	for plane in 3:
		var base := v.size()
		for i in 4:
			var u := float(i / 2)
			var side := float(i % 2) - 0.5
			v.append(Vector3(u, side, 0) if plane == 0 else Vector3(u, 0, side * 0.45) if plane == 1 else Vector3(0.05, side, (u - 0.5) * 0.42))
			uv.append(Vector2(u if plane < 2 else 0.2, side + 0.5))
		order.append_array([base, base + 1, base + 2, base + 1, base + 3, base + 2])
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = v
	arrays[Mesh.ARRAY_TEX_UV] = uv
	arrays[Mesh.ARRAY_INDEX] = order
	var out := ArrayMesh.new()
	out.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return out
