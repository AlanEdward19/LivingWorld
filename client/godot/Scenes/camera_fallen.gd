extends RefCounted
## #1443: a 1ª pessoa de quem está caído (`loose_body.gd`). O olho desce até junto da cabeça por uma mola e para acima do chão; o horizonte só pende um
## pouco; a vista nunca gira sozinha: o mouse olha em volta, num limite, e de pé fica para onde se olhava. Só desenho.

const Grid := preload("res://Scenes/grid.gd")
const Body := preload("res://Scenes/loose/loose_body.gd")

const OMEGA := 7.0 ## rad/s: a descida e a subida do olho
const ROLL_OMEGA := 5.0
const PITCH_OMEGA := 4.0 ## por segundo: quem caiu olhando para o chão levanta o olhar até o limite
const ROLL_MOST := deg_to_rad(7.0)
const OVER_HEAD_M := 0.27 ## o olho fica por cima da própria cabeça: o peito não tapa a vista
const FLOOR_M := 0.3 ## e nunca mais perto do chão que isto
const ASIDE_M := 0.9 ## o quanto ele sai de cima do corpo
const YAW_MOST := deg_to_rad(100.0) ## o mouse olha em volta até aqui, para cada lado
const PITCH_LOW := deg_to_rad(-35.0)
const PITCH_HIGH := deg_to_rad(60.0)

var offset := Vector3.ZERO ## do olho de pé ao de agora (mundo)
var roll := 0.0
var down := false
var _v := Vector3.ZERO
var _v_roll := 0.0
var _yaw := 0.0
var _pitch := 0.0


## `standing` = o olho de quem está de pé onde o corpo está agora; `yaw` = para onde se olha.
func step(body, standing: Vector3, yaw: float, delta: float) -> void:
	if stands_in(body):
		return # fica como estava: o corpo saiu do desenho (ou morreu), não se levantou
	var loose = body.get("loose") if is_instance_valid(body) else null
	var fallen: bool = loose != null and loose.weight >= 1.0
	if fallen and not down:
		_yaw = yaw
	down = fallen
	var goal := Vector3.ZERO
	var lean := 0.0
	if fallen:
		var head: Vector3 = loose.pts[Body.HEAD] + Vector3.UP * Grid.units(OVER_HEAD_M)
		var aside := Vector3(head.x - standing.x, 0.0, head.z - standing.z).limit_length(Grid.units(ASIDE_M))
		goal = Vector3(aside.x, minf(maxf(head.y, lowest(loose, head)) - standing.y, 0.0), aside.z)
		lean = clampf(-loose.spine().dot(Basis(Vector3.UP, yaw).x), -1.0, 1.0) * ROLL_MOST
	if delta <= 0.0:
		if offset != Vector3.ZERO:
			return # o mesmo corpo, de volta ao desenho: segue pela mola de onde a vista está
		offset = goal
		roll = lean
		_v = Vector3.ZERO
		_v_roll = 0.0
		return
	if goal == Vector3.ZERO and offset.length_squared() < 0.0000001 and absf(roll) < 0.0001:
		offset = Vector3.ZERO
		roll = 0.0
		return
	for k in 3:
		var r := _spring(offset[k], _v[k], goal[k], OMEGA, delta)
		offset[k] = r.x
		_v[k] = r.y
	var turned := _spring(roll, _v_roll, lean, ROLL_OMEGA, delta)
	roll = turned.x
	_v_roll = turned.y


## O ponto de apoio da câmera no lugar de um corpo que já não se desenha: não é uma pessoa.
static func stands_in(body) -> bool:
	return is_instance_valid(body) and not ("loose" in body)


## A altura mínima do olho em `at`: a mola atrasada não o põe dentro do chão nem da ladeira.
static func lowest(loose, at: Vector3) -> float:
	return (loose.ground_of.call(at) if loose.ground_of.is_valid() else 0.0) + Grid.units(FLOOR_M)


## O rumo e a inclinação que o mouse pode dar a quem está no chão. Quem caiu olhando além do limite (`settle` o traz devagar) não é puxado de uma vez: o mouse
## só não o leva para mais longe.
func hold(yaw: float, pitch: float) -> Vector2:
	if not down:
		return Vector2(yaw, pitch)
	var was := _pitch
	_pitch = clampf(pitch, minf(PITCH_LOW, was), maxf(PITCH_HIGH, was))
	return Vector2(wrapf(_yaw + clampf(wrapf(yaw - _yaw, -PI, PI), -YAW_MOST, YAW_MOST), -PI, PI), _pitch)


## #1443: o limite da inclinação entra com a queda, devagar: a vista chega a ele antes de o mouse o pedir.
func settle(pitch: float, delta: float) -> float:
	if down:
		pitch = lerpf(pitch, clampf(pitch, PITCH_LOW, PITCH_HIGH), 1.0 - exp(-PITCH_OMEGA * delta))
	_pitch = pitch
	return pitch


func clear() -> void:
	offset = Vector3.ZERO
	roll = 0.0
	down = false
	_v = Vector3.ZERO
	_v_roll = 0.0


## A mola de `camera_rig.gd`: (posição, velocidade).
static func _spring(x: float, v: float, goal: float, omega: float, dt: float) -> Vector2:
	var d := x - goal
	var e := exp(-omega * dt)
	var t := (v + omega * d) * dt
	return Vector2(goal + (d + t) * e, (v - omega * t) * e)
