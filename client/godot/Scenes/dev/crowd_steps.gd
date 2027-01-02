extends RefCounted
## #257 (só captura e medida): `rua:<cidade>,<metros>` abre a cidade pelo nome e olha o centro dela com essa largura; `rua:conta` diz quantos andam e quantos carros rodam a até 120 m
## do centro olhado, e quantos deles estão desenhados.

const CrowdCap := preload("res://Scenes/render/crowd_cap.gd")
const CarBook := preload("res://Store/car_book.gd")
const Grid := preload("res://Scenes/grid.gd")


static func run(app: Node, arg: String) -> void:
	if arg != "conta":
		var wanted := arg.get_slice(",", 0)
		for id in app.store.cities:
			if String(app.store.cities[id].get("name", "")) == wanted:
				var at: Vector2i = app.store.cities[id].cell
				await app.enter_scope("City", id)
				app.rig.zoom_size = Grid.units(float(arg.get_slice(",", 1)))
				app.rig.focus(Grid.to_world(at))
				return
		print("rua: sem a cidade ", wanted)
		return
	var tick: float = app.world_view.npcs.clock.tick
	var center := Vector2(app.rig.target.x, app.rig.target.z)
	var reach := Grid.units(120.0)
	var walking := 0
	var drawn := 0
	for id in app.store.npcs:
		var info: Dictionary = app.store.npcs[id]
		if (info.get("route", []) as Array).is_empty() or tick > float(info.arrival) or CrowdCap.spot(info, tick).distance_to(center) > reach:
			continue
		walking += 1
		drawn += 1 if app.world_view.npc_nodes.has(id) else 0
	var cars := 0
	for id in app.store.cars:
		var spot := CarBook.at(app.store.cars[id], tick)
		cars += 1 if spot.moving and not spot.away and Vector2(spot.at.x, spot.at.y).distance_to(center) <= reach else 0
	print("rua: hora=%.2f andando=%d desenhados=%d carros=%d figuras=%d" % [fposmod(tick, 24.0), walking, drawn, cars, app.world_view.npc_nodes.size()])
