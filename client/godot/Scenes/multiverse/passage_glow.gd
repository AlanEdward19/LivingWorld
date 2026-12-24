extends RefCounted
## #1167: a luz de quem abre uma passagem: a aura no corpo, que cresce com `force`, e o portal à frente quando ela se abre. A mesma para quem joga e
## para qualquer outro (o motor diz quem e em que etapa). Os efeitos respeitam as Opções na própria camada deles.

const PortalDoor := preload("res://Scenes/multiverse/portal_door.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const ClockState := preload("res://Scenes/clock_state.gd")
const Grid := preload("res://Scenes/grid.gd")
const AURA := {"id": "concentracao", "kind": "aura", "colors": ["#ffd27a", "#5b7fff", "#fff3d6"], "scale": 1.0, "intensity": 1.0, "noise": 0.4, "light": 1.2,
	"sound": {"wave": "sine", "baseHz": 110, "sweep": 0.2, "noise": 0.2, "gain": 0.3}}
const AHEAD_M := 2.2 ## onde a passagem se abre, com o caminho livre
const LEAST_M := 1.0 ## mais perto que isto da parede, abre-se para outro lado
const HALF_M := 0.45 ## a metade da largura que tem de caber
const GAP_M := 0.15 ## a folga até a parede
const PROBE_M := 0.15
const SHARE := {"prepare": 0.45, "open": 1.0} ## a força da cena no fim de cada etapa

var app
var _actor = null
var _aura := 0
var _portal := 0


func _init(p_app) -> void:
	app = p_app


## Quantos ms o mundo anda em cada ms daqui; 0 = parado.
static func rate(p_app) -> float:
	if ClockState.stopped(p_app.player_hud.clock_state()) or p_app.clock_paused(p_app.clock_panel.status):
		return 0.0
	return p_app.player_hud.world_rate if p_app.player_hud.world_rate > 0.0 else 1.0


## A força a que se chega nesta altura (`part` 0..1) da etapa.
static func goal(step: String, part: float) -> float:
	return 1.0 - part if step == "arrive" else lerpf(0.0 if step == "prepare" else SHARE.prepare, SHARE.get(step, 1.0), part)


func dress(actor, step: String, force: float) -> void:
	if actor == null or PortalDoor.layer_of(app) == null:
		return
	if _actor != actor:
		undress()
		_actor = actor
	app.world_view.npcs.powers.brace(actor, maxf(force, 0.05))
	var layer = app.power_layer
	if _aura == 0:
		_aura = layer.play_data(Presentation.parse({"effects": [AURA]}).effects[AURA.id], {"actor": actor, "loop": true, "charge": 0.0})
	var live = layer.find(_aura)
	if live != null:
		live.charge = force
	if step == "open" and _portal == 0:
		_portal = layer.play_data(Presentation.parse({"effects": [PortalDoor.LOOK]}).effects[PortalDoor.LOOK.id], {"actor": actor, "to": spot(actor), "loop": true})


## Onde a passagem se abre: à frente do corpo até onde a parede deixa; sem espaço ali, para o lado com mais. Olha a vizinhança uma vez só.
func spot(actor) -> Vector3:
	var from := Vector2(actor.position.x, actor.position.z) / Grid.CELL
	var walls: Array = app.player_neighborhood(from)[0].map(func(entry): return (entry[0] as Rect2).grow(Grid.units(GAP_M)))
	var ground = app.player_hud.body.ground if actor == app.player_actor() else null
	var heading := Vector2(sin(actor.rotation.y), cos(actor.rotation.y))
	var way := heading
	var far := -1.0
	for turn in [0, 1, -1, 2, -2, 3, -3, 4]:
		var side: Vector2 = heading.rotated(turn * PI / 4.0)
		var free := _free(from, side, walls, ground)
		if free > far + 0.05:
			far = free
			way = side
		if far >= Grid.units(LEAST_M) and (turn == 0 or far >= Grid.units(AHEAD_M) - 0.05):
			break
	var at := from + way * far
	var height: float = actor.position.y if app.stage != null and app.stage.active else app.world_view.ground_at(Vector3(at.x, 0, at.y) * Grid.CELL)
	return Vector3(at.x * Grid.CELL, actor.position.y if is_nan(height) else height, at.y * Grid.CELL)


## Quantas células livres há de `from` no rumo `way`, com a largura da passagem, pelas paredes desenhadas e pelo chão que o motor deixa pisar.
static func _free(from: Vector2, way: Vector2, walls: Array, ground) -> float:
	var step := Grid.units(PROBE_M)
	var side := way.orthogonal() * Grid.units(HALF_M)
	var free := 0.0
	while free < Grid.units(AHEAD_M) - 0.001:
		var next := from + way * minf(free + step, Grid.units(AHEAD_M))
		for point in [next, next + side, next - side]:
			if walls.any(func(wall): return wall.has_point(point)):
				return free
		if ground != null and ground.is_valid():
			var here := from + way * free
			if not ground.can_step(Vector2i(here.floor()), Vector2i(next.floor())):
				return free
		free = minf(free + step, Grid.units(AHEAD_M))
	return free


## Apaga o que acendeu; o corpo volta ao de sempre.
func undress() -> void:
	if is_instance_valid(app) and app.power_layer != null and is_instance_valid(app.power_layer):
		for id in [_aura, _portal]:
			if id != 0:
				app.power_layer.stop(id)
	_aura = 0
	_portal = 0
	if is_instance_valid(app) and app.is_inside_tree() and is_instance_valid(_actor) and app.world_view.npcs != null and app.world_view.npcs.powers != null:
		app.world_view.npcs.powers.brace(_actor, 0.0)
	_actor = null
