extends "res://tests/test_base.gd"
## #645 (AD-414, auditoria AAA): no passo "Onde a história começa?" a gravação mostrava dois destaques ao mesmo tempo: a moldura do
## foco em "Vila pequena" e o preenchimento da escolha em "Vila". Agora há um destaque forte só: o foco que está nos cartões acompanha a
## escolha (Surpreenda-me, o passo `period:`), e o foco que anda pelos cartões (setas, Tab) escolhe o cartão em que para.

const Wizard := preload("res://Scenes/menu/new_world_wizard.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const WizardTest := preload("res://tests/test_menu_wizard_539.gd")

const PLACES := [["vila-pequena", "Vila pequena", 40], ["cidade-media", "Vila", 150], ["grande-metropole", "Cidade", 400]]


func _wizard():
	var transport := FakeTransport.new()
	var cards := []
	for item in PLACES:
		cards.append({"periodId": item[0], "source": item[1], "width": 10, "height": 10, "card": {"name": item[1], "initialPopulation": item[2]}})
		transport.on("GET /periods/%s/catalog" % item[0], {"status": 200, "body": {"professionIds": [1], "professionNames": {"1": "Lavrador"}}})
		transport.on("GET /periods/%s" % item[0], {"status": 200, "body": {}, "text": WizardTest.village_definition(item[0])})
	transport.on("GET /periods", {"status": 200, "body": cards})
	transport.on("POST /worlds/preview", {"status": 200, "body": {"width": 10, "height": 10, "cells": [], "settlements": []}})
	var wizard := Wizard.new()
	wizard.api = ApiClient.new(transport)
	wizard.api.validate_shapes = false
	tree.root.add_child(wizard)
	await wizard.open()
	await tree.process_frame
	return wizard


## Os cartões com destaque forte: a escolha (preenchido) ou o foco do teclado (moldura).
func _lit(wizard) -> Array:
	var lit := []
	for card in wizard.period_cards.get_children():
		if (card as Button).button_pressed or (card as Control).has_focus():
			lit.append(String(card.name).trim_prefix("period_"))
	return lit


func _focused(wizard) -> String:
	var focused: Control = wizard.get_viewport().gui_get_focus_owner()
	return String(focused.name).trim_prefix("period_") if focused != null and focused.get_parent() == wizard.period_cards else ""


func test_on_opening_the_focused_card_is_the_chosen_one() -> void:
	var wizard = await _wizard()

	eq([_lit(wizard), _focused(wizard)], [["vila-pequena"], "vila-pequena"], "ao abrir, um destaque e o foco no escolhido")
	wizard.free()


func test_choosing_another_place_from_outside_leaves_a_single_highlight() -> void:
	var wizard = await _wizard()

	await wizard.select_period("cidade-media") # o passo `period:` da gravação, como o Surpreenda-me

	eq([_lit(wizard), _focused(wizard)], [["cidade-media"], "cidade-media"], "a moldura acompanha a escolha")
	wizard.free()


func test_moving_the_focus_over_the_cards_chooses_the_card_it_stops_on() -> void:
	var wizard = await _wizard()

	(wizard.period_cards.get_child(2) as Control).grab_focus() # seta para a direita duas vezes
	await tree.process_frame
	await tree.process_frame

	eq([wizard.selected_period, _lit(wizard)], ["grande-metropole", ["grande-metropole"]], "o cartão em foco é o escolhido")
	wizard.free()


func test_the_focus_on_a_button_below_stays_there_when_the_choice_changes() -> void:
	var wizard = await _wizard()
	wizard.next_button.grab_focus()

	await wizard.select_period("cidade-media")

	eq([_lit(wizard), wizard.next_button.has_focus()], [["cidade-media"], true], "o foco no Avançar não é roubado; um cartão aceso")
	wizard.free()
