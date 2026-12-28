extends Node3D
## #1188: veste um NpcActor com a pessoa nova. A pose continua sendo a do jogo (andar, trabalhar, sentar, deitar, gestos, mão no objeto): aqui
## só se lê onde ela pôs tronco, mãos e pés e se leva o corpo desta pessoa até lá, com o comprimento de braço e perna que ela tem.

const Figure := preload("res://Scenes/people/person_figure.gd")
const PersonMesh := preload("res://Scenes/people/person_mesh.gd")
const Form := preload("res://Scenes/people/person_form.gd")
const From := preload("res://Scenes/people/person_from_npc.gd")
const Poses := preload("res://Scenes/people/person_poses.gd")
const Rig := preload("res://Scenes/people/person_rig.gd")
const Pose := preload("res://Scenes/body_pose.gd")
const UNIT := 1.5 ## metros por unidade do jogo

var a ## o NpcActor
var fig: Figure
var data: Dictionary = {}
var _key := 0
var _job := -1
var _next := {}
var _u := UNIT
var _open := 0.1
var _far := false
var _turned := Vector2.ZERO


static func put_on(actor) -> Node3D:
	var node: Node3D = load("res://Scenes/people/person_skin.gd").new()
	node.a = actor
	actor.add_child(node)
	node.refit(true)
	return node


## Refaz o corpo se o que se sabe da pessoa mudou. Fora do quadro; `now` monta na hora (fotos).
func refit(now := false) -> void:
	data = From.of(a)
	var key := hash(data) ^ int(a.far_lod)
	if key == _key and fig != null:
		return
	_key = key
	_far = a.far_lod
	var level := 1 if a.far_lod else 0
	if now:
		var form := Form.of(data)
		_wear(form, PersonMesh.build(form, level))
	elif _job < 0:
		_next = {}
		_job = WorkerThreadPool.add_task(_work.bind(data, level, _next))


static func _work(from: Dictionary, level: int, out: Dictionary) -> void:
	var form := Form.of(from)
	out["built"] = PersonMesh.build(form, level)
	out["form"] = form


func _wear(form: Dictionary, built: Dictionary) -> void:
	if fig == null:
		fig = Figure.new()
		add_child(fig)
	fig.form = form
	fig.wear(built)
	_u = UNIT * a.scale.x
	scale = Vector3.ONE / _u
	_hide_old()
	Poses.arms_down(fig.rig, form)
	_open = absf(fig.rig.rot[Rig.ARM_L].get_euler().z)
	follow()


## As peças do boneco antigo ficam (o jogo mede por elas), só não se desenham.
func _hide_old() -> void:
	for root in [a._body, a._pelvis_node() if a.has_method("_pelvis_node") else null] + a._legs:
		if root != null:
			_mute(root)
	if a._rig != null and a._rig._pelvis != null:
		a._rig._pelvis.layers = 0


func _mute(node: Node) -> void:
	if node == a._tool or node == a._held or node == a._sack or node == a._zzz or node is Label3D:
		return
	if node is MeshInstance3D:
		node.layers = 0
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	for child in node.get_children():
		_mute(child)


func _process(_dt: float) -> void:
	if _job >= 0 and WorkerThreadPool.is_task_completed(_job):
		WorkerThreadPool.wait_for_task_completion(_job)
		_job = -1
		_wear(_next.form, _next.built)


func _exit_tree() -> void:
	if _job >= 0:
		WorkerThreadPool.wait_for_task_completion(_job)
		_job = -1


