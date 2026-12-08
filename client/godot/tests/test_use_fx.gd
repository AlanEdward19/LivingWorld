extends "res://tests/test_base.gd"
## #306: acabamento visual do sandbox. Os efeitos ligados ao estado só aparecem quando o motor diz (`inUse`, `lights`, luz do dia) e somem sem ele.

const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const SurfaceTextures := preload("res://Scenes/render/surface_textures.gd")
const UseFx := preload("res://Scenes/render/use_fx.gd")
const WorldStore := preload("res://Store/world_store.gd")

const DIRS: Array[Vector2i] = [Vector2i(0, -1), Vector2i(-1, 0), Vector2i(1, 0), Vector2i(0, 1)]
const SHOWER := 0
const TV := 1
const STOVE := 2
const LAMP := 3


func _seg(a: Vector2i, b: Vector2i) -> Dictionary:
	return {"a": {"x": a.x, "y": a.y}, "b": {"x": b.x, "y": b.y}, "material": 1}


## As peças de verdade do cenário (home-life.json), para o efeito sair do mesmo `model.kind` que o sandbox usa.
func _descriptors(ids: Array) -> Array:
	var file := FileAccess.open("res://../../scenarios/catalog/home-life.json", FileAccess.READ)
	if file == null:
		failures.append("home-life.json não encontrado")
		return []
	var out: Array = []
	for descriptor in JSON.parse_string(file.get_as_text()).Objects:
		if String(descriptor.id) in ids:
			out.append(descriptor)
	return out


## Casa 6x4 com contorno em arestas: banheiro (x 0..1) com chuveiro, sala (x 2..3) com TV e abajur, cozinha (x 4..5) com fogão
## (índices na mobília = SHOWER..LAMP).
func _view() -> Node3D:
	var cells: Array = []
	var walls: Array = []
	var bath: Array = []
	var living: Array = []
	var kitchen: Array = []
	for y in 4:
		for x in 6:
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
			(bath if x < 2 else living if x < 4 else kitchen).append({"x": x, "y": y})
			for d in DIRS:
				var n: Vector2i = Vector2i(x, y) + d
				if n.x < 0 or n.y < 0 or n.x >= 6 or n.y >= 4:
					walls.append(_seg(Vector2i(x, y).min(n), Vector2i(x, y).max(n)))
	var inner: Array = []
	for y in 4:
		inner.append(_seg(Vector2i(1, y), Vector2i(2, y)))
		inner.append(_seg(Vector2i(3, y), Vector2i(4, y)))
	var rooms := [{"rooms": [{"kind": "banheiro", "cells": bath}, {"kind": "sala", "cells": living}, {"kind": "cozinha", "cells": kitchen}], "walls": inner, "doors": []}]
	var furniture := [
		{"id": "shower", "variation": 0, "floor": 0, "cell": {"x": 0, "y": 0}, "facing": 0},
		{"id": "tv", "variation": 0, "floor": 0, "cell": {"x": 3, "y": 0}, "facing": 0},
		{"id": "stove", "variation": 0, "floor": 0, "cell": {"x": 5, "y": 3}, "facing": 0},
		{"id": "lamp", "variation": 0, "floor": 0, "cell": {"x": 2, "y": 3}, "facing": 0}]
	var info := {"building": 9, "floors": 1, "layout": [{"level": 0, "cells": cells, "walls": walls, "doors": []}], "rooms": rooms, "occupants": [],
		"objects": {"format": 1, "catalog": _descriptors(["shower", "tv", "stove", "lamp"]), "furniture": furniture}}
	var view := InteriorView.new()
	view.catalog = AssetCatalog.load_default()
	tree.root.add_child(view)
	view.show_interior(info, Vector2i(10, 10), ActionLabels.new(), 3)
	return view


func _use(piece: int, use: String) -> Dictionary:
	return {"piece": piece, "use": use}


func test_each_use_effect_appears_only_while_the_engine_says_the_piece_is_in_use() -> void:
	var view := _view()
	eq(view._fx.size(), 3, "chuveiro, TV e fogão ganham efeito (apagado); o abajur não")
	eq(view.active_fx(), [], "montada a casa, nada aceso")
	view.set_in_use([])
	view.set_in_use([_use(SHOWER, "shower")])
	eq(view.active_fx(), ["steam"], "banho em curso: vapor")
	view.set_in_use([_use(SHOWER, "shower"), _use(TV, "watch"), _use(STOVE, "cook")])
	var on: Array = view.active_fx()
	on.sort()
	eq(on, ["screen", "smoke", "steam"], "TV ligada e fogão cozinhando: tela acesa e fumaça")
	view.set_in_use([_use(TV, "watch")])
	eq(view.active_fx(), ["screen"], "quem sai do uso apaga o efeito")
	view.set_in_use(null)
	eq(view.active_fx(), [], "nada dito: tudo apagado")
	view.free()


