extends "res://tests/test_base.gd"
## #272 (8º teste de jogo): a barra da ação não fica parada sob a roda das vagas e o diário diz o que foi feito.

const PlayerHud := preload("res://Scenes/player_hud.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")


func test_the_paper_notice_drops_the_search_bar_before_the_wheel_pauses_the_world() -> void:
	var hud := PlayerHud.new()
	hud.frame = PlayerFrame.new()
	hud._show_vacancies_hook = func(_list: Array): pass
	var pose := {"busy": {"action": "use", "phase": "do", "label": "Procurar emprego", "totalMs": 1800000, "remainingMs": 468000}}
	hud.busy.note_pose(pose, 0.0, 60.0)
	hud.frame.set_busy(hud.busy.text(0.0), hud.busy.fraction(0.0))
	check(hud.frame.busy_panel.visible, "a barra está na tela (74%)")
	var view := {"stopKinds": [], "notices": [], "listings": [], "job": null}
	hud._note_career(view) # a primeira leitura só aprende
	view = {"stopKinds": [], "notices": [{"id": 1, "kind": "search", "text": "1 vaga"}], "listings": [{"career": "escritorio", "employer": 1, "title": "A", "wagePerHour": 9, "chance": 0.5}], "job": null}
	hud._note_career(view)
	check(not hud.busy.active(), "o aviso do jornal é o fim do uso: a barra local sai")
	check(not hud.frame.busy_panel.visible, "e some da tela antes de a roda pausar o mundo")
	hud.frame.free()
	hud.free()
