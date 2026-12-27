extends "res://tests/test_base.gd"
## #270 (7º teste de jogo): avisos e fluxo. O cliente só desenha o que o motor diz (`holdKinds`, `stopKinds`, a barra de sono).

const PlayerHud := preload("res://Scenes/player_hud.gd")
const Toasts := preload("res://Scenes/toasts.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const JOB := {"career": "escritorio", "title": "Auxiliar", "away": false, "canGo": false}


func test_the_interview_rejection_stays_longer_on_the_screen_because_the_engine_marks_it_as_held() -> void:
	var hud := PlayerHud.new()
	var said: Array = []
	var held: Array = []
	hud.warning.connect(func(text: String): said.append(text))
	hud.held_warning.connect(func(text: String): held.append(text))
	hud._note_career({"job": null, "holdKinds": ["rejected"], "notices": []}) # a primeira leitura só aprende
	hud._note_career({"job": null, "holdKinds": ["rejected"], "notices": [
		{"id": 2, "kind": "rejected", "text": "Não foi dessa vez: Auxiliar escolheu outra pessoa (sua chance era de 55%)."},
		{"id": 3, "kind": "paid", "text": "+10 salário"}]})
	eq(held.size(), 1, "só o desfecho da entrevista é segurado")
	check(String(held[0]).begins_with("Não foi dessa vez"), "o texto do motor, sem inventar")
	eq(said.size(), 1, "o segurado vai só pelo canal dele (#271: antes ia também pelo comum e aparecia duas vezes no histórico); o outro aviso segue pelo de sempre")
	hud.free()


func test_a_held_toast_lasts_longer_than_a_normal_one_and_the_going_toast_goes_away_on_arrival() -> void:
	var toasts := Toasts.new()
	toasts.push("Não foi dessa vez: Auxiliar escolheu outra pessoa.", false, 10.0)
	toasts.push("Indo: Escritório…  (WASD ou Espaço para)")
	toasts._process(Toasts.LIFETIME + 0.1)
	eq(toasts.visible_texts().size(), 1, "o aviso comum sumiu, o segurado fica")
	check(String(toasts.visible_texts()[0]).begins_with("Não foi dessa vez"), "o desfecho ainda na tela")
	toasts.push("Indo: Escritório…  (WASD ou Espaço para)")
	toasts.dismiss("Indo")
	eq(toasts.visible_texts().size(), 1, "o 'Indo' saiu ao chegar")
	toasts.free()


func test_the_end_of_the_walk_tells_the_app_to_drop_the_going_toast() -> void:
	var hud := PlayerHud.new()
	var gone: Array = []
	hud.warning_gone.connect(func(prefix: String): gone.append(prefix))
	hud._busy_ended()
	eq(gone, ["Indo"], "chegou: o 'Indo: …' sai da tela")
	hud.free()


func test_the_vacancy_wheel_says_the_time_is_paused_while_it_is_open() -> void:
	check(PlayerHud.VACANCIES_PAUSED_NOTE.begins_with("Tempo pausado"), "o aviso da roda das vagas diz que o tempo parou")
	check("Esc" in PlayerHud.VACANCIES_PAUSED_NOTE, "e como voltar")


func test_the_critical_stop_kind_comes_only_from_the_engine_view_so_the_free_will_body_keeps_the_speed() -> void:
	var hud := PlayerHud.new()
	hud._note_career({"job": JOB, "stopKinds": ["shift-soon"], "freeWill": true, "notices": []})
	check(not ("need-critical" in hud.stop_kinds), "com o livre-arbítrio o motor não manda need-critical: o tempo não cai")
	hud._note_career({"job": JOB, "stopKinds": ["shift-soon", "need-critical"], "freeWill": false, "notices": []})
	check("need-critical" in hud.stop_kinds, "sem o livre-arbítrio o aviso continua parando o tempo")
	hud.free()


func test_a_critical_notice_drops_the_clock_once_and_the_player_can_speed_up_again() -> void:
	var hud := PlayerHud.new()
	hud.time_view = {"speeds": [1, 3, 10, 60, 300], "speed": 300}
	hud._note_career({"stopKinds": ["need-critical"], "notices": []})
	var view := {"stopKinds": ["need-critical"], "notices": [{"id": 7, "kind": "need-critical", "text": "Você está entediado", "amount": 9, "ms": 1}]}
	hud._note_career(view)
	eq(hud._slowed.size(), 1, "o aviso desce o tempo")
	hud._note_career(view) # o jogador acelerou de novo e o mesmo aviso segue na lista
	eq(hud._slowed.size(), 1, "o mesmo aviso não desce o tempo outra vez")
	hud.free()


func test_the_pause_band_sits_below_the_turn_buttons_so_it_does_not_cover_the_top_hint() -> void:
	var frame := PlayerFrame.new()
	check(frame.pause_band.offset_top >= frame.turn_box.offset_top + 34.0, "a faixa de pausa (%s) fica abaixo do aviso de turno (%s)" % [frame.pause_band.offset_top, frame.turn_box.offset_top])
	frame.free()
