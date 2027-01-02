extends "res://tests/test_base.gd"
## #692 (contrato do #687, ADR-0073): o que o motor projeta em `NpcVisual.power` vira efeito, forma e pose. Uso novo toca uma vez, o que o
## motor tira se apaga, a forma troca no estouro da transformação e quem fica sem poder não deixa nada por quadro.

const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const PowerDirector := preload("res://Scenes/power/power_director.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Parse := preload("res://Store/observable_parse.gd")
const SAMPLE := "res://tests/fixtures/power_presentation.json"

var layer
var director
var actor


func _setup() -> void:
	layer = PowerLayer.new()
	layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE)))
	tree.root.add_child(layer)
	layer.process_mode = Node.PROCESS_MODE_DISABLED
	director = PowerDirector.new(layer)
	actor = _person(1)


func _person(id: int) -> Node3D:
	var made := NpcActor.new()
	tree.root.add_child(made)
	made.setup(id, Vector2i(0, 0), 5, ActionLabels.new(), {})
	made.set_detail(true)
	return made


func _end() -> void:
	director.clear()
	actor.free()
	layer.free()


## A projeção como o motor a manda (JSON), lida pelo mesmo caminho do jogo.
func _power(extra: Dictionary = {}) -> Dictionary:
	var raw := {"manifested": true, "charge": 0.0, "energy": 40, "energyMax": 100, "casts": []}
	raw.merge(extra, true)
	return Parse.power(raw)


func _cast(effect: String, start: int, ms: int = 800, extra: Dictionary = {}) -> Dictionary:
	var out := {"effectId": effect, "startMs": start, "durationMs": ms}
	out.merge(extra)
	return out


var clock := 0.0 ## ms de mundo, para os testes que o usam


func _run(seconds: float) -> void:
	for _i in int(seconds * 60.0):
		clock += 1000.0 / 60.0
		director.step(1.0 / 60.0, clock)
		actor.advance(1.0 / 60.0)
		layer.advance(1.0 / 60.0)


func test_a_cast_plays_once_with_its_pose_and_ends() -> void:
	_setup()
	clock = 1000.0
	director.observe(1, actor, _power(), 0.0)
	eq(layer.active(), 0, "manifestado sem uso não toca nada")
	var casting := _power({"casts": [_cast("estouro-solar", 1000, 100)]})
	director.observe(1, actor, casting, 1000.0)
	_run(0.12)
	eq(layer.active(), 1, "o uso toca")
	director.observe(1, actor, casting, clock)
	eq(layer.active(), 1, "a mesma projeção não repete")
	eq(actor.power.pose, "fire", "o corpo dispara")
	director.observe(1, actor, _power({"casts": [_cast("estouro-solar", 1000, 100), _cast("estouro-solar", 1120, 60)]}), clock)
	_run(0.1)
	eq(layer.active(), 2, "outro uso do mesmo poder toca de novo")
	director.observe(1, actor, _power(), 2500.0)
	_run(2.5)
	eq(layer.active(), 0, "tudo acaba")
	eq(actor.power.pose, "", "e o corpo volta")
	_end()


func test_a_held_beam_follows_the_target_and_stops_when_the_engine_ends_it() -> void:
	_setup()
	var other := _person(2)
	other.position = Vector3(5, 0, 2)
	director.node_of = func(id: int) -> Variant: return other if id == 2 else null
	director.observe(1, actor, _power({"casts": [_cast("feixe-aurora", 10, 0, {"targetNpcId": 2})]}), 10.0)
	_run(0.2)
	var fx = layer._live[0]
	check(absf(fx.to.x - 5.0) < 0.2, "o feixe vai ao alvo")
	other.position = Vector3(6, 0, 2)
	_run(0.1)
	check(absf(fx.to.x - 6.0) < 0.2, "e o segue")
	director.observe(1, actor, _power(), 900.0)
	_run(1.0)
	eq(layer.active(), 0, "o motor tirou o uso: apaga")
	other.free()
	_end()


