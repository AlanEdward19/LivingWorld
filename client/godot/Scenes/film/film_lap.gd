extends RefCounted
## #1369: a criança no colo de um filme: quem segura (`cradle`), quem vai enrolado na manta (`carried`) e quem fica junto (`beside`). Cada um se acha pelo mais perto:
## o dado não precisa acertar a mão no corpo. Tudo sai dos ossos de quem segura, então vale para qualquer altura e idade.

const Poses := preload("res://Scenes/people/person_poses.gd")
const Rig := preload("res://Scenes/people/person_rig.gd")
const TALL := 1.625 ## as medidas daqui são as de quem tem esta altura

## O eixo da criança no referencial de quem a segura, com a altura TALL: a nuca na dobra do braço esquerdo, os pés para o outro lado e mais baixos.
const NAPE := Vector3(0.125, 1.155, 0.235)
const ALONG := Vector3(0.90, 0.40, 0.02) ## dos pés à cabeça
const FACE := Vector3(-0.30, 0.62, 0.72) ## para onde o rosto olha: para cima, para fora e para o rosto de quem segura
const RINGS := 26
const SIDES := 30


static func scale_of(form: Dictionary) -> float:
	return float(form.size.tall) / TALL


## Onde a criança vai, no referencial de quem a segura. `sway` embala.
static func seat(form: Dictionary, sway := 0.0) -> Transform3D:
	var k := scale_of(form)
	var y := ALONG.rotated(Vector3.BACK, 0.025 * sway).normalized()
	var z := (FACE - y * FACE.dot(y)).normalized()
	return Transform3D(Basis(y.cross(z), y, z), (NAPE + Vector3(0.006 * sway, 0.004 * sway, 0)) * k)


## Sem ninguém que a segure, a criança na manta dorme deitada, a cabeça um pouco mais alta: a da nave. `at` é onde as costas tocam.
static func bed(height: float) -> Transform3D:
	var y := Vector3(0, 0.62, -1.0).normalized()
	var z := (Vector3.UP - y * y.y).normalized()
	return Transform3D(Basis(y.cross(z), y, z), y * height * 0.24 + Vector3(0, height * 0.15, 0))


## Caído sentado no chão, apoiado na mão de trás, um joelho dobrado: quem acabou de sair de debaixo de alguma coisa.
static func ground(r: Rig, form: Dictionary, breath: float) -> void:
	r.reset()
	var k := float(form.size.tall) / 1.755
	r.hip = Vector3(0, 0.105 * k - r.hip_y, 0)
	r.rot[Rig.PELVIS] = Poses.e(-0.42)
	r.rot[Rig.WAIST] = Poses.e(0.10)
	r.rot[Rig.CHEST] = Poses.e(0.12 + 0.015 * breath)
	r.trunk()
	r.rot[Rig.NECK] = Poses.e(0.08)
	r.rot[Rig.HEAD] = Poses.e(-0.02, 0.0, 0.0)
	r.apply(false)
	var long := r.thigh + r.shin
	Poses.feet(r, Vector3(0.13 * k, r.ankle, long * 0.60), Vector3(-0.17 * k, r.ankle, long * 0.93), 0.25, 0.0, -0.5)
	hand(r, Rig.ARM_R, Vector3(-0.30 * k, 0.055 * k, -0.34 * k), Vector3(-0.5, 0.2, -1.0), Vector3(-0.45, -0.05, -0.9), Vector3.DOWN, 0.05)
	hand(r, Rig.ARM_L, r.at[Rig.SHIN_L] + Vector3(0.015, 0.075, -0.03) * k, Vector3(0.9, -0.5, -0.3), Vector3(-0.35, -0.45, 0.85), Vector3(-0.1, -1.0, -0.2), 0.3)
	r.face.brow = 0.6
	r.face.jaw = 0.25


## Quem segura: o antebraço esquerdo por baixo, a mão nas pernas; a outra por cima, no peito da manta; o rosto inclinado para o dela.
static func cradle(r: Rig, form: Dictionary, breath: float, sway: float) -> void:
	Poses.stand(r, form, 0.35, breath)
	var k := scale_of(form)
	r.rot[Rig.WAIST] *= Poses.e(-0.04, 0.0, 0.012 * sway)
	r.rot[Rig.CHEST] *= Poses.e(0.02, 0.06, 0.012 * sway)
	r.trunk()
	var lap := seat(form, sway)
	look(r, lap * (Vector3(0, 0.10, 0.06) * k), 0.74, 0.95)
	r.apply(false)
	# a dobra do braço por baixo da nuca; a mão fecha por fora das pernas
	hand(r, Rig.ARM_L, lap * (Vector3(0.060, -0.300, -0.075) * k), Vector3(0.75, -0.50, 0.10), lap.basis * Vector3(0.35, -0.86, 0.30), lap.basis * Vector3(-0.55, 0.10, 0.80), 0.30)
	hand(r, Rig.ARM_R, lap * (Vector3(-0.055, -0.265, 0.118) * k), Vector3(-0.85, -0.75, -0.10), lap.basis * Vector3(0.52, 0.80, 0.05), lap.basis * Vector3(0.10, 0.05, -1.0), 0.16)
	r.face.smile = 0.42
	r.face.brow = 0.10


