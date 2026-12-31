extends "res://tests/test_base.gd"
## #316/#320/#321/#322 no cliente: o corpo como o motor o tem. A roupa vestida pinta a figura (cor do dado, suja e surrada de leve) e troca na hora no
## fim do uso "dress"; trocar de roupa, tomar remédio e vomitar têm pose; o guarda-roupa e a máquina de lavar têm modelo; a ficha mostra a doença, os
## sintomas e a roupa; o painel da carreira guarda os avisos de saúde; a comida passando/estragada, o lixo e a geladeira sem luz aparecem na casa.

const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const NpcLook := preload("res://Scenes/npc_look.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")
const UseFx := preload("res://Scenes/render/use_fx.gd")
const HomeFoodMarks := preload("res://Scenes/render/home_food_marks.gd")
const Panels := preload("res://Scenes/panels.gd")
const CareerPanel := preload("res://Scenes/career_panel.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const FurnitureModels := preload("res://Scenes/render/furniture_models.gd")
const Obs := preload("res://tests/observable_fixtures.gd")
const WorldStore := preload("res://Store/world_store.gd")
const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")

const IDLE := 5
const HOUR := 3600000.0


func _descriptors(file_name: String) -> Dictionary:
	var file := FileAccess.open("res://../../scenarios/catalog/%s.json" % file_name, FileAccess.READ)
	if file == null:
		failures.append("%s.json não encontrado" % file_name)
		return {}
	var out := {}
	for descriptor in JSON.parse_string(file.get_as_text()).Objects:
		out[String(descriptor.id)] = descriptor
	return out


## Sala 8x6 com as peças `pieces` ([descritor, célula]) e os ocupantes.
func _view(pieces: Array, occupants: Array) -> Node3D:
	var cells: Array = []
	var room: Array = []
	for y in 6:
		for x in 8:
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
			room.append({"x": x, "y": y})
	var catalog: Array = []
	var furniture: Array = []
	for piece in pieces:
		catalog.append(piece[0])
		furniture.append({"id": piece[0].id, "variation": 0, "floor": 0, "cell": {"x": piece[1].x, "y": piece[1].y}, "facing": 0})
	var info := {"building": 9, "floors": 1, "layout": [{"level": 0, "cells": cells, "walls": [], "doors": []}],
		"rooms": [{"rooms": [{"kind": "sala", "cells": room}], "walls": [], "doors": []}], "occupants": occupants,
		"objects": {"format": 1, "catalog": catalog, "furniture": furniture}}
	var view := InteriorView.new()
	view.catalog = AssetCatalog.load_default()
	tree.root.add_child(view)
	view.show_interior(info, Vector2i(10, 10), ActionLabels.new(), 3)
	return view


func _occupant(npc: int, outfit: Variant = null, object_id: Variant = null, use_id: Variant = null) -> Dictionary:
	var occupant := {"npc": {"value": npc}, "floor": {"value": 0}, "localCell": {"x": 4, "y": 4}, "action": IDLE}
	if outfit != null:
		occupant["outfit"] = outfit
	if object_id != null:
		occupant["usingObject"] = object_id
		occupant["usingUse"] = use_id
	return occupant


func _settle(actor, seconds: float = 1.5) -> void:
	NpcActor.frozen = false
	var t := 0.0
	while t < seconds:
		actor.advance(0.05)
		t += 0.05


func _outfit(kind: String, color: Variant, dirt: int = 0, condition: int = 100) -> Dictionary:
	return {"kind": kind, "name": kind, "color": color, "dirt": dirt, "condition": condition}


func test_dirt_and_wear_shade_the_garment_subtly_and_a_clean_new_one_keeps_its_colour() -> void:
	var blue := Color("7fa7c9")
	eq(NpcLook.worn_cloth(blue, 0, 100), blue, "limpa e nova: a cor do dado")
	var dirty := NpcLook.worn_cloth(blue, 120, 100)
	check(dirty.get_luminance() < blue.get_luminance() - 0.05, "suja escurece")
	check(dirty.get_luminance() > blue.get_luminance() * 0.6, "mas pouco: a cor ainda se reconhece (%.2f)" % dirty.get_luminance())
	check(dirty.s < blue.s and absf(dirty.h - blue.h) < 0.2, "puxa para o pardo sem virar outra cor")
	var shabby := NpcLook.worn_cloth(blue, 0, 10)
	check(shabby.s < blue.s * 0.75, "surrada desbota (%.2f contra %.2f)" % [shabby.s, blue.s])
	check(NpcLook.worn_roughness(120, 10) > NpcLook.worn_roughness(0, 100), "suja e gasta brilha menos")
	eq(NpcLook.garment_color({"kind": "sleep", "color": null}, Color.RED), NpcLook.WEAR_COLORS.sleep, "sem cor no motor: a do tipo")
	eq(NpcLook.garment_color({"kind": "?"}, Color.RED), Color.RED, "tipo desconhecido: a camisa de base")
	eq(NpcLook.garment_color({"kind": "home", "color": "b5523f"}, Color.RED), Color("b5523f"), "a cor do dado vence")


func test_the_worn_outfit_paints_the_figure_and_changes_at_once_when_the_dress_use_ends() -> void:
	var wardrobe: Dictionary = _descriptors("clothes").wardrobe
	var view := _view([[wardrobe, Vector2i(2, 2)]], [_occupant(7, _outfit("home", "7fa7c9"))])
	var actor = view.occupant_nodes[7]
	eq(actor._shirt.albedo_color, Color("7fa7c9"), "a roupa de casa limpa, na cor do dado")
	view.set_occupants([_occupant(7, _outfit("home", "7fa7c9"), "wardrobe", "dress")])
	_settle(actor)
	eq(actor.pose, "dress", "trocando de roupa diante do guarda-roupa")
	var before: Vector3 = actor._rig._hands[0].global_position
	_settle(actor, 0.8)
	check(actor._rig._hands[0].global_position.distance_to(before) > 0.01, "as mãos puxam a peça (em ciclo)")
	eq(actor._shirt.albedo_color, Color("7fa7c9"), "durante a troca ainda é a peça de antes")
	view.set_occupants([_occupant(7, _outfit("sleep", "c9b8e0"))])
	eq(actor._shirt.albedo_color, Color("c9b8e0"), "o fim do uso troca o tipo: o pijama na hora")
	if actor._hat != null:
		check(not actor._hat.visible, "de pijama, sem chapéu")
	view.set_occupants([_occupant(7, _outfit("sleep", "c9b8e0", 140, 20))])
	check(actor._shirt.albedo_color != Color("c9b8e0") and actor._shirt.albedo_color.get_luminance() < Color("c9b8e0").get_luminance(), "suja e surrada aparece na figura")
	view.set_occupants([_occupant(7)])
	eq(actor.worn, {}, "sem o catálogo de roupa (outfit nulo): a camisa de sempre")
	view.free()


func test_the_same_outfit_again_does_not_touch_the_material() -> void:
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(3, Vector2i.ZERO, IDLE, ActionLabels.new())
	actor.apply_outfit(_outfit("work", "3d4f6b", 30, 80))
	actor._shirt.albedo_color = Color.MAGENTA # marca: reaplicar a mesma peça não repinta
	actor.apply_outfit(_outfit("work", "3d4f6b", 30, 80))
	eq(actor._shirt.albedo_color, Color.MAGENTA, "a mesma peça não refaz nada (o delta do interior repete o ocupante)")
	actor.free()


## No sandbox a casa é desenhada na rua: o corpo e quem mora com ele não são ocupantes do interior. A roupa chega pela ficha que o HUD já lê
## (a do corpo e a de cada pessoa da casa, junto com o balão).
func test_the_hud_dresses_the_street_figure_of_the_body_and_the_housemates_from_the_engine_sheet() -> void:
	var hud := PlayerHud.new()
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(4, Vector2i.ZERO, IDLE, ActionLabels.new())
	hud.actor_of = func(id: int) -> Node3D: return actor if id == 4 else null
	hud._balloon_for(4, {"currentAction": IDLE, "outfit": _outfit("work", "3d4f6b")})
	eq(actor._shirt.albedo_color, Color("3d4f6b"), "a roupa de trabalho da ficha pinta a figura da rua")
	hud._balloon_for(4, {"currentAction": IDLE, "outfit": _outfit("sleep", "c9b8e0")})
	eq(actor._shirt.albedo_color, Color("c9b8e0"), "trocou no guarda-roupa: a próxima leitura da ficha muda a peça")
	hud._balloon_for(4, {"currentAction": IDLE})
	eq(actor.worn, {}, "ficha sem roupa (mundo sem o catálogo): a camisa de sempre")
	hud.free()
	actor.free()


func test_vomiting_kneels_in_front_of_the_toilet_facing_it_and_medicine_drinks_at_the_sink() -> void:
	var home := _descriptors("home-life")
	var view := _view([[home.toilet, Vector2i(2, 2)]], [_occupant(7, null, "toilet", "toilet")])
	var actor = view.occupant_nodes[7]
	_settle(actor)
	var seat: Vector3 = actor.position
	var seat_yaw: float = actor.rotation.y
	view.set_occupants([_occupant(7, null, "toilet", "vomit")])
	_settle(actor)
	eq(actor.pose, "vomit", "o vômito tem pose própria, declarada pelo dado do uso")
	check(absf(wrapf(actor.rotation.y - seat_yaw - PI, -PI, PI)) < 0.05, "de frente para o vaso")
	var ahead := Vector3(sin(seat_yaw), 0, cos(seat_yaw))
	check((actor.position - seat).dot(ahead) > Grid.units(0.3), "ajoelhado diante do vaso, não sentado nele")
	check(absf(actor._rig._pelvis.position.y - UseMotion.kneel_hip(actor)) < 0.04, "de joelhos (%.3f)" % actor._rig._pelvis.position.y)
	check(actor._body.rotation.x > 0.7, "debruçado sobre o vaso")
	view.free()
	# o corpo do jogador: o motor manda a pose do uso (`busy.pose`) e o lugar; o cliente só desenha
	eq(UseMotion.for_kind("use:vomit"), "vomit", "o uso vomit do corpo conduzido também ajoelha")
	var body := NpcActor.new()
	tree.root.add_child(body)
	body.setup(5, Vector2i.ZERO, IDLE, ActionLabels.new())
	body.set_detail(true)
	body.set_use_motion(UseMotion.for_kind("use:vomit"))
	_settle(body)
	check(absf(body._rig._pelvis.position.y - UseMotion.kneel_hip(body)) < 0.04, "o corpo do jogador de joelhos (%.3f)" % body._rig._pelvis.position.y)
	body.free()
	var sink := _view([[home.sink, Vector2i(2, 2)]], [_occupant(8, null, "sink", "medicine")])
	var taker = sink.occupant_nodes[8]
	_settle(taker)
	eq(taker.pose, "drink", "tomar remédio na pia: o gole")
	sink.free()


func test_the_wardrobe_and_the_washer_have_models_and_the_washer_foams_while_washing() -> void:
	var clothes := _descriptors("clothes")
	for id in ["wardrobe", "washer"]:
		check(preload("res://Scenes/render/furniture_models.gd").supports(clothes[id]), "%s: modelo do cliente (não a caixa)" % id)
	eq(UseFx.kind_of(clothes.washer), UseFx.SUDS, "a máquina batendo faz espuma no visor")
	var view := _view([[clothes.washer, Vector2i(2, 2)]], [])
	var node: Node3D = view._piece_nodes[0]
	check(node.get_node("Body").get_child_count() > 8, "porta redonda, visor, botão e pés (%d partes)" % node.get_node("Body").get_child_count())
	view.set_in_use([{"piece": 0, "use": "laundry"}])
	eq(view.active_fx(), [UseFx.SUDS], "a espuma só enquanto o motor diz que alguém lava")
	view.free()


func test_the_sheet_shows_the_illness_the_symptoms_and_the_clothes_in_readable_portuguese() -> void:
	var lines := Panels.NpcDetailPanel.body_lines({
		"illness": {"profile": "flu", "name": "Gripe", "onsetMs": 0, "contagious": true, "sawDoctor": true, "sickNoteUntilMs": 86400000},
		"symptoms": [{"id": "fever", "name": "Febre", "intensity": 70}, {"id": "pain", "name": "Dor", "intensity": 12}],
		"outfit": {"kind": "home", "name": "Roupa de casa", "color": "7fa7c9", "dirt": 120, "condition": 20}})
	eq(lines, ["Doente: gripe · em tratamento · com atestado", "Sente: febre (forte), dor (leve)", "Veste: roupa de casa · suja, surrada"], "a ficha")
	eq(Panels.NpcDetailPanel.body_lines({"outfit": {"kind": "work", "name": "Roupa de trabalho", "dirt": 10, "condition": 95}}), ["Veste: roupa de trabalho"], "limpa e nova não diz nada")
	eq(Panels.NpcDetailPanel.body_lines({}), [], "sem o catálogo da casa: nenhuma linha")
	var panel := Panels.NpcDetailPanel.new()
	var text: String = panel._describe({"sex": 1, "illness": {"name": "Resfriado"}})
	check("Doente: resfriado" in text, "a ficha do inspetor traz a doença (%s)" % text)
	panel.free()


func test_the_career_panel_keeps_the_health_and_food_notices_newest_first() -> void:
	var view := {"notices": [
		{"id": 1, "kind": "salary", "text": "+72 salário"},
		{"id": 2, "kind": "ill-onset", "text": "Rafael ficou doente: gripe."},
		{"id": 3, "kind": "sick-call", "text": "Rafael avisou o trabalho que está doente e não vai hoje (com atestado: o dia é pago)."},
		{"id": 4, "kind": "ill-bought", "text": "Marina comprou 10 doses de remédio na loja do bairro (20 moedas)."},
		{"id": 5, "kind": "vomited", "text": "Rafael passou mal e correu para o banheiro: vomitou."},
		{"id": 6, "kind": "food-threw", "text": "Marina jogou fora 2 de Comida: estragou."}]}
	var lines := CareerPanel.health_lines(view)
	eq(lines.size(), CareerPanel.HEALTH_SHOWN, "os últimos cinco")
	eq(lines[0], "Marina jogou fora 2 de Comida: estragou.", "o mais novo primeiro")
	check(not "+72 salário" in lines, "só saúde e comida")
	var panel := CareerPanel.new()
	panel.set_career(view)
	var shown: Array = panel.home.find_children("*", "Label", true, false).map(func(c): return c.text)
	check("Saúde e comida da casa" in shown and "Rafael ficou doente: gripe." in shown, "o painel O mostra o bloco")
	panel.free()


func test_spoiled_food_the_trash_and_the_dark_fridge_show_in_the_house_from_the_engine_food() -> void:
	var home := _descriptors("home-life")
	var view := _view([[home.fridge, Vector2i(1, 1)], [home.sink, Vector2i(3, 1)], [home.table, Vector2i(5, 3)]], [])
	var fresh := {"items": [{"resource": 1, "name": "Comida", "units": 9, "fresh": 9, "passing": 0, "spoiled": 0}], "account": {"storage": "fridge"}}
	view.set_food(fresh, [], 100.0 * HOUR)
	var marks: Dictionary = view.food_marks()
	check(not marks.get("plate", false), "tudo fresco: nenhum prato")
	eq(marks.get("led_on"), true, "a geladeira com luz: o painel aceso")
	var spoiled := {"items": [{"resource": 1, "name": "Comida", "units": 9, "fresh": 6, "passing": 1, "spoiled": 2}], "account": {"storage": "room"}}
	var threw := [{"id": 9, "ms": 99.0 * HOUR, "kind": "food-threw", "text": "Marina jogou fora 2 de Comida: estragou."}]
	view.set_food(spoiled, threw, 100.0 * HOUR)
	marks = view.food_marks()
	check(marks.get("plate", false) and marks.get("flies", false), "o estragado: o prato com moscas")
	check(marks.get("trash", false), "jogou fora há 1 h: o saco de lixo ao lado da pia")
	eq(marks.get("led_on"), false, "comida no ambiente numa casa com geladeira: a geladeira apagada")
	check(marks.get("puddle", false), "e a poça do degelo")
	var plate: Node3D = view._food_nodes.plate
	check(plate.get_parent() == view._kind_nodes.table, "o prato na mesa")
	view.set_food(spoiled, threw, 130.0 * HOUR)
	check(not view.food_marks().get("trash", true), "um dia depois o lixo já saiu")
	var passing := {"items": [{"resource": 1, "name": "Comida", "units": 9, "fresh": 8, "passing": 1, "spoiled": 0}], "account": {"storage": "fridge"}}
	view.set_food(passing, [], 131.0 * HOUR)
	marks = view.food_marks()
	check(marks.get("plate", false) and not marks.get("flies", true), "passando: o prato sem moscas")
	var nodes_before := view.get_tree().get_node_count()
	view.set_food(passing, [], 131.0 * HOUR)
	eq(view.get_tree().get_node_count(), nodes_before, "o mesmo estado não cria nada")
	view.free()


func test_the_food_state_is_read_from_the_engine_view_and_nothing_without_it() -> void:
	var state := HomeFoodMarks.state_of({"items": [{"spoiled": 1, "passing": 0}], "account": {"storage": "room"}}, [], 1.0)
	eq([state.spoiled, state.fridge_off, state.trash, state.known], [1, true, false, true], "o estado lido do motor")
	eq(HomeFoodMarks.state_of(null, null, 0.0).known, false, "sem `food` (mundo sem o bloco): nada a desenhar")


## #316: quem está na rua (fora da casa em foco) se veste pelo `outfit` do observável, como os de dentro; o delta que não traz o observável não muda nada.
func test_the_street_figure_wears_the_outfit_of_the_observable_like_the_ones_inside() -> void:
	var city: Dictionary = Obs.city()
	var living: Dictionary = city.payload.livingState
	living.npcs[0].observable["outfit"] = _outfit("out", "b5523f", 120, 40)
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
	eq(ana.worn.get("kind"), "out", "a roupa de sair do observável")
	eq(ana._shirt.albedo_color, NpcLook.worn_cloth(Color("b5523f"), 120, 40), "pintada como a de dentro: a cor do dado, suja e gasta")
	eq(beto.worn, {}, "sem roupa no observável (mundo sem o catálogo): a camisa de sempre")
	eq(NpcLook.outfit_step(45), 50, "degraus de 10 como o motor (metade para cima)")
	eq(NpcLook.outfit_step(44), 40, "abaixo da metade, para baixo")
	renderer.free()


## #316: o varal da casa pela ficha — as peças que ainda secam, na cor de cada uma, ao lado da máquina; a que secou sai na hora do mundo.
func test_the_clothesline_hangs_what_the_engine_says_is_still_drying_next_to_the_washer() -> void:
	var clothes := _descriptors("clothes")
	var home := _descriptors("home-life")
	var view := _view([[clothes.washer, Vector2i(4, 1)], [home.sink, Vector2i(1, 1)]], [])
	view.set_clothesline(null, 10.0 * HOUR)
	eq(view.clothesline_shown(), 0, "nada secando: sem varal")
	check(view._line_rack == null, "nem cria o nó")
	var line := [{"owner": 1, "kind": "work", "name": "Roupa de trabalho", "color": "3d4f6b", "readyMs": 13.0 * HOUR},
		{"owner": 2, "kind": "sleep", "name": "Pijama", "color": "c9b8e0", "readyMs": 16.0 * HOUR}]
	view.set_clothesline(line, 10.0 * HOUR)
	eq(view.clothesline_shown(), 2, "as duas peças no varal")
	check(view._line_rack.get_parent() == view._kind_nodes.washer, "ao lado da máquina")
	var cloths: Array = view._line_rack.get_meta("cloths")
	eq((cloths[0].material_override as StandardMaterial3D).albedo_color, Color("3d4f6b"), "na cor da peça")
	view.set_clothesline(line, 14.0 * HOUR)
	eq(view.clothesline_shown(), 1, "a roupa de trabalho secou às 13 h: só o pijama (a chuva pôs a hora dele mais longe)")
	var nodes_before := view.get_tree().get_node_count()
	view.set_clothesline(line, 14.5 * HOUR)
	eq(view.get_tree().get_node_count(), nodes_before, "o mesmo varal não cria nada")
	view.set_clothesline(line, 17.0 * HOUR)
	eq(view.clothesline_shown(), 0, "tudo seco: o varal recolhido")
	view.free()
	var tight := _view([[clothes.washer, Vector2i(4, 1)], [home.sink, Vector2i(3, 1)], [home.fridge, Vector2i(5, 1)]], [])
	tight.set_clothesline(line, 10.0 * HOUR)
	var rack_box: AABB = tight._line_rack.global_transform * FurnitureModels.node_bounds(tight._line_rack)
	for kind in ["sink", "fridge", "washer"]:
		var piece: Node3D = tight._kind_nodes[kind]
		var own: AABB = piece.get_meta("food_bounds") if piece.has_meta("food_bounds") else FurnitureModels.node_bounds(piece) # a caixa da peça sem o varal (que vira filho dela)
		check(not (piece.global_transform * own).grow(-0.01).intersects(rack_box), "o varal não atravessa %s (vai ao lugar livre)" % kind)
	tight.free()
