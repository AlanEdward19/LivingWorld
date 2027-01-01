extends RefCounted
## #1426: a pessoa no veículo: o corpo no banco, as mãos no volante ou no guidão e os pés no assoalho ou nos pedais, nos lugares que o dado do modelo dá (`usePoints`: `drive`, `hands`, `feet`).
## A figura fica no chão, debaixo do banco (`spot`); é a pose que a ergue até ele. `feet` do ciclista gira com a distância rodada, como a pedivela da malha (`motion` spin).

const Grid := preload("res://Scenes/grid.gd")
const Pose := preload("res://Scenes/body_pose.gd")

const LEAN := {"steer": 0.02, "straddle": 0.27, "pedal": 0.42} ## quanto o tronco vai à frente (rad)
const KNEES := {"straddle": 0.42, "pedal": 0.1} ## montado, quanto os joelhos abrem em volta do tanque e do quadro (rad)
const CUSHION_M := 0.08 ## montado, o quadril fica acima do assento: a coxa e o pano têm espessura
const HEEL_M := 0.09 ## o tornozelo fica atrás do pedal: quem pisa nele é a frente do pé
const PELVIS_LOW := 0.075 ## a pelve abaixo da junta do quadril (use_motion.gd)
const CRANK_M := 0.17
const PEDAL_RAD_PER_M := 1.15


## O que a figura precisa saber do lugar de quem dirige; vazio se o modelo não diz.
static func ride_of(model: Dictionary) -> Dictionary:
	var points := {}
	for point in model.get("usePoints", []) if model.get("usePoints") is Array else []:
		points[String(point.get("name", ""))] = point
	if not (points.has("drive") and points.has("hands") and points.has("feet")):
		return {}
	var seat := _v3(points.drive)
	var hands := _v3(points.hands)
	var feet := _v3(points.feet)
	var pose := String(points.drive.get("pose", "steer"))
	var centred: bool = pose == "steer" # as mãos no volante, à frente de quem dirige
	return {"pose": pose if LEAN.has(pose) else "steer", "at": Vector3(seat.x, 0.0, seat.z), "seat": seat.y, "roll": 0.0,
		"hands": Vector3(0.13 if centred else absf(hands.z), hands.y, hands.x - seat.x), "feet": Vector3(absf(feet.z), feet.y, feet.x - seat.x)}


static func _v3(point: Dictionary) -> Vector3:
	var raw: Array = point.get("offset", [0, 0, 0])
	return Vector3(float(raw[0]), float(raw[1]), float(raw[2]))


## Onde a figura fica: no chão do veículo, debaixo do banco.
static func spot(node: Node3D, ride: Dictionary) -> Vector3:
	return node.transform * (ride.at as Vector3)


static func apply(a, rig_on: bool, w: float, hand: Callable) -> void:
	var ride: Dictionary = a.ride
	var k: float = Grid.cell_meters * maxf(a.scale.y, 0.01)
	var lean: float = LEAN[ride.pose]
	var top: float = (ride.seat + (CUSHION_M if KNEES.has(ride.pose) else 0.0)) / k
	var hip := top + PELVIS_LOW
	a._body.position = Vector3(0, hip - a.hip_y, 0)
	a._body.rotation.x = lean
	var feet: Array[Vector2] = []
	var heel := HEEL_M if KNEES.has(ride.pose) else 0.0
	for i in 2:
		var foot := Vector2(ride.feet.y, ride.feet.z - heel)
		if ride.pose == "pedal": # o pé 0 no pedal da direita do veículo, o 1 no outro, meia volta depois
			var turn: float = -PEDAL_RAD_PER_M * ride.roll + PI * i
			foot += Vector2(sin(turn), cos(turn)) * CRANK_M
		feet.append(foot / k + Vector2(Pose.ANKLE_H, 0))
	if rig_on:
		a._rig.step_x = 0.0
		a._rig.side_x = 0.0
		a._rig.hip_z = 0.0
		a._rig.drape_floor = top
		a._rig.seat(feet[0].x, feet[0].y)
		if KNEES.has(ride.pose): # e os pés abertos até a pedaleira do modelo
			var knees: float = KNEES[ride.pose]
			var out: float = ride.feet.x / k - a._rig._leg_x - feet[0].y * sin(knees)
			a._rig.splay = Vector2(knees, clampf(atan2(out, hip - ride.feet.y / k), -0.3, 0.6))
		a._rig._foot_dy[1] += feet[1].x - feet[0].x
		a._rig._foot_dz[1] += feet[1].y - feet[0].y
	else:
		var pivot := Vector3(0, a.hip_y, 0)
		a._body.position += pivot - Basis(Vector3.RIGHT, lean) * pivot
		for i in a._legs.size():
			a._legs[i].position.y = hip
			a._legs[i].rotation.x = -atan2(feet[i].y, hip - feet[i].x)
	for i in 2:
		hand.call(a, i, Vector3((-1.0 if i == 0 else 1.0) * ride.hands.x, ride.hands.y, ride.hands.z) / k, rig_on, w)
	a._head.rotation.x = -lean * 0.8 # o olhar na rua
