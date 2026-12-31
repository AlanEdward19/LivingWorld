extends RefCounted
## #912: o passo `rift` das capturas e do vídeo:
##   rift:CÉU,PROGRESSO[,RAIO[,face]]  a incursão nesse ponto, sem servidor (na forma da API), em volta de onde a câmera olha; `face` vira o olhar
##   rift:TIPO                         o fim dela (Merged, Destroyed, Averted...)          rift:off   tira a incursão
##   rift:begin                        a de verdade: o admin a começa e o mundo espera, com o céu ainda inteiro
##   rift:go[,T]                       e ela segue: o mundo anda T horas por segundo de vídeo (o `pace` de antes diz o ritmo)
##   rift:street[,GRAUS]               o olhar de quem está na rua ou no campo, com gente e casas à frente e o outro mundo por cima
##   rift:clean                        sem interface, nomes nem mouse sobre alguém          rift:low   as sombras baixas das Opções
##   rift:turn,S[,GRAUS]               o olhar vai em S segundos para o outro mundo, GRAUS acima do horizonte
##   rift:until,end | rift:until,clear espera o fim começar, ou o céu limpar

const ReelSteps := preload("res://Scenes/dev/reel_steps.gd")
const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const LIMIT_S := 60.0
const EDGE := 14 ## células de campo em volta das casas onde a câmera ainda pode ficar


## A resposta de `GET /multiverse/incursions` com uma incursão neste ponto (`outcome` vazio = ainda aberta).
static func body(sky: float, progress: float, zone := Vector3.ZERO, outcome := "") -> Array:
	return [{"id": "ensaio", "universes": ["aqui", "outro"], "stage": "%d" % int(sky * 10.0), "sky": sky, "progress": progress,
		"contact": [{"universeId": "aqui", "x": zone.x, "y": zone.y, "radius": zone.z}],
		"outcomeKind": outcome if outcome != "" else null, "endedMs": 1 if outcome != "" else null}]


## De onde olhar para `toward`: 4 a 8 pessoas de 6 a 12 m à frente, casas ao fundo, ninguém a menos de 4 m e nenhuma parede colada; uma rua
## ou o campo na beira da vila. Pura.
static func street_spot(toward: Vector3, roads: Array, boxes: Array, people: Array) -> Vector3:
	var ahead := Vector2(toward.x, toward.z).normalized()
	var cells := roads.duplicate()
	if not boxes.is_empty():
		var town: AABB = boxes.reduce(func(all: AABB, box: AABB) -> AABB: return all.merge(box))
		for x in range(floori(town.position.x) - EDGE, ceili(town.end.x) + EDGE, 2):
			for y in range(floori(town.position.z) - EDGE, ceili(town.end.z) + EDGE, 2):
				cells.append(Vector2i(x, y))
	cells.sort()
	var best := Vector3.ZERO
	var best_score := -INF
	for cell: Vector2i in cells:
		var at := Grid.to_world(cell)
		var houses := 0.0
		var front := 0.0
		var score := 0.0
		for box: AABB in boxes:
			var gap := Vector2(maxf(maxf(box.position.x - at.x, at.x - box.end.x), 0.0), maxf(maxf(box.position.z - at.z, at.z - box.end.z), 0.0)).length()
			if gap < 1.5:
				score -= 20.0
			houses += _seen(ahead, at, box.get_center(), 16.0, 60.0, 0.75)
			score -= 3.0 * _seen(ahead, at, box.get_center(), 0.0, 14.0, 0.8) # uma casa logo à frente tapa o céu
		for one: Vector3 in people:
			front += _seen(ahead, at, one, 6.0, 12.0, 0.75)
			score -= 10.0 * _seen(ahead, at, one, 0.0, 4.0, -1.0) + 0.5 * _seen(ahead, at, one, 4.0, 6.0, 0.7)
		score += minf(houses, 6.0) + 2.0 * minf(front, 6.0) - maxf(front - 8.0, 0.0)
		if score > best_score:
			best_score = score
			best = at
	return best


## 1 se `what` está entre `near` e `far` metros de `at` e dentro do cone (cosseno `wide`) em volta de `ahead`.
static func _seen(ahead: Vector2, at: Vector3, what: Vector3, near: float, far: float, wide: float) -> float:
	var way := Vector2(what.x - at.x, what.z - at.z)
	var gap := way.length()
	return 1.0 if gap >= Grid.units(near) and gap < Grid.units(far) and (gap < 0.01 or way.dot(ahead) / gap >= wide) else 0.0


