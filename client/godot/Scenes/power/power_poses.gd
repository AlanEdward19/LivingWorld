extends RefCounted
## #692: as poses de poder como alvos, não como ângulos: o quadril, o tronco, as duas mãos e os dois pés no referencial do boneco
## (unidades: 1,15 de altura, frente = +z). Funções puras do tempo; quem leva os membros até os alvos é `power_body.gd` (IK), e por isso
## a mistura entre poses nunca passa um pé pelo chão.

const Pose := preload("res://Scenes/body_pose.gd")

const NAMES: Array[String] = ["charge", "fire", "cast", "fly", "hover", "glide", "swing", "land", "dash", "weak"]
const AIRBORNE: Array[String] = ["fly", "hover", "glide", "swing"] ## sem pé no chão: as pernas seguem o tronco
const RATE := {"charge": 11.0, "fire": 26.0, "cast": 26.0, "fly": 9.0, "hover": 8.0, "glide": 8.0, "swing": 10.0, "land": 34.0, "dash": 14.0, "weak": 4.5, "climb": 20.0} ## 1/s: a pressa de chegar ao alvo
const LAND_S := 0.95 ## a aterrissagem inteira: bate, segura, levanta
const SOLE := Pose.ANKLE_H
const HIP_Y := Pose.CHILD_HIP_Y ## #592: os alvos abaixo são os do corpo de perna curta; `_on_legs` leva-os à perna de quem faz a pose


## `t` = s na pose; `k` = 0..1 (a carga, ou a velocidade); `turn` = quanto vira (rad/s). Devolve {hip, body (euler), head (euler), hands
## [2], feet [2], toes [2] (giro do pé), knees [2] (para onde o joelho aponta)}: mãos e pés já no referencial do boneco.
static func target(name: String, t: float, k: float, turn: float, hip_y: float = Pose.HIP_Y) -> Dictionary:
	return _on_legs(_target(name, t, k, turn), hip_y, name in AIRBORNE)


static func _target(name: String, t: float, k: float, turn: float) -> Dictionary:
	match name:
		"charge":
			return _charge(t, k)
		"fire":
			return _fire(t)
		"cast":
			return _cast(t)
		"fly":
			return _fly(t, k, turn)
		"glide":
			return _glide(t, turn)
		"swing":
			return _swing(t)
		"land":
			return _land(t)
		"dash":
			return _dash(t, turn)
		"weak":
			return _weak(t, k)
	return _hover(t)


## #592: a mesma pose na perna de quem tem o quadril em `hip_y`: os joelhos dobram o mesmo. No chão, quadril e pés crescem a partir da sola; no
## ar, o quadril sobe o que a perna cresceu e a cabeça fica à altura de antes. As mãos acompanham o tronco, mais curto; a que apoia no chão
## (`planted`, 0..1) fica nele.
static func _on_legs(out: Dictionary, hip_y: float, airborne: bool) -> Dictionary:
	if is_equal_approx(hip_y, HIP_Y):
		return out
	var longer := (hip_y - SOLE) / (HIP_Y - SOLE)
	var turned := Basis.from_euler(out.body)
	var from: Vector3 = out.hip
	var hip := Vector3(from.x, from.y + hip_y - HIP_Y if airborne else SOLE + (from.y - SOLE) * longer, from.z)
	for i in 2:
		out.feet[i] = hip + ((out.feet[i] as Vector3) - from) * longer
		var p: Vector3 = turned.inverse() * ((out.hands[i] as Vector3) - from)
		var hand := hip + turned * Vector3(p.x, Pose.fit_y(p.y + HIP_Y, hip_y) - hip_y, p.z)
		out.hands[i] = hand.lerp(out.hands[i], out.planted if i == 1 else 0.0)
	out.hip = hip
	return out


## Tronco que gira no quadril: um ponto do tronco (medido em pé) no referencial do boneco.
static func on_body(out: Dictionary, p: Vector3) -> Vector3:
	return out.hip + Basis.from_euler(out.body) * (p - Vector3(0, HIP_Y, 0))


