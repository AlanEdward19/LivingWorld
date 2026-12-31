extends "res://tests/multiverse_base.gd"
## #695 + #691: ver a colisão entre dois universos, começar uma e fechá-la pela ferramenta de quem administra; quem joga rasga e costura no mundo.

const PlayerHud := preload("res://Scenes/player_hud.gd")

const Said := preload("res://Scenes/multiverse/incursion_text.gd")


func _incursion(more: Dictionary = {}) -> Dictionary:
	return {"id": "i1", "universes": ["a", "b"], "causeId": "rasgo", "stage": "contato", "stageName": "Contato", "progress": 0.4, "contact": [], "startMs": 80 * DAY, "deadlineMs": 110 * DAY,
		"outcomes": [{"id": "cicatriz", "name": "Cicatriz", "kind": "scarred", "likely": false}, {"id": "fusao", "name": "Fusão", "kind": "merged", "likely": true}],
		"cause": {"id": "rasgo", "name": "Quem rasga a fronteira", "kind": "being", "universeId": "a", "npcId": 7, "npcName": "Noé Sá", "gone": false, "goal": "Juntar os universos.", "means": null,
			"weakness": "Sem a pessoa que o abriu, o rasgo perde a força.", "clues": ["Os sinais começam perto de uma mesma pessoa."]},
		"stages": [{"id": "x", "name": "Aproximação", "atMs": 80 * DAY, "sky": 0.3, "radius": 0}, {"id": "contato", "name": "Contato", "atMs": 90 * DAY, "sky": 0.6, "radius": 4}],
		"grip": 0.6, "relief": 0.2, "sky": 0.6, "outcomeId": null, "outcomeKind": null, "endedMs": null, "lostUniverseId": null, "waiting": false, "daysLeft": 20}.merged(more, true)


## Abre com o servidor que conhece colisões; `list` é o que ele responde agora.
func _with(list: Array, player: bool = false) -> Array:
	var opened := await _open({}, player)
	opened[2].on("GET /multiverse/incursions", func(_path): return {"status": 200, "body": list})
	opened[0].multiverse.close()
	check(await opened[0].multiverse.open(), "a tela abre")
	return [opened[0], opened[0].multiverse.screen, opened[2]]


func test_a_server_without_collisions_shows_no_tab() -> void:
	var opened := await _open()
	eq(opened[1].tabs.size(), 2)
	check(opened[1].incursion == null, "nem a aba nem o painel existem")
	opened[0].queue_free()


func test_an_ongoing_collision_is_the_first_thing_seen() -> void:
	var opened := await _with([_incursion()], true)
	var panel = opened[1].incursion
	check(panel.visible and not opened[1].time_box.visible, "abre na aba da colisão")
	var said := Kit.all_text(panel)
	for part in ["A outra vem na direção deste mundo", "Contato. O choque é no dia 21 do mês 4, ano 1: faltam 20 dias.", "Quem causou: Quem rasga a fronteira (Noé Sá).",
			"Se nada mudar: os dois viram um", "Resta 75% da força", "• Sem a pessoa que o abriu, o rasgo perde a força."]:
		check(part in said, "%s\n%s" % [part, said])
	eq([panel.start_button.visible, panel.close_button.visible], [false, true])
	opened[0].queue_free()


func test_closing_the_rift_asks_first_and_then_shows_what_is_left() -> void:
	var list := [_incursion()]
	var opened := await _with(list, true)
	var sent: Array = []
	opened[2].on("POST /multiverse/incursions/i1/mend", func(_path):
		list[0] = _incursion({"grip": 0.0, "relief": 0.8})
		return {"status": 200, "body": list[0]})
	var screen = opened[1]
	screen.incursion.close_button.pressed.emit()
	check(screen.confirm_panel.visible, "pergunta antes")
	eq(opened[2].count_calls("POST /multiverse/incursions/i1/mend"), 0)
	screen.confirm_yes.pressed.emit()
	check(await wait_until(func(): return "Nada mais junta os dois" in Kit.all_text(screen.incursion)), Kit.all_text(screen.incursion))
	check(not screen.confirm_panel.visible, "a pergunta fecha")
	opened[0].queue_free()


func test_a_refusal_says_why_and_changes_nothing() -> void:
	var opened := await _with([])
	opened[2].on("POST /multiverse/incursions", {"status": 409, "body": {"error": "Não há outro universo livre com que este possa colidir."}})
	var screen = opened[1]
	screen.show_tab(2)
	screen.incursion.start_button.pressed.emit()
	screen.confirm_yes.pressed.emit()
	check(await wait_until(func(): return "Não há outro universo livre" in Kit.all_text(screen.confirm_panel)), Kit.all_text(screen.confirm_panel))
	check("Nenhum universo vem" in Kit.all_text(screen.incursion), "nada começou")
	opened[0].queue_free()


func test_who_plays_tears_and_mends_with_what_is_in_the_hands_and_has_no_button() -> void:
	var entries := PlayerHud.menu_entries([{"kind": "rift", "id": 7, "label": "", "verbs": ["tear"], "resources": []}, {"kind": "rift", "id": 8, "label": "", "verbs": ["mend"], "resources": []}],
		func(id): return "chave" if id == 7 else "selo")
	eq(entries.map(func(e): return [e.text, e.verb]), [["Rasgar a fronteira com chave", "tear"], ["Fechar a fenda com selo", "mend"]])
	var opened := await _with([_incursion()], true)
	opened[1].creator = false
	opened[1].incursion.creator = false
	opened[1].incursion.refresh()
	check(not opened[1].incursion.start_button.visible and not opened[1].incursion.close_button.visible, "sem o mundo ser seu, a aba só se lê")
	opened[0].queue_free()


