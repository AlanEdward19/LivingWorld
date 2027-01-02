extends "res://tests/test_base.gd"
## #1371: editar o mundo mágico no "Personalizar" do Novo mundo: só aparece com a magia escolhida, escreve o bloco `Arcana` e o que fica vazio sai dele.

const WorldEditor := preload("res://Scenes/world_editor.gd")
const Wizard := preload("res://Scenes/menu/new_world_wizard.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")

const SCENARIO := '{"Width":52,"Height":52,"Seed":9007199254740993,"InitialPopulation":10,"Arcana":{"Names":"own"},"Settlements":[{"Name":"vila","X":26,"Y":26}],"Workplaces":[]}'
const OPTIONS := {"names": [{"key": "wands", "title": "Loja de varinhas", "examples": ["A Vareta Certa", "Ponta Viva"], "spot": null},
		{"key": "school", "title": "Primeira escola", "examples": ["Liceu da Figueira"], "spot": null},
		{"key": "sweets", "title": "Loja de doces", "examples": ["A Bala que Canta"], "spot": "31-56"}, {"key": "herbs", "title": "Loja de ervas", "examples": ["O Almofariz"], "spot": "31-56"}],
	"schools": ["school"], "traits": [{"id": "Loyalty", "title": "lealdade"}, {"id": "Openness", "title": "curiosidade"}, {"id": "Ambition", "title": "ambição"}, {"id": "Altruism", "title": "ajuda"}, {"id": "Impulsivity", "title": "impulso"}],
	"houses": [{"name": "Brasa", "trait": "Impulsivity", "motto": "primeiro"}, {"name": "Raiz", "trait": "Loyalty", "motto": ""}, {"name": "Vidro", "trait": "Openness", "motto": ""}, {"name": "Lâmina", "trait": "Ambition", "motto": ""}, {"name": "Cipó", "trait": "Altruism", "motto": ""}],
	"coins": [[{"name": "sol", "plural": "sóis", "worth": 12}, {"name": "cobre", "plural": "cobres", "worth": 1}]],
	"kin": [{"old": "casa antiga", "mixed": "dois lados", "first": "primeiro", "outside": "de fora"}],
	"limits": {"name": 40, "motto": 80, "minHouses": 2, "maxHouses": 8, "maxPieces": 5, "maxWorth": 100000, "fare": 4, "maxFare": 1000, "every": 3, "minEvery": 1, "maxEvery": 120, "families": 5, "maxFamilies": 9}}


func _wizard(with_magic: bool) -> Control:
	var transport := FakeTransport.new()
	transport.on("GET /creator/magic", {"status": 200, "body": OPTIONS})
	transport.on("GET /creator/templates", {"status": 200, "body": []})
	transport.on("POST /creator/check", {"status": 200, "body": {"error": null}})
	transport.on("POST /worlds/preview", {"status": 200, "body": {"width": 52, "height": 52, "cells": [], "settlements": []}})
	var api := ApiClient.new(transport)
	api.validate_shapes = false
	var wizard := Wizard.new()
	wizard.api = api
	tree.root.add_child(wizard)
	wizard.draft = SCENARIO
	wizard.pack_picker.fill([{"id": "varinha", "name": "Varinha", "description": "", "blocks": ["Arcana"], "requires": []}])
	if with_magic:
		wizard.pack_picker.toggle("varinha", true)
	wizard.custom.sync()
	return wizard


func _arcana(wizard) -> String:
	return WorldEditor.emit(WorldEditor._parse(wizard.draft, "Arcana"))


func test_the_magic_world_is_only_offered_when_a_pack_turns_it_on() -> void:
	var wizard := _wizard(false)
	check(not wizard.custom.magic.visible, "sem magia, nada na tela")
	wizard.pack_picker.toggle("varinha", true)
	wizard.custom.sync()
	check(wizard.custom.magic.visible and not wizard.custom.magic.body.visible, "com magia, um botão fechado")
	wizard.free()


func test_the_magic_that_comes_with_the_game_is_turned_on_right_here() -> void: # #1435: a fileira de pacotes não o mostra
	var wizard := _wizard(false)
	wizard.pack_picker.fill([{"id": "da-casa", "name": "Da casa", "description": "Gente com varinha.", "blocks": ["Arcana"], "requires": [], "builtIn": true}])
	wizard.custom.sync()
	var panel = wizard.custom.magic
	check(not wizard.pack_picker.boxes["da-casa"].visible, "não está na fileira")
	eq([panel.visible, panel.join.visible, panel.join.button_pressed, panel.toggle.visible], [true, true, false, false], "a pergunta aparece, desligada")
	panel.join.button_pressed = true
	eq([wizard.pack_picker.ids(), panel.toggle.visible], [["da-casa"] as Array[String], true], "marcar liga o pacote e abre a edição")
	panel.join.button_pressed = false
	eq([wizard.pack_picker.ids().size(), panel.toggle.visible, panel.body.visible], [0, false, false], "desmarcar tira")
	wizard.free()


