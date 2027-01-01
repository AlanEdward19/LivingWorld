extends "res://tests/test_base.gd"
## #1365, #1366: construir a casa e o celular seguem a regra das janelas (#1442, #1446): soltam o mouse e o devolvem, o clique não chega ao mundo e os painéis
## cabem na tela em qualquer tamanho.

const Click := preload("res://tests/test_click_1446.gd")
const Base := preload("res://tests/test_buy_mode.gd")
const PhoneView := preload("res://Scenes/phone/phone_view.gd")

var _click


func _playing() -> Array:
	_click = Click.new()
	_click.tree = tree
	var made: Array = await _click._playing({"kind": "person", "id": 9})
	made[0].player_hud._foes[9] = Time.get_ticks_msec() # na briga: sem janela, o clique é golpe
	made[0].rig.set_mode(made[0].rig.THIRD)
	made[0].rig.set_cursor_captured(true)
	return made


func _phone(app) -> Control:
	for node in app._ui.find_children("*", "", true, false): # a interface em uso (o preparo dos testes monta duas)
		if node.get_script() == PhoneView:
			return node
	return null


func test_both_free_the_mouse_and_give_it_back() -> void:
	var made := await _playing()
	var app = made[0]
	for window: Control in [app.buy_mode, _phone(app)]:
		window.visible = true
		check(not app.rig.cursor_captured, "%s: o mouse aparece" % window)
		check(app.player_hud.input_blocked.call(), "%s: o corpo não anda" % window)
		window.visible = false
		check(app.rig.cursor_captured, "%s: fechou, volta a olhar" % window)
	await _click._kit._end(made)


func test_a_click_never_goes_through_to_the_world() -> void:
	var made := await _playing()
	var app = made[0]
	for window: Control in [app.buy_mode, _phone(app)]:
		window.visible = true
		await tree.process_frame
		await _click._kit._tap(app, Click.LEFT)
		eq(_click._asked(made[1]), [0, 0, 0], "%s: nem andar, nem golpear, nem interagir" % window)
		window.visible = false
		await tree.process_frame
	app.rig.set_cursor_captured(true)
	await _click._kit._tap(app, Click.LEFT)
	eq(_click._asked(made[1]), [0, 1, 0], "sem janela, o golpe sai")
	await _click._kit._end(made)


func test_the_panels_fit_small_and_wide_screens() -> void:
	var base = Base.new()
	base.tree = tree
	var made := await _playing()
	var app = made[0]
	var center: Control = app._ui.get_node("Center")
	var mode = app.buy_mode
	mode.home = Base.HOME.duplicate(true)
	mode.visible = true
	mode._rebuild()
	app._ui.set_anchors_preset(Control.PRESET_TOP_LEFT)
	for size in [Vector2(1280, 720), Vector2(1600, 900), Vector2(3200, 900)]:
		app._ui.size = size
		await tree.process_frame
		await tree.process_frame
		for panel: Control in [mode._top, mode._side, mode._rooms_panel, mode._foot]:
			if panel.visible:
				check(center.get_global_rect().grow(1.0).encloses(panel.get_global_rect()), "%s: %s em %s" % [size, panel.get_global_rect(), center.get_global_rect()])
	mode.visible = false
	var phone := _phone(app)
	phone.visible = true
	for size in [Vector2(1280, 720), Vector2(3200, 900)]:
		app._ui.size = size
		await tree.process_frame
		await tree.process_frame
		check(center.get_global_rect().encloses(phone.get_global_rect()), "%s: celular em %s" % [size, phone.get_global_rect()])
	phone.visible = false
	await _click._kit._end(made)
