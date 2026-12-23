extends RefCounted
## #692: liga os poderes ao jogo. O bloco `Presentation` do cenário (`GET /extraordinary/presentation`) cria a camada de efeitos, o som e o
## diretor; sem o bloco (404, servidor antigo) nada nasce: nenhum nó, nenhum quadro. O painel do jogador vem com o corpo que porta poder.

const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const PowerDirector := preload("res://Scenes/power/power_director.gd")
const PowerSound := preload("res://Scenes/power/power_sound.gd")
const PowerPlay := preload("res://Scenes/power/power_play.gd")
const Room := preload("res://Scenes/power/power_room.gd")
const FxKit := preload("res://Scenes/power/fx_kit.gd")
const Grid := preload("res://Scenes/grid.gd")
const Prewarm := preload("res://Scenes/render/prewarm.gd")
const Registry := preload("res://Store/entity_registry.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")

const DEV_CATALOG := "res://tests/fixtures/power_presentation.json" ## só para os passos `fx:` de desenvolvimento
const AIM_M := 14.0 ## sem ninguém sob a mira, o poder vai para a célula a esta distância à frente


## Pede o bloco e liga o que ele descreve. Nunca trava a entrada: sem resposta o mundo segue sem poderes à vista.
static func load_into(app, mine: int) -> void:
	var response: Dictionary = await app.api.power_presentation()
	if mine != app._starts:
		return
	var catalog = Presentation.parse(response.body if response.ok else null)
	for line in catalog.errors:
		push_warning("Presentation: " + line)
	attach(app, catalog)


static func attach(app, catalog) -> void:
	detach(app)
	app.player_hud.powers_changed = func(has: bool) -> void: _player_panel(app, has)
	if catalog.is_empty(): # nada nasce até alguém sair do chão por poder
		app.world_view.npcs.powers_wanted = func() -> void: _build(app, catalog)
		return
	_build(app, catalog)
	if not FrameCost.unbounded_slices:
		_warm(app)


static func _build(app, catalog) -> void:
	var layer := PowerLayer.new()
	layer.catalog = catalog
	layer.ground_at = app.world_view.ground_at
	layer.eye = func() -> Vector3: return app.rig.camera.global_position
	layer.clock_ms = func() -> float: return app.world_view.npcs.clock.tick * 3600000.0
	layer.shake_cb = func(amount: float) -> void:
		app.rig.shake_enabled = app.settings == null or app.settings.shake
		app.rig.add_shake(amount)
	layer.fov_cb = func(degrees: float) -> void: app.rig.fx_fov = degrees
	layer.calm_of = func() -> bool: return app.settings != null and app.settings.reduce_flash
	layer.daylight = func() -> float: return app.day_cycle.daylight()
	app.world_view.add_child(layer)
	if not catalog.is_empty():
		var sound := PowerSound.new()
		sound.name = "PowerSound"
		sound.setup(layer)
		layer.add_child(sound)
	var director := PowerDirector.new(layer)
	director.node_of = func(id: int) -> Variant: return app.world_view.npc_nodes.get(id)
	director.thread_of = func(id: int, path: Array, wish: Variant) -> Dictionary: return Room.thread(app.world_view.building_nodes, id, path, wish)
	director.solids_of = func(at: Vector3, reach: float) -> Array: return Room.around(at, reach, app.world_view.building_nodes, app.world_view.npcs.room)
	app.world_view.npcs.powers = director
	app.power_layer = layer
	for id in app.world_view.npc_nodes: # quem já estava na cena
		app.world_view.npcs.apply_observable(id)


static func detach(app) -> void:
	if app.world_view.npcs != null:
		app.world_view.npcs.powers_wanted = Callable()
	if app.world_view.npcs != null and app.world_view.npcs.powers != null:
		app.world_view.npcs.powers.clear()
		app.world_view.npcs.powers = null
	if app.power_layer != null and is_instance_valid(app.power_layer):
		app.power_layer.clear()
		app.power_layer.queue_free()
	app.power_layer = null
	app.rig.fx_fov = 0.0


static func _warm(app) -> void:
	var holder := Node3D.new()
	holder.name = "PowerPrewarm"
	holder.position = Vector3(0, -0.5, -4)
	app.rig.camera.add_child(holder)
	Prewarm._drive(holder, FxKit.prewarm_steps(holder))


static func _player_panel(app, has: bool) -> void:
	var hud = app.player_hud
	if hud.power_play != null and is_instance_valid(hud.power_play):
		if has:
			hud.power_play._dirty = true
			return
		hud.power_play.queue_free()
		app.player_frame.power_panel = null
	hud.power_play = null
	if not has:
		return
	var play := PowerPlay.new()
	play.catalog = func() -> Variant: return app.power_layer.catalog if app.power_layer != null else null
	play.live = func() -> Dictionary: return app.store.npcs.get(hud.npc_id, {}).get("power", {}) if app.store != null else {}
	play.aim = func(power: Dictionary) -> Dictionary: return aim_of(app, power)
	play.setup(hud, app.player_frame)
	hud.power_play = play
	hud.add_child(play)


## O que o poder mira agora: a pessoa ou o chão sob a mira, sempre dentro do alcance que o motor diz (`power.range_m`).
static func aim_of(app, power: Dictionary = {}) -> Dictionary:
	var hud = app.player_hud
	var body = app.world_view.npc_nodes.get(hud.npc_id)
	if body == null:
		return {}
	var at: Vector2 = app.get_viewport().get_visible_rect().size / 2.0 if Input.mouse_mode == Input.MOUSE_MODE_CAPTURED else app.get_viewport().get_mouse_position()
	var hit: Dictionary = app.selection.hit_at(at)
	var look: Vector2 = hud.heading.call()
	if not hit.is_empty() and String(hit.kind) == Registry.PERSON and int(hit.id) != hud.npc_id:
		var other = app.world_view.npc_nodes.get(int(hit.id))
		return aim_at(body.position, look, power, int(hit.id), other.position if other != null else null)
	var ground: Dictionary = {} if app.stage != null and app.stage.active else app.selection.raycast(at)
	return aim_at(body.position, look, power, -1, ground.get("position"))