## A mesma pose pelo outro lado (a mão que lança passa a ser a outra).
static func mirror(out: Dictionary) -> Dictionary:
	var flip := Vector3(-1, 1, 1)
	out.hip *= flip
	out.body *= Vector3(1, -1, -1)
	out.head *= Vector3(1, -1, -1)
	for key in ["hands", "feet", "knees"]:
		out[key] = [out[key][1] * flip, out[key][0] * flip]
	out.toes = [out.toes[1], out.toes[0]]
	return out


## A pose inteira virada para outro rumo (`yaw` em volta do pé): quem lança encara o alvo mesmo parado de lado para ele.
static func face(out: Dictionary, yaw: float) -> Dictionary:
	var to := Basis(Vector3.UP, yaw)
	out.hip = to * (out.hip as Vector3)
	out.body.y += yaw
	for key in ["hands", "feet", "knees"]:
		out[key] = [to * (out[key][0] as Vector3), to * (out[key][1] as Vector3)]
	out.yaw = yaw
	return out


static func _make(hip: Vector3, body: Vector3, head: Vector3) -> Dictionary:
	return {"hip": hip, "body": body, "head": head, "hands": [Vector3.ZERO, Vector3.ZERO], "feet": [Vector3.ZERO, Vector3.ZERO],
		"toes": [0.0, 0.0], "planted": 0.0, "knees": [Vector3(-0.15, 0, 1), Vector3(0.15, 0, 1)]}


static func _arms(out: Dictionary, left: Vector3, right: Vector3) -> void:
	out.hands = [on_body(out, left), on_body(out, right)]


static func _legs(out: Dictionary, left: Vector3, right: Vector3) -> void: # no ar: do quadril, junto com o tronco
	var hip := Vector3(0, HIP_Y, 0)
	out.feet = [on_body(out, hip + left), on_body(out, hip + right)]


## Carregar: base larga e funda, punhos cerrados à altura da cintura, longe do corpo; começa encolhido sobre a carga e termina de peito aberto e
## queixo erguido, com os braços para trás. O corpo arfa com o esforço (afunda e puxa) e tudo treme mais quanto mais carga.
static func _charge(t: float, k: float) -> Dictionary:
	var shake := 0.005 + 0.010 * k
	var heave := sin(t * 6.5) * (0.4 + 0.6 * k) # o esforço: afunda, os cotovelos abrem e os punhos puxam
	var rattle := Vector3(sin(t * 61.0), sin(t * 73.0 + 1.0), 0) * shake
	var out := _make(Vector3(0, lerpf(0.215, 0.235, k) - 0.014 * heave, -0.02) + rattle * 0.5, Vector3(lerpf(0.50, -0.20, k) + 0.09 * heave, 0, sin(t * 47.0) * shake), Vector3(lerpf(0.10, -0.38, k) - 0.10 * heave, 0, 0))
	var fist := Vector3(lerpf(0.23, 0.38, k) + 0.018 * heave, lerpf(0.60, 0.56, k) - 0.022 * heave, lerpf(0.25, -0.02, k))
	_arms(out, Vector3(-fist.x, fist.y, fist.z) + rattle, fist - rattle)
	out.feet = [Vector3(-0.245, SOLE, 0.03), Vector3(0.245, SOLE, -0.02)]
	out.knees = [Vector3(-0.75, 0, 1), Vector3(0.75, 0, 1)]
	return out


## Disparar com as duas mãos: recolhe junto do quadril, gira e empurra; depois segura o coice. O tronco fica firme e em pé: a base é que é larga.
static func _fire(t: float) -> Dictionary:
	var push := smoothstep(0.10, 0.20, t)
	var kick := exp(-maxf(t - 0.20, 0.0) * 9.0) * push
	var hum := sin(t * 58.0) * 0.004 * push
	var out := _make(Vector3(0, 0.315, lerpf(-0.03, 0.02, push) - 0.02 * kick), Vector3(lerpf(0.02, 0.09, push) - 0.07 * kick, lerpf(0.75, 0.30, push), 0), Vector3(-0.12, lerpf(-0.7, -0.30, push), 0)) # aberto para o lado que lança: de costas, as mãos aparecem
	_arms(out, Vector3(0.10, 0.50, 0.17).lerp(Vector3(-0.045, 0.80, 0.33 - 0.04 * kick + hum), push), Vector3(0.23, 0.50, 0.10).lerp(Vector3(0.045, 0.77, 0.33 - 0.04 * kick - hum), push))
	out.feet = [Vector3(-0.10, SOLE, 0.13), Vector3(0.12, SOLE, -0.14)]
	out.knees = [Vector3(-0.2, 0, 1), Vector3(0.45, 0, 1)]
	return out


