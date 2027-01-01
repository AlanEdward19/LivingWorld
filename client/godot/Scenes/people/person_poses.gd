extends RefCounted
## #1188: poses de estúdio (paradas e a passada) sobre o PersonRig, para fotografar o corpo sem o jogo. No jogo a pose vem do NpcRig.

const Rig := preload("res://Scenes/people/person_rig.gd")


static func e(x: float, y := 0.0, z := 0.0) -> Basis:
	return Basis.from_euler(Vector3(x, y, z))


## De pé, à vontade: peso numa perna, braços soltos. `way` = para que lado o peso vai (−1..1).
static func stand(r: Rig, form: Dictionary, way := 0.6, breath := 0.0) -> void:
	r.reset()
	var stoop: float = form.stoop
	var hips: float = r.at.size() * 0.0 + r._off[Rig.THIGH_L].x
	r.hip = Vector3(0.028 * way, -0.012, 0)
	r.rot[Rig.PELVIS] = e(0.02, 0.05 * way, 0.055 * way)
	r.rot[Rig.WAIST] = e(stoop * 0.30, -0.03 * way, -0.060 * way)
	r.rot[Rig.CHEST] = e(stoop * 0.55 - 0.03 + 0.012 * breath, -0.06 * way, -0.035 * way)
	r.rot[Rig.NECK] = e(0.04 - stoop * 0.36, 0.0, 0.015 * way)
	r.rot[Rig.HEAD] = e(-0.04 - stoop * 0.36, 0.03 * way, 0.025 * way)
	arms_down(r, form, way)
	r.apply(false)
	feet(r, Vector3(hips * 1.12, r.ankle, 0.015 + 0.055 * maxf(-way, 0.0)), Vector3(-hips * 1.12, r.ankle, 0.015 + 0.055 * maxf(way, 0.0)), 0.16)
	crutch(r, form)


static func arms_down(r: Rig, form: Dictionary, way := 0.0) -> void:
	# quem é largo de quadril ou de barriga deixa o braço mais aberto
	var t: Dictionary = form.traits
	var open := 0.105 + 0.10 * float(t.get("belly", 0.0)) + 0.13 * float(t.get("hips", 0.0)) + 0.07 * float(t.get("muscle", 0.0)) + 0.06 * float(t.get("fatup", 0.0)) + 0.05 * float(t.get("frame", 0.0))
	open += 0.10 if String(form.top) == "dress" else 0.0 # a saia rodada: a mão desce por fora dela
	open = clampf(open + 0.04 * float(form.child) + 0.12 * float(form.baby), 0.09, 0.40)
	for i in [Rig.ARM_L, Rig.ARM_R]:
		var s := 1.0 if i == Rig.ARM_L else -1.0
		r.rot[i] = e(0.05 - 0.04 * way * s, -0.22 * s, open * s)
		r.rot[i + 1] = e(-0.24 - 0.05 * way * s, 0.0, -open * 0.35 * s)
		r.rot[i + 2] = e(0.0, 0.18 * s, -0.03 * s)
		grip(r, i + 2, 0.12)


## Quem anda de muleta apoia a axila e a mão nela; ela pisa no lugar do pé que falta.
static func crutch(r: Rig, form: Dictionary, forward := 0.10) -> void:
	for m in form.missing:
		if String(m.get("aid", "")) != "crutch":
			continue
		var s := 1.0 if String(m.side) == "L" else -1.0
		var root := Rig.ARM_L if s > 0.0 else Rig.ARM_R
		var top := armpit(r, s)
		var foot := Vector3(top.x + 0.10 * s, 0.0, forward)
		r.reach(root, top.lerp(foot, 0.33) + Vector3(0.018 * s, 0.05, -0.02), Vector3(0.75 * s, 0.0, -1.0))
		r.rot[root + 2] = r.turn[root + 1].inverse() * e(-0.35, 0.5 * s, 0)
		grip(r, root + 2, 0.85)


static func armpit(r: Rig, s: float) -> Vector3:
	return r.at[Rig.ARM_L if s > 0.0 else Rig.ARM_R] + r.turn[Rig.CHEST] * Vector3(0.004 * s, -0.128, 0.0) * r._scale[Rig.CHEST].y.length()


