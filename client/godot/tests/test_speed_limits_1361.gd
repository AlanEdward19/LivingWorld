extends "res://tests/test_base.gd"
## #1361: o que a corrida extrema não pode deixar para trás: pose no corpo que se largou, som abafado no próximo mundo, câmera na parede, freada falsa na pausa,
## corredor sem marca nenhuma, clarão rápido demais para quem pediu calma.

const Scene := preload("res://Scenes/dev/speed_scene.gd")
const Feel := preload("res://Scenes/speed/speed_feel.gd")
const Streaks := preload("res://Scenes/speed/speed_streaks.gd")
const Trail := preload("res://Scenes/speed/speed_trail.gd")
const Body := preload("res://Scenes/speed/speed_body.gd")
const Warm := preload("res://Scenes/speed/speed_warm.gd")
const Gauge := preload("res://Scenes/speed/speed_gauge.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const AppScene := preload("res://Scenes/app.gd")
const Grid := preload("res://Scenes/grid.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")

const FRAME := 1.0 / 60.0


func _running(frames := 90, scale := 0.1) -> Scene:
	var scene := Scene.new()
	scene.build(tree, "")
	scene.add(1, Vector2(4.5, 4.5))
	for i in frames:
		scene.run(Vector2.RIGHT, 24.0, scale)
	return scene


func test_the_body_left_behind_stands_up_again() -> void:
	for how in ["troca", "ninguém", "fim"]:
		var scene := _running()
		var old = scene.world_view.npc_nodes[1]
		check(old._rig.rush > 0.3, "correndo, ele se deita: %.2f" % old._rig.rush)
		old._rig.bank = 0.2
		match how:
			"troca":
				scene.add(2, Vector2(8.5, 8.5))
				scene.player_hud.npc_id = 2
				scene.speed_feel.step(FRAME)
			"ninguém":
				scene.player_hud.is_active = false
				scene.speed_feel.step(FRAME)
			"fim":
				scene.player_hud.is_active = false
				scene.speed_feel.undo()
		check(old._rig.rush == 0.0 and old._rig.bank == 0.0, "%s: o corpo largado fica em pé: %.2f e %.2f" % [how, old._rig.rush, old._rig.bank])
		scene.free_all()


func test_leaving_the_world_in_the_middle_of_a_run_gives_back_the_scale_and_the_sound() -> void:
	var scene := _running()
	var bus := AudioServer.get_bus_index("SFX")
	check(NpcActor.world_share < 0.2 and AudioServer.get_bus_effect_count(bus) >= 2, "correndo, o mundo é lento e abafado")
	var app := AppScene.new() # o jogo de verdade, só com o que a saída toca
	app.world_view = null
	app.speed_feel = scene.speed_feel
	scene.speed_feel.app = {"world_view": scene.world_view, "rig": null, "feedback": null, "speed_feel": null, "player_hud": scene.player_hud}
	app._exit_tree()
	eq(NpcActor.world_share, 1.0, "o próximo mundo começa no tempo de todos")
	eq(AudioServer.get_bus_effect_count(bus), 0, "e sem o som abafado")
	app.free()
	scene.speed_feel = null
	scene.free_all()


## O dono viu a corrida "parar" a cada aumento de velocidade: a câmera avançava e recuava em cada degrau. Ela só abre, sem voltar, e fecha devagar na freada.
func test_the_camera_only_opens_while_he_speeds_up_and_closes_slowly() -> void:
	var scene := Scene.new()
	scene.build(tree, "")
	scene.add(1, Vector2(4.5, 4.5))
	var last := 0.0
	var punched := 0.0
	var leap := 0.0
	for i in 300: # sobe todos os degraus, de 8 a 260 m/s
		var mps := 8.0 * exp(i / 300.0 * log(260.0 / 8.0))
		scene.run(Vector2.RIGHT, mps, clampf(11.0 / mps, 0.07, 1.0))
		check(scene.rig.speed_fov >= last - 0.001, "quadro %d: a câmera voltou, de %.3f a %.3f graus" % [i, last, scene.rig.speed_fov])
		leap = maxf(leap, scene.rig.speed_fov - last)
		last = scene.rig.speed_fov
		if scene.speed_feel != null:
			punched = maxf(punched, scene.speed_feel._punch)
	check(punched > 0.5, "houve degraus")
	check(last > 15.0, "abriu: %.1f" % last)
	check(leap < 0.5, "sem salto num quadro: %.2f graus" % leap)
	for i in 60: # um segundo parado
		scene.run(Vector2.ZERO, 0.0, 1.0)
		check(scene.rig.speed_fov <= last + 0.001 and last - scene.rig.speed_fov < 1.2, "volta devagar: de %.2f a %.2f" % [last, scene.rig.speed_fov])
		last = scene.rig.speed_fov
	scene.free_all()


func test_a_pause_is_not_a_brake() -> void:
	var scene := _running()
	var feel = scene.speed_feel
	var rush: float = scene.world_view.npc_nodes[1]._rig.rush
	var clock: float = feel.trail._clock
	var points: int = feel.trail._points.size()
	NpcActor.frozen = true
	for i in 60:
		scene.run(Vector2.ZERO, 24.0, 0.1)
	check(feel._slowing < 0.01 and is_equal_approx(scene.world_view.npc_nodes[1]._rig.rush, rush), "não se joga para trás: %.2f" % feel._slowing)
	check(is_equal_approx(feel.trail._clock, clock) and feel.trail._points.size() == points, "o rastro fica parado no ar")
	check(not "skid" in feel.trail.sound.played, "nem raspa o chão")
	check(feel.wind.stream_paused, "o vento cala")
	NpcActor.frozen = false
	scene.run(Vector2.ZERO, 24.0, 0.1) # um quadro até o corpo voltar a andar
	for i in 10:
		scene.run(Vector2.RIGHT, 24.0, 0.1)
	check(feel._slowing < 0.05 and not feel.wind.stream_paused, "e segue correndo: %.2f" % feel._slowing)
	scene.free_all()


func test_the_sound_and_the_trail_of_another_runner_hold_in_a_pause() -> void:
	Trail.Sound.prepare()
	for i in 200: # os sons são feitos numa tarefa de fundo
		if not Trail.Sound._made.is_empty():
			break
		await tree.process_frame
	var scene := Scene.new()
	scene.build(tree, "")
	var other = scene.add(2, Vector2(2.5, 7.5))
	var streaks := Streaks.new(scene.world_view)
	_send(streaks, 2, other)
	for i in 20:
		other.position.x += 0.25
		streaks.step(i * FRAME)
	check(streaks._runs[2].trail.sound._rush.playing, "ele passa e se ouve")
	for i in 3: # o som no lugar começa no quadro de física
		await tree.physics_frame
	NpcActor.frozen = true
	other.stepping = false
	streaks.step(20 * FRAME)
	streaks.step(20 * FRAME)
	check(streaks._runs[2].trail.sound._rush.stream_paused, "o sopro em laço cala")
	check(other.blurred, "a passagem fica como estava")
	NpcActor.frozen = false
	streaks.clear()
	scene.free_all()


func _send(streaks, id: int, actor) -> void:
	actor.stepping = true
	actor.routed = true
	streaks.observe(id, actor, true)


func test_with_many_runners_none_is_invisible_and_the_nearest_get_the_whole_trail() -> void:
	var scene := Scene.new()
	scene.build(tree, "")
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	camera.make_current()
	var streaks := Streaks.new(scene.world_view)
	var people := {}
	for id in range(10, 19): # os primeiros são os mais longe
		people[id] = scene.add(id, Vector2(2.5, 40.0 - (id - 10) * 4.0))
		_send(streaks, id, people[id])
	for i in 200:
		for id in people:
			people[id].position.x += 0.1
		streaks.step(i * FRAME)
		if i % 20 == 5:
			var shown := 0
			for id in people:
				check(people[id].blurred, "corre rápido demais para se ver")
				shown += int(streaks.drawn(id) > 0)
			eq(shown + streaks.marked(), people.size(), "quadro %d: cada um deixa a sua marca" % i)
	eq(streaks.holders(), Streaks.MOST, "as vagas")
	for id in range(13, 19):
		check(streaks._runs[id].trail != null, "o %d está perto: rastro inteiro" % id)
	streaks.observe(18, people[18], false)
	for i in range(200, 240):
		for id in people:
			people[id].position.x += 0.1
		streaks.step(i * FRAME)
	check(streaks._runs[12].trail != null, "a vaga livre passa ao mais perto que esperava")
	streaks.clear()
	eq(streaks.marked(), 0, "e tudo se desfaz")
	for id in people: # sete: sai um que tinha a vaga e a lista cabe inteira nas seis
		if id >= 12:
			people[id].stepping = true
			streaks.observe(id, people[id], true)
	streaks.step(10.0)
	var idle: int = streaks._runs.keys().filter(func(id: int) -> bool: return streaks._runs[id].trail == null)[0]
	streaks.forget(12 if idle != 12 else 13)
	for i in 40:
		for id in people:
			people[id].position.x += 0.1
		streaks.step(10.0 + i * FRAME)
	check(streaks._runs.size() == 6 and streaks.holders() == 6, "com seis, todos têm rastro inteiro: %d" % streaks.holders())
	streaks.clear()
	camera.free()
	scene.free_all()


func test_a_faster_clock_is_not_a_faster_runner() -> void:
	for quick: float in [1.0, 3.0]:
		var scene := Scene.new()
		scene.build(tree, "")
		scene.add(1, Vector2(4.5, 4.5))
		scene.player_hud.quick = quick
		for i in 90:
			scene.run(Vector2.RIGHT, 12.0, 1.0)
		check(absf(scene.speed_feel.pace - 12.0) < 0.6 and absf(scene.speed_feel.trail.mps - 12.0) < 0.6,
			"a %d×, 12 m/s: %.1f na tela e %.1f no rastro" % [quick, scene.speed_feel.pace, scene.speed_feel.trail.mps])
		scene.free_all()


func test_less_flashing_means_at_most_three_changes_a_second() -> void:
	for scale: float in [0.1, 1.0]:
		var scene := Scene.new()
		scene.build(tree, "")
		scene.settings.reduce_flash = true
		scene.add(1, Vector2(4.5, 4.5))
		scene.player_hud.quick = 3.0
		for i in 60:
			scene.run(Vector2.RIGHT, 24.0, scale)
		var trail: Trail = scene.speed_feel.trail
		var before := floorf(trail._beats)
		for i in 120:
			scene.run(Vector2.RIGHT, 24.0, scale)
		check(floorf(trail._beats) - before <= 6.0, "%d mudanças em 2 s" % (floorf(trail._beats) - before))
		eq(trail._wake.material_override.get_shader_parameter("apart"), 0.0, "e o rastro inteiro muda junto")
		scene.free_all()


func test_the_gauge_stays_above_the_notices() -> void:
	var gauge := Gauge.new()
	var app := AppScene.new()
	check(gauge.offset_bottom <= app.COMPACT_TOASTS_TOP, "o medidor acaba em %d, os avisos começam em %d" % [gauge.offset_bottom, app.COMPACT_TOASTS_TOP])
	gauge.free()
	app.free()


func test_every_drawing_of_the_run_is_known_before_the_first_one() -> void:
	var holder := Node3D.new()
	tree.root.add_child(holder)
	for item in Warm.steps(holder):
		item.call()
	var seen := {}
	for node in holder.find_children("*", "", true, false):
		var material: Variant = node.material_override if node is GeometryInstance3D else node.material if node is CanvasItem else null
		if material is ShaderMaterial:
			seen[material.shader] = true
	for path in ["body", "body_skin", "wake", "debris", "burst", "mark", "screen", "screen_plain", "gust_part"]:
		check(seen.has(load("res://shaders/speed/%s.gdshader" % path)), "falta aquecer %s" % path)
	check(seen.has(preload("res://Scenes/speed/speed_rain.gd").shader()), "falta aquecer a chuva")
	var many := {}
	for node: MultiMeshInstance3D in holder.find_children("*", "MultiMeshInstance3D", true, false):
		many[node.material_override.shader] = node.multimesh.use_custom_data or node.multimesh.use_colors
	for shader in [Trail.BODY, Trail.DEBRIS, load("res://shaders/speed/mark.gdshader"), preload("res://Scenes/speed/speed_rain.gd").shader()]:
		check(many.get(shader, false), "a corrida desenha em lote; aquecido solto, compilaria de novo: %s" % shader.resource_path)
	holder.free()


func test_the_cloth_of_the_run_is_known_in_every_shape_of_the_clothes() -> void:
	var scene := _running(1)
	var actor = scene.world_view.npc_nodes[1]
	var holder := Node3D.new()
	tree.root.add_child(holder)
	for item in Warm.steps(holder, [actor]):
		item.call()
	var ready := {}
	for node: MeshInstance3D in holder.find_children("*", "MeshInstance3D", true, false):
		if node.material_override is ShaderMaterial and node.material_override.shader == preload("res://shaders/speed/gust_part.gdshader"):
			ready[_form(node.mesh)] = true
	for part in preload("res://Scenes/speed/speed_gusts.gd").parts_of(actor):
		check(part[2] == null or ready.has(_form(part[0].mesh)), "falta uma forma de pano: %s" % part[0].name)
	holder.free()
	scene.free_all()


## #1396: ao sol, a luz do rastro de quem se vê por inteiro não aparece no chão e custava um desenho a mais da rua: não acende. À noite, ou no rastro dos outros, acende.
func test_the_glow_the_sun_hides_is_not_lit() -> void:
	Levels.put("blur", 2)
	for case in [[1.0, true, false], [0.0, true, true], [1.0, false, true]]:
		var scene := _running(1, 0.2)
		scene.look = preload("res://Scenes/speed/speed_look.gd").parse(preload("res://Scenes/dev/speed_shots.gd").ARC)
		for i in 60:
			scene.run(Vector2.RIGHT, 24.0, 0.2)
		var trail = scene.speed_feel.trail
		trail._day = case[0]
		trail.shadowing = case[1]
		for i in 30:
			trail._draw_light(true, trail.LIGHT_S)
		eq([trail._lamp.visible, trail._after.visible], [case[2], case[2]], "dia %s, corpo à vista %s" % [case[0], case[1]])
		scene.free_all()
	Levels.restore({})


func test_the_light_version_keeps_the_lines_and_drops_the_blur_and_the_second_light() -> void:
	var looks := preload("res://Scenes/speed/speed_look.gd")
	for full in [true, false]:
		Levels.put("blur", 2 if full else 1)
		eq(looks.full, full, "a opção decide")
		var scene := _running(1, 0.2)
		scene.look = looks.parse(preload("res://Scenes/dev/speed_shots.gd").ARC)
		scene.world_view.weather.glow = 0.0
		for i in 200:
			scene.run(Vector2.RIGHT, 24.0, 0.2)
		var feel = scene.speed_feel
		check(feel.lines.visible, "as linhas ficam nas duas")
		eq(feel.lines.material.shader == feel.LINES, full, "só na completa o borrão relê a tela")
		check(feel.trail._lamp.visible, "a luz que segue o corpo fica: %.2f" % feel.trail._lamp.light_energy)
		eq(feel.trail._after.visible, full, "a segunda luz só na completa")
		scene.free_all()
	Levels.restore({})
	eq(looks.full, false, "de fábrica, a leve")
	Levels.put("blur", 0)
	eq(looks.full, false, "desligada, a leve")
	Levels.restore({})


func test_the_lens_and_the_run_never_blur_together() -> void:
	var lens := preload("res://Scenes/render/lens.gd").new()
	tree.root.add_child(lens)
	var eye := Camera3D.new()
	tree.root.add_child(eye)
	for level in [1, 2, 1, 0]: # troca a meio da corrida, com a lente já borrando
		Levels.put("blur", level)
		var scene := _running(1, 1.0)
		for i in 30:
			scene.run(Vector2.RIGHT, 24.0, 1.0)
			eye.position.x += Grid.units(60.0) * FRAME
			lens.yields = scene.speed_feel.rules_the_view()
			lens.step(FRAME, eye, true, Vector3.INF, 1.0)
			check(not (scene.speed_feel.lines.visible and lens.blur != null and lens.blur.visible), "nível %d, quadro %d: dois borrões" % [level, i])
		var feel = scene.speed_feel
		eq(feel.lines.visible and feel.lines.material.shader == feel.LINES, level == 2, "nível %d: o borrão da corrida" % level)
		scene.free_all()
		lens.yields = false # sem a corrida (queda, veículo), o da lente volta
		for i in 30:
			eye.position.x += Grid.units(60.0) * FRAME
			lens.step(FRAME, eye, true, Vector3.INF, 1.0)
		eq(lens.blur != null and lens.blur.visible, level > 0, "nível %d: o borrão da lente" % level)
	Levels.restore({})
	eye.free()
	lens.free()


func test_at_a_high_frame_rate_the_effects_do_not_run_in_every_frame_and_look_the_same() -> void:
	var seen := []
	for fps in [60.0, 240.0]:
		var scene := _running(1, 0.2)
		var changes := 0
		var was := -1.0
		for i in int(fps * 1.5):
			scene.run(Vector2.RIGHT, 24.0, 0.2, 1.0 / fps)
			changes += int(scene.speed_feel._phase != was)
			was = scene.speed_feel._phase
		check(changes <= 115, "%d quadros por segundo: %d contas em 1,5 s" % [fps, changes])
		seen.append([scene.speed_feel.pace, scene.speed_feel.trail.step, scene.rig.speed_fov])
		scene.free_all()
	for i in 3:
		check(absf(seen[0][i] - seen[1][i]) < 0.06 * maxf(seen[0][i], 1.0), "a 60 e a 240 quadros, o mesmo: %s" % [seen])


func _form(mesh: Mesh) -> int:
	return mesh.surface_get_format(0) if mesh is ArrayMesh else -1


func test_the_first_silhouette_does_not_read_the_whole_body_in_one_frame() -> void:
	var scene := _running(1)
	var actor = scene.world_view.npc_nodes[1]
	Body._read.clear()
	var frames := 0
	var most := 0
	var ready := false
	while not ready and frames < 500:
		var before: int = Body._read.size()
		ready = Body.read_ahead(actor, 0)
		most = maxi(most, Body._read.size() - before)
		frames += 1
	check(ready, "acaba de ler")
	eq(most, 1, "sem tempo sobrando, uma malha por quadro")
	var known: int = Body._read.size()
	check(known > 4, "o corpo tem várias peças: %d" % known)
	Body.of(actor, {})
	eq(Body._read.size(), known, "a silhueta não lê mais nada da placa")
	scene.free_all()


func test_what_is_taken_in_the_arms_shows_in_the_silhouette_and_meshes_are_read_once() -> void:
	var scene := _running(200, 0.2)
	var actor = scene.world_view.npc_nodes[1]
	var trail: Trail = scene.speed_feel.trail
	check(trail._poses.size() == Trail.POSES, "as imagens da passada: %d" % trail._poses.size())
	var mesh = trail._poses[0][0].mesh
	var known: int = Body._read.size()
	var second = scene.add(2, Vector2(9.5, 9.5))
	Body.of(second, {})
	var grew: int = Body._read.size() - known
	Body.of(second, {})
	eq(Body._read.size(), known + grew, "a malha já lida não se lê de novo")
	var load_node := MeshInstance3D.new()
	load_node.mesh = BoxMesh.new()
	load_node.material_override = StandardMaterial3D.new()
	actor._body.add_child(load_node)
	for i in 400:
		scene.run(Vector2.RIGHT if i % 200 < 100 else Vector2.LEFT, 24.0, 0.2)
	check(not trail._poses.is_empty() and trail._poses[0][0].mesh != mesh, "com alguém no colo, a imagem é outra")
	scene.free_all()


func test_the_pause_holds_the_run_at_the_click_before_the_engine_answers() -> void:
	var scene := _running()
	var feel = scene.speed_feel
	var clock: float = feel.trail._clock
	scene.player_hud.halted = true # o menu abriu; o relógio do motor ainda diz que corre
	check(not NpcActor.frozen, "o motor ainda não respondeu")
	for i in 30:
		scene.run(Vector2.ZERO, 24.0, 0.1)
	check(is_equal_approx(feel.trail._clock, clock) and feel._slowing < 0.01, "já está tudo parado: %.2f" % feel._slowing)
	scene.free_all()


func test_what_is_left_in_the_air_follows_the_clock_at_three_times() -> void:
	var scene := _running(60, 1.0)
	var trail: Trail = scene.speed_feel.trail
	trail.let_go()
	NpcActor.world_rate = 3.0 / 3600.0
	var before: float = trail._clock
	trail._process(0.1)
	check(absf(trail._clock - before - 0.3) < 0.001, "o rastro solto: %.3f" % (trail._clock - before))
	var gusts = load("res://Scenes/speed/speed_gusts.gd").of(scene.world_view)
	before = gusts.now
	gusts._process(0.1)
	check(absf(gusts.now - before - 0.3) < 0.001, "a rajada: %.3f" % (gusts.now - before))
	NpcActor.world_rate = 0.0
	scene.speed_feel.trail = null
	scene.free_all()


func test_a_change_right_after_the_start_also_remakes_the_silhouette() -> void:
	var scene := _running(20, 0.9) # um terço de segundo
	var actor = scene.world_view.npc_nodes[1]
	var trail: Trail = scene.speed_feel.trail
	check(trail._sign != 0, "o que ele veste já foi visto antes da primeira imagem")
	var was := trail._sign
	var load_node := MeshInstance3D.new()
	load_node.mesh = BoxMesh.new()
	actor._body.add_child(load_node)
	for i in 120:
		scene.run(Vector2.RIGHT, 24.0, 0.9)
	check(trail._sign != was, "e a troca conta")
	scene.free_all()


func test_the_hud_stops_the_run_at_the_click_of_the_pause() -> void:
	var hud = load("res://Scenes/player_hud.gd").new()
	hud.is_active = true
	check(not hud.clock_stopped(), "o tempo corre")
	hud.pausing = true
	check(hud.clock_stopped(), "a pausa pedida já vale")
	hud.pausing = false
	hud.time_view = {"speed": 0}
	check(hud.clock_stopped(), "e a respondida também")
	hud.free()


## A chama da forma é da transformação e de quem está parado: correndo, ela sai da frente do corpo e do rastro; parou, volta.
func test_the_flame_of_the_form_steps_back_while_he_runs() -> void:
	const PowerLayer := preload("res://Scenes/power/power_layer.gd")
	const Presentation := preload("res://Scenes/power/presentation.gd")
	var scene := _running(1, 0.1)
	var layer := PowerLayer.new()
	layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string("res://tests/fixtures/power_presentation.json")))
	tree.root.add_child(layer)
	layer.process_mode = Node.PROCESS_MODE_DISABLED
	var actor = scene.world_view.npc_nodes[1]
	var fx = layer.find(layer.play("aura-brasa", {"actor": actor, "loop": true, "charge": 0.0}))
	fx.memory.form = true
	var shown := func() -> int: return fx.parts.filter(func(part) -> bool: return part.visible).size()
	actor._rig.rush = 0.0
	for i in 30:
		layer._process(FRAME)
	eq(shown.call(), fx.parts.size(), "parado, a chama inteira")
	for i in 60:
		scene.run(Vector2.RIGHT, 24.0, 0.1)
		layer._process(FRAME)
	check(actor._rig.rush > 0.25, "corre: %.2f" % actor._rig.rush)
	eq(shown.call(), 0, "correndo, nada da chama cobre o corpo")
	fx.memory.form = false
	for i in 30:
		layer._process(FRAME)
	eq(shown.call(), fx.parts.size(), "a aura que não é da forma continua em quem corre")
	fx.memory.form = true
	for i in 90:
		scene.run(Vector2.ZERO, 0.0, 1.0)
		layer._process(FRAME)
	eq(shown.call(), fx.parts.size(), "parou: a chama volta")
	layer.free()
	scene.free_all()


