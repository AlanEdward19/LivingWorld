extends "res://tests/test_base.gd"
## #929: na luta a interface do jogador se recolhe (ficam a saúde, os poderes, o relógio e os avisos) e volta sozinha. Entra e sai pelo que o
## motor diz: golpe dado ou recebido, poder em uso e forma que acaba.

const PlayerFrame := preload("res://Scenes/player_frame.gd")
const Combat := preload("res://tests/test_combat.gd")
const Layout := preload("res://tests/test_player_hud_layout.gd")
const Power := preload("res://tests/test_power_hud.gd")
const PowerPlay := preload("res://Scenes/power/power_play.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")

const WELL := {"health": 90, "hunger": 60, "thirst": 70, "sleep": 80, "catalogNeeds": [{"id": "fun", "name": "Diversão", "value": 70, "urgent": false}]}
const Turn := preload("res://tests/test_playtest_ux3.gd")
const ROUTINE := ["goal", "hints", "relation", "turn"]


## A moldura cheia, como no jogo, com a espera curta: [tela, moldura].
func _screen(size := Vector2i(1280, 720)) -> Array:
	var suite = Layout.new()
	suite.tree = tree
	var made: Array = await suite._screen(size)
	var frame: PlayerFrame = made[1]
	frame.set_body("Marina", "Parado", WELL)
	frame.focus.fade_s = 0.05
	frame.focus.quiet.wait_time = 0.4
	frame.set_career(_turn())
	await _settled(frame)
	return made


func _settled(frame: PlayerFrame) -> void:
	await wait_until(func() -> bool: return frame.focus._tween == null or not frame.focus._tween.is_running())
	await tree.process_frame


func _rows(frame: PlayerFrame) -> Array:
	return frame._rows.keys().filter(func(id: String) -> bool: return frame._rows[id].row.is_visible_in_tree())


func _open(frame: PlayerFrame) -> bool:
	var rects := frame.hud_layout()
	return frame.life.is_visible_in_tree() and ROUTINE.all(func(key: String) -> bool: return rects.has(key))


func test_a_blow_folds_the_routine_and_it_comes_back() -> void:
	var made := await _screen()
	var frame: PlayerFrame = made[1]
	check(_open(frame), "fora da luta, tudo à vista: %s" % [frame.hud_layout().keys()])
	var tall := frame.card.size.y
	frame.focus.note()
	check(frame.card.size.y > tall * 0.9 and frame.life.visible, "sem corte seco: some aos poucos")
	await _settled(frame)
	var rects := frame.hud_layout()
	for key in ROUTINE:
		check(not rects.has(key), "%s sai" % key)
	eq(_rows(frame), ["health"], "no cartão, a saúde")
	check(frame.card.size.y < tall * 0.4, "o cartão encolhe (%d de %d px)" % [frame.card.size.y, tall])
	check(rects.has("clock") and rects.has("toast0"), "o relógio e os avisos ficam: %s" % [rects.keys()])
	check("F2" in frame.fight_hint.text and frame.fight_hint.is_visible_in_tree(), "e a tecla que traz tudo de volta")
	await wait_until(func() -> bool: return not frame.focus.on)
	await _settled(frame)
	check(_open(frame) and _rows(frame).size() == 5, "passada a luta, volta tudo")
	check(absf(frame.card.size.y - tall) < 1.0 and frame.life.modulate.a == 1.0, "do mesmo tamanho (%d, era %d)" % [frame.card.size.y, tall])
	made[0].free()


func test_two_blows_apart_do_not_blink() -> void:
	var made := await _screen()
	var frame: PlayerFrame = made[1]
	frame.focus.note()
	await _settled(frame)
	var blinks := 0
	for blow in 3:
		var until := Time.get_ticks_msec() + 250 # menos que a espera (400 ms)
		while Time.get_ticks_msec() < until:
			blinks += 0 if frame.focus.on and not frame.life.visible else 1
			await tree.process_frame
		frame.focus.note()
	eq(blinks, 0, "recolhida o tempo todo entre os golpes")
	check(not frame.focus.is_processing() and not frame.focus.is_physics_processing(), "e sem laço por quadro")
	made[0].free()