## Fecha os dedos: 0 = solta, 1 = punho em volta de um cabo.
static func grip(r: Rig, hand: int, k: float) -> void:
	var s := 1.0 if hand == Rig.HAND_L else -1.0
	if r.fist[0 if s > 0.0 else 1] == k:
		return
	r.fist[0 if s > 0.0 else 1] = k
	r.rot[hand + 1] = e(0, 0, -1.15 * k * s)
	r.rot[hand + 2] = e(0, 0, -1.25 * k * s)
	r.rot[hand + 3] = e(0.15 * k, 0.5 * k * s, -0.65 * k * s)


## Os pés no chão (metros), a ponta aberta `out`.
static func feet(r: Rig, l: Vector3, right: Vector3, out := 0.12, pitch_l := 0.0, pitch_r := 0.0) -> void:
	for side in 2:
		var root := Rig.THIGH_L if side == 0 else Rig.THIGH_R
		var s := 1.0 if side == 0 else -1.0
		r.reach(root, l if side == 0 else right, Vector3(0.22 * s, 0, 1))
		r.rot[root + 2] = r.turn[root + 1].inverse() * e(pitch_l if side == 0 else pitch_r, out * s, 0)


## A passada: `u` = fase (0..1), `run` = 0 andando .. 1 correndo.
static func walk(r: Rig, form: Dictionary, u: float, run := 0.0) -> void:
	r.reset()
	arms_down(r, form)
	var w := u * TAU
	var leg := r.thigh + r.shin
	var step := leg * lerpf(0.42, 0.62, run)
	var stoop: float = form.stoop
	r.hip = Vector3(0.016 * sin(w), -leg * lerpf(0.030, 0.075, run) + leg * 0.018 * cos(2.0 * w), 0)
	var tw := lerpf(0.13, 0.24, run) * cos(w)
	r.rot[Rig.PELVIS] = e(0.03 + 0.08 * run, tw, 0.035 * sin(w))
	r.rot[Rig.WAIST] = e(0.02 + stoop * 0.3 + 0.10 * run, -tw * 0.8, -0.03 * sin(w))
	r.rot[Rig.CHEST] = e(stoop * 0.5 + 0.06 * run, -tw * 1.1, 0.0)
	r.rot[Rig.NECK] = e(0.06 + stoop * 0.15 - 0.06 * run, tw * 0.4, 0)
	r.rot[Rig.HEAD] = e(-0.08 - stoop * 0.75 - 0.12 * run, tw * 0.5, 0)
	for i in [Rig.ARM_L, Rig.ARM_R]:
		var s := 1.0 if i == Rig.ARM_L else -1.0
		var sw := cos(w) * s # o braço vai com a perna do outro lado
		var amp := lerpf(0.36, 0.75, run)
		r.rot[i] = e(sw * amp + 0.05 + 0.15 * run, -0.15 * s, r.rot[i].get_euler().z)
		r.rot[i + 1] = e(-0.22 - 0.22 * maxf(-sw, 0.0) - 1.15 * run, 0, -0.05 * s)
		grip(r, i + 2, lerpf(0.14, 0.55, run))
	r.apply(false)
	var hips := r._off[Rig.THIGH_L].x
	var duty := lerpf(0.60, 0.38, run)
	var spots := []
	for side in 2:
		var s := 1.0 if side == 0 else -1.0
		var q := fposmod(u + (0.0 if side == 0 else 0.5) + 0.25, 1.0)
		var z := 0.0; var y := 0.0; var pitch := 0.0
		if q < duty:
			var k := q / duty
			z = lerpf(step * 0.5, -step * 0.5, k)
			pitch = -0.28 * smoothstep(0.18, 0.0, k) + 0.62 * smoothstep(0.62, 1.0, k)
			y = sin(maxf(pitch, 0.0)) * 0.115 * r.ankle / 0.084
		else:
			var k := (q - duty) / (1.0 - duty)
			z = lerpf(-step * 0.5, step * 0.5, smoothstep(0.0, 1.0, k))
			pitch = lerpf(0.62, -0.28, smoothstep(0.0, 0.75, k))
			y = leg * lerpf(0.09, 0.30, run) * sin(PI * minf(k * 1.12, 1.0)) + sin(maxf(pitch, 0.0)) * 0.075
		spots.append([Vector3(hips * 0.82 * s, r.ankle + y, z), pitch])
	feet(r, spots[0][0], spots[1][0], 0.07, spots[0][1], spots[1][1])


