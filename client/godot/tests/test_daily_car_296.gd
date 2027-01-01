extends "res://tests/test_base.gd"
## #296: o carro de cada casa (`livingState.cars`, `carUpserts`/`carRemoved`): parado na vaga, na rua com quem dirige sentado ao volante, e fora do mapa.

const Grid := preload("res://Scenes/grid.gd")
const Sites := preload("res://tests/test_work_sites.gd")
const Validator := preload("res://Contract/shape_validator.gd")
const CarBook := preload("res://Store/car_book.gd")
const VehicleModels := preload("res://Scenes/render/vehicle_models.gd")
const FreightLayer := preload("res://Scenes/home_freight_layer.gd")

const HOUR := 3600000
const HOUSE := 4
const DRIVER := 7


static func car(trip := false, off := true) -> Dictionary:
	var body := {"id": HOUSE, "location": {"x": 6, "y": 2} if trip else {"x": 2, "y": 2}, "headX": 1, "headY": 0, "color": "5b7fa6", "sizeM": [4.2, 1.8, 1.5], "style": {"glass": "34495c"}, "trip": null}
	if trip: # sai às 10 h, uma célula a cada 6 min (exagerado: o teste anda de hora em hora), volta às 13 h
		body.trip = {"driver": DRIVER, "outMs": 10 * HOUR, "homeMs": 13 * HOUR, "cellMs": HOUR / 10, "off": off,
			"route": [{"x": 2, "y": 2}, {"x": 3, "y": 2}, {"x": 4, "y": 2}, {"x": 5, "y": 2}, {"x": 6, "y": 2}]}
	return body


func test_fixtures_follow_the_contract_shapes() -> void:
	eq(Validator.validate([car(), car(true)], Validator.load_shape("city-subscribe").payload.livingState["cars?"]), [], "carros do retrato")
	var shape: Dictionary = Validator.load_shape("visual-delta").payload
	eq(Validator.validate([car(true)], shape["carUpserts?"]), [], "carUpserts")
	eq(Validator.validate([HOUSE], shape["carRemoved?"]), [], "carRemoved")


func test_the_position_is_the_engines_clock_over_the_route() -> void:
	var trip := CarBook.parse(car(true))
	var at := func(hour: float) -> Dictionary: return CarBook.at(trip, hour)
	eq(at.call(10.0).at, Vector2(2.5, 2.5), "sai da vaga")
	check(at.call(10.15).at.is_equal_approx(Vector2(4.0, 2.5)), "célula e meia adiante")
	eq(at.call(10.15).head, Vector2(1, 0), "de frente na ida")
	eq(at.call(11.5).away, true, "fora do mapa")
	check(at.call(12.8).at.is_equal_approx(Vector2(4.5, 2.5)), "voltando")
	eq(at.call(12.8).head, Vector2(-1, 0), "virado para casa")
	eq(at.call(13.0).at, Vector2(2.5, 2.5), "de volta à vaga")
	eq(at.call(13.0).moving, false, "e parado")
	eq([at.call(9.9).moving, at.call(9.9).at], [false, Vector2(2.5, 2.5)], "antes da saída, quem dirige ainda vem a pé: parado na vaga")
	eq([at.call(13.1).moving, at.call(13.1).at], [false, Vector2(2.5, 2.5)], "e parado enquanto ela volta a pé ao posto")
	var parked := CarBook.at(CarBook.parse(car(true, false)), 11.5)
	eq([parked.away, parked.moving, parked.at], [false, false, Vector2(6.5, 2.5)], "destino no mapa: fica parado lá, vazio")


