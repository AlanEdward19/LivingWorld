extends Node3D
## #1188: uma pessoa montada: a malha do molde com os traços dela, os ossos direto na placa e as cores por instância (um material para todos).
## `dress(data)` refaz a forma (na linha de trabalho se `later`); `rig` recebe a pose e `draw()` a leva à tela.

const Form := preload("res://Scenes/people/person_form.gd")
const Mold := preload("res://Scenes/people/person_mold.gd")
const PersonMesh := preload("res://Scenes/people/person_mesh.gd")
const Rig := preload("res://Scenes/people/person_rig.gd")
const Aids := preload("res://Scenes/people/person_aids.gd")

static var _body_mat: ShaderMaterial
static var _hair_mat: ShaderMaterial
static var _glow := false

var form: Dictionary = {}
var rig := Rig.new()
var mesh_node: MeshInstance3D
var hair_node: MeshInstance3D
var aids: Aids
var level := 0


static func body_material(glow := false) -> ShaderMaterial:
	if _body_mat == null or _glow != glow:
		_glow = glow
		_body_mat = ShaderMaterial.new()
		_body_mat.shader = load("res://shaders/people/person_glow.gdshader" if glow else "res://shaders/people/person.gdshader")
		for t in ["face_paint", "face_age", "face_bump", "cloth_folds", "cloth_weave"]:
			_body_mat.set_shader_parameter(t, _texture(t))
	return _body_mat


static func hair_material() -> ShaderMaterial:
	if _hair_mat == null:
		_hair_mat = ShaderMaterial.new()
		_hair_mat.shader = load("res://shaders/people/person_hair.gdshader")
		_hair_mat.set_shader_parameter("strands", _texture("hair"))
	return _hair_mat


static func _texture(name: String) -> Texture2D:
	var path := "res://people/%s.png" % name
	if ResourceLoader.exists(path):
		return load(path)
	var img := Image.load_from_file(path) # ainda não importada (o estúdio)
	img.generate_mipmaps()
	return ImageTexture.create_from_image(img)


func dress(data: Dictionary, p_level := 0) -> void:
	level = p_level
	form = Form.of(data)
	wear(PersonMesh.build(form, level))


## Põe a malha pronta (feita aqui ou na linha de trabalho).
func wear(built: Dictionary) -> void:
	if mesh_node == null:
		mesh_node = MeshInstance3D.new()
		add_child(mesh_node)
	mesh_node.mesh = PersonMesh.to_mesh(built, body_material(_glow), hair_material(), "body")
	if hair_node == null:
		hair_node = MeshInstance3D.new()
		add_child(hair_node)
	hair_node.mesh = PersonMesh.to_mesh(built, body_material(_glow), hair_material(), "hair")
	hair_node.visible = hair_node.mesh.get_surface_count() > 0
	hair_node.set_instance_shader_parameter("hair_tone", form.paint.hair_tone)
	var tall: float = form.size.tall
	mesh_node.custom_aabb = AABB(Vector3(-0.6, -0.1, -0.6) * tall, Vector3(1.2, 1.25, 1.2) * tall)
	hair_node.custom_aabb = mesh_node.custom_aabb
	for key in form.paint:
		mesh_node.set_instance_shader_parameter(key, form.paint[key])
	rig.coarse = built.get("coarse", false)
	rig.setup(form.size, built.joints)
	rig.calm = form.rest
	if is_inside_tree():
		rig.attach(mesh_node.get_instance())
		rig.attach(hair_node.get_instance())
	if aids != null:
		aids.queue_free()
		aids = null
	if not form.missing.is_empty():
		aids = Aids.new()
		add_child(aids)
		aids.build(form)


func _notification(what: int) -> void:
	if what == NOTIFICATION_ENTER_TREE and mesh_node != null:
		rig.attach(mesh_node.get_instance())
		rig.attach(hair_node.get_instance())
	elif what == NOTIFICATION_PREDELETE:
		rig.free_skeleton()


func draw(with_face := true) -> void:
	rig.apply(with_face)
	if aids != null:
		aids.follow(rig)
