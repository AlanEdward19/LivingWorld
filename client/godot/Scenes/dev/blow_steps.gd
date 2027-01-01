extends RefCounted
## #1460 (só captura): `golpe:entra` encarna o adulto mais perto de quem trabalha na rua com mais gente em volta; `golpe:perto[,trabalho]` leva o corpo de quem joga até a pessoa mais próxima (com `trabalho`, a que `golpe:entra` achou trabalhando);
## `golpe:bate[,n]` golpeia pelo jogo, como a tecla; `golpe:diz` imprime o que o motor diz de quem está a 20 m; `golpe:olha,<graus>` põe a câmera de lado.

const Grid := preload("res://Scenes/grid.gd")

static var target := -1
static var _eye: Camera3D = null


static func run(app: Node, arg: String) -> void:
	var a := arg.split(",")
	match a[0]:
		"entra": await _enter(app)
		"perto": await _near(app, a.size() > 1, target if a.size() > 1 else -1)
		"bate":
			for i in int(a[1]) if a.size() > 1 else 1:
				var heard := func(id: int, body: Dictionary) -> void: print("golpe: em ", id, " -> ", body.get("outcome"), " dano=", body.get("damage"), " reação=", body.get("reaction"), " morreu=", body.get("lethal"))
				var refused := func(text: String) -> void: print("golpe: recusado: ", text)
				app.player_hud.struck_result.connect(heard)
				app.player_hud.warning.connect(refused)
				await _face(app)
				await app.player_hud.strike(target)
				app.player_hud.struck_result.disconnect(heard)
				app.player_hud.warning.disconnect(refused)
				await app.get_tree().create_timer(1.1).timeout
		"diz": _tell(app)
		"mata": # #1461: até ele cair, indo atrás dele
			for i in 15:
				if app.store.lying.has(target) or not app.world_view.npc_nodes.has(target):
					break
				var prey = app.person_node(target)
				await _near(app, false, target if prey.position.distance_to(_own(app).position) < Grid.units(10.0) else -1) # quem já fugiu não se alcança: o mais perto
				await run(app, "bate")
			print("golpe: caiu ", target, " -> ", app.store.lying.get(target, {}).get("stage", "não está no chão"), " casa=", app.store.lying.get(target, {}).get("building", "?"))
			if not app.store.lying.has(target): # sem corpo não há o que mostrar: não segura a máquina à toa
				print("golpe: ninguém caiu, encerro")
				app.get_tree().quit()
		"espera": # `golpe:espera,<etapa>`: até o corpo estar nela
			for i in 480:
				if String(app.store.lying.get(target, {}).get("stage", "")) == a[1]:
					break
				await app.get_tree().create_timer(0.5).timeout
			print("golpe: esperei ", a[1], " -> ", app.store.lying.get(target, {}).get("stage", "-"))
		"corpo": # a câmera olha o corpo, onde ele estiver, e diz em que pé está
			var info: Dictionary = app.store.lying.get(target, {})
			print("golpe: corpo ", target, " etapa='", info.get("stage", "-"), "' em ", info.get("at", "-"), " leva=", info.get("bearer", -1), " marca=", info.get("marker", ""))
			if not info.is_empty():
				var spot := Vector3(info.at.x * Grid.CELL, Grid.lift_at(info.at.x * Grid.CELL, info.at.y * Grid.CELL), info.at.y * Grid.CELL)
				if info.stage == "" and app.person_node(target) != null:
					spot = app.person_node(target).global_position
					print("golpe: figura em ", spot, " visível=", app.person_node(target).is_visible_in_tree(), " pose=", app.person_node(target).pose)
				elif info.stage == "carried" and app.person_node(int(info.bearer)) != null: # anda: a foto é de onde ele está agora
					var bearer = app.person_node(int(info.bearer))
					spot = bearer.global_position
					print("golpe: quem leva em ", spot, " visível=", bearer.is_visible_in_tree(), " braços=", bearer.carries)
				var back: Vector3 = app.rig.camera.global_basis.z
				back = Vector3(back.x, 0.0, back.z).normalized()
				if _eye == null or not is_instance_valid(_eye): # a câmera do jogo volta sempre para quem joga: esta é só da foto
					_eye = Camera3D.new()
					_eye.fov = 50.0
					app.add_child(_eye)
				_eye.global_position = spot + (back * 2.2 + Vector3.UP * 4.0) * Grid.units(1.0)
				_eye.look_at(spot)
				_eye.make_current()
		"olha":
			app.rig.yaw += deg_to_rad(float(a[1]))
			app.rig.view_yaw = app.rig.yaw


static func _own(app: Node) -> Node3D:
	return app.person_node(app.player_hud.npc_id)