## #1452: o poder que se segura: o motor estica o mesmo uso e muda a mira. É um feixe só, que segue vivo e vai para o ponto novo; ao soltar, apaga.
func test_a_power_that_is_held_stays_lit_and_sweeps_to_the_new_aim() -> void:
	_setup()
	clock = 1000.0
	director.observe(1, actor, _power({"casts": [_cast("feixe-aurora", 1000, 400, {"targetCell": {"x": 6, "y": 0}})]}), clock)
	_run(0.2)
	eq(layer.active(), 1, "aceso")
	var before: Vector3 = layer._live[0].to
	for i in 5:
		director.observe(1, actor, _power({"casts": [_cast("feixe-aurora", 1000, 800 + i * 250, {"targetCell": {"x": 0, "y": 6}})]}), clock)
		_run(0.25)
		eq(layer.active(), 1, "um feixe só, sem apagar nem repetir (%d)" % i)
	check(layer._live[0].to.distance_to(before) > 2.0, "a ponta foi para a mira nova")
	director.observe(1, actor, _power(), clock)
	_run(1.0)
	eq(layer.active(), 0, "soltou: apaga")
	_end()


func test_who_enters_the_scene_does_not_replay_what_is_over_and_is_already_in_form() -> void:
	_setup()
	director.observe(1, actor, _power({"formId": "solar", "casts": [_cast("despertar", 1000, 500), _cast("egide", 9000, 60000)]}), 9500.0)
	eq(actor.power.form.get("id"), "solar", "já na forma")
	_run(0.05)
	check(is_equal_approx(actor.scale.y, float(actor.spec.get("scale", 1.0)) * float(actor.power.form.scale)), "sem crescer aos poucos")
	var kinds: Array = layer._live.map(func(fx) -> String: return fx.data.kind)
	kinds.sort()
	eq(kinds, ["aura", "shield"], "só a aura da forma e o que ainda dura")
	_end()


## #1504: o aviso do primeiro uso de quem acabou de mostrar poder chega atrasado: acabou há pouco, ainda toca; há mais tempo, não.
func test_the_first_short_use_still_plays_when_told_a_little_late() -> void:
	_setup()
	director.observe(1, actor, _power({"casts": [_cast("estouro-solar", 5000, 500)]}), 6900.0)
	eq(layer.active(), 1, "acabou há 1,4 s: toca")
	_end()
	_setup()
	director.observe(1, actor, _power({"casts": [_cast("estouro-solar", 5000, 500)]}), 7100.0)
	eq(layer.active(), 0, "acabou há 1,6 s: não toca")
	_end()


func test_the_form_changes_when_the_transformation_bursts_and_its_aura_lasts() -> void:
	_setup()
	director.observe(1, actor, _power(), 0.0)
	director.observe(1, actor, _power({"formId": "solar", "casts": [_cast("despertar", 5, 1000)]}), 5.0)
	_run(0.2)
	eq(actor.power.form, {}, "antes do estouro ainda é o corpo de sempre")
	eq(actor.power.pose, "charge", "carregando")
	check(actor.power.heat > 0.2, "a energia sobe pelo corpo")
	_run(0.5)
	eq(actor.power.form.get("id"), "solar", "no estouro, a forma")
	director.observe(1, actor, _power({"formId": "solar"}), 2000.0)
	_run(2.0)
	eq(layer._live.map(func(fx) -> String: return fx.data.id), ["aura-brasa"], "a aura da forma fica")
	director.observe(1, actor, _power({"manifested": false}), 4000.0)
	_run(2.0)
	eq(layer.active(), 0, "sem forma, sem aura")
	check(not director.busy() and actor.power == null, "e nada mais roda por quadro")
	_end()


## Revisão do #698: o poder some no meio da carga: o corpo apaga e o diretor larga a pessoa.
func test_a_power_that_ends_during_the_transformation_leaves_no_glow() -> void:
	_setup()
	director.observe(1, actor, _power(), 0.0)
	director.observe(1, actor, _power({"formId": "solar", "casts": [_cast("despertar", 5, 1000)]}), 5.0)
	_run(0.2)
	check(actor.power.heat > 0.2, "carregando")
	director.observe(1, actor, {}, 200.0)
	_run(2.0)
	check(actor.power == null and not director.busy(), "apagado, e nada mais roda por quadro")
	_end()


