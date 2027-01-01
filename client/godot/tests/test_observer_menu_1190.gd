extends "res://tests/test_base.gd"
## #1190: a tela de quem observa: no máximo cinco controles na barra e dois botões na ficha, e tudo o que os botões antigos faziam
## continua ao alcance do mouse, do teclado e do controle.

const T := preload("res://tests/test_inspector.gd")
const Fx := preload("res://tests/fixtures.gd")
const Registry := preload("res://Store/entity_registry.gd")
const ActionMenu := preload("res://Scenes/action_menu.gd")
const Panels := preload("res://Scenes/panels.gd")
const Grid := preload("res://Scenes/grid.gd")
const Underground := preload("res://Scenes/underground.gd")
const ReliefTest := preload("res://tests/test_relief.gd")

const SCENE_LAYERS := ["xray", "plan", "heat", "labels", "minimap"]


func _press(app: Node, code: Key) -> void:
	for down in [true, false]:
		app._unhandled_input(_event(code, false, down))


func _pad(app: Node, index: JoyButton) -> void:
	for down in [true, false]:
		app._unhandled_input(_event(index, true, down))


func _event(code: int, pad: bool, down: bool) -> InputEvent:
	var event: InputEvent = InputEventJoypadButton.new() if pad else InputEventKey.new()
	event.set("button_index" if pad else "keycode", code)
	event.pressed = down
	return event


## #1308: segurar faz a segunda ação da tecla.
func _hold(app: Node, code: int, pad := false) -> void:
	app._unhandled_input(_event(code, pad, true))
	await tree.create_timer(0.35).timeout
	app._unhandled_input(_event(code, pad, false))


func _buttons(root: Node) -> Array:
	return root.find_children("*", "BaseButton", true, false).filter(func(b): return b.is_visible_in_tree())


func test_the_bar_has_at_most_five_controls_and_the_sheet_two_buttons_for_every_kind() -> void:
	var app = await T.make_app(tree, T.transport())
	app.admin_enabled = true
	await app.enter_scope("City", "city-a")
	await tree.process_frame
	check(_buttons(app.top_bar).size() + 1 <= 5, "voltar, o nome do lugar, pausa, velocidade e menu: %s" % str(_buttons(app.top_bar).map(func(b): return b.text)))
	for entity in [Registry.ref(Registry.PERSON, 7), Registry.ref(Registry.BUILDING, 4), Registry.ref(Registry.CITY, "city-a"), Registry.ref(Registry.WORKPLACE, 4),
			Registry.ref(Registry.HOUSEHOLD, 3)]:
		await app.inspect(entity)
		var seen := _buttons(app.inspector)
		check(seen.size() <= 2, "%s: %s" % [entity.kind, str(seen.map(func(b): return b.text))])
		check(app.inspector.main_button.visible and app.inspector.main_button.text != "", "%s tem uma ação principal" % entity.kind)
	app.queue_free()


## Cada botão que saiu da barra e do canto, pelo id do menu: some um, o teste cai.
func test_everything_the_old_bar_did_is_in_the_menu_and_works() -> void:
	var app = await T.make_app(tree, T.transport())
	app.admin_enabled = true
	app.clock_panel.set_control_enabled(true)
	app.multiverse.offered = true
	await app.enter_scope("City", "city-a")
	var ids := ActionMenu.ids(app.observer_menu.entries())
	for id in ["city", "world", "people", "next_event", "watch", "reports", "newcomer", "spectate", "hour", "year", "time_travel", "sound", "help", "console", "pause"] + SCENE_LAYERS:
		check(id in ids, "o menu tem %s: %s" % [id, ids])

	await app.observer_menu.choose("people")
	eq(app.list_panel.visible, true, "a lista de pessoas abre")
	await app.observer_menu.choose("watch")
	eq(app.director.watching, true, "assistir liga")
	check(ActionMenu.find(app.observer_menu.entries(), "watch").on, "e o menu mostra ligado")
	await app.observer_menu.choose("spectate")
	eq(app.spectating, true, "só assistir")
	await app.observer_menu.choose("spectate")
	eq(app.spectating, false, "e de volta")
	var muted: bool = app.ambience.muted
	await app.observer_menu.choose("sound")
	eq(app.ambience.muted, not muted, "som")
	app.ambience.set_muted(muted)
	await app.observer_menu.choose("help")
	eq(app.first_steps.help.visible, true, "ajuda")
	app.first_steps.close_help()
	await app.observer_menu.choose("console")
	eq(app.admin_window.is_open, true, "console")
	await app.observer_menu.choose("pause")
	eq(app.pause_menu.is_open(), true, "pausa e opções")
	app.pause_menu.close()
	await app.observer_menu.choose("world")
	eq(app.store.kind, "World", "volta ao mapa")
	check(not "world" in ActionMenu.ids(app.observer_menu.entries()), "no mapa não há de onde voltar")
	app.queue_free()


