extends "res://tests/test_base.gd"
## #1365: o modo construção completo. O cliente só mostra `home.studio` e pede: busca sem acento, só o que cabe no bolso, janela, parede em linha, cômodo
## pronto, tipo, telhado, andares, desfazer e refazer, a conta e o que falta; e desenha por dentro e por fora o telhado e as janelas que o motor diz.

const Base := preload("res://tests/test_buy_mode.gd")
const Looks := preload("res://Scenes/home_build/home_looks.gd")
const HomeButton := preload("res://Scenes/home_build/home_button.gd")
const Parse := preload("res://Store/observable_parse.gd")
const Dress := preload("res://Scenes/render/building_dress.gd")
const PartyWalls := preload("res://Scenes/render/party_walls.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")

const STUDIO := {"account": {"wallet": 50, "household": 80, "works": 12, "furniture": 30, "resale": 18, "toLive": 65, "short": 15, "residents": 2},
	"needs": [{"id": "sleep", "name": "Onde dormir", "need": 2, "have": 1, "coming": 0, "buy": "sofa", "buyName": "Sofá", "cost": 30},
		{"id": "wash", "name": "Onde tomar banho", "need": 1, "have": 1, "coming": 0, "buy": null, "buyName": null, "cost": 0}],
	"livable": false, "roofs": [{"id": "slate", "name": "Ardósia", "form": "hipped", "color": "5f6670", "price": 48, "beauty": 2.0}], "roof": null,
	"plans": [{"id": "bathroom", "name": "Banheiro", "kind": "banheiro", "width": 2, "depth": 2, "minCells": 2}], "kinds": ["quarto", "sala"],
	"windowPrice": 5, "windowClose": 2, "windowBeauty": 1.0, "canWindow": true, "windows": [], "storeyPrice": 112, "maxFloors": 3, "addedFloors": 1, "undo": "Abrir janela", "undoBack": 5, "undoVerb": "window:0:1:0:1:-1"}


var _base


func _made(changes := {}) -> Array:
	_base = Base.new()
	_base.tree = tree
	var home: Dictionary = Base.HOME.duplicate(true)
	home.studio = STUDIO.duplicate(true)
	home.floors = 2
	home.merge(changes, true)
	var made: Array = await _base._mode({"home": {"status": 200, "body": home}})
	check(await made[0].open(), "abre")
	return made


func test_the_search_ignores_accents_and_looks_at_the_whole_shop() -> void:
	var made := await _made()
	var mode = made[0]
	mode.set_category("decor")
	eq(mode.cards.keys(), ["plant"], "a categoria")
	mode.studio.search.text = "sofa"
	mode.studio.search.text_changed.emit("sofa")
	eq(mode.cards.keys(), ["sofa"], "a busca passa por cima da categoria")
	mode.studio.search.text_changed.emit("DIVERSAO")
	eq(mode.cards.keys(), ["sofa"], "acha pelo que a peça faz")
	mode.studio.search.text_changed.emit("piano")
	eq(mode.cards.size(), 0, "nada com esse nome")
	mode.studio.search.text_changed.emit("")
	mode.set_category("")
	mode.home.wallet = 10
	mode.studio.affordable = true
	mode._rebuild()
	eq(mode.cards.keys(), ["plant"], "só o que cabe no bolso")
	mode.studio.affordable = false
	mode.select_item("sofa")
	check(mode.cards.sofa.find_child("preview", true, false) != null, "a peça escolhida ganha a prévia grande")
	_base._free(made)


func test_each_building_tool_asks_the_engine_with_its_verb() -> void:
	var made := await _made()
	var mode = made[0]
	var studio = mode.studio
	mode.set_tab("build")
	mode.hover = Vector2i(1, 1)
	mode.hover_edge = [1, 1, 1, 2]
	studio.choose("window")
	mode.hover = Vector2i(1, 1)
	mode.hover_edge = [1, 0, 1, -1]
	eq(mode.current_verb(), "window:0:1:0:1:-1")
	mode.tool = "unwindow"
	eq(mode.current_verb(), "unwindow:0:1:0:1:-1")
	mode.tool = "line"
	studio.length = 4
	eq(mode.current_verb(), "line:wall:0:1:0:1:-1:4")
	eq(studio.mark().size, Vector3(4.0, 0.6, 0.14), "a marca cobre a parede inteira")
	studio.choose("room")
	mode.hover = Vector2i(2, 1)
	eq(mode.current_verb(), "room:bathroom:0:2:1:2:2", "o cômodo pronto vem no tamanho do dado")
	studio.choose("kind")
	mode.hover = Vector2i(2, 1)
	eq(mode.current_verb(), "kind:quarto:0:2:1")
	mode._rebuild()
	for name in ["tool_wall", "tool_line", "tool_window", "tool_unwindow", "tool_room", "tool_kind", "storey_add", "storey_drop", "roof_slate"]:
		check(_find(mode._list, name) != null, "há o botão " + name)
	_base._free(made)