func test_height_and_speed_choose_the_flight_the_run_and_the_landing() -> void:
	_setup()
	var shakes: Array = []
	layer.shake_cb = func(amount: float) -> void: shakes.append(amount)
	director.observe(1, actor, _power({"air": {"kind": "flight", "height": 9.0}}), 0.0)
	_run(1.0)
	eq(actor.power.pose, "hover", "no ar, parado: paira")
	check(actor.power.lift > 4.0, "sobe à altura do motor (%.1f u)" % actor.power.lift)
	for i in 40:
		actor.position.x += 0.1
		_run(0.0167)
	eq(actor.power.pose, "fly", "no ar, andando: voa")
	director.observe(1, actor, _power(), 0.0)
	var landed := false
	for i in 120:
		_run(0.0167)
		landed = landed or actor.power.pose == "land"
	check(landed, "bate no chão com a pose da aterrissagem")
	check(shakes.size() == 1, "o chão treme uma vez")
	for i in 40:
		actor.position.x += 0.1
		_run(0.0167)
	eq(actor.power.pose, "", "no chão, depressa: nenhuma pose por cima da corrida")
	check(actor.running, "corre com a passada de quem corre")
	for i in 60:
		_run(0.0167)
	check(not actor.running, "e para de correr")
	_end()


func test_leap_and_tether_follow_the_arc_of_the_engine_by_the_world_clock() -> void:
	for kind in ["leap", "tether"]:
		_setup()
		director.thread_of = func(id: int, _path: Array, _wish: Variant) -> Dictionary: return {"at": Vector3(4, 6, 1), "solids": []} if id == 77 else {}
		var air := {"kind": kind, "height": 0.0, "startMs": 1000, "endMs": 3000, "apex": 6.0, "toCell": {"x": 8, "y": 0}}
		if kind == "tether":
			air.anchorBuildingId = 77
		director.observe(1, actor, _power({"air": air, "casts": [_cast("fio-seda", 1000, 2000)] if kind == "tether" else []}), 1000.0)
		var peak := 0.0
		var poses := {}
		for i in 130:
			var now := 1000.0 + i * 1000.0 / 60.0
			director.step(1.0 / 60.0, now)
			actor.advance(1.0 / 60.0)
			layer.advance(1.0 / 60.0)
			peak = maxf(peak, actor.power.lift * actor.scale.y if actor.power != null else 0.0)
			if actor.power != null:
				poses[actor.power.pose] = true
			if i == 30 and kind == "tether":
				check((layer._live[0].to as Vector3).distance_to(Vector3(4, 6, 1)) < 0.5, "o fio prende no prédio do motor")
		check(absf(peak - preload("res://Scenes/grid.gd").units(6.0)) < 0.4, "%s: chega ao ápice do motor (%.2f u)" % [kind, peak])
		check(poses.has("swing") if kind == "tether" else (poses.has("fly") and poses.has("glide")), "%s: poses %s" % [kind, poses.keys()])
		check(poses.has("land"), "%s: aterrissa batendo" % kind)
		_end()


func test_the_ring_shows_where_the_players_body_will_land_only_during_the_arc() -> void:
	_setup()
	layer.ground_at = func(_at: Vector3) -> float: return 0.4
	var air := {"kind": "leap", "height": 0.0, "startMs": 1000, "endMs": 3000, "apex": 6.0, "toCell": {"x": 8, "y": 3}}
	director.observe(1, actor, _power({"air": air}), 1000.0)
	director.step(0.016, 1100.0)
	eq(director.landing, null, "o salto dos outros não marca o chão")
	actor.driven = true
	director.step(0.016, 1200.0)
	check(director.landing.visible, "o do jogador marca")
	eq(preload("res://Scenes/grid.gd").to_cell(director.landing.position), Vector2i(8, 3), "na célula que o motor diz")
	check(absf(director.landing.position.y - 0.45) < 0.001, "rente ao chão desenhado")
	var ring = director.landing
	director.step(0.016, 3001.0)
	check(not ring.visible, "pousou: some")
	air.merge({"startMs": 4000, "endMs": 6000, "toCell": {"x": 2, "y": 2}, "toHeight": 3.0}, true)
	director.observe(1, actor, _power({"air": air}), 4000.0)
	director.step(0.016, 4100.0)
	check(ring.visible and director.landing == ring, "o mesmo nó serve ao salto seguinte")
	check(ring.position.y > 0.45 + 1.0, "o arco que acaba num telhado marca lá em cima")
	director.forget(1)
	check(not ring.visible, "saiu da cena no meio do salto: some")
	_end()