func test_the_advance_items_send_the_same_commands_as_the_old_buttons() -> void:
	var fake = T.transport()
	var app = await T.make_app(tree, fake)
	app.clock_panel.set_control_enabled(true)
	await app.observer_menu.choose("hour")
	await app.observer_menu.choose("year")
	eq([fake.count_calls("POST /simulation/step"), fake.count_calls("POST /simulation/advance-year")], [1, 1], str(fake.calls.slice(-4)))
	app.queue_free()


func test_admin_tools_stay_out_of_the_common_menu() -> void:
	var app = await T.make_app(tree, T.transport())
	app.admin_enabled = false
	app.clock_panel.set_control_enabled(false, "sem admin")
	var ids := ActionMenu.ids(app.observer_menu.entries())
	for id in ["console", "hour", "year"]:
		check(not id in ids, "sem o token, nem se fala em %s" % id)
	app.queue_free()


func test_the_layers_live_in_one_selector_that_shows_what_is_on() -> void:
	var app = await T.make_app(tree, T.transport())
	await app.enter_scope("City", "city-a")
	eq(app.observer_menu.layers().map(func(l): return l.id), SCENE_LAYERS)
	for id in SCENE_LAYERS:
		var before: bool = ActionMenu.find(app.observer_menu.layers(), id).on
		await app.observer_menu.choose(id)
		eq(ActionMenu.find(app.observer_menu.layers(), id).on, not before, "%s alterna e a marca acompanha" % id)
	eq(app.world_view.building_labels.visible, false, "sem os nomes dos lugares")
	var sign_text := Label3D.new()
	sign_text.add_to_group("building_signs")
	app.world_view.add_child(sign_text)
	app.world_view.building_labels.declutter(app.rig.camera)
	eq(sign_text.visible, false, "a placa refeita com os nomes desligados também não aparece")
	await app.observer_menu.choose("labels")
	eq([app.world_view.building_labels.visible, sign_text.visible], [true, true], "ligados de novo")
	app.queue_free()


func test_the_person_sheet_reaches_every_old_action_and_the_links() -> void:
	var app = await T.make_app(tree, T.transport())
	await app._load_names()
	await app.select_npc(7)
	app.npc_panel.has_technologies = true
	var ids := ActionMenu.ids(app.inspector.actions_now())
	for id in ["incarnate", "follow", "talk", "brain", "biography", "trades", "technologies", "close", "link0"]:
		check(id in ids, "a ficha oferece %s: %s" % [id, ids])
	eq(app.inspector.main_button.text, "Jogar com esta pessoa (E)")
	await app.inspector.choose("follow")
	check(app.director.active(), "segue")
	check("unfollow" in ActionMenu.ids(app.inspector.actions_now()), "seguindo, oferece parar")
	await app.inspector.choose("unfollow")
	check(not app.director.active(), "parou")
	await app.inspector.choose("link0")
	eq(app.inspector.current, Registry.ref(Registry.PERSON, 9), "o vínculo abre pela lista também")
	check(await app.inspector.choose("back"), "e dá para voltar")
	eq(app.inspector.current, Registry.ref(Registry.PERSON, 7))
	app.queue_free()