## Arremessar com uma mão: o braço vem de trás e aponta; o outro equilibra.
static func _cast(t: float) -> Dictionary:
	var push := smoothstep(0.08, 0.18, t)
	var kick := exp(-maxf(t - 0.18, 0.0) * 8.0) * push
	var out := _make(Vector3(0, 0.326, lerpf(-0.02, 0.02, push)), Vector3(0.03 * push, lerpf(0.6, -0.08, push), 0), Vector3(-0.03, lerpf(-0.5, 0.06, push), 0)) # o ombro da mão que lança recua e volta: o braço sai reto dele, sem cruzar o peito
	_arms(out, Vector3(-0.25, 0.72, 0.16).lerp(Vector3(-0.33, 0.58, -0.10), push), Vector3(0.36, 0.86, -0.14).lerp(Vector3(0.17, 0.84 + 0.02 * kick, 0.34 - 0.05 * kick), push))
	out.feet = [Vector3(-0.09, SOLE, 0.10), Vector3(0.11, SOLE, -0.12)]
	out.knees = [Vector3(-0.2, 0, 1), Vector3(0.4, 0, 1)]
	return out


## Voar: deitado para a frente, um punho adiante; na curva o corpo inclina para dentro.
static func _fly(t: float, k: float, turn: float) -> Dictionary:
	var wave := sin(t * 2.3)
	var out := _make(Vector3(0, 0.46 + 0.012 * wave, -0.10), Vector3(lerpf(0.95, 1.42, k), 0, clampf(-turn * 0.35, -0.7, 0.7)), Vector3(lerpf(-0.65, -0.95, k), 0, 0))
	_arms(out, Vector3(-0.235, 0.53, -0.03 + 0.01 * wave), Vector3(0.13, 1.115, 0.05))
	_legs(out, Vector3(-0.055, -0.332, -0.02 - 0.012 * wave), Vector3(0.065, -0.300, -0.075 + 0.012 * wave))
	out.toes = [0.75, 0.9]
	return out


## Pairar: em pé no ar, uma perna recolhida, o corpo sobe e desce devagar.
static func _hover(t: float) -> Dictionary:
	var wave := sin(t * 1.7)
	var out := _make(Vector3(0, 0.47 + 0.022 * wave, 0), Vector3(-0.03 + 0.02 * wave, 0, 0.015 * sin(t * 0.9)), Vector3(0.05, 0, 0))
	_arms(out, Vector3(-0.35, 0.575 + 0.012 * wave, 0.07), Vector3(0.35, 0.575 + 0.012 * wave, 0.07))
	_legs(out, Vector3(-0.07, -0.328, -0.03), Vector3(0.09, -0.245, -0.10 - 0.01 * wave))
	out.toes = [0.7, 0.95]
	return out


## Planar: braços abertos, o corpo quase deitado, descendo.
static func _glide(t: float, turn: float) -> Dictionary:
	var wave := sin(t * 1.9)
	var out := _make(Vector3(0, 0.46, -0.08), Vector3(1.12, 0, clampf(-turn * 0.5, -0.8, 0.8) + 0.05 * wave), Vector3(-0.72, 0, 0))
	_arms(out, Vector3(-0.505, 0.90 + 0.012 * wave, -0.05), Vector3(0.505, 0.90 - 0.012 * wave, -0.05))
	_legs(out, Vector3(-0.075, -0.325, -0.05), Vector3(0.075, -0.325, -0.05))
	out.toes = [0.8, 0.8]
	return out


## Balançar: pendurado por uma mão; o corpo vai e vem e as pernas chicoteiam atrasadas.
static func _swing(t: float) -> Dictionary:
	var a := sin(t * 2.6)
	var late := sin(t * 2.6 - 0.7)
	var out := _make(Vector3(0, 0.52, 0), Vector3(-0.55 * a, 0, 0.14), Vector3(0.30 * a - 0.12, 0, -0.1))
	_arms(out, Vector3(-0.36, 0.72 + 0.04 * late, 0.14), Vector3(0.11, 1.115, 0.07))
	_legs(out, Vector3(-0.07, -0.27, 0.16 * late + 0.06), Vector3(0.09, -0.225, 0.20 * late - 0.02))
	out.toes = [0.5, 0.6]
	return out