func test_while_he_gains_speed_the_gauge_says_that_holding_the_key_is_enough() -> void:
	var gauge: Control = load("res://Scenes/speed/speed_gauge.gd").new()
	check(gauge.text_of(28.0, 60.0, true).contains("segure para acelerar"), "acelerando")
	check(not gauge.text_of(28.0, 60.0).contains("segure"), "no teto, só o número e o fôlego")
	check(gauge.text_of(28.0, 3.0, false, true).ends_with("3 s até desmaiar de fome"), "é a fome que o derruba, e a tela diz")
	var wide: float = ThemeDB.fallback_font.get_string_size(gauge.text_of(260.0, 60.0, true), HORIZONTAL_ALIGNMENT_LEFT, -1, 15).x
	check(wide < gauge.WORDS - 10.0, "o texto cabe: %.0f" % wide)
	gauge.show_run(10.0, 0.1, 60.0, FRAME)
	gauge.show_run(12.0, 0.1, 60.0, FRAME)
	check(gauge.gains > 0.0, "a velocidade subiu")
	for i in 60:
		gauge.show_run(12.0, 0.1, 60.0, FRAME)
	check(gauge.gains == 0.0, "parou de subir")
	gauge.free()


func test_the_effects_keep_the_same_pace_at_any_frame_rate() -> void:
	for fps in [75, 90, 100, 144]:
		var scene := _running(1, 0.2)
		var feel = scene.speed_feel
		var times := 0
		var idle := 0
		var longest := 0
		var was: float = feel._world_s
		for i in fps * 2:
			scene.run(Vector2.RIGHT, 24.0, 0.2, 1.0 / fps)
			var ran: bool = feel._world_s != was
			was = feel._world_s
			times += int(ran)
			idle = 0 if ran else idle + 1
			longest = maxi(longest, idle)
			if feel.trail != null and feel.trail._lamp.visible and feel.trail._lit:
				var body: Vector3 = scene.world_view.npc_nodes[1].position
				check(absf(feel.trail._lamp.position.distance_to(body) - Vector3(1.7, 0.4, 0).length()) < 0.02, "a %d quadros a luz fica junto do corpo em todos eles" % fps)
		check(absi(times - 150) <= 3, "a %d quadros por segundo: %d contas em 2 s" % [fps, times])
		check(longest <= 1, "a %d quadros, nunca dois seguidos à espera: %d" % [fps, longest])
		scene.free_all()


