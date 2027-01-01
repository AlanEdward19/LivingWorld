extends "res://tests/test_base.gd"
## #1369: o que o frio e o calor de um poder deixam no mundo, no cliente: gelo e queimadura no chão, o membro que falta e a câmera lenta. Tudo do que o motor diz.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const O := preload("res://tests/observable_fixtures.gd")
const Fire := preload("res://tests/test_fire_210.gd")
const Hud := preload("res://tests/test_power_hud.gd")
const PowerPlay := preload("res://Scenes/power/power_play.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const LostLimb := preload("res://Scenes/lost_limb.gd")
const ActionLabels := preload("res://Store/action_labels.gd")


static func mark(id: int, kind: String) -> Dictionary:
	return {"id": id, "kind": kind, "location": {"x": 2, "y": 2}, "width": 3, "height": 3, "heatPm": 0, "burntPm": 0, "cause": "poder", "crew": 0}


func test_ice_and_scorch_are_on_the_ground_and_are_not_fire() -> void:
	var app = await Fire.city_app(tree, [mark(-1, "ice")])
	var marks = app.world_view.marks
	eq([marks.visible, marks.multimesh.instance_count], [true, 1], "o gelo do retrato")
	eq(app.store.fires.size(), 0, "não é foco")
	eq(app.world_view.fires.get_child_count(), 0, "nenhuma chama")
	app.stream.delta_applied.emit(O.delta({"fireUpserts": [mark(-2, "scorch"), Fire.fire(1, 400)]}))
	eq([marks.multimesh.instance_count, app.store.fires.size()], [2, 1], "a queimadura no chão e o fogo na casa")
	app.stream.delta_applied.emit(O.delta({"fireRemoved": [-1, -2]}))
	check(not marks.visible and marks.multimesh == null, "derreteu: nada no chão")
	eq(app.store.fires.size(), 1, "o fogo segue")


func test_a_lost_limb_is_missing_up_close_and_the_whole_body_pays_nothing() -> void:
	var actor := NpcActor.new()
	actor.setup(5, Vector2i(0, 0), 5, ActionLabels.new())
	LostLimb.tell(actor, "")
	check(not actor.has_meta(LostLimb.KEY), "inteiro: nada")
	LostLimb.tell(actor, "arm leg") # chega antes de ter juntas
	actor.set_detail(true)
	var rig = actor._rig
	eq(rig._elbows.map(func(n): return n.visible), [false, true] as Array, "um antebraço só")
	eq(rig._knees.map(func(n): return n.visible), [false, true] as Array, "uma canela só")
	check(rig._knees[0].get_parent().has_node(LostLimb.PEG), "a perna de madeira no lugar")
	LostLimb.tell(actor, "")
	eq(rig._elbows.map(func(n): return n.visible), [true, true] as Array)
	actor.free()


class SlowApi extends Hud.FakeApi:
	func player_power_charge(_p: String, on: bool) -> Dictionary:
		sent.append(["charge", on])
		var view: Dictionary = Hud.VIEW.duplicate(true)
		view["focus"] = false
		return {"ok": true, "status": 200, "body": {"powers": view}}


	func player_power_focus(_p: String, on: bool) -> Dictionary:
		sent.append(["focus", on])
		var view: Dictionary = Hud.VIEW.duplicate(true)
		view["focus"] = on
		view["charges"] = false
		return {"ok": true, "status": 200, "body": {"powers": view}}


class RunnerHud extends Hud.FakeHud:
	var run := preload("res://Scenes/speed/run_intent.gd").new()
	var run_ceiling := 0.0


func test_one_key_slows_the_world_and_the_same_key_gives_it_back() -> void:
	var hud := RunnerHud.new()
	hud.api = SlowApi.new()
	tree.root.add_child(hud)
	var play := PowerPlay.new()
	play.setup(hud, null)
	var told: Array = []
	play.clock_changed = func() -> void: told.append(1)
	hud.add_child(play)
	play.process_mode = Node.PROCESS_MODE_DISABLED
	var key := InputEventKey.new()
	key.keycode = KEY_F
	key.pressed = true
	play.view.set_view(Hud.VIEW)
	play.view.visible = true
	eq(play.view.slowing, null, "sem o poder não há o que ligar")
	var able: Dictionary = Hud.VIEW.duplicate(true)
	able["focus"] = false
	able["charges"] = false
	play.view.set_view(able)
	hud.api.sent.clear()
	var up: InputEventKey = key.duplicate()
	up.pressed = false
	check(play.input(key), "com o poder, é dele")
	play._slow_at -= 5000
	play.input(up)
	await tree.process_frame
	check(not ["focus", true] in hud.api.sent, "segurar é concentrar, não é o tempo")
	hud.api.sent.clear()
	play.input(key)
	play.input(up)
	await tree.process_frame
	eq([hud.api.sent, play.view.slowing], [[["focus", true]], true], "ligou")
	check(play.view._keys().contains("volta o tempo"), "a dica diz como voltar")
	check(play.slow != null and play.slow.visible, "a tela diz que o tempo cedeu")
	eq(told.size(), 1, "e o relógio é relido na hora")
	play.input(key)
	play.input(up)
	await tree.process_frame
	eq(hud.api.sent[-1], ["focus", false], "e desligou")
	hud.api.sent.clear()
	hud.run.full = true
	hud.run_ceiling = 0.8
	play.input(key)
	play.input(up)
	await tree.process_frame
	eq(hud.api.sent, [], "#1456: com a supervelocidade segurada a tecla força o corpo, não o tempo")
	hud.run.full = false
	play.slow._process(1.0)
	play.view.charges = true
	hud.api.sent.clear()
	play.input(key)
	play.input(up)
	await tree.process_frame
	await tree.process_frame
	check(not ["charge", true] in hud.api.sent, "o toque não pede carga")
	play.view.charges = true
	hud.api.sent.clear()
	play.input(key)
	while Time.get_ticks_msec() - play._slow_at <= PlayPrefs.tap_ms + 60:
		await tree.process_frame
	check(["charge", true] in hud.api.sent, "segurar concentra")
	play.input(up)
	await tree.process_frame
	eq(hud.api.sent[-1], ["charge", false], "e soltar para")
	play.slow.tell(false)
	play.slow._process(1.0)
	check(not play.slow.visible and not play.slow.is_processing(), "desligada, a tela não gasta nada")
	play.view.free()
	hud.free()
