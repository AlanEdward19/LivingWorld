extends RefCounted
## #1369: a máscara de quem leva vida dupla (`NpcObservable.persona`), em qualquer mundo: tira sobre os olhos, capuz e capa curta, na cor do lado que ele diz ter. Quem se esconde por uma forma
## de poder já vem vestido por ela (`power_body.gd`): dele só muda o nome. Sem ninguém mascarado, custa uma pergunta ao dicionário.

const FormMesh := preload("res://Scenes/power/form_mesh.gd")
const NODE := "PersonaMask"
const COLORS := {"vigilant": [Color("1c2536"), Color("7d1f2a")], "outlaw": [Color("17141a"), Color("2f2a33")]}


static func tell(actor, persona: Dictionary) -> void:
	var name: String = String(persona.get("name", ""))
	if name == "" and not actor.has_meta(NODE):
		return
	if name != "":
		actor.set_display_name(name)
	var side: String = String(persona.side) if persona.get("side") is String else ""
	var worn: Array = actor.get_meta(NODE, ["", []])
	if worn[0] == side + name and (side == "" or worn[1].all(is_instance_valid)):
		return
	for node in worn[1]:
		if is_instance_valid(node):
			node.queue_free()
	if name == "":
		actor.remove_meta(NODE)
		return
	actor.set_meta(NODE, [side + name, _dress(actor, side) if side != "" else []])


## As peças: [nós]. A cabeça mede 0,115 de raio no boneco; tudo vai preso a ela, para virar junto.
static func _dress(actor, side: String) -> Array:
	var head: Node3D = actor._head
	if head == null:
		return []
	var tones: Array = COLORS.get(side, COLORS.vigilant)
	var made: Array = []
	var strip := _piece(FormMesh.part("box", Vector3(0.225, 0.045, 0.02)), tones[0])
	strip.position = Vector3(0, 0.0, 0.108)
	made.append(strip)
	for s in [-1.0, 1.0]:
		var wrap := _piece(FormMesh.part("box", Vector3(0.02, 0.04, 0.12)), tones[0])
		wrap.position = Vector3(0.112 * s, 0.0, 0.05)
		made.append(wrap)
	var cape := _piece(FormMesh.part("cape", Vector3(0.34, 0.42, 0.03)), tones[1])
	cape.position = Vector3(0, -0.13, -0.10)
	cape.set_meta("cape", true)
	(cape.material_override as StandardMaterial3D).cull_mode = BaseMaterial3D.CULL_DISABLED
	made.append(cape)
	for node in made:
		head.add_child(node)
	return made


static func _piece(mesh: Mesh, color: Color) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	node.mesh = mesh
	var paint := StandardMaterial3D.new()
	paint.albedo_color = color
	paint.roughness = 0.85
	node.material_override = paint
	return node
