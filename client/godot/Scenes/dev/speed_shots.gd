extends SceneTree
## #1164, #1361: os vídeos da corrida extrema, numa rua com muro, casas e gente. Precisa de placa.
## `aquece`: só desenha uma vez cada shader da corrida; um erro de compilação aparece no texto da saída.
## Uso: bash scripts/godot-dev.sh --path client/godot --script res://Scenes/dev/speed_shots.gd -- <pasta> [cena,cena]
## `medir` no lugar das cenas: o custo por quadro, em ms, de três corredores vistos da rua e de quem joga correndo, em rodadas alternadas com e sem a corrida.
## `medir-praca`: 80 pessoas e três corredores, com e sem a rajada na roupa.
## `medir-lente`: quem joga correndo com o mundo no ritmo normal (o caso em que a lente borra), com a opção de borrão no Leve e desligada, em 4 pares alternados.
## Cenas: rajada (três pessoas na rua, alguém passa), rajada-parada (o mesmo com o mundo quase parado, e a freada), chuva-parada (o mundo quase parado), chuva-de-cima (o mesmo a 336 m/s e 85 vezes mais devagar, com a câmera no alto), chuva (quem corre: arranque, reta, curva, freada), chuva-fraco (o mesmo por alguém bem menos rápido), rastro (visto da rua), noite, noite-outro (outro poder), perto (a câmera ao lado de quem passa borrado) e perfil (ao lado de quem joga).

const Scene := preload("res://Scenes/dev/speed_scene.gd")
const Grid := preload("res://Scenes/grid.gd")
const Look := preload("res://Scenes/speed/speed_look.gd")
const Gusts := preload("res://Scenes/speed/speed_gusts.gd")
const NpcMesh := preload("res://Scenes/npc_mesh.gd")
const Lens := preload("res://Scenes/render/lens.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")
const DT := 1.0 / 30.0
const ARC := {"form": "arc", "colors": ["ffb03a", "e0361c", "fff3cf"], "width": 0.05, "jag": 0.55, "discharge": 0.75, "lastsS": 0.75, "light": 2.4, "bands": 6}
const VEIL := {"form": "veil", "colors": ["5fe6cf", "2a6fd6", "f0fffb"], "width": 0.07, "jag": 0.6, "discharge": 0.12, "lastsS": 1.0, "light": 1.6, "bands": 5}

var out := ""
var camera: Camera3D
var sun: DirectionalLight3D
var sky: WorldEnvironment
var _card: Array = [] ## ms da placa em cada quadro da volta (`medir-lente`)
var _smeared := 0
var above := false ## a câmera do alto, olhando quem corre


func _init() -> void:
	await process_frame
	var args := OS.get_cmdline_user_args()
	out = args[0] if not args.is_empty() else "user://corrida"
	var only: PackedStringArray = args[1].split(",") if args.size() > 1 else PackedStringArray(["chuva", "chuva-fraco", "rastro", "noite", "noite-outro", "perto", "perfil"])
	DirAccess.make_dir_recursive_absolute(out)
	root.size = Vector2i(1280, 720)
	_stage()
	for name in only:
		match name:
			"chuva": await _run(name, ARC, 28.0, 0.2, false)
			"chuva-parada": await _run(name, ARC, 28.0, 0.02, false)
			"chuva-de-cima":
				above = true
				await _run(name, ARC, 336.0, 1.0 / 85.0, false)
				above = false
			"chuva-fraco": await _run(name, VEIL, 12.0, 0.75, false)
			"rastro": await _pass(name, ARC, 28.0, false)
			"noite": await _pass(name, ARC, 28.0, true)
			"noite-outro": await _pass(name, VEIL, 20.0, true)
			"perto": await _beside(name, true)
			"perfil": await _beside(name, false)
			"aquece": await _compile()
			"rajada": await _gust(name, false)
			"rajada-parada": await _gust(name, true)
			"medir": await _measure()
			"medir-praca": await _measure_square()
			"medir-lente": await _measure_lens()
	quit()