func test_the_arc_carries_the_players_body_without_a_jump() -> void:
	for kind in ["leap", "tether"]:
		_setup()
		var told: Array = []
		director.carried = func(_id: int, cells: Vector2, until_ms: float) -> void:
			told.append([cells, until_ms])
			if until_ms > 0.0:
				actor.set_fine(cells)
		var air := {"kind": kind, "height": 9.0, "startMs": 1000, "endMs": 3000, "apex": 2.0, "fromHeight": 9.0, "toCell": {"x": 8, "y": 3}}
		director.observe(1, actor, _power({"air": air}), 1000.0)
		director.step(0.016, 1100.0)
		check(told.is_empty(), "%s: o arco dos outros não mexe no corpo do jogador" % kind)
		actor.driven = true
		var last := Vector2(0.5, 0.5)
		var leap := 0.0
		for i in 114:
			director.step(1.0 / 60.0, 1100.0 + i * 1000.0 / 60.0)
			var at := Vector2(actor.position.x, actor.position.z) / preload("res://Scenes/grid.gd").CELL
			leap = maxf(leap, at.distance_to(last))
			last = at
			if i == 57:
				check(at.distance_to(Vector2(4.5, 2.0)) < 0.2, "%s: no meio do tempo está no meio do caminho (%s)" % [kind, at])
		check(leap < 0.2, "%s: nenhum quadro pula (%.2f células)" % [kind, leap])
		check(last.distance_to(Vector2(8.5, 3.5)) < 0.2, "%s: chega onde o motor o põe (%s)" % [kind, last])
		eq(told[-1][1] if not told.is_empty() else 0.0, 3000.0, "até o fim do arco a pose do motor espera")
		var count := told.size()
		director.step(1.0 / 60.0, 3001.0)
		eq(told.size(), count, "pousou: quem manda é o motor")
		director.observe(1, actor, _power({"air": air.merged({"startMs": 4000, "endMs": 6000}, true)}), 4000.0)
		director.step(1.0 / 60.0, 4100.0)
		director.observe(1, actor, _power(), 4200.0)
		director.step(1.0 / 60.0, 4200.0)
		eq(told[-1][1] if not told.is_empty() else 0.0, -INF, "%s: derrubado no meio, a pose do motor volta a valer na hora" % kind)
		count = told.size()
		director.observe(1, actor, _power({"air": {"kind": "flight", "height": 5.0}}), 5000.0)
		director.step(1.0 / 60.0, 5000.0)
		eq(told.size(), count, "no voo livre quem conduz é o jogador")
		_end()


func test_leaving_the_scene_puts_out_the_effects() -> void:
	_setup()
	director.observe(1, actor, _power({"formId": "abissal", "casts": [_cast("egide", 0, 60000)]}), 0.0)
	_run(0.2)
	director.forget(1)
	eq(actor.power, null, "o corpo é solto")
	_run(1.5)
	eq(layer.active(), 0, "escudo e aura se apagam")
	director.observe(1, actor, _power({"formId": "abissal"}), 0.0)
	actor.free() # o nó sumiu sem aviso
	director.step(0.016)
	check(not director.busy(), "o diretor larga quem sumiu")
	layer.free()


func test_the_projection_without_the_block_is_nothing() -> void:
	eq(Parse.power(null), {}, "sem `power`")
	var odd := Parse.power({"manifested": true, "charge": 7, "casts": [3, {"effectId": 9}, {"effectId": "a"}], "air": 4})
	eq(odd.casts.size(), 1, "uso torto é ignorado")
	eq([odd.charge, odd.air, odd.form], [1.0, {}, ""], "o resto cai no padrão")
	_setup()
	director.observe(1, actor, {}, 0.0)
	check(not director.busy() and actor.power == null, "quem não porta poder não entra na conta")
	_end()


