extends "res://tests/test_base.gd"
## #1370: o relógio das formas na mão de quem joga: o mostrador e a silhueta seguem a roda, a troca bate, o fim avisa e quem não tem forma não paga.

const FormFeel := preload("res://Scenes/power/form_feel.gd")
const PowerHud := preload("res://Scenes/power/power_hud.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const CreatureMesh := preload("res://Scenes/power/creature_mesh.gd")
const PACK := "res://../../scenarios/packs/doze-vidas/pack.json"

const DT := 1.0 / 60.0


class World extends Node3D:
	var npc_nodes := {}


class Hud extends RefCounted:
	var npc_id := 1


class Host extends RefCounted:
	var world_view := World.new()
	var player_hud := Hud.new()
	var settings := GameSettings.new()


class Play extends Node:
	var view


var host: Host
var play: Play
var view
var feel


func _setup(forms: Array) -> void:
	host = Host.new()
	tree.root.add_child(host.world_view)
	play = Play.new()
	tree.root.add_child(play)
	view = PowerHud.new()
	play.view = view
	play.add_child(view)
	view.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(PACK)).blocks.Presentation)
	for id in forms: # a malha nasce fora do quadro: aqui os passos não esperam por ela
		if view.catalog.forms.has(id):
			CreatureMesh.of(view.catalog.forms[id].creature, true)
	feel = FormFeel.attach(host, play)
	feel.set_process(false)
	var actor := NpcActor.new()
	host.world_view.add_child(actor)
	actor.setup(1, Vector2i(5, 5), 5, ActionLabels.new(), {})
	host.world_view.npc_nodes[1] = actor
	_wear(forms, null, -1.0)


func _wear(forms: Array, id: Variant, left_ms: float) -> void:
	var raw := {"energy": 50, "energyMax": 100, "powers": [], "formId": id,
		"forms": forms.map(func(f: String) -> Dictionary: return {"id": f, "known": true, "active": f == id, "usable": f != id, "readyInMs": 0})}
	if left_ms >= 0.0:
		raw.formEndsInMs = left_ms
	view.set_view(raw)
	view.set_process(false)


func _run(seconds: float) -> void:
	for _i in int(seconds / DT):
		feel.step(DT)


func _end() -> void:
	play.free()
	host.world_view.free()


func test_the_dial_follows_the_wheel_and_shows_who_you_would_be() -> void:
	_setup(["barro-antigo", "asa-de-ardosia", "sussurro"])
	_run(0.5)
	check(feel.dial == null, "sem roda aberta, nada nasce")
	view.open_wheel()
	view.wheel_pick = 1
	_run(0.3)
	check(feel.dial.visible and feel.ghost.visible, "o mostrador e a silhueta")
	eq(feel.clicks, 1, "um clique por casa, não por quadro")
	var big: float = feel.ghost.scale.x
	var first: String = feel.shown_form
	view.wheel_pick = 2
	_run(0.3)
	eq(feel.clicks, 2, "outra casa, outro clique")
	check(feel.shown_form != first and feel.ghost.scale.x < big * 0.5, "o miúdo aparece miúdo ao lado do gigante")
	view.close_wheel(false)
	_run(0.6)
	check(not feel.dial.visible, "a roda fecha e o pulso apaga")
	_end()


func test_every_form_of_the_pack_has_its_own_silhouette() -> void:
	var catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(PACK)).blocks.Presentation)
	var ids: Array = catalog.forms.keys()
	_setup(ids)
	view.open_wheel()
	var seen := {}
	for i in ids.size():
		view.wheel_page = i / PowerHud.PAGE
		view.wheel_pick = i % PowerHud.PAGE
		_run(0.1)
		eq(feel._marks.instance_count, view.wheel_entries().size(), "uma marca por casa da página")
		var parts := []
		for node: Node3D in feel.ghost.get_children():
			parts.append([node.mesh.get_rid(), node.position])
		seen[hash([parts, feel.ghost.scale])] = true
	eq(seen.size(), ids.size(), "nenhuma forma repete a figura de outra")
	_end()


