extends "res://tests/test_base.gd"
## #692: o app inteiro com e sem o bloco `Presentation`: sem ele nada nasce; com ele, o `power` do delta toca no boneco certo, os passos de
## desenvolvimento tocam qualquer efeito e a opção de reduzir clarões vale na hora.

const PowerWire := preload("res://Scenes/power/power_wire.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const App := preload("res://Scenes/app.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const Grid := preload("res://Scenes/grid.gd")
const Fx := preload("res://tests/fixtures.gd")
const Sites := preload("res://tests/test_work_sites.gd")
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
	check(app.world_view.npcs.powers_on, "o diretor liga o renderizador: quem voa é desenhado no alto")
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
	node.visible = false
	check("nenhum corpo à vista" in PowerWire.dev_play(app, "estouro-solar"), "ninguém à vista: o passo diz que não tocou")
	node.visible = true
	app.rig.camera.global_position = node.global_position + Vector3(0, 2, 6)
	app.rig.camera.look_at(node.global_position)
	var live: int = app.power_layer.active()
	check(PowerWire.dev_play(app, "estouro-solar").begins_with("estouro-solar em"), "o passo fx: toca pelo id")
	eq(app.power_layer.active(), live + 1, "e o efeito está lá")
	check(app.power_layer.calm, "a opção vale no efeito seguinte")
	check("não existe" in PowerWire.dev_play(app, "nada-disso"), "id errado diz o que há")
	PowerWire.dev_play(app, "solar")
	var text: String = PowerWire.dev_stress(app, 50)
	check(text.begins_with("50 efeitos"), text)
	PowerWire.detach(app)
	eq(app.world_view.npcs.powers, null, "desliga inteiro")
	app.free()


## Revisão do #698: o canal cai, o poder acaba (ou começa) nesse meio e o retrato novo traz os mesmos sinais visíveis: o que muda é só `power`.
func test_a_new_picture_of_the_city_starts_and_ends_the_power() -> void:
	var plain := Sites.city()
	var flying := plain.duplicate(true)
	flying.payload.livingState.npcs[0]["power"] = {"manifested": true, "formId": "solar", "charge": 0, "energy": 5, "energyMax": 10, "casts": [],
		"air": {"kind": "flight", "height": 9.0}}
	for first in [plain, flying]: # quem já nasce com poder também o perde
		var app = await Sites.city_app(tree, first.duplicate(true))
		PowerWire.attach(app, Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE))))
		var id := int(app.store.id_of(plain.payload.livingState.npcs[0].id))
		var body = app.world_view.npc_nodes[id]
		var seen: Dictionary = app.store.npcs[id].obs.duplicate(true)
		for picture in [flying, plain, flying, plain]:
			app.stream.snapshot_received.emit(picture.duplicate(true))
			await tree.process_frame
			await tree.process_frame
			eq(app.world_view.npc_nodes[id], body, "o mesmo boneco")
			eq(app.store.npcs[id].obs, seen, "os mesmos sinais visíveis")
			var state: Dictionary = app.world_view.npcs.powers._people.get(id, {"leaving": true, "power": {"air": {}, "form": ""}})
			eq(state.leaving, picture == plain, "com poder no retrato, em cena; sem ele, de saída")
			eq(state.power.form, "" if picture == plain else "solar", "a forma é a do retrato")
			eq((state.power.air as Dictionary).is_empty(), picture == plain, "o voo também")
		PowerWire.detach(app)
		app.free()


## #1368: a pessoa criada (ou que ganhou) um poder que o mundo não tinha usa-o: o efeito dele é lido na hora e toca; o que nem o servidor conhece
## é pedido uma vez só.
func test_a_power_that_came_later_brings_its_looks() -> void:
	for before in [null, {"effects": [{"id": "outro", "kind": "aura", "colors": ["ffffff"]}], "forms": []}]:
		var app := await _app(before)
		var transport = app.api.transport
		var node := NpcActor.new()
		app.world_view.add_child(node)
		node.setup(7, Vector2i(1, 1), 5, app.labels)
		app.world_view.npc_nodes[7] = node
		_person(app, transport, 7, ["p-feixe"])
		var sample: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(SAMPLE))
		var beam: String = sample.effects.filter(func(e): return e.kind == "beam")[0].id
		transport.on("GET /extraordinary/presentation", {"status": 200, "body": sample})
		var asked: int = transport.count_calls("GET /extraordinary/presentation")
		for effect in [beam, beam, "ninguem-conhece", "ninguem-conhece"]:
			var power := {"manifested": true, "charge": 0, "energy": 5, "energyMax": 10, "casts": [{"effectId": effect, "startMs": 0, "durationMs": 0}]}
			app.store._observe(app.store.npcs[7], {"id": 7, "power": power}, app.store.npcs[7].duplicate(true))
			app.world_view.npcs.apply_observable(7)
			for i in 3:
				await tree.process_frame
			if effect == beam:
				check(app.power_layer != null and app.power_layer.catalog.effects.has(beam), "o efeito chegou à tela")
				check(app.power_layer != null and not app.world_view.npcs.powers._people.get(7, {"casts": {}}).casts.is_empty(), "e toca no corpo de quem usou")
		eq(transport.count_calls("GET /extraordinary/presentation") - asked, 2, "um pedido por nome desconhecido")
		app.free()


