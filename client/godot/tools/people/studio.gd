extends SceneTree
## #1188: estúdio das pessoas (só foto, nada vai para o jogo): `-- <roteiro.json> <pasta>`. O roteiro traz as folhas: tamanho do quadro, câmera,
## pessoas (o mesmo `data` do PersonForm) e poses. Luz, céu e tom perto dos do jogo de dia.
var _here: Array = []
var cam: Camera3D
var Figure: GDScript
var Poses: GDScript


func _init() -> void:
	await process_frame
	Figure = load("res://Scenes/people/person_figure.gd")
	Poses = load("res://Scenes/people/person_poses.gd")
	var a := OS.get_cmdline_user_args()
	root.msaa_3d = Viewport.MSAA_4X
	root.use_debanding = true
	var sun := DirectionalLight3D.new(); sun.rotation = Vector3(-0.80, 0.70, 0); sun.light_color = Color("fff0dc"); sun.light_energy = 0.95; sun.shadow_enabled = true; sun.shadow_blur = 1.4; sun.directional_shadow_max_distance = 14.0; sun.directional_shadow_mode = DirectionalLight3D.SHADOW_ORTHOGONAL; root.add_child(sun)
	RenderingServer.directional_shadow_atlas_set_size(4096, true)
	var we := WorldEnvironment.new(); var env := Environment.new(); env.background_mode = Environment.BG_COLOR; env.background_color = Color("c4ccd0"); env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR; env.ambient_light_color = Color("cfd8e2"); env.ambient_light_energy = 0.50
	env.tonemap_mode = Environment.TONE_MAPPER_ACES; env.tonemap_exposure = 1.0; env.ssao_enabled = true; env.ssao_intensity = 1.2; env.ssao_radius = 0.4; we.environment = env; root.add_child(we)
	var floor_node := MeshInstance3D.new(); var pl := PlaneMesh.new(); pl.size = Vector2(400, 400); floor_node.mesh = pl; var mt := StandardMaterial3D.new(); mt.albedo_color = Color("8f8a7c"); floor_node.material_override = mt; root.add_child(floor_node)
	cam = Camera3D.new(); cam.near = 0.05; root.add_child(cam); cam.make_current()
	var script: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(a[0]))
	for sheet in script.sheets:
		await _sheet(sheet, a[1], we, sun, floor_node)
	print("estudio pronto")
	quit()


static func colors(d: Variant) -> Variant:
	if d is Dictionary:
		var out := {}
		for k in d:
			out[k] = colors(d[k])
		return out
	if d is Array:
		return d.map(func(v): return colors(v))
	if d is String and d.begins_with("#"):
		return Color(d)
	return d


func _person(p: Dictionary, x: float, z := 0.0) -> Node3D:
	if p.has("old_a") or p.get("npc", false):
		var stage: GDScript = load("res://tools/people/stage.gd")
		var got: Node3D = stage.old_a(root, OS.get_environment("LW_OLD_A"), int(p.old_a), Vector3(x, 0, z)) if p.has("old_a") else stage.actor(root, colors(p), Vector3(x, 0, z))
		_here.append(got)
		return got
	var node: Node3D = Figure.new()
	root.add_child(node)
	node.position = Vector3(x, 0, z)
	node.rotation.y = float(p.get("yaw", 0.0))
	var t0 := Time.get_ticks_usec()
	node.dress(colors(p.data), int(p.get("level", 0)))
	if p.get("time", false): print("montou em ", (Time.get_ticks_usec() - t0) / 1000.0, " ms")
	_pose(node, p)
	_here.append(node)
	return node


func _pose(node: Node3D, p: Dictionary) -> void:
	var r = node.rig
	var f: Dictionary = node.form
	match String(p.get("pose", "stand")):
		"baby_sit": Poses.baby_sit(r, f)
		"baby_lie": Poses.baby_lie(r, f, 0.6)
		"crawl": Poses.crawl(r, f, 0.9)
		"walk": Poses.walk(r, f, float(p.get("u", 0.1)), float(p.get("run", 0.0)))
		"sit":
			Poses.sit(r, f)
			var box := MeshInstance3D.new(); var bm := BoxMesh.new(); bm.size = Vector3(0.44, 0.46, 0.40); box.mesh = bm; box.position = Vector3(0, 0.23, -0.06)
			var m := StandardMaterial3D.new(); m.albedo_color = Color("7a5b3e"); m.roughness = 0.9; box.material_override = m; node.add_child(box)
		_: Poses.stand(r, f, float(p.get("way", 0.6)))
	var face: Dictionary = p.get("face", {})
	for k in face:
		r.face[k] = face[k] if not face[k] is Array else Vector2(face[k][0], face[k][1])
	if p.has("turn"): r.rot[r.HEAD] = r.rot[r.HEAD] * Basis.from_euler(Vector3(0, float(p.turn), 0))
	node.draw()