## Quem fica junto: o braço passa por trás e a mão pousa no ombro de lá (ou no de cá, se o outro está longe), o rosto na criança. Tudo no referencial desta pessoa.
static func beside(r: Rig, form: Dictionary, breath: float, near: Vector3, far: Vector3, child: Vector3) -> void:
	var s := 1.0 if near.x > 0.0 else -1.0 # o lado em que ela está
	Poses.stand(r, form, 0.45 * s, breath)
	r.rot[Rig.CHEST] *= Poses.e(0.06, 0.08 * s, -0.05 * s)
	r.trunk()
	look(r, child, 0.80, 0.90)
	r.apply(false)
	var root := Rig.ARM_L if s > 0.0 else Rig.ARM_R
	var across := (far - near).normalized()
	var front := across.cross(Vector3.UP) * (1.0 if across.cross(Vector3.UP).dot(child - near) > 0.0 else -1.0)
	var spot := far + across * 0.085 - front * 0.060 + Vector3(0, -0.005, 0)
	if spot.distance_to(r.at[root]) < (r.upper + r.fore) * 0.985:
		hand(r, root, spot, Vector3(0.1 * s, -0.5, -1.0), front * 0.85 + Vector3(0, -0.45, 0), -across, 0.20)
	else:
		hand(r, root, near - across * 0.03 - front * 0.06 + Vector3(0, 0.055, 0), Vector3(-0.2 * s, -1.0, -0.4), front * 0.8 + across * 0.4, Vector3.DOWN, 0.24)
	r.face.smile = 0.34


## A despedida: junto de uma criança que dorme sozinha (a da nave), inclinado para ela, com a mão no vidro.
static func farewell(r: Rig, form: Dictionary, breath: float, child: Vector3) -> void:
	var s := 1.0 if child.x > 0.0 else -1.0
	Poses.stand(r, form, 0.3 * s, breath)
	r.rot[Rig.WAIST] *= Poses.e(0.10, 0.0, 0.0)
	r.rot[Rig.CHEST] *= Poses.e(0.12, 0.10 * s, 0.0)
	r.trunk()
	look(r, child, 0.95, 0.95)
	r.apply(false)
	var root := Rig.ARM_L if s > 0.0 else Rig.ARM_R
	var away := Vector3(r.at[root].x - child.x, 0, -child.z).normalized()
	hand(r, root, child + away * 0.47 + Vector3(0, -0.03, 0), Vector3(0.7 * s, -1.0, -0.2), -away + Vector3(0, 0.45, 0), Vector3(0, -0.8, 0) - away * 0.6, 0.08)
	r.face.sad = 0.45
	r.face.brow = 0.20


## Vira o pescoço e a cabeça para `to` (referencial da pessoa), até onde um pescoço vai; depois disso vão os olhos.
static func look(r: Rig, to: Vector3, side: float, down: float) -> void:
	var eye := r.at[Rig.HEAD] + Vector3(0, 0.07, 0.05) * r._scale[Rig.HEAD].x.x
	var d := (r.turn[Rig.CHEST].inverse() * (to - eye)).normalized()
	var yaw := atan2(d.x, maxf(d.z, 0.05)) * side
	var pitch := -asin(clampf(d.y, -1.0, 1.0)) * down
	var turned := clampf(yaw, -0.95, 0.95)
	var bent := clampf(pitch, -0.45, 0.72)
	r.rot[Rig.NECK] = Poses.e(bent * 0.38, turned * 0.40, -turned * 0.06)
	r.rot[Rig.HEAD] = Poses.e(bent * 0.62, turned * 0.60, -turned * 0.10)
	r.face.gaze = Vector2(clampf(yaw - turned, -0.3, 0.3), clampf(bent - pitch, -0.42, 0.3))


## Leva um braço até `wrist` e põe a mão: `fingers` é para onde os dedos apontam, `palm` para onde a palma olha.
static func hand(r: Rig, root: int, wrist: Vector3, pole: Vector3, fingers: Vector3, palm: Vector3, close: float) -> void:
	r.reach(root, wrist, pole)
	var s := 1.0 if root == Rig.ARM_L else -1.0
	var y := -fingers.normalized()
	var x := -palm * s
	x = (x - y * x.dot(y)).normalized()
	r.rot[root + 2] = r.turn[root + 1].inverse() * Basis(x, y, x.cross(y))
	Poses.grip(r, root + 2, close)