## Revisão do #698, item 7: o projétil chega no instante e no ponto que o motor calculou, mesmo com o relógio do mundo em outro passo.
func test_the_projectile_arrives_when_and_where_the_engine_said() -> void:
	const HIT_AT := {"x": 9.25, "y": 3.5, "h": 1.2}
	for pace in [1000.0, 250.0]: # ms de mundo por segundo desenhado
		_setup()
		var now := [1000.0]
		layer.clock_ms = func() -> float: return now[0]
		var other := _person(2)
		other.position = Vector3(12, 0, 3.5)
		director.node_of = func(id: int) -> Variant: return other if id == 2 else null
		var hits: Array = []
		var fired: Array = []
		layer.sounded.connect(func(_fx, stage: String, at: Vector3) -> void: (hits if stage == "impact" else fired).append([now[0], at]))
		var cast := _cast("orbe-brasa", 1000, 1400, {"targetNpcId": 2, "releaseMs": 1300, "hitMs": 2100, "hitAt": HIT_AT})
		director.observe(1, actor, _power({"casts": [cast]}), now[0])
		eq(layer.active(), 0, "antes de sair não há disparo")
		var poses := {}
		var x_mid := 0.0
		for i in 700:
			now[0] += pace / 60.0
			other.position.z += 0.05 # o alvo corre: o disparo não o persegue
			director.step(1.0 / 60.0, now[0])
			actor.advance(1.0 / 60.0)
			layer.advance(1.0 / 60.0)
			poses[actor.power.pose if actor.power != null else ""] = true
			if absf(now[0] - 1700.0) <= pace / 60.0 and layer.active() > 0:
				x_mid = layer._live[0].parts[0].position.x
			if now[0] > 2600.0:
				break
		check(poses.has("charge") and poses.has("cast"), "prepara e lança (%s)" % [poses.keys()])
		eq([fired.size(), hits.size()], [1, 1], "sai e bate uma vez")
		if hits.size() == 1 and fired.size() == 1:
			check(absf(fired[0][0] - 1300.0) <= pace / 60.0 + 1.0, "sai no instante do motor (%.0f)" % fired[0][0])
			check(absf(hits[0][0] - 2100.0) <= pace / 60.0 + 1.0, "bate no instante do motor (%.0f)" % hits[0][0])
			var want := Vector3(9.25, preload("res://Scenes/grid.gd").units(1.2), 3.5)
			check((hits[0][1] as Vector3).distance_to(want) < 0.01, "no ponto do motor (%s)" % hits[0][1])
		check(absf(x_mid - 4.9) < 0.6, "no meio do tempo está no meio do caminho (%.2f)" % x_mid)
		other.free()
		_end()


func test_without_the_instant_of_the_engine_the_projectile_arrives_at_the_end_of_the_use() -> void:
	_setup()
	var now := [500.0]
	layer.clock_ms = func() -> float: return now[0]
	var hits: Array = []
	layer.sounded.connect(func(_fx, stage: String, _at: Vector3) -> void: if stage == "impact": hits.append(now[0]))
	director.observe(1, actor, _power({"casts": [_cast("orbe-brasa", 500, 900, {"targetCell": {"x": 6, "y": 0}})]}), 500.0)
	for i in 90:
		now[0] += 1000.0 / 60.0
		director.step(1.0 / 60.0, now[0])
		layer.advance(1.0 / 60.0)
	check(hits.size() == 1 and absf(hits[0] - 1400.0) < 18.0, "chega em início + duração (%s)" % [hits])
	_end()


