extends "res://tests/test_base.gd"
## #1444: a tela de objetivos: o domínio do poder em "Minha história", o que a vida pede na aba Vida e o objetivo que o jogador fixa na linha da tela.
## Tudo o que se lê vem do motor; o cliente só escolhe a ordem.

const GoalsPanel := preload("res://Scenes/goals_panel.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const PowerCard := preload("res://Scenes/power_card.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const PersonWindow := preload("res://Scenes/person_window.gd")

const HUNGER := {"kind": "need.hunger", "reason": "Você está com fome", "urgency": 85, "step": null}
const WORK := {"kind": "work.report", "reason": "O trabalho espera", "urgency": 40,
	"step": {"command": "go", "kind": "", "targetId": 0, "verb": "", "label": "Oficina", "x": 9, "y": 5, "distance": 6, "here": false, "resourceId": -1}}
const POWER := {"id": "faisca", "power": "Faísca", "level": "descobriu", "name": "Descobriu", "text": "O poder é novo no corpo.", "points": 4.0, "fraction": 0.4, "knew": false, "slipPercent": 18.0,
	"gains": [], "next": {"id": "controla", "name": "Controla", "pointsLeft": 6.0, "marksLeft": 1, "gains": ["A reserva cresce até 120 de energia"]},
	"marks": [{"id": "train", "name": "Treinar por vontade", "how": "Use o poder com calma.", "count": 4, "times": 10, "done": false},
		{"id": "scare", "name": "Perder o controle e seguir", "how": "Acontece sozinho.", "count": 1, "times": 1, "done": true}],
	"levels": ["Descobriu", "Controla", "Domina", "Mestre"], "at": 0,
	"training": ["Usar Faísca: +0,5 por uso (gasta 20 de energia)"]}


func _body(with_power := true) -> Dictionary:
	var body := {"npcId": 7, "urgencyLine": 70, "goals": [HUNGER, WORK], "skills": []}
	if with_power:
		body["power"] = {"powers": [POWER], "body": ["Reserva cheia: 104 de energia."], "alone": []}
	return body


const ASKED := {"id": 9, "kind": "food", "name": "Falta comida", "text": "Em casa falta comida: 12 porções dão para os próximos dias.", "who": "Ana", "mine": false, "state": "open",
	"status": "Espera a sua resposta", "left": 0.6, "deadline": "Faltam 2 dias", "reward": "", "people": [],
	"choices": [{"verb": "accept", "text": "Prometer ajudar"}, {"verb": "refuse", "text": "Recusar"}]}


func _favors(state := "open") -> Dictionary:
	var body := _body(false)
	var card := ASKED.duplicate(true)
	if state == "promised":
		card.merge({"state": state, "status": "Você prometeu", "goal": "favor.9", "choices": [{"verb": "quit", "text": "Avisar que não vai fazer"}]}, true)
		body.goals = body.goals + [{"kind": "favor.9", "reason": "Ana espera a sua ajuda: falta comida", "urgency": 60,
			"step": {"command": "go", "kind": "", "targetId": 0, "verb": "", "label": "Casa de Ana", "x": 9, "y": 5, "distance": 6, "here": false, "resourceId": -1}}]
	var over := ASKED.duplicate(true)
	over.merge({"id": 4, "who": "Rui", "state": "failed", "status": "Você prometeu e não fez: a confiança caiu", "choices": []}, true)
	body["favors"] = {"cards": [card, over], "needs": [{"kind": "debt", "name": "Dívida vencida", "text": "A parcela de 30 moedas venceu."}], "hint": "Fique ao lado de alguém."}
	return body


func test_a_request_shows_who_what_how_long_and_the_answers_go_to_the_engine() -> void:
	var frame := _frame()
	var said := []
	var warned := []
	frame.goals.favor_answered.connect(func(id: int, verb: String) -> void: said.append([id, verb]))
	frame.goals.favor_arrived.connect(func(card: Dictionary) -> void: warned.append(card.who))
	frame.set_goals(_favors())
	frame.set_goals(_favors())
	var text := _text(frame.goals.favors_box)
	for line in ["Ana · Falta comida", "Em casa falta comida: 12 porções", "Espera a sua resposta · Faltam 2 dias", "Dívida vencida", "No que deu", "Você prometeu e não fez: a confiança caiu"]:
		check(line in text, "%s em:\n%s" % [line, text])
	check(warned == ["Ana"], "o pedido novo avisa uma vez só")
	var elsewhere := _favors()
	elsewhere["favors"]["cards"][0]["who"] = "Caio"
	frame.set_goals(elsewhere)
	check(warned == ["Ana", "Caio"], "noutro mundo o número se repete, e o pedido de outra pessoa avisa")
	frame.set_goals(_favors())
	warned.clear()
	check(frame.person.tab_buttons["favors"].text == "Pedidos (1)", "a aba diz quantos esperam resposta")
	frame.goals.favors_box.find_child("pin_favor_9_accept", true, false).pressed.emit()
	check(said == [[9, "accept"]], "a resposta vai ao motor")
	frame.queue_free()


func test_a_promise_can_stay_on_the_screen_with_the_way_to_the_person() -> void:
	var frame := _frame()
	frame.set_goals(_favors("promised"))
	check(frame.person.tab_buttons["favors"].text == "Pedidos", "nada espera resposta")
	frame.goals.favors_box.find_child("pin_favor_9", true, false).pressed.emit()
	check("Ana espera a sua ajuda: falta comida → Casa de Ana" in frame.goal_label.text, frame.goal_label.text)
	frame.set_goals(_body(false))
	check("Você está com fome" in frame.goal_label.text, "resolvido, a linha volta ao mais urgente: " + frame.goal_label.text)
	frame.queue_free()


func test_my_story_opens_with_the_chapters_of_the_past() -> void:
	var frame := _frame()
	frame.set_diary({"entries": [], "story": [{"id": "family", "title": "De onde você vem", "lines": ["Você é filha de Rosa e Beto."]}]})
	check("Sua vida até aqui De onde você vem Você é filha de Rosa e Beto." in _text(frame.goals.box), _text(frame.goals.box))
	frame.set_diary({"entries": []})
	check(not "Sua vida até aqui" in _text(frame.goals.box), "sem passado contado, sem a parte")
	frame.queue_free()


func _text(part: Control) -> String:
	return " ".join(Kit.all_text(part).split(" ", false))


func _frame() -> Control:
	var frame := PlayerFrame.new()
	tree.root.add_child(frame)
	return frame


func test_my_story_says_the_level_what_is_missing_and_how_to_train() -> void:
	var frame := _frame()
	frame.set_goals(_body())
	var text := _text(frame.goals.box)
	for line in ["Faísca Descobriu", "Seu corpo Reserva cheia: 104 de energia.", "Agora ele escapa em cerca de 18% das vezes.", "Para chegar a Controla, faltam 6 pontos e 1 marco",
			"Treinar por vontade", "Perder o controle e seguir Feito", "Faça isto agora Usar Faísca +0,5 por uso (gasta 20 de energia)", "Marcos: viva mais um destes", "Controla vai trazer"]:
		check(line in text, "%s em:\n%s" % [line, text])
	frame.queue_free()


func _two() -> Dictionary:
	var body := _body()
	var flight := POWER.duplicate(true)
	flight.merge({"id": "voo", "power": "Voo", "level": "domina", "name": "Domina", "at": 2, "slipPercent": 0.0}, true)
	body.power = {"powers": [POWER, flight], "body": [], "alone": ["Pele de pedra"]}
	return body


func test_each_power_has_its_own_level_and_the_player_opens_the_one_he_wants() -> void:
	var frame := _frame()
	frame.set_goals(_two())
	var text := _text(frame.goals.box)
	for line in ["Meus poderes", "Faísca Descobriu", "Voo Domina", "escapa em cerca de 18%", "Age sozinho, sem treino: Pele de pedra"]:
		check(line in text, "%s em:\n%s" % [line, text])
	frame.goals.box.find_child("pin_open_power_1", true, false).pressed.emit()
	check(not "escapa" in _text(frame.goals.box), "aberto o voo, que ele já domina")
	frame.goals.box.find_child("pin_power_next_voo", true, false).pressed.emit()
	check(frame.goal_label.text.begins_with("Voo: Domina → "), frame.goal_label.text)
	frame.queue_free()


func test_a_single_power_has_nothing_to_choose_and_only_passive_ones_have_no_level() -> void:
	var frame := _frame()
	frame.set_goals(_body())
	check(frame.goals.box.find_child("pin_open_power_0", true, false) == null and not "Meus poderes" in _text(frame.goals.box), "um só: sem lista")
	var passive := _body()
	passive.power = {"powers": [], "body": [], "alone": ["Asa", "Pele de pedra"]}
	frame.set_goals(passive)
	var text := _text(frame.goals.box)
	check("Agem sozinhos, sem treino: Asa, Pele de pedra" in text and not "Faça isto agora" in text, text)
	frame.queue_free()


func test_whoever_has_no_power_reads_nothing_about_it() -> void:
	var frame := _frame()
	frame.set_goals(_body(false))
	check(not "poder" in _text(frame.goals.box).to_lower(), "sem poder, sem cartão")
	frame.queue_free()


func test_a_master_who_already_knew_sees_no_next_level_and_is_told_so() -> void:
	var master := POWER.duplicate(true)
	master.merge({"name": "Mestre", "next": null, "knew": true, "slipPercent": 0.0, "gains": ["Cada uso gasta 30% menos energia"]}, true)
	var cards := VBoxContainer.new()
	PowerCard.build(cards, master, func(_where: Control) -> void: check(false, "no topo não há o que fixar"))
	var text := _text(cards)
	cards.free()
	check("Você já convivia com ele antes desta história." in text and "Cada uso gasta 30% menos energia" in text, text)
	check(not "Para chegar a" in text and not "escapa" in text, text)
	eq(PowerCard.top_line(master), "", "nada a fixar no topo")


func test_what_life_asks_for_lives_in_the_life_tab() -> void:
	var frame := _frame()
	frame.set_goals(_body())
	check("Você está com fome" in _text(frame.goals.life) and not "Você está com fome" in _text(frame.goals.box), "na Vida, não na história")
	check(frame.person.pages["life"].is_ancestor_of(frame.goals.life) and frame.person.pages["life"].is_ancestor_of(frame.career_panel.home), "a aba Vida os mostra")
	frame.queue_free()


func test_the_requests_have_their_own_tab_and_nobody_asking_is_said_in_plain_words() -> void:
	eq(PersonWindow.TABS.map(func(t): return t[1]), ["Mochila", "Minha história", "Pedidos", "Carreira", "Vida", "Ficha"], "a ordem das abas")
	var frame := _frame()
	frame.set_goals(_body())
	check("Ninguém espera nada de você agora." in _text(frame.goals.favors_box), _text(frame.goals.favors_box))
	frame.queue_free()


func test_a_pinned_goal_takes_the_line_and_letting_go_gives_back_the_most_urgent() -> void:
	var frame := _frame()
	frame.set_goals(_body())
	eq(frame.goal_label.text, "Você está com fome", "sem escolha, a mais urgente")
	frame.goals.life.find_child("pin_work_report", true, false).pressed.emit()
	eq(frame.goal_label.text, "O trabalho espera → Oficina · a 9 m", "a escolhida")
	frame.goals.box.find_child("pin_power_next_faisca", true, false).pressed.emit()
	eq(frame.goal_label.text, "Faísca: Descobriu → Controla, faltam 6 pontos e 1 marco", "o poder também")
	frame.goals.box.find_child("pin_power_next_faisca", true, false).pressed.emit()
	eq(frame.goal_label.text, "Você está com fome", "largar é de graça")
	frame.queue_free()


func test_the_pinned_goal_that_is_over_leaves_the_line_and_another_body_starts_clean() -> void:
	var frame := _frame()
	frame.set_goals(_body())
	frame.goals.life.find_child("pin_work_report", true, false).pressed.emit()
	var rest := _body()
	rest.goals = [HUNGER]
	frame.set_goals(rest)
	eq(frame.goal_label.text, "Você está com fome", "acabou: volta a mais urgente")
	var other := _body()
	other.npcId = 8
	frame.set_goals(other)
	eq(frame.goals.pinned, "", "outro corpo, outra vida")
	frame.queue_free()


func test_the_direction_is_of_the_pinned_goal() -> void:
	var frame := _frame()
	frame.set_goals(_body())
	frame.set_goal_where(Vector2(5.5, 5.5), Vector2(0, -1))
	check(not "(" in frame.goal_label.text, "a fome não tem lugar")
	frame.goals.life.find_child("pin_work_report", true, false).pressed.emit()
	frame.set_goal_where(Vector2(5.5, 5.5), Vector2(0, -1))
	check("(" in frame.goal_label.text and "O trabalho espera" in frame.goal_label.text, frame.goal_label.text)
	frame.queue_free()


func test_the_buttons_take_the_focus_of_keyboard_and_pad_and_keep_it_when_new_numbers_arrive() -> void:
	var frame := _frame()
	frame.set_goals(_body())
	frame.visible = true
	frame.person.toggle("life")
	var button: Button = frame.goals.life.find_child("pin_work_report", true, false)
	eq(button.focus_mode, Control.FOCUS_ALL, "teclado e controle chegam nele")
	button.grab_focus()
	var later := _body()
	later.power = later.power.duplicate(true)
	later.power.powers[0].points = 5.0
	frame.set_goals(later)
	var now: Control = tree.root.gui_get_focus_owner()
	eq(String(now.name) if now != null else "", "pin_work_report", "o foco não se perde a cada leitura")
	frame.queue_free()


func test_what_repeats_within_the_hour_is_one_line_of_the_diary() -> void:
	var use := {"year": 1, "month": 1, "day": 1, "hour": 10, "text": "Usou um poder"}
	var later := use.merged({"hour": 11}, true)
	var lines := GoalsPanel.diary_lines([later, use, use, use])
	eq(lines.map(func(l: Array) -> int: return l[1]), [1, 3], "a hora diferente é outra linha")


func test_with_the_points_ready_the_next_thing_to_do_is_the_missing_mark() -> void:
	var ready := POWER.duplicate(true)
	ready.next.pointsLeft = 0.0
	eq(PowerCard.now(ready), ["Treinar por vontade", "Use o poder com calma."], "o marco que falta, com o jeito de viver")


func test_the_diary_shows_the_latest_and_opens_whole_on_the_button() -> void:
	var frame := _frame()
	var list: Array = range(9).map(func(i: int) -> Dictionary: return {"hour": i, "text": "Coisa %d" % i})
	frame.set_diary({"entries": list})
	check("Coisa 3" in _text(frame.goals.box) and not "Coisa 4" in _text(frame.goals.box), "só as mais novas")
	frame.goals.box.find_child("pin_diary", true, false).pressed.emit()
	check("Coisa 8" in _text(frame.goals.box), "o resto no botão")
	frame.queue_free()
