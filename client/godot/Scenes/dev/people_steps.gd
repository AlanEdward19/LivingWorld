extends RefCounted
## #1188 (só captura): `gente:espera` aguarda as pessoas à vista ficarem prontas; `gente:cena,<pasta>,<rótulo>` para o relógio e fotografa as duas
## vistas da rua com mais gente, à altura dos olhos, com as pessoas novas e com o boneco; `gente:perto,<pasta>,<rótulo>` a conversa mais próxima;
## `gente:trabalho,<pasta>,<rótulo>` quem trabalha na rua com a ferramenta na mão.
const PersonSkin := preload("res://Scenes/people/person_skin.gd")
const FarMerge := preload("res://Scenes/render/npc_far_merge.gd")


static func run(app: Node, arg: String) -> void:
	var a := arg.split(",")
	if a[0] == "espera":
		await _wait(app)
		return
	if a[0] == "para":
		await app.api.transport.request("POST", "/simulation/pause", {})
		await app.clock_panel.refresh()
		return
	if a[0] == "ate":
		await load("res://Scenes/dev/style_steps.gd").until(app, float(a[1]))
		return
	if a[0] == "estilo": # `gente:estilo,<id>`: a cidade aberta passa a esse estilo (a medida pareada, na mesma sessão)
		load("res://Scenes/dev/style_steps.gd").switch(app, a[1])
		return
	if a[0] == "estilos": # #1420: a mesma cena em cada estilo de corpo
		await load("res://Scenes/dev/style_steps.gd").run(app, a.slice(1))
		return
	if a[0] == "boneco": # antes de abrir a cidade: só o boneco, para comparar a memória
		PersonSkin.on = false
		return
	if a[0] == "liga": # `gente:liga,0|1`: na mesma cena, o boneco ou as pessoas novas (a medida pareada)
		PersonSkin.paused = a[1] == "0"
		for n in app.world_view.npc_nodes.values():
			if n.skin != null:
				n.skin.step_back(PersonSkin.paused)
				if not PersonSkin.paused: # quem está longe é da multidão: sem isto a pessoa saía desenhada duas vezes na medida
					n.skin.sync()
		await app.get_tree().create_timer(1.0).timeout
		return
	for n in app.find_children("*", "CanvasLayer", true, false) + app.find_children("*", "Label3D", true, false):
		n.visible = false
	_plain(app)
	app.world_view.process_mode = Node.PROCESS_MODE_DISABLED
	app.rig.process_mode = Node.PROCESS_MODE_DISABLED
	var cam: Camera3D = app.get_viewport().get_camera_3d()
	var all: Array = app.world_view.npc_nodes.values().filter(func(n): return n.visible and n.is_inside_tree() and n.veil == null)
	cam.fov = 42.0
	var busy := all.filter(func(n): return n.pose == "work" and String(n.spec.get("tool", "")) not in ["", "needle", "scale"])
	if a[0] == "trabalho":
		print("gente: trabalhando com ferramenta=", busy.size(), " ", busy.map(func(n): return n.spec.tool))
	var views := await _seen(app, cam, busy if a[0] == "trabalho" else all, _views(app, cam, all, busy if a[0] == "trabalho" else all)) if a[0] != "perto" else await _seen(app, cam, all, _close(app, all))
	for k in views.size():
		cam.global_transform = views[k]
		var near := all.filter(func(n): return n.global_position.distance_to(cam.global_position) < 40.0)
		for n in near:
			if a[0] == "perto" or n.global_position.distance_to(cam.global_position) < 8.0:
				n.set_detail(true)
			n.set_far(false)
			n.animate(0.6)
			if n.skin == null:
				n.skin = PersonSkin.put_on(n, false)
			while n.skin._job >= 0: # o mundo está parado: quem confere a montagem é a foto
				n.skin._process(0.0)
				await app.get_tree().process_frame
			n.skin.refit(0 if n.global_position.distance_to(cam.global_position) < 14.0 else 1, true)
			n.animate(0.02)
			for l in n.find_children("*", "Label3D", true, false): l.visible = false
			if n._bubble != null: n._bubble.visible = false
		_plain(app)
		await _photo(app, "%s/%s-%s%d-nova.png" % [a[1], a[0], a[2], k + 1])
		for n in near:
			n.skin.step_back(true)
		PersonSkin.paused = true # o boneco põe a peça na mão dele: a pose de agora é a do corpo novo
		for n in near:
			n.animate(0.001)
		_plain(app)
		await _photo(app, "%s/%s-%s%d-antes.png" % [a[1], a[0], a[2], k + 1])
		PersonSkin.paused = false
		for n in near:
			n.skin.sync()


## Os anéis de escolha e a linha da conversa não entram na foto.
static func _plain(app: Node) -> void:
	for n in app.find_children("*", "MeshInstance3D", true, false):
		if n.mesh is TorusMesh:
			FarMerge.draw_piece(n, false) # a argola volta a ficar visível sozinha com o rato em cima
	app.world_view.npcs._links.visible = false