## Revisão do #698, D4: sem a hora do motor, tudo o que bate (projétil, explosão, marca no chão, feixe) bate no fim do uso, uma vez, e segue visível.
func test_without_the_instant_of_the_engine_every_blow_lands_at_the_end_of_the_use() -> void:
	for effect in ["orbe-brasa", "estouro-solar", "cratera", "feixe-aurora"]:
		for pace in [1000.0, 300.0]:
			_setup()
			check(layer.catalog.effects.has(effect), "o exemplo tem %s" % effect)
			var now := [500.0]
			layer.clock_ms = func() -> float: return now[0]
			var hits: Array = []
			layer.sounded.connect(func(_fx, stage: String, _at: Vector3) -> void: if stage == "impact": hits.append(now[0]))
			var cast := _power({"casts": [_cast(effect, 500, 900, {"targetCell": {"x": 6, "y": 0}})]})
			director.observe(1, actor, cast, 500.0)
			var alive_after := 0
			var wound_up := false
			for i in 400:
				now[0] += pace / 60.0
				if now[0] >= 1400.0:
					director.observe(1, actor, _power(), now[0]) # o motor tira o uso no fim dele
				director.step(1.0 / 60.0, now[0])
				actor.advance(1.0 / 60.0)
				layer.advance(1.0 / 60.0)
				wound_up = wound_up or actor.power != null and actor.power.pose in ["charge", "cast", "fire"] and now[0] < 1300.0
				if hits.size() > 0 and layer.active() > 0:
					alive_after += 1
			check(hits.size() == 1 and absf(hits[0] - 1400.0) < pace / 60.0 * 2.0 + 1.0, "%s: bate em início + duração (%s)" % [effect, hits])
			check(wound_up, "%s: antes disso o corpo se prepara" % effect)
			check(alive_after > 8, "%s: e o golpe se vê (%d quadros)" % [effect, alive_after])
			_end()


## A explosão no alvo estoura quando o golpe chega; interrompida antes de sair, não acontece.
func test_a_blast_waits_for_the_blow_and_an_interrupted_one_never_comes() -> void:
	_setup()
	var cast := _cast("estouro-solar", 1000, 700, {"releaseMs": 1300, "hitMs": 1700, "hitAt": {"x": 7.5, "y": 0.5, "h": 0.0}})
	director.observe(1, actor, _power({"casts": [cast]}), 1000.0)
	director.step(0.016, 1600.0)
	eq(layer.active(), 0, "o golpe ainda não chegou")
	director.observe(1, actor, _power(), 1690.0) # o motor já tirou o uso; o relógio daqui vinha 10 ms atrás
	eq(layer.active(), 1, "chegou: estoura")
	check((layer._live[0].memory.at as Vector3).distance_to(Vector3(7.5, 0, 0.5)) < 0.01, "no ponto do motor")
	layer.clear()
	director.observe(1, actor, _power({"casts": [_cast("estouro-solar", 3000, 900, {"releaseMs": 3500, "hitMs": 3900})]}), 3000.0)
	director.observe(1, actor, _power(), 3100.0)
	director.step(0.016, 4000.0)
	eq(layer.active(), 0, "interrompida na preparação: nada estoura")
	_end()


## Revisão do #698, item 6: o fio prende no ponto da borda que o motor escolheu, rente por fora, na altura dele.
func test_the_thread_holds_where_the_engine_tied_it() -> void:
	_setup()
	const HOLD := {"x": 4.0, "y": 0.5, "height": 6.0}
	director.observe(1, actor, _power({"air": {"kind": "tether", "height": 0.0, "startMs": 1000, "endMs": 3000, "apex": 3.0, "toCell": {"x": 8, "y": 0}, "anchorBuildingId": 77, "anchor": HOLD},
		"casts": [_cast("fio-seda", 1000, 2000)]}), 1000.0)
	var to: Vector3 = layer._live[0].to
	check(to.x < 4.0 and to.x > 3.9, "por fora da parede, do lado de quem o lança (%s)" % to)
	check(absf(to.y - preload("res://Scenes/grid.gd").units(6.0)) < 0.08, "na altura do motor")
	_end()


## A queda de quem voava começa na altura em que ele estava.
func test_an_arc_that_starts_in_the_air_starts_there() -> void:
	var air: Dictionary = Parse.power({"manifested": true, "air": {"kind": "leap", "height": 8.0, "fromHeight": 8.0, "startMs": 0, "endMs": 1000, "apex": 2.0}}).air
	eq([PowerDirector.height_m(air, 0.0), PowerDirector.height_m(air, 500.0), PowerDirector.height_m(air, 1000.0)], [8.0, 6.0, 0.0], "sai de 8 m e chega ao chão")


