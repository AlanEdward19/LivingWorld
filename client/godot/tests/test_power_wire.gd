extends "res://tests/test_base.gd"
## #692: o app inteiro com e sem o bloco `Presentation`: sem ele nada nasce; com ele, o `power` do delta toca no boneco certo, os passos de
## desenvolvimento tocam qualquer efeito e a opção de reduzir clarões vale na hora.

const PowerWire := preload("res://Scenes/power/power_wire.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const App := preload("res://Scenes/app.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const SAMPLE := "res://tests/fixtures/power_presentation.json"


func _app(presentation: Variant) -> Node:
	var transport = load("res://tests/test_player.gd").new()._app_transport()
	if presentation != null:
		transport.on("GET /extraordinary/presentation", {"status": 200, "body": presentation})
	var app := App.new()
	app.player_id = "p-1"
	tree.root.add_child(app)
	await app.start(transport, false)
	return app


func test_without_the_block_nothing_is_born() -> void:
	var app := await _app(null)
	eq(app.power_layer, null, "nenhuma camada")
	eq(app.world_view.npcs.powers, null, "nenhum diretor")
	eq(app.player_hud.power_play, null, "nenhum painel")
	app.player_hud.set_powers([])
	eq(app.player_hud.power_play, null, "quem não porta poder segue sem painel")
	app.free()


func test_with_the_block_the_projection_reaches_the_body_and_the_options_apply() -> void:
	var app := await _app(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE)))
	check(app.power_layer != null, "a camada nasce do dado")
	check(app.power_layer.is_inside_tree() and not app.power_layer.is_processing(), "e parada enquanto ninguém usa")
	var id := 7
	var node := NpcActor.new()
	app.world_view.add_child(node)
	node.setup(id, Vector2i(1, 1), 5, app.labels)
	app.world_view.npc_nodes[id] = node
	var npc := {"id": id, "obs": {}, "cell": Vector2i(1, 1), "action": 5, "city": "", "look": {}, "target": {}}
	app.store.npcs[id] = npc
	var before: bool = app.store._observe(npc, {"id": id, "power": {"manifested": true, "charge": 0, "energy": 5, "energyMax": 10, "casts": [
		{"effectId": "egide", "startMs": 0, "durationMs": 0}]}}, npc.duplicate(true))
	check(before, "o poder novo conta como mudança visível")
	app.world_view.npcs.apply_observable(id)
	eq(app.power_layer.active(), 1, "o efeito toca")
	check(app.world_view.npc_nodes[id].power != null, "no corpo de quem usou")
	var after: bool = app.store._observe(npc, {"id": id}, npc.duplicate(true))
	check(after and not npc.has("power"), "sem `power` no delta, a pessoa não tem mais poder à vista")
	app.settings = GameSettings.new()
	app.settings.reduce_flash = true
	check("há:" not in PowerWire.dev_play(app, "estouro-solar"), "o passo fx: toca pelo id")
	check(app.power_layer.calm, "a opção vale no efeito seguinte")
	check("não existe" in PowerWire.dev_play(app, "nada-disso"), "id errado diz o que há")
	PowerWire.dev_play(app, "solar")
	var text: String = PowerWire.dev_stress(app, 50)
	check(text.begins_with("50 efeitos"), text)
	PowerWire.detach(app)
	eq(app.world_view.npcs.powers, null, "desliga inteiro")
	app.free()
