extends Node
## #1371: num mundo em que há lugar que nem todos acham (`veil` em `GET /world/info`), a cena é a de quem o jogador conduz. Ao entrar num corpo, trocar
## ou sair, o mapa, a cidade e a casa em foco são assinados de novo dizendo com que corpo se olha: o servidor tira o que ele não pode ver, aqui nada se esconde.

const ArcaneWire := preload("res://Scenes/power/arcane_wire.gd")
const Pictures := preload("res://Scenes/pictures/picture_wire.gd")
const RETRY_S := 5.0
const AGAIN_S := 30.0 ## quem é de fora pode passar a saber: pergunta de novo

var app
var _looks := -2 ## o corpo com que a aparência dos lugares foi pedida (-2 = nenhum ainda)
var _next := 0.0
var _known := 0 ## o que já foi mostrado: a mesma resposta não refaz a linha


## Liga (ou desliga) a vigia deste mundo.
static func watch(p_app: Node, on: bool) -> void:
	var old := p_app.get_node_or_null("VeilSync")
	if old != null:
		p_app.remove_child(old)
		old.queue_free()
	for stream in [p_app.stream, p_app.interior_stream]:
		if stream != null:
			stream.viewer = -1
	if not on:
		return
	var sync = load("res://Scenes/veil_sync.gd").new()
	sync.name = "VeilSync"
	sync.app = p_app
	p_app.add_child(sync)
	Pictures.start(p_app, sync)


## A aparência dos lugares (a casca dos prédios e o trem), como este corpo a pode receber.
func _look(body: int, delta: float) -> void:
	_next -= delta
	if app.get("api") == null or body == _looks and _next > 0.0:
		return
	_looks = body
	_next = INF if body < 0 else AGAIN_S # quem só assiste vê tudo, e isso não muda
	var mine: int = app._starts
	var response: Dictionary = await app.api.power_presentation(body)
	if not is_instance_valid(app) or mine != app._starts or body != _looks:
		return
	if not response.ok:
		_next = RETRY_S # a rede falhou: sem isto, quem só assiste ficava sem castelo e sem trem
	elif hash(response.body) != _known:
		_known = hash(response.body)
		ArcaneWire.learn(app, response.body)


func _process(delta: float) -> void:
	var body: int = int(app.player_hud.npc_id) if app.player_hud != null and app.player_hud.is_active else -1
	_look(body, delta)
	for stream in [app.stream, app.interior_stream]:
		if stream == null or stream.viewer == body:
			continue
		stream.viewer = body
		if stream.scope_kind in ["World", "City", "Interior"] and stream.state != "idle":
			stream.subscribe(stream.scope_kind, stream.ref_id)
