extends Node
## #1600: pede ao motor o retrato simples das cidades ao abrir o mundo e, de tempo em tempo, só a que mudou (obra, incêndio, queda, prédio novo), dizendo com que corpo se olha
## (#1371: o lugar escondido não vem para quem não o acha).

const EVERY_S := 10.0
const RETRY_S := 3.0

var app
var _next := 0.0
var _looks := -2
var _asking := false


## Liga a camada a este mundo; a do mundo de antes sai.
static func start(p_app: Node) -> void:
	var old := p_app.get_node_or_null("FarSync")
	if old != null:
		p_app.remove_child(old)
		old.queue_free()
	p_app.world_view.far.clear()
	var sync = load("res://Scenes/far_sync.gd").new()
	sync.name = "FarSync"
	sync.app = p_app
	p_app.add_child(sync)


func _process(delta: float) -> void:
	_next -= delta
	var body: int = int(app.player_hud.npc_id) if app.player_hud != null and app.player_hud.is_active else -1
	if _asking or app.api == null or app.world_view == null or _next > 0.0 and body == _looks:
		return
	_ask(body)


func _ask(body: int) -> void:
	_asking = true
	_looks = body
	var mine: int = app._starts
	var response: Dictionary = await app.api.far_cities(app.world_view.far.known(), body)
	if not is_instance_valid(app) or not is_inside_tree() or mine != app._starts:
		return
	_asking = false
	_next = EVERY_S if response.ok else RETRY_S
	if response.ok:
		app.world_view.far.take(response.body)