## #1433: as esperas da rota: a posição para no ponto e a perna dura mais, na ida e na volta.
func test_the_car_stops_where_the_engine_says_it_waits() -> void:
	var raw := car(true)
	raw.trip.waits = [{"at": 2, "ms": HOUR / 5}]
	raw.trip.waitsBack = [{"at": 1, "ms": HOUR / 5}]
	eq(Validator.validate([raw], Validator.load_shape("visual-delta").payload["carUpserts?"]), [], "no contrato")
	var trip := CarBook.parse(raw)
	var at := func(hour: float) -> Vector2: return CarBook.at(trip, hour).at
	check(at.call(10.1).is_equal_approx(Vector2(3.5, 2.5)), "antes da espera, como sempre")
	check(at.call(10.25).is_equal_approx(Vector2(4.5, 2.5)) and at.call(10.35).is_equal_approx(Vector2(4.5, 2.5)), "parado no ponto da espera")
	check(at.call(10.5).is_equal_approx(Vector2(5.5, 2.5)), "e segue depois dela")
	check(CarBook.at(trip, 10.55).moving and CarBook.at(trip, 10.65).away, "a ida dura mais o tempo da espera")
	check(at.call(12.8).is_equal_approx(Vector2(3.5, 2.5)) and at.call(12.6).is_equal_approx(Vector2(4.5, 2.5)), "a volta também")


func test_the_driver_sits_in_the_car_on_the_route_and_gets_out_when_it_leaves_the_map() -> void:
	var app = await Sites.city_app(tree)
	var layer = app.world_view.cars
	app.stream.delta_applied.emit(Sites.delta(9, {"carUpserts": [car()]}))
	eq(layer.get_child_count(), 1, "um nó por carro")
	var node := layer.get_child(0) as MeshInstance3D
	eq(node.mesh.get_surface_count(), 2, "dois desenhos: lataria e vidros")
	check(node.visible, "parado na vaga")
	var actor = app.world_view.npc_nodes[DRIVER]
	app.stream.delta_applied.emit(Sites.delta(10, {"carUpserts": [car(true)]}))
	layer.step(app.store.cars, 10.2, 0.1)
	check(actor.seated and actor.use_motion == "sit", "ao volante, sentado")
	check(Vector2(actor.position.x, actor.position.z).distance_to(Vector2(node.position.x, node.position.z)) < 0.6, "dentro do carro")
	actor.move_to(Vector2i(0, 0), 1.0)
	actor.advance_motion(0.5)
	check(Vector2(actor.position.x, actor.position.z).distance_to(Vector2(node.position.x, node.position.z)) < 0.6, "o passo da grade não o tira do banco")
	layer.step(app.store.cars, 11.5, 0.1)
	check(not node.visible and not actor.seated, "saiu do mapa: nem carro nem ninguém sentado no ar")
	layer.step(app.store.cars, 12.9, 0.1)
	check(node.visible and actor.seated, "volta dirigindo")
	app.stream.delta_applied.emit(Sites.delta(13, {"carUpserts": [car()]}))
	check(node.visible and not actor.seated and actor.use_motion == "", "chegou: desceu")
	app.stream.delta_applied.emit(Sites.delta(14, {"carRemoved": [HOUSE]}))
	await tree.process_frame
	eq(layer.get_child_count(), 0, "alguém o dirige na busca do móvel: quem desenha é o transporte")


func test_who_parks_gets_out_beside_the_car_and_not_through_it() -> void: # #1418: descia na célula de trás e atravessava a lataria até a porta
	var app = await Sites.city_app(tree)
	var layer = app.world_view.cars
	var trip := car(true)
	trip.trip.homeMs = 13 * HOUR
	app.stream.delta_applied.emit(Sites.delta(10, {"carUpserts": [trip]}))
	var node := layer.get_child(0) as MeshInstance3D
	var actor = app.world_view.npc_nodes[DRIVER]
	layer.step(app.store.cars, 12.9, 0.1)
	check(actor.seated, "volta dirigindo")
	actor.cell = Vector2i(3, 2) # a última célula que o motor mandou: a de trás do carro
	layer.step(app.store.cars, 13.0, 0.1)
	check(actor.seated, "parou, e ainda não se sabe onde ele desceu: segue no banco")
	actor.cell = Vector2i(2, 3) # ao lado do carro
	layer.step(app.store.cars, 13.01, 0.1)
	check(not actor.seated, "desceu")
	check(absf(actor.position.z - node.position.z) > Grid.units(0.9), "fora da lataria: %.2f" % absf(actor.position.z - node.position.z))
	app.queue_free()