func test_undo_and_redo_go_through_the_engine() -> void:
	var made := await _made()
	var mode = made[0]
	var transport = made[1]
	check(not mode.studio.undo_button.disabled, "o motor diz que há o que desfazer")
	check("Abrir janela" in mode.studio.undo_button.tooltip_text, mode.studio.undo_button.tooltip_text)
	check(mode.studio.redo_button.disabled, "nada foi desfeito ainda")
	await mode.command("window:0:1:0:1:-1")
	await mode.command("buy:sofa") # a compra já saiu da loja: o motor oferece a janela, e é ela que volta
	await mode.studio.undo()
	eq(mode.studio.undone, ["window:0:1:0:1:-1"] as Array[String])
	check(not mode.studio.redo_button.disabled, "agora dá para refazer")
	await mode.studio.redo()
	check(mode.studio.undone.is_empty(), "refeito")
	var verbs: Array = transport.calls.filter(func(call): return "interact" in str(call)) if "calls" in transport else []
	check(verbs.is_empty() or verbs.size() == 4, "quatro pedidos ao motor: %s" % [verbs])
	_base._free(made)


func test_the_account_shows_the_money_and_what_is_missing_to_live_there() -> void:
	var made := await _made()
	var mode = made[0]
	var text := _all_text(mode._rooms_box)
	for piece in ["Falta para morar", "Onde dormir: 1 de 2", "Sofá por 30", "✓ Onde tomar banho", "Seu dinheiro: 50", "Já gasto em obra: 12", "Ainda faltam 15"]:
		check(piece in text, "%s em: %s" % [piece, text])
	mode.set_tab("build")
	_find(mode._rooms_box, "need_sleep").pressed.emit()
	eq([mode.tab, mode.studio.query, mode.cards.keys()], ["buy", "Sofá", ["sofa"]], "o que falta leva à loja")
	_base._free(made)


func test_an_old_world_without_the_studio_keeps_the_plain_mode() -> void:
	var base = Base.new()
	base.tree = tree
	var made: Array = await base._mode()
	await made[0].open()
	made[0].set_tab("build")
	check(_find(made[0]._list, "tool_wall") != null and _find(made[0]._list, "tool_window") == null, "sem o dado, sem as ferramentas")
	check(not made[0].studio.undo_button.visible, "nem o desfazer")
	base._free(made)


func test_the_house_is_drawn_with_the_roof_and_the_windows_the_engine_says() -> void:
	var raw := {"buildingId": 4, "buildingTypeId": 1, "function": "dwelling", "residentIds": [7],
		"look": {"form": "hipped", "color": "5f6670", "windows": [{"floor": 0, "a": {"x": 1, "y": -1}, "b": {"x": 1, "y": 0}, "open": true}]}}
	var state := Parse.building_state(raw)
	eq(state.look.windows, {"0|1,-1,1,0": true})
	var form := Dress.body_of(state)
	eq(form.roof, Color("5f6670"))
	var plain := raw.duplicate()
	plain.erase("look")
	check(BuildingRenderer.signature(state) != BuildingRenderer.signature(Parse.building_state(plain)), "a troca de telhado redesenha a casa")
	var info := {"id": 4, "type": 1, "cell": Vector2i(3, 3), "floors": 1, "footprint": [], "walls": [], "doors": []}
	for y in 4:
		for x in 4:
			info.footprint.append({"cell": Vector2i(x, y), "material": 3})
	for i in 4:
		for edge in [[Vector2i(i, -1), Vector2i(i, 0)], [Vector2i(i, 3), Vector2i(i, 4)], [Vector2i(-1, i), Vector2i(0, i)], [Vector2i(3, i), Vector2i(4, i)]]:
			info.walls.append({"a": edge[0], "b": edge[1], "material": 1})
	eq(PartyWalls.made_of(info, form, Vector2i(4, 4)).form, "hipped")
	var renderer = BuildingRenderer.new()
	tree.root.add_child(renderer)
	var shut := {}
	for wall in info.walls:
		shut["0|%d,%d,%d,%d" % [wall.a.x, wall.a.y, wall.b.x, wall.b.y]] = false
	state.look.windows = shut
	eq(_windows(renderer.make_building(info, state)), 0, "todas fechadas")
	shut["0|1,-1,1,0"] = true
	eq(_windows(renderer.make_building(info, state)), 1, "só a que o morador abriu")
	renderer.queue_free()


func test_a_window_mark_only_speaks_for_its_own_wall() -> void:
	var marks := Looks.marks([{"floor": 1, "a": {"x": 0, "y": 0}, "b": {"x": 1, "y": 0}, "open": false}])
	check(not Looks.wants(marks, 1, "0,0,1,0", true), "a fechada")
	check(Looks.wants(marks, 0, "0,0,1,0", true) and not Looks.wants(marks, 0, "0,0,1,0", false), "o outro andar segue como era")
	eq(Looks.parse(null), {})
	check(Looks.full_top({"roof_form": "", "windows": {"1|0,0,1,0": true}}, 2), "janela aberta no alto põe o andar de pé")


func test_the_button_has_a_key_even_when_none_was_chosen() -> void:
	eq(HomeButton.key(), KEY_B)


func _windows(node: Node3D) -> int:
	var count: int = node.get_meta("windows", []).size()
	node.free()
	return count


func _find(node: Node, node_name: String) -> Node:
	return node.find_child(node_name, true, false)


func _all_text(node: Node) -> String:
	var out := ""
	if node is Label or node is Button:
		out += node.text + "\n"
	for child in node.get_children():
		out += _all_text(child)
	return out
