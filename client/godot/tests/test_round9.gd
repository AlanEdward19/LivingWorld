extends "res://tests/test_base.gd"
## #273 (rodada 9): o Continuar devolve o corpo da última sessão e o aviso já visto não derruba o tempo de novo. O cliente só guarda e mostra o que o motor disse.

const PlayerHud := preload("res://Scenes/player_hud.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const PATH := "user://test_round9_settings.cfg"

const JOB := {"career": "escritorio", "careerName": "Escritório", "title": "Auxiliar", "levelIndex": 0, "levels": 3, "wagePerHour": 9, "startHour": 9, "hours": 8,
	"days": [0], "score": 78, "shifts": 3, "earned": 216, "good": 2, "promoteAfter": 3, "promoteAt": 65.0, "demoteBelow": 35.0, "bad": 0, "demoteAfter": 3,
	"absences": 0, "absencesToFire": 3, "away": false, "returnMs": 0, "workEndMs": 0, "arriveMs": 0, "nextShiftMs": 5000, "canGo": true, "skillName": "Adm", "skill": 1.0}


func test_the_body_of_the_last_session_is_remembered_per_world_and_survives_a_restart() -> void:
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))
	var settings = GameSettings.load_from(PATH)
	eq(settings.body_of("Casal"), -1, "sem sessão, nenhum corpo")
	settings.remember_body("Casal", 7)
	settings.remember_body("Outro", 3)
	var again = GameSettings.load_from(PATH)
	eq(again.body_of("Casal"), 7, "o corpo volta depois de reabrir o jogo")
	eq(again.body_of("Outro"), 3, "cada mundo tem o seu")
	eq(again.body_of(""), -1, "mundo sem nome não lembra")
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))


func test_becoming_a_body_remembers_it_for_the_continue_button() -> void:
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))
	var hud := PlayerHud.new()
	hud.settings = GameSettings.load_from(PATH)
	hud.world_key = "Casal"
	hud._became(4, "Rafael")
	eq(hud.settings.body_of("Casal"), 4, "o corpo em que o jogador entrou fica guardado")
	hud.free()
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))


func test_a_notice_already_seen_does_not_drop_the_clock_again_after_reincarnating() -> void:
	var hud := PlayerHud.new()
	hud.time_view = {"speeds": [1, 3, 10, 60, 300], "speed": 300}
	hud.npc_id = 4
	var said: Array = []
	hud.warning.connect(func(text): said.append(text))
	hud._note_career({"job": JOB, "notices": []})
	eq(said.size(), 1, "a primeira vez avisa e derruba o tempo")
	check(hud._slowed.has("go:4:5000"), "o turno fica marcado como avisado")
	hud._career_can_go = false # o jogador sai e volta (Continuar, troca de corpo): a leitura recomeça
	hud._career_primed = false
	hud._note_career({"job": JOB, "notices": []})
	eq(said.size(), 1, "o mesmo turno não avisa nem derruba o tempo de novo")
	var other := JOB.duplicate(true)
	other.nextShiftMs = 99000
	hud._career_can_go = false
	hud._career_primed = false
	hud._note_career({"job": other, "notices": []})
	eq(said.size(), 2, "outro turno é outro aviso")
	hud.free()


func test_the_mood_line_shows_the_cause_the_engine_gave() -> void:
	const PlayerFrame := preload("res://Scenes/player_frame.gd")
	eq(PlayerFrame.mood_line({"emotionName": "Tenso", "reason": "Bexiga baixa (14%)"}, "Parado"), "Tenso · Bexiga baixa (14%) · Parado", "causa do motor na linha do humor")
	eq(PlayerFrame.mood_line({"emotionName": "Feliz"}, "Parado"), "Feliz · Parado", "sem causa, como antes")
	eq(PlayerFrame.mood_line({"emotionName": "Feliz", "reason": null}, ""), "Feliz", "causa nula não aparece")


func test_floating_numbers_born_together_stack_in_lanes_and_never_overlap() -> void:
	const Feedback := preload("res://Scenes/feedback.gd")
	var fb := Feedback.new()
	tree.root.add_child(fb)
	for text in ["−1 comida", "−1 água", "−1 sono"]:
		fb._float(text, Color.WHITE)
	fb._process(0.01)
	var ys: Array = []
	for i in 3:
		ys.append(fb._labels[i].position.y)
	check(absf(float(ys[0]) - float(ys[1])) >= 25.0 and absf(float(ys[1]) - float(ys[2])) >= 25.0, "cada número na sua faixa: %s" % str(ys))
	fb._float("−1 sono", Color.WHITE)
	var visible_count := 0
	for label in fb._labels:
		visible_count += 1 if label.visible else 0
	eq(visible_count, 3, "o mesmo número de agora há pouco não repete")
	fb.queue_free()


## #1465: os iguais viram uma frase (`many`), não mais "×3"; as contas da lista ficam em `event_story.gd`.
func test_the_event_list_groups_equal_events_in_one_sentence() -> void:
	const Story := preload("res://Scenes/event_story.gd")
	var registry := preload("res://Store/entity_registry.gd").new()
	var titles := {1: "Recursos foram perdidos", 2: "Recursos foram perdidos", 3: "Nasceu Ana", 4: "Recursos foram perdidos"}
	var events := {}
	for id in titles:
		events[id] = {"id": id, "label": titles[id], "tick": 5, "involved": {}, "record_only": false, "told": {}}
	var groups := Story.lines(registry, events, [1, 2, 3, 4], 5, 24.0)
	eq(groups.size(), 2, "três iguais viram uma linha")
	eq(int(groups[0].ids[0]), 4, "a linha leva o mais recente do grupo")
	eq(int(groups[0].count), 3)
	eq(groups[0].text, "Recursos foram perdidos, 3 vezes", "servidor antigo, sem a frase de vários")
	eq(int(groups[1].count), 1, "o outro fica sozinho")