func test_a_car_nobody_drives_stands_where_it_stopped_and_nobody_sits_in_it() -> void: # os ids começam em 0: a pessoa 0 não é "ninguém"
	var app = await Sites.city_app(tree)
	var layer = app.world_view.cars
	var actor = app.world_view.npc_nodes[DRIVER]
	layer.people = {0: actor, DRIVER: actor}
	var stray := car(true, false)
	stray.trip.driver = -1
	app.stream.delta_applied.emit(Sites.delta(10, {"carUpserts": [stray]}))
	var node := layer.get_child(0) as MeshInstance3D
	for hour in [10.2, 11.5, 12.8, 14.0]:
		layer.step(app.store.cars, hour, 0.1)
		check(node.visible and not actor.seated, "às %.1f h: à vista e vazio" % hour)
		eq(Vector2(node.position.x, node.position.z), Vector2(6.5, 2.5) * Grid.CELL, "às %.1f h: parado onde ficou" % hour)
	stray.trip.driver = 0
	app.stream.delta_applied.emit(Sites.delta(11, {"carUpserts": [stray]}))
	layer.step(app.store.cars, 10.2, 0.1)
	check(actor.seated, "a pessoa de id 0 dirige como qualquer uma")


## O ponto mais alto do que se vê da figura (m do chão), vértice a vértice: a caixa de uma cabeça inclinada mente.
static func _top_m(actor: Node3D) -> float:
	var top := -INF
	for m in actor.find_children("*", "MeshInstance3D", true, false):
		if m.is_visible_in_tree() and m.mesh != null:
			for v: Vector3 in m.mesh.get_faces():
				top = maxf(top, (m.global_transform * v).y)
	return top * Grid.cell_meters


func test_the_driver_fits_under_the_roof_with_the_hat_on() -> void:
	var app = await Sites.city_app(tree)
	app.stream.delta_applied.emit(Sites.delta(10, {"carUpserts": [car(true)]}))
	app.world_view.cars.step(app.store.cars, 10.2, 0.1)
	var actor = app.world_view.npc_nodes[DRIVER]
	for i in 60:
		actor._animate(0.05)
	var roof: float = float(car().sizeM[2]) - 0.06
	var top := _top_m(actor)
	check(top <= roof, "a cabeça a %.2f m, o teto a %.2f m" % [top, roof])
	check(top >= roof - 0.35, "e se vê pela janela: %.2f m" % top)


func test_on_a_hill_the_car_and_the_driver_stand_on_the_slope() -> void: # #308
	var app = await Sites.city_app(tree)
	var layer = app.world_view.cars
	app.stream.delta_applied.emit(Sites.delta(9, {"carUpserts": [car()]}))
	var node := layer.get_child(0) as MeshInstance3D
	eq([node.position.y, node.rotation.z], [0.0, 0.0], "no plano, no chão e de nível")
	var corners := PackedFloat32Array()
	for y in 13:
		for x in 13:
			corners.append(x * 0.2 * Grid.cell_meters) # sobe 0,2 por unidade em x
	Grid.use_hills(corners.to_byte_array(), 12, 12)
	app.world_view.relief_changed()
	check(absf(node.position.y - 0.5) < 0.01, "o parado pousa quando o relevo chega: %.2f" % node.position.y)
	check(absf(node.rotation.z - atan(0.2)) < 0.01, "e se inclina com a ladeira: %.2f" % node.rotation.z)
	app.stream.delta_applied.emit(Sites.delta(10, {"carUpserts": [car(true)]}))
	layer.step(app.store.cars, 10.2, 0.1)
	var actor = app.world_view.npc_nodes[DRIVER]
	check(absf(node.position.y - Grid.lift_at(node.position.x, node.position.z)) < 0.01, "andando, sobe com a rua")
	check(actor.seated and absf(actor.position.y - node.position.y) < Grid.units(1.0), "quem dirige sobe junto")
	layer.step(app.store.cars, 12.9, 10.0)
	check(node.rotation.z < 0.0, "na volta, a frente aponta ladeira abaixo")
	app.stream.delta_applied.emit(Sites.delta(13, {"carUpserts": [car()]}))
	check(not actor.seated and actor.rotation.x == 0.0, "desceu, em pé")
	check(actor.position.y >= Grid.lift_at(actor.position.x, actor.position.z) - 0.01, "e no chão da encosta")
	Grid.clear_hills()


