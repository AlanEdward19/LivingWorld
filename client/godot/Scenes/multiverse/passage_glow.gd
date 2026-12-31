extends RefCounted
## #1167: a luz de quem abre uma passagem: a aura no corpo, que cresce com `force`, e o portal à frente quando ela se abre. A mesma para quem joga e
## para qualquer outro (o motor diz quem e em que etapa). Os efeitos respeitam as Opções na própria camada deles.

const PortalDoor := preload("res://Scenes/multiverse/portal_door.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const Room := preload("res://Scenes/power/power_room.gd")
const ClockState := preload("res://Scenes/clock_state.gd")
const Grid := preload("res://Scenes/grid.gd")
const AURA := {"id": "concentracao", "kind": "aura", "colors": ["#ffd27a", "#5b7fff", "#fff3d6"], "scale": 1.0, "intensity": 1.0, "noise": 0.4, "light": 1.2,
	"sound": {"wave": "sine", "baseHz": 110, "sweep": 0.2, "noise": 0.2, "gain": 0.3}}
const AHEAD_M := 2.2 ## onde a passagem se abre, com o caminho livre
const LEAST_M := 1.0 ## mais perto que isto da parede, abre-se para outro lado
const RING := preload("res://Scenes/power/kinds/portal.gd").RING ## a meia largura do anel aceso, em células, na escala 1
const TIGHT := 0.55 ## num corredor em que ele não cabe, abre-se uma passagem deste tamanho
const GAP_M := 0.15 ## a folga até a parede
const PROBE_M := 0.15
const STEP_M := 0.8 ## mais alto ou mais fundo que isto em relação aos pés, ninguém entraria andando: conta como parede
const SHARE := {"prepare": 0.45, "open": 1.0} ## a força da cena no fim de cada etapa

var app
var _actor = null
var door := true ## a passagem se desenha aqui, enquanto se abre; falso = é um portal do mundo, que o motor põe no lugar (`portals_open.gd`)
var size := 1.0 ## quanto da passagem inteira coube no último `spot`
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
	if door and step == "open" and _portal == 0:
		var at := spot(actor)
		var look := PortalDoor.LOOK.duplicate()
		look.scale *= size
		_portal = layer.play_data(Presentation.parse({"effects": [look]}).effects[look.id], {"actor": actor, "to": at, "loop": true})


## Onde ela está agora (INF = ainda não se abriu).
func place() -> Vector3:
	var live = app.power_layer.find(_portal) if _portal != 0 and app.power_layer != null else null
	return live.to if live != null else Vector3.INF


## Onde a passagem se abre: à frente do corpo até onde a parede deixa; sem espaço ali, para o lado com mais. Olha a vizinhança uma vez só.
func spot(actor) -> Vector3:
	var from := Vector2(actor.position.x, actor.position.z) / Grid.CELL
	var roof: Callable = app.world_view.npcs.powers.roof_at if actor.power != null and actor.power.climb != null and actor.power.climb.treading() else Callable()
	var walls: Array = [] if roof.is_valid() else app.player_neighborhood(from)[0].map(func(entry): return (entry[0] as Rect2).grow(Grid.units(GAP_M)))
	var ground = app.player_hud.body.ground if actor == app.player_actor() else null
	var height := func(at: Vector2) -> float: # o andar da casa é plano, no patamar do lote dela (#308)
		if app.stage != null and app.stage.active:
			return Room.at_of(actor).y
		var tread: float = roof.call(Vector3(at.x, 0, at.y) * Grid.CELL) if roof.is_valid() else NAN # #953: de pé no telhado
		if not is_nan(tread):
			return tread
		var y: float = app.world_view.ground_at(Vector3(at.x, 0, at.y) * Grid.CELL)
		return Grid.lift_at(at.x * Grid.CELL, at.y * Grid.CELL) if is_nan(y) else y
	var heading := Vector2(sin(actor.rotation.y), cos(actor.rotation.y))
	var way := heading
	var far := -1.0
	for fits in [1.0, TIGHT]:
		size = fits
		for turn in [0, 1, -1, 2, -2, 3, -3, 4]:
			var side: Vector2 = heading.rotated(turn * PI / 4.0)
			var free := _free(from, side, walls, ground, height, fits * RING * PortalDoor.LOOK.scale)
			if free > far + 0.05:
				far = free
				way = side
			if far >= Grid.units(LEAST_M) and (turn == 0 or far >= Grid.units(AHEAD_M) - 0.05):
				break
		if far >= Grid.units(LEAST_M):
			break
	var at := from + way * far
	return Vector3(at.x * Grid.CELL, height.call(at), at.y * Grid.CELL)


## A que distância (em células) de `from`, no rumo `way`, cabe a passagem mais longe: o caminho até ela livre das paredes desenhadas do chão que o motor não
## deixa pisar e do barranco, e o anel dela, de meia largura `half` (em células), sem encostar em parede. 0 = não cabe.
static func _free(from: Vector2, way: Vector2, walls: Array, ground, height: Callable, half: float) -> float:
	var most := Grid.units(AHEAD_M)
	var went := 0.0
	var fits := 0.0
	var foot: float = height.call(from)
	while went < most - 0.001:
		var next := minf(went + Grid.units(PROBE_M), most)
		var at := from + way * next
		if _in_wall(at, walls) and not _in_wall(from + way * went, walls): # quem já está rente à parede se afasta dela
			break
		if ground != null and ground.is_valid() and not ground.can_step(Vector2i((from + way * went).floor()), Vector2i(at.floor())):
			break
		if absf(height.call(at) - foot) > Grid.units(STEP_M):
			break
		went = next
		if not [-1.0, -0.67, -0.33, 0.0, 0.33, 0.67, 1.0].any(func(part): return _in_wall(at + way.orthogonal() * half * part, walls)):
			fits = went
	return fits


static func _in_wall(at: Vector2, walls: Array) -> bool:
	return walls.any(func(wall): return wall.has_point(at))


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
