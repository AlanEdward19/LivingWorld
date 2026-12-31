extends Node3D
## #1188: uma pessoa montada: a malha do molde com os traços dela, os ossos direto na placa e as cores por instância (um material para todos).
## `dress(data)` refaz a forma (na linha de trabalho se `later`); `rig` recebe a pose e `draw()` a leva à tela.

const Form := preload("res://Scenes/people/person_form.gd")
const Mold := preload("res://Scenes/people/person_mold.gd")
const PersonMesh := preload("res://Scenes/people/person_mesh.gd")
const Rig := preload("res://Scenes/people/person_rig.gd")
const Style := preload("res://Scenes/people/person_style.gd")
const Aids := preload("res://Scenes/people/person_aids.gd")

static var _body_mat: ShaderMaterial
static var _glow := false
static var _style := ""

var form: Dictionary = {}
var rig := Rig.new()
var mesh_node: MeshInstance3D
var aids: Aids
var level := 0


const PAINTS := ["face_paint", "face_age", "face_bump", "cloth_folds", "cloth_weave"]


## O material de todas as pessoas, com as pinturas. Montado quando o jogo abre (`app.gd`): a primeira pessoa não engasga o quadro.
static func body_material(glow := false) -> ShaderMaterial:
	if _body_mat == null or _glow != glow or _style != Style.id:
		_glow = glow
		_style = Style.id
		_body_mat = ShaderMaterial.new()
		_body_mat.shader = load("res://shaders/people/person_glow.gdshader" if glow else "res://shaders/people/person.gdshader")
		for t in PAINTS:
			_body_mat.set_shader_parameter(t, _texture(t))
		Style.paint(_body_mat)
	return _body_mat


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
	var built := PersonMesh.build(form, level)
	built["mesh"] = PersonMesh.to_mesh(built, body_material(_glow))
	wear(built)


## Põe a malha pronta (feita aqui ou na linha de trabalho): {mesh, joints, coarse}.
func wear(built: Dictionary) -> void:
	if mesh_node == null:
		mesh_node = MeshInstance3D.new()
		# ao entrar na árvore a malha solta os ossos (não tem um Skeleton3D): prende de novo depois disso, senão quem muda de pai (o morto, quem
		# entra em casa) volta à pose do molde, em pé de braços abertos
		mesh_node.tree_entered.connect(func(): rig.attach(mesh_node.get_instance()))
		add_child(mesh_node)
	mesh_node.mesh = built.mesh
	var tall: float = form.size.tall
	ground_box = AABB(Vector3(-0.6, -0.1, -0.6) * tall, Vector3(1.2, 1.25, 1.2) * tall)
	mesh_node.custom_aabb = ground_box
	_box_at = Vector3.ZERO
	paint(form)
	rig.coarse = built.get("coarse", false)
	rig.setup(form.size, built.joints)
	rig.calm = form.rest
	if is_inside_tree():
		rig.attach(mesh_node.get_instance())
	if aids != null:
		aids.queue_free()
		aids = null
	if not form.missing.is_empty():
		aids = Aids.new()
		add_child(aids)
		aids.build(form)


## As cores desta pessoa, sem tocar na malha.
func paint(from: Dictionary) -> void:
	form["paint"] = from.paint
	for key in form.paint:
		mesh_node.set_instance_shader_parameter(key, form.paint[key])


func _notification(what: int) -> void:
	if what == NOTIFICATION_PREDELETE:
		rig.free_skeleton()


## #1368: a caixa que diz à câmera se a pessoa está à vista vai com o corpo: quem voa, salta ou escala é desenhado longe do nó, que fica no chão, e com
## a caixa no chão sumia ao pairar. Só se mexe quando o corpo sai do lugar mais que `BOX_SLACK` metros: de pé, sentado ou deitado ela fica como está.
const BOX_SLACK := 0.3
var ground_box := AABB()
var _box_at := Vector3.ZERO
func _box_follows() -> void:
	var away: Vector3 = rig.hip
	away.y = maxf(away.y, 0.0)
	if away.length_squared() < BOX_SLACK * BOX_SLACK:
		away = Vector3.ZERO
		if _box_at == Vector3.ZERO:
			return
	elif away.distance_squared_to(_box_at) < BOX_SLACK * BOX_SLACK:
		return
	_box_at = away
	mesh_node.custom_aabb = AABB(ground_box.position + away, ground_box.size).grow(BOX_SLACK if away != Vector3.ZERO else 0.0)


func draw(with_face := true, placed := false) -> void:
	_box_follows()
	if placed:
		rig.finish(with_face)
	else:
		rig.apply(with_face)
	if aids != null:
		aids.follow(rig)