func test_equal_cars_share_one_mesh() -> void:
	check(VehicleModels.merged(car()) == VehicleModels.merged(car(true)), "a mesma malha para o mesmo desenho")


func test_the_home_car_is_not_drawn_twice() -> void:
	var layer := FreightLayer.new()
	tree.root.add_child(layer)
	layer.in_street = func(home: int) -> bool: return home == HOUSE
	var data := {"id": "car", "name": "Carro", "color": "5b7fa6", "x": 2.5, "y": 2.5, "driving": false, "driver": 0, "away": false}
	layer.apply({"building": HOUSE, "haul": {"car": data, "couriers": []}})
	layer._step_car()
	check(not layer.car.visible, "a rua já o desenha")
	layer.apply({"building": HOUSE + 1, "haul": {"car": data, "couriers": []}})
	layer._step_car()
	check(layer.car.visible, "sem o carro na rua, o transporte o desenha")
	layer.apply({"building": HOUSE + 1, "haul": {"car": data.merged({"away": true}, true), "couriers": []}})
	layer._step_car()
	check(not layer.car.visible, "fora do bairro: não se desenha")
	layer.queue_free()


func test_a_burst_of_deltas_rebuilds_the_cars_and_the_fairs_once() -> void: # #838
	var app = await Sites.city_app(tree)
	var told := {"cars": 0, "fairs": 0}
	app.store.cars_changed.connect(func(): told.cars += 1)
	app.store.fairs_changed.connect(func(): told.fairs += 1)
	app.store.burst.hold(app.store, true)
	app.stream.delta_applied.emit(Sites.delta(9, {"carUpserts": [car()], "fairRemoved": []}))
	app.stream.delta_applied.emit(Sites.delta(10, {"carUpserts": [car(true)]}))
	app.store.burst.tell(app.store, &"fairs_changed")
	eq([told.cars, told.fairs], [0, 0], "dentro da fatia, nenhum aviso")
	app.store.burst.hold(app.store, false)
	eq([told.cars, told.fairs], [1, 1], "um aviso no fim dela")
	check(not app.store.cars[HOUSE].trip.is_empty(), "com o último estado")


## #1418: com gente na frente o carro para; quando ela passa, segue, e chega à vaga andando mesmo que o motor já tenha acabado a ida.
func test_the_car_waits_for_whoever_is_in_front_and_still_drives_home() -> void:
	var app = await Sites.city_app(tree)
	var layer = app.world_view.cars
	var driver = app.world_view.npc_nodes[DRIVER]
	var walker := Walker.new()
	tree.root.add_child(walker)
	layer.people = {DRIVER: driver, 99: walker}
	var trip := car(true, false)
	trip.trip.outMs = 10 * HOUR
	trip.trip.homeMs = 10 * HOUR + 60000
	trip.trip.cellMs = 2000 # 8 s por perna
	var cars := {HOUSE: CarBook.parse(trip)}
	var second := 1.0 / 3600.0
	var home := 10.0 + 60.0 * second
	layer.rebuild(cars, home - 7.0 * second)
	var node := layer.get_child(0) as MeshInstance3D
	layer.step(cars, home - 6.9 * second, 0.1)
	layer.step(cars, home - 6.8 * second, 0.1)
	walker.position = node.position + Vector3(-Grid.units(3.0), 0.0, 0.0) # volta para a esquerda
	var stopped := node.position
	for i in 67: # até a hora em que o motor já o tem na vaga
		layer.step(cars, home - (6.7 - i * 0.1) * second, 0.1)
	check(node.position.distance_to(stopped) < Grid.units(0.3), "freou: %.2f" % node.position.distance_to(stopped))
	walker.position = Vector3(500.0, 0.0, 500.0)
	var done := {HOUSE: CarBook.parse(car())}
	layer.rebuild(done, home)
	check(node.position.distance_to(Grid.to_world(Vector2i(2, 2))) > Grid.units(1.0), "não salta para a vaga")
	var at := node.position
	for i in 80:
		layer.step(done, home + i * 0.1 * second, 0.1)
		check(node.position.distance_to(at) < Grid.units(0.7), "anda, sem salto")
		at = node.position
	check(Vector2(node.position.x, node.position.z).distance_to(Vector2(2.5, 2.5) * Grid.CELL) < 0.05, "na vaga")
	check(not driver.seated, "e desceu")
	walker.queue_free()


