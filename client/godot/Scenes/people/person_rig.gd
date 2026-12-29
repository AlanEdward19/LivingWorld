extends RefCounted
## #1188: os ossos de uma pessoa: medidas dela (`size` do PersonForm) e a pose viram as matrizes que o esqueleto da placa usa. Sem nós: a
## hierarquia é uma conta só, e cada osso leva a escala da pessoa (a malha é a do molde).

const Mold := preload("res://Scenes/people/person_mold.gd")
const ARM := 0.733038
const PARENT := [-1, 0, 1, 2, 3, 2, 2, 5, 7, 8, 9, 10, 9, 6, 13, 14, 15, 16, 15, 0, 19, 20, 0, 22, 23, 4, 4, 4, 4, 4, 4, 4, 4, 4]
enum {PELVIS, WAIST, CHEST, NECK, HEAD, CLAV_L, CLAV_R, ARM_L, FORE_L, HAND_L, FING_L, TIP_L, THUMB_L, ARM_R, FORE_R, HAND_R, FING_R, TIP_R, THUMB_R,
	THIGH_L, SHIN_L, FOOT_L, THIGH_R, SHIN_R, FOOT_R, JAW, LID_L, LID_R, EYE_L, EYE_R, BROW_L, BROW_R, LIP_L, LIP_R, COUNT}

const SMALL := [false, false, false, false, false, false, false, false, false, false, true, true, true, false, false, false, true, true, true, false, false, false, false, false, false]

var rot: Array[Basis] = [] ## a pose: rotação de cada osso no do pai (braço em zero = caído reto)
var hip := Vector3.ZERO ## quanto o quadril sai do lugar de pé (metros)
var calm := {"smile": 0.0, "brow": 0.0, "lid": 0.0, "frown": 0.0, "sad": 0.0} ## o ar de repouso desta pessoa: soma-se a qualquer expressão
var face := {"blink": 0.0, "jaw": 0.0, "smile": 0.0, "brow": 0.0, "frown": 0.0, "gaze": Vector2.ZERO}
var at: PackedVector3Array = [] ## onde cada osso está (metros, no referencial da pessoa)
var turn: Array[Basis] = []
var hip_y := 0.9
var thigh := 0.42
var shin := 0.41
var upper := 0.28
var fore := 0.25
var ankle := 0.08
var _off: PackedVector3Array = []
var _bind: PackedVector3Array = []
var _scale: Array[Basis] = [] ## escala do osso já no desenho do molde
var _skel := RID()
var coarse := false ## malha de longe: rosto e dedos não têm osso próprio
var _rest: Array[Basis] = [] ## por osso, o giro que desfaz o repouso até o filho (`_aim`)


func setup(size: Dictionary, joints: PackedVector3Array) -> void:
	_bind = joints
	rot.clear(); turn.clear(); _scale.clear()
	at.resize(COUNT); _off.resize(COUNT)
	ankle = 0.084 * float(size.foot)
	var leg_s := (0.915 * float(size.leg) - ankle) / (0.915 - 0.084)
	hip_y = 0.915 * float(size.leg)
	var w: float = size.wide
	var limb: float = size.limb
	var spine := Vector3(w, size.torso, w)
	var hs: float = size.head
	for i in COUNT:
		rot.append(Basis.IDENTITY); turn.append(Basis.IDENTITY)
		var s := spine
		var rest := Basis.IDENTITY
		match i:
			NECK: s = Vector3(lerpf(w, hs, 0.45), size.torso, lerpf(w, hs, 0.45))
			ARM_L, FORE_L: s = Vector3(limb, size.arm, limb); rest = Basis(Vector3.BACK, -ARM)
			ARM_R, FORE_R: s = Vector3(limb, size.arm, limb); rest = Basis(Vector3.BACK, ARM)
			HAND_L, FING_L, TIP_L, THUMB_L: s = Vector3.ONE * float(size.hand); rest = Basis(Vector3.BACK, -ARM)
			HAND_R, FING_R, TIP_R, THUMB_R: s = Vector3.ONE * float(size.hand); rest = Basis(Vector3.BACK, ARM)
			THIGH_L, THIGH_R, SHIN_L, SHIN_R: s = Vector3(limb, leg_s, limb)
			FOOT_L, FOOT_R: s = Vector3.ONE * float(size.foot)
			_:
				if i == HEAD or i >= JAW: s = Vector3.ONE * hs
		_scale.append(Basis.from_scale(s) * rest)
		var up: int = PARENT[i]
		if up >= 0: # o lugar no osso do pai, com a escala dele
			_off[i] = _scale[up] * (joints[i] - joints[up]) * (float(size.get("neck", 1.0)) if i == HEAD else 1.0)
	_rest.clear()
	for i in COUNT:
		var ry := -_off[i].normalized()
		var rz := (Vector3.BACK - ry * Vector3.BACK.dot(ry)).normalized()
		_rest.append(Basis(ry.cross(rz), ry, rz).inverse() if _off[i] != Vector3.ZERO else Basis.IDENTITY)
	thigh = _off[SHIN_L].length(); shin = _off[FOOT_L].length()
	upper = _off[FORE_L].length(); fore = _off[HAND_L].length()


func attach(instance: RID) -> void:
	if not _skel.is_valid():
		_skel = RenderingServer.skeleton_create()
		RenderingServer.skeleton_allocate_data(_skel, COUNT)
	RenderingServer.instance_attach_skeleton(instance, _skel)


