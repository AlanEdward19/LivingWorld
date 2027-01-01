extends "res://tests/test_base.gd"
## #1426: os modelos de veículo desenhados das peças do dado: uma malha por modelo, a cor e o desgaste por carro, e a pessoa montada onde o dado diz.

const Grid := preload("res://Scenes/grid.gd")
const CarBook := preload("res://Store/car_book.gd")
const VehicleModels := preload("res://Scenes/render/vehicle_models.gd")
const VehicleShape := preload("res://Scenes/render/vehicle_shape.gd")
const VehicleRider := preload("res://Scenes/render/vehicle_rider.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Shapes := preload("res://Contract/shape_validator.gd")
const ActionLabels := preload("res://Store/action_labels.gd")


func _models() -> Array:
	return JSON.parse_string(FileAccess.get_file_as_string("res://../../scenarios/catalog/vehicles.json")).VehicleCatalog


## A peça como o servidor a manda: o giro e o atraso que o dado omite vão como 0 (`VehicleMotion`).
func _sent(part: Dictionary) -> Dictionary:
	var out := part.duplicate()
	if part.get("motion") is Dictionary:
		out.motion = {"radPerM": 0.0, "deg": 0.0, "phaseDeg": 0.0}.merged(part.motion, true)
	return out


func test_every_model_of_the_catalog_keeps_the_contract_of_the_opening_of_the_world() -> void:
	for name in ["city-subscribe", "world-subscribe"]:
		var shape: Variant = Shapes.load_shape(name).payload.livingState["vehicleModels?"]
		var sent := _models().map(func(m): return {"id": m.id, "name": m.name, "sizeM": m.sizeM, "style": m.get("style"), "usePoints": m.usePoints, "shape": m.shape.map(_sent), "open": m.get("open", false)})
		var errors := Shapes.validate(sent, shape)
		check(errors.is_empty(), "%s: %s" % [name, str(errors.slice(0, 4))])


func test_every_model_is_drawn_at_its_own_size_on_the_ground_and_one_mesh_serves_all_the_cars_of_it() -> void:
	for data in _models():
		var mesh: ArrayMesh = VehicleShape.mesh_of(data)
		var box := mesh.get_aabb()
		check(absf(box.size.x - float(data.sizeM[0])) < 0.35, "%s: comprimento %.2f, dado %.2f" % [data.id, box.size.x, data.sizeM[0]])
		check(box.size.z < float(data.sizeM[1]) + 0.35, "%s: largura %.2f, dado %.2f" % [data.id, box.size.z, data.sizeM[1]])
		check(absf(box.position.y) < 0.08, "%s: no chão (%.2f)" % [data.id, box.position.y])
		check(VehicleShape.mesh_of(data) == mesh, "%s: a mesma malha" % data.id)
		check(mesh.get_surface_count() <= 2, "%s: até dois desenhos (lataria e vidro)" % data.id)
		check(not VehicleRider.ride_of(data).is_empty(), "%s: diz onde se senta" % data.id)


func test_the_car_the_player_drives_shows_the_dent_as_soon_as_the_engine_says_it() -> void: # #1433
	var before := VehicleModels.catalog.duplicate()
	for model in _models():
		VehicleModels.catalog[model.id] = model
	var holder := Node3D.new()
	var layer = preload("res://Scenes/home_freight_layer.gd").new()
	tree.root.add_child(holder)
	holder.add_child(layer)
	var data := {"id": "car", "name": "Sedã", "color": "5b7fa6", "x": 7.5, "y": 6.5, "driving": true, "driver": 1, "sizeM": [4.2, 1.8, 1.5], "model": "sedan", "wear": 0}
	layer.apply({"haul": {"couriers": [], "car": data, "parcels": []}})
	var dent := func() -> float: return layer.car.get_node("Body/Shape").get_instance_shader_parameter("dent")
	eq(dent.call(), 0.0, "inteiro")
	layer.apply({"haul": {"couriers": [], "car": data.merged({"dent": 40}), "parcels": []}})
	check(is_equal_approx(dent.call(), 0.4), "o amassado que o motor diz, ainda ao volante")
	holder.queue_free()
	VehicleModels.catalog = before


func test_the_car_of_the_street_wears_the_model_the_engine_sends_and_an_unknown_one_keeps_the_old_car() -> void:
	var before := VehicleModels.catalog.duplicate()
	VehicleModels.catalog.clear()
	for data in _models():
		VehicleModels.catalog[data.id] = data
	var moto: Dictionary = CarBook.parse({"home": 1, "location": {"x": 2, "y": 2}, "headX": 1, "headY": 0, "color": "a8322b", "sizeM": [2.1, 0.75, 1.12], "model": "motorcycle", "wear": 40}).look
	check(VehicleModels.merged(moto) == VehicleShape.mesh_of(VehicleModels.catalog.motorcycle), "a malha da moto")
	eq(moto.wear, 40, "o desgaste do motor")
	check(VehicleModels.model_of({"model": "disco-voador"}).is_empty(), "modelo que o retrato não trouxe: o carro de sempre")
	VehicleModels.catalog = before


func test_the_rider_sits_on_the_seat_with_the_hands_on_the_handlebar_and_the_pedalling_feet_alternate() -> void:
	var bicycle: Dictionary = _models().filter(func(m): return m.id == "bicycle")[0]
	var ride := VehicleRider.ride_of(bicycle)
	var who := NpcActor.new()
	tree.root.add_child(who)
	who.setup(7, Vector2i.ZERO, -1, ActionLabels.new(), {})
	who.set_detail(true)
	var heights: Array = []
	for roll in [0.0, PI / VehicleRider.PEDAL_RAD_PER_M]: # meia volta da pedivela
		ride.roll = roll + PI / 2.0 / VehicleRider.PEDAL_RAD_PER_M
		for i in 60:
			who.sit_in(Vector3.ZERO, 0.0, 0.0, ride)
			who.animate(0.05)
		heights.append(who._rig._ankles[0].global_position.y - who._rig._ankles[1].global_position.y)
	eq(who.use_motion, "pedal", "montado na bicicleta")
	check(who._body.position.y * Grid.cell_meters > 0.02, "o corpo subiu até o selim")
	check(heights[0] * heights[1] < 0.0, "os pés trocam de altura com a pedivela: %s" % str(heights))
	who.leave_seat()
	eq(who.use_motion, "", "desceu")
	who.queue_free()
