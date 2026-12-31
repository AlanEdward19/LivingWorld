extends Node3D
## #296: os carros das casas da cidade em foco (`store.cars`): parados na vaga ou na rua com quem dirige sentado ao volante. O motor manda a ida uma vez (rota e
## relógio) e aqui só se faz a conta da hora (`CarBook.at`). Cada carro é um nó com a malha de `VehicleModels.merged` (dois desenhos: a lataria e os vidros); os
## iguais repartem a malha. Por quadro só mexe em quem está numa ida.

const Grid := preload("res://Scenes/grid.gd")
const CarBook := preload("res://Store/car_book.gd")
const VehicleModels := preload("res://Scenes/render/vehicle_models.gd")

const AXLE_M := 1.3 ## do meio do carro a cada eixo (m)
const TURN := 8.0 ## por segundo: quanto o carro vira para o rumo da rota (a esquina não é um estalo)

const HANDS_M := 1.95 ## #1369: o fundo do carro sobre as mãos de quem o ergue (m)
const FALL_MPS2 := 9.8

var people := {} ## id -> figura (`NpcRenderer.nodes`): quem dirige senta no carro
var _drawn: Dictionary = {} ## casa -> nó
var _trips: Array = [] ## as casas com uma ida em curso
var _seated: Dictionary = {} ## casa -> figura sentada ao volante
var _held: Dictionary = {} ## #1369: casa -> quem o tem erguido
var _flung: Dictionary = {} ## #1369: casa -> {from, to, turn, t, air, up}: o voo do carro que saiu das mãos


## Os carros do motor mudaram (saiu, voltou, entrou na cena): refaz só o que mudou.
func rebuild(cars: Dictionary, now: float) -> void:
	for id in _drawn.keys():
		if not cars.has(id):
			_stand(id)
			_let_go(id)
			_flung.erase(id)
			_drawn[id].queue_free()
			_drawn.erase(id)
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
			node.scale = Vector3.ONE * Grid.units(1.0)
			node.set_meta("look", look)
		if car.trip.is_empty():
			_stand(id)
		else:
			_trips.append(id)
		if int(car.get("held_by", -1)) >= 0:
			if _held.get(id, -1) != int(car.held_by):
				_let_go(id)
			_held[id] = int(car.held_by)
			_flung.erase(id)
			continue
		var thrown := _held.has(id)
		var from := node.position
		_let_go(id)
		if _flung.has(id): # o voo dele acaba onde o motor disse
			continue
		_put(node, CarBook.at(car, now), 1.0 if (fresh or car.trip.is_empty()) and not thrown else 0.0)
		if thrown and from.distance_to(node.position) > Grid.units(0.5):
			_fling(id, node, from)


## Um quadro: anda quem está numa ida.
func step(cars: Dictionary, now: float, delta: float) -> void:
	for id in _trips:
		var car: Dictionary = cars.get(id, {})
		if car.is_empty() or not _drawn.has(id):
			continue
		var node: MeshInstance3D = _drawn[id]
		var spot := CarBook.at(car, now)
		_put(node, spot, clampf(delta * TURN, 0.0, 1.0) if spot.moving else 1.0)
		var who = people.get(car.trip.driver) if spot.moving else null
		if _seated.get(id) != who:
			_stand(id)
		if who != null and is_instance_valid(who):
			_seated[id] = who
			who.sit_in(node.position + node.basis * VehicleModels.DRIVER_SEAT_M, node.rotation.y + PI / 2.0, -node.rotation.z) # a figura olha para +z, o carro para +x


## Quem dirigia desceu (chegou, saiu do mapa): a figura volta a andar como todo mundo.
func _stand(id) -> void:
	var who = _seated.get(id)
	if who != null and is_instance_valid(who):
		who.leave_seat()
	_seated.erase(id)


func _put(node: MeshInstance3D, spot: Dictionary, turn: float) -> void:
	node.visible = not spot.away
	if spot.head != Vector2.ZERO and turn > 0.0:
		node.rotation.y = lerp_angle(node.rotation.y, atan2(-spot.head.y, spot.head.x), turn)
	node.position = Vector3(spot.at.x * Grid.CELL, 0.0, spot.at.y * Grid.CELL)
	if Grid.hilly(): # #308: as quatro rodas na encosta: a altura e a inclinação são as do chão sob os dois eixos
		var axle := Vector3(cos(node.rotation.y), 0.0, -sin(node.rotation.y)) * Grid.units(AXLE_M)
		var front := Grid.lift_at(node.position.x + axle.x, node.position.z + axle.z)
		var back := Grid.lift_at(node.position.x - axle.x, node.position.z - axle.z)
		node.position.y = (front + back) * 0.5
		node.rotation.z = atan2(front - back, axle.length() * 2.0)
	else:
		node.rotation.z = 0.0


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
