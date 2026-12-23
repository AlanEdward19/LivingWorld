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


func _run(seconds: float) -> void:
	for _i in int(seconds * 60.0):
		director.step(1.0 / 60.0)
		actor.advance(1.0 / 60.0)
		layer.advance(1.0 / 60.0)


func test_a_cast_plays_once_with_its_pose_and_ends() -> void:
	_setup()
	director.observe(1, actor, _power(), 0.0)
	eq(layer.active(), 0, "manifestado sem uso não toca nada")
	var casting := _power({"casts": [_cast("estouro-solar", 1000)]})
	director.observe(1, actor, casting, 1000.0)
	eq(layer.active(), 1, "o uso toca")
	director.observe(1, actor, casting, 1100.0)
	eq(layer.active(), 1, "a mesma projeção não repete")
	_run(0.1)
	eq(actor.power.pose, "fire", "o corpo dispara")
	director.observe(1, actor, _power({"casts": [_cast("estouro-solar", 1000), _cast("estouro-solar", 1500)]}), 1500.0)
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
	eq(actor.power.pose, "dash", "no chão, depressa: corre")
	_end()


func test_leap_and_tether_follow_the_arc_of_the_engine_by_the_world_clock() -> void:
	for kind in ["leap", "tether"]:
		_setup()
		director.roof_of = func(id: int) -> Variant: return Vector3(4, 6, 1) if id == 77 else null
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
