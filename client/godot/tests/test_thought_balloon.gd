extends "res://tests/test_base.gd"
## #271 (rodada 8): o balão sobre a cabeça lê do motor o que a pessoa faz (`thought`) e o humor (`mood`: nome e cor da emoção dominante); sem regra visual fixa.

const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const ActionLabels := preload("res://Store/action_labels.gd")

const IDLE := 5
const EAT := 0


func _room() -> Dictionary:
	var cells: Array = []
	for y in 7:
		for x in 7:
			cells.append({"cell": {"x": x, "y": y}, "material": 1 if x == 0 or y == 0 or x == 6 or y == 6 else 3})
	return {"building": 1, "floors": 1, "layout": [{"level": 0, "cells": cells}], "occupants": []}


func _occupant(npc: int, action: int, extra: Dictionary = {}) -> Dictionary:
	var occupant := {"npc": {"value": npc}, "floor": {"value": 0}, "localCell": {"x": 1, "y": 1}, "action": action}
	occupant.merge(extra, true)
	return occupant


func _view(occupants: Array) -> Node3D:
	var info := _room()
	info["occupants"] = occupants
	var view := InteriorView.new()
	view.catalog = AssetCatalog.load_default()
	tree.root.add_child(view)
	var labels := ActionLabels.new()
	labels.load_from([{"actionType": EAT, "label": "Comendo"}, {"actionType": IDLE, "label": "À toa"}])
	view.show_interior(info, Vector2i(10, 10), labels, 3)
	return view


func test_the_balloon_shows_what_the_engine_says_and_the_mood_colour_of_the_catalog() -> void:
	var view := _view([_occupant(7, IDLE, {"thought": "Indo: Tomar banho", "mood": {"name": "Feliz", "icon": "joy", "color": "f2c94c"}})])
	var actor = view.occupant_nodes[7]
	eq(actor.thought_text, "Indo: Tomar banho", "o texto é o do motor")
	eq(actor.mood_text, "Feliz", "o humor é o do motor")
	check(actor._thought.visible and actor._mood_tag.visible, "as duas linhas aparecem")
	eq(actor._mood_tag.modulate.to_html(false), "f2c94c", "a cor é a que o catálogo de humor deu")
	view.queue_free()


func test_without_a_task_the_balloon_uses_the_label_the_engine_serves_for_the_action_and_idle_has_none() -> void:
	var view := _view([_occupant(1, EAT), _occupant(2, IDLE)])
	eq(view.occupant_nodes[1].thought_text, "Comendo", "o rótulo do motor para a ação")
	eq(view.occupant_nodes[2].thought_text, "", "à toa não leva balão de ação")
	check(view.occupant_nodes[2]._thought == null, "nem cria o nó: custo zero para quem não tem o que dizer")
	view.queue_free()


func test_the_balloon_follows_the_engine_changes_and_goes_away_when_there_is_nothing_to_say() -> void:
	var view := _view([_occupant(7, IDLE, {"thought": "Tomar banho", "mood": {"name": "Feliz", "icon": "joy"}})])
	var actor = view.occupant_nodes[7]
	view.set_occupants([_occupant(7, IDLE, {"thought": "Usar o vaso", "mood": {"name": "Tenso", "icon": "tense", "color": "b58ae0"}})])
	eq(actor.thought_text, "Usar o vaso", "o texto novo")
	eq(actor.mood_text, "Tenso", "o humor novo")
	view.set_occupants([_occupant(7, IDLE)])
	check(not actor._thought.visible and not actor._mood_tag.visible, "sem o que dizer, o balão some")
	view.queue_free()


## O corpo e a pessoa da casa recebem o balão pela ficha do motor (o `/npcs/{id}`): `thought` do motor, o rótulo da ação sem tarefa, o humor com a cor do catálogo.
const PlayerHud := preload("res://Scenes/player_hud.gd")


class FakeFigure extends Node3D:
	var thought := ""
	var mood := ""
	var color := ""

	func set_thought(text: String, mood_name: String = "", color_hex: String = "") -> void:
		thought = text
		mood = mood_name
		color = color_hex


func test_the_hud_gives_the_balloon_to_the_body_from_the_engine_sheet_and_the_action_label_when_there_is_no_task() -> void:
	var hud := PlayerHud.new()
	var labels := ActionLabels.new()
	labels.load_from([{"actionType": EAT, "label": "Comendo"}, {"actionType": IDLE, "label": "À toa"}])
	hud.labels = labels
	var figure := FakeFigure.new()
	hud.actor_of = func(id: int) -> Node3D: return figure if id == 7 else null
	hud._balloon_for(7, {"thought": "Indo: Tomar banho", "currentAction": IDLE, "mood": {"emotionName": "Feliz", "color": "f2c94c"}})
	eq(figure.thought, "Indo: Tomar banho", "o texto do motor")
	eq(figure.mood, "Feliz", "o humor do motor")
	eq(figure.color, "f2c94c", "a cor do catálogo")
	hud._balloon_for(7, {"currentAction": EAT, "mood": {"emotionName": "", "color": null}})
	eq(figure.thought, "Comendo", "sem tarefa, o rótulo que o motor serve para a ação")
	eq(figure.mood, "", "sem emoção, sem humor")
	hud._balloon_for(7, {"currentAction": IDLE})
	eq(figure.thought, "", "à toa não leva balão de ação")
	hud._balloon_for(99, {"thought": "x"}) # quem não está desenhado: nada acontece
	hud.free()
	figure.free()


func test_the_visitor_inside_the_house_also_gets_a_balloon_but_never_twice_nor_the_body() -> void:
	var hud := PlayerHud.new()
	hud.npc_id = 1
	hud.housemates = [{"id": 2, "name": "Rafael"}]
	hud.guests_of = func() -> Array: return [1, 2, 9, 10, 11] # o corpo, o parceiro e três visitantes
	var ids: Array = hud._balloon_ids()
	eq(ids.has(9) and ids.has(10), true, "o visitante dentro da casa recebe balão (playtest 9: era um boneco mudo)")
	eq(ids.has(1), false, "o corpo não entra pelo lado dos visitantes")
	eq(ids.count(2), 1, "o parceiro não aparece duas vezes")
	eq(ids.size() <= PlayerHud.BALLOON_MATES + PlayerHud.BALLOON_GUESTS, true, "o custo de leitura tem teto")
	hud.free()


func test_the_balloon_hides_from_far_away_and_in_first_person() -> void:
	var view := _view([_occupant(7, IDLE, {"thought": "Tomar banho", "mood": {"name": "Feliz", "icon": "joy"}})])
	var actor = view.occupant_nodes[7]
	actor.set_far(true)
	check(not actor._thought.visible, "de longe não se desenha")
	actor.set_far(false)
	check(actor._thought.visible, "de perto volta")
	actor.set_first_person(true)
	check(not actor._thought.visible and not actor._mood_tag.visible, "na 1ª pessoa a cabeça não existe")
	view.queue_free()
