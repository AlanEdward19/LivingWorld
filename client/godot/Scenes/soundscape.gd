extends RefCounted
## #540: o que se ouve em volta do ponto de vista, para o ambiente sonoro (`ambience.gd`): água por perto, gente acordada na rua, dentro ou
## fora de casa, de perto ou de longe. Lido uma vez por segundo, só nas células vizinhas: não depende do tamanho do mundo nem da população.

const EVERY := 1.0 ## segundos
const WATER_REACH := 9 ## células: até onde um rio se ouve
const CROWD_REACH := 7
const SLEEP := 1
const Grid := preload("res://Scenes/grid.gd")


static func read(app) -> Dictionary:
	if app.world_view == null or app.rig == null or app.store == null:
		return app.ambience.OUTSIDE
	var ground: bool = app.rig.mode != app.rig.ISO # câmera de gente: ouve tudo de perto
	var close := 1.0 if ground else closeness(app.rig.zoom_size)
	if app.store.kind == "World" and not ground and app.world_view.bubble_zoom:
		close = 0.0
	var center := Grid.to_cell(app.world_view.view_center)
	var npcs = app.world_view.npcs
	return {
		"indoors": app.stage != null and app.stage.active,
		"river": river_level(app.store.rivers, center) if close > 0.0 else 0.0,
		"people": crowd(npcs.cell_members, npcs.nodes, center) if close > 0.0 else 0,
		"close": close,
	}


## #869: de onde se ouve o fogo: o olho no corpo ou o meio da vista (células), a altura da vista e a casa aberta em foco.
static func ear(app) -> Dictionary:
	if app.world_view == null or app.rig == null or app.store == null or app.store.kind == "World":
		return {}
	var at: Vector3 = app.world_view.view_center
	return {"at": Vector2(at.x, at.z) / Grid.CELL, "close": 1.0 if app.rig.mode != app.rig.ISO else closeness(app.rig.zoom_size),
		"inside": int(app.stage.covered_building) if app.stage != null and app.stage.active else -1}


## Vista de cima: cheio até 14 unidades de altura, nada a partir de 60.
static func closeness(zoom: float) -> float:
	return clampf(1.0 - (zoom - 14.0) / 46.0, 0.0, 1.0)


## 1 na margem, 0 a partir de `WATER_REACH` células.
static func river_level(rivers: Dictionary, center: Vector2i) -> float:
	if rivers.is_empty():
		return 0.0
	var best := INF
	for y in range(-WATER_REACH, WATER_REACH + 1):
		for x in range(-WATER_REACH, WATER_REACH + 1):
			if rivers.has(center + Vector2i(x, y)):
				best = minf(best, Vector2(x, y).length())
	return clampf(1.0 - (best - 1.0) / WATER_REACH, 0.0, 1.0) if best < INF else 0.0


static func crowd(members: Dictionary, nodes: Dictionary, center: Vector2i) -> int:
	var count := 0
	for y in range(-CROWD_REACH, CROWD_REACH + 1):
		for x in range(-CROWD_REACH, CROWD_REACH + 1):
			for id in members.get(center + Vector2i(x, y), []):
				var node = nodes.get(id)
				if node != null and is_instance_valid(node) and node.visible and int(node.action) != SLEEP:
					count += 1
	return count
