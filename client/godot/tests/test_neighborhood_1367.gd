extends "res://tests/test_base.gd"
## #1367: a ficha do prédio diz o bairro dele; na cidade sem bairros a linha não aparece.

const Describe := preload("res://Scenes/inspector_describe.gd")
const Parse := preload("res://Store/observable_parse.gd")
const Validator := preload("res://Contract/shape_validator.gd")
const Fire := preload("res://tests/test_fire_210.gd")
const O := preload("res://tests/observable_fixtures.gd")


func test_the_sheet_names_the_district() -> void:
	var app = await Fire.city_app(tree, [])
	var raw: Dictionary = O.city().payload.livingState.buildingStates[0]
	var id := int(raw.buildingId)
	for said in ["", "Vila do Mangue"]:
		if said != "":
			raw["neighborhood"] = said
		app.store.building_states[id] = Parse.building_state(raw)
		var lines: Array = Describe.building_state(app.store, app.registry, id).lines
		eq(lines.has("Bairro: Vila do Mangue"), said != "", "a linha do bairro com '%s'" % said)
	check(Validator.load_shape("city-subscribe").payload.livingState.buildingStates[0].has("neighborhood?"), "o contrato traz o bairro")
