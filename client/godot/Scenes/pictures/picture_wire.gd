extends Node
## #1371: liga as fotos que se mexem ao jogo: pergunta ao motor quem aparece nelas para este corpo, monta o estúdio, os murais e as chaves, e abre o jornal quando ele é lido.
## Nasce com a vigia do véu (só nos mundos em que há povo escondido) e some com ela.

const Moving := preload("res://Scenes/pictures/moving_pictures.gd")
const Studio := preload("res://Scenes/pictures/picture_studio.gd")
const Street := preload("res://Scenes/pictures/street_pictures.gd")
const Sheet := preload("res://Scenes/pictures/news_sheet.gd")
const AGAIN_S := 45.0
const RETRY_S := 5.0

var app
var shown: Dictionary = {}
var _body := -2
var _next := 0.0
var _known := 0


static func start(p_app: Node, parent: Node) -> void:
	var wire = load("res://Scenes/pictures/picture_wire.gd").new()
	wire.app = p_app
	wire.name = "Pictures"
	parent.add_child(wire)


func _enter_tree() -> void:
	Moving.forget()
	Moving.refresh = func() -> void: await _ask(_body)
	Moving.studio = Studio.new()
	add_child(Moving.studio)
	if app.player_hud != null and app.player_hud.has_signal("acted") and not app.player_hud.acted.is_connected(_on_acted):
		app.player_hud.acted.connect(_on_acted)


func _exit_tree() -> void:
	Moving.forget()
	Moving.refresh = Callable()
	_street(null)
	if is_instance_valid(app):
		Sheet.close(app)


func _on_acted(verb: String) -> void:
	if verb.get_slice(":", 0) != Sheet.VERB:
		return
	await _ask(_body) # a edição de agora, não a de quando se perguntou
	if is_inside_tree():
		Sheet.open(app, shown)


func _process(delta: float) -> void:
	_next -= delta
	var body: int = int(app.player_hud.npc_id) if app.player_hud != null and app.player_hud.is_active else -1
	if app.get("api") != null and (body != _body or _next <= 0.0):
		_body = body
		_next = AGAIN_S
		_ask(body)


func _ask(body: int) -> void:
	var mine: int = app._starts
	var response: Dictionary = await app.api.power_pictures(body)
	if not is_inside_tree() or not is_instance_valid(app) or app.get("world_view") == null or mine != app._starts or body != _body:
		return
	if not response.ok and response.status != 204: # 204 = nada a mostrar a este corpo
		_next = RETRY_S
		return
	if hash(response.body) == _known:
		return
	_known = hash(response.body)
	shown = Moving.read(response.body, app.store.look_of)
	Moving.learn(shown)
	_street(Street.build(shown, app.world_view.ground_at, func() -> float: return app.world_view.npcs.clock.tick * 3600000.0) if not shown.is_empty() else null)


func _street(next: Node3D) -> void:
	if not is_instance_valid(app) or app.get("world_view") == null:
		return
	var old: Node = app.world_view.get_node_or_null("StreetPictures")
	if old != null:
		app.world_view.remove_child(old)
		old.queue_free()
	if next != null:
		app.world_view.add_child(next)
