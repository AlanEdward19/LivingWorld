extends Node
## #695: a passagem aberta na rua, à frente do corpo: atravessa-se andando. Só existe enquanto está aberta. O desenho é o portal que o jogo já
## tem (#692); quem cobra, rola e leva é o motor, no passo para dentro.

signal entered()
signal faded() ## fechou sem ninguém passar

const Grid := preload("res://Scenes/grid.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerSound := preload("res://Scenes/power/power_sound.gd")
const LOOK := {"id": "passagem", "kind": "portal", "colors": ["#ffd27a", "#5b7fff", "#fff3d6"], "scale": 1.1, "intensity": 1.0, "noise": 0.5, "light": 1.3,
	"sound": {"wave": "triangle", "baseHz": 98, "sweep": 0.4, "noise": 0.3, "gain": 0.5}}
const AHEAD_M := 4.0
const NEAR_M := 2.0 ## mais perto que isto o corpo já nasceria dentro dela
const ENTER_M := 0.8
const LEAVE_M := 18.0
const OPEN_S := 0.6 ## enquanto se abre ainda não leva ninguém

var app
var at := Vector2.INF ## onde está (células, posição fina)
var effect := 0
var _age := 0.0


## Abre no melhor lugar à volta do corpo. Falso se não há onde (corpo entre paredes).
func open(p_app) -> bool:
	app = p_app
	var hud = app.player_hud
	var actor = app.player_actor()
	var from := body_at()
	if actor == null or from == Vector2.INF:
		return false
	at = spot(from, Vector2(sin(actor.rotation.y), cos(actor.rotation.y)), hud.body)
	if at == Vector2.INF:
		return false
	if layer_of(app) == null:
		return false
	var height: float = app.world_view.ground_at(Vector3(at.x, 0, at.y) * Grid.CELL)
	effect = app.power_layer.play_data(Presentation.parse({"effects": [LOOK]}).effects[LOOK.id],
		{"actor": actor, "to": Vector3(at.x * Grid.CELL, height if not is_nan(height) else actor.position.y, at.y * Grid.CELL), "loop": true})
	return effect != 0


## A camada dos efeitos, com o som dela; nula = este mundo ainda não a tem pronta.
static func layer_of(p_app) -> Node3D:
	if p_app.power_layer == null and p_app.world_view.npcs != null and p_app.world_view.npcs.powers_wanted.is_valid():
		p_app.world_view.npcs.powers_wanted.call() # cenário sem efeitos próprios: a camada nasce agora
	if p_app.power_layer != null and p_app.power_layer.get_node_or_null("PowerSound") == null:
		var sound := PowerSound.new()
		sound.name = "PowerSound"
		sound.setup(p_app.power_layer)
		p_app.power_layer.add_child(sound)
	return p_app.power_layer


## Onde está o corpo: a posição fina, que só existe depois do primeiro passo; antes dele, a do boneco. INF = ninguém conduz ninguém.
func body_at() -> Vector2:
	if not app.player_hud.is_active:
		return Vector2.INF
	if app.player_hud.fine != Vector2.INF:
		return app.player_hud.fine
	var actor = app.player_actor()
	return Vector2(actor.position.x, actor.position.z) / Grid.CELL if actor != null else Vector2.INF


## O ponto alcançável a pé mais à frente: à frente do corpo se der, senão virando aos poucos para os lados.
static func spot(from: Vector2, heading: Vector2, body) -> Vector2:
	var far := Grid.units(AHEAD_M)
	if body.ground == null or not body.ground.is_valid():
		return from + heading * far
	var best := Vector2.INF
	for turn in [0, 1, -1, 2, -2, 3, -3, 4]:
		var there: Vector2 = body.walk_through(from, heading.rotated(turn * PI / 4.0), far)
		if best == Vector2.INF or there.distance_to(from) > best.distance_to(from) + 0.3:
			best = there
	return best if best.distance_to(from) >= Grid.units(NEAR_M) else Vector2.INF


func _process(delta: float) -> void:
	_age += delta
	var fine := body_at()
	if fine == Vector2.INF or fine.distance_to(at) > Grid.units(LEAVE_M):
		shut()
		faded.emit()
	elif _age >= OPEN_S and fine.distance_to(at) <= Grid.units(ENTER_M):
		set_process(false)
		entered.emit()


func shut() -> void:
	set_process(false)
	if app.power_layer != null and is_instance_valid(app.power_layer):
		app.power_layer.stop(effect)
	queue_free()