func test_the_creator_picks_with_whom_to_collide() -> void:
	var list: Array = []
	var opened := await _with(list)
	opened[2].on("POST /multiverse/incursions", func(_path):
		list.append(_incursion({"universes": ["a", "mae"]}))
		return {"status": 200, "body": list[0]})
	var screen = opened[1]
	screen.show_tab(2)
	eq(screen.incursion.goals.map(func(u): return u.id), ["mae", "b", "a1"], "todos menos o aberto")
	screen.incursion.start_button.pressed.emit()
	screen.confirm_yes.pressed.emit()
	check(await wait_until(func(): return "Vila vem na direção" in Kit.all_text(screen.incursion)), Kit.all_text(screen.incursion))
	opened[0].queue_free()


func test_a_universe_that_ended_says_how_many_escaped() -> void:
	var opened := await _open()
	_universes[2]["ended"] = {"atMs": 100 * DAY, "population": 30, "refugees": 4}
	var screen = opened[1]
	await opened[0].multiverse.data.load_all()
	screen.lines.refresh()
	screen.lines._describe(_universes[2], screen.lines.sides[1])
	check("4 escaparam" in Kit.all_text(screen.lines.sides[1]), Kit.all_text(screen.lines.sides[1]))
	opened[0].queue_free()


func test_endings_speak_plainly() -> void:
	eq(Said.ended(_incursion({"outcomeKind": "destroyed", "lostUniverseId": "b"}), "A outra", "a"), "A outra acabou no choque com este mundo.")
	eq(Said.ended(_incursion({"outcomeKind": "averted"}), "A outra", "a"), "A outra passou perto e se afastou.")
	eq(Said.deadline(_incursion({"waiting": true, "daysLeft": 1}), CALENDAR), "O prazo passou. O choque espera o outro mundo viver o tempo que deve: falta 1 dia.")
	eq(Said.strength(_incursion({"relief": 0.0})), "A força que junta os dois está inteira.")


func test_play_hears_each_stage_once_from_what_the_sky_read() -> void:
	var opened := await _with([])
	var app = opened[0]
	var gate = app.multiverse
	gate.close()
	var asked: int = opened[2].count_calls("GET /multiverse/incursions")
	await tree.create_timer(0.3).timeout
	eq(opened[2].count_calls("GET /multiverse/incursions"), asked, "sem nada vindo, nenhum pedido")
	gate.hear_sky([_incursion()], _universes)
	gate.hear_sky([_incursion()], _universes)
	var said: Array = app.toasts.history.filter(func(t): return "A outra vem na direção deste mundo. Contato. O choque é" in t)
	eq(said.size(), 1, str(app.toasts.history))
	eq([app.clash_banner.visible, app.clash_banner.text], [true, "A outra vem vindo · choque: faltam 20 dias (Tab)"])
	gate.hear_sky([_incursion({"endedMs": 95 * DAY, "outcomeKind": "averted"})], _universes)
	check("A outra passou perto e se afastou." in app.toasts.history, str(app.toasts.history))
	check(not app.clash_banner.visible, "passou: o aviso some")
	app.queue_free()


func test_who_plays_hears_only_what_the_sky_shows() -> void:
	var opened := await _with([], true)
	var app = opened[0]
	app.multiverse.close()
	app.multiverse.hear_sky([_incursion()], _universes)
	check("O outro universo vem na direção deste mundo. Contato." in app.toasts.history, "sem o nome do outro mundo nem o prazo: %s" % str(app.toasts.history))
	check(not app.clash_banner.visible, "a contagem é de quem administra")
	app.queue_free()


func test_the_sky_tells_the_gate() -> void:
	var opened := await _with([_incursion()])
	var app = opened[0]
	app.multiverse.close()
	app.incursion_sky.heard(true)
	check(await wait_until(func(): return app.toasts.history.any(func(t): return "A outra vem na direção" in t)), "o céu leu, a porta disse")
	app.queue_free()


func test_when_the_world_ends_the_player_wakes_in_the_refuge() -> void:
	var opened := await _with([_incursion()])
	var app = opened[0]
	app.multiverse.close()
	var arrivals: Array = []
	app.crossed.connect(func(a): arrivals.append(a))
	app.multiverse.hear_sky([_incursion()], _universes)
	var after := _universes.duplicate(true)
	after[1].isCurrent = false
	after[0].isCurrent = true
	app.multiverse.hear_sky([_incursion({"endedMs": 95 * DAY, "outcomeKind": "annihilated"})], after)
	check(await wait_until(func(): return app.multiverse.passage != null), "a passagem cobre a troca")
	app.multiverse.passage.undone = 0.999
	check(await wait_until(func(): return arrivals.size() == 1, 600), "e o jogo troca de mundo")
	if not arrivals.is_empty():
		check("Você está em Vila" in arrivals[0].text and "Este mundo e A outra acabaram." in arrivals[0].text, arrivals[0].text)
		arrivals[0].passage.queue_free()
	app.queue_free()
