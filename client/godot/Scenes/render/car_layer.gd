extends Node3D
## #296: os carros das casas da cidade em foco (`store.cars`): parados na vaga ou na rua com quem dirige sentado ao volante. O motor manda a ida uma vez (rota e
## relógio) e aqui só se faz a conta da hora (`CarBook.at`). Cada carro é um nó com a malha de `VehicleModels.merged` (dois desenhos: a lataria e os vidros); os
## iguais repartem a malha. Por quadro só mexe em quem está numa ida.

const Grid := preload("res://Scenes/grid.gd")
const CarBook := preload("res://Store/car_book.gd")
const VehicleModels := preload("res://Scenes/render/vehicle_models.gd")
const VehicleRider := preload("res://Scenes/render/vehicle_rider.gd")
const PowerSynth := preload("res://Scenes/power/power_synth.gd")

const LOOK_M := 2.5 ## #1418: até onde, da frente do carro, quem dirige olha se há gente (m)
const ROOM_M := 0.35 ## ... e a folga para cada lado (m)
const BEHIND_M := 1.7 ## da ponta do carro até a célula de onde ele veio
const WAIT_S := 20.0 ## segundos de mundo que o carro espera no máximo por quem não sai do lugar
const CATCH := 0.3 ## quanto anda a mais que o motor para recuperar a espera
const LAST_WAIT_S := 3.0 ## #1418: ... e quando o motor já o tem na vaga: espera pouco e recupera logo, com quem dirige ainda ao volante
const LAST_CATCH := 0.8
const PASSING_WAIT_S := 6.0 ## #257: o de passagem tem outro logo atrás: espera pouco por quem atravessa
const CRASH := {"wave": "noise", "baseHz": 190.0, "noise": 0.9} ## #1433: a lataria que bate: o golpe, o ruído e os cacos
const CRASH_NEAR_M := 14.0
const CRASH_FAR_M := 160.0
const LOOSE_S := 2.2 ## quanto dura a peça que solta, em segundos de quem joga

const HANDS_M := 1.95 ## #1369: o fundo do carro sobre as mãos de quem o ergue (m)
const FALL_MPS2 := 9.8

var people := {} ## id -> figura (`NpcRenderer.nodes`): quem dirige senta no carro
var indoors: Callable ## (Vector3) -> bool: o ponto fica dentro de um prédio (quem está em casa não para o carro na rua)
var _drawn: Dictionary = {} ## casa -> nó
var _trips: Array = [] ## as casas com uma ida em curso
var _seated: Dictionary = {} ## casa -> figura sentada ao volante
var _held: Dictionary = {} ## #1369: casa -> quem o tem erguido
var _flung: Dictionary = {} ## #1369: casa -> {from, to, turn, t, air, up}: o voo do carro que saiu das mãos
var _late: Dictionary = {} ## #1418: casa -> horas de mundo que o carro está atrás do motor, por ter freado para alguém passar
var _ending: Dictionary = {} ## casa -> o carro ainda na ida que o motor já deu por acabada, até chegar à vaga
var _last_now := INF
static var _crash_sound: AudioStreamWAV
var _shown: Dictionary = {} ## casa -> o carro como a ida em curso o desenha