static func run(app: Node, arg: String) -> void:
	var parts := arg.split(",")
	var node = app.incursion_sky
	match parts[0]:
		"off":
			node.seen = {}
			node.ending = ""
			node._finish()
		"begin":
			var api = app.api.transport
			await api.request("POST", "/simulation/pause", {})
			await api.request("POST", "/simulation/tick-delta", {"deltaMs": 3600000})
			var begun: Dictionary = await api.request("POST", "/multiverse/incursions", {})
			node.ask()
			await _until(app, func() -> bool: return not node.seen.is_empty())
			print("rift: começou (HTTP ", begun.status, ") rumo=", node._toward)
			node._finish()
			node._held = true
		"go":
			var api = app.api.transport
			await api.request("POST", "/simulation/speed", {"ticksPerSecond": (float(parts[1]) if parts.size() > 1 else 6.0) * ReelSteps.pace})
			await ReelSteps.resume(app) # #1033: foi o roteiro que soltou o mundo
			node._held = false
			node.ask()
		"street":
			var boxes: Array = app.world_view.buildings.nodes.values().map(func(b): return b.get_meta("box", AABB())).filter(func(b: AABB) -> bool: return b.size != Vector3.ZERO)
			var people: Array = app.world_view.npc_nodes.values().filter(func(n: Node3D) -> bool: return n.is_visible_in_tree()).map(func(n: Node3D) -> Vector3: return n.position)
			var spot := street_spot(node._toward, app.store.roads.keys(), boxes, people)
			var mark := Node3D.new() # os olhos de ninguém: um pouco acima das cabeças
			app.world_view.add_child(mark)
			mark.position = spot + Vector3.UP * Grid.units(0.6)
			app.rig.follow(mark)
			app.rig.set_mode(app.rig.FIRST)
			app.rig.yaw = atan2(-node._toward.x, -node._toward.z)
			app.rig.pitch = deg_to_rad(float(parts[1]) if parts.size() > 1 else 21.0)
			var ahead := Vector2(node._toward.x, node._toward.z).normalized()
			print("rift: rua em ", spot, " casas=", boxes.size(), " gente=", people.size(), " de 6 a 12 m à frente=", people.reduce(func(n: float, one: Vector3) -> float: return n + _seen(ahead, spot, one, 6.0, 12.0, 0.75), 0.0),
				" a menos de 4 m=", people.reduce(func(n: float, one: Vector3) -> float: return n + _seen(ahead, spot, one, 0.0, 4.0, -1.0), 0.0))
		"clean":
			app._ui.visible = false
			NpcActor.labels_muted = true
			app.get_viewport().warp_mouse(Vector2(2, 2))
		"low":
			if app.settings != null:
				app.settings.shadows = 1
				app.settings.apply_shadows(app.get_viewport())
			print("rift: sombras baixas=", app.settings != null)
		"turn":
			await _until(app, func() -> bool: return not node.seen.is_empty())
			var turn := wrapf(atan2(-node._toward.x, -node._toward.z) - app.rig.yaw, -PI, PI)
			var lift: float = deg_to_rad(float(parts[2]) if parts.size() > 2 else 16.0) - app.rig.pitch
			await ReelSteps._ease(app, float(parts[1]), func(step: float) -> void:
				app.rig.orbit(turn * step)
				app.rig.pitch += lift * step)
		"until":
			await _until(app, (func() -> bool: return node.ending != "") if parts[1] == "end" else (func() -> bool: return node.seen.is_empty() and node.ending == ""))
			print("rift: ", parts[1], " | etapa=", node.seen.get("stage", ""), " fim=", node.ending)
		_:
			if parts.size() < 2:
				node.hold(body(0.0, 1.0, Vector3.ZERO, arg))
				print("rift: fim=", node.ending)
				return
			var at: Vector3 = app.rig.target
			node.hold(body(float(parts[0]), float(parts[1]), Vector3(at.x, at.z, float(parts[2]) if parts.size() > 2 else 0.0)), true)
			if parts.size() > 3 and parts[3] == "face":
				app.rig.yaw = atan2(-node._toward.x, -node._toward.z)
			print("rift: céu=", node.sky, " progresso=", node.progress, " rumo=", node._toward)


static func _until(app: Node, done: Callable) -> void:
	var waited := 0.0
	while not done.call() and waited < LIMIT_S:
		await app.get_tree().process_frame
		waited += app.get_process_delta_time()