func test_who_only_watches_gets_follow_as_the_main_action() -> void:
	var app = await T.make_app(tree, T.transport())
	await app.select_npc(7)
	app.set_spectating(true)
	eq(app.inspector.main_button.text, "Seguir (E)")
	eq(await app.inspector.choose("incarnate"), false, "encarnar fica apagado, com o motivo")
	app.queue_free()


func test_a_city_seen_from_the_map_can_be_entered_from_its_sheet() -> void:
	var app = await T.make_app(tree, T.transport())
	await app.inspect(Registry.ref(Registry.CITY, "city-a"))
	eq(app.inspector.main_button.text, "Entrar na cidade (E)")
	await app.inspector.run_main()
	eq(app.store.kind, "City", "entra")
	await app.inspect(Registry.ref(Registry.CITY, "city-a"))
	eq(app.inspector.main_button.text, "Crônica (E)", "já dentro dela, a principal é a história")
	for id in ["beliefs", "treasury", "follow"]:
		check(id in ActionMenu.ids(app.inspector.actions_now()), id)
	app.queue_free()


func test_keyboard_and_pad_open_the_menu_and_the_sheet_list_and_leave_no_node_behind() -> void:
	var app = await T.make_app(tree, T.transport())
	await app.select_npc(7)
	var nodes := func() -> int: return app._ui.find_children("*", "PopupMenu", true, false).size()
	var idle: int = nodes.call()
	for opener in [func(): _press(app, KEY_C), func(): _pad(app, JOY_BUTTON_LEFT_SHOULDER)]:
		opener.call()
		eq(app.observer_menu.is_open(), true, "abre o menu")
		check(app.observer_menu.popup.get_focused_item() >= 0, "já com um item em foco")
		check(nodes.call() > idle, "a lista só existe aberta")
		app.observer_menu.popup.hide()
		await tree.process_frame
		eq(nodes.call(), idle, "fechada, nenhum nó")
	for opener in [func(): await _hold(app, KEY_E), func(): await _hold(app, JOY_BUTTON_X, true)]:
		await opener.call()
		check(app.inspector.more_popup != null and app.inspector.more_popup.visible, "abre o Mais")
		app.inspector.more_popup.hide()
		await tree.process_frame
	eq(nodes.call(), idle, "e o Mais também some")
	app.queue_free()


func test_enter_and_the_pad_run_the_main_action_and_esc_closes_the_sheet_before_the_pause() -> void:
	var fake = T.transport()
	fake.on("GET /visual/subscribe?scope=Interior", {"status": 200, "body": T.interior_body()})
	var app = await T.make_app(tree, fake)
	await app.enter_scope("City", "city-a")
	for go in [func(): _press(app, KEY_E), func(): _pad(app, JOY_BUTTON_X)]:
		await app.inspect(Registry.ref(Registry.BUILDING, 4))
		go.call()
		check(await wait_until(func() -> bool: return app.stage.active), "a ação principal do prédio é entrar")
		await app.exit_building()
		await tree.process_frame
	await app.select_npc(7)
	app.selection.pick(Vector2(-4000, -4000), false)
	eq(app.inspector.is_open(), false, "o clique no vazio fecha a ficha")
	await app.select_npc(7)
	_press(app, KEY_ESCAPE)
	eq([app.inspector.is_open(), app.pause_menu.is_open()], [false, false], "Esc fecha a ficha")
	_press(app, KEY_ESCAPE)
	eq(app.pause_menu.is_open(), true, "e só então abre a pausa")
	app.pause_menu.close()
	app.queue_free()


## O menu inteiro cabe na janela menor, aberto do botão que fica no canto da tela.
func test_the_open_menu_fits_in_1280x720() -> void:
	var app = await T.make_app(tree, T.transport())
	app.admin_enabled = true
	app.multiverse.offered = true
	await app.enter_scope("City", "city-a")
	app.observer_menu.open()
	await tree.process_frame
	var popup: PopupMenu = app.observer_menu.popup
	var view: Vector2 = app.menu_button.get_viewport_rect().size
	check(popup.position.x >= 0 and popup.position.x + popup.size.x <= view.x, "na largura: %s em %s" % [Rect2i(popup.position, popup.size), view])
	check(popup.size.y + app.menu_button.get_global_rect().end.y < 720.0, "na altura de 720: %d px" % popup.size.y)
	popup.hide()
	app.queue_free()