## Os carros do motor mudaram (saiu, voltou, entrou na cena): refaz só o que mudou.
func rebuild(cars: Dictionary, now: float) -> void:
	for id in _drawn.keys():
		if not cars.has(id):
			_stand(id)
			_let_go(id)
			_flung.erase(id)
			_drawn[id].queue_free()
			_drawn.erase(id)
			_late.erase(id)
			_ending.erase(id)
	var before := _shown
	_shown = {}
	_trips.clear()
	for id in cars:
		var car: Dictionary = cars[id]
		var look := JSON.stringify(car.look)
		var node: MeshInstance3D = _drawn.get(id)
		var fresh := node == null
		if fresh:
			node = MeshInstance3D.new()
			node.name = "Car%d" % int(id)
			add_child(node)
			_drawn[id] = node
		if fresh or node.get_meta("look", "") != look:
			node.mesh = VehicleModels.merged(car.look)
			VehicleModels.VehicleShape.dress(node, car.look.color, car.look.get("wear", 0) * 0.01, car.look.get("dent", 0) * 0.01)
			if not fresh and int(car.look.get("dent", 0)) > int(node.get_meta("dent", 0)):
				_crash(node)
			node.set_meta("dent", int(car.look.get("dent", 0)))
			node.set_meta("ride", VehicleRider.ride_of(VehicleModels.model_of(car.look)))
			node.scale = Vector3.ONE * Grid.units(1.0)
			node.set_meta("look", look)
			var size := VehicleModels.size_m(car.look)
			node.set_meta("half", Vector2(Grid.units(size.x), Grid.units(size.z)) * 0.5)
		if int(car.get("held_by", -1)) >= 0:
			if _held.get(id, -1) != int(car.held_by):
				_let_go(id)
			_held[id] = int(car.held_by)
			_flung.erase(id)
			_late.erase(id)
			_ending.erase(id)
			_stand(id)
			continue
		var held: Dictionary = _ending.get(id, before.get(id, {}))
		if car.trip.is_empty() and not fresh and _late.get(id, 0.0) > 0.0 and not held.is_empty() and CarBook.at(held, now - _late[id]).moving:
			_ending[id] = held # freou no caminho: chega à vaga andando, e não num salto
			_shown[id] = held
			_trips.append(id)
			continue
		_ending.erase(id)
		if car.trip.is_empty():
			_late.erase(id)
			_stand(id)
		else:
			_shown[id] = car
			_trips.append(id)
		var thrown := _held.has(id)
		var from := node.position
		_let_go(id)
		if _flung.has(id): # o voo dele acaba onde o motor disse
			continue
		_put(node, CarBook.at(car, now - _late.get(id, 0.0)))
		if thrown and from.distance_to(node.position) > Grid.units(0.5):
			_fling(id, node, from)


## Um quadro: anda quem está numa ida.
func step(cars: Dictionary, now: float, delta: float) -> void:
	var passed := maxf(now - _last_now, 0.0) if _last_now != INF else 0.0 # horas de mundo desde o último quadro
	_last_now = now
	for id in _trips:
		var car: Dictionary = _ending.get(id, cars.get(id, {}))
		if car.is_empty() or not _drawn.has(id):
			continue
		var node: MeshInstance3D = _drawn[id]
		var late: float = _late.get(id, 0.0)
		if passed > 0.0 and passed * 3600.0 < 1.0 and (_seated.has(id) or car.get("passing", false)) and late * 3600.0 < (PASSING_WAIT_S if car.get("passing", false) else LAST_WAIT_S if _ending.has(id) else WAIT_S) and (_someone_ahead(node, car.trip.driver) or car.get("passing", false) and _car_ahead(node)): # acelerado demais para se ver, segue o relógio
			late += passed
		elif late > 0.0:
			late = maxf(late - passed * (LAST_CATCH if _ending.has(id) else CATCH), 0.0)
		_late[id] = late
		var spot := CarBook.at(car, now - late)
		if _ending.has(id) and not spot.moving: # chegou à vaga
			_ending.erase(id)
			_late.erase(id)
			car = cars.get(id, car)
			spot = CarBook.at(car, now)
		_put(node, spot)
		var who = people.get(car.trip.driver) if spot.moving else null
		if who == null and not spot.away and int(car.trip.get("driver", -1)) >= 0 and _under(node, _seated.get(id)):
			continue # #1418: parou, e o motor ainda não disse onde ele desceu: de pé agora, atravessaria a lataria até a porta
		if _seated.get(id) != who:
			_stand(id)
		if who != null and is_instance_valid(who):
			_seated[id] = who
			var ride: Dictionary = node.get_meta("ride", {})
			if not ride.is_empty(): # #1426: no banco do modelo dele
				ride.roll = node.get_meta("roll", 0.0)
				who.sit_in(VehicleRider.spot(node, ride), node.rotation.y + PI / 2.0, -node.rotation.z, ride)
				continue
			who.sit_in(node.position + node.basis * VehicleModels.DRIVER_SEAT_M, node.rotation.y + PI / 2.0, -node.rotation.z) # a figura olha para +z, o carro para +x