## Quem joga: anda, arranca, reta na chuva entre gente quase parada, curva e freada.
func _run(name: String, look: Dictionary, mps: float, scale: float, night: bool) -> void:
	_light(night)
	var scene := Scene.new()
	scene.look = Look.parse(look)
	scene.build(self)
	var runner = scene.add(1, Vector2(2, 8))
	for i in 7:
		var other = scene.add(i + 2, Vector2(11 + i * 5, 8.0 + (1.3 if i % 2 == 0 else -1.2)))
		other.rotation.y = i * 1.7
	await _warm(scene)
	var frames: Array = []
	var way := Vector2.RIGHT
	var back := Vector3(-1, 0, 0)
	var speed := 1.4
	for i in 200:
		var t := i * DT
		var running := t >= 0.8 and t < 5.2
		if t >= 3.4 and t < 4.3:
			way = way.rotated(1.2 * DT / 0.9).normalized()
		speed = move_toward(speed, mps if running else (1.4 if t < 0.8 else 0.0), (mps * 2.4 if running else mps * 1.6) * DT)
		scene.run(way, speed, lerpf(1.0, scale, smoothstep(8.0, mps, speed)), DT)
		var dir := Vector3(way.x, 0, way.y)
		back = back.lerp(-dir, 1.0 - exp(-5.0 * DT)).normalized()
		camera.fov = 62.0 + scene.rig.speed_fov
		camera.position = runner.position + back * 3.0 + Vector3(0, 1.45, 0) + back.cross(Vector3.UP) * -0.55
		camera.look_at(runner.position + dir * 2.0 + Vector3(0, 0.75, 0))
		if above:
			camera.position = runner.position + Vector3(0, 7.0, 0) + back * 2.0
			camera.look_at(runner.position, dir)
		camera.rotation.z += scene.rig.speed_lean
		scene.world_view.weather.follow(runner.position, 6.0, 1.0)
		await _shot(name, i, frames, [27, 34, 70, 95, 122, 163])
	_strip(name, frames)
	scene.free_all()


## Quem vê: alguém passa pela rua.
func _pass(name: String, look: Dictionary, mps: float, night: bool) -> void:
	_light(night)
	var scene := Scene.new()
	scene.look = Look.parse(look)
	scene.build(self, "")
	scene.world_view.weather.glow = 0.12 if night else 1.0
	scene.add(1, Vector2(12.5, 11.2))
	scene.add(3, Vector2(9.0, 4.8)).rotation.y = 0.6
	scene.add(4, Vector2(15.5, 9.6)).rotation.y = 3.4
	var other = scene.add(2, Vector2(-9, 7))
	scene.world_view.npcs.streaks_wanted.call()
	var streaks = scene.world_view.npcs.streaks
	streaks.look_of = func(_id): return scene.look
	await _warm(scene)
	var frames: Array = []
	var speed := 0.0
	for i in 90:
		var passing := i >= 12 and i < (52 if mps > 24.0 else 60)
		other.routed = passing
		other.stepping = passing
		other.running = passing
		speed = move_toward(speed, mps if passing else 0.0, mps * 3.0 * DT)
		streaks.observe(2, other, passing)
		if passing:
			other.position += Vector3(Grid.units(speed) * DT, 0, 0)
			other.rotation.y = PI / 2.0
		scene.run(Vector2.ZERO, 0.0, 1.0, DT)
		streaks.step(i * DT)
		camera.fov = 55.0
		camera.position = Vector3(9.6, 1.35, 13.4)
		camera.look_at(Vector3(10.6, 0.75, 6))
		await _shot(name, i, frames, [37, 41, 44, 47, 51, 58] if mps > 24.0 else [44, 48, 52, 56, 60, 66])
	_strip(name, frames)
	scene.free_all()