func test_who_runs_near_the_middle_of_the_world_also_raises_dust() -> void:
	var scene := Scene.new()
	scene.build(tree, "")
	scene.add(1, Vector2(0.5, 0.5))
	for i in 12:
		scene.run(Vector2.RIGHT, 24.0, 0.2)
	var trail: Trail = scene.speed_feel.trail
	check(trail._debris.visible, "há poeira")
	check(trail._debris.custom_aabb.has_volume() and trail._debris.custom_aabb.has_point(scene.world_view.npc_nodes[1].position), "a caixa dela envolve o corpo: %s" % trail._debris.custom_aabb)
	scene.free_all()


func test_a_body_with_a_missing_part_is_read_without_error() -> void:
	var scene := _running(1)
	var actor = scene.world_view.npc_nodes[1]
	var legs: Array = actor._legs.duplicate()
	actor._legs.append(null)
	Body._read.clear()
	check(Body.read_ahead(actor, 1000000), "lê o que há")
	check(Body._read.size() > 4, "e não para na peça que falta")
	actor._legs.assign(legs)
	scene.free_all()


## Um lote sem malha ao entrar em cena é erro da placa a cada abertura do jogo; e o da poeira tem de ser igual ao da corrida, senão ela compila de novo.
func test_every_batch_of_the_warm_up_enters_with_its_mesh() -> void:
	var holder := Node3D.new()
	tree.root.add_child(holder)
	var entered := []
	holder.child_entered_tree.connect(func(node: Node) -> void:
		if node is MultiMeshInstance3D:
			entered.append([node, node.multimesh != null and node.multimesh.mesh != null]))
	for item in Warm.steps(holder):
		item.call()
	check(entered.size() >= 4, "os lotes da corrida: %d" % entered.size())
	for one in entered:
		check(one[1], "entra já com a malha: %s" % one[0].material_override.shader.resource_path)
	var warm: Array = entered.filter(func(one): return one[0].material_override.shader == Trail.DEBRIS)
	eq(warm.size(), 1, "a poeira aquece uma vez")
	var run := Trail.new(null)
	var a: MultiMeshInstance3D = warm[0][0]
	var b: MultiMeshInstance3D = run._debris
	eq([a.multimesh.transform_format, a.multimesh.use_custom_data, a.multimesh.use_colors, a.multimesh.instance_count, a.multimesh.mesh.get_class(), a.cast_shadow],
		[b.multimesh.transform_format, b.multimesh.use_custom_data, b.multimesh.use_colors, b.multimesh.instance_count, b.multimesh.mesh.get_class(), b.cast_shadow], "na mesma forma em que a corrida desenha")
	run.free()
	holder.free()


