extends RefCounted
## #1167: a luz de quem abre uma passagem: a aura no corpo, que cresce com `force`, e o portal à frente quando ela se abre. A mesma para quem joga e
## para qualquer outro (o motor diz quem e em que etapa). Os efeitos respeitam as Opções na própria camada deles.

const PortalDoor := preload("res://Scenes/multiverse/portal_door.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const Grid := preload("res://Scenes/grid.gd")
const AURA := {"id": "concentracao", "kind": "aura", "colors": ["#ffd27a", "#5b7fff", "#fff3d6"], "scale": 1.0, "intensity": 1.0, "noise": 0.4, "light": 1.2,
	"sound": {"wave": "sine", "baseHz": 110, "sweep": 0.2, "noise": 0.2, "gain": 0.3}}
const AHEAD_M := 2.2
const SHARE := {"prepare": 0.45, "open": 1.0} ## a força da cena no fim de cada etapa

var app
var _actor = null
var _aura := 0
var _portal := 0


func _init(p_app) -> void:
	app = p_app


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
		var ahead := Vector3(sin(actor.rotation.y), 0, cos(actor.rotation.y)) * Grid.units(AHEAD_M) * Grid.CELL
		_portal = layer.play_data(Presentation.parse({"effects": [PortalDoor.LOOK]}).effects[PortalDoor.LOOK.id], {"actor": actor, "to": actor.position + ahead, "loop": true})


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
