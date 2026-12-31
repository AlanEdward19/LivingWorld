extends "res://tests/test_base.gd"
## #1374: a introdução: por cima do menu já montado (a abertura não espera), pula com qualquer tecla, clique ou botão, inteira só na
## primeira vez, com a música própria; a porta da cidade e a da logo são a mesma; e a logo no título.

const Intro := preload("res://Scenes/intro/intro.gd")
const Film := preload("res://Scenes/intro/intro_film.gd")
const Skyline := preload("res://Scenes/intro/intro_skyline.gd")
const Pen := preload("res://Scenes/intro/intro_pen.gd")
const PadMenus := preload("res://Scenes/pad_menus.gd")
const PATH := "user://test_intro_1374.cfg"


func after() -> void:
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))


func _open():
	var intro := Intro.new()
	intro.memory_path = PATH
	tree.root.add_child(intro)
	return intro


static func _key(pressed := true, echo := false) -> InputEventKey:
	var event := InputEventKey.new()
	event.keycode = KEY_J
	event.pressed = pressed
	event.echo = echo
	return event


func test_the_menu_is_already_there_under_the_intro() -> void:
	var boot = load("res://Scenes/boot.gd").new()
	boot.quit_fn = func(): pass
	eq(Intro.wanted(), false, "sem janela não há introdução")
	boot.intro_wanted = func() -> bool: return true
	tree.root.add_child(boot)
	var intro = boot.get_children().filter(func(n): return n is Intro)
	eq(intro.size(), 1, "a introdução abre com o jogo")
	check(boot.menu != null and boot.menu.title.visible, "e o título já está montado embaixo, no mesmo quadro")
	intro[0].memory_path = PATH
	boot.free()


func test_any_key_click_or_pad_button_skips_and_nothing_reaches_the_menu() -> void:
	var click := InputEventMouseButton.new()
	click.button_index = MOUSE_BUTTON_LEFT
	click.pressed = true
	click.position = Vector2(60, 30)
	click.global_position = click.position
	var pad := InputEventJoypadButton.new()
	pad.button_index = JOY_BUTTON_A
	pad.pressed = true
	var enter := _key()
	enter.keycode = KEY_ENTER
	PadMenus.set_on(true)
	for event: InputEvent in [enter, click, pad]:
		var pressed: Array = [0]
		var chosen: Array = [0]
		var button := Button.new()
		button.size = Vector2(200, 80)
		button.action_mode = BaseButton.ACTION_MODE_BUTTON_PRESS
		button.pressed.connect(func(): chosen[0] += 1)
		tree.root.add_child(button)
		button.grab_focus()
		tree.root.push_input(event, true)
		eq(chosen[0], 1, "sem a introdução, %s escolhe o botão" % event.get_class())
		_release(event)
		var intro = _open()
		intro.finished.connect(func(): pressed[0] += 1)
		tree.root.push_input(event, true)
		_release(event)
		tree.root.push_input(event, true) # quem aperta duas vezes, com a introdução ainda sumindo
		_release(event)
		eq(chosen[0], 1, "com ela, nem o aperto que pula nem o segundo chegam ao menu")
		check(await wait_until(func() -> bool: return not intro.film.visible), "o filme some")
		eq(pressed[0], 0, "antes de a música acabar")
		tree.root.push_input(event, true)
		_release(event)
		eq(chosen[0], 2, "e, sem filme na tela, o menu já responde")
		check(intro.leaving, "%s encerra na hora" % event.get_class())
		eq(intro.film.at < 0.5 or intro.short, true, "sem esperar o filme")
		check(await wait_until(func() -> bool: return pressed[0] == 1), "e some sozinha")
		await tree.process_frame
		eq(is_instance_valid(intro), false, "sem sobrar nada")
		button.free()
	PadMenus.set_on(false)


func _release(event: InputEvent) -> void:
	var up := event.duplicate()
	up.pressed = false
	tree.root.push_input(up, true)


func test_moving_the_mouse_or_releasing_a_key_does_not_skip() -> void:
	var intro = _open()
	for event: InputEvent in [InputEventMouseMotion.new(), _key(false), _key(true, true)]:
		tree.root.push_input(event, true)
	eq(intro.leaving, false, "só um aperto novo pula: nem o mouse, nem soltar, nem a tecla presa")
	intro.free()


