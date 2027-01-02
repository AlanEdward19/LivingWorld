extends MeshInstance3D
## #1370: a criatura que alguém veste no lugar do corpo (`creature_mesh.gd`). Ela anda, golpeia, voa e cai com a pose da pessoa por baixo: cada junta
## copia o giro da junta certa e a criatura usa as medidas dela. Rabo, asa, antena e pernas a mais têm movimento próprio (`bones[].move` no dado).

const CreatureMesh := preload("res://Scenes/power/creature_mesh.gd")
const Rig := preload("res://Scenes/people/person_rig.gd")
const Echo := preload("res://Scenes/people/person_echo.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")

## Junta da criatura -> osso da pessoa.
const AS := {"hip": Rig.PELVIS, "chest": Rig.CHEST, "neck": Rig.NECK, "head": Rig.HEAD, "armL": Rig.ARM_L, "elbowL": Rig.FORE_L, "handL": Rig.HAND_L, "armR": Rig.ARM_R,
	"elbowR": Rig.FORE_R, "handR": Rig.HAND_R, "legL": Rig.THIGH_L, "kneeL": Rig.SHIN_L, "footL": Rig.FOOT_L, "legR": Rig.THIGH_R, "kneeR": Rig.SHIN_R, "footR": Rig.FOOT_R}
## De quatro, as patas da frente vão com a perna do outro lado.
const TROT := {"armL": Rig.THIGH_R, "elbowL": Rig.SHIN_R, "handL": Rig.FOOT_R, "armR": Rig.THIGH_L, "elbowR": Rig.SHIN_L, "handR": Rig.FOOT_L}
const LYING := 0.7 ## o tronco mais deitado que isto toca o chão com qualquer parte

var a ## o NpcActor
var data: Dictionary
var body: Dictionary = {} ## `CreatureMesh.of`
var _skel := RID()
var _at: PackedVector3Array = []
var _turn: Array[Basis] = []
var _of := {} ## nome -> osso
var _t := 0.0


static func put_on(actor, creature: Dictionary, now := false) -> MeshInstance3D:
	var node := new()
	node.name = "Creature"
	node.a = actor
	node.data = creature
	node.process_priority = 50 # depois da pose do dia
	node.body = CreatureMesh.of(creature, now)
	node.visible = false
	actor.skin.add_child(node)
	node._ready_body()
	node.follow(0.0)
	return node


func _ready_body() -> void:
	if body.is_empty():
		return
	mesh = body.mesh
	custom_aabb = AABB(Vector3(-2, -0.6, -2), Vector3(4, 4.2, 4))
	_skel = RenderingServer.skeleton_create()
	RenderingServer.skeleton_allocate_data(_skel, body.bones.size())
	_at.resize(body.bones.size())
	_turn.resize(body.bones.size())
	for i in body.bones.size():
		_of[body.bones[i].name] = i
	tree_entered.connect(_attach) # ao entrar na árvore a malha solta os ossos
	_attach()


func _attach() -> void:
	RenderingServer.instance_attach_skeleton(get_instance(), _skel)


func _notification(what: int) -> void:
	if what == NOTIFICATION_PREDELETE:
		if _skel.is_valid():
			RenderingServer.free_rid(_skel)
		if is_instance_valid(a) and a.skin != null and a.skin.fig != null:
			a.skin.fig.visible = true


func _process(delta: float) -> void:
	var began := Time.get_ticks_usec()
	follow(delta)
	FrameCost.add("creature", began)


## Já é ela que se vê?
func stands() -> bool:
	return not body.is_empty() and a.skin != null and a.skin.stands()