## Os ossos como estão agora, num esqueleto à parte: quem recebe o apaga.
func copy() -> RID:
	var out := RenderingServer.skeleton_create()
	RenderingServer.skeleton_allocate_data(out, COUNT)
	for i in COUNT:
		RenderingServer.skeleton_bone_set_transform(out, i, RenderingServer.skeleton_bone_get_transform(_skel, i))
	return out


func free_skeleton() -> void:
	if _skel.is_valid():
		RenderingServer.free_rid(_skel)
		_skel = RID()


func reset() -> void:
	for i in COUNT:
		rot[i] = Basis.IDENTITY
	hip = Vector3.ZERO


## Leva a pose aos ossos. `with_face` falso poupa as contas do rosto (de longe ele não muda).
func apply(with_face := true) -> void:
	turn[PELVIS] = rot[PELVIS]
	at[PELVIS] = Vector3(0, hip_y, 0) + hip + _scale[PELVIS] * (_bind[PELVIS] - Vector3(0, 0.915, 0))
	for i in range(1, JAW):
		if coarse and SMALL[i]:
			continue
		var up: int = PARENT[i]
		turn[i] = turn[up] * rot[i]
		at[i] = at[up] + turn[up] * _off[i]
	for i in JAW:
		if coarse and SMALL[i]:
			continue
		var b := turn[i] * _scale[i]
		RenderingServer.skeleton_bone_set_transform(_skel, i, Transform3D(b, at[i] - b * _bind[i]))
	var g := turn[HEAD]
	if with_face and not coarse:
		_face(g)


func _send(i: int, b: Basis) -> void:
	RenderingServer.skeleton_bone_set_transform(_skel, i, Transform3D(b, at[i] - b * _bind[i]))


func _face(g: Basis) -> void:
	var hs := _scale[HEAD]
	for i in range(JAW, COUNT):
		at[i] = at[HEAD] + g * _off[i]
	_send(JAW, g * Basis(Vector3.RIGHT, 0.30 * float(face.jaw)) * hs)
	var gaze: Vector2 = face.gaze
	var smile := clampf(float(face.smile) + float(calm.smile) * (1.0 - absf(float(face.smile))), -1.0, 1.0)
	var frown := maxf(float(face.frown), float(calm.frown))
	var lift := float(face.brow) + float(calm.brow)
	var sad := maxf(float(face.get("sad", 0.0)), float(calm.sad))
	var look := Basis.from_euler(Vector3(-gaze.y, gaze.x, 0))
	var shut := clampf(float(face.blink) + float(calm.lid) * (1.0 - float(face.blink)) + 0.22 * maxf(smile, 0.0) - 0.35 * gaze.y, -0.25, 1.0)
	for i in [LID_L, LID_R]:
		_send(i, g * Basis(Vector3.RIGHT, 0.86 * shut) * hs)
	for i in [EYE_L, EYE_R]:
		_send(i, g * look * hs)
	var k := hs.x.x * 0.232
	for i in [BROW_L, BROW_R]:
		var s := 1.0 if i == BROW_L else -1.0
		at[i] += g * Vector3(-0.020 * frown * s, 0.050 * lift - 0.030 * frown, 0.0) * k
		# a ponta de dentro sobe na tristeza e desce na raiva
		_send(i, g * Basis(Vector3.BACK, s * (0.42 * frown - 0.50 * sad)) * hs)
	for i in [LIP_L, LIP_R]:
		var s := 1.0 if i == LIP_L else -1.0
		var v := smile
		at[i] += g * Vector3(0.022 * maxf(v, 0.0) * s, (0.044 if v > 0.0 else 0.026) * v, -0.010 * absf(v)) * k
		_send(i, g * hs)


## Dobra um membro de dois ossos até `to` (metros, referencial da pessoa); `pole` diz para onde a junta aponta.
func reach(root: int, to: Vector3, pole: Vector3) -> void:
	var up: int = PARENT[root]
	var base := turn[up]
	var from := at[up] + base * _off[root]
	var l1 := _off[root + 1].length()
	var l2 := _off[root + 2].length()
	var d := to - from
	var len := clampf(d.length(), absf(l1 - l2) + 0.005, (l1 + l2) * 0.9995)
	var dir := d.normalized()
	var p := (pole - dir * pole.dot(dir)).normalized()
	var a := acos(clampf((l1 * l1 + len * len - l2 * l2) / (2.0 * l1 * len), -1.0, 1.0))
	var joint := from + (dir * cos(a) + p * sin(a)) * l1
	var end := from + dir * len
	var front := -p if root == ARM_L or root == ARM_R else p # o joelho aponta para a frente do osso; o cotovelo, para trás
	var g1 := _aim(joint - from, root + 1, front)
	var g2 := _aim(end - joint, root + 2, front)
	rot[root] = base.inverse() * g1
	rot[root + 1] = g1.inverse() * g2
	turn[root] = g1; turn[root + 1] = g2
	at[root] = from; at[root + 1] = joint; at[root + 2] = end


## A rotação que leva o osso que acaba em `child` a apontar para `d`, com a frente (+z) do lado de `front`.
func _aim(d: Vector3, child: int, front: Vector3) -> Basis:
	var y := -d.normalized()
	var z := (front - y * front.dot(y)).normalized()
	return Basis(y.cross(z), y, z) * _rest[child]
