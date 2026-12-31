extends Node
## #611: a cena da beira do rio para captura e varredura (passo `bank:x,y[,zoom]` do `--steps`; o jogo normal nunca a cria). Só desenho: o
## motor não muda. (x, y) é a célula de água da margem de cima de um rio que corre para o lado. Põe ali corpos feitos como os do jogo (o
## `spawn` do NpcRenderer): dois andando da trilha à água e à outra margem, um andando rente à beira, um parado na água, um parado na
## margem e um dormindo na grama; uma trilha que chega à água e segue do outro lado; um espólio na grama e outro no rio.

const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")

const PACE_CELLS := 0.93 ## células por segundo: 1,4 m/s
const SLEEP := 1
const IDLE := 5
const FIRST_ID := 900611 ## ids que o motor não usa

var walkers: Array = [] ## [ator, [células], próxima]


static func start(app: Node, arg: String) -> void:
	var parts := arg.split(",")
	var at := Vector2i(int(parts[0]), int(parts[1]))
	var scene := new()
	scene.name = "BankScene"
	app.add_child(scene)
	scene._set_up(app, at)
	app.focus_point(Grid.to_world(at))
	if parts.size() > 2:
		app.rig.set_zoom(float(parts[2]))


func _set_up(app: Node, at: Vector2i) -> void:
	var view = app.world_view
	var city := String(app.store.city.get("id", ""))
	for y in range(at.y - 5, mini(at.y + 5, app.store.map_size.y)):
		app.store.roads[Vector2i(at.x, y)] = {"cell": Vector2i(at.x, y), "city": city, "surface": 0, "users": 30, "main": false, "square": false,
			"wear": 400, "use_band": 3, "planned": false, "condition": -1, "work": {}, "ground": "", "snow_cm": 0.0, "wet_pm": 0, "extra": {}}
	app.store.leavings[-611] = {"cell": at + Vector2i(3, -1), "design_id": 0}
	app.store.leavings[-612] = {"cell": at + Vector2i(4, 0), "design_id": 0}
	view._mark_ground()
	view.items.bounds_filter = Rect2i()
	view.items.rebuild()
	var plan := [
		[[at + Vector2i(0, -3), at + Vector2i(0, -1), at, at + Vector2i(0, 1), at + Vector2i(0, 2)], IDLE],
		[[at + Vector2i(0, 2), at + Vector2i(0, 1), at, at + Vector2i(0, -2)], IDLE],
		[[at + Vector2i(-3, -1), at + Vector2i(-1, -1), at + Vector2i(-1, 0), at + Vector2i(1, 0), at + Vector2i(2, -1)], IDLE],
		[[at + Vector2i(2, 0)], IDLE],
		[[at + Vector2i(1, -1)], IDLE],
		[[at + Vector2i(-2, -1)], SLEEP],
	]
	var models: Array = app.store.npcs.keys().filter(func(id): return app.store.npcs[id].get("obs", {}).get("age", 30) >= 18)
	models.sort()
	for k in plan.size(): # o corpo de um morador, com id próprio: quem o motor move segue o caminho dele, longe daqui
		var info: Dictionary = app.store.npcs[models[k % models.size()]].duplicate(true)
		info.merge({"id": FIRST_ID + k, "cell": plan[k][0][0], "action": plan[k][1], "route": [], "target": {}}, true)
		app.store.npcs[info.id] = info
		view.npcs.spawn(info)
		walkers.append([view.npc_nodes[info.id], plan[k][0], 1])


func _process(_delta: float) -> void:
	NpcActor.frozen = false # o mundo pode estar em pausa (a mesma hora no antes e no depois): esta gente anda assim mesmo
	for walker in walkers:
		var actor = walker[0]
		if not is_instance_valid(actor) or walker[1].size() < 2 or actor.is_moving():
			continue
		var cells: Array = walker[1]
		var lap: int = 2 * cells.size() - 2 # vai e volta
		var k: int = int(walker[2]) % lap
		var next: Vector2i = cells[k if k < cells.size() else lap - k]
		walker[2] = k + 1
		actor.move_to(next, Vector2(next - actor.cell).length() / PACE_CELLS)
