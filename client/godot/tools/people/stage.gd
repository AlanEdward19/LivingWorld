extends RefCounted
## #1188: no estúdio, uma pessoa como o jogo a monta (NpcActor), com o boneco de hoje ou com o corpo novo por cima, e em pose do jogo.
const NpcActor := preload("res://Scenes/npc_actor.gd")
const PersonSkin := preload("res://Scenes/people/person_skin.gd")


## o design como o motor o manda: as cores em texto.
static func _plain(d: Dictionary) -> Dictionary:
	var out := d.duplicate(true)
	for m in out.materials:
		if m.color is Color: m.color = "#" + m.color.to_html(false)
		m.id = int(m.id)
	for q in out.parts: q.material = int(q.material)
	out.id = int(out.id)
	return out


static func actor(root: Node, p: Dictionary, at: Vector3) -> Node3D:
	var d: Dictionary = p.data
	var holder := Node3D.new()
	root.add_child(holder)
	holder.scale = Vector3.ONE * 1.5
	holder.position = at
	holder.rotation.y = float(p.get("yaw", 0.0))
	PersonSkin.on = p.get("new", true)
	var a := NpcActor.new()
	holder.add_child(a)
	var age := int(d.age)
	a.setup(int(p.get("id", 1000)), Vector2i.ZERO, 5, null, {})
	a.position = Vector3.ZERO
	a._from = Vector3.ZERO; a._to = Vector3.ZERO
	a.apply_observable({"name": "P", "sex": d.sex, "age": age, "stage": "Child" if age < 13 else ("Elder" if age >= 60 else "Adult"), "profession_id": 1, "profession_name": String(p.get("trade", "")),
		"height_cm": float(d.get("height_cm", 0.0)), "growth": 1.0, "pregnancy": float(d.get("pregnancy", 0.0)), "dominant": String(p.get("feel", "")), "held": p.get("held", {}), "carried": p.get("carried", [])})
	var street: bool = p.get("street", false) # como a vila monta: nada dado, tudo da semente da pessoa
	if not street:
		a._skin_color = d.skin
		a._skin_mesh.material_override = a._shared_mat(d.skin)
		a._hair_base = d.hair
		a._paint_hair()
		a._set_cloth(d.wear.get("colors", {}).get("top", Color("8c8262")))
	if p.has("tool"): a._set_tool_kind(String(p.tool))
	if p.has("design"): a.set_held_design(_plain(p.design))
	if not street:
		a.look = a.look.duplicate(); a.look["person"] = d
	a.set_detail(true)
	a.set_far(false)
	if a._rig != null:
		a._rig.refit(a)
	if p.has("use"):
		a.set_use_motion(String(p.use))
	if p.has("action"):
		a.set_action(int(p.action), null)
	a.running = bool(p.get("running", false))
	var dt := 1.0 / 60.0
	if float(p.get("speed", 0.0)) > 0.0: # anda de verdade alguns metros e volta ao lugar da foto
		var speed: float = p.speed
		var t := float(p.get("t", 1.6))
		a.position = Vector3.ZERO
		a.glide_to(Vector3(0, 0, speed * 8.0), 8.0)
		for k in int(t / dt):
			a.advance(dt)
		holder.position -= holder.basis * a.position
	else:
		if p.has("gesture"):
			a.play_gesture(String(p.gesture), 4.0)
		for k in int(float(p.get("t", 1.2)) / dt):
			a.advance(dt)
		holder.position -= holder.basis * a.position
	if p.get("new", true):
		if not street:
			a.look = a.look.duplicate()
			a.look["person"] = d
		var skin := PersonSkin.put_on(a)
		skin.pinned = true
		skin.refit(int(p.get("level", 0)), true)
		skin.follow()
		holder.set_meta("skin", skin)
	holder.set_meta("actor", a)
	return holder


## A proposta A antiga (dados exportados pelo protótipo), para a comparação.
static func old_a(root: Node, folder: String, i: int, at: Vector3) -> Node3D:
	var code := GDScript.new()
	code.source_code = FileAccess.get_file_as_string(folder + "/gente.gd")
	code.reload()
	var node: Node3D = code.monta("%s/saida/natural-vila/%d" % [folder, i])
	root.add_child(node)
	node.position = at
	code.pose(node, 1.2, 0.0, 0.0)
	return node