func test_the_done_sparkle_fires_when_a_piece_leaves_the_use_list_but_not_on_the_first_list() -> void:
	var view := _view()
	view.set_in_use([_use(STOVE, "cook")])
	eq(view.sparkles_shown, 0, "a primeira lista é a base: nada terminou")
	view.set_in_use([_use(STOVE, "cook")])
	eq(view.sparkles_shown, 0, "a mesma lista não refaz nada")
	view.set_in_use([])
	eq(view.sparkles_shown, 1, "o fogão saiu do uso: uma partícula de fim")
	view.set_in_use([_use(TV, "watch")])
	eq(view.sparkles_shown, 1, "começar um uso não solta partícula")
	view.free()


func test_the_store_keeps_in_use_from_the_snapshot_and_the_delta() -> void:
	var store := WorldStore.new()
	store._load_interior({"id": {"value": 4}, "city": {"value": "c"}, "layout": {"floors": 1, "floorLayouts": []}, "occupants": [], "inUse": [_use(2, "cook")]})
	eq(store.interior.inUse, [_use(2, "cook")], "o retrato traz as peças em uso")
	store._apply_interior_delta({"entered": [], "moved": [], "exited": []})
	eq(store.interior.inUse, [_use(2, "cook")], "delta sem inUse: o conjunto não mudou")
	store._apply_interior_delta({"entered": [], "moved": [], "exited": [], "inUse": []})
	eq(store.interior.inUse, [], "delta com lista vazia: ninguém usa mais nada")
	store._load_interior({"id": {"value": 4}, "city": {"value": "c"}, "layout": {"floors": 1, "floorLayouts": []}, "occupants": []})
	eq(store.interior.inUse, [], "servidor antigo (sem inUse): nada em uso")


func test_the_lamp_shade_glows_only_while_the_engine_says_the_lamp_is_lit() -> void:
	var view := _view()
	var lamp: OmniLight3D = view._lamps[0]
	var shades: Array = lamp.get_meta("shades", [])
	check(not shades.is_empty(), "o abajur tem cúpula que pode brilhar")
	view.set_lit([LAMP])
	check(lamp.visible and shades[0].material_override == shades[0].get_meta("lit_material"), "aceso pelo motor: cúpula brilhando")
	check(lamp.shadow_enabled, "a luz acesa projeta sombra (não atravessa parede)")
	eq(lamp.shadow_caster_mask, InteriorView.LAMP_SHADOW_LAYER, "só a camada das paredes faz sombra dela (sombra barata)")
	check(view._walls.all(func(w): return (w.node as VisualInstance3D).layers & InteriorView.LAMP_SHADOW_LAYER != 0), "toda parede e verga está nessa camada")
	view.set_lit([])
	check(not lamp.visible and shades[0].material_override == shades[0].get_meta("unlit_material"), "apagado: cúpula de sempre")
	view.free()


func test_windows_follow_the_engine_daylight_and_the_low_wall() -> void:
	var view := _view()
	check(view.window_count() > 0, "a parede de fora tem janela por dentro (%d)" % view.window_count())
	view.set_daylight(1.0)
	var day: Color = view._pane_material.emission
	view.set_daylight(0.0)
	check(view._pane_material.emission.v < day.v, "à noite o vidro escurece")
	var wall: Dictionary = {}
	for candidate in view._walls:
		if not (candidate.get("panes", []) as Array).is_empty():
			wall = candidate
			break
	view._set_wall_low(wall, true)
	check(not (wall.panes[0] as Node3D).visible, "parede baixa: a janela some com ela")
	view._set_wall_low(wall, false)
	check((wall.panes[0] as Node3D).visible, "parede de pé: a janela volta")
	view.free()


func test_the_wet_room_gets_tiles_and_the_dry_room_planks() -> void:
	var view := _view()
	eq(view._floor_material(Vector2i(0, 1), 0).albedo_texture, SurfaceTextures.texture("tiles"), "banheiro (tem chuveiro): azulejo")
	eq(view._floor_material(Vector2i(5, 1), 0).albedo_texture, SurfaceTextures.texture("tiles"), "cozinha (tem fogão): azulejo")
	eq(view._floor_material(Vector2i(2, 1), 0).albedo_texture, SurfaceTextures.texture("planks"), "sala: tábua")
	check(view._floor_material(Vector2i(2, 1), 0) == view._floor_material(Vector2i(3, 2), 0), "o mesmo piso divide o mesmo material")
	check(SurfaceTextures.texture("wood") == SurfaceTextures.texture("wood"), "a textura é feita uma vez e reaproveitada")
	view.free()
