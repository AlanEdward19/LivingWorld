extends RefCounted
## #1361: compilar um desenho novo no meio da corrida engasgaria. Tudo o que ela usa aparece uma vez no aquecimento, atrás da tela de entrada (`prewarm.gd`),
## na forma em que vai ser desenhado; os materiais ficam guardados lá.

const Trail := preload("res://Scenes/speed/speed_trail.gd")
const Gusts := preload("res://Scenes/speed/speed_gusts.gd")
const Marks := preload("res://Scenes/speed/speed_marks.gd")
const Rain := preload("res://Scenes/speed/speed_rain.gd")
const LINES := preload("res://shaders/speed/screen.gdshader")
const PLAIN_LINES := preload("res://shaders/speed/screen_plain.gdshader")
const SKIN := preload("res://shaders/speed/body_skin.gdshader")

static var _screens: Array[ShaderMaterial] = [] ## o da tela não é de malha: fica guardado aqui


## `people`: a pessoa do aquecimento, quando já nasceu: o pano dela na rajada tem as formas de pontos das roupas de verdade.
static func steps(holder: Node3D, people := []) -> Array[Callable]:
	var out: Array[Callable] = []
	out.append(func() -> void: _show(holder, Gusts.twin(load("res://Scenes/npc_actor.gd")._rim_material(Color("c08a6a"))), BoxMesh.new()))
	out.append(func() -> void: _cloth(holder, people))
	out.append(func() -> void: _show(holder, Gusts.twin(load("res://Scenes/npc_actor.gd")._rim_material(Color("c08a6a"))), _loose()))
	out.append(func() -> void: _many(holder, _of(Trail.BODY), _figure()))
	out.append(func() -> void: _show(holder, _of(Trail.WAKE), Trail._strips()))
	out.append(func() -> void: _batch(holder, _of(Trail.DEBRIS), Trail._pieces_mesh()))
	out.append(func() -> void: _show(holder, _of(Trail.BURST), Trail._rings()))
	out.append(func() -> void: _show(holder, _of(SKIN), BoxMesh.new()))
	out.append(func() -> void:
		var marks := Marks.new()
		marks.multimesh.visible_instance_count = 1
		holder.add_child(marks))
	out.append(func() -> void: _many(holder, _of(Rain.shader()), QuadMesh.new()))
	out.append(func() -> void: _lines(holder, LINES))
	out.append(func() -> void: _lines(holder, PLAIN_LINES))
	return out


## A placa guarda um desenho por forma de pontos: uma peça de cada forma, com o material da rajada.
static func _cloth(holder: Node3D, people: Array) -> void:
	if people.is_empty() or not is_instance_valid(people[0]):
		return
	var seen := {}
	for part in Gusts.parts_of(people[0]):
		var mesh: Mesh = part[0].mesh
		var form: int = mesh.surface_get_format(0) if mesh is ArrayMesh else -1
		if part[2] != null and not seen.has(form):
			seen[form] = true
			_show(holder, part[2], mesh)


## Uma peça sem lista de índices, como as que o corpo monta ponto a ponto: outra forma, outro desenho.
static func _loose() -> ArrayMesh:
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = PackedVector3Array([Vector3.ZERO, Vector3.UP, Vector3.RIGHT])
	arrays[Mesh.ARRAY_NORMAL] = PackedVector3Array([Vector3.BACK, Vector3.BACK, Vector3.BACK])
	var out := ArrayMesh.new()
	out.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return out


## Uma silhueta de um triângulo, com os mesmos dados por ponto das de verdade (`speed_body.gd`).
static func _figure() -> ArrayMesh:
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = PackedVector3Array([Vector3.ZERO, Vector3.UP, Vector3.RIGHT])
	arrays[Mesh.ARRAY_NORMAL] = PackedVector3Array([Vector3.BACK, Vector3.BACK, Vector3.BACK])
	arrays[Mesh.ARRAY_COLOR] = PackedColorArray([Color.WHITE, Color.WHITE, Color.WHITE])
	arrays[Mesh.ARRAY_INDEX] = PackedInt32Array([0, 1, 2])
	var out := ArrayMesh.new()
	out.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return out


## Em lote, como a corrida desenha: para a placa, o mesmo material fora do lote é outro desenho.
static func _many(holder: Node3D, material: ShaderMaterial, mesh: Mesh) -> MultiMeshInstance3D:
	var many := MultiMesh.new()
	many.transform_format = MultiMesh.TRANSFORM_3D
	many.use_custom_data = true
	many.mesh = mesh
	many.instance_count = 1
	many.set_instance_transform(0, Transform3D())
	many.set_instance_custom_data(0, Color(1, 0, 0, 0))
	return _batch(holder, material, many)


static func _batch(holder: Node3D, material: ShaderMaterial, many: MultiMesh) -> MultiMeshInstance3D:
	var node := MultiMeshInstance3D.new()
	node.multimesh = many
	node.material_override = material
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.custom_aabb = AABB(-Vector3.ONE, Vector3.ONE * 2.0)
	node.scale = Vector3.ONE * 0.2
	node.position = Vector3(1.6, 0.8, 0)
	holder.add_child(node)
	return node


## As linhas da tela, num canto de dois pontos e sem força: só para a placa conhecer o desenho.
static func _lines(holder: Node3D, shader: Shader) -> void:
	var screen := _of(shader)
	_screens = _screens.slice(-1) + ([screen] as Array[ShaderMaterial]) # os dois últimos: cada mundo aquece os seus
	var layer := CanvasLayer.new()
	layer.layer = 1
	var dot := ColorRect.new()
	dot.size = Vector2(2, 2)
	dot.mouse_filter = Control.MOUSE_FILTER_IGNORE
	dot.material = screen
	layer.add_child(dot)
	holder.add_child(layer)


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
