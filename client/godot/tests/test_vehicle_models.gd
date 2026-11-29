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
	check(absf(box.size.x * m - 4.2) < 0.35, "comprimento ~4,2 m (com para-choques): %.2f" % (box.size.x * m))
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


## Um lote de casa: a casa ocupa as células (0..6, 0..5); a porta dá para o sul e a soleira é (3,6); o carro para na vaga a duas células da porta, (3,7).
func _lot_blocked(cell: Vector2i) -> bool:
	return cell.x >= 0 and cell.x <= 6 and cell.y >= 0 and cell.y <= 5


func test_a_parked_car_never_covers_a_house_cell_and_lies_along_the_facade() -> void:
	var data := _car()
	var park := Vector2(3.5, 7.5)
	var heading := VehicleModels.parked_heading(data, park, [Vector2(3.5, 6.5)], 0.4, _lot_blocked)
	eq(VehicleModels.blocked_cells(data, park, heading, _lot_blocked), 0, "o carro parado não cobre célula de casa")
	check(absf(sin(heading)) < 0.01, "de lado para a porta: a frente do carro vai pelo eixo da fachada (giro %.2f)" % heading)
	var half := VehicleModels.half_extent_units(data, heading)
	check(park.y - half.y > 6.0, "a ponta do carro fica fora da casa e da soleira: %.2f > 6" % (park.y - half.y))
	check(half.x * 2.0 * Grid.cell_meters >= 4.19 and half.y * 2.0 * Grid.cell_meters >= 1.79, "e tem o tamanho real: %s" % str(half * 2.0 * Grid.cell_meters))


func test_in_a_narrow_alley_the_car_turns_to_run_along_it_instead_of_across_the_houses() -> void:
	var data := _car()
	# duas casas com um beco de 2 células entre elas (x = 3 e 4), a porta da casa de baixo dá para o beco
	var alley := func(cell: Vector2i) -> bool: return (cell.x <= 2 or cell.x >= 5) and cell.y >= 0 and cell.y <= 12
	var park := Vector2(4.0, 6.5)
	var heading := VehicleModels.parked_heading(data, park, [Vector2(4.0, 5.5)], 0.0, alley)
	eq(VehicleModels.blocked_cells(data, park, heading, alley), 0, "o carro no beco não cobre célula de casa")
	check(absf(cos(heading)) < 0.01, "o carro corre ao longo do beco (eixo z): giro %.2f" % heading)
	var across := VehicleModels.blocked_cells(data, park, 0.0, alley)
	check(across > 0, "de través ele atravessaria as casas (%d células)" % across)


func test_the_layer_builds_the_scenario_car_once_and_settles_its_heading_when_parked() -> void:
	var data := _car()
	var layer := Layer.new()
	var holder := Node3D.new()
	tree.root.add_child(holder)
	holder.add_child(layer)
	layer.buildings_of = func() -> Dictionary: return {1: {"cell": Vector2i(0, 0), "footprint": [{"cell": Vector2i(0, 0)}, {"cell": Vector2i(1, 0)}]}}
	var haul := {"couriers": [], "car": data.merged({"driving": false, "driver": 0}), "parcels": [], "homeFront": {"x": 8, "y": 11}}
	layer.apply({"haul": haul})
	check(layer.car != null and layer.car.get_child_count() == 1, "um corpo com as peças do modelo")
	var first = layer.car
	layer.apply({"haul": haul})
	check(layer.car == first, "o mesmo dado não refaz o carro")
	layer._step_car()
	check(layer.car.has_meta("parked"), "parado, o giro é calculado uma vez")
	layer.apply({"haul": {"couriers": [], "car": data.merged({"driving": false, "driver": 0, "color": "334455"}, true), "parcels": []}})
	check(layer.car != first, "outra cor do motor refaz o carro")
	holder.queue_free()