## O bebê que ainda não anda, sentado no chão: as pernas abertas à frente, as mãos entre elas.
static func baby_sit(r: Rig, form: Dictionary, breath := 0.0) -> void:
	r.reset()
	arms_down(r, form)
	r.hip = Vector3(0, 0.072 * r._scale[Rig.PELVIS].x.x - r.hip_y, 0)
	r.rot[Rig.PELVIS] = e(-0.06)
	r.rot[Rig.WAIST] = e(0.16 + 0.02 * breath)
	r.rot[Rig.CHEST] = e(0.12)
	r.rot[Rig.HEAD] = e(-0.16, 0.10, 0.05)
	r.apply(false)
	for side in 2:
		var s := 1.0 if side == 0 else -1.0
		var leg := Rig.THIGH_L if side == 0 else Rig.THIGH_R
		var long := r.thigh + r.shin
		r.reach(leg, Vector3(s * long * 0.52, r.ankle * 0.9, long * 0.66), Vector3(s, 0.9, 0.2))
		r.rot[leg + 2] = r.turn[leg + 1].inverse() * e(-0.75, 0.5 * s, 0)
		var arm := Rig.ARM_L if side == 0 else Rig.ARM_R
		r.reach(arm, Vector3(s * long * (0.20 if side == 0 else 0.34), r.hip_y + r.hip.y + 0.055 * (1.0 + side), long * 0.40), Vector3(s, -0.3, -0.6))
		grip(r, arm + 2, 0.35)


## Deitado de costas: os joelhos dobrados e abertos, os braços para cima ao lado da cabeça.
static func baby_lie(r: Rig, form: Dictionary, kick := 0.0) -> void:
	r.reset()
	r.hip = Vector3(0, 0.085 * r._scale[Rig.PELVIS].x.x - r.hip_y, 0)
	r.rot[Rig.PELVIS] = e(-PI / 2)
	r.rot[Rig.HEAD] = e(0.12, 0.30, 0)
	r.apply(false)
	var hip: Vector3 = r.at[Rig.PELVIS]
	for side in 2:
		var s := 1.0 if side == 0 else -1.0
		var leg := Rig.THIGH_L if side == 0 else Rig.THIGH_R
		var long := r.thigh + r.shin
		r.reach(leg, Vector3(s * long * 0.34, hip.y + long * (0.10 + 0.16 * maxf(kick * s, 0.0)), long * 0.62), Vector3(s * 0.8, 1, 0.1))
		r.rot[leg + 2] = r.turn[leg + 1].inverse() * e(-1.1, 0.4 * s, 0)
		var arm := Rig.ARM_L if side == 0 else Rig.ARM_R
		var sh: Vector3 = r.at[arm]
		r.reach(arm, sh + Vector3(s * r.upper * 0.95, 0.01, -r.fore * 0.75 if side == 0 else r.fore * 0.5), Vector3(s, 0.1, 0.4))
		grip(r, arm + 2, 0.55)


## Deitado de costas numa cama, dormindo: costas, pernas e braços no colchão (o chão da pessoa é o alto dele), a cabeça para -Z.
static func lie_flat(r: Rig, form: Dictionary, breath := 0.0) -> void:
	r.reset()
	var k := float(form.size.tall) / 1.755
	r.hip = Vector3(0, 0.108 * k - r.hip_y, 0)
	r.rot[Rig.PELVIS] = e(-PI / 2)
	r.rot[Rig.CHEST] = e(0.02 + 0.012 * breath)
	r.rot[Rig.HEAD] = e(0.10, 0.16, 0)
	r.apply(false)
	var hip: Vector3 = r.at[Rig.PELVIS]
	for side in 2:
		var s := 1.0 if side == 0 else -1.0
		var leg := Rig.THIGH_L if side == 0 else Rig.THIGH_R
		r.reach(leg, Vector3(s * 0.13 * k, 0.07 * k, hip.z + (r.thigh + r.shin) * 0.998), Vector3(s, 0.25, 0))
		r.rot[leg + 2] = r.turn[leg + 1].inverse() * e(-PI / 2 + 0.35, 0.25 * s, 0)
		var arm := Rig.ARM_L if side == 0 else Rig.ARM_R
		var long := (r.upper + r.fore) * 0.97
		r.reach(arm, Vector3(r.at[arm].x + s * long * 0.22, 0.08 * k, r.at[arm].z + long * 0.95), Vector3(s, 0.1, 0))
		r.rot[arm + 2] = e(-0.12, 0, 0)
		grip(r, arm + 2, 0.12)