## Coberto por casa, ou encostado nela?
static func _inside(app: Node, p: Vector3) -> bool:
	var walls: Dictionary = app.world_view.npcs.room.walls
	for d in [Vector2.ZERO, Vector2(0.4, 0), Vector2(-0.4, 0), Vector2(0, 0.4), Vector2(0, -0.4)]:
		if walls.has(Vector2i(floori(p.x + d.x), floori(p.z + d.y))):
			return true
	return false


static func _wait(app: Node) -> void:
	var t := 0.0
	while t < 60.0:
		await app.get_tree().create_timer(0.5).timeout
		t += 0.5
		if app.world_view.npc_nodes.values().all(func(n): return n.skin == null or n.skin._job < 0):
			break
	var ready: int = app.world_view.npc_nodes.values().filter(func(n): return n.skin != null and n.skin.fig != null).size()
	print("gente: molde na memoria=", not preload("res://Scenes/people/person_mold.gd").pieces.is_empty(), " montando=", preload("res://Scenes/people/person_mold.gd")._busy, " parado ha ms=", Time.get_ticks_msec() - preload("res://Scenes/people/person_mold.gd")._used)
	print("gente: por malha (cheia, média, leve, mínima)=", [0, 1, 2, 3].map(func(l): return app.world_view.npc_nodes.values().filter(func(n): return n.skin != null and n.skin.fig != null and n.skin.level == l).size()))
	print("gente: prontas=", ready, " de ", app.world_view.npc_nodes.size(), " em ", t, " s; memoria estatica MB=", snappedf(Performance.get_monitor(Performance.MEMORY_STATIC) / 1048576.0, 0.1), " video MB=", snappedf(Performance.get_monitor(Performance.RENDER_VIDEO_MEM_USED) / 1048576.0, 0.01), " texturas MB=", snappedf(Performance.get_monitor(Performance.RENDER_TEXTURE_MEM_USED) / 1048576.0, 0.01), " malhas MB=", snappedf(Performance.get_monitor(Performance.RENDER_BUFFER_MEM_USED) / 1048576.0, 0.01))


## Vistas em que mais gente aparece sem parede na frente e com casa ao fundo.
static func _views(app: Node, cam: Camera3D, all: Array, focus: Array) -> Array:
	var homes: Array = app.store.buildings.values().map(func(b):
		var c = b.get("cell")
		return Vector3(c.x, 0, c.y) if c is Vector2i or c is Vector2 else Vector3(c[0], 0, c[1]) if c is Array else Vector3(c.get("x", 0), 0, c.get("y", 0)))
	var found := []
	for n in focus:
		var c: Vector3 = n.global_position
		if _inside(app, c) or not homes.any(func(h): return Vector2(h.x - c.x, h.z - c.z).length() < 10.0) or homes.any(func(h): return Vector2(h.x - c.x, h.z - c.z).length() < 1.6):
			continue
		for d in 12:
			var eye := c + Vector3(sin(d * PI / 6), 0, cos(d * PI / 6)) * (3.6 if focus.size() == all.size() else 2.4) + Vector3.UP * 1.05
			if _inside(app, eye) or homes.any(func(h): return Vector2(h.x - eye.x, h.z - eye.z).length() < 2.6):
				continue
			var view := Transform3D(Basis(), eye).looking_at(c + Vector3.UP * 0.62)
			var score := 0.0
			for o in all:
				var to: Vector3 = o.global_position - eye
				var l := to.length()
				if l < 1.6:
					score -= 3.0
				elif l < 12.0 and to.normalized().dot(-view.basis.z) > 0.86 and not homes.any(func(h): return Geometry3D.get_closest_point_to_segment(h + Vector3.UP * 0.6, eye, o.global_position + Vector3.UP * 0.6).distance_to(h + Vector3.UP * 0.6) < 1.6):
					score += (1.5 if o.global_basis.z.dot(-to) > 0.0 else 0.5) * clampf(8.0 / l, 0.4, 2.0) * (2.0 if focus.size() < all.size() and focus.has(o) else 1.0)
			score += minf(homes.filter(func(h): return h.distance_to(eye) < 22.0 and (h - eye).normalized().dot(-view.basis.z) > 0.9).size(), 3.0)
			found.append([score, view, c])
	found.sort_custom(func(x, y): return x[0] > y[0])
	var out := []
	var at := []
	for f in found:
		if out.size() < 40 and at.filter(func(c): return c.distance_to(f[2]) < 4.0).size() < 4:
			out.append(f[1]); at.append(f[2])
	print("gente: vistas=", out.size(), " de ", all.size(), " pessoas; notas=", found.slice(0, 3).map(func(f): return snappedf(f[0], 0.1)))
	return out


