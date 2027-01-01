extends "res://tests/test_base.gd"
## #276: o carro da casa em escala real (4,2 × 1,8 × 1,5 m do dado do cenário), com forma de carro, malhas compartilhadas, e parado de modo a não atravessar casa nem calçada do lote.

const Grid := preload("res://Scenes/grid.gd")
const VehicleModels := preload("res://Scenes/render/vehicle_models.gd")
const FurnitureModels := preload("res://Scenes/render/furniture_models.gd")
const Layer := preload("res://Scenes/home_freight_layer.gd")


## O veículo como o motor o manda (`haul.car`): a cor, o tamanho e o estilo vêm do catálogo do cenário.
func _car() -> Dictionary:
	var file := FileAccess.open("res://../../scenarios/catalog/home-build.json", FileAccess.READ)
	if file == null:
		failures.append("home-build.json não encontrado")
		return {}
	var vehicle: Dictionary = JSON.parse_string(file.get_as_text()).Home.haul.vehicles[0]
	return {"id": vehicle.id, "color": vehicle.color, "sizeM": vehicle.get("sizeM"), "style": vehicle.get("style"), "x": 8.5, "y": 12.5}


func test_the_scenario_car_has_real_dimensions_and_the_model_is_drawn_at_that_size() -> void:
	var data := _car()
	var size := VehicleModels.size_m(data)
	check(absf(size.x - 4.2) < 0.01 and absf(size.z - 1.8) < 0.01 and absf(size.y - 1.5) < 0.01, "dado do cenário: 4,2 × 1,8 × 1,5 m: %s" % str(size))
	var node := VehicleModels.build(data)
	tree.root.add_child(node)
	var box := FurnitureModels.node_bounds(node)
	var m := Grid.cell_meters
	check(absf(box.size.x * m - 4.2) < 0.02, "comprimento 4,2 m com os para-choques, o mesmo que o motor reserva: %.2f" % (box.size.x * m))
	check(box.size.z * m > 1.78 and box.size.z * m < 2.3, "largura 1,8 m (mais os retrovisores): %.2f" % (box.size.z * m))
	check(absf(box.size.y * m - 1.5) < 0.06 and box.position.y > -0.001, "altura 1,5 m, sobre o chão: %.2f" % (box.size.y * m))
	check(box.size.x * m > 2.2 * 1.7, "bem maior que uma pessoa (1,7 m): ao menos 2,2 vezes")
	node.queue_free()


func test_the_car_has_the_parts_of_a_car_and_its_colour_comes_from_the_engine() -> void:
	var data := _car()
	var node := VehicleModels.build(data)
	var parts := node.find_children("*", "MeshInstance3D", true, false)
	check(parts.size() >= 40, "capô, cabine com vidros, quatro rodas com aro, faróis, lanternas, retrovisores e para-choques: %d peças" % parts.size())
	var paint := 0
	var lights := 0
	for part in parts:
		var material := (part as MeshInstance3D).material_override as StandardMaterial3D
		if material.albedo_color.is_equal_approx(Color(String(data.color))):
			paint += 1
		if material.emission_enabled:
			lights += 1
	check(paint >= 6, "a lataria tem a cor do motor: %d peças" % paint)
	eq(lights, 4, "dois faróis e duas lanternas acesos de leve")
	var other := VehicleModels.build(data.merged({"color": "aa3322"}, true))
	var found := false
	for part in other.find_children("*", "MeshInstance3D", true, false):
		if ((part as MeshInstance3D).material_override as StandardMaterial3D).albedo_color.is_equal_approx(Color("aa3322")):
			found = true
	check(found, "outra cor do motor, outra lataria (nada fixo no cliente)")
	node.free()
	other.free()