## #1361: passar do som não é mais um degrau: o som é o do estrondo, e o anel de ar abre bem mais.
func test_passing_the_speed_of_sound_is_its_own_boom() -> void:
	Trail.Sound.prepare()
	for _i in 300:
		if Trail.Sound._made.has("boom"):
			break
		await tree.process_frame
	var run := Trail.new(null)
	tree.root.add_child(run)
	run._way = Vector3(1, 0, 0)
	run.step = 3.2
	run._steps(Vector3.ZERO)
	var small := float(run._burst.material_override.get_shader_parameter("size"))
	run._burst_age = 1.0
	run.step = 4.0
	run._steps(Vector3.ZERO)
	eq(run.sound.played, ["burst", "boom"] as Array[String], "cada um com o seu som")
	check(float(run._burst.material_override.get_shader_parameter("size")) > small * 2.0, "o anel é bem maior")
	run.free()


func test_what_is_laid_on_the_ground_shows_and_goes() -> void:
	var Marks := preload("res://Scenes/speed/snare_marks.gd")
	var world := Node3D.new()
	tree.root.add_child(world)
	Marks.show(world, [])
	eq(world.get_child_count(), 0, "sem armadilha não há nó")
	var near := [{"x": 3, "y": 4, "kind": "rope"}, {"x": 8, "y": 4, "kind": "ice"}]
	Marks.show(world, near)
	var drawn := world.get_node("SnareMarks")
	eq(drawn.get_child_count(), 2)
	Marks.show(world, near.duplicate(true))
	check(world.get_node("SnareMarks") == drawn, "a mesma coisa não se desenha de novo")
	Marks.show(world, [])
	check(world.get_node_or_null("SnareMarks") == null, "desarmada, some")
	world.free()


