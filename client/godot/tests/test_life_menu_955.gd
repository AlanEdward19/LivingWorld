extends "res://tests/test_base.gd"
## #955, #1187: as propostas da vida na roda e nos avisos, e o personagem próprio que espera a ordem, ditos na tela.

const LifeMenu := preload("res://Scenes/life_menu.gd")
const Hud := preload("res://Scenes/player_hud.gd")
const Frame := preload("res://Scenes/player_frame.gd")
const VIEW := {"id": 4, "kind": "marriage", "text": "Rita quer casar com você.", "change": "Vocês passam a morar juntos.",
	"deadline": "Faltam 40 dias; sem resposta no prazo, vale a recusa.", "untilMs": 1, "later": false}
const ANSWERS := [{"id": "accept", "name": "Aceitar"}, {"id": "decline", "name": "Recusar"}, {"id": "later", "name": "Ver depois"}]


func _offers() -> Array:
	return [{"kind": "proposal", "id": 4, "label": VIEW.text, "verbs": ["accept", "decline", "later"], "resources": [], "uses": ANSWERS, "proposal": VIEW},
		{"kind": "life", "id": 9, "label": "Rita", "verbs": ["court"], "resources": [], "uses": [{"id": "court", "name": "Pedir em namoro"}]},
		{"kind": "life", "id": -1, "label": "Sua vida", "verbs": ["house-price"], "resources": [], "uses": [{"id": "house-price", "name": "Ver quanto custa uma casa"}]},
		{"kind": "water", "id": 2, "label": "", "verbs": ["drink"], "resources": []}]


func test_life_never_takes_the_place_of_the_main_action_and_everything_is_in_the_wheel() -> void:
	var list: Array = Hud.menu_entries(_offers())
	eq(String(list[0].verb), "drink")
	eq(list.map(func(e): return String(e.text)).slice(1), ["Rita: pedir ▸", "Sua vida (1 proposta) ▸"])
	var own: Array = LifeMenu.entries(list[2])
	eq(own.map(func(e): return String(e.text)), ["Rita quer casar com você. ▸", "Ver quanto custa uma casa"])
	var asked: Array = LifeMenu.entries(own[0])
	check(String(asked[0].text).contains("morar juntos"), "diz o que muda antes de responder")
	check(String(asked[1].text).contains("vale a recusa"), "diz o prazo e o que o silêncio faz")
	eq(asked.slice(2).map(func(e): return [e.kind, e.id, e.verb]), [["proposal", 4, "accept"], ["proposal", 4, "decline"], ["proposal", 4, "later"]])
	eq(LifeMenu.entries(list[1]).map(func(e): return [e.kind, e.id, e.verb]), [["life", 9, "court"]])


## #1505: na plataforma, o trem é a ação do E; o resto da vida continua no fim da roda, sem ele repetido.
func test_on_the_platform_the_train_comes_first_and_not_inside_the_own_life() -> void:
	var train := {"id": "rail:trem-bala:2", "name": "Trem-bala até Pedra-Chave (sai em 12 s, 3 moedas)"}
	var offers := _offers().slice(1)
	offers[1] = offers[1].merged({"uses": [train] + offers[1].uses}, true)
	var list: Array = Hud.menu_entries(offers)
	eq([list[0].text, list[0].kind, list[0].id, list[0].verb], [train.name, "life", -1, train.id])
	eq(LifeMenu.entries(list[-1]).map(func(e): return String(e.verb)), ["house-price"])
	eq(Hud.menu_entries([offers[1].merged({"uses": [train]}, true)]).size(), 1)


func test_a_new_proposal_is_said_once_with_the_deadline() -> void:
	var said := LifeMenu.notices([VIEW], "P")
	check(String(said[4]).contains("P: responder") and String(said[4]).contains("40 dias"), str(said))
	eq(LifeMenu.notices([VIEW.merged({"later": true}, true)], "P"), {})
	eq(LifeMenu.notices(null, "P"), {})


func test_the_own_character_says_it_waits_and_why_time_stopped() -> void:
	var hud = Hud.new()
	hud.is_active = true
	var said: Array = []
	var held: Array = []
	var gone: Array = []
	hud.warning.connect(func(t): said.append(t))
	hud.held_warning.connect(func(t): held.append(t))
	hud.warning_gone.connect(func(t): gone.append(t))
	hud._note_own_care(false, false)
	hud._note_own_care(false, true)
	hud._note_own_care(false, true)
	eq(said.size(), 1)
	check(String(said[0]).contains("só faz o que você manda"), str(said))
	eq(held, [Hud.HELD_TEXT + Hud.HELD_WHY + Hud.HELD_THEN])
	eq(hud.free_will, false)
	hud._note_own_care(true, false)
	eq(gone, [Hud.HELD_TEXT])
	eq(hud.free_will, true)
	hud._dangers = {"cold": "A noite vai esfriar.", "thirst": "Perigo: você está morrendo de sede. Beba água já."}
	hud._note_own_care(false, true)
	check(String(held[-1]).begins_with(Hud.HELD_TEXT) and String(held[-1]).contains("morrendo de sede"), "o aviso diz o perigo que parou o tempo: %s" % str(held))
	hud.free()
	var frame = Frame.new()
	frame.set_free_will(false, true)
	check(frame.will_label.text.contains("espera a sua ordem"), frame.will_label.text)
	frame.set_free_will(false)
	check(frame.will_label.text.contains("Livre-arbítrio"), "o corpo possuído segue como era")
	frame.free()


class NothingInReach extends RefCounted:
	func player_reach(_player: String) -> Dictionary:
		return {"ok": true, "status": 200, "body": {"offers": []}}


## O item do menu nunca fica mudo: sem proposta nem pedido possível, diz isso.
func test_with_nothing_to_ask_the_life_menu_says_so() -> void:
	var hud = Hud.new()
	hud.api = NothingInReach.new()
	hud.is_active = true
	var said: Array = []
	hud.warning.connect(func(t): said.append(t))
	await hud.open_life()
	eq(said, [Hud.LIFE_EMPTY])
	hud.free()