func test_two_cars_share_every_mesh_and_material() -> void:
	var data := _car()
	var first := VehicleModels.build(data)
	var built := FurnitureModels.meshes_built
	var second := VehicleModels.build(data)
	eq(FurnitureModels.meshes_built, built, "o segundo carro não cria malha nova")
	var a := first.find_children("*", "MeshInstance3D", true, false)
	var b := second.find_children("*", "MeshInstance3D", true, false)
	eq(a.size(), b.size(), "mesmas peças")
	var same := true
	for i in a.size():
		same = same and (a[i] as MeshInstance3D).mesh == (b[i] as MeshInstance3D).mesh and (a[i] as MeshInstance3D).material_override == (b[i] as MeshInstance3D).material_override
	check(same, "malhas e materiais são os mesmos objetos")
	first.free()
	second.free()


func test_a_parked_car_takes_its_heading_from_the_engine_and_never_invents_one() -> void:
	var data := _car()
	eq(VehicleModels.heading_from_engine(data, 0.7), 0.7, "sem rumo do motor o cliente não inventa: fica como está")
	var along_x := data.merged({"heading": {"x": 1, "y": 0}})
	check(absf(VehicleModels.heading_from_engine(along_x, 0.7)) < 0.001, "o motor diz eixo x: giro 0")
	var along_z := data.merged({"heading": {"x": 0, "y": 1}})
	check(absf(absf(VehicleModels.heading_from_engine(along_z, 0.0)) - PI / 2.0) < 0.001, "o motor diz eixo y: giro de 90 graus")


func test_the_layer_builds_the_scenario_car_once_and_settles_its_heading_when_parked() -> void:
	var data := _car()
	var layer := Layer.new()
	var holder := Node3D.new()
	tree.root.add_child(holder)
	holder.add_child(layer)
	var haul := {"couriers": [], "car": data.merged({"driving": false, "driver": 0, "heading": {"x": 0, "y": 1}}), "parcels": [], "homeFront": {"x": 8, "y": 11}}
	layer.apply({"haul": haul})
	check(layer.car != null and layer.car.get_child_count() == 1, "um corpo com as peças do modelo")
	var first = layer.car
	layer.apply({"haul": haul})
	check(layer.car == first, "o mesmo dado não refaz o carro")
	layer._step_car()
	check(layer.car.has_meta("parked") and absf(absf(float(layer.car.get_meta("parked"))) - PI / 2.0) < 0.001, "parado, o giro é o que o motor deu")
	layer.apply({"haul": {"couriers": [], "car": data.merged({"driving": false, "driver": 0, "color": "334455"}, true), "parcels": []}})
	check(layer.car != first, "outra cor do motor refaz o carro")
	holder.queue_free()


## #306 (pendência da #276): ANDANDO, o giro do carro é o rumo que o motor diz (`course`, o do corpo ao volante), não o do movimento desenhado;
## sem `course` (parado no meio do caminho) o carro fica como está.
func test_a_moving_car_turns_to_the_course_the_engine_says_not_to_its_own_drawn_motion() -> void:
	var data := _car()
	eq(VehicleModels.course_from_engine(data, 0.4), 0.4, "sem rumo do motor o cliente não inventa")
	eq(VehicleModels.course_from_engine(data.merged({"course": {"x": 0, "y": 0}}), 0.4), 0.4, "rumo nulo: fica como está")
	check(absf(wrapf(VehicleModels.course_from_engine(data.merged({"course": {"x": -1000, "y": 0}}), 0.0) - PI, -PI, PI)) < 0.001, "o motor diz -x: meia volta")
	var layer := Layer.new()
	var holder := Node3D.new()
	tree.root.add_child(holder)
	holder.add_child(layer)
	var haul := {"couriers": [], "car": data.merged({"driving": true, "driver": 7, "course": {"x": 0, "y": -1000}}), "parcels": [], "homeFront": {"x": 8, "y": 11}}
	layer.apply({"haul": haul})
	layer.car.set_meta("driving", true)
	layer.car.set_meta("target", Vector2(30, 12.5)) # o desenho iria para +x (giro 0); o motor diz -y (giro +90 graus)
	layer._step_car()
	check(layer.car.has_meta("course") and absf(float(layer.car.get_meta("course")) - PI / 2.0) < 0.001, "andando, o rumo pedido é o do motor, não o do movimento")
	holder.queue_free()
