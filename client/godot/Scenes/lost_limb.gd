extends RefCounted
## #1369: quem perdeu um braço ou uma perna (`NpcObservable.missing`): o antebraço some e a manga acaba no cotovelo; no lugar da perna, abaixo do joelho, uma de madeira. Sem ferida nem
## sangue: o feixe já fechou. De quem está inteiro, custa uma pergunta ao nó.

const KEY := "lost_limb"
const PEG := "PegLeg"


static func tell(actor, missing: String) -> void:
	if missing == "" and not actor.has_meta(KEY):
		return
	if actor.has_meta(KEY) and actor.get_meta(KEY) == missing:
		return
	if missing == "":
		actor.remove_meta(KEY)
	else:
		actor.set_meta(KEY, missing)
	refresh(actor)


## Posto de novo quando o boneco refaz as juntas (de longe ele não as tem).
static func refresh(actor) -> void:
	var rig = actor.get("_rig")
	if rig == null or not rig.built:
		return
	var gone: PackedStringArray = String(actor.get_meta(KEY, "")).split(" ", false)
	for i in rig._elbows.size():
		rig._elbows[i].visible = not ("arms" in gone or i == 0 and "arm" in gone)
	for i in rig._knees.size():
		var lost: bool = "legs" in gone or i == 0 and "leg" in gone
		rig._knees[i].visible = not lost
		_peg(rig._knees[i].get_parent(), rig._knees[i].position, float(actor.shin), lost)


static func _peg(leg: Node3D, knee: Vector3, long: float, on: bool) -> void:
	var peg := leg.get_node_or_null(PEG) as MeshInstance3D
	if not on:
		if peg != null:
			peg.queue_free()
		return
	if peg == null:
		peg = MeshInstance3D.new()
		peg.name = PEG
		var wood := CylinderMesh.new()
		wood.top_radius = 0.045
		wood.bottom_radius = 0.022
		wood.height = 1.0
		wood.radial_segments = 10
		wood.rings = 1
		peg.mesh = wood
		var paint := StandardMaterial3D.new()
		paint.albedo_color = Color("6b4a2c")
		paint.roughness = 0.8
		peg.material_override = paint
		leg.add_child(peg)
	var tall := long + 0.06
	peg.scale = Vector3(1, tall, 1)
	peg.position = knee - Vector3(0, tall * 0.5, 0)