## Aterrissar: um joelho dobra fundo, o punho bate no chão, o outro braço vai atrás; segura e levanta.
static func _land(t: float) -> Dictionary:
	var up := smoothstep(0.42, LAND_S, t)
	var hit := exp(-t * 13.0)
	var out := _make(Vector3(0, lerpf(0.215 - 0.008 * hit, 0.345, up), lerpf(-0.045, 0.0, up)), Vector3(lerpf(0.86, 0.02, up), lerpf(0.22, 0.0, up), 0), Vector3(lerpf(-0.42, 0.0, up) + 0.25 * hit, 0, 0))
	_arms(out, Vector3(-0.40, 0.78, -0.17).lerp(Vector3(-0.25, 0.53, 0.02), up), Vector3(0.25, 0.53, 0.02))
	out.hands[1] = Vector3(0.17, 0.052, 0.27).lerp(out.hands[1], up)
	out.planted = 1.0 - up
	out.feet = [Vector3(-0.13, SOLE, 0.13).lerp(Vector3(-0.09, SOLE, 0.02), up), Vector3(0.13, SOLE + 0.045 * (1.0 - up), -0.21).lerp(Vector3(0.09, SOLE, 0.0), up)]
	out.toes = [0.0, 0.75 * (1.0 - up)]
	out.knees = [Vector3(-0.35, 0.25, 1), Vector3(0.75, 0.45, 1)]
	return out


## #1369: sem força: os joelhos cedem, o tronco cai para a frente, uma mão aperta o peito e a outra procura apoio no joelho. Respira curto, com tranco de dor.
static func _weak(t: float, k: float) -> Dictionary:
	var breath := sin(t * 3.6)
	var pang := exp(-fmod(t, 1.9) * 5.0) * k
	var sway := sin(t * 0.9) * 0.035
	var out := _make(Vector3(sway, lerpf(0.33, 0.235, k) - 0.02 * pang, -0.05), Vector3(lerpf(0.28, 0.72, k) + 0.04 * breath + 0.10 * pang, 0.10, sway * 1.5), Vector3(lerpf(0.15, 0.42, k) - 0.18 * pang, -0.12, sway * 2.0))
	_arms(out, Vector3(-0.05, 0.70, 0.17), Vector3(0.20, 0.50, 0.16))
	out.hands[1] = Vector3(0.17, lerpf(0.34, 0.26, k), 0.17)
	out.planted = 1.0
	out.feet = [Vector3(-0.15, SOLE, 0.05), Vector3(0.16, SOLE, -0.03)]
	out.knees = [Vector3(-0.3, 0, 1), Vector3(0.5, 0, 1)]
	return out


## Correr em alta velocidade, no corpo sem juntas (de longe; de perto é a passada de `npc_rig.gd`): muito inclinado, braços largados para trás, passada larga e rápida.
static func _dash(t: float, turn: float) -> Dictionary:
	var u := t * 4.6
	var bob := absf(sin(u * TAU))
	var out := _make(Vector3(0, 0.300 + 0.022 * bob, 0.02), Vector3(0.70, 0.10 * sin(u * TAU), clampf(-turn * 0.3, -0.45, 0.45)), Vector3(-0.52, 0, 0))
	_arms(out, Vector3(-0.29, 0.60, -0.17 + 0.02 * sin(u * TAU)), Vector3(0.29, 0.60, -0.17 - 0.02 * sin(u * TAU)))
	for i in 2:
		var path := Pose.foot_path(fposmod(u + 0.5 * i, 1.0), 0.44, 0.15, 0.34)
		out.feet[i] = Vector3((-1 if i == 0 else 1) * 0.07, SOLE + path.y, path.x)
		out.toes[i] = 0.9 * clampf(path.y / 0.15, 0.0, 1.0) * (1.0 if path.x < 0.0 else -0.2)
	return out
