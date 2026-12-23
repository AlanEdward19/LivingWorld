extends RefCounted
## #912: o passo `rift` das capturas: uma incursão na forma da API, em volta de onde a câmera olha.


## A resposta de `GET /multiverse/incursions` com uma incursão neste ponto (`outcome` vazio = ainda aberta).
static func body(sky: float, progress: float, zone := Vector3.ZERO, outcome := "") -> Array:
	return [{"id": "ensaio", "universes": ["aqui", "outro"], "stage": "%d" % int(sky * 10.0), "sky": sky, "progress": progress,
		"contact": [{"universeId": "aqui", "x": zone.x, "y": zone.y, "radius": zone.z}],
		"outcomeKind": outcome if outcome != "" else null, "endedMs": 1 if outcome != "" else null}]


static func run(app: Node, arg: String) -> void:
	var parts := arg.split(",")
	var node = app.incursion_sky
	if arg == "off":
		node.seen = {}
		node.ending = ""
		node._finish()
		return
	if parts.size() < 2:
		node.hold(body(0.0, 1.0, Vector3.ZERO, arg))
		print("rift: fim=", node.ending)
		return
	var at: Vector3 = app.rig.target
	node.hold(body(float(parts[0]), float(parts[1]), Vector3(at.x, at.z, float(parts[2]) if parts.size() > 2 else 0.0)), true)
	if parts.size() > 3 and parts[3] == "face": # vira o olhar para o outro mundo
		app.rig.yaw = atan2(-node._toward.x, -node._toward.z)
	print("rift: céu=", node.sky, " progresso=", node.progress, " rumo=", node._toward)
