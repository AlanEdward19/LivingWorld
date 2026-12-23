extends RefCounted
## #912: o passo `rift` das capturas e do vídeo:
##   rift:CÉU,PROGRESSO[,RAIO[,face]]  a incursão nesse ponto, sem servidor (na forma da API), em volta de onde a câmera olha; `face` vira o olhar
##   rift:TIPO                         o fim dela (Merged, Destroyed, Averted...)          rift:off   tira a incursão
##   rift:go[,T]                       a de verdade: o admin a começa e o mundo anda T horas por segundo de vídeo (o `pace` de antes diz o ritmo)
##   rift:turn,S[,GRAUS]               o olhar vai em S segundos para o outro mundo, GRAUS acima do horizonte
##   rift:until,end | rift:until,clear espera o fim começar, ou o céu limpar

const ReelSteps := preload("res://Scenes/dev/reel_steps.gd")
const LIMIT_S := 60.0


## A resposta de `GET /multiverse/incursions` com uma incursão neste ponto (`outcome` vazio = ainda aberta).
static func body(sky: float, progress: float, zone := Vector3.ZERO, outcome := "") -> Array:
	return [{"id": "ensaio", "universes": ["aqui", "outro"], "stage": "%d" % int(sky * 10.0), "sky": sky, "progress": progress,
		"contact": [{"universeId": "aqui", "x": zone.x, "y": zone.y, "radius": zone.z}],
		"outcomeKind": outcome if outcome != "" else null, "endedMs": 1 if outcome != "" else null}]


static func run(app: Node, arg: String) -> void:
	var parts := arg.split(",")
	var node = app.incursion_sky
	match parts[0]:
		"off":
			node.seen = {}
			node.ending = ""
			node._finish()
		"go":
			var api = app.api.transport
			await api.request("POST", "/simulation/tick-delta", {"deltaMs": 3600000})
			var begun: Dictionary = await api.request("POST", "/multiverse/incursions", {})
			await api.request("POST", "/simulation/speed", {"ticksPerSecond": (float(parts[1]) if parts.size() > 1 else 6.0) * ReelSteps.pace})
			await api.request("POST", "/simulation/resume", {})
			node.ask()
			print("rift: começou (HTTP ", begun.status, ")")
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
