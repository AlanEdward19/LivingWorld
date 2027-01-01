extends RefCounted
## #1427: o passo `nature` das capturas: os olhos de ninguém num ponto do mundo.
##   nature:eye,X,Y[,ALTURA_M[,RUMO[,INCLINAÇÃO]]]  câmera na célula X,Y a ALTURA_M do chão, virada para RUMO (graus, 0 = norte), sem interface
##   nature:near,ESPÉCIE[,DISTÂNCIA_M[,QUAL]]       câmera de frente para o bicho número QUAL (0 = o primeiro) dessa espécie; quem voa, da altura dele
##   nature:flora,0|1                              desliga e liga a flora por dado, para medir o que ela custa
##   nature:count                                   o que está desenhado: bichos, plantas, triângulos e chamadas

const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")


static func run(app: Node, arg: String) -> void:
	var parts := arg.split(",")
	match parts[0]:
		"eye":
			var at := Vector3(float(parts[1]), 0.0, float(parts[2]))
			_look(app, Grid.on_ground(at, Grid.units(_num(parts, 3, 1.7))), deg_to_rad(_num(parts, 4, 0.0)), deg_to_rad(_num(parts, 5, 0.0)))
		"near":
			var fauna = app.world_view.fauna
			var skip := int(_num(parts, 3, 0.0))
			for id in app.store.animals:
				if String(app.store.animals[id].species) == parts[1] and fauna.positions.has(id):
					if skip > 0:
						skip -= 1
						continue
					var there: Vector3 = fauna.positions[id]
					var far := Grid.units(_num(parts, 2, 4.0))
					var from := Grid.on_ground(there + Vector3(0.6, 0, 0.8) * far, Grid.units(1.3))
					from.y = maxf(from.y, there.y + Grid.units(0.4))
					var way := there - from
					_look(app, from, atan2(-way.x, -way.z), atan2(way.y, Vector2(way.x, way.z).length()))
					print("nature: ", parts[1], " #", id, " em ", there)
					return
			print("nature: nenhum ", parts[1])
		"flora": # medir com e sem
			app.world_view.ground_life.flora.off = parts[1] == "0"
		"count":
			var kinds := {}
			for id in app.store.animals:
				var kind := String(app.store.animals[id].species)
				kinds[kind] = int(kinds.get(kind, 0)) + 1
			print("nature: bichos=", kinds, " desenhados=", app.world_view.fauna.instance_count(), " plantas=", app.world_view.ground_life.flora.instance_count(), " (", app.world_view.ground_life.flora.triangle_count(), " triangulos)",
				" video_mb=%.1f" % (RenderingServer.get_rendering_info(RenderingServer.RENDERING_INFO_VIDEO_MEM_USED) / 1048576.0), " triangulos=", RenderingServer.get_rendering_info(RenderingServer.RENDERING_INFO_TOTAL_PRIMITIVES_IN_FRAME),
				" chamadas=", RenderingServer.get_rendering_info(RenderingServer.RENDERING_INFO_TOTAL_DRAW_CALLS_IN_FRAME))


static func _num(parts: PackedStringArray, i: int, other: float) -> float:
	return float(parts[i]) if parts.size() > i else other


static func _look(app: Node, at: Vector3, yaw: float, pitch: float) -> void:
	app._ui.visible = false
	app.toasts.visible = false
	NpcActor.labels_muted = true
	var mark: Node3D = app.world_view.get_node_or_null("NatureEye")
	if mark == null:
		mark = Node3D.new()
		mark.name = "NatureEye"
		app.world_view.add_child(mark)
	mark.position = at - Vector3.UP * Grid.units(1.1)
	app.rig.follow(mark)
	app.rig.set_mode(app.rig.FIRST)
	app.rig.yaw = yaw
	app.rig.pitch = pitch