## #1361: quem vai nos braços de alguém sobe do chão com ele, vai junto e volta a ficar de pé.
func test_who_is_carried_rides_in_the_arms() -> void:
	var People := preload("res://Scenes/carried_people.gd")
	var scene := Scene.new()
	scene.build(tree, "")
	var bearer := scene.add(1, Vector2(4.5, 4.5))
	var body := scene.add(2, Vector2(5.0, 4.5))
	var people := People.new()
	people.actor_of = func(id: int) -> Variant: return scene.world_view.npc_nodes.get(id)
	scene.world_view.add_child(people)
	people.set_process(false)
	var pass_time := func(s: float) -> void:
		for i in int(s / FRAME):
			for actor in [bearer, body]:
				actor.advance(FRAME)
			people._process(FRAME)
	people.tell(2, -1)
	check(people.held.is_empty(), "ninguém no colo")
	people.tell(2, 1)
	pass_time.call(People.WAIT_S * 0.8)
	check(body.position.y < 0.05, "enquanto ele se abaixa, ela ainda está no chão")
	pass_time.call(1.2)
	check(bearer.carries and body.seated, "os braços seguram")
	var hips: Vector3 = body.global_transform * Vector3(0, body.shin + 0.1, 0)
	var chest: Vector3 = bearer.global_transform * Vector3(0, People.HIGH, 0.3)
	check(hips.distance_to(chest) < 0.12, "no colo: %s e %s" % [hips, chest])
	check(body.global_transform.basis.y.y < 0.8, "deitada para trás")
	var face: float = bearer._head.global_position.y
	for part in [body._rig._knees[0], body._rig._knees[1], body._rig._ankles[0], body._rig._ankles[1], body._rig._hands[0], body._rig._hands[1]]:
		check(part.global_position.y < face - 0.02, "%.2f abaixo do rosto de quem leva (%.2f)" % [part.global_position.y, face])
	bearer.position += Vector3(6, 0, 2)
	pass_time.call(FRAME * 2)
	check((body.global_transform * Vector3(0, body.shin + 0.1, 0) as Vector3).distance_to(hips + Vector3(6, 0, 2)) < 0.12, "vai junto")
	preload("res://Scenes/skip_veil.gd").put(body, body.position - Vector3(9, 0, 0))
	check(body.veil != null, "a freada move os dois metros num quadro")
	people._process(FRAME)
	check(body.veil == null and body.visible, "quem vai no colo não some")
	people.tell(2, -1)
	pass_time.call(1.0)
	check(not body.seated and not bearer.carries and absf(body.rotation.x) < 0.01 and absf(body.position.y) < 0.05, "de pé no chão: %s %s" % [body.position, body.rotation])
	check(people.held.is_empty(), "e nada sobra")
	scene.free_all()


