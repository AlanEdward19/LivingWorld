extends RefCounted
## #1192: liga ao jogo quem um impacto move. Só nasce quando o motor projeta o primeiro (`thrown`); num mundo sem `Players.Impact`, nunca.

const People := preload("res://Scenes/loose/loose_people.gd")
const Path := preload("res://Scenes/loose/loose_path.gd")
const Indoors := preload("res://Scenes/power/power_indoors.gd")
const Clatter := preload("res://Scenes/loose/loose_clatter.gd")
const Grid := preload("res://Scenes/grid.gd")
const Ring := preload("res://Scenes/loose/fall_ring.gd")


static func attach(app) -> void:
	detach(app)
	var npcs = app.world_view.npcs
	npcs.thrown_wanted = func() -> void: _build(app)
	npcs.figure_of = func(id: int) -> Variant: return app.person_node(id)
	if app.stage != null:
		app.stage.interior_view.thrown_told = func(id: int, actor, raw: Variant) -> void: npcs.tell_thrown(id, actor, Path.parse(raw))


static func detach(app) -> void:
	var npcs = app.world_view.npcs
	if npcs != null:
		if npcs.thrown != null:
			npcs.thrown.clear()
			if is_instance_valid(npcs.thrown.ring):
				npcs.thrown.ring.get_parent().queue_free()
		npcs.thrown = null
		npcs.thrown_wanted = Callable()
		npcs.figure_of = Callable()
	if app.stage != null and is_instance_valid(app.stage):
		app.stage.interior_view.thrown_told = Callable()


static func _build(app) -> void:
	var people := People.new()
	people.layer = app.world_view
	people.eye = func() -> Vector3: return app.rig.camera.global_position
	people.ground_of = func(at: Vector3) -> float: return ground(app, at)
	people.solids_of = func(at: Vector3, reach: float) -> Array: return solids(app, at, reach)
	people.allowed = func() -> bool: return app.settings == null or app.settings.loose_bodies
	people.carried = func(id: int, cells: Vector2, _done: bool, until_ms: float) -> void: _carry(app, id, cells, until_ms)
	people.own_brake = func(id: int, path: Dictionary) -> bool: return app.player_hud != null and id == app.player_hud.npc_id and app.player_hud.coast.takes(path, Path.ending(path))
	var clatter := Clatter.new()
	people.clatter = clatter
	people.thump = func(at: Vector3, force: float) -> void:
		clatter.shake(at, force, app.world_view.items, _pieces(app))
		_thump(app, at, force)
	people.fell = func(actor, path: Dictionary) -> void: _ring(app, people, actor, path)
	app.world_view.npcs.thrown = people


## #1441: o anel de quanto falta para se levantar: nasce na primeira queda de quem joga.
static func _ring(app, people: People, actor, path: Dictionary) -> void:
	if not is_instance_valid(people.ring):
		if path.is_empty():
			return
		people.ring = Ring.new()
		people.ring.now_ms = func() -> float: return app.world_view.npcs.clock.tick * 3600000.0
		var over := CanvasLayer.new()
		over.layer = 0 # por baixo dos painéis
		over.add_child(people.ring)
		app.world_view.add_child(over)
	if path.is_empty():
		if people.ring.actor == actor:
			people.ring.clear()
	else:
		people.ring.follow(actor, path)


static func ground(app, at: Vector3) -> float:
	if app.stage != null and app.stage.active:
		var tread: float = app.stage.interior_view.floor_under(at)
		if not is_nan(tread):
			return tread
	var probed: float = app.world_view.ground_at(at)
	return probed if not is_nan(probed) else Grid.lift_at(at.x, at.z)


## As paredes, cercas e postes em volta, como caixas: a peça de telhado fica de fora (o motor já diz a altura de quem rola por ela).
static func solids(app, at: Vector3, reach: float) -> Array:
	return Indoors.solids_of(app, at, reach).filter(func(s: Array) -> bool: return s[1] == Indoors.Room.SQUARE).map(func(s: Array) -> AABB: return s[0])


## O corpo do jogador vai com o trajeto do motor: a câmera o segue sem girar com ele.
static func _carry(app, id: int, cells: Vector2, until_ms: float) -> void:
	var hud = app.player_hud
	if hud == null or id != hud.npc_id or hud.body == null:
		return
	hud.body.stop()
	hud.body.pos = cells
	hud.fine = cells
	hud.led_until_ms = until_ms


## As peças da casa aberta, no andar que se vê.
static func _pieces(app) -> Array:
	if app.stage == null or not app.stage.active or not is_instance_valid(app.stage.interior_view.furniture):
		return []
	return app.stage.interior_view.furniture.get_children().filter(func(n: Node) -> bool: return n is Node3D and n.visible)


static func _thump(app, at: Vector3, force: float) -> void:
	if app.settings != null and not app.settings.shake:
		return
	var near := 1.0 - clampf(app.rig.camera.global_position.distance_to(at) / Grid.units(18.0), 0.0, 1.0)
	if near > 0.0:
		app.rig.shake_enabled = true
		app.rig.add_shake(force * near * 0.35)