## O corpo dentro da manta: pernas e braços recolhidos. A origem do nó fica na nuca: devolve quanto o corpo desce.
static func tuck(r: Rig, form: Dictionary, breath: float, awake: float) -> Vector3:
	r.reset()
	r.rot[Rig.HEAD] = Poses.e(0.10, -0.10, 0.0)
	r.apply(false)
	for side in 2:
		var s := 1.0 if side == 0 else -1.0
		var leg := Rig.THIGH_L if side == 0 else Rig.THIGH_R
		var long := r.thigh + r.shin
		r.reach(leg, r.at[leg] + Vector3(-s * 0.02, -long * 0.80, long * 0.02), Vector3(s * 0.15, 0, 1))
		var arm := Rig.ARM_L if side == 0 else Rig.ARM_R
		r.reach(arm, r.at[Rig.CHEST] + Vector3(s * 0.055, -0.10, 0.035) * (float(form.size.tall) / 0.71), Vector3(s, -1, 0))
		Poses.grip(r, arm + 2, 0.6)
	r.face.blink = 1.0 - awake
	r.face.smile = 0.25
	r.face.gaze = Vector2(0.10, 0.10)
	return -r.at[Rig.NECK]


## A manta: um casulo em volta do corpo, com dobras de pano, que abre na altura do rosto e sobe como capuz atrás da cabeça. `h` = altura da criança (m).
static func blanket(h: float, color: Color) -> MeshInstance3D:
	var points := PackedVector3Array(); var uvs := PackedVector2Array(); var index := PackedInt32Array()
	var low := -0.80 * h
	var high := 0.285 * h
	for i in RINGS + 1:
		var u := float(i) / RINGS
		var y := lerpf(low, high, u)
		for j in SIDES + 1:
			points.append(_cloth(y / h, float(j) / SIDES) * h)
			uvs.append(Vector2(float(j) / SIDES, u))
	for i in RINGS:
		for j in SIDES:
			var a := i * (SIDES + 1) + j
			index.append_array([a, a + SIDES + 1, a + 1, a + 1, a + SIDES + 1, a + SIDES + 2])
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	for i in points.size():
		tool.set_uv(uvs[i]); tool.add_vertex(points[i])
	for i in index:
		tool.add_index(i)
	tool.generate_normals()
	var node := MeshInstance3D.new()
	node.mesh = tool.commit()
	var cloth := StandardMaterial3D.new()
	cloth.albedo_color = color
	cloth.roughness = 0.95
	cloth.cull_mode = BaseMaterial3D.CULL_DISABLED
	cloth.rim_enabled = true
	cloth.rim = 0.12
	cloth.rim_tint = 0.8
	node.material_override = cloth
	return node


## Um ponto do pano, em alturas da criança: `y` do pé (−0,8) ao alto da cabeça (0,285), `v` dá a volta a partir do meio da frente.
static func _cloth(y: float, v: float) -> Vector3:
	var open := smoothstep(-0.015, 0.065, y) * 0.27 # o quanto a frente se abre, de cada lado
	var angle := lerpf(open, 1.0 - open, v) * TAU
	var wide: float
	var deep: float
	if y < 0.0:
		var t := y / -0.80
		var round := sqrt(maxf(1.0 - pow(maxf(t - 0.72, 0.0) / 0.28, 2.0), 0.0)) # fecha redondo nos pés
		wide = lerpf(0.165, 0.140, t) * round
		deep = lerpf(0.150, 0.178, smoothstep(0.0, 0.6, t)) * round * (1.0 if cos(angle) > 0.0 else 0.80)
	else:
		var t := y / 0.285
		var round := sqrt(maxf(1.0 - pow(maxf(t - 0.35, 0.0) / 0.65, 2.0), 0.0))
		wide = lerpf(0.165, 0.160, smoothstep(0.0, 0.4, t)) * round
		deep = lerpf(0.150, 0.165, smoothstep(0.0, 0.4, t)) * round * (1.0 if cos(angle) > 0.0 else lerpf(0.80, 1.0, smoothstep(0.0, 0.4, t)))
	# as dobras correm em diagonal, como pano que dá a volta
	var fold := 0.0055 * sin(angle * 3.0 + y * 34.0) + 0.0035 * sin(angle * 5.0 - y * 47.0 + 1.3) + 0.0025 * sin(angle * 9.0 + y * 21.0)
	fold *= smoothstep(0.0, 0.05, minf(wide, deep))
	var lip := 0.014 * smoothstep(0.12, 0.0, minf(v, 1.0 - v)) * smoothstep(-0.05, 0.03, y) # a beirada dobrada
	return Vector3(sin(angle) * (wide + fold + lip), y, cos(angle) * (deep + fold + lip) + (0.012 if y > 0.0 else 0.0) * smoothstep(0.0, 0.1, y))