## Três pessoas de roupa e cabelo diferentes à beira do caminho: vestido e cabelo comprido, agasalho e rabo de cavalo, túnica e chapéu de palha.
func _gust(name: String, still: bool) -> void:
	_light(false)
	var scene := Scene.new()
	scene.look = Look.parse(ARC)
	scene.build(self, "")
	var runner = scene.add(1, Vector2(-7, 7) if still else Vector2(40, 40))
	var three := [scene.add(2, Vector2(8.2, 6.0)), scene.add(4, Vector2(9.7, 5.7)), scene.add(3, Vector2(11.2, 6.0))]
	for k in 3:
		three[k].rotation.y = [0.35, -0.3, -0.6][k]
	three[1].apply_outfit({"kind": "work", "color": "#7a5a3a", "dirt": 0, "condition": 100, "outer": {"kind": "coat", "color": "#4a5a6a", "dirt": 0, "condition": 100}})
	three[2]._set_hat("straw")
	three[2]._fit_hair()
	three[0]._hair_mesh.mesh = NpcMesh.hair("long")
	three[1]._hair_mesh.mesh = NpcMesh.hair("ponytail")
	var other = null if still else scene.add(5, Vector2(-7, 7))
	scene.world_view.npcs.streaks_wanted.call()
	var streaks = scene.world_view.npcs.streaks
	streaks.look_of = func(_id): return scene.look
	await _warm(scene)
	var frames: Array = []
	var keep: Array = []
	var passed := -1
	var speed := 0.0
	for i in 190 if still else 75:
		if still: # passa entre elas com tudo parado, e freia logo depois
			var running: bool = runner.position.x < 15.0
			speed = move_toward(speed, 28.0 if running else 0.0, 28.0 * (2.4 if running else 2.0) * DT)
			scene.run(Vector2.RIGHT, speed, lerpf(1.0, 0.05 if runner.position.x > 5.0 else 0.4, smoothstep(8.0, 28.0, speed)), DT)
			if passed < 0 and runner.position.x > 9.0:
				passed = i
				keep = [i, i + 25, i + 50, i + 90, i + 94, i + 99]
		else:
			var passing: bool = other.position.x < 26.0
			other.routed = passing
			other.stepping = passing
			other.running = passing
			speed = move_toward(speed, 28.0 if passing else 0.0, 28.0 * 3.0 * DT)
			streaks.observe(5, other, passing)
			if passing:
				other.position.x += Grid.units(speed) * DT
				other.rotation.y = PI / 2.0
			scene.run(Vector2.ZERO, 0.0, 1.0, DT)
			streaks.step(i * DT)
			if passed < 0 and other.position.x > 8.0:
				passed = i
				keep = [i, i + 3, i + 6, i + 10, i + 18, i + 34]
		camera.fov = 36.0
		camera.position = Vector3(9.7, 1.0, 11.0)
		camera.look_at(Vector3(9.7, 0.62, 6))
		await _shot(name, i, frames, keep)
	_strip(name, frames)
	scene.free_all()


## A câmera corre ao lado: a silhueta e a passada, de perto.
func _beside(name: String, blurred: bool) -> void:
	_light(false)
	var scene := Scene.new()
	scene.look = Look.parse(ARC)
	scene.build(self, "")
	var mine = scene.add(1, Vector2(-6, 8) if not blurred else Vector2(30, 30))
	var other = scene.add(3, Vector2(-6, 8)) if blurred else null
	camera.fov = 45.0
	var who = other if blurred else mine
	camera.position = who.position + Vector3(0.6, 0.9, 3.0)
	camera.look_at(who.position + Vector3(0, 0.7, 0))
	await _warm(scene)
	scene.world_view.npcs.streaks_wanted.call()
	var streaks = scene.world_view.npcs.streaks
	streaks.look_of = func(_id): return scene.look
	var frames: Array = []
	for i in 75:
		if blurred:
			other.routed = true
			other.stepping = true
			other.running = true
			streaks.observe(3, other, true)
			other.position.x += Grid.units(28.0) * DT * 0.35
			other.rotation.y = PI / 2.0
		scene.run(Vector2.ZERO if blurred else Vector2.RIGHT, 0.0 if blurred else 28.0, 1.0 if blurred else 0.2, DT)
		streaks.step(i * DT * (0.35 if blurred else 1.0))
		camera.position = who.position + Vector3(0.6 - i * 0.02, 0.9, 3.0)
		camera.look_at(who.position + Vector3(-0.35, 0.7, 0))
		await _shot(name, i, frames, [24, 32, 40, 48, 56, 64])
	_strip(name, frames)
	scene.free_all()


## O corpo de pele e osso é montado fora do quadro: espera todos prontos (sem ele, volta na hora).
func _warm(scene) -> void:
	for i in 240:
		var late := false
		for id in scene.world_view.npc_nodes:
			var skin: Variant = scene.world_view.npc_nodes[id].get("skin")
			late = late or skin != null and skin.get("fig") == null
		if not late:
			return
		scene.run(Vector2.ZERO, 0.0, 1.0, DT)
		await process_frame
	print("corpo novo: nem todos ficaram prontos")


func _compile() -> void:
	var holder := Node3D.new()
	holder.position = Vector3(0, -0.5, -4)
	camera.add_child(holder)
	for item in load("res://Scenes/speed/speed_warm.gd").steps(holder):
		item.call()
		await process_frame
		await RenderingServer.frame_post_draw
	print("shaders desenhados: %d" % holder.get_child_count())
	holder.free()


