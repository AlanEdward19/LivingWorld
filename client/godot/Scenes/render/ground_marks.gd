extends MultiMeshInstance3D
## #1369: o gelo e a queimadura que um poder deixou no chão (`store.marks`, do motor): uma chamada de desenho para todos, parada entre uma mudança e outra. Sem marca não há malha.

const Grid := preload("res://Scenes/grid.gd")
const PAINT := preload("res://shaders/power/mark.gdshader")
const ABOVE := 0.035

var store


func _init() -> void:
	name = "GroundMarks"
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	visible = false


func rebuild() -> void:
	var marks: Array = store.marks.values() if store != null and store.kind != "Interior" else []
	visible = not marks.is_empty()
	if marks.is_empty():
		multimesh = null
		return
	if multimesh == null:
		var sheet := PlaneMesh.new()
		sheet.size = Vector2.ONE
		multimesh = MultiMesh.new()
		multimesh.transform_format = MultiMesh.TRANSFORM_3D
		multimesh.use_custom_data = true
		multimesh.mesh = sheet
		var paint := ShaderMaterial.new()
		paint.shader = PAINT
		material_override = paint
	multimesh.instance_count = marks.size()
	for i in marks.size():
		var mark: Dictionary = marks[i]
		var wide := Vector2(mark.rect.size)
		var mid := Vector2(mark.rect.position) + wide * 0.5
		var lean: Vector3 = Grid.tilt_at(mid.x, mid.y)
		multimesh.set_instance_transform(i, Transform3D(Basis(Vector3(wide.x, lean.x * wide.x, 0), Vector3.UP, Vector3(0, lean.y * wide.y, wide.y)),
			Grid.on_ground(Vector3(mid.x, 0, mid.y), ABOVE + lean.z + 0.002 * (i % 7))))
		multimesh.set_instance_custom_data(i, Color(float(hash(int(mark.id)) & 0xff) / 256.0, 0.0 if mark.kind == "ice" else 1.0, maxf(wide.x, wide.y) * 0.5, 0))