## De gatinhas; `phase` anda com o passo.
static func crawl(r: Rig, form: Dictionary, phase := 0.0) -> void:
	r.reset()
	r.hip = Vector3(0, r.thigh * 0.92 + r.ankle * 0.5 - r.hip_y, -r.thigh * 0.4)
	r.rot[Rig.PELVIS] = e(1.28, 0, 0.05 * sin(phase))
	r.rot[Rig.WAIST] = e(-0.05)
	r.rot[Rig.CHEST] = e(0.0, 0.0, -0.06 * sin(phase))
	r.rot[Rig.NECK] = e(-0.35)
	r.rot[Rig.HEAD] = e(-0.60)
	r.apply(false)
	for side in 2:
		var s := 1.0 if side == 0 else -1.0
		var w := phase + (0.0 if side == 0 else PI)
		var leg := Rig.THIGH_L if side == 0 else Rig.THIGH_R
		var top: Vector3 = r.at[leg]
		r.reach(leg, Vector3(s * absf(top.x) * 1.25, r.ankle * 0.7, top.z - r.shin * 0.90 + 0.10 * r.thigh * sin(w)), Vector3(0.25 * s, -1, 0.9))
		r.rot[leg + 2] = r.turn[leg + 1].inverse() * e(1.35)
		var arm := Rig.ARM_L if side == 0 else Rig.ARM_R
		var sh: Vector3 = r.at[arm]
		var hand := Vector3(s * absf(sh.x) * 1.08, r.ankle * 0.45 + 0.05 * r.fore * maxf(cos(w), 0.0), sh.z + 0.20 * r.upper * sin(w + PI))
		r.reach(arm, hand, Vector3(s * 0.8, 0, -1))
		r.rot[arm + 2] = r.turn[arm + 1].inverse() * e(-1.35)
		grip(r, arm + 2, 0.1)


static func sit(r: Rig, form: Dictionary, seat := 0.46) -> void:
	r.reset()
	arms_down(r, form)
	var stoop: float = form.stoop
	r.hip = Vector3(0, seat + 0.085 * r._scale[Rig.PELVIS].x.x - r.hip_y, 0)
	r.rot[Rig.PELVIS] = e(-0.10)
	r.rot[Rig.WAIST] = e(0.10 + stoop * 0.3)
	r.rot[Rig.CHEST] = e(0.10 + stoop * 0.4)
	r.rot[Rig.HEAD] = e(-0.10 - stoop * 0.7, 0.12, 0.02)
	r.apply(false)
	var hips := r._off[Rig.THIGH_L].x
	var knee := r.thigh * 0.98
	feet(r, Vector3(hips * 1.35, r.ankle, knee * 0.98), Vector3(-hips * 1.25, r.ankle, knee * 0.86), 0.16)
	for side in 2: # as mãos no colo
		var s := 1.0 if side == 0 else -1.0
		var root := Rig.ARM_L if side == 0 else Rig.ARM_R
		r.reach(root, r.at[Rig.SHIN_L if side == 0 else Rig.SHIN_R] * Vector3(0.80, 1, 0.62) + Vector3(0, 0.120, 0) * r._scale[Rig.PELVIS].x.x, Vector3(s * 0.9, -0.6, -0.5))
		r.rot[root + 2] = r.turn[root + 1].inverse() * (e(0, 0.25 * -s, 0) * Basis(Vector3.RIGHT, -1.45) * Basis(Vector3.UP, -PI / 2 * s))
		grip(r, root + 2, 0.18)


## As duas mãos num ponto à frente (carregar, trabalhar). `width` separa as mãos.
static func hold(r: Rig, form: Dictionary, spot: Vector3, width: float, close := 0.35) -> void:
	r.apply(false)
	for side in 2:
		var s := 1.0 if side == 0 else -1.0
		var root := Rig.ARM_L if side == 0 else Rig.ARM_R
		r.reach(root, spot + Vector3(width * 0.5 * s, 0, 0), Vector3(s * 0.8, -0.8, -0.35))
		grip(r, root + 2, close)