func test_the_sheet_says_why_only_when_the_engine_said_it() -> void:
	var trace := func(winner: int, pressures: Array) -> Dictionary:
		return {"currentAction": 0, "cognitionTrace": [{"atMs": 0, "trace": {"winner": winner, "topPressures": pressures}}]}
	var food := {"kind": "AcquireFood", "intensity": 80.0, "factors": ["Hunger", "Provision"]}
	var odd := {"kind": "Baseline", "intensity": 200.0, "factors": ["Baseline"]}
	var why := func(npc: Dictionary) -> String: return Panels.NpcDetailPanel.why_of(npc)
	eq(why.call(trace.call(0, [food, {"kind": "SeekRest", "intensity": 20.0, "factors": ["Sleep"]}])), "Porque está com fome", "o termo que mais pesou")
	eq(why.call(trace.call(0, [odd, food])), "Porque está com fome", "o que não se explica em palavras não vira nome técnico")
	eq(why.call(trace.call(2, [food])), "", "rastro de outra ação não explica a de agora")
	eq(why.call({"currentAction": 0, "cognitionTrace": []}), "", "sem rastro, nada")
	eq(why.call({"currentAction": 9, "thought": "Esperando a loja abrir", "cognitionTrace": []}), "Esperando a loja abrir", "sem rastro, o que o motor diz por extenso")
	eq(why.call({"currentAction": 9, "thought": null}), "")
	eq(why.call({"currentAction": 0, "thought": "Só tem sede: parou para beber", "cognitionTrace": []}), "Só tem sede: parou para beber", "#1198: quem segue a rotina também tem o motivo na ficha")


func test_a_refresh_of_the_open_sheet_builds_nothing() -> void:
	var app = await T.make_app(tree, T.transport())
	await app.select_npc(7)
	var before: int = app.inspector.find_children("*", "", true, false).size()
	for i in 5:
		await app.inspector.refresh(true)
	eq(app.inspector.find_children("*", "", true, false).size(), before, "a ficha aberta não cria nós ao se atualizar")
	app.queue_free()


## #308: o corte do chão (U) e a gruta (G) estão no menu, com a tecla ao lado, só em mundo com relevo; o controle abre pelo menu e sai com B.
func test_what_is_below_the_ground_is_in_the_menu_only_where_there_is_relief() -> void:
	old_keys()
	var flat = await T.make_app(tree, T.transport())
	var ids := ActionMenu.ids(flat.observer_menu.entries())
	check(not "section" in ids and not "cave" in ids, "mundo plano: nada disso no menu")
	flat.queue_free()
	await tree.process_frame

	var relief := ReliefTest.new()
	relief.tree = tree
	var app = await relief._hilly_app()
	check(await wait_until(func(): return Grid.hilly() and app.world_view.mines.caves.size() == 1), "o relevo e a gruta chegaram")
	var keys := {}
	for entry in app.observer_menu.entries():
		if entry.has("key"):
			keys[entry.id] = entry.key
	eq([keys.get("section"), keys.get("cave")], [KEY_U, KEY_G], "as duas, com a tecla ao lado")
	await app.observer_menu.choose("section")
	eq(app.underground.state, Underground.SECTION, "o corte abre")
	check(app.observer_menu.entries().any(func(e): return e.get("id") == "section" and e.on), "e o menu marca que está aberto")
	_pad(app, JOY_BUTTON_START)
	eq([app.underground.is_open(), app.pause_menu.is_open()], [false, false], "o controle sai do corte sem abrir a pausa")
	await app.observer_menu.choose("cave")
	eq(app.underground.state, Underground.CAVE, "a gruta abre")
	await app.observer_menu.choose("cave")
	eq(app.underground.is_open(), false, "e a mesma entrada sai dela")
	app.world_view.mines.show_caves([])
	check(not "cave" in ActionMenu.ids(app.observer_menu.entries()), "relevo sem gruta conhecida: só o corte")
	app.queue_free()
	await tree.process_frame
	Grid.clear_hills()
