extends "res://tests/test_base.gd"
## #183: as épocas do catálogo chegam ao menu só pelo cartão que o servidor manda. Os ids daqui não existem no jogo: se algum lugar do menu
## dependesse de conhecer a época pelo nome, estes cartões sairiam vazios ou iguais.

const Wizard := preload("res://Scenes/menu/new_world_wizard.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const WizardTest := preload("res://tests/test_menu_wizard_539.gd")

const EPOCHS := [
	["epoca-um", {"name": "Beira do gelo", "era": "Antes da roça", "description": "Gente que anda atrás do bicho.", "startingTechnology": "Osso e fogo", "initialPopulation": 30}],
	["epoca-dois", {"name": "Quadra nova", "era": "Dias de prédio alto", "description": "Muita gente numa rua só.", "startingTechnology": "Elevador", "initialPopulation": 120}],
]


func _wizard():
	var transport := FakeTransport.new()
	var listed := []
	for item in EPOCHS:
		listed.append({"periodId": item[0], "source": "", "width": 10, "height": 10, "card": item[1]})
		transport.on("GET /periods/%s/catalog" % item[0], {"status": 200, "body": {"professionIds": [1], "professionNames": {"1": "Morador"}}})
		transport.on("GET /periods/%s" % item[0], {"status": 200, "body": {}, "text": WizardTest.village_definition(item[0])})
	transport.on("GET /periods", {"status": 200, "body": listed})
	transport.on("POST /worlds/preview", {"status": 200, "body": {"width": 10, "height": 10, "cells": [], "settlements": []}})
	var wizard := Wizard.new()
	wizard.api = ApiClient.new(transport)
	wizard.api.validate_shapes = false
	tree.root.add_child(wizard)
	await wizard.open()
	await tree.process_frame
	return wizard


func _texts(node: Node) -> String:
	var all := ""
	if node is Label or node is Button or node is RichTextLabel:
		all += String(node.text) + "\n"
	for child in node.get_children():
		all += _texts(child)
	return all


func test_each_epoch_the_server_sends_gets_its_own_card_in_the_menu() -> void:
	var wizard = await _wizard()

	eq(wizard.period_cards.get_child_count(), EPOCHS.size(), "um cartão por época")
	for i in EPOCHS.size():
		var card: Dictionary = EPOCHS[i][1]
		var shown := _texts(wizard.period_cards.get_child(i))
		check(shown.contains(card.name), "o cartão %d diz o nome da época: %s" % [i, shown])
		check(not shown.contains(EPOCHS[1 - i][1].name), "e só o dela")
	wizard.free()


func test_choosing_an_epoch_tells_what_it_starts_with() -> void:
	var wizard = await _wizard()

	for item in EPOCHS:
		await wizard.select_period(item[0])
		var card: Dictionary = item[1]
		check(String(wizard.period_info.text).contains(card.startingTechnology), "diz com que técnica começa: %s" % wizard.period_info.text)
	wizard.free()