func test_turning_the_magic_off_and_on_again_keeps_what_was_changed_and_says_what_is_wrong() -> void:
	var wizard := _wizard(false)
	wizard.api.transport.on("POST /creator/check", {"status": 200, "body": {"error": "Arcana.Coin: a menor peça vale 1"}})
	wizard.pack_picker.fill([{"id": "da-casa", "name": "Da casa", "description": "", "blocks": ["Arcana"], "requires": [], "builtIn": true}])
	wizard.custom.sync()
	var panel = wizard.custom.magic
	panel.join.button_pressed = true
	await panel._open(true)
	panel.set_money([{"Name": "sol", "Worth": 2}])
	var edited := _arcana(wizard)
	check(edited.contains("sol"), "a edição está no rascunho")
	panel.join.button_pressed = false
	eq([_arcana(wizard), panel.body.visible], [edited, false], "desligar fecha a edição e não a apaga")
	panel.verdict.text = ""
	panel.join.button_pressed = true
	await panel._open(true)
	eq(_arcana(wizard), edited, "ligar de novo acha a edição no lugar")
	await tree.create_timer(panel.ASK_AFTER + 0.3).timeout
	check(panel.verdict.text.contains("a menor peça vale 1"), "e o aviso do que falta acertar volta")
	wizard.free()


func test_names_houses_money_and_train_go_to_the_scenario_and_empty_goes_back_to_the_draw() -> void:
	var wizard := _wizard(true)
	var panel = wizard.custom.magic
	await panel._open(true)
	var edit: LineEdit = panel.find_child("wands", true, false)
	check(edit != null and edit.placeholder_text.contains("A Vareta Certa"), "o campo mostra um exemplo")
	edit.text = "  Varetas da Nair "
	edit.text_submitted.emit(edit.text)
	eq(_arcana(wizard), '{"Names":"own","Say":{"wands":"Varetas da Nair"}}', "o nome vai para o cenário, e o que era do período fica")
	edit.text = ""
	edit.text_submitted.emit("")
	eq(_arcana(wizard), '{"Names":"own"}', "vazio, o mundo volta a escolher")

	var draw: Button = Kit.find_button(edit.get_parent(), "Sugerir")
	draw.pressed.emit()
	eq(panel.block().Say.wands, "A Vareta Certa", "o exemplo vai para o campo e para o cenário")
	edit.text = ""
	edit.text_submitted.emit("")
	check(not panel.block().has("Say"), "e apagar o exemplo também o tira")
	var shop: OptionButton = panel.find_child("shop_sweets", true, false)
	shop.select(2)
	shop.item_selected.emit(2)
	eq(panel.block().get("Shops"), ["herbs"], "a loja pedida")
	panel.set_houses("school", panel._first_houses("school"))
	eq(panel.block().Houses.school.size(), 4, "as casas de exemplo")
	check(panel.block().Houses.school.map(func(h): return h.Trait).size() == 4 and panel.find_child("school_house_3", true, false) != null, "uma linha por casa")
	panel._change_house("school", 1, "Name", "Jatobá")
	eq(panel.block().Houses.school[1].Name, "Jatobá", "a casa muda de nome")
	Kit.find_button(panel, "+ Casa").pressed.emit()
	eq(panel.houses_of("school").map(func(h): return h.Name), ["Brasa", "Jatobá", "Vidro", "Lâmina", "Cipó"], "mais uma casa não desfaz o nome que se acabou de mudar")
	panel.set_money([{"Name": "espiga", "Plural": "espigas", "Worth": 30}, {"Name": "grão", "Plural": "grãos", "Worth": 1}])
	panel.find_child("train_Price", true, false).value = 9
	eq(WorldEditor.emit(panel.block().Train), '{"Price":9}', "a passagem")
	check(wizard.draft.contains("9007199254740993") and wizard.draft.contains('"Worth":30'), "número inteiro fica inteiro, e o resto do cenário não muda")

	var saved: String = panel.shelf.current.call()
	check(not saved.contains("Names"), "o modelo não leva o que é do período")
	panel.use_template('{"Say":{"school":"Liceu do Jatobá"},"Enabled":false}')
	eq(_arcana(wizard), '{"Say":{"school":"Liceu do Jatobá"},"Names":"own"}', "o modelo toma o lugar do que se tinha mudado")
	wizard.free()


func test_how_many_families_live_in_the_hidden_village_is_written_and_read_back() -> void:
	var wizard := _wizard(true)
	await wizard.custom.magic._open(true)
	var spin: SpinBox = wizard.custom.magic.find_child("families", true, false)
	eq([int(spin.value), int(spin.max_value)], [5, 9], "o do mundo e o teto do motor")
	spin.value = 2
	check(_arcana(wizard).contains('"Families":2'), "fica no bloco do mundo: %s" % _arcana(wizard))
	wizard.free()