class Lake extends Node3D:
	var npc_nodes := {}

	func over_water(at: Vector3) -> bool:
		return at.x > 2.0


## #1361: sobre a água ele pisa na superfície, com espuma em vez de poeira; na margem volta ao chão.
func test_over_the_water_he_treads_on_it_and_raises_foam() -> void:
	var scene := Scene.new()
	scene.build(tree, "")
	var body := scene.add(1, Vector2(1.0, 4.5))
	body.ground_probe = func(_at: Vector3) -> float: return -0.22
	var lake := Lake.new()
	tree.root.add_child(lake)
	var run := Trail.new(body)
	run.world = lake
	lake.add_child(run)
	for x in [1.0, 2.0, 3.0, 4.0]:
		body.position = Vector3(x, 0, 4.5)
		run.follow(FRAME, true)
	check(run._ways[run._slot - 1].w < 0.0, "espuma")
	var before: int = run._slot
	body.position = Vector3(7.0, 0, 4.5) # três metros num quadro só
	run.follow(FRAME, true)
	var from := 4.0
	for i in range(before, run._slot):
		check(run._ways[i].w < 0.0 and run._spots[i].x - from < 0.6, "a esteira não tem buraco: %s" % run._spots[i])
		from = run._spots[i].x
	eq(from, 7.0, "até onde ele está")
	check(absf(float(body.ground_probe.call(Vector3.ZERO)) - (-0.05)) < 0.001, "na superfície")
	body.position = Vector3(1.0, 0, 4.5)
	run.follow(FRAME, true)
	check(run._ways[run._slot - 1].w >= 0.0, "de volta à poeira")
	check(absf(float(body.ground_probe.call(Vector3.ZERO)) - (-0.22)) < 0.001, "e ao chão")
	lake.free()
	scene.free_all()


