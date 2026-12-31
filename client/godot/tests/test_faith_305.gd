extends "res://tests/test_base.gd"
## #305: a fé e o dom na tela, com o que o motor manda (`faith` das metas e da ficha), e a pose de quem reza sentado.

const FaithText := preload("res://Scenes/faith_text.gd")
const GoalsPanel := preload("res://Scenes/goals_panel.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")


func test_the_line_says_the_faith_and_the_gift_with_its_rest() -> void:
	eq(FaithText.line({"label": "Tem fé", "level": 52}), "Fé: Tem fé", "sem dom, só a fé")
	eq(FaithText.line({"label": "Devota", "level": 70, "gifts": [{"powerId": "benzer", "name": "Benzer", "readyInMs": 0}]}), "Fé: Devota · Dom: Benzer (pronto)")
	eq(FaithText.rest(60001), "descansa 2 min", "arredonda para cima")
	eq(FaithText.rest(59 * 60000), "descansa 59 min")
	eq(FaithText.rest(11 * 3600000 + 60000), "descansa 12 h")


func test_the_goals_panel_shows_it_and_a_world_without_faith_does_not() -> void:
	var panel := GoalsPanel.new()
	tree.root.add_child(panel)
	panel.set_goals({"goals": [], "skills": [], "faith": {"label": "Devota", "level": 70}})
	check(_texts(panel).has("Fé: Devota"), "a linha está no painel (%s)" % [_texts(panel)])
	panel.set_goals({"goals": [], "skills": []})
	check(not _texts(panel).any(func(t): return t.begins_with("Fé:")), "sem o bloco no mundo, sem linha")
	panel.free()


func test_praying_is_a_seated_pose_of_its_own() -> void:
	check(UseMotion.drawn_here("pray"), "desenhada aqui, não a do fallback")
	check(UseMotion.seated("pray"), "sentado na cadeira")
	eq(UseMotion.for_kind("use:pray"), "pray", "no corpo do jogador também")


func _texts(node: Node) -> Array:
	var out: Array = []
	for label in node.find_children("*", "Label", true, false):
		out.append(label.text)
	return out
