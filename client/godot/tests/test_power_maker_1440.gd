extends "res://tests/test_base.gd"
## #1440: o criador visual de poderes: o cartão vira um poder, cada controle troca só o pedaço dele, o preço é o do motor, um poder de antes abre e salva igual, e tudo se
## alcança sem mouse. O dado é o do jogo (`scenarios/catalog/power-maker.json`), com os nomes como a API os manda.

const PowerEditor := preload("res://Scenes/creator/power_editor.gd")
const Model := preload("res://Scenes/creator/power_model.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const WorldEditor := preload("res://Scenes/world_editor.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")

const OLD := '{"Id":"Raio velho","Source":"uma tempestade","Effects":["combat.beam:raio:120:75.5","npc.mana:3"],"Mode":"Active","Costs":["energy.spend:9","carrier.health:1"],"Reliability":"Guaranteed","Cast":{"EffectId":"x","WindupMs":33,"DurationMs":1000,"CooldownMs":1234},"Manifestations":["faísca"],"Genetics":{"Mode":"Recessive","AlleleFrequency":0.05}}'

var weighed: Array = []
var blocked := {} ## o que o motor diz que não se soma
var priced := true


static func maker() -> Dictionary:
	return _camel(JSON.parse_string(FileAccess.get_file_as_string("res://../../scenarios/catalog/power-maker.json")).PowerMaker, "")


## Como o servidor manda: a primeira letra minúscula, menos dentro do que é JSON de cenário; e os campos que o dado omite.
static func _camel(node: Variant, at: String) -> Variant:
	if node is Array:
		return node.map(func(item): return _camel(item, at))
	if not node is Dictionary:
		return node
	var out := {}
	for key in node:
		var name := String(key)[0].to_lower() + String(key).substr(1)
		out[name] = node[key] if name in ["cast", "with", "energy", "genetics", "sound", "camera"] else _camel(node[key], name)
	if at == "controls":
		out.merge({"weight": 0.0, "measure": "", "field": "", "scale": 1.0})
	return out


func _editor(powers: Array = []) -> PowerEditor:
	weighed = []
	blocked = {}
	var transport := FakeTransport.new()
	transport.on("GET /creator/templates", {"status": 200, "body": []})
	transport.on("GET /authoring/extraordinary/primitives", {"status": 200, "body": {"primitives": [], "genetics": []}})
	transport.on("GET /creator/power-maker", {"status": 200, "body": {"maker": maker(), "ready": [{"id": "velho", "name": "Raio velho", "description": "", "from": "", "type": "ataque", "icon": "beam", "block": OLD}]}})
	transport.on("POST /creator/check", {"status": 200, "body": {"error": null}})
	transport.on("POST /creator/power-maker/weigh", func(path):
		weighed.append(JSON.parse_string(transport.bodies["POST " + path].back().block))
		return {"status": 200, "body": {"error": null, "errorAt": null, "summary": "Atira gelo.", "costs": ["7 de energia por uso"], "uses": 14, "price": {"energia": 7, "sono": 5} if priced else {}, "blocked": blocked, "parts": [{"says": {"forca": "mata em 9"}}]}})
	var api := ApiClient.new(transport)
	api.validate_shapes = false
	var editor := PowerEditor.new()
	tree.root.add_child(editor)
	await editor.setup(api, powers)
	return editor


func _card(id: String) -> Dictionary:
	return Model.by_id(maker().cards, id)


func test_every_card_dresses_a_power_the_game_can_draw_and_reads_back() -> void:
	var data := maker()
	for card in data.cards:
		var power := Model.make(data, card, "X")
		var found := Model.parts(data, power)
		eq(found.size(), 1, "um pedaço só em " + card.id)
		eq(found[0].card.id, card.id, "o cartão se reconhece")
		for control in card.controls:
			check(is_equal_approx(found[0].values[control.id], control.start), "%s/%s volta com o número de partida" % [card.id, control.id])
		if card.get("shapes") == null:
			continue
		for shape in card.shapes:
			for matter in data.matters:
				Model.dress(data, power, card, {"matter": matter.id, "shape": shape.id, "tone": "agudo", "from": "hands", "color": ""})
				if found[0].type != "":
					Model.set_type(power, found[0], String(matter.type))
				eq(Presentation.parse(power.Look).errors, [], "o jogo desenha %s/%s/%s" % [card.id, shape.id, matter.id])
				var now := Model.chosen(data, power, Model.parts(data, power)[0])
				eq([now.matter, now.shape], [matter.id, shape.id], "a escolha se lê do próprio poder (%s)" % card.id)


func test_a_control_changes_only_its_piece() -> void:
	var data := maker()
	var power := Model.make(data, _card("explodir"), "X")
	var part: Dictionary = Model.parts(data, power)[0]
	var id: String = power.Cast.EffectId
	Model.set_value(power, part, Model.by_id(part.card.controls, "raio"), 8.0)
	eq(power.Effects, ["combat.burst:calor:8:10:18"], "só o tamanho")
	check(is_equal_approx(power.Look.effects[0].scale, 3.6), "o desenho cresce com ele")
	check(power.Cast.EffectId != id and power.Cast.EffectId == power.Look.effects[0].id, "outro desenho, outro nome, e o uso aponta para ele")
	Model.set_value(power, part, Model.by_id(part.card.controls, "recarga"), 2.5)
	eq(int(power.Cast.CooldownMs), 2500, "a espera vai em ms")
	var heal := Model.make(data, _card("curar"), "X")
	var healing: Dictionary = Model.parts(data, heal)[0]
	Model.set_value(heal, healing, Model.by_id(healing.card.controls, "forca"), 33.0)
	eq(heal.Effects, ["npc.health:+33"], "o sinal fica")


func test_an_ice_ball_from_nothing() -> void:
	var editor: PowerEditor = await _editor()
	check(editor.cards.visible, "abre nos cartões")
	var ball: Button = editor.cards.grid.get_children().filter(func(b): return b.get_meta("card") == "atirar")[0]
	ball.pressed.emit()
	check(editor.tuning.visible, "escolhido, vai aos ajustes")
	eq(editor.powers[0].Id, "Bola de fogo", "já com um nome")
	Kit.find_button(editor.tuning, "Gelo").pressed.emit()
	eq(editor.powers[0].Id, "Bola de gelo", "o nome sugerido acompanha a matéria")
	eq(editor.powers[0].Effects, ["combat.projectile:frio:26:30:12"], "o dano também")
	await editor.check()
	eq(editor.powers[0].Costs, ["energy.spend:7"], "o preço é o do motor")
	eq(weighed.back().Costs, ["energy.spend:7"], "e o que se mostra é conferido já com ele")
	eq(editor.summary.text, "Atira gelo.", "a frase é a do motor")
	eq(editor.tuning.sliders["0/forca"].says.text, "mata em 9", "e o que o número quer dizer também")
	editor.tuning.sliders["0/forca"].slider.value = 30.0
	eq(editor.powers[0].Effects, ["combat.projectile:frio:26:30:30"], "o deslizante muda o poder")
	editor._rename("Nevasca")
	Kit.find_button(editor.tuning, "Fogo").pressed.emit()
	eq(editor.powers[0].Id, "Nevasca", "o nome que a pessoa deu fica")
	editor.undo()
	eq(editor.powers[0].Effects, ["combat.projectile:frio:26:30:30"], "desfazer volta uma mexida")
	await editor.check()
	var got: Array = []
	editor.done.connect(func(powers): got.append(powers))
	editor.finish()
	eq(got.size(), 1, "salva")
	editor.free()


func test_a_power_from_before_opens_and_is_saved_the_same() -> void:
	var editor: PowerEditor = await _editor([JSON.parse_string(OLD)])
	check(editor.tuning.visible, "vai direto aos ajustes")
	for tab in editor.tuning.TABS:
		editor.tuning.open(tab[0])
	await editor.check()
	eq(WorldEditor.emit(editor.powers[0]), OLD, "olhar cada aba não muda uma letra")
	var row: Dictionary = editor.tuning.sliders["0/alcance"]
	eq(row.slider.value, 120.0, "o que passa da régua aparece como é")
	eq(editor.tuning.sliders["0/forca"].slider.value, 75.5, "e o quebrado também")
	row.slider.value = 50.0
	eq(editor.powers[0].Effects, ["combat.beam:raio:50:75.5", "npc.mana:3"], "mexer num número deixa o resto")
	await editor.check()
	eq(editor.powers[0].Costs, ["energy.spend:9", "carrier.health:1"], "quem cobra mais de uma coisa não tem o preço trocado calado")
	editor.free()


func test_copy_duplicate_and_a_second_effect() -> void:
	var editor: PowerEditor = await _editor()
	editor.cards.open(true)
	editor.cards.shelf.get_child(0).pressed.emit()
	eq(editor.powers.size(), 1, "copiar ocupa o lugar do rascunho")
	eq(editor.powers[0].Effects[0], "combat.beam:raio:120:75.5", "com os números do pronto")
	editor.duplicate_power()
	eq(editor.powers.map(func(p): return p.Id), ["Raio velho", "Raio velho 2"], "a cópia tem outro nome")
	editor.remove_power()
	editor._pick_card(_card("prender"))
	blocked = {"saltar": "Este precisa de um lugar.", "forte": "Este vale o tempo todo."}
	Kit.find_button(editor.tuning, "+ Somar outro efeito").pressed.emit()
	await tree.process_frame
	var cards: Array = editor.cards.grid.get_children()
	eq(cards.filter(func(b): return b.disabled).map(func(b): return b.get_meta("card")), ["saltar", "forte"], "só se soma o que o motor aceita")
	check(cards[-1].disabled and cards[-2].disabled, "o que não dá fica no fim")
	check("Este precisa de um lugar." in Kit.all_text(cards[-2]), "e diz por quê")
	editor._pick_card(_card("curar"))
	eq(editor.powers[0].Effects, ["combat.grab:12:6000", "npc.health:+20"], "os dois efeitos no mesmo poder")
	check(editor.tuning.sliders.has("1/forca") and not editor.tuning.sliders.has("1/recarga"), "a espera é uma só")
	editor.free()


## Quem copia um poder que faz algo desconhecido da conta e troca a moeda não fica com ele de graça.
func test_a_price_the_screen_cannot_know_stays_as_it_came() -> void:
	var travel := OLD.replace('"energy.spend:9","carrier.health:1"', '"energy.spend:9"')
	priced = false
	var editor: PowerEditor = await _editor([JSON.parse_string(travel)])
	editor.tuning.open("forca")
	editor.tuning.sliders["0/alcance"].slider.value = 50.0
	await editor.check()
	eq(editor.powers[0].Costs, ["energy.spend:9"], "mexer no que se conhece não apaga o custo")
	editor.tuning.open("preco")
	check(Kit.find_button(editor.tuning._page("preco"), "Sono") == null, "a moeda não se troca aqui")
	check("fica como veio" in Kit.all_text(editor.tuning._page("preco")), "e a tela diz por quê")
	editor.free()
	priced = true


func test_a_refusal_shows_beside_what_caused_it() -> void:
	var editor: PowerEditor = await _editor()
	editor._pick_card(_card("atirar"))
	editor.tuning.refuse("Look", "Look.effects[0].kind: não serve")
	check("(!)" in editor.tuning.buttons.aparencia.text, "a aba avisa")
	check(editor.tuning._errors.aparencia.visible and not editor.tuning._errors.forca.visible, "o motivo está nela")
	editor.tuning.refuse("", "")
	check(not "(!)" in editor.tuning.buttons.aparencia.text, "e some quando se conserta")
	editor.free()


func test_everything_is_reached_without_a_mouse() -> void:
	var editor: PowerEditor = await _editor()
	check(editor.is_ancestor_of(editor.get_viewport().gui_get_focus_owner()), "abre com um cartão em foco")
	for button in editor.cards.grid.get_children():
		eq(button.focus_mode, Control.FOCUS_ALL, "todo cartão recebe o foco")
	editor._pick_card(_card("atirar"))
	var tab: String = editor.tuning.tab
	var event := InputEventJoypadButton.new()
	event.button_index = JOY_BUTTON_RIGHT_SHOULDER
	event.pressed = true
	editor._unhandled_input(event)
	check(editor.tuning.tab != tab, "RB troca de aba")
	editor.tuning.open("aparencia")
	var chip: Button = editor.tuning._page("aparencia").find_children("*", "Button", true, false)[1] # abrir a aba refaz os botões dela
	chip.grab_focus()
	var key: String = chip.get_meta("key")
	chip.pressed.emit()
	eq(String(editor.get_viewport().gui_get_focus_owner().get_meta("key", "")), key, "a escolha feita não perde o foco")
	editor.free()


func test_the_preview_uses_the_numbers_of_the_power() -> void:
	var editor: PowerEditor = await _editor()
	editor._pick_card(_card("atirar"))
	var view = editor.preview
	for _i in 260:
		view._process(1.0 / 60.0)
		if view.uses > 0:
			break
	eq(view.health, 88.0, "o alvo perde o dano do poder")
	eq(view.layer.catalog.effects.keys(), [editor.powers[0].Cast.EffectId], "e se vê o desenho dele")
	editor.free()


## "Experimentar": anda-se até o alvo, o poder só pega de perto o bastante, só de novo depois da recarga, e nada acontece sem apertar.
func test_the_power_is_tried_in_your_own_hands() -> void:
	var editor: PowerEditor = await _editor()
	editor._pick_card(_card("atirar"))
	editor.powers[0].Cast.CooldownMs = 3000
	editor.preview.show_power(editor.powers[0], editor._seen(editor.powers[0]))
	var view = editor.preview
	view.part.values.alcance = 4.0
	editor.try_button.pressed.emit()
	var pass_time := func(seconds: float) -> void:
		for _i in int(seconds * 60.0):
			view._process(1.0 / 60.0)
	pass_time.call(6.0)
	eq([view.hands, view.uses], [true, 0], "ninguém usa por você")
	view.use()
	check(view.note.text.begins_with("Longe demais"), "de longe o motivo aparece: " + view.note.text)
	view.steer = 1.0
	pass_time.call(1.0)
	view.steer = 0.0
	view.use()
	pass_time.call(1.5)
	eq([view.uses, view.health], [1, 88.0], "de perto o alvo perde o dano do poder")
	view.use()
	pass_time.call(0.2)
	check(view.uses == 1 and view.note.text.begins_with("Recarregando"), "a recarga vale: " + view.note.text)
	pass_time.call(2.0)
	view.use()
	pass_time.call(1.5)
	eq(view.uses, 2, "e depois dela, de novo")
	var out := InputEventAction.new()
	out.action = "ui_cancel"
	out.pressed = true
	view._gui_input(out)
	check(not view.hands and not view._help.visible, "Esc devolve a prévia")
	editor.free()


## Quem usa e quem recebe aparecem inteiros, na janela pequena e na larga.
func test_the_preview_shows_who_uses_it_and_the_target() -> void:
	var editor: PowerEditor = await _editor()
	for card in ["atirar", "curar", "correr"]:
		editor._pick_card(_card(card))
		var view = editor.preview
		for shape in [Vector2(570, 460), Vector2(1160, 690)]:
			view.size = shape
			view._frame()
			var half: float = tan(deg_to_rad(view.FOV * 0.5)) * shape.x / shape.y
			for actor in [view.caster, view.foe] if view.foe.visible else [view.caster]:
				var seen: Vector3 = view._camera.global_transform.affine_inverse() * actor.global_position
				check(absf(seen.x / -seen.z) < half * 0.95, "%s em %s: %s" % [card, shape, seen])
	editor.free()