## `point`: onde está a pessoa `npc` (ou o ponto do chão, sem ela) sob a mira; nulo = nada ali. O motor diz em que o poder mira (`aim`: npc,
## cell, any ou nada), até onde (`range_m`) e se sai sem alvo (`needs_target`). Longe demais, o que se lança vai na mesma direção até onde
## alcança e o que pode sair sem alvo (a explosão) sai em volta de quem usa. Motor que não diz ("?"): a pessoa ou a célula a AIM_M à frente.
static func aim_at(body: Vector3, look: Vector2, power: Dictionary, npc: int, point: Variant) -> Dictionary:
	var aims: String = power.get("aim", "?")
	if aims == "":
		return {}
	var said: float = power.get("range_m", 0.0)
	var reach := Grid.units(said) if said > 0.0 else INF
	var near: bool = point != null and _flat(body, point) <= reach
	if npc >= 0 and aims != "cell" and (near or reach == INF):
		return {"npc": npc}
	if aims == "npc":
		return {}
	if near:
		return {"cell": cell_toward(body, point, reach)}
	if not power.get("needs_target", true):
		return {}
	var way: Vector3 = (point - body) * Vector3(1, 0, 1) if point != null else Vector3.ZERO
	if way.length() < 0.01:
		way = Vector3(look.x, 0, look.y)
	return {"cell": cell_toward(body, body + way.normalized() * minf(reach, Grid.units(AIM_M) if reach == INF else reach), reach)}


static func _flat(a: Vector3, b: Vector3) -> float:
	return Vector2(a.x - b.x, a.z - b.z).length()


## A célula de `to`, recuada até o centro dela (é ele que o motor mede) caber em `reach`.
static func cell_toward(from: Vector3, to: Vector3, reach: float) -> Vector2i:
	var steps := maxi(1, ceili(_flat(from, to) * 4.0))
	for i in range(steps, 0, -1):
		var cell := Grid.to_cell(from.lerp(to, float(i) / steps))
		if _flat(from, Grid.to_world(cell)) <= reach:
			return cell
	return Grid.to_cell(from)


## Passo de desenvolvimento `fx:<id>[,s]`: toca o efeito do catálogo (ou veste a forma daquele id) no corpo conduzido, ou na pessoa mais
## perto do alvo da câmera. Sem o bloco no servidor usa o de exemplo. Devolve o que tocou (o passo imprime).
static func dev_play(app, id: String) -> String:
	if app.power_layer == null:
		attach(app, Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(DEV_CATALOG))))
	var catalog = app.power_layer.catalog
	if not catalog.effects.has(id) and not catalog.forms.has(id):
		return "'%s' não existe; há: %s" % [id, ", ".join(catalog.effects.keys() + catalog.forms.keys())]
	var actor: Node3D = nearest(app, app.player_hud.npc_id if app.player_hud.is_active else -1)
	if actor == null:
		app.power_layer.play(id, {"from": app.rig.target})
		return "%s no alvo da câmera" % id
	var ahead := actor.position + Vector3(sin(actor.rotation.y), 0, cos(actor.rotation.y)) * Grid.units(9.0)
	if catalog.forms.has(id):
		var kinds: Array = catalog.effects.values().filter(func(e: Dictionary) -> bool: return e.kind == "transform")
		app.world_view.npcs.powers.observe(-2, actor, {"manifested": true, "form": id, "charge": 0.0, "energy": 1.0, "energy_max": 1.0, "air": {},
			"casts": [{"effect": kinds[0].id, "start": Time.get_ticks_msec(), "duration": 0.0, "target": -1, "has_cell": false, "cell": Vector2i.ZERO}] if not kinds.is_empty() else []}, 0.0)
	else:
		app.power_layer.play(id, {"actor": actor, "to": ahead + Vector3(0, 0.6, 0)})
	return "%s em %s" % [id, actor.name]


static func nearest(app, own: int) -> Node3D:
	if own >= 0 and app.world_view.npc_nodes.get(own) != null:
		return app.world_view.npc_nodes[own]
	var best: Node3D = null
	for node in app.world_view.npc_nodes.values():
		if node.visible and (best == null or node.position.distance_squared_to(app.rig.target) < best.position.distance_squared_to(app.rig.target)):
			best = node
	return best


## Passo `fxstress:<n>`: mantém n efeitos vivos em volta do alvo da câmera (em laço) até `fxstress:0`.
static func dev_stress(app, count: int) -> String:
	if app.power_layer == null:
		attach(app, Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(DEV_CATALOG))))
	app.power_layer.clear()
	var ids: Array = app.power_layer.catalog.effects.keys().filter(func(id: String) -> bool: return not app.power_layer.catalog.effects[id].kind in ["eyes", "sky"])
	for i in count:
		var at: Vector3 = app.rig.target + Vector3.FORWARD.rotated(Vector3.UP, i * 2.39996) * sqrt(i + 1.0) * 1.1
		at.y = app.power_layer.height_under(at) + 0.6
		app.power_layer.play(ids[i % ids.size()], {"from": at, "to": at + Vector3(3, 0, 1), "loop": true})
	return "%d efeitos vivos, %d desenhos (orçamento %d), %d nós criados" % [app.power_layer.active(), app.power_layer.draws(), PowerLayer.MAX_DRAWS, app.power_layer.nodes_made()]