func follow(delta: float) -> void:
	if body.is_empty():
		body = CreatureMesh.of(data)
		_ready_body()
	visible = stands()
	if a.skin.fig != null:
		a.skin.fig.visible = not visible
	if not visible:
		return
	_t += delta
	var r: Rig = a.skin.fig.rig
	if r.turn.size() < Rig.COUNT or r.at.size() < Rig.COUNT:
		return
	var acting: bool = a.power != null and a.power.pose != ""
	var four: bool = data.gait == "four" and not acting
	var flying: bool = a.power != null and a.power.lift > 0.05
	var bones: Array = body.bones
	for i in bones.size():
		var b: Dictionary = bones[i]
		var up: int = b.up
		var above := _turn[up] if up >= 0 else Basis.IDENTITY
		var g := above
		if b.has("move"):
			g = _own_move(b, above, flying)
		elif b.name == "jaw":
			g = above * Basis(Vector3.RIGHT, 0.32 * float(r.face.jaw) + 0.03 + 0.03 * sin(_t * 1.7))
		elif four and TROT.has(b.name):
			g = r.turn[TROT[b.name]]
		elif AS.has(b.name):
			g = r.turn[AS[b.name]]
		_turn[i] = g
		_at[i] = _at[up] + above * (b.at - bones[up].at) if up >= 0 else b.at
	var lying: bool = r.turn[Rig.PELVIS].y.y < LYING
	var floor_ := INF
	if lying:
		for k in Rig.JAW:
			floor_ = minf(floor_, r.at[k].y - 0.09)
	else:
		floor_ = minf(r.at[Rig.FOOT_L].y, r.at[Rig.FOOT_R].y) - r.ankle
	var low := INF
	for e in (body.ends if lying else body.soles):
		low = minf(low, (_at[e[0]] + _turn[e[0]] * (e[1] - bones[e[0]].at)).y - e[2])
	var move := Vector3(r.at[Rig.PELVIS].x, floor_ - low + (float(data.hover) * (1.0 + 0.12 * sin(_t * 1.9)) if not lying else 0.0), r.at[Rig.PELVIS].z)
	var breath := 1.0 + 0.012 * sin(_t * 1.6)
	for i in bones.size():
		var g := _turn[i]
		if bones[i].name == "chest":
			g = g * Basis.from_scale(Vector3(breath, 1.0, breath * breath))
		elif bones[i].name == "eyes": # piscar
			g = g * Basis.from_scale(Vector3(1.0, 1.0 - 0.92 * clampf(float(r.face.blink), 0.0, 1.0), 1.0))
		_at[i] += move
		RenderingServer.skeleton_bone_set_transform(_skel, i, Transform3D(g, _at[i] - g * bones[i].at))


## Rabo e antena ondulam, asa bate (depressa no ar), perna a mais copia outra com atraso de meio passo.
func _own_move(b: Dictionary, above: Basis, flying: bool) -> Basis:
	match b.move:
		"sway":
			var ph: float = _t * b.rate - b.at.length() * 5.0
			return above * Basis.from_euler(Vector3(sin(ph * 0.7) * b.swing * 0.5, sin(ph) * b.swing, 0))
		"flap":
			var beat: float = sin(_t * b.rate * (2.2 if flying else 1.0)) * b.swing * (2.4 if flying else 1.0)
			return above * Basis(Vector3.BACK, beat * b.side)
		"copy":
			var i: int = _of.get(b.of, -1)
			if i >= 0:
				var up: int = body.bones[i].up
				var local := (_turn[up].inverse() if up >= 0 else Basis.IDENTITY) * _turn[i]
				return above * Basis.IDENTITY.slerp(local.orthonormalized(), clampf(rad_to_deg(b.swing) / 100.0, 0.0, 1.0))
	return above


## A criatura parada na pose de agora, para o rastro de quem corre. Quem pede apaga.
func echo(out: Node3D) -> Node3D:
	var twin: MeshInstance3D = Echo.new()
	twin.mesh = mesh
	twin.custom_aabb = custom_aabb
	twin.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	twin._skel = RenderingServer.skeleton_create()
	RenderingServer.skeleton_allocate_data(twin._skel, body.bones.size())
	for i in body.bones.size():
		RenderingServer.skeleton_bone_set_transform(twin._skel, i, RenderingServer.skeleton_bone_get_transform(_skel, i))
	twin.transform = global_transform
	out.add_child(twin)
	return out


## O osso no mundo: de onde sai um poder, onde fica o mostrador. Nulo se a criatura não tem essa junta ou não é ela que se vê.
func point(name: String) -> Variant:
	return global_transform * _at[_of[name]] if visible and _of.has(name) else null