## Depois de cada pose do jogo.
func follow() -> void:
	if fig == null:
		return
	var r: Rig = fig.rig
	var body: Transform3D = a._body.transform
	var rig = a._rig
	var on: bool = rig != null and rig.active
	var lying: bool = on and not rig._pelvis.visible or a.lies_down()
	var lean: Basis = body.basis.orthonormalized()
	var stoop: float = fig.form.stoop
	var hip_old: Vector3 = body * Vector3(0, a.hip_y, 0)
	var walk := 0.0
	if lying:
		r.rot[Rig.PELVIS] = lean
		r.rot[Rig.WAIST] = Basis.IDENTITY
		r.rot[Rig.CHEST] = Basis.IDENTITY
		r.hip = hip_old * _u - Vector3(0, r.hip_y, 0)
	else:
		if on:
			hip_old = rig._pelvis.position
			walk = rig.gait
		var low := clampf((1.0 - hip_old.y / a.hip_y) / 0.35, 0.0, 1.0)
		r.hip = Vector3(hip_old.x * _u, lerpf(hip_old.y / a.hip_y * r.hip_y, hip_old.y * _u + 0.03, low) - r.hip_y - 0.006, hip_old.z * _u)
		var q := lean.get_rotation_quaternion()
		var sway := 0.0
		var twist := 0.0
		if walk > 0.0:
			sway = sin(rig.phase) * walk; twist = cos(rig.phase) * walk
		var still := 1.0 - walk
		var side := 1.0 if a.npc_id % 2 == 0 else -1.0
		r.rot[Rig.PELVIS] = Poses.e(0.02, -0.10 * twist + 0.04 * still * side, 0.035 * sway + 0.045 * still * side * (1.0 - low))
		r.rot[Rig.WAIST] = Basis(Quaternion.IDENTITY.slerp(q, 0.45)) * Poses.e(stoop * 0.30, 0.09 * twist, -0.03 * sway - 0.05 * still * side * (1.0 - low))
		r.rot[Rig.CHEST] = Basis(Quaternion.IDENTITY.slerp(q, 0.55)) * Poses.e(stoop * 0.45 - 0.03, 0.12 * twist - 0.03 * still * side, -0.03 * still * side * (1.0 - low))
	var nod: Basis = a._head.transform.basis.orthonormalized()
	r.rot[Rig.NECK] = Poses.e(0.08 + stoop * 0.12, 0, 0) * Basis(Quaternion.IDENTITY.slerp(nod.get_rotation_quaternion(), 0.35))
	r.rot[Rig.HEAD] = Poses.e(-0.08 - stoop * 0.70, 0, 0) * Basis(Quaternion.IDENTITY.slerp(nod.get_rotation_quaternion(), 0.65))
	r.apply(false)
	for i in 2:
		_arm(r, i, rig if on else null, body, lean)
		_leg(r, i, rig if on else null, lying, walk)
	if a.near_detail or a.full_rig:
		_expression(r)
		fig.draw(true)
	else:
		fig.draw(false)
	if on:
		_carry(r, rig, body)


## O braço: a mão vai para onde a pose do jogo a pôs, na medida deste braço; o cotovelo cai para fora e para trás.
func _arm(r: Rig, i: int, rig, body: Transform3D, lean: Basis) -> void:
	var s := -1.0 if i == 0 else 1.0
	var root := Rig.ARM_R if i == 0 else Rig.ARM_L
	var arm: Node3D = a._arms[i]
	var b := arm.transform.basis.orthonormalized()
	var fore: Basis = rig._elbows[i].transform.basis if rig != null else Basis.IDENTITY
	var v: Vector3 = (b * Vector3(0, -Pose.UPPER_ARM, 0) + b * fore * Vector3(0, -Pose.FOREARM, 0)) / (Pose.UPPER_ARM + Pose.FOREARM)
	var reach := r.upper + r.fore
	var loose := smoothstep(0.80, 0.99, -v.y / maxf(v.length(), 0.01))
	var chest := r.turn[Rig.CHEST]
	var hand := chest * ((v + Vector3(s * sin(_open + 0.03), 0.0, 0.055) * loose) * reach * lerpf(0.97, 0.965, loose))
	var base := r.at[r.PARENT[root]] + r.turn[r.PARENT[root]] * r._off[root]
	hand += base
	var pole := lean * Vector3(s * lerpf(0.9, 0.45, loose), lerpf(-0.9, -0.1, loose), lerpf(-0.45, -1.0, loose))
	var grip := 0.14
	if rig != null and float(rig._ik_w[i]) > 0.001:
		var old: Vector3 = (body * (arm.position + (b * Vector3(0, -Pose.UPPER_ARM, 0) + b * fore * Vector3(0, -Pose.FOREARM, 0)))) * _u
		hand = hand.lerp(old, float(rig._ik_w[i]))
		grip = 0.35
	r.reach(root, hand, pole)
	var holds: bool = (i == 1 and a._tool != null and a._tool.visible) or (i == 0 and a._held != null and a._held.visible)
	r.rot[root + 2] = Poses.e(0, 0.16 * s, 0)
	Poses.grip(r, root + 2, 0.95 if holds else grip)