func _measure() -> void:
	DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
	_light(false)
	for mine: bool in [false, true]:
		var spent := {false: [], true: []}
		for turn in 12: # os dois primeiros só aquecem
			var on := turn % 2 == 1
			var took := await _lap(mine, on)
			if turn >= 2:
				spent[on].append_array(took)
		for on: bool in spent:
			spent[on].sort()
		var middle := func(on: bool, at: float) -> float: return spent[on][int(spent[on].size() * at)] / 1000.0
		print("custo %s: mediana %.2f para %.2f ms, p99 %.2f para %.2f ms (%d quadros por lado)" % ["de quem joga correndo" if mine else "de 3 corredores vistos da rua",
			middle.call(false, 0.5), middle.call(true, 0.5), middle.call(false, 0.99), middle.call(true, 0.99), spent[true].size()])


## A praça cheia com a rajada na roupa e sem ela; os corredores e a gente são os mesmos.
func _measure_square() -> void:
	DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
	_light(false)
	var spent := {false: [], true: []}
	for turn in 12:
		Gusts.on = turn % 2 == 1
		var took := await _lap(false, true, 80)
		if turn >= 2:
			spent[Gusts.on].append_array(took)
	Gusts.on = true
	for on: bool in spent:
		spent[on].sort()
	for at: float in [0.5, 0.95, 0.99, 0.999]:
		print("praça de 80, percentil %.1f: %.2f para %.2f ms" % [at * 100.0, spent[false][int(spent[false].size() * at)] / 1000.0, spent[true][int(spent[true].size() * at)] / 1000.0])


func _measure_lens() -> void:
	DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
	RenderingServer.viewport_set_measure_render_time(root.get_viewport_rid(), true)
	_light(false)
	var lens := Lens.new()
	root.add_child(lens)
	await _lap(true, true, 0, lens) # só aquece
	for pair in 4:
		var said := {}
		for level: int in [0, 1] if pair % 2 == 0 else [1, 0]:
			Levels.put("blur", level)
			_card.clear()
			_smeared = 0
			var took := await _lap(true, true, 0, lens, 1500)
			took.sort()
			_card.sort()
			said[level] = [took[took.size() / 2] / 1000.0, _card[_card.size() / 2], _smeared, took.size()]
		print("lente, par %d: quadro %.3f para %.3f ms (%+.3f), placa %.3f para %.3f ms (%+.3f); borrou em %d e %d de %d quadros" % [pair + 1, said[0][0], said[1][0],
			said[1][0] - said[0][0], said[0][1], said[1][1], said[1][1] - said[0][1], said[0][2], said[1][2], said[1][3]])
	Levels.restore({})
	lens.free()


## Uma volta: devolve o tempo de cada quadro (us). `on` falso: a mesma gente andando no mesmo caminho, sem nada da corrida.
func _lap(mine: bool, on: bool, crowd := 0, lens: Lens = null, frames := 420) -> Array:
	var scene := Scene.new()
	scene.look = Look.parse(ARC)
	scene.build(self)
	scene.add(1, Vector2(2, 8) if mine else Vector2(12.5, 11.2))
	var others: Array = [] if mine else [scene.add(2, Vector2(-6, 7)), scene.add(3, Vector2(-9, 6)), scene.add(4, Vector2(-12, 8))]
	for i in crowd:
		scene.add(10 + i, Vector2(1.0 + (i % 20) * 1.1, [5.2, 9.2, 10.0, 4.4][i / 20]))
	scene.world_view.npcs.streaks_wanted.call()
	var streaks = scene.world_view.npcs.streaks
	streaks.look_of = func(_id): return scene.look
	var spent: Array = []
	var last := Time.get_ticks_usec()
	var clock := 0.0
	for i in frames:
		var dt := clampf((Time.get_ticks_usec() - last) / 1000000.0, 0.001, 0.05)
		if i > 60:
			spent.append(Time.get_ticks_usec() - last)
		last = Time.get_ticks_usec()
		clock += dt
		for k in others.size():
			var other = others[k]
			other.routed = true
			other.stepping = true
			other.running = true
			if on:
				streaks.observe(k + 2, other, true)
			other.position.x = fposmod(other.position.x + 8.0 + Grid.units(28.0) * dt, 34.0) - 8.0
			other.rotation.y = PI / 2.0
		scene.run(Vector2.RIGHT.rotated(clock * 0.9) if mine else Vector2.ZERO, (28.0 if on else 5.0) if mine else 0.0, 0.2 if mine and on and lens == null else 1.0, dt)
		streaks.step(clock)
		camera.fov = 60.0
		camera.position = scene.world_view.npc_nodes[1].position + Vector3(-2.5, 1.5, 2.0) if mine else Vector3(9.6, 1.35, 13.4)
		camera.look_at(scene.world_view.npc_nodes[1].position + Vector3(0, 0.7, 0) if mine else Vector3(10.6, 0.75, 6))
		if lens != null:
			lens.step(dt, camera, true, Vector3.INF, 1.0)
			if i > 60:
				_card.append(RenderingServer.viewport_get_measured_render_time_gpu(root.get_viewport_rid()))
				_smeared += int(lens.blur != null and lens.blur.visible)
		await process_frame
	scene.free_all()
	return spent