## A viagem voando de um NPC: a rota do voo com a altura de cada célula, sem somar a altura duas vezes, e a pose é a do voo.
func test_a_flying_trip_follows_its_route_at_its_heights() -> void:
	_setup()
	const Renderer := preload("res://Scenes/render/npc_renderer.gd")
	var cells: Array = [{"x": 0, "y": 0}, {"x": 0, "y": 0}, {"x": 0, "y": 0}, {"x": 1, "y": 0}, {"x": 2, "y": 0}, {"x": 3, "y": 0}, {"x": 4, "y": 0}, {"x": 4, "y": 0}, {"x": 4, "y": 0}]
	var power := _power({"air": {"kind": "flight", "height": 0.0, "startMs": 0, "endMs": 8000, "route": cells, "routeHeights": [0, 1.5, 3, 3, 3, 3, 3, 1.5, 0]}})
	actor.set_route(power.air.route, 0.0, 8.0 / 3600.0, Renderer.flight_heights(power.air.route_heights))
	director.observe(1, actor, power, 0.0)
	var poses := {}
	for i in 240:
		NpcActor.world_tick = i / 30.0 / 3600.0
		actor.walk.step(NpcActor.world_tick)
		actor.position = actor.walk.position
		director.step(1.0 / 30.0, i * 1000.0 / 30.0)
		actor.advance(1.0 / 30.0)
		poses[actor.power.pose if actor.power != null else ""] = true
		eq(actor.power.lift, 0.0, "a altura já está na posição")
		if i == 45:
			check(absf(actor.position.y - 1.5) < 0.1 and absf(actor.position.x - 0.5) < 0.25, "sobe parado (%s)" % actor.position)
		if i == 120:
			check(absf(actor.position.y - 2.0) < 0.05 and absf(actor.position.x - 2.5) < 0.1, "no meio passa por cima (%s)" % actor.position)
	check(poses.has("hover") and poses.has("fly"), "paira ao subir e voa no caminho (%s)" % [poses.keys()])
	_end()


## Quem voa fica no quadro: a câmera sobe com o corpo, na rua e por cima de uma casa, em qualquer altura.
func test_the_camera_keeps_whoever_flies_in_the_picture() -> void:
	const CameraRig := preload("res://Scenes/camera_rig.gd")
	const Grid := preload("res://Scenes/grid.gd")
	for over_house in [false, true]:
		_setup()
		var rig := CameraRig.new()
		tree.root.add_child(rig)
		rig.blockers = func() -> Array: return [[5, AABB(Vector3(-2, 0, -2), Vector3(5, 2.9, 5)), AABB(Vector3(-2.2, 0, -2.2), Vector3(5.4, 2.9, 5.4))]] if over_house else []
		rig.set_mode(CameraRig.THIRD)
		rig.follow(actor)
		director.woke = func(on: bool) -> void:
			if is_instance_valid(rig):
				rig.fx_lifts = on
		for metres in [6.0, 12.0, 20.0]:
			director.observe(1, actor, _power({"air": {"kind": "flight", "height": metres}}), 0.0)
			for i in 200:
				director.step(1.0 / 60.0, i * 16.0)
				actor.advance(1.0 / 60.0)
				rig._process(1.0 / 60.0)
			var body: Vector3 = actor._body.global_position
			var seen: Vector3 = rig.camera.global_transform.affine_inverse() * body
			check(absf(body.y - Grid.units(metres)) < 0.8, "o corpo está a %d m (%.2f)" % [metres, body.y])
			check(seen.z < -0.4 and absf(seen.y / seen.z) < 0.45, "%s, %d m: no quadro (%s)" % ["sobre a casa" if over_house else "na rua", metres, seen])
		rig.free()
		_end()


## #308 com #692: quem a casa em foco desenha está no espaço dela, no patamar do lote. A câmera soma as duas alturas, a do lote e a do voo.
func test_the_camera_adds_the_lot_height_to_whoever_flies_indoors() -> void:
	const CameraRig := preload("res://Scenes/camera_rig.gd")
	for lot in [-1.26, 0.0, 2.4]:
		_setup()
		var house := Node3D.new()
		tree.root.add_child(house)
		house.position.y = lot
		actor.reparent(house, false)
		var rig := CameraRig.new()
		tree.root.add_child(rig)
		rig.set_mode(CameraRig.THIRD)
		rig.follow(actor)
		rig.fx_lifts = true
		director.observe(1, actor, _power({"air": {"kind": "flight", "height": 6.0}}), 0.0)
		for i in 200:
			director.step(1.0 / 60.0, i * 16.0)
			actor.advance(1.0 / 60.0)
			rig._process(1.0 / 60.0)
		var drawn: Vector3 = house.to_global(actor.power.drawn_at())
		check(actor.power.lift > 0.5, "o corpo voa dentro da casa (%.2f)" % actor.power.lift)
		check(rig.target.distance_to(drawn) < 0.01, "lote a %.2f: a câmera mira o corpo (%s, corpo em %s)" % [lot, rig.target, drawn])
		rig.free()
		_end()
		house.free()


