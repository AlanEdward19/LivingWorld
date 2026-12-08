extends "res://tests/test_base.gd"
## #361 no cliente: roupa em camadas. O `outfit.outer` (o agasalho, mesma forma da peça de baixo) é desenhado por cima da camisa: casca
## sobre o tronco, mais comprida, e mangas compridas na cor do dado, suja e gasta como a de baixo; sem ele nada muda. Vale para a rua
## (observável), os ocupantes da casa e o corpo do sandbox (ficha); só repinta quando a camada muda; a ficha diz "agasalho por cima".

const InteriorView := preload("res://Scenes/interior_view.gd")
const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const NpcLook := preload("res://Scenes/npc_look.gd")
const Panels := preload("res://Scenes/panels.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const Obs := preload("res://tests/observable_fixtures.gd")
const WorldStore := preload("res://Store/world_store.gd")
const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")

const IDLE := 5
const COAT := "8a6a43"


func _piece(kind: String, color: Variant, dirt: int = 0, condition: int = 100) -> Dictionary:
	return {"kind": kind, "name": kind, "color": color, "dirt": dirt, "condition": condition}


func _layered(under: Dictionary, outer: Variant) -> Dictionary:
	var outfit := under.duplicate()
	outfit["outer"] = outer
	return outfit


func _actor(id: int = 3) -> Node3D:
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(id, Vector2i.ZERO, IDLE, ActionLabels.new())
	return actor


func test_the_coat_is_drawn_over_the_shirt_in_the_colour_of_the_data_and_hidden_without_it() -> void:
	var control = _actor(4)
	control.apply_outfit(_piece("work", "3d4f6b"))
	eq(control._coat_node, null, "controle: sem agasalho nem nasce a casca (nenhum nó a mais)")
	eq(control._arms[0].get_child(0).material_override, control._shirt, "controle: manga da camisa")
	control.apply_outfit(_layered(_piece("work", "3d4f6b"), null))
	eq(control._coat_node, null, "`outer` nulo é o mesmo que sem agasalho")
	var actor = _actor()
	actor.apply_outfit(_layered(_piece("work", "3d4f6b"), _piece("cold", COAT)))
	check(actor._coat_node != null and actor._coat_node.visible, "com `outer` a casca do agasalho aparece")
	check(actor._coat_node.get_parent() == actor._torso, "a casca é filha do tronco (segue escala, respiração e deitar)")
	eq(actor._coat.albedo_color, Color(COAT), "o agasalho na cor do dado")
	eq(actor._shirt.albedo_color, Color("3d4f6b"), "a camisa por baixo continua a de trabalho")
	eq(actor._arms[1].get_child(0).material_override, actor._coat, "manga do agasalho")
	eq(actor._torso.material_override, actor._shirt, "o tronco por baixo segue a camisa")
	var coat_aabb: AABB = actor._coat_node.mesh.get_aabb()
	var torso_aabb: AABB = actor._torso.mesh.get_aabb()
	check(coat_aabb.position.y < torso_aabb.position.y - 0.1, "mais comprido que a camisa")
	check(coat_aabb.size.x > torso_aabb.size.x and coat_aabb.size.z > torso_aabb.size.z, "por fora do tronco")
	actor.apply_outfit(_layered(_piece("work", "3d4f6b"), _piece("cold", null, 120, 20)))
	eq(actor._coat.albedo_color, NpcLook.worn_cloth(NpcLook.WEAR_COLORS.cold, 120, 20), "sem cor no dado: a do tipo `cold`, suja e surrada como a de baixo")
	check(is_equal_approx(actor._coat.roughness, NpcLook.worn_roughness(120, 20)), "suja e gasta brilha menos")
	actor.apply_outfit(_piece("work", "3d4f6b"))
	check(not actor._coat_node.visible, "tirou o agasalho: a casca some")
	eq(actor._arms[0].get_child(0).material_override, actor._shirt, "e a manga volta a ser da camisa")
	control.free()
	actor.free()


func test_a_change_only_in_the_coat_repaints_and_the_same_coat_again_does_not() -> void:
	var actor = _actor()
	var under := _piece("work", "3d4f6b", 30, 80)
	actor.apply_outfit(_layered(under, _piece("cold", COAT, 10, 90)))
	actor._coat.albedo_color = Color.MAGENTA # marca: reaplicar as mesmas camadas não repinta
	actor.apply_outfit(_layered(under, _piece("cold", COAT, 12, 88)))
	eq(actor._coat.albedo_color, Color.MAGENTA, "o mesmo agasalho (mesmo degrau de 10) não refaz nada")
	actor.apply_outfit(_layered(under, _piece("cold", COAT, 100, 90)))
	eq(actor._coat.albedo_color, NpcLook.worn_cloth(Color(COAT), 100, 90), "só o agasalho sujou (cruzou o limiar de suja): repinta")
	actor._coat.albedo_color = Color.MAGENTA
	actor.apply_outfit(_layered(under, _piece("cold", COAT, 100, 40)))
	eq(actor._coat.albedo_color, NpcLook.worn_cloth(Color(COAT), 100, 40), "só a conservação do agasalho mudou: repinta")
	actor.apply_outfit(_layered(under, _piece("rain", "33415c", 100, 40)))
	eq(actor.worn_outer.get("kind"), "rain", "só o tipo do agasalho mudou: troca")
	actor.apply_outfit(under)
	check(not actor._coat_node.visible, "só a presença mudou: some")
	actor.free()


func test_up_close_the_long_sleeve_of_the_coat_covers_the_forearm_and_far_away_the_torso_wears_it() -> void:
	var actor = _actor()
	actor.full_rig = true
	actor.apply_outfit(_piece("work", "3d4f6b"))
	var skin: Material = actor._skin_mesh.material_override
	if not bool(actor._style.get("long_sleeves", false)):
		eq(actor._rig._forearms[0].material_override, skin, "controle: manga curta, antebraço de pele")
	actor.apply_outfit(_layered(_piece("work", "3d4f6b"), _piece("cold", COAT)))
	eq(actor._rig._forearms[0].material_override, actor._coat, "de perto o agasalho cobre o antebraço")
	eq(actor._rig._shoulders[1].material_override, actor._coat, "e o ombro")
	actor.full_rig = false
	actor.set_far(true)
	check(not actor._coat_node.visible, "longe: sem a malha a mais")
	eq(actor._torso.material_override, actor._coat, "longe o tronco veste a cor do agasalho")
	actor.set_far(false)
	check(actor._coat_node.visible, "de volta perto: a casca")
	eq(actor._torso.material_override, actor._shirt, "e o tronco por baixo com a camisa")
	actor.free()


func test_the_street_the_house_and_the_sandbox_body_all_wear_the_coat_of_the_engine() -> void:
	var city: Dictionary = Obs.city()
	var living: Dictionary = city.payload.livingState
	living.npcs[0].observable["outfit"] = _layered(_piece("out", "b5523f"), _piece("cold", COAT, 120, 40))
	living.npcs[1].observable["outfit"] = _piece("work", "3d4f6b")
	var store := WorldStore.new()
	store.apply_snapshot(city)
	var renderer := NpcRenderer.new()
	renderer.store = store
	renderer.labels = ActionLabels.new()
	renderer.catalog = AssetCatalog.load_default()
	renderer.rebuild()
	var ana = null
	var beto = null
	for id in renderer.nodes:
		if String(store.npcs[id].obs.get("name", "")) == "Ana":
			ana = renderer.nodes[id]
		else:
			beto = renderer.nodes[id]
	check(ana != null and beto != null, "os dois na rua")
	eq(ana.worn_outer.get("kind"), "cold", "o agasalho do observável chega à figura (o parse não o tira)")
	eq(ana._coat.albedo_color, NpcLook.worn_cloth(Color(COAT), 120, 40), "pintado como a peça de baixo: cor do dado, sujo e gasto")
	if ana._belly != null:
		eq(ana._belly.material_override.albedo_color, ana._coat.albedo_color, "a barriga da grávida fica sob o agasalho")
	eq(beto.worn_outer, {}, "controle: sem `outer` no observável, sem agasalho")
	renderer.free()

	var view := InteriorView.new()
	view.catalog = AssetCatalog.load_default()
	tree.root.add_child(view)
	var cells: Array = []
	var room: Array = []
	for y in 4:
		for x in 4:
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
			room.append({"x": x, "y": y})
	var occupant := {"npc": {"value": 7}, "floor": {"value": 0}, "localCell": {"x": 1, "y": 1}, "action": IDLE,
		"outfit": _layered(_piece("home", "7fa7c9"), _piece("cold", COAT))}
	view.show_interior({"building": 9, "floors": 1, "layout": [{"level": 0, "cells": cells, "walls": [], "doors": []}], "rooms": [{"rooms": [{"kind": "sala", "cells": room}], "walls": [], "doors": []}],
		"occupants": [occupant], "objects": {"format": 1, "catalog": [], "furniture": []}}, Vector2i(10, 10), ActionLabels.new(), 3)
	var inside = view.occupant_nodes[7]
	check(inside._coat_node != null and inside._coat_node.visible, "o ocupante da casa veste o agasalho")
	occupant["outfit"] = _piece("home", "7fa7c9")
	view.set_occupants([occupant])
	check(not inside._coat_node.visible, "tirou o agasalho em casa: some no próximo delta")
	view.free()

	var hud := PlayerHud.new()
	var body = _actor(4)
	hud.actor_of = func(id: int) -> Node3D: return body if id == 4 else null
	hud._balloon_for(4, {"currentAction": IDLE, "outfit": _layered(_piece("work", "3d4f6b"), _piece("cold", COAT))})
	check(body._coat_node != null and body._coat_node.visible, "o corpo do sandbox se veste pela ficha, agasalho incluso")
	eq(body._coat.albedo_color, Color(COAT), "na cor da ficha")
	body.free()


func test_the_sheet_says_the_coat_is_worn_over_the_garment() -> void:
	var lines := func(outfit: Dictionary) -> Array: return Panels.NpcDetailPanel.body_lines({"outfit": outfit})
	var work := {"kind": "work", "name": "Roupa de trabalho", "dirt": 0, "condition": 100}
	var coat := {"kind": "cold", "name": "Agasalho", "color": COAT, "dirt": 0, "condition": 100}
	eq(lines.call(_layered(work, coat)), ["Veste: roupa de trabalho · agasalho por cima"], "o agasalho por cima")
	eq(lines.call(work), ["Veste: roupa de trabalho"], "controle: sem agasalho, a linha de sempre")
	var dirty := coat.duplicate()
	dirty["dirt"] = 120
	eq(lines.call(_layered({"kind": "home", "name": "Roupa de casa", "dirt": 100, "condition": 100}, dirty)),
		["Veste: roupa de casa · suja · agasalho sujo por cima"], "agasalho sujo (no masculino)")
	dirty["condition"] = 20
	eq(lines.call(_layered(work, dirty)), ["Veste: roupa de trabalho · agasalho sujo e surrado por cima"], "sujo e surrado")