func _shot(name: String, i: int, frames: Array, keep: Array) -> void:
	await process_frame
	await RenderingServer.frame_post_draw
	var picture := root.get_texture().get_image()
	picture.convert(Image.FORMAT_RGB8)
	picture.save_jpg("%s/%s-%03d.jpg" % [out, name, i], 0.9)
	if i in keep:
		picture.resize(640, 360)
		frames.append(picture)


func _strip(name: String, frames: Array) -> void:
	var strip := Image.create(1920, 720, false, Image.FORMAT_RGB8)
	for i in frames.size():
		strip.blit_rect(frames[i], Rect2i(0, 0, 640, 360), Vector2i(640 * (i % 3), 360 * (i / 3)))
	strip.save_png("%s/tira-%s.png" % [out, name])
	print("tira: ", name)


func _light(night: bool) -> void:
	sun.light_energy = 0.12 if night else 1.0
	sun.light_color = Color("9fb4e8") if night else Color("fff2dd")
	var e := sky.environment
	e.background_color = Color("0b1022") if night else Color("8fa3b3")
	e.ambient_light_color = Color("4a5a88") if night else Color("c9d6e2")
	e.ambient_light_energy = 0.35 if night else 0.7


## A mesma película do jogo (`app_ui.gd`): ACES, e só o que passa de 1 ganha halo.
func _stage() -> void:
	sun = DirectionalLight3D.new()
	sun.rotation = Vector3(-0.85, 0.7, 0)
	sun.shadow_enabled = true
	root.add_child(sun)
	sky = WorldEnvironment.new()
	var e := Environment.new()
	e.background_mode = Environment.BG_COLOR
	e.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	e.tonemap_mode = Environment.TONE_MAPPER_ACES
	e.tonemap_exposure = 0.9
	e.glow_enabled = true
	e.glow_intensity = 0.6
	e.glow_bloom = 0.0
	e.glow_hdr_threshold = 1.0
	e.glow_blend_mode = Environment.GLOW_BLEND_MODE_SCREEN
	sky.environment = e
	root.add_child(sky)
	_block(Vector3(400, 0.02, 400), Vector3(0, -0.02, 0), Color("6f8a55"))
	_block(Vector3(400, 0.02, 5.0), Vector3(0, -0.01, 7.5), Color("9a8465"))
	for i in 26:
		var x := -12.0 + i * 5.0
		if x < 60.0:
			_block(Vector3(3.4, 2.6, 2.2), Vector3(x, 1.3, 2.6), [Color("c8b48c"), Color("b99a78"), Color("d6c7a6")][i % 3])
			_block(Vector3(3.7, 0.5, 2.6), Vector3(x, 2.8, 2.6), Color("8a4a34"))
			_block(Vector3(0.7, 1.35, 0.06), Vector3(x + 0.6, 0.68, 3.72), Color("5b3d28"))
			_block(Vector3(0.6, 0.6, 0.06), Vector3(x - 0.8, 1.3, 3.72), Color("3c4a55"))
		_block(Vector3(0.12, 1.0, 0.12), Vector3(x, 0.5, 14.6), Color("7a5a3a"))
	camera = Camera3D.new()
	root.add_child(camera)
	camera.make_current()


func _block(size: Vector3, at: Vector3, color: Color) -> void:
	var node := MeshInstance3D.new()
	node.mesh = BoxMesh.new()
	node.mesh.size = size
	node.mesh.material = StandardMaterial3D.new()
	node.mesh.material.albedo_color = color
	node.position = at
	root.add_child(node)