func test_a_critical_need_shows_up_in_the_middle_of_the_fight() -> void:
	var made := await _screen()
	var frame: PlayerFrame = made[1]
	frame.focus.quiet.wait_time = 30.0
	frame.focus.note()
	await _settled(frame)
	var thirsty := WELL.duplicate(true)
	thirsty.thirst = 8
	thirsty.catalogNeeds[0].urgent = true
	thirsty["needHint"] = {"alert": "Você está morrendo de sede", "object": null}
	frame.set_body("Marina", "Lutando", thirsty)
	eq(_rows(frame), ["health", "thirst", "fun"], "a sede na linha de perigo e a urgente do catálogo aparecem")
	eq(frame._rows.thirst.row.modulate.a, 1.0, "inteira")
	check(frame.need_hint.is_visible_in_tree(), "e a dica do motor")
	frame.set_body("Marina", "Lutando", WELL)
	eq(_rows(frame), ["health"], "atendida, sai")
	frame.focus.note()
	frame.set_queue([{"label": "Comer"}])
	frame.set_career(_turn())
	check(not frame.queue_label.is_visible_in_tree() and not frame.turn_box.visible, "o que chega da rotina espera a luta acabar")
	made[0].free()


## A fila esvazia no meio da luta, e uma necessidade fica crítica enquanto o cartão reabre: nada volta transparente.
func test_nothing_comes_back_transparent() -> void:
	var made := await _screen()
	var frame: PlayerFrame = made[1]
	frame.set_queue([{"label": "Comer"}])
	frame.focus.note()
	await _settled(frame)
	frame.set_queue([])
	await wait_until(func() -> bool: return not frame.focus.on)
	var thirsty := WELL.duplicate(true)
	thirsty.thirst = 8
	frame.set_body("Marina", "Parado", thirsty) # o cartão ainda reabre
	check(frame.focus._tween.is_running(), "no meio da volta")
	await _settled(frame)
	frame.set_queue([{"label": "Dormir"}])
	eq(_rows(frame).size(), 5, "todas as barras: %s" % [_rows(frame)])
	for part: Control in frame.life_parts(true):
		check(part.is_visible_in_tree() and part.modulate.a == 1.0, "%s inteiro" % part)
	made[0].free()


func test_the_key_brings_everything_back_until_the_fight_ends() -> void:
	var made := await _screen()
	var frame: PlayerFrame = made[1]
	check(not frame.focus.toggle(), "fora da luta a tecla não faz nada")
	frame.focus.note()
	await _settled(frame)
	check(frame.focus.toggle(), "a tecla vale")
	await _settled(frame)
	check(_open(frame), "tudo de volta")
	frame.focus.note()
	await _settled(frame)
	check(_open(frame), "outro golpe não recolhe de novo")
	await wait_until(func() -> bool: return not frame.focus.fighting)
	frame.focus.note()
	check(frame.focus.on, "na luta seguinte, recolhe")
	made[0].free()


func test_what_the_player_opened_stays_and_a_stopped_world_waits() -> void:
	var made := await _screen()
	var frame: PlayerFrame = made[1]
	for panel: Control in [frame.goals, frame.inventory]:
		panel.visible = true
	frame.focus.note()
	await _settled(frame)
	check(frame.goals.visible and frame.inventory.visible, "o que o jogador abriu não se fecha")
	frame.blocked = true
	await wait_until(func() -> bool: return not frame.focus.on, 60)
	check(frame.focus.on, "com o mundo parado, a luta também está parada")
	frame.blocked = false
	await wait_until(func() -> bool: return not frame.focus.on)
	check(not frame.focus.on and frame.goals.visible, "e segue ao soltar")
	made[0].free()


