extends Node
## #1371: num mundo em que há lugar que nem todos acham (`veil` em `GET /world/info`), a cena é a de quem o jogador conduz. Ao entrar num corpo, trocar
## ou sair, o mapa, a cidade e a casa em foco são assinados de novo dizendo com que corpo se olha: o servidor tira o que ele não pode ver, aqui nada se esconde.

var app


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


func _process(_delta: float) -> void:
	var body: int = int(app.player_hud.npc_id) if app.player_hud != null and app.player_hud.is_active else -1
	for stream in [app.stream, app.interior_stream]:
		if stream == null or stream.viewer == body:
			continue
		stream.viewer = body
		if stream.scope_kind in ["World", "City", "Interior"] and stream.state != "idle":
			stream.subscribe(stream.scope_kind, stream.ref_id)
