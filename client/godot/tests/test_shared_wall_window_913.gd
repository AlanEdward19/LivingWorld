extends "res://tests/test_base.gd"
## #913: vista de dentro, a parede de fora colada a outro prédio não tem janela (vidro, caixilho e peitoril) onde ele a cobre: do outro lado
## está a casa do lado, não o céu. É a mesma regra da fachada (#845). As vilas são as sorteadas no teste do #845, sem depender da planta do motor.

const Towns := preload("res://tests/test_party_walls_845.gd")
const InteriorStage := preload("res://Scenes/interior_stage.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const PartyWalls := preload("res://Scenes/render/party_walls.gd")
const WorldView := preload("res://Scenes/world_view.gd")
const Grid := preload("res://Scenes/grid.gd")
const Cost := preload("res://Contract/frame_cost.gd")


class World:
	extends Node3D
	var buildings: Node3D
	var store: RefCounted


var _camera: Camera3D


func _stage(buildings: Node3D, store: RefCounted = null) -> Control:
	var stage := InteriorStage.new()
	stage.interior_view.catalog = AssetCatalog.load_default()
	tree.root.add_child(stage)
	if buildings != null:
		stage.world = World.new()
		stage.world.buildings = buildings
		stage.world.store = store
		stage.add_child(stage.world)
	_camera = Camera3D.new()
	stage.add_child(_camera)
	return stage


## Abre a casa e devolve onde há janela por dentro: [andar, célula, lado] -> true. O lado sai de onde a parede está na célula.
func _windows(stage: Control, info: Dictionary) -> Dictionary:
	var layout: Array = []
	for level in int(info.floors):
		var cells: Array = info.footprint.map(func(e: Dictionary) -> Dictionary: return {"cell": e.cell, "material": e.material})
		layout.append({"level": level, "cells": cells, "walls": info.walls, "doors": info.doors if level == 0 else []})
	stage.enter({"building": info.id, "floors": info.floors, "layout": layout, "occupants": []}, info.cell, ActionLabels.new(), _camera, -1, 0, info.id)
	return _seen(stage)


func _seen(stage: Control) -> Dictionary:
	var out := {}
	for wall in stage.interior_view._walls:
		if (wall.get("panes", []) as Array).is_empty():
			continue
		var edge: Vector3 = wall.edge
		var side := Vector2i(int(signf(edge.x)), 0) if absf(edge.x) > absf(edge.z) else Vector2i(0, int(signf(edge.z)))
		out[[String(wall.node.get_parent().name), wall.cell, side]] = true
	return out


## As janelas de `all` que o prédio colado, como está desenhado em `renderer`, não cobre (#965).
func _open_side(all: Dictionary, owners: Dictionary, renderer: Node3D) -> Dictionary:
	var out := {}
	for at in all:
		if not owners.has(at[1] + at[2]) or not _covered(renderer, owners[at[1] + at[2]], int(String(at[0]).get_slice("_", 1)), at[1], at[2]):
			out[at] = true
	return out


## O desenho do prédio `other` chega ao peitoril da janela de `level` na aresta (célula, lado)? Pelos triângulos dele rentes à divisa
## (parede, empena, testa do telhado), sem repetir a conta do cliente. `lift` = o patamar da casa da janela (#308).
static func _covered(renderer: Node3D, other: int, level: int, cell: Vector2i, side: Vector2i, lift := 0.0) -> bool:
	var v := Towns._drawn(renderer, other)
	var out := Vector3(side.x, 0, side.y)
	var along := Vector3(side.y, 0, side.x)
	var sill := Vector3(cell.x + 0.5, lift + level * Grid.floor_height() + Grid.units(Grid.window_sill_meters) + 0.01, cell.y + 0.5) + out * 0.49
	for i in range(0, v.size(), 3):
		var lo := v[i].min(v[i + 1]).min(v[i + 2]) - Vector3.ONE * 0.05
		if not AABB(lo, v[i].max(v[i + 1]).max(v[i + 2]) + Vector3.ONE * 0.05 - lo).intersects(AABB(sill - Vector3.ONE * 0.5, Vector3.ONE)):
			continue
		for k in range(-4, 5):
			var from := sill + along * Grid.units(Grid.window_meters) * 0.49 * k / 4.0
			var hit = Geometry3D.ray_intersects_triangle(from, out, v[i], v[i + 1], v[i + 2])
			if hit != null and from.distance_to(hit) < 0.04:
				return true
	return false


func _owners(store: RefCounted, except_id: int) -> Dictionary:
	var out := {}
	for id in store.buildings:
		if id != except_id:
			for entry in store.buildings[id].footprint:
				out[store.buildings[id].cell + entry.cell] = id
	return out


func test_no_window_on_a_wall_shared_with_another_building_and_the_others_stay() -> void:
	var store := Towns._town(913, 2, 6, true)
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	renderer.rebuild(store)
	var alone := _stage(null)
	var beside := _stage(renderer, store)
	var blind := 0
	var kept := 0
	for id in store.buildings:
		if not store.buildings[id].has("walls"):
			continue # servidor antigo, a parede é a célula: de dentro não há janela
		var all := _windows(alone, store.buildings[id])
		var expected := _open_side(all, _owners(store, id), renderer)
		var got := _windows(beside, store.buildings[id])
		check(got.hash() == expected.hash() or got == expected, "prédio %d: %d janelas por dentro, esperado %d (sozinho %d)" % [id, got.size(), expected.size(), all.size()])
		blind += all.size() - expected.size()
		kept += expected.size()
	check(blind > 20 and kept > 20, "a vila tem parede-meia e parede livre que contam (%d e %d)" % [blind, kept])
	print("#913: %d janelas a menos, %d ficam" % [blind, kept])
	for node in [alone, beside, renderer]:
		node.queue_free()


## A vizinha que some não mexe na casa aberta (nada por quadro); na próxima abertura a janela está lá, e some de novo quando ela volta.
func test_a_neighbour_that_goes_or_comes_counts_the_next_time_the_house_opens() -> void:
	var left := Towns._house(1, Vector2i(0, 0), Vector2i(6, 5), 1, Vector2i(0, 1))
	var right := Towns._house(2, Vector2i(6, 0), Vector2i(6, 5), 1, Vector2i(0, 1))
	var store := Towns._store([left, right])
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	renderer.rebuild(store)
	var stage := _stage(renderer, store)
	var paired := _windows(stage, left)
	check(paired.keys().all(func(at: Array) -> bool: return at[2] != Vector2i(1, 0)), "colada: sem janela no lado da vizinha (%s)" % [paired.keys()])
	store.buildings.erase(2)
	renderer.remove(2)
	eq(_seen(stage).size(), paired.size(), "a casa aberta não muda no meio")
	var free := _windows(stage, left)
	check(free.size() > paired.size(), "sem a vizinha, a janela volta (%d, eram %d)" % [free.size(), paired.size()])
	store.buildings[2] = right
	renderer.upsert(right, store.building_states[2])
	eq(_windows(stage, left).size(), paired.size(), "a vizinha voltou: parede cega de novo")
	stage.queue_free()
	renderer.queue_free()


## "Continuar" com o corpo dentro de casa: no mundo de verdade a troca para a cidade vai uma camada por quadro, e a casa abre no quadro do
## retrato, antes de os prédios da rua chegarem ao desenho.
func test_a_house_opened_in_the_frame_of_the_city_snapshot_already_knows_its_neighbours() -> void:
	var store := Towns._store([Towns._house(1, Vector2i(0, 0), Vector2i(6, 5), 1, Vector2i(0, 1)), Towns._house(2, Vector2i(6, 0), Vector2i(6, 5), 1, Vector2i(0, 1))])
	store.city = {"id": "vila", "name": "Vila", "location": Vector2i.ZERO, "bounds": Rect2i(0, 0, 12, 5), "indicators": {}}
	var view := WorldView.new()
	tree.root.add_child(view)
	view.bind(store, ActionLabels.new())
	var stage := _stage(null)
	stage.world = view
	var was: bool = Cost.unbounded_slices
	Cost.unbounded_slices = false
	store.reloaded.emit("City")
	var got := _windows(stage, store.buildings[1])
	Cost.unbounded_slices = was
	check(view.staging and view.buildings._pending.is_empty() and view.buildings.nodes.is_empty(), "preparo: os prédios da rua ainda não chegaram ao desenho")
	check(got.size() > 0, "a casa tem janela para fora")
	check(got.keys().all(func(at: Array) -> bool: return at[2] != Vector2i(1, 0)), "sem janela no lado da vizinha (%s)" % [got.keys()])
	stage.queue_free()
	view.queue_free()


## A resposta tirada da store é a mesma que a fachada usa, prédio por prédio (plantas em L e tocadas só pela quina também).
func test_the_neighbours_read_from_the_store_are_the_ones_the_facade_uses() -> void:
	for town_seed in [913, 845]:
		var store := Towns._town(town_seed, 38, 8, true) # 608 prédios, o tamanho da metrópole
		var lots := PartyWalls.new()
		for id in store.buildings:
			lots.put(id, store.buildings[id])
		var touching := 0
		var spent := 0
		var measured := 0
		for id in store.buildings:
			var known := lots.around(id)
			touching += int(not known.is_empty())
			var started := Time.get_ticks_usec()
			var got := PartyWalls.near(id, store.buildings)
			spent += Time.get_ticks_usec() - started
			started = Time.get_ticks_usec()
			var stands := {}
			for other in known.values():
				if not stands.has(other):
					stands[other] = PartyWalls.stand(store.buildings[other], store.building_states[other])
			var levels := PartyWalls.blind(store.buildings[id], known, func(other: int) -> Dictionary: return stands[other])
			measured += Time.get_ticks_usec() - started # #965: o teto do que o desenho de um prédio gasta a mais (lá a forma do vizinho fica guardada)
			eq(PartyWalls.blind_in(id, store), levels, "vila %d, prédio %d: a janela tapada é a mesma pela store" % [town_seed, id])
			eq(got, known, "vila %d, prédio %d" % [town_seed, id])
		print("#913: vizinhos de uma casa entre %d prédios: %d us em média" % [store.buildings.size(), spent / store.buildings.size()])
		print("#965: que janelas os vizinhos tapam: %d us por prédio, em média" % [measured / store.buildings.size()])
		check(touching > 20, "a vila %d tem casas coladas (%d)" % [town_seed, touching])