## Das candidatas, as três em que mais gente aparece de fato (o ponto dela muda quando ela some) e com luz.
static func _seen(app: Node, cam: Camera3D, all: Array, views: Array) -> Array:
	var got := []
	for v in views:
		cam.global_transform = v
		var with := await _frame(app)
		for n in all: n.visible = false
		var without := await _frame(app)
		for n in all: n.visible = true
		var score := 0.0
		for n in all:
			var p: Vector3 = n.global_position + Vector3.UP * 0.7
			var far := p.distance_to(v.origin)
			if cam.is_position_behind(p) or far > 13.0: continue
			var q := cam.unproject_position(p)
			if Rect2(Vector2(60, 40), Vector2(with.get_size()) - Vector2(120, 80)).has_point(q):
				var x := with.get_pixelv(Vector2i(q)); var y := without.get_pixelv(Vector2i(q))
				if absf(x.r - y.r) + absf(x.g - y.g) + absf(x.b - y.b) > 0.06:
					score += (1.6 if n.global_basis.z.dot(v.origin - n.global_position) > 0.0 else 0.5) * clampf(6.0 / far, 0.5, 1.5)
		var small := without.duplicate() as Image
		small.resize(16, 9, Image.INTERPOLATE_BILINEAR)
		var light := 0.0
		for i in 144: light += small.get_pixel(i % 16, i / 16).get_luminance() / 144.0
		got.append([score * clampf(light / 0.30, 0.3, 1.0), v])
	got.sort_custom(func(x, y): return x[0] > y[0])
	var out := []
	for g in got:
		if out.size() < 4 and out.all(func(o): return o.origin.distance_to(g[1].origin) > (4.0 if views.size() >= 30 else 0.8)):
			out.append(g[1])
	print("gente: notas vistas=", got.slice(0, 4).map(func(g): return snappedf(g[0], 0.1)))
	return out


static func _frame(app: Node) -> Image:
	for k in 3:
		await app.get_tree().process_frame
	await RenderingServer.frame_post_draw
	return app.get_viewport().get_texture().get_image()


static func _spot(b: Dictionary) -> Vector3:
	var c = b.get("cell")
	return Vector3(c.x, 0, c.y) if c is Vector2i or c is Vector2 else Vector3(c[0], 0, c[1]) if c is Array else Vector3(c.get("x", 0), 0, c.get("y", 0))


## De perto: duas pessoas paradas, viradas uma para a outra, a câmera por cima do ombro de uma.
static func _close(app: Node, all: Array) -> Array:
	var pairs := []
	for x in all:
		for y in all:
			if x.npc_id < y.npc_id and not _inside(app, x.global_position) and float(x.spec.get("age", 0)) > 15.0 and float(y.spec.get("age", 0)) > 15.0:
				var apart: float = x.global_position.distance_to(y.global_position)
				if apart < 6.0 and not app.store.buildings.values().any(func(b): return _spot(b).distance_to(x.global_position * Vector3(1, 0, 1)) < 3.0):
					pairs.append([apart + (1.5 if String(x.look.get("hat", "")) != "" else 0.0), x, y])
	pairs.sort_custom(func(p, q): return p[0] < q[0])
	var out := []
	var sun := Vector3(1, 0, 0)
	for l in app.find_children("*", "DirectionalLight3D", true, false):
		if l.visible and l.light_energy > 0.05:
			sun = (l.global_basis.z * Vector3(1, 0, 1)).normalized()
			break
	var used := []
	for p in pairs:
		if used.has(p[1]) or used.has(p[2]) or used.size() >= 10:
			continue
		used.append(p[1]); used.append(p[2])
		var x = p[1]; var y = p[2]
		var way: Vector3 = (y.global_position - x.global_position) * Vector3(1, 0, 1)
		way = sun.cross(Vector3.UP).normalized() # de lado para o sol: a câmera fica do lado claro
		y.global_position = x.global_position + way * 0.78
		x.rotation.y = atan2(way.x, way.z); y.rotation.y = atan2(-way.x, -way.z)
		for n in [x, y]:
			n.set_action(3, null)
			n.face_point = (y if n == x else x).position
			n.rest_yaw = n.rotation.y
		var side := way.cross(Vector3.UP)
		side *= signf(side.dot(sun))
		var mid: Vector3 = (x.global_position + y.global_position) * 0.5 + Vector3.UP * 0.92
		out.append(Transform3D(Basis(), mid + side * 1.05 - way * 0.30 + Vector3.UP * 0.06).looking_at(mid + way * 0.06))
		out.append(Transform3D(Basis(), x.global_position - way * 0.42 + side * 0.34 + Vector3.UP * 1.10).looking_at(y.global_position + Vector3.UP * 0.95))
	return out


static func _photo(app: Node, path: String) -> void:
	for k in 10:
		await app.get_tree().process_frame
	await RenderingServer.frame_post_draw
	app.get_viewport().get_texture().get_image().save_png(path)
	print("gente foto ", path)