## #1433: bateu agora, à vista: o som ali e um pedaço da lataria que salta e cai.
func _crash(node: MeshInstance3D) -> void:
	if not is_inside_tree():
		return
	if _crash_sound == null:
		_crash_sound = PowerSynth.stream(CRASH, "impact")
	var voice := AudioStreamPlayer3D.new()
	voice.bus = "SFX" if AudioServer.get_bus_index("SFX") >= 0 else "Master"
	voice.unit_size = Grid.units(CRASH_NEAR_M)
	voice.max_distance = Grid.units(CRASH_FAR_M)
	voice.stream = _crash_sound
	voice.finished.connect(voice.queue_free)
	add_child(voice)
	voice.position = node.position
	voice.play()
	var piece := MeshInstance3D.new()
	var plate := BoxMesh.new()
	plate.size = Vector3(0.12, 0.1, 0.7) * Grid.units(1.0)
	var skin := StandardMaterial3D.new()
	skin.albedo_color = Color(0.2, 0.2, 0.21)
	plate.material = skin
	piece.mesh = plate
	add_child(piece)
	var ahead := Vector3(cos(node.rotation.y), 0.0, -sin(node.rotation.y))
	var from := node.position + ahead * _half(node).x + Vector3.UP * Grid.units(0.5)
	var to := from + ahead * Grid.units(1.4) + ahead.cross(Vector3.UP) * Grid.units(0.9)
	to.y = node.position.y + Grid.units(0.06)
	piece.position = from
	piece.rotation.y = node.rotation.y
	var fall := create_tween()
	fall.tween_method(func(t: float) -> void:
		piece.position = from.lerp(to, t) + Vector3.UP * Grid.units(1.1) * t * (1.0 - t) * 2.0
		piece.rotation.x = t * TAU, 0.0, 1.0, 0.7)
	fall.tween_interval(LOOSE_S)
	fall.tween_callback(piece.queue_free)


## #1426: metade do comprimento e da largura deste modelo, em unidades do mundo.
func _half(node: MeshInstance3D) -> Vector2:
	return node.get_meta("half")


## A célula desta figura (a última que o motor mandou) ainda fica debaixo do carro, ou logo atrás dele, por onde ele chegou?
func _under(node: MeshInstance3D, who) -> bool:
	if who == null or not is_instance_valid(who):
		return false
	var to: Vector3 = Grid.to_world(who.cell) - node.position
	var ahead := Vector3(cos(node.rotation.y), 0.0, -sin(node.rotation.y))
	return absf(to.x * ahead.x + to.z * ahead.z) < _half(node).x + Grid.units(BEHIND_M) and absf(to.x * ahead.z - to.z * ahead.x) < maxf(_half(node).y, Grid.units(0.9)) # numa moto, quem monta vem da célula ao lado


## #1418: há gente a pé na frente deste carro? Só a olha quem está num carro andando.
func _someone_ahead(node: MeshInstance3D, driver: int) -> bool:
	var ahead := Vector3(cos(node.rotation.y), 0.0, -sin(node.rotation.y))
	var look := _half(node).x + Grid.units(LOOK_M)
	var half := _half(node).y + Grid.units(ROOM_M)
	for who in people:
		var figure = people[who]
		if who == driver or not is_instance_valid(figure) or not figure.visible or figure.seated:
			continue
		var to: Vector3 = figure.position - node.position
		var forward := to.x * ahead.x + to.z * ahead.z
		if forward > 0.0 and forward < look and absf(to.x * ahead.z - to.z * ahead.x) < half and absf(to.y) < Grid.units(2.0):
			if not indoors.is_valid() or not indoors.call(figure.position):
				return true
	return false


## #257: um carro parado ou mais lento na mesma mão, logo adiante: o de trás não entra por dentro dele.
func _car_ahead(node: MeshInstance3D) -> bool:
	var ahead := Vector3(cos(node.rotation.y), 0.0, -sin(node.rotation.y))
	for id in _trips:
		var other: MeshInstance3D = _drawn.get(id)
		if other == null or other == node or not other.visible or absf(angle_difference(other.rotation.y, node.rotation.y)) > 0.6:
			continue
		var to := other.position - node.position
		var forward := to.x * ahead.x + to.z * ahead.z
		if forward > 0.0 and forward < _half(node).x + _half(other).x + Grid.units(LOOK_M) and absf(to.x * ahead.z - to.z * ahead.x) < _half(node).y + _half(other).y:
			return true
	return false