## Revisão do #698, D8: num mundo com voo e sem `Presentation` o corpo é desenhado na altura do motor, sem efeito nem pose de forma.
func test_without_the_block_whoever_flies_is_still_drawn_in_the_air() -> void:
	_setup()
	layer.catalog = Presentation.parse(null)
	director.observe(1, actor, _power({"formId": "solar", "casts": [_cast("egide", 0, 60000)]}), 0.0)
	eq(actor.power, null, "no chão, nada")
	director.observe(1, actor, _power({"casts": [_cast("egide", 0, 60000)], "air": {"kind": "flight", "height": 9.0}}), 0.0)
	_run(1.5)
	check(actor.power != null and absf(actor.power.lift * actor.scale.y - 6.0) < 0.2, "no ar, na altura do motor")
	eq(layer.active(), 0, "sem efeito")
	director.observe(1, actor, _power(), 0.0)
	_run(4.0)
	eq(actor.power, null, "pousou: nada fica")
	_end()


## #698, acabamento: sem ninguém com poder à vista o quadro não pergunta nada aos poderes (contado), e o aviso só vem quando isso muda.
func test_with_nobody_in_power_the_frame_asks_nothing() -> void:
	_setup()
	var renderer = preload("res://Scenes/render/npc_renderer.gd").new()
	var counter := Counter.new()
	renderer.powers = counter
	renderer.store = preload("res://Store/world_store.gd").new()
	tree.root.add_child(renderer)
	for _i in 30:
		renderer.advance(1.0 / 60.0, Vector3.ZERO, 50.0, false, false)
	eq(counter.asked, 0, "30 quadros, nenhuma pergunta ao diretor")
	renderer.powers_on = true
	renderer.advance(1.0 / 60.0, Vector3.ZERO, 50.0, false, false)
	eq(counter.asked, 1, "com alguém à vista, um passo por quadro")
	renderer.powers = null
	renderer.free()
	var told: Array = []
	director.woke = func(on: bool) -> void: told.append(on)
	director.observe(1, actor, _power({"form": "solar"}), 0.0)
	_run(0.5)
	eq(told, [true], "avisa ao acordar, uma vez")
	director.forget(1)
	eq(told, [true, false], "e ao dormir")
	check(not layer.is_processing() or layer.active() > 0, "sem efeito vivo a camada não processa")
	_end()


class Counter extends RefCounted:
	var asked := 0
	func busy() -> bool:
		asked += 1
		return false
	func step(_delta: float, _now: float) -> void:
		asked += 1
	func forget(_id: int) -> void:
		pass


## #698, acabamento: o fio e o feixe saem da mão, no gesto do disparo, e nunca da barriga (o meio das duas mãos paradas).
func test_the_thread_leaves_the_hand_in_the_gesture_of_the_throw() -> void:
	_setup()
	director.observe(1, actor, _power({"casts": [_cast("fio-seda", 0, 1500, {"cell": {"x": 0, "y": 5}})]}), 0.0)
	eq(actor.power.pose, "cast", "lança com uma mão")
	director.forget(1)
	director.gesture(actor, "beam", 0.3)
	eq(actor.power.pose, "fire", "o passo de desenvolvimento faz o mesmo gesto")
	_run(1.6)
	eq(actor.power, null, "e o corpo volta ao de sempre")
	check(not director.busy(), "sem deixar nada por quadro")
	_run(0.3)
	check(absf((actor.power_socket("hands") as Vector3).x) > 0.12, "parado, a mão é a do lado do corpo, não o meio da barriga")
	_end()