## Uma pessoa conduzível: na loja e com a ficha que o servidor responde.
func _person(app: Node, transport: Object, id: int, powers: Array) -> void:
	var sheet: Dictionary = Fx.npc_inspect([]).duplicate(true)
	sheet.body["powerIds"] = powers
	transport.on("GET /npcs/%d" % id, sheet)
	if not app.store.npcs.has(id):
		app.store.npcs[id] = {"id": id, "obs": {}, "cell": Vector2i(1, 1), "action": 5, "city": "", "look": {}, "target": {}}


func _seen(app: Node, id: int, has: bool) -> void: # o observável do motor, com ou sem `power`
	var visual := {"id": id}
	if has:
		visual["power"] = {"manifested": true, "charge": 0, "energy": 5, "energyMax": 10, "casts": []}
	app.store._observe(app.store.npcs[id], visual, app.store.npcs[id].duplicate(true))
	app.world_view.npcs.apply_observable(id)
	await tree.process_frame
	await tree.process_frame


## #698: o painel segue o poder do corpo conduzido, não só o da entrada: ganha no meio da partida (relógio, exposição), perde, e troca (G).
func test_the_panel_follows_the_powers_of_the_driven_body() -> void:
	var app := await _app(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE)))
	var hud = app.player_hud
	var transport = app.api.transport
	_person(app, transport, 7, [])
	_person(app, transport, 8, [])
	hud.npc_id = 7
	hud.is_active = true
	await _seen(app, 7, false)
	eq(hud.power_play, null, "sem poder, sem painel")
	eq(transport.count_calls("GET /npcs/7"), 0, "nem pedido")
	_person(app, transport, 8, ["p-feixe"])
	await _seen(app, 8, true)
	eq(hud.power_play, null, "o poder de outra pessoa não é o meu")
	_person(app, transport, 7, ["p-feixe"])
	await _seen(app, 7, true)
	check(hud.power_play != null, "ganhou no meio da partida: o painel nasce")
	var asked: int = transport.count_calls("GET /npcs/7")
	await _seen(app, 7, true)
	eq(transport.count_calls("GET /npcs/7"), asked, "o mesmo poder não relê a ficha")
	_person(app, transport, 7, [])
	await _seen(app, 7, false)
	eq(hud.power_play, null, "perdeu o poder: o painel some")
	hud.npc_id = 8 # a tecla G: o app conduz a outra pessoa e lê a ficha dela
	await app._load_powers(8)
	check(hud.power_play != null, "trocou para quem tem")
	app.api.invalidate_npc(7) # noutro minuto do mundo
	hud.npc_id = 7
	await app._load_powers(8)
	check(hud.power_play != null, "a ficha atrasada do corpo largado não manda no de agora")
	await app._load_powers(7)
	eq(hud.power_play, null, "voltou para quem não tem")
	hud.is_active = false
	app.free()


## #698, acabamento: `power:<id>` e `form:<id>` usam e trocam pelo jogo, e dizem que não aconteceu quando não aconteceu (sem poder no
## corpo, id que ele não tem, recusa do motor, forma que não chegou), para o roteiro não gravar uma cena vazia.
func test_the_game_steps_use_and_change_through_the_engine_or_say_why_not() -> void:
	const HudTests := preload("res://tests/test_power_hud.gd")
	var app := await _app(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE)))
	PowerWire.wait_s = 0.2
	check("não porta poder" in await PowerWire.game_use(app, "p-feixe"), "corpo sem poder")
	check("não porta poder" in await PowerWire.game_form(app, "solar"), "nem forma")
	var made: Array = await _helper(HudTests)
	var play = made[1]
	app.player_hud.power_play = play
	var sent: Array = made[0].api.sent
	sent.clear()
	check("ERRO" not in await PowerWire.game_use(app, "p-feixe"), "usa")
	eq(sent, [["use", "p-feixe", -1, null]], "pelo pedido do jogo")
	check("há: p-feixe, p-orbe" in await PowerWire.game_use(app, "nada"), "id errado diz o que há")
	var now := [""]
	play.live = func() -> Dictionary: return {"manifested": true, "form": now[0], "charge": 0.0, "energy": 9.0, "energy_max": 100.0, "casts": [], "air": {}}
	check("não chegou ao corpo" in await PowerWire.game_form(app, "solar"), "aceita, mas o corpo não mudou")
	now[0] = "solar"
	eq(await PowerWire.game_form(app, "solar"), "forma solar", "chegou")
	made[0].api.answer = {"ok": false, "status": 409, "body": {"error": "conflict: formId: ainda não aprendeu esta forma"}}
	check("aprendeu" in await PowerWire.game_form(app, "abissal"), "recusada: o porquê")
	PowerWire.wait_s = PowerWire.READY_S
	app.player_hud.power_play = null
	made[0].free()
	app.free()


func _helper(script: GDScript) -> Array:
	var other = script.new()
	other.tree = tree
	return await other._play()
