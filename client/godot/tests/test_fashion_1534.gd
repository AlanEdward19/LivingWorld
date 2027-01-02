extends "res://tests/test_base.gd"
## #1534: as peças de hoje no corpo (o corte, a cor, a estampa, o chapéu e a perna de fora), e a tela da loja e do guarda-roupa.

const Fashion := preload("res://Scenes/fashion_look.gd")
const Panel_ := preload("res://Scenes/fashion_panel.gd")
const Mirror := preload("res://Scenes/fashion_mirror.gd")
const Hud := preload("res://Scenes/player_hud.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const From := preload("res://Scenes/people/person_from_npc.gd")
const Form := preload("res://Scenes/people/person_form.gd")
const PersonMesh := preload("res://Scenes/people/person_mesh.gd")
const SHIRT := {"slot": "top", "shape": "shirt", "name": "Camisa", "color": "c9d6e4", "print": "checks"}
const JEANS := {"slot": "bottom", "shape": "jeans", "name": "Calça jeans", "color": "2f4a70"}
const SKIRT := {"slot": "bottom", "shape": "skirt", "name": "Saia", "color": "7a2f33", "print": "floral"}
const DRESS := {"slot": "full", "shape": "dress", "name": "Vestido", "color": "2f5d8a"}
const CAP := {"slot": "head", "shape": "cap", "name": "Boné", "color": "31527a"}
const SHOES := {"slot": "feet", "shape": "shoes", "name": "Sapato", "color": "2b2420"}
const JACKET := {"slot": "over", "shape": "jacket", "name": "Jaqueta", "color": "4a6a8f"}


func _actor(parts: Array, outer: Array = [], sex := "Female") -> Node3D:
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(7, Vector2i.ZERO, 5, ActionLabels.new(), {})
	actor.apply_observable({"stage": "Adult", "age": 30, "sex": sex, "height_cm": 168, "profession_name": "Guarda"})
	actor.apply_outfit(_outfit(parts, outer))
	return actor


func _outfit(parts: Array, outer: Array = []) -> Dictionary:
	var out := {"kind": "out", "color": parts[0].color, "dirt": 0, "condition": 100, "parts": parts}
	if not outer.is_empty():
		out["outer"] = {"kind": "cold", "color": outer[0].color, "dirt": 0, "condition": 100, "parts": outer}
	return out


func test_every_piece_of_the_catalog_has_a_cut() -> void:
	var catalog: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://../../scenarios/catalog/fashion.json"))
	for piece in catalog.Clothes.fashion.pieces:
		var shape := String(piece.shape)
		var known: bool = {"full": Fashion.FULLS.has(shape), "top": Fashion.TOPS.has(shape), "over": Fashion.TOPS.has(shape), "head": Fashion.HATS.has(shape)}.get(String(piece.slot), true)
		check(known, "o corte %s de %s tem desenho" % [shape, piece.id])
		for drawn in piece.get("prints", []):
			check(Fashion.PRINTS.has(drawn) or drawn in ["logo", "badge"], "a estampa %s tem desenho" % drawn)


func test_without_parts_the_body_dresses_as_always() -> void:
	eq(Fashion.of([]), {}, "roupa sem peças: nada muda")
	var base := {"outfit": "tunic", "skirt": true}
	eq(Fashion.style(base, {}), base, "o estilo da época fica")


func test_pieces_change_cut_colors_and_hat() -> void:
	var actor := _actor([SHIRT, JEANS, SHOES, CAP])
	eq(actor._style.outfit, "shirt", "a camisa dá o corte")
	eq(actor._pants_color, Color("2f4a70"), "a calça tem a cor da peça")
	eq(String(actor._hat.get_meta("kind")), "cap", "o boné vence o chapéu do ofício")
	var wear: Dictionary = From.of(actor).wear
	eq([wear.top, wear.hat, wear.visor, wear.print], ["shirt", "felt", true, 2.0], "a pessoa de perto veste o mesmo, com a aba e o xadrez")
	actor.apply_outfit(_outfit([DRESS, SHOES]))
	eq([actor._style.skirt, actor._hat], [true, null], "trocou: vestido, sem chapéu")
	eq(From.of(actor).wear.hem, Fashion.KNEE, "a barra no joelho")
	actor.apply_outfit(_outfit([SHIRT, SKIRT], [JACKET]))
	wear = From.of(actor).wear
	eq([wear.top, wear.front, wear.print], ["dress", Fashion.ZIP, -4.0], "jaqueta sobre saia: o zíper em cima e a flor só na saia")
	eq(actor._style.skirt_color, Color("7a2f33"), "a saia tem a cor dela, não a da camisa")
	actor.free()


func test_the_knee_skirt_ends_at_the_knee_and_the_legs_are_skin() -> void:
	var actor := _actor([DRESS, SHOES])
	var form: Dictionary = Form.of(From.of(actor))
	var built := PersonMesh.build(form, 1).body as Dictionary
	eq(built.spot.size(), built.p.size(), "cada ponto sabe o seu lugar no corpo parado")
	var low := INF
	for i in built.p.size():
		if int(built.c[i].r * 16.0 + 0.5) == 3:
			low = minf(low, built.p[i].y)
	check(low >= Fashion.KNEE - 0.001, "nada do vestido passa da barra (%.3f)" % low)
	check(form.paint.leather_tone.a > 1.0, "a perna sob o vestido é pele")
	actor.free()


func test_old_clothes_build_the_same_body() -> void:
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(7, Vector2i.ZERO, 5, ActionLabels.new(), {})
	actor.apply_observable({"stage": "Adult", "age": 30, "sex": "Female", "height_cm": 168, "profession_name": "Lavrador"})
	var form: Dictionary = Form.of(From.of(actor))
	var built := PersonMesh.build(form, 1).body as Dictionary
	check(built.spot.is_empty(), "túnica de aldeia: nenhum dado a mais na malha")
	eq([form.paint.shoe_tone.a, form.paint.leather_tone.a, form.paint.eye_tone.a, form.paint.hat_tone.a], [0.0, 0.0, 0.0, 0.0], "e nenhum desenho de hoje")
	actor.free()


func test_trying_on_swaps_like_the_engine() -> void:
	eq(Mirror.mixed([SHIRT, JEANS, SHOES], DRESS), [DRESS, SHOES], "o vestido tira a camisa e a calça")
	eq(Mirror.mixed([DRESS, SHOES], SHIRT), [SHIRT, SHOES], "a camisa tira o vestido")
	eq(Mirror.mixed([SHIRT, JEANS], CAP), [SHIRT, JEANS, CAP], "o boné entra sem tirar nada")


func _offer(place: String, money := 50) -> Dictionary:
	return {"kind": "fashion", "id": 3, "label": "Loja de roupas", "verbs": [], "resources": [], "fashion": {"place": place, "name": "Loja de roupas", "money": money,
		"racks": [SHIRT.merged({"verb": "buy:a", "size": "M", "price": 40, "condition": 100}), DRESS.merged({"verb": "buy:b", "size": "M", "price": 90, "condition": 55})],
		"spare": [CAP.merged({"verb": "swap:1", "size": "U", "price": 0, "condition": 100, "return": "return:1"})],
		"outfits": [{"verb": "wear:2", "name": "Roupa de sair", "parts": [DRESS], "condition": 80, "worn": false, "clean": true}]}}


func test_the_store_screen_sells_tries_and_returns() -> void:
	var actor := _actor([SHIRT, JEANS, SHOES])
	var panel := Panel_.new()
	tree.root.add_child(panel)
	panel.open(_offer("store"), actor)
	var by_verb := {}
	for node in panel.list.find_children("*", "Button", true, false):
		by_verb[String(node.get_meta("verb"))] = node
	eq(by_verb.keys(), ["buy:a", "buy:b", "swap:1", "return:1"], "a loja vende, veste e devolve; conjuntos só em casa")
	check(not by_verb["buy:a"].disabled and by_verb["buy:b"].disabled, "sem dinheiro não compra")
	var asked := []
	panel.wanted.connect(func(id: int, verb: String): asked.append([id, verb]))
	by_verb["buy:a"].pressed.emit()
	eq(asked, [[3, "buy:a"]], "pede ao motor o verbo que ele ofereceu")
	by_verb["buy:b"].mouse_entered.emit()
	eq(panel.mirror.actor._style.skirt, true, "passar por cima prova no espelho")
	eq(actor._style.skirt, false, "e não veste o corpo do mundo")
	panel.fill(_offer("home"))
	check(panel.list.find_children("*", "Button", true, false).any(func(b): return b.get_meta("verb") == "wear:2"), "em casa os conjuntos aparecem")
	panel.close()
	panel.free()
	actor.free()


func test_the_wheel_opens_the_store_with_one_line() -> void:
	var entries: Array = Hud.menu_entries([_offer("store")])
	eq(entries.size(), 1, "uma linha só, não uma por peça")
	eq(entries[0].verb, "fashion_open", "abre a tela")


func test_the_magic_robe_covers_the_modern_clothes_and_bed_takes_it_off() -> void:
	var Garb := preload("res://Scenes/people/mage_garb.gd")
	var actor := _actor([DRESS, SHOES])
	check(float(From.of(actor).wear.bare) > 0.0, "de vestido a perna aparece")
	Garb.tell(actor, {"garb": Garb.read({"cloth": "1d1b24", "trim": "a8321f", "hat": "pointed", "cape": true})})
	var wear: Dictionary = From.of(actor).wear
	check(not wear.has("bare") and not wear.has("print"), "a veste cobre a perna e a estampa")
	check("cape" in wear.extra, "a capa por cima")
	Garb.tell(actor, {})
	check(float(From.of(actor).wear.bare) > 0.0, "sem a veste, o vestido volta")
	actor.free()