static func _enter(app: Node) -> void:
	var people: Array = app.world_view.npc_nodes.values().filter(func(n: Node3D) -> bool: return n.visible and int(app.store.npcs.get(n.npc_id, {}).get("obs", {}).get("age", 0)) >= 18)
	var around := func(n: Node3D) -> int: return people.filter(func(o: Node3D) -> bool: return o.position.distance_to(n.position) < Grid.units(14.0)).size()
	var busy := people.filter(func(n: Node3D) -> bool: return n.pose == "work")
	if busy.is_empty():
		busy = people
	var beside := func(n: Node3D) -> float: return busy.filter(func(o: Node3D) -> bool: return o != n).map(func(o: Node3D) -> float: return o.position.distance_to(n.position)).min() if busy.size() > 1 else 0.0
	var crowded := busy.filter(func(n: Node3D) -> bool: return around.call(n) >= 4)
	if not crowded.is_empty():
		busy = crowded
	busy.sort_custom(func(x: Node3D, y: Node3D) -> bool: return beside.call(x) < beside.call(y))
	var worker: Node3D = busy[0]
	target = worker.npc_id
	people = busy.filter(func(n: Node3D) -> bool: return n != worker) if busy.size() > 1 else people.filter(func(n: Node3D) -> bool: return n != worker) # quem trabalha ao lado está no mesmo chão aberto
	people.sort_custom(func(x: Node3D, y: Node3D) -> bool: return x.position.distance_to(worker.position) < y.position.distance_to(worker.position))
	print("golpe: entro em ", people[0].npc_id, ", a ", snappedf(people[0].position.distance_to(worker.position) / Grid.units(1.0), 0.1), " m de ", worker.npc_id, " que trabalha com ", around.call(worker), " em volta")
	await load("res://Scenes/dev_steps.gd").run(app, ["player:%d" % people[0].npc_id])


static func _near(app: Node, busy: bool, only := -1) -> void:
	var own := _own(app)
	var best := INF
	target = only
	for id: int in app.world_view.npc_nodes:
		var actor = app.person_node(id)
		var npc: Dictionary = app.store.npcs.get(id, {})
		if actor == own or only >= 0 or not actor.visible or actor.pose == "sleep" or app.store.lying.has(id) or npc.is_empty() or int(npc.get("obs", {}).get("age", 0)) < 18:
			continue
		var far: float = actor.position.distance_to(own.position)
		if busy and actor.pose != "work":
			far += 500.0
		if far < best:
			best = far
			target = id
	print("golpe: alvo ", target, " ", app.store.names.get(target, "?"), " a ", snappedf(best, 0.1), " pose=", app.person_node(target).pose if target >= 0 else "")
	await _walk_to(app)
	print("golpe: a ", snappedf(_own(app).position.distance_to(app.person_node(target).position) / Grid.units(1.0), 0.1), " m")


## Anda com W até o golpe alcançar a figura que se vê, virando o olhar a cada 0,1 s; desiste em 8 s (parede ou móvel no meio).
static func _walk_to(app: Node) -> void:
	var press := InputEventKey.new()
	press.keycode = KEY_W
	press.physical_keycode = KEY_W
	press.pressed = true
	var walking := false
	for i in 80:
		var prey = app.person_node(target)
		if prey == null or prey.position.distance_to(_own(app).position) < Grid.units(1.6):
			break
		var to: Vector3 = prey.position - _own(app).position
		app.rig.yaw = atan2(-to.x, -to.z) - app.rig.swing()
		app.rig.view_yaw = app.rig.yaw
		if not walking:
			Input.parse_input_event(press)
			walking = true
		await app.get_tree().create_timer(0.1).timeout
	if walking:
		var release: InputEventKey = press.duplicate()
		release.pressed = false
		Input.parse_input_event(release)


static func _face(app: Node) -> void:
	var to: Vector3 = app.person_node(target).position - _own(app).position if app.person_node(target) != null else Vector3.FORWARD
	app.rig.yaw = atan2(-to.x, -to.z) - app.rig.swing()
	app.rig.view_yaw = app.rig.yaw
	await app.get_tree().create_timer(0.2).timeout


static func _tell(app: Node) -> void:
	for id: int in app.world_view.npc_nodes:
		var actor = app.world_view.npc_nodes[id]
		var npc: Dictionary = app.store.npcs.get(id, {})
		var obs: Dictionary = npc.get("obs", {})
		if id == target or String(obs.get("combat", "")) != "":
			var room = app.stage.interior_view if app.stage != null else null
			var inside = room.occupant_nodes.get(id) if room != null else null
			print("golpe: onde ", id, " mapa=", actor.position, " visto=", actor.is_visible_in_tree(), " casa=", inside.position if inside != null else "-", " visto=", inside.is_visible_in_tree() if inside != null else false, " eu=", _own(app).position, " motor=", npc.get("location", npc.get("cell")), " rota=", actor.walk != null)
			print("golpe: ", id, " ", obs.get("name", "?"), " ação=", npc.get("action"), " pose=", actor.pose, " combate='", obs.get("combat", ""), "' com=", obs.get("combat_with", -1),
				" a ", snappedf(app.person_node(id).position.distance_to(_own(app).position) / Grid.units(1.0), 0.1), " m, sentimento=", obs.get("dominant", ""))
	print("golpe: caídos=", app.store.lying.keys())