func test_the_option_turns_it_off() -> void:
	var made := await _screen()
	var frame: PlayerFrame = made[1]
	var settings := GameSettings.new()
	check(settings.fight_focus, "ligada por padrão")
	settings.path = "user://test_fight_focus.cfg"
	settings.fight_focus = false
	settings.save()
	settings = GameSettings.load_from(settings.path)
	DirAccess.remove_absolute(ProjectSettings.globalize_path(settings.path))
	check(not settings.fight_focus, "e guardada")
	frame.focus.wanted = func() -> bool: return settings.fight_focus
	frame.focus.note()
	await _settled(frame)
	check(_open(frame) and not frame.focus.on, "desligada, nada muda")
	settings.fight_focus = true
	frame.blocked = true # as Opções abrem com o jogo parado; ao fechar, vale
	frame.blocked = false
	check(frame.focus.on, "ligada no meio da luta, vale ao fechar o menu")
	made[0].free()


## Do motor até a tela: o golpe recebido lido na pose, o golpe aceito, a guarda, e o corpo largado.
func test_what_the_engine_says_starts_it() -> void:
	var suite = Combat.new()
	suite.tree = tree
	var transport = suite._transport()
	var ready := Combat.CALM.duplicate()
	ready["strikeReadyInMs"] = 700
	transport.on("POST /players/p-1/dodge", {"status": 200, "body": suite._pose(ready)})
	var hud = suite._hud(transport)
	var frame := PlayerFrame.new()
	tree.root.add_child(frame)
	hud.frame = frame
	await hud.incarnate(7, "Ana")
	hud.note_combat(suite._pose(Combat.CALM))
	check(not frame.focus.on, "calmo, nada")
	var hit := Combat.CALM.duplicate()
	hit["lastIncoming"] = {"outcome": "Hit", "damage": 7, "by": 9, "agoMs": 50}
	hud.note_combat(suite._pose(hit))
	check(frame.focus.on, "apanhou")
	frame.focus.reset()
	check(not frame.focus.on and frame.life.visible, "largado, tudo de volta na hora")
	await hud.dodge()
	check(frame.focus.on, "esquivou")
	hud.free()
	frame.free()


func test_a_power_in_use_and_a_form_that_ends_start_it() -> void:
	var suite = Power.new()
	suite.tree = tree
	var made: Array = await suite._play()
	var play = made[1]
	var frame: PlayerFrame = made[2]
	frame.focus.reset()
	var quiet := {"manifested": true, "form": "", "charge": 0.0, "energy": 5.0, "energy_max": 10.0, "casts": [], "air": {}}
	var cast := {"effect": "e-1", "start": 100}
	var casting := quiet.duplicate()
	casting.casts = [cast]
	check(not PowerPlay._casting(quiet, {}), "portar poder não é luta")
	check(PowerPlay._casting(casting, quiet) and not PowerPlay._casting(casting, casting), "um uso conta uma vez")
	play.live = func() -> Dictionary: return casting
	play._process(0.01)
	check(frame.focus.on, "o motor mostra o corpo usando um poder")
	frame.focus.reset()
	play.live = func() -> Dictionary: return quiet
	eq(await play.use("p-feixe"), "", "o motor aceitou o uso")
	check(frame.focus.on, "e com o mundo parado o aceite basta")
	frame.focus.reset()
	for ends: Variant in [null, 60000]:
		var view: Dictionary = Power.VIEW.duplicate(true)
		view["formId"] = "f-solar"
		view["formEndsInMs"] = ends
		play.view.set_view(view)
		play._note_form()
		eq(frame.focus.on, ends != null, "forma que acaba em %s" % [ends])
	made[0].free()


func test_the_key_and_the_option_are_in_the_settings() -> void:
	check(PlayPrefs.defaults().has("show_all"), "a tecla se troca nas Opções")
	var options = preload("res://Scenes/menu/options_screen.gd").new()
	options.settings = GameSettings.new()
	options.settings.path = "user://test_fight_focus.cfg"
	tree.root.add_child(options)
	check(options.fight_check.button_pressed, "ligada")
	options.fight_check.button_pressed = false
	check(not options.settings.fight_focus, "e desliga")
	options.free()
	DirAccess.remove_absolute(ProjectSettings.globalize_path("user://test_fight_focus.cfg"))


func _turn() -> Dictionary:
	return {"job": Turn.JOB.merged({"canGo": true}, true), "notices": [], "bills": [], "listings": []}
