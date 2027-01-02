extends "res://tests/test_base.gd"
## #1504: o E fala de quem está sob a mira (e não de quem está mais perto do corpo), o clique escolhe, a roda é do zoom e o móvel atrás da parede não é alvo.

const AimPick := preload("res://Scenes/aim_pick.gd")
const Grid := preload("res://Scenes/grid.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const WheelTurn := preload("res://Scenes/wheel_turn.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const Menu := preload("res://tests/test_player_menu_1189.gd")


static func _screen(gaps: Dictionary) -> Callable:
	return func(key: Variant) -> Dictionary:
		var id: String = key if key is String else "%s:%d" % [key.kind, int(key.id)]
		return {"gap": gaps[id][0], "depth": gaps[id][1]} if gaps.has(id) else {}


func test_only_what_is_under_the_crosshair_is_picked() -> void:
	var aim := AimPick.new()
	eq(aim.pick(["person:1", "person:2"], _screen({"person:1": [40.0, 5.0], "person:2": [0.0, 8.0]})), "person:2", "sob a mira, mesmo mais longe")
	eq(aim.pick(["person:1", "person:2"], _screen({"person:1": [0.0, 5.0], "person:2": [0.0, 8.0]})), "person:1", "um atrás do outro: o da frente")
	eq(aim.pick(["person:1"], _screen({"person:1": [20.0, 5.0]})), "person:1", "gente parada não pisca: a folga de quem já estava")
	eq(AimPick.new().pick(["person:1", "object:2"], _screen({"person:1": [60.0, 5.0], "object:2": [30.0, 8.0]})), "", "nada sob a mira, nada escolhido")


func test_the_clicked_one_stays_until_out_of_reach_or_another_is_aimed() -> void:
	var aim := AimPick.new()
	var keys := ["person:1", "person:2", "person:3"]
	var under_two := _screen({"person:1": [50.0, 5.0], "person:2": [0.0, 8.0], "person:3": [90.0, 6.0]})
	aim.choose("person:1", keys, under_two)
	eq(aim.pick(keys, under_two), "person:1", "a mira parada onde estava não desfaz o clique")
	eq(aim.pick(keys, _screen({"person:1": [50.0, 5.0], "person:2": [40.0, 8.0], "person:3": [0.0, 6.0]})), "person:3", "mirou outra pessoa")
	aim.choose("person:1", keys, under_two)
	eq(aim.pick(["person:2", "person:3"], under_two), "person:2", "saiu do alcance")


func test_the_focus_leads_the_menu_even_in_a_crowd() -> void:
	var offers: Array = [{"kind": "object", "id": 9, "x": 3, "y": 2}]
	var all: Array = [{"kind": "object", "id": 9, "verb": "use", "text": "Mesa"}]
	for i in 5:
		offers.append({"kind": "person", "id": i, "x": 2 + i, "y": 2})
		all.append({"kind": "person", "id": i, "verb": "talk", "text": "Conversar %d" % i})
	var at := Vector2(2.5, 2.5)
	var strong := PlayerFrame.game_entries(all, offers, at, Vector2.ZERO, {"id": 4})
	eq(strong.filter(func(e): return e.kind == "person")[0].id, 4, "a mirada entra mesmo numa multidão, e é a primeira das pessoas")


func test_the_hint_names_the_person_under_the_crosshair() -> void:
	var made := await Menu.new().play_on(tree)
	var hud = made[0].player_hud
	hud.fine = Vector2(5.5, 5.5)
	hud.building_id = -1
	hud.aim_look = func() -> Vector2: return Vector2.ZERO
	hud.far_name = func() -> String: return ""
	hud.target_screen = _screen({"person:71": [80.0, 4.0], "person:72": [0.0, 6.0]})
	hud.set_reach_hint([{"kind": "person", "id": 71, "label": "Perto", "verbs": ["talk"], "x": 5, "y": 5}, {"kind": "person", "id": 72, "label": "Mirada", "verbs": ["talk"], "x": 6, "y": 5}])
	check(hud.reach_hint.text.contains("Mirada"), "o E fala da mirada: " + hud.reach_hint.text)
	check(hud.choose_target("person", 71), "o clique escolhe quem está ao alcance")
	check(hud.reach_hint.text.contains("Perto"), "e a dica passa a ela: " + hud.reach_hint.text)
	check(not hud.choose_target("person", 99), "quem não está ao alcance não")
	hud.manual_aim = AimPick.new()
	hud.target_screen = _screen({"person:71": [80.0, 4.0], "person:72": [90.0, 6.0]})
	hud.set_reach_hint(hud._hint_from)
	eq(hud.reach_hint.text, "", "nada sob a mira, nada no E")
	hud.far_name = func() -> String: return "Longe da Silva"
	hud.set_reach_hint(hud._hint_from)
	check(hud.reach_hint.text.contains("Longe da Silva · "), "o que se mira longe diz o nome: " + hud.reach_hint.text)
	made[0].queue_free()
	await tree.process_frame


func test_a_lone_body_with_nothing_aimed_has_no_hint_and_no_ring() -> void:
	var made := await Menu.new().play_on(tree)
	var hud = made[0].player_hud
	hud.fine = Vector2(5.5, 5.5)
	hud.far_name = func() -> String: return ""
	var shown := [""]
	hud.target_changed.connect(func(kind: String, _id: int, _cell: Vector2): shown[0] = kind)
	hud.target_screen = func(_offer: Dictionary) -> Dictionary: return {"gap": 0.0, "depth": 1.0} # até com a mira em cima do próprio corpo
	var own: Array = [{"kind": "life", "id": hud.npc_id, "verbs": ["ask"], "x": 5, "y": 5, "uses": [{"id": "date", "name": "Pedir em namoro"}]},
		{"kind": "will", "id": hud.npc_id, "verbs": ["on"], "x": 5, "y": 5}, {"kind": "person", "id": hud.npc_id, "label": "Eu", "verbs": ["talk"], "x": 5, "y": 5}]
	hud.set_reach_hint(own)
	eq([hud.reach_hint.text, shown[0]], ["", ""], "nada na mira: sem dica e sem anel")
	eq(hud.aimed_key(own), "", "o próprio corpo nunca é alvo")
	made[0].queue_free()
	await tree.process_frame


func test_a_piece_behind_a_wall_is_not_a_target() -> void:
	var seen := PlayerHud.in_sight([{"kind": "object", "id": 1, "behind": true}, {"kind": "object", "id": 2}, {"kind": "door", "id": 3}])
	eq(seen.map(func(o): return o.id), [2, 3])


func test_the_wheel_zooms_and_with_shift_sets_the_effort_even_standing_still() -> void:
	var wheel := WheelTurn.new()
	wheel.run_held = func() -> bool: return false
	var paces := [0]
	wheel.super_turn = func(clicks: int) -> void: paces[0] += clicks
	var up := InputEventMouseButton.new()
	up.button_index = MOUSE_BUTTON_WHEEL_UP
	up.pressed = true
	check(not wheel.input(up), "a roda sozinha é da câmera")
	up.shift_pressed = true
	check(wheel.input(up), "com Shift é o esforço, mesmo parado e sem correr ainda")
	up.shift_pressed = false
	check(not wheel.input(up), "sem Shift, zoom")
	wheel.run_held = func() -> bool: return true
	check(wheel.input(up), "a tecla de correr que o jogador escolheu vale como o Shift")
	eq(paces[0], 2)
	paces[0] = 1
	eq(paces[0], 1)
	eq(PlayPrefs.fill("{zoom}"), "roda do mouse")


func test_using_a_piece_does_not_take_the_camera_and_the_mouse_frees_a_conversation() -> void:
	var made := await Menu.new().play_on(tree)
	var app = made[0]
	app._frame_scene("use:sleep")
	check(not app.rig.scene_framing, "usar um móvel não inclina nem desliza a câmera")
	app.rig.set_scene_framing(true)
	app.rig.free_frame()
	app.rig.set_scene_framing(true)
	check(not app.rig.scene_framing, "mexeu o mouse: o quadro não volta sozinho")
	app.rig.set_scene_framing(false)
	app.rig.set_scene_framing(true)
	check(app.rig.scene_framing, "o quadro seguinte vale de novo")
	app.queue_free()
	await tree.process_frame


## A oferta do elevador, da porta e da escada só dá a célula: olhando reto, na altura dos olhos, a mira tem de pegá-los.
func test_looking_straight_ahead_picks_the_lift_the_door_and_the_stairs() -> void:
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	camera.current = true
	camera.position = Vector3(0.5, Grid.units(1.62), 3.0)
	await tree.process_frame
	var aim := camera.get_viewport().get_visible_rect().size * 0.5
	var gap := func(kind: String) -> float:
		return AimPick.box_on_screen(AABB(Vector3.ZERO, Vector3(1.0, Grid.units(AimPick.tall_of(kind)), 1.0)), camera, aim).gap
	for kind: String in ["elevator", "door", "stairs"]:
		eq(gap.call(kind), 0.0, kind)
	check(gap.call("stall") > AimPick.SLACK_PX, "o balcão continua baixo: a mira passa por cima dele")
	camera.queue_free()
