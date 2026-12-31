extends RefCounted
## #1420 (só captura): `gente:estilos,<pasta>,<rótulo>[,cena…]` para o mundo e fotografa cada cena da mesma câmera, com as mesmas pessoas, em cada
## estilo de corpo (0 = o de hoje; depois os de `people/styles`). Cenas: rua, longe, fila e perto (gente bem diferente entre si),
## conversa, passo (andar e correr), oficio (com a ferramenta na mão). `gente:ate,<hora do dia>` corre o motor até a hora e para.
const People := preload("res://Scenes/dev/people_steps.gd")
const PersonSkin := preload("res://Scenes/people/person_skin.gd")
const Style := preload("res://Scenes/people/person_style.gd")
const Figure := preload("res://Scenes/people/person_figure.gd")
const STYLES := ["", "talhado", "pintado"]
const Grid := preload("res://Scenes/grid.gd")
const Form := preload("res://Scenes/people/person_form.gd")
const DT := 1.0 / 30.0


static func until(app: Node, hour: float) -> void:
	await app.api.transport.request("POST", "/simulation/speed", {"ticksPerSecond": 300})
	await app.api.transport.request("POST", "/simulation/resume", {})
	for k in 120:
		await app.get_tree().create_timer(0.25).timeout
		var got: Dictionary = await app.api.transport.request("GET", "/simulation/status", {})
		var at := fposmod(float((got.body if got.body is Dictionary else {}).get("atMs", 0.0)) / 3600000.0, 24.0)
		if at >= hour and at < hour + 2.0:
			print("estilos: hora=", at)
			break
	await app.api.transport.request("POST", "/simulation/pause", {})
	await app.clock_panel.refresh()
	await app.get_tree().create_timer(2.0).timeout


static func run(app: Node, a: PackedStringArray) -> void:
	for n in app.find_children("*", "CanvasLayer", true, false) + app.find_children("*", "Label3D", true, false):
		n.visible = false
	app.rig.release() # o chão, o capim e a gente de perto são os de quem anda na rua, não os do mapa
	app.rig.set_mode(app.rig.FIRST)
	app.rig.set_cursor_captured(false)
	var out_there: Array = app.world_view.npc_nodes.values().filter(func(n): return n.visible and n.is_inside_tree() and not People._inside(app, n.global_position))
	if not out_there.is_empty():
		app.rig.target = out_there[out_there.size() / 2].global_position
		app.focus_point(app.rig.target)
	await app.get_tree().create_timer(2.0).timeout
	app.world_view.process_mode = Node.PROCESS_MODE_DISABLED
	app.rig.process_mode = Node.PROCESS_MODE_DISABLED
	var cam: Camera3D = app.get_viewport().get_camera_3d()
	cam.projection = Camera3D.PROJECTION_PERSPECTIVE
	cam.fov = 42.0
	cam.near = 0.05
	cam.far = 400.0
	var all: Array = app.world_view.npc_nodes.values().filter(func(n): return n.visible and n.is_inside_tree() and n.veil == null)
	var streets: Array = await People._seen(app, cam, all, People._views(app, cam, all, all))
	if app.world_view.events != null:
		app.world_view.events.visible = false
	if streets.is_empty():
		print("estilos: sem rua à vista")
	for scene in a.slice(2) if not streets.is_empty() else []:
		var view: Transform3D = streets[0]
		var near: Array = all
		if scene == "longe":
			view.origin += view.basis.z * 5.0 + Vector3.UP * 1.6
			view = view.looking_at(streets[0].origin - streets[0].basis.z * 3.0)
		elif scene != "rua":
			var place: Array = _line(app, all, view, scene)
			near = place[0]
			view = place[1]
			for n in all:
				n.visible = near.has(n)
		cam.global_transform = view
		near = near.filter(func(n): return n.global_position.distance_to(view.origin) < 45.0)
		for s in STYLES.size():
			await _dress(app, near, cam, s)
			People._plain(app)
			await People._photo(app, "%s/%s-%s-%d.png" % [a[0], scene, a[1], s])
		for n in all:
			n.visible = true
	Style.use("")
	Figure.body_material()
	app.world_view.process_mode = Node.PROCESS_MODE_INHERIT
	app.rig.process_mode = Node.PROCESS_MODE_INHERIT


static func switch(app: Node, id: String) -> void:
	Style.use(id)
	Figure.body_material()
	for n in app.world_view.npc_nodes.values():
		if n.skin != null and n.skin.fig != null:
			n.skin._key = 0
			n.skin._shape = 0
			n.skin.refit(n.skin.level, true)
	print("estilo: ", id if id != "" else "de sempre")


static func _dress(app: Node, near: Array, cam: Camera3D, s: int) -> void:
	Style.use(STYLES[s])
	Figure.body_material()
	for n in near:
		var away: float = n.global_position.distance_to(cam.global_position)
		n.set_detail(away < 9.0)
		n.set_far(false)
		if n.skin == null:
			n.skin = PersonSkin.put_on(n, false)
		while n.skin._job >= 0: # o mundo está parado: quem confere a montagem é a foto
			n.skin._process(0.0)
			await app.get_tree().process_frame
		n.skin._key = 0
		n.skin._shape = 0
		n.skin.refit(0 if away < 9.0 else (1 if away < 18.0 else 2), true)
		n.animate(0.001)
		for l in n.find_children("*", "Label3D", true, false):
			l.visible = false
		if n._bubble != null:
			n._bubble.visible = false