## #1361: nos braços de alguém, andar é pedir para descer: diz uma vez que pediu, e uma vez que desceu.
func test_in_the_arms_walking_asks_to_get_down_and_says_so() -> void:
	var hud := preload("res://Scenes/player_hud.gd").new()
	var said: Array[String] = []
	hud.warning.connect(func(text: String) -> void: said.append(text))
	hud._note_arms({"by": 3, "name": "Elias", "asked": false})
	eq(said.size(), 0, "só ser levado não avisa")
	for _i in 3:
		hud._note_arms({"by": 3, "name": "Elias", "asked": true})
	eq(said.size(), 1, "pediu")
	check("Elias" in said[0], said[0])
	hud._note_arms(null)
	hud._note_arms(null)
	eq(said.size(), 2, "desceu")
	hud.free()


## #1361: no chão depois da batida, o mostrador não segue dizendo a velocidade de antes; com o mundo em pausa, a corrida só espera.
func test_who_fell_is_not_running_any_more() -> void:
	var hud := preload("res://Scenes/player_hud.gd").new()
	hud.run_mps = 50.0
	hud.run_ceiling = 0.3
	hud._halted({"status": 409, "body": {"error": "Conflict walk: o mundo está em pausa"}})
	eq(hud.run_mps, 50.0, "pausa")
	hud._halted({"status": 409, "body": {"error": "Conflict Elias está caído: espere levantar"}})
	eq([hud.run_mps, hud.run_ceiling], [0.0, 0.0], "caído, sem velocidade e sem mostrador")
	hud.free()


## #1456: visto em jogo: soltar o passo com a supervelocidade segura é só frear. O mostrador fica, a roda continua dela e ninguém lê que ele caiu.
func test_who_only_brakes_keeps_the_gauge_and_the_wheel() -> void:
	var hud := preload("res://Scenes/player_hud.gd").new()
	var said: Array = []
	hud.warning.connect(func(text: String) -> void: said.append(text))
	hud.run_mps = 50.0
	hud.run_ceiling = 0.3
	var braking := {"status": 409, "body": {"error": "Conflict Elias está freando: espere parar"}}
	hud.run.full = true
	hud._halted(braking)
	hud._refused_step(braking)
	eq([hud.run_mps, hud.run_ceiling, hud.run_kept], [0.0, 0.3, 50.0], "freando: segura a mesma velocidade")
	eq(said, [], "nada a avisar")
	hud.run.full = false
	hud._halted(braking)
	eq(hud.run_ceiling, 0.0, "soltou a tecla: o mostrador sai")
	hud.free()