func test_the_change_beats_and_the_end_warns_faster_and_faster() -> void:
	var forms := ["barro-antigo", "vento-fino"]
	_setup(forms)
	_run(0.1)
	eq(feel.beats, 0, "entrar na cena não bate")
	_wear(forms, "barro-antigo", 60000.0)
	_run(0.1)
	eq(feel.beats, 1, "a troca bate")
	eq(feel.warns, 0, "ainda há tempo")
	_wear(forms, "barro-antigo", 10000.0)
	_run(3.0)
	var slow: int = feel.warns
	check(feel.edge.visible and slow in [3, 4], "uma batida por segundo")
	_wear(forms, "barro-antigo", 3000.0)
	_run(3.0)
	check(feel.warns - slow >= 8, "e no fim, depressa")
	_wear(forms, null, -1.0)
	_run(0.1)
	eq(feel.beats, 2, "a volta também bate")
	check(not feel.edge.visible, "e a borda some")
	_end()


func test_the_warning_is_in_the_time_of_who_plays() -> void:
	_setup(["barro-antigo", "vento-fino"])
	view.rate = 60.0
	_wear(["barro-antigo", "vento-fino"], "barro-antigo", 180000.0)
	_run(0.05)
	eq(feel.left_s, 3.0, "três minutos do mundo a 60× são três segundos aqui")
	_end()


func test_who_has_no_forms_pays_nothing() -> void:
	_setup([])
	view.wheel_open = true
	feel._process(DT)
	eq(feel.get_child_count(), 0, "nenhum nó")
	_end()


func test_a_stopped_world_ends_nothing() -> void:
	_setup(["barro-antigo", "vento-fino"])
	_wear(["barro-antigo", "vento-fino"], "barro-antigo", 5000.0)
	_run(0.05)
	var heard: int = feel.warns
	NpcActor.frozen = true
	_run(3.0)
	NpcActor.frozen = false
	eq(feel.warns, heard, "com o mundo parado, nada avisa")
	check(not feel.edge.visible, "e a borda some")
	_end()


func test_without_flashes_the_edge_is_steady() -> void:
	_setup(["barro-antigo", "vento-fino"])
	host.settings.reduce_flash = true
	_wear(["barro-antigo", "vento-fino"], "barro-antigo", 3000.0)
	_run(0.05)
	var seen := {}
	for _i in 60:
		feel.step(DT)
		seen[snappedf(feel.edge.modulate.a, 0.001)] = true
	eq(seen.size(), 1, "a borda avisa sem piscar")
	_end()


func test_another_person_is_not_a_change() -> void:
	var forms := ["barro-antigo", "vento-fino"]
	_setup(forms)
	_wear(forms, "barro-antigo", 60000.0)
	_run(0.1)
	var beats: int = feel.beats
	host.world_view.npc_nodes[2] = host.world_view.npc_nodes[1]
	host.player_hud.npc_id = 2
	_wear(forms, "vento-fino", 60000.0)
	_run(0.1)
	eq(feel.beats, beats, "passar a viver outra pessoa não bate")
	_end()


func test_who_loses_the_forms_loses_the_warning() -> void:
	_setup(["barro-antigo", "vento-fino"])
	_wear(["barro-antigo", "vento-fino"], "barro-antigo", 5000.0)
	feel._process(DT)
	check(feel.edge.visible, "avisa enquanto tem")
	_wear([], null, -1.0)
	feel._process(DT)
	check(not feel.edge.visible, "sem formas, some")
	_end()


func test_a_form_without_a_look_still_shows_a_person() -> void:
	_setup(["forma-sem-figura", "vento-fino"])
	view.open_wheel()
	view.wheel_pick = 0
	_run(0.3)
	check(feel.ghost.visible and feel.ghost.get_child_count() > 0, "a silhueta de sempre, sem erro")
	_end()