## Gente bem diferente entre si, posta na rua de `view`, e a câmera que a vê: criança, velho, gordo, magro, forte, peles e cabelos. O chapéu sai para o
## cabelo aparecer. Em `passo` andam e correm (um sim, um não); em `oficio` trabalham com a ferramenta na mão; em `conversa` são dois, frente a frente.
const HOW := { # cena: [quem do elenco, distância da câmera, espaço entre eles, altura para onde ela olha] (unidades)
	"fila": [[0, 1, 2, 3, 4, 5, 6, 7], 3.5, 0.56, 0.62], "perto": [[1, 3, 5, 6], 1.9, 0.46, 0.92], "conversa": [[4, 6], 1.35, 0.5, 0.95],
	"passo": [[0, 4, 1, 6, 2], 3.1, 0.78, 0.60], "oficio": [[4, 5, 1], 2.5, 0.95, 0.62]}


static func _line(app: Node, all: Array, view: Transform3D, scene: String) -> Array:
	var want := [
		func(n): return absf(_age(n) - 7.0) * 3.0,
		func(n): return -_age(n) + (0.0 if n.spec.get("sex", "") != "Female" else 5.0),
		func(n): return (_body(n, "thin") - _body(n, "fatup")) * 40.0,
		func(n): return (_body(n, "fatup") - _body(n, "thin")) * 40.0 + absf(_age(n) - 25.0),
		func(n): return -_body(n, "muscle") * 40.0,
		func(n): return -_dark(n) * 40.0 + (0.0 if n.spec.get("sex", "") == "Female" else 20.0),
		func(n): return _dark(n) * 40.0 + (0.0 if n.spec.get("sex", "") == "Female" else 20.0) + absf(_age(n) - 28.0) * 0.4,
		func(n): return absf(_age(n) - 14.0) * 3.0,
	]
	var cast := []
	for w: Callable in want:
		var best = null
		for n in all:
			if not cast.has(n) and _age(n) >= 4.0 and (best == null or w.call(n) < w.call(best)):
				best = n
		if best != null:
			cast.append(best)
	var how: Array = HOW[scene]
	var out := []
	for i in how[0]:
		if i < cast.size():
			out.append(cast[i])
	var flat := (-view.basis.z * Vector3(1, 0, 1)).normalized()
	var side := flat.cross(Vector3.UP)
	for i in out.size():
		var n = out[i]
		var at: Vector3 = view.origin + flat * (float(how[1]) + (0.25 if scene == "fila" and i % 2 == 1 else 0.0)) + side * (i - (out.size() - 1) * 0.5) * float(how[2])
		at.y = Grid.lift_at(at.x, at.z)
		n.frozen = false
		n._hat_gone = true
		if n._hat != null:
			n._hat.visible = false
		n.running = scene == "passo" and i % 2 == 1
		n.set_action(3, null)
		n.pose = "idle"
		n.face_point = Vector3.INF
		var way := side if scene == "passo" else -flat
		if scene == "conversa":
			way = (side * (1.0 if i == 0 else -1.0) - flat * 0.45).normalized()
		n.rotation.y = atan2(way.x, way.z) + (0.35 - 0.1 * i if scene in ["fila", "perto"] else 0.5 if scene == "oficio" else 0.0)
		n.rest_yaw = n.rotation.y
		n.global_position = at
		if scene == "passo":
			var pace := 2.6 if n.running else 0.95
			var steps := 50 + i * 5
			n.global_position = at - way * pace * DT * steps
			n.glide_to(n.position + way * pace * DT * steps * 2.0, DT * steps * 2.0)
			for k in steps:
				n.advance(DT)
		else:
			if scene == "oficio":
				n.spec = n.spec.duplicate()
				n.spec.tool = ["hammer", "hoe", "axe"][i]
				n._set_tool_kind(n.spec.tool)
				n.pose = "work"
				n._sync_props()
			for k in 40 + i * 7:
				n.animate(DT)
			if scene in ["conversa"]:
				n.play_gesture("talk", 2.0)
				for k in 12 + i * 9:
					n.animate(DT)
			n.global_position = at
	print("estilos: ", scene, "=", out.map(func(n): return [n.spec.get("sex"), n.spec.get("age"), snappedf(_body(n, "fatup") - _body(n, "thin"), 0.01), snappedf(_body(n, "muscle"), 0.01)]))
	var eye := view.origin
	var aim: Vector3 = eye + flat * float(how[1])
	aim.y = Grid.lift_at(aim.x, aim.z) + float(how[3])
	eye.y = aim.y + (0.06 if scene in ["conversa", "perto"] else 0.30)
	return [out, Transform3D(Basis(), eye).looking_at(aim)]


static func _age(n) -> float:
	return float(n.spec.get("age", 30))


static func _body(n, key: String) -> float:
	return float(Form.of(PersonSkin.From.of(n)).traits.get(key, 0.0))


static func _dark(n) -> float:
	return 1.0 - (PersonSkin.From.of(n).get("skin", Color("d9a680")) as Color).get_luminance()
