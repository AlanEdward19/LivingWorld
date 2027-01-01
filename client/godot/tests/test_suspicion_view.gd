extends "res://tests/test_base.gd"
## #1462: a suspeita à vista: a explicação uma vez, o aviso só do que é novo, a fala de quem estranhou e o aviso antes de escolher.

const SuspicionView := preload("res://Scenes/suspicion_view.gd")
const SocialMenu := preload("res://Scenes/social_menu.gd")


func _view(who: Array, level := "wary") -> Dictionary:
	return {"level": level, "name": "Desconfiado", "explain": "Quem convive com Ana pode estranhar", "who": who, "next": "Rui já comenta em casa", "usual": "A esta hora Ana costuma trabalhar"}


func test_the_explanation_comes_once_and_only_new_doubt_is_a_notice() -> void:
	SuspicionView._explained.clear()
	var doubt := SuspicionView.new()
	var rui := {"id": 7, "label": "Rui", "level": "noticed", "value": 15.0, "why": "a esta hora Ana costuma fazer outra coisa", "say": "Ana? A esta hora, aqui?"}
	eq(doubt.update(1, _view([rui]), 0), ["Quem convive com Ana pode estranhar."], "a primeira leitura explica, e o que já havia não é novidade")
	eq(doubt.update(1, _view([rui]), 100), [], "igual: nada")
	eq(doubt.said(7, 100), "", "nem fala")
	rui = rui.duplicate()
	rui.value = 30.0
	eq(doubt.update(1, _view([rui]), 200), ["Rui estranhou: a esta hora Ana costuma fazer outra coisa."], "quem e por quê")
	eq(doubt.said(7, 300), "Ana? A esta hora, aqui?", "a fala dele")
	eq(doubt.said(7, 200 + SuspicionView.SHOW_MS), "", "e passa")
	eq(doubt.update(2, null, 400), [], "personagem próprio: nada")
	eq(SuspicionView.sheet_text(doubt.view), "", "nem na ficha")
	eq(doubt.update(1, _view([rui]), 500), [], "de volta ao mesmo corpo não explica outra vez")


func test_the_sheet_says_level_who_why_and_what_comes_next() -> void:
	var text := SuspicionView.sheet_text(_view([{"id": 7, "label": "Rui", "value": 45.0, "why": "errou um nome que Ana sabe"}]))
	for part in ["Suspeita: Desconfiado.", "· Rui: errou um nome que Ana sabe", "Rui já comenta em casa.", "A esta hora Ana costuma trabalhar."]:
		check(part in text, "a ficha diz: %s (%s)" % [part, text])


func test_what_is_not_her_way_is_marked_before_choosing() -> void:
	var odd := "Não é do jeito de Ana: há carinho entre Ana e Rui"
	var list: Array = SocialMenu.interaction_entries({"id": 7, "cat": "mean", "title": "Rui", "social": [
		{"id": "insult", "name": "Insultar", "category": "mean", "available": true, "seconds": 20, "odd": odd},
		{"id": "chat", "name": "Conversar", "category": "mean", "available": true, "seconds": 20}]})
	check(odd in String(list[0].text), "a que foge do jeito dela diz por quê")
	check(not "jeito" in String(list[1].text), "a comum, não")