## Quem dirigia desceu (chegou, saiu do mapa): a figura volta a andar como todo mundo.
func _stand(id) -> void:
	var who = _seated.get(id)
	if who != null and is_instance_valid(who):
		who.leave_seat()
	_seated.erase(id)


func _put(node: MeshInstance3D, spot: Dictionary) -> void:
	node.visible = not spot.away
	var from := node.position
	if spot.head != Vector2.ZERO:
		var heading := atan2(-spot.head.y, spot.head.x)
		if not spot.moving and cos(heading - node.rotation.y) < 0.0: # #1418: a vaga só diz o eixo: o carro fica virado para o lado em que chegou
			heading += PI
		node.rotation.y = heading # #1432: o rumo já vem da linha, sem atraso: a lataria fica onde o motor a mediu
	node.position = Vector3(spot.at.x * Grid.CELL, 0.0, spot.at.y * Grid.CELL)
	if Grid.hilly(): # #308: as quatro rodas na encosta: a altura e a inclinação são as do chão sob os dois eixos
		var axle := Vector3(cos(node.rotation.y), 0.0, -sin(node.rotation.y)) * _half(node).x * 0.62
		var front := Grid.lift_at(node.position.x + axle.x, node.position.z + axle.z)
		var back := Grid.lift_at(node.position.x - axle.x, node.position.z - axle.z)
		node.position.y = (front + back) * 0.5
		node.rotation.z = atan2(front - back, axle.length() * 2.0)
	else:
		node.rotation.z = 0.0
	var moved := Vector2(node.position.x - from.x, node.position.z - from.z).length() / Grid.units(1.0)
	if moved > 0.0001 and moved < 20.0: # #1426: as rodas giram com o que ele andou
		var rolled: float = node.get_meta("roll", 0.0) + moved
		node.set_meta("roll", rolled)
		VehicleModels.VehicleShape.roll(node, rolled)


## #1369: quem ergue um carro anda com ele sobre a cabeça, e o que saiu das mãos voa até onde o motor o pôs. Depois das pessoas: o carro está no corpo de agora.
func carry(delta: float) -> void:
	for id in _held:
		var who = people.get(_held[id])
		if who == null or not is_instance_valid(who) or not _drawn.has(id):
			continue
		var node: MeshInstance3D = _drawn[id]
		who.raising = true
		node.visible = who.visible
		node.position = who.position + Vector3(0, Grid.units(HANDS_M), 0)
		node.rotation = Vector3(0, who.rotation.y, 0) # atravessado: o comprimento dele nos dois braços
	for id in _flung.keys():
		var fly: Dictionary = _flung[id]
		var node: MeshInstance3D = _drawn[id]
		fly.t = minf(fly.t + delta, fly.air)
		var k: float = fly.t / fly.air
		node.position = (fly.from as Vector3).lerp(fly.to, k) + Vector3(0, Grid.units(fly.up * fly.t - 0.5 * FALL_MPS2 * fly.t * fly.t) - k * Grid.units(fly.up * fly.air - 0.5 * FALL_MPS2 * fly.air * fly.air), 0)
		node.rotation.x = TAU * k if fly.up > 0.5 else 0.0 # uma volta no ar
		if k >= 1.0:
			node.rotation.x = 0.0
			_flung.erase(id)


func _fling(id, node: MeshInstance3D, from: Vector3) -> void:
	var to := node.position
	var flat := Vector2(to.x - from.x, to.z - from.z).length() / Grid.units(1.0)
	var up := clampf(flat * 0.6, 0.0, 6.0) # posto no chão ao lado não sobe; arremessado, faz o arco
	var fall := maxf(0.0, (from.y - to.y) / Grid.units(1.0))
	_flung[id] = {"from": from, "to": to, "t": 0.0, "up": up, "air": maxf(0.15, (up + sqrt(up * up + 2.0 * FALL_MPS2 * fall)) / FALL_MPS2)}
	node.position = from


func _let_go(id) -> void:
	var who = people.get(_held.get(id, -1))
	if who != null and is_instance_valid(who):
		who.raising = false
	_held.erase(id)