func _sheet(s: Dictionary, out: String, we: WorldEnvironment, sun: DirectionalLight3D, floor_node: MeshInstance3D) -> void:
	var w := int(s.w); var h := int(s.h)
	root.size = Vector2i(w, h)
	var cells: Array = s.cells
	var cols := int(s.get("cols", cells.size()))
	var rows := ceili(float(cells.size()) / cols)
	var page := Image.create(cols * w, rows * h, false, Image.FORMAT_RGB8)
	var dark: bool = s.get("shape", false) # só a silhueta
	we.environment.background_color = Color("e9e6df") if dark else Color("c4ccd0")
	floor_node.visible = not dark
	Figure.body_material(bool(s.get("glow", false))) # a luz por dentro da pele, para quando a #1320 a ligar
	for i in cells.size():
		var cell: Dictionary = cells[i]
		if cell.has("style"): # #1420: "" = o de sempre; vale desta célula em diante
			Figure.Style.use(String(cell.style))
			Figure.body_material(bool(s.get("glow", false)))
		var people: Array = cell.get("people", [cell])
		var x := 0.0
		var tall := 0.0
		var spread := float(cell.get("gap", 0.75))
		for k in people.size():
			var node := _person(people[k], (k - (people.size() - 1) * 0.5) * spread, float(people[k].get("z", 0.0)))
			tall = maxf(tall, float((people[k].data as Dictionary).get("height_cm", 172.0)) / 100.0 if not node.get_script() == Figure else float(node.form.size.tall))
			if dark:
				var flat := StandardMaterial3D.new(); flat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED; flat.albedo_color = Color("2b2a30")
				node.mesh_node.material_override = flat
				node.hair_node.material_override = flat
		var view := String(cell.get("view", s.get("view", "full")))
		var target := Vector3(x, tall * 0.5, 0)
		var dist := 3.0
		cam.fov = float(s.get("fov", 22.0))
		var who = _here[0]
		var hh := tall / 7.1
		var head := Vector3(who.position.x, tall - hh * 0.86, who.position.z)
		if who.has_meta("skin"): who = who.get_meta("skin").fig
		if who.get_script() == Figure:
			hh = who.form.size.head * 0.232
			head = who.global_transform * who.rig.at[4]
		if view == "face":
			target = Vector3(head.x, head.y + hh * 0.30, head.z); dist = hh * float(s.get("zoom", 2.0)) / (2.0 * tan(deg_to_rad(cam.fov * 0.5)))
		elif view == "hand": # de perto, no que a pessoa segura
			var skin = _here[0].get_meta("skin")
			var act = _here[0].get_meta("actor")
			var k: int = maxi(act.main_hand(), 0)
			if act._tool == null or not act._tool.visible: k = 1 - k
			target = skin.global_transform * skin.palm(k); dist = float(s.get("zoom", 0.7)) / (2.0 * tan(deg_to_rad(cam.fov * 0.5)))
		elif view == "bust":
			target = Vector3(0, head.y - hh * 0.25, 0); dist = hh * float(s.get("zoom", 3.4)) / (2.0 * tan(deg_to_rad(cam.fov * 0.5)))
		else:
			var frame := float(s.get("frame", 0.0)) # altura comum da folha: quem é baixo aparece baixo
			var hgt := frame if frame > 0.0 else tall * 1.14
			target.y = hgt * 0.46
			dist = hgt / (2.0 * tan(deg_to_rad(cam.fov * 0.5)))
		var yaw := float(cell.get("cam", s.get("cam", 0.42)))
		cam.position = target + Vector3(sin(yaw), float(s.get("rise", 0.06)), cos(yaw)).normalized() * dist
		cam.look_at(target)
		for q in 5: await process_frame
		await RenderingServer.frame_post_draw
		var shot := root.get_texture().get_image(); shot.convert(Image.FORMAT_RGB8)
		page.blit_rect(shot, Rect2i(0, 0, w, h), Vector2i((i % cols) * w, (i / cols) * h))
		for n in _here: n.free()
		_here.clear()
	page.save_png("%s/%s.png" % [out, s.name])
	print("folha ", s.name)
