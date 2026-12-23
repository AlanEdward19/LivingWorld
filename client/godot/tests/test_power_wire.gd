extends "res://tests/test_base.gd"
## #692: o app inteiro com e sem o bloco `Presentation`: sem ele nada nasce; com ele, o `power` do delta toca no boneco certo, os passos de
## desenvolvimento tocam qualquer efeito e a opção de reduzir clarões vale na hora.

const PowerWire := preload("res://Scenes/power/power_wire.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const App := preload("res://Scenes/app.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const Grid := preload("res://Scenes/grid.gd")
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


## Revisão do #698, item 5: a mira nunca passa do alcance do poder, e o que explode em volta de quem usa sai sem alvo.
func test_the_aim_stays_within_the_reach_the_engine_said() -> void:
	var body := Vector3(10.5, 0, 10.5)
	var ahead := Vector2(1, 0)
	var reach := func(aim: Dictionary) -> float: return Vector2(aim.cell.x + 0.5 - body.x, aim.cell.y + 0.5 - body.z).length() * Grid.cell_meters
	var shot := {"aim": "any", "range_m": 6.0, "needs_target": true}
	for look in [Vector2(1, 0), Vector2(0.7071, 0.7071), Vector2(-0.6, 0.8)]:
		var aim: Dictionary = PowerWire.aim_at(body, look, shot, -1, null)
		check(reach.call(aim) <= 6.0 and reach.call(aim) > 3.5, "sem nada sob a mira vai até onde alcança (%.1f m)" % reach.call(aim))
		aim = PowerWire.aim_at(body, look, shot, -1, body + Vector3(look.x, 0, look.y) * 40.0)
		check(reach.call(aim) <= 6.0 and reach.call(aim) > 3.5, "um ponto longe também (%.1f m)" % reach.call(aim))
	eq(PowerWire.aim_at(body, ahead, shot, -1, Vector3(12.2, 0, 11.4)), {"cell": Vector2i(12, 11)}, "o chão sob a mira, quando alcança")
	eq(PowerWire.aim_at(body, ahead, shot, 7, Vector3(13, 0, 10.5)), {"npc": 7}, "a pessoa ao alcance")
	check(PowerWire.aim_at(body, ahead, shot, 7, Vector3(30, 0, 10.5)).has("cell"), "a pessoa longe demais não vira alvo recusado")
	var blast := {"aim": "any", "range_m": 6.0, "needs_target": false}
	eq(PowerWire.aim_at(body, ahead, blast, -1, null), {}, "explosão sem nada sob a mira: em volta de si")
	eq(PowerWire.aim_at(body, ahead, blast, 7, Vector3(30, 0, 10.5)), {}, "nem com a pessoa longe demais")
	eq(PowerWire.aim_at(body, ahead, blast, 7, Vector3(12, 0, 10.5)), {"npc": 7}, "mas acerta quem está perto")
	eq(PowerWire.aim_at(body, ahead, {"aim": "cell", "range_m": 15.0, "needs_target": true}, 7, Vector3(13, 0, 10.5)), {"cell": Vector2i(13, 10)}, "o salto vai para o chão onde a pessoa está")
	eq(PowerWire.aim_at(body, ahead, {"aim": "npc", "range_m": 2.0, "needs_target": true}, -1, Vector3(11, 0, 10.5)), {}, "o agarrão só mira gente: o motor diz o que falta")
	eq(PowerWire.aim_at(body, ahead, {"aim": ""}, 7, Vector3(11, 0, 10.5)), {}, "o poder que não mira sai sem alvo")
	eq(PowerWire.aim_at(body, ahead, {}, 7, null), {"npc": 7}, "motor que não diz a mira: como antes")


func test_without_the_block_nothing_is_born() -> void:
	var app := await _app(null)
	eq(app.power_layer, null, "nenhuma camada")
	eq(app.world_view.npcs.powers, null, "nenhum diretor")
	eq(app.player_hud.power_play, null, "nenhum painel")
	app.player_hud.set_powers([])
	eq(app.player_hud.power_play, null, "quem não porta poder segue sem painel")
	var id := 7
	var node := NpcActor.new()
	app.world_view.add_child(node)
	node.setup(id, Vector2i(1, 1), 5, app.labels)
	app.world_view.npc_nodes[id] = node
	var npc := {"id": id, "obs": {}, "cell": Vector2i(1, 1), "action": 5, "city": "", "look": {}, "target": {}}
	app.store.npcs[id] = npc
	for air in [null, {"kind": "flight", "height": 6.0}]:
		var power := {"manifested": true, "charge": 0, "energy": 5, "energyMax": 10, "casts": []}
		if air != null:
			power.air = air
		app.store._observe(npc, {"id": id, "power": power}, npc.duplicate(true))
		app.world_view.npcs.apply_observable(id)
		eq(app.power_layer != null, air != null, "o desenho do voo só nasce quando alguém sai do chão")
	check(node.power != null, "e o corpo dele sobe (D8)")
	PowerWire.detach(app)
	eq(app.power_layer, null, "sai com o mundo")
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
