extends SceneTree
const Scene := preload("res://Scenes/dev/speed_scene.gd")
const T := preload("res://tests/smooth_helper.gd")
const Grid := preload("res://Scenes/grid.gd")
const Look := preload("res://Scenes/speed/speed_look.gd")
const Feel := preload("res://Scenes/speed/speed_feel.gd")
const Shots := preload("res://Scenes/dev/speed_shots.gd")
const DT := 1.0 / 60.0
const SCALE := 0.07
const TOP := 260.0

func _init() -> void:
	await process_frame
	var out: String = OS.get_cmdline_user_args()[0]
	DirAccess.make_dir_recursive_absolute(out)
	root.size = Vector2i(960, 540)
	var camera := Camera3D.new()
	root.add_child(camera)
	camera.make_current()
	camera.fov = 50.0
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-50, 30, 0)
	root.add_child(sun)
	var env := WorldEnvironment.new()
	env.environment = Environment.new()
	env.environment.background_mode = Environment.BG_COLOR
	env.environment.background_color = Color("8fa3b3")
	env.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.environment.ambient_light_color = Color("c9d6e2")
	env.environment.ambient_light_energy = 0.7
	root.add_child(env)
	for i in 120: # chão quadriculado de 1,5 m
		for j in 8:
			var tile := MeshInstance3D.new()
			tile.mesh = PlaneMesh.new()
			tile.mesh.size = Vector2.ONE * Grid.CELL
			var m := StandardMaterial3D.new()
			m.albedo_color = Color("7d8f5e") if (i + j) % 2 == 0 else Color("6d7f52")
			tile.material_override = m
			tile.position = Vector3((18.5 + i) * Grid.CELL, 0, (17.5 + j) * Grid.CELL)
			root.add_child(tile)
	var scene := Scene.new()
	scene.look = Look.parse(Shots.ARC)
	scene.build(self, "")
	var actor = scene.add(1, Vector2(20.5, 20.5))
	actor.apply_observable({"sex": "Male", "age": 7, "stage": "Child", "profession_id": 1, "profession_name": "", "height_cm": 120.0})
	actor.set_self(true)
	actor.driven = true
	var hud = T.hud()
	var now := [0]
	hud.clock = func(): return now[0]
	hud.world_scale = SCALE
	var fresh: bool = "facing" in hud
	hud.glided.connect(func(p: Vector2):
		if fresh: actor.set_fine(p, hud.facing)
		else: actor.set_fine(p))
	for i in 90:
		actor.advance(DT)
		await process_frame
	var stop := 2.9 if fresh else float(OS.get_cmdline_user_args()[1])
	var cells := TOP * SCALE / 1.5
	var at: Vector2 = hud.fine
	var from := Vector2.INF
	var led := -1.0
	var n := 0
	var t := 0.0
	var held := false
	var jumped := false
	while t < 9.5:
		var dt := DT
		if not held and t >= 2.5:
			dt = 0.3
			held = true
		t += dt
		now[0] += int(round(dt * 1000.0))
		var running := t >= 0.5 and t < 4.0
		hud.run.on = running
		hud.run.full = true
		hud.speed_cells = cells
		if running:
			at.x += cells * dt
			if n % 3 == 0:
				hud.apply_pose(T.pose(at + Vector2(0, 0.05 if n % 2 == 0 else -0.05), TOP, 0, stop), true)
		elif t >= 4.0:
			if from == Vector2.INF:
				from = at
				led = 0.0
			led += dt
			var whole := stop * 2.0 / (TOP * SCALE)
			if led > 0.1 and led - 0.1 < whole: # o trajeto da freada chega do motor
				var k := clampf((led - (0.0 if fresh else 0.1)) / whole, 0.0, 1.0)
				if not fresh:
					hud.fine = from + Vector2(k * (2.0 - k) * stop / 1.5, 0)
					hud.body.place(hud.fine)
					hud.led_until_ms = now[0] + 100
					hud.glided.emit(hud.fine)
		if fresh or led < 0.1 or t < 4.0 or hud.led_until_ms < now[0]:
			hud.glide(Vector2.RIGHT if running else Vector2.ZERO, dt)
		actor.running = running
		if t >= 5.5 and not jumped:
			jumped = true
			actor.world_rate = SCALE / 3600.0
			if fresh:
				actor.jump_over = false
				actor.play_jump(0.44, 0.0, 1.0)
			else: actor.play_jump(0.44 / SCALE)
		scene.player_hud.run_mps = TOP if running else 0.0
		Feel.heard(scene, SCALE)
		if scene.speed_feel == null and Feel.wanted(scene):
			scene.speed_feel = Feel.new(scene)
		if scene.speed_feel != null:
			scene.speed_feel.look = scene.look
			scene.speed_feel.step(dt)
		actor.advance(dt)
		camera.position = actor.position + Vector3(-0.6, 0.9, 2.6)
		camera.look_at(actor.position + Vector3(0.1, 0.5, 0))
		if n % 2 == 0 or dt > 0.1:
			await process_frame
			await RenderingServer.frame_post_draw
			var pic := root.get_texture().get_image()
			pic.convert(Image.FORMAT_RGB8)
			pic.save_jpg("%s/q-%04d.jpg" % [out, int(round(t * 30.0))], 0.9)
		n += 1
	print("quadros: ", n)
	quit()