func test_the_whole_film_plays_once_and_then_only_the_end() -> void:
	var first = _open()
	eq([first.short, first.film.at < 1.0], [false, true], "a primeira vez é inteira")
	first.leave()
	first.free()
	var second = _open()
	eq([second.short, second.film.at >= Film.DOOR], [true, true], "da segunda em diante, só a porta e a logo")
	check(Film.LENGTH - Film.DOOR <= 4.5 and Film.LENGTH <= 20.0, "curtas: %.1f s e %.1f s" % [Film.LENGTH, Film.LENGTH - Film.DOOR])
	second.film.at = Film.LENGTH
	second._process(0.01)
	check(second.leaving, "no fim, sai sozinha")
	second.free()


func test_the_intro_has_its_own_music() -> void:
	var stream := load(Intro.TRACK) as AudioStreamWAV
	check(stream != null and stream.stereo and stream.get_length() >= Film.LENGTH, "a faixa cobre o filme inteiro")
	eq(stream.loop_mode, AudioStreamWAV.LOOP_DISABLED, "e não se repete")


## A troca da cidade pela logo não se vê: a porta está no mesmo lugar e do mesmo tamanho dos dois lados.
func test_the_door_of_the_house_is_the_door_of_the_logo() -> void:
	var film := Film.new()
	film.set_anchors_preset(Control.PRESET_TOP_LEFT)
	film.size = Vector2(1600, 900)
	var door := Vector2(0, Skyline.GROUND - 158.0 * Film.DOOR_SCALE)
	var place := film._door_place(door, Film.CLOSE / Film.DOOR_SCALE)
	check(place.origin.distance_to(film.size * 0.5 - Vector2(512, 650) * Film.CLOSE) < 0.5, "mesmo lugar: %s" % place.origin)
	check(absf(place.get_scale().x - Film.CLOSE) < 0.001, "mesmo tamanho")
	for wide: float in [1200.0, 1600.0, 2100.0, 3200.0]:
		film.size = Vector2(wide, 900)
		check(film._close() * Film.WALL >= wide, "a parede cobre a tela de %d na troca" % wide)
	film.free()
	var svg := FileAccess.get_file_as_string("res://icon/icon.svg")
	for pair: Array in [Pen.VIOLET, Pen.TEAL, Pen.CORAL, Pen.LIGHT, [Pen.SHADE]]:
		for color: Color in pair:
			check("#" + color.to_html(false) in svg, "a cor %s é a da logo" % color.to_html(false))


func test_one_age_stands_at_a_time() -> void:
	for i in Skyline.AGES.size():
		var moment := Skyline.FIRST + Skyline.STEP * (i + 0.7)
		for other in Skyline.AGES.size():
			eq(Skyline.standing(other, moment), 1.0 if other == i else 0.0, "aos %.1f s, a época %d" % [moment, other])
	check(Skyline.FIRST + Skyline.STEP * Skyline.AGES.size() <= Film.DOOR, "e todas passam antes da porta")


func test_the_title_shows_the_logo() -> void:
	var title = load("res://Scenes/menu/title_screen.gd").new()
	tree.root.add_child(title)
	var logos: Array = title.find_children("logo", "TextureRect", true, false)
	eq(logos.size(), 1, "a logo no título")
	eq(logos[0].get_parent().text, "LIVING WORLD", "no lugar do nome")
	title.free()


## A logo é lida do arquivo: uma cópia recém-baixada, sem importação, abre o título; e o pacote de cada sistema a leva.
func test_the_logo_needs_no_import_and_goes_in_every_package() -> void:
	var brand = load("res://Scenes/menu/brand.gd")
	check("importer=\"keep\"" in FileAccess.get_file_as_string(brand.LOGO + ".import"), "sem importação")
	var logo: Texture2D = brand.texture()
	check(logo != null and logo.get_width() > 1200, "nítida em tela grande")
	eq(brand.texture(), logo, "desenhada uma vez só")
	var presets := ConfigFile.new()
	presets.load("res://export_presets.cfg")
	for i in 3:
		check(brand.LOGO.trim_prefix("res://") in String(presets.get_value("preset.%d" % i, "include_filter", "")), "no pacote %d" % i)