func _leg(r: Rig, i: int, rig, lying: bool, walk: float) -> void:
	var s := -1.0 if i == 0 else 1.0
	var root := Rig.THIGH_R if i == 0 else Rig.THIGH_L
	var leg: Node3D = a._legs[i]
	var b := leg.transform.basis.orthonormalized()
	if rig == null or lying:
		var knee: Basis = rig._knees[i].transform.basis if rig != null else Basis(Vector3.RIGHT, 0.06 + 0.35 * absf(leg.rotation.x))
		r.rot[root] = r.turn[Rig.PELVIS].inverse() * b * (Basis(Vector3.RIGHT, -0.03 - 0.17 * absf(leg.rotation.x)) if rig == null else Basis.IDENTITY)
		r.rot[root + 1] = knee
		r.rot[root + 2] = (r.rot[root] * knee).inverse() if not lying else Poses.e(0.5)
		return
	var knee: Basis = rig._knees[i].transform.basis
	var foot := leg.position + b * Vector3(0, -a.thigh, 0) + b * knee * Vector3(0, -a.shin, 0)
	var turn: Basis = (b * knee * rig._ankles[i].transform.basis).orthonormalized()
	var hips := r._off[Rig.THIGH_L].x
	var still := 1.0 - walk
	var to := Vector3(s * hips * lerpf(1.08, 0.80, walk) + rig._pelvis.position.x * _u, (foot.y - Pose.ANKLE_H) * _u + r.ankle, foot.z * _u + 0.035 * still * (s if a.npc_id % 2 == 0 else -s))
	r.reach(root, to, Vector3(0.18 * s, 0, 1))
	r.rot[root + 2] = r.turn[root + 1].inverse() * turn * Poses.e(0, 0.14 * s * (0.5 + 0.5 * still), 0)


## Ferramenta e peça na mão: o pivô da mão antiga vem para a palma nova (a conta do jogo é refeita a cada pose e não lê este nó).
func _carry(r: Rig, rig, body: Transform3D) -> void:
	for i in 2:
		var prop: Node3D = a._tool if i == 1 else a._held
		if prop == null or not prop.visible:
			continue
		var h := Rig.HAND_R if i == 0 else Rig.HAND_L
		var s := -1.0 if i == 0 else 1.0
		var g: Basis = r.turn[h]
		var palm := (r.at[h] + g * (Vector3(-0.026 * s, -0.080, 0.004) * r._scale[Rig.HAND_L].y.length())) / _u
		var elbow: Transform3D = body * a._arms[i].transform * rig._elbows[i].transform
		rig._hands[i].transform = elbow.affine_inverse() * Transform3D(g, palm)


const FEEL := {"joy": [0.85, 0.12, 0.25, 0.0, 0.0], "anger": [-0.55, 0.0, -0.35, 1.0, 0.0], "grief": [-0.75, 0.05, 0.35, 0.0, 1.0], "fear": [-0.30, 0.45, 0.9, 0.0, 0.7],
	"shame": [-0.35, 0.0, 0.1, 0.2, 0.6], "loneliness": [-0.40, 0.0, 0.2, 0.0, 0.7]}

func _expression(r: Rig) -> void:
	var f: Array = FEEL.get(String(a.spec.get("expression", "")), [0.10, 0.0, 0.0, 0.0, 0.0])
	r.face.smile = f[0]; r.face.jaw = f[1]; r.face.brow = f[2]; r.face.frown = f[3]; r.face.sad = f[4]
	if a._bubble != null and a._bubble.visible: # fala: a boca abre e fecha
		r.face.jaw = 0.25 + 0.30 * sin(a._clock * 11.0) * sin(a._clock * 4.3)
	r.face.blink = clampf(1.0 - a._blink, 0.0, 1.0)