class Walker extends Node3D:
	var seated := false


func test_on_a_curve_the_two_axles_ride_the_line_as_in_the_engine() -> void: # #1432: a lataria desenhada é a que o motor mediu
	var raw := car(true)
	raw.trip.line = [{"x": 5, "y": 5}, {"x": 6, "y": 5}, {"x": 7, "y": 5}, {"x": 8, "y": 6}, {"x": 8, "y": 7}]
	var bent := CarBook.parse(raw)
	var axle := 4.2 / Grid.cell_meters * CarBook.AXLE_SHARE * 2.0
	for step in 4:
		var spot := CarBook.at(bent, 10.0 + step * 0.1)
		var front: Vector2 = CarBook._on(bent.trip.points, step + axle)
		var rear: Vector2 = CarBook._on(bent.trip.points, step - axle)
		check(spot.at.is_equal_approx((front + rear) * 0.5), "passo %d: o meio fica entre os eixos" % step)
		check(spot.head.is_equal_approx((front - rear).normalized()), "passo %d: o rumo é o dos eixos" % step)
	check(CarBook.at(bent, 10.3).head.y > 0.3, "no meio da curva já virou")
	eq(CarBook.at(bent, 10.0).at, Vector2(2.5, 2.5), "e sai do meio da vaga")


func test_whoever_is_indoors_does_not_stop_the_car() -> void: # #1418: gente em casa, junto da parede, prendia o carro na rua
	var app = await Sites.city_app(tree)
	var layer = app.world_view.cars
	app.stream.delta_applied.emit(Sites.delta(10, {"carUpserts": [car(true)]}))
	layer.step(app.store.cars, 10.1, 0.1)
	var node := layer.get_child(0) as MeshInstance3D
	var someone := Walker.new()
	app.add_child(someone)
	someone.position = node.position + Vector3(Grid.units(2.5), 0, 0)
	layer.people = {DRIVER: app.world_view.npc_nodes[DRIVER], 99: someone}
	layer.indoors = func(_at: Vector3) -> bool: return false
	check(layer._someone_ahead(node, DRIVER), "na rua: para")
	layer.indoors = func(_at: Vector3) -> bool: return true
	check(not layer._someone_ahead(node, DRIVER), "em casa: segue")
	app.queue_free()


func test_a_crash_dents_the_car_with_a_sound_and_a_loose_piece_only_when_it_happens() -> void: # #1433
	var layer := preload("res://Scenes/render/car_layer.gd").new()
	tree.root.add_child(layer)
	var whole := CarBook.parse(car())
	var hit := car()
	hit.dent = 40
	layer.rebuild({HOUSE: whole}, 9.0)
	eq(layer.get_child_count(), 1, "inteiro: só o carro")
	layer.rebuild({HOUSE: CarBook.parse(hit)}, 9.0)
	eq(layer.get_child_count(), 3, "bateu: o som e a peça que solta")
	check(is_equal_approx(layer.get_child(0).get_instance_shader_parameter("dent"), 0.4), "o amassado que o motor diz")
	layer.free()
	var later := preload("res://Scenes/render/car_layer.gd").new()
	tree.root.add_child(later)
	later.rebuild({HOUSE: CarBook.parse(hit)}, 9.0)
	eq(later.get_child_count(), 1, "quem chega depois só vê o amassado")
	later.free()
