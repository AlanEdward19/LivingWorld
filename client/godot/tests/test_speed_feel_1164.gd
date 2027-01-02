extends "res://tests/test_base.gd"
## #1164: correr muito acima de uma pessoa, na tela: a chuva e o gesto dos outros na escala do motor, a volta sem salto, as opções e a esquina sem parede.

const Scene := preload("res://Scenes/dev/speed_scene.gd")
const Feel := preload("res://Scenes/speed/speed_feel.gd")
const Streaks := preload("res://Scenes/speed/speed_streaks.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const PlayerBody := preload("res://Scenes/player_body.gd")
const GroundGrid := preload("res://Scenes/ground_grid.gd")

const FRAME := 1.0 / 60.0


func _scene(rain := "heavy") -> Scene:
	var scene := Scene.new()
	scene.build(tree, rain)
	scene.add(1, Vector2(4.5, 4.5))
	return scene


func test_rain_and_people_follow_the_scale_of_the_engine_and_come_back_without_a_jump() -> void:
	var scene := _scene()
	var rain: GPUParticles3D = scene.world_view.weather.rain
	for i in 30:
		scene.run(Vector2.RIGHT, 1.4, 1.0)
	check(scene.speed_feel == null and rain.speed_scale == 1.0, "andando, nada nasce")
	for i in 90:
		scene.run(Vector2.RIGHT, 24.0, 0.1)
	check(is_equal_approx(rain.speed_scale, 0.1), "a chuva na escala do motor: %.3f" % rain.speed_scale)
	check(is_equal_approx(NpcActor.world_share, 0.1), "o gesto dos outros também")
	var runner = scene.world_view.npc_nodes[1]
	var phase: float = runner._rig.phase
	var swing := 0.0
	for i in 30: # meio segundo de tela
		scene.run(Vector2.RIGHT, 24.0, 0.1)
		swing = maxf(swing, absf(runner._arms[0].rotation.x - runner._arms[1].rotation.x))
	var cycles: float = (runner._rig.phase - phase) / TAU * 2.0
	check(cycles > 0.9 and cycles < 7.0 and swing > 0.5, "quem corre mexe as pernas no ritmo dele, não no do mundo lento: %.1f passadas/s, braços %.2f" % [cycles, swing])
	check(scene.rig.speed_fov > 8.0, "a câmera abre: %.1f" % scene.rig.speed_fov)
	var last := rain.speed_scale
	for i in 60:
		scene.run(Vector2.RIGHT, maxf(24.0 - i, 0.0), 1.0)
		check(rain.speed_scale >= last - 0.0001 and rain.speed_scale - last < 0.15, "salto na chuva: %.3f para %.3f" % [last, rain.speed_scale])
		last = rain.speed_scale
	for i in 160:
		scene.run(Vector2.ZERO, 0.0, 1.0)
	check(scene.speed_feel == null, "parado, tudo se desfaz")
	eq(rain.speed_scale, 1.0, "a chuva de sempre")
	eq(scene.rig.speed_fov, 0.0, "a câmera de sempre")
	eq(NpcActor.world_share, 1.0, "o gesto de sempre")
	scene.free_all()


## #1597: a gota parada no ar tem o tamanho de uma gota (era de 8 cm) e some antes de encostar na câmera; o risco segue a vista de agora.
func test_a_drop_that_hangs_in_the_air_has_the_size_of_a_drop() -> void:
	var scene := _scene()
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	camera.make_current()
	for i in 60:
		scene.run(Vector2.RIGHT, 24.0, 0.02)
	var rain = scene.speed_feel.rain
	var metres: float = 1.0 / rain.Grid.units(1.0)
	var wide: float = float(rain._material.get_shader_parameter("bead_size")) * metres * 1.25
	check(wide >= 0.005 and wide <= 0.015, "a maior gota: %.1f cm" % (wide * 100.0))
	var fade: Vector2 = rain._material.get_shader_parameter("bead_fade") * metres
	check(fade.x >= 0.8 and fade.y > fade.x, "encostada na câmera não se vê: %s m" % fade)
	var weather = scene.world_view.weather
	var box: BoxMesh = weather.rain.draw_pass_1
	var kept := box.size
	box.size = kept * 20.0
	scene.run(Vector2.RIGHT, 24.0, 0.02)
	box.size = kept
	scene.run(Vector2.RIGHT, 24.0, 0.02)
	check(is_equal_approx(rain.drop.y, kept.y), "de volta ao corpo, o risco volta ao tamanho dele: %.2f" % rain.drop.y)
	scene.free_all()
	camera.free()


func test_the_run_opens_a_tunnel_in_drops_that_hang_in_the_air() -> void:
	var scene := _scene()
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	camera.make_current()
	for i in 90:
		scene.run(Vector2.RIGHT, 24.0, 0.1)
	var rain = scene.speed_feel.rain
	check(rain.visible and is_equal_approx(rain.weight, 1.0), "a chuva em volta")
	var before: Vector3 = rain.moved
	scene.run(Vector2.RIGHT, 24.0, 0.1)
	var fell: float = fposmod(before.y - rain.moved.y, rain.BOX.y)
	check(fell > 0.0 and fell < 16.0 * 1.2 * 0.1 * FRAME, "a gota quase para: %.4f u no quadro" % fell)
	var actor = scene.world_view.npc_nodes[1]
	var path: Array = scene.speed_feel._path
	check(path.size() >= 3 and path[-1][0].distance_to(actor.position) < 0.6 and path[0][0].x < actor.position.x - 1.0, "o túnel vai do corpo para trás")
	for i in 200:
		scene.run(Vector2.ZERO, 0.0, 1.0)
	check(scene.speed_feel == null, "e se fecha")
	eq(scene.world_view.weather._materials()[0].get_shader_parameter("keep"), 1.0, "a chuva de sempre volta inteira")
	scene.free_all()
	var dry := _scene("")
	for i in 60:
		dry.run(Vector2.RIGHT, 24.0, 0.1)
	check(not dry.speed_feel.rain.visible, "sem chuva, nada")
	dry.free_all()
	camera.free()


func test_the_options_turn_down_the_lines_and_the_camera() -> void:
	var scene := _scene()
	scene.settings.speed_lines = 0.0
	scene.settings.speed_view = 0.0
	for i in 60:
		scene.run(Vector2.RIGHT, 24.0, 0.1)
	check(not scene.speed_feel.lines.visible, "sem linhas")
	check(scene.rig.speed_fov == 0.0 and scene.rig.speed_lean == 0.0, "câmera parada")
	scene.free_all()


func test_outside_sounds_are_muffled_and_the_bus_is_given_back() -> void:
	var scene := _scene()
	var bus := AudioServer.get_bus_index("SFX")
	var before := AudioServer.get_bus_effect_count(bus)
	for i in 90:
		scene.run(Vector2.RIGHT, 24.0, 0.1)
	check(scene.speed_feel._filter.cutoff_hz < 1500.0 and scene.speed_feel._pitch.pitch_scale < 0.7, "abafa e desce de tom")
	check(scene.speed_feel.wind.volume_db > -20.0, "o vento vem à frente")
	scene.free_all()
	eq(AudioServer.get_bus_effect_count(bus), before, "efeitos retirados")


func test_who_runs_too_fast_is_a_streak_for_the_common_eye_and_whole_for_another_runner() -> void:
	var scene := _scene()
	var other = scene.add(2, Vector2(2.5, 7.5))
	var streaks := Streaks.new(scene.world_view)
	streaks.observe(2, other, true)
	other.stepping = true
	other.routed = true
	for i in 30:
		other.position.x += 0.25
		streaks.step(i * FRAME)
	check(other.blurred and not other._body.visible and streaks.drawn(2) >= 3, "só o rastro: %d" % streaks.drawn(2))
	NpcActor.world_share = 0.1
	streaks.step(31 * FRAME)
	check(not other.blurred and other._body.visible, "quem corre também o vê inteiro")
	NpcActor.world_share = 1.0
	streaks.observe(2, other, false)
	streaks.step(5.0)
	check(not streaks.busy() and other._body.visible, "parou: volta a ser visto")
	scene.free_all()


## Um corredor em L de uma célula de largura, em janela de 24 × 24.
func _corridor() -> GroundGrid:
	var size := 24
	var open := func(x: int, y: int) -> bool: return (y == 2 and x >= 1 and x <= 20) or (x == 20 and y >= 2 and y <= 20) or (y == 20 and x >= 3 and x <= 20)
	var mask: Array = []
	for y in size:
		for x in size:
			var bits := 0
			for dy in range(-1, 2):
				for dx in range(-1, 2):
					if open.call(x + dx, y + dy) and open.call(x, y) and (dx == 0 or dy == 0):
						bits |= 1 << ((dy + 1) * 3 + (dx + 1))
			mask.append(bits)
	return GroundGrid.from_body({"x": 0, "y": 0, "size": size, "mask": mask})


func test_top_speed_around_corners_never_crosses_a_wall() -> void:
	for scale: float in [0.1, 1.0]:
		var body := PlayerBody.new()
		body.ground = _corridor()
		check(body.ground.is_valid(), "a máscara do teste")
		body.place(Vector2(1.5, 2.5))
		var speed := 24.0 / 1.5 * scale
		for leg: Array in [[Vector2.RIGHT, Vector2(20, 2)], [Vector2(0.2, 1).normalized(), Vector2(20, 20)], [Vector2.LEFT, Vector2(3, 20)]]:
			for i in 1200:
				body.advance(leg[0], speed, FRAME)
				var cell := Vector2i(body.pos.floor())
				var inside := (cell.y == 2 and cell.x >= 1 and cell.x <= 20) or (cell.x == 20 and cell.y >= 2 and cell.y <= 20) or (cell.y == 20 and cell.x >= 3 and cell.x <= 20)
				check(inside, "atravessou em %s" % body.pos)
				if not inside or cell == Vector2i(leg[1]):
					break
		eq(Vector2i(body.pos.floor()), Vector2i(3, 20), "a %.1f do tempo, chega ao fim do percurso" % scale)


func test_the_aim_leans_to_who_is_near_it_when_the_world_does_not_slow() -> void:
	var scene := _scene("")
	scene.add(2, Vector2(4.5, 8.5))
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	camera.position = Vector3(4.5 * 1.0, 1.2, 2.0)
	camera.look_at(scene.world_view.npc_nodes[2].position + Vector3(0, 0.6, 0))
	camera.make_current()
	var wire = load("res://Scenes/power/power_wire.gd")
	var middle: Vector2 = camera.get_viewport().get_visible_rect().size / 2.0
	eq(wire.near_aim(camera, middle, scene.world_view.npc_nodes, 1), 2, "a pessoa sob a mira")
	eq(wire.near_aim(camera, Vector2.ZERO, scene.world_view.npc_nodes, 1), -1, "longe da mira, ninguém")
	camera.free()
	scene.free_all()


func test_a_starving_runner_is_warned_breathes_hard_and_the_trail_fails() -> void:
	var scene := _scene("")
	for i in 90:
		scene.run(Vector2.RIGHT, 24.0, 0.2)
	check(scene.speed_feel.warning == null, "alimentado, nenhum aviso nem som nasce")
	scene.player_hud.run_held = "hunger" # o motor manda sempre os dois
	scene.player_hud.run_fed = 0.5
	for i in 120:
		scene.run(Vector2.LEFT, 24.0, 0.2)
	var feel = scene.speed_feel
	check(feel.warning != null and feel.warning.visible and feel.warning.text.contains("Coma"), "o aviso diz o que fazer")
	check(is_equal_approx(snappedf(feel.fed, 0.01), 0.5) and absf(feel.trail.fed - 0.5) < 0.01, "o rastro sabe da fome: %.2f" % feel.fed)
	scene.player_hud.run_fed = 0.1
	for i in 120:
		scene.run(Vector2.RIGHT, 24.0, 0.2)
	check(feel.warning.text.contains("desmaiar"), "perto do fim, o aviso é outro")
	scene.player_hud.run_fed = 1.0
	scene.player_hud.run_held = ""
	for i in 160:
		scene.run(Vector2.LEFT, 24.0, 0.2)
	check(not feel.warning.visible, "comeu: o aviso some")
	scene.free_all()


## Saiu do frio: enquanto o aviso some ele diz o mesmo, e nunca uma causa que o motor não deu.
func test_a_warning_never_changes_its_reason_while_it_fades() -> void:
	var scene := _scene("")
	for why in ["cold", "tired", "weakness", "breath", "energy", "hunger"]:
		scene.player_hud.run_fed = 0.6
		scene.player_hud.run_held = why
		for i in 90:
			scene.run(Vector2.RIGHT, 24.0, 0.2)
		var said: String = scene.speed_feel.warning.text
		eq(said, scene.speed_feel.warning_of(why, 0.6))
		scene.player_hud.run_fed = 1.0
		scene.player_hud.run_held = ""
		for i in 160:
			scene.run(Vector2.RIGHT, 24.0, 0.2)
			check(not scene.speed_feel.warning.visible or scene.speed_feel.warning.text == said, "%s virou: %s" % [why, scene.speed_feel.warning.text])
		check(not scene.speed_feel.warning.visible, "%s: o aviso some" % why)
	eq(scene.speed_feel.warning_of("", 0.6), "", "sem causa, sem texto")
	scene.free_all()


func test_the_screen_says_why_the_run_fails_and_how_far_the_ceiling_is() -> void:
	var scene := _scene("")
	for i in 90:
		scene.run(Vector2.RIGHT, 24.0, 0.2)
	var feel = scene.speed_feel
	check(feel.gauge == null, "sem teto dito pelo motor, nenhum medidor nasce")
	scene.player_hud.run_ceiling = 0.95
	scene.player_hud.run_left_s = 2.0
	scene.player_hud.world_scale = 0.2
	scene.player_hud.run_grip = 0.3
	for i in 60:
		scene.run(Vector2.LEFT, 24.0, 0.2)
	check(feel.gauge != null and feel.gauge.visible and is_equal_approx(feel.gauge.near, 0.95), "o medidor mostra o teto")
	check(absf(feel.gauge.left_s - 2.0) < 0.01, "o fôlego é dito em segundos de quem joga: %.2f" % feel.gauge.left_s)
	check(feel.warning.visible and feel.warning.text.contains("escorregadio"), "o chão que não segura é avisado")
	scene.player_hud.run_fed = 0.4
	for why in ["cold", "tired", "weakness", "energy", "hunger"]:
		scene.player_hud.run_held = why
		for i in 60:
			scene.run(Vector2.RIGHT, 24.0, 0.2)
		eq(feel.warning.text, feel.warning_of(why, 0.4), "o porquê: %s" % why)
	scene.player_hud.run_skid = 0.7
	scene.run(Vector2.LEFT, 24.0, 0.2)
	check(feel.warning.visible and feel.warning.text.contains("Derrapando"), "a derrapagem avisa antes da queda")
	scene.player_hud.run_skid = 0.0
	scene.player_hud.run_ceiling = 0.0
	scene.run(Vector2.LEFT, 24.0, 0.2)
	check(not feel.gauge.visible, "parou: o medidor some")
	scene.free_all()


func test_the_look_of_the_run_comes_from_the_data_of_the_scenario() -> void:
	var Presentation = load("res://Scenes/power/presentation.gd")
	var catalog = Presentation.parse({"runs": [{"id": "a", "form": "arc", "colors": ["ffb03a", "e0361c"], "steps": [8, 12, 20, 343]},
		{"id": "b", "form": "nuvem", "colors": ["5fe6cf"]}]})
	eq(catalog.runs["a"].form, "arc", "a forma do rastro")
	eq(int(catalog.runs["a"].step_at(13.0)), 2, "o degrau é o do dado")
	check(catalog.errors.any(func(line: String) -> bool: return line.contains("runs[1]")), "forma desconhecida é dita: %s" % [catalog.errors])


func test_the_run_is_heard_where_it_happens_and_the_passer_changes_pitch() -> void:
	var Sound = load("res://Scenes/speed/speed_sound.gd")
	Sound.prepare()
	for i in 200:
		if not Sound._made.is_empty():
			break
		await tree.process_frame
	eq(Sound._made.size(), 5, "os sons são feitos aqui mesmo")
	var ear := Vector3(0, 0, 3)
	check(Sound.shift(Vector3(-20, 0, 0), Vector3(28, 0, 0), ear) > 1.05, "quem vem soa mais agudo")
	check(Sound.shift(Vector3(20, 0, 0), Vector3(28, 0, 0), ear) < 0.95, "quem se afasta, mais grave")
	var sound = Sound.new()
	tree.root.add_child(sound)
	sound.burst(2)
	sound.follow(Vector3.ZERO, Vector3(28, 0, 0), 1.0, 0.0)
	sound.follow(Vector3.ZERO, Vector3(10, 0, 0), 0.0, 0.9)
	sound.follow(Vector3.ZERO, Vector3(5, 0, 0), 0.0, 0.9)
	eq(sound.played, ["burst", "rush", "skid"] as Array[String], "arranque, passagem e uma só raspada por freada")
	check(not sound._rush.playing, "parou de correr: o sopro cala")
	sound.free()
