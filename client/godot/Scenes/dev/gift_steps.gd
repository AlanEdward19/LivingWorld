extends RefCounted
## #1368 (só com --steps): dar e tirar poder pela tela, como o jogador faria.
##   gift:me · gift:mate · gift:mate,take   abre a janela pelo menu de quem joga, ou pela ficha de quem mora junto (ou da primeira pessoa à vista)
##   gift:pick,<id>[,<origem>]     põe o poder à vista · gift:send  confirma e imprime o que a janela disse
##   gift:mark,<id>                marca (ou desmarca) um poder sem trocar o que está à vista
##   gift:new,<nome>               abre o editor e dá o nome · gift:keep  conclui · gift:close  fecha
##   gift:open  abre o editor · gift:do,<passo>,<valor>  um passo do criador de poderes (`power_maker_steps.gd`)
##   gift:hold,<ação> · gift:stop  segura a tecla que as preferências dão à ação (jump, descend, forward…); solta todas
##   gift:fire,<id>,<nome>         usa o poder e guarda em LW_REEL_DIR um quadro a cada três, por dois segundos: o disparo dura menos que um passo
##   creatorpower:<id>[,<origem>]  na etapa Poderes do criador de personagem, escolhe (ou desfaz) o poder

const PowerWire := preload("res://Scenes/power/power_wire.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")


static func _press(code: int, down: bool) -> void:
	var event := InputEventKey.new()
	event.keycode = code as Key
	event.physical_keycode = code as Key
	event.pressed = down
	Input.parse_input_event(event)


static func run(app: Node, name: String, arg: String) -> void:
	var a := arg.split(",")
	if name == "creatorpower":
		var shelf = app.creator.designer.powers
		if shelf.pick(a[0], a[1] if a.size() > 1 else ""):
			shelf.press()
		else:
			push_error("creatorpower: sem o poder %s" % a[0])
		return
	if name == "creatorlevel": # #1435: o domínio do poder à vista: `creatorlevel:mestre`
		var pick = app.creator.designer.powers.level_pick
		for i in pick.item_count:
			if String(pick.get_item_metadata(i)) == a[0]:
				pick.select(i)
				pick.item_selected.emit(i)
		return
	match a[0]:
		"me":
			await app.player_menu.choose("powers")
		"mate":
			var who: int = int(app.player_hud.housemates[0].id) if not app.player_hud.housemates.is_empty() else int(app.world_view.npc_nodes.keys().filter(func(id): return id != app.player_hud.npc_id)[0])
			await app.select_npc(who)
			await app.inspector.choose("take_power" if a.size() > 1 else "give_power")
		"pick":
			if not app.power_gift.catalog.pick(a[1], a[2] if a.size() > 2 else ""):
				push_error("gift: sem o poder %s na lista" % a[1])
		"mark":
			var marked = app.power_gift.catalog
			marked.toggle(marked.entries.filter(func(p): return String(p.id) == a[1]).front())
		"send":
			await app.power_gift._send(app.power_gift.catalog.power(), app.power_gift.catalog.origin())
			print("gift: ", app.power_gift.status.text)
		"new":
			var catalog = app.power_gift.catalog
			await catalog.open_editor()
			catalog.editor.powers[0].Id = a[1]
			catalog.editor.select(0)
			while catalog.editor.error == "conferindo":
				await app.get_tree().process_frame
			print("gift: editor ", catalog.editor.status.text)
		"open": # abre o editor e o deixa como está
			await app.power_gift.catalog.open_editor()
		"do": # #1440: `gift:do,<passo>,<valor>`
			await preload("res://Scenes/dev/power_maker_steps.gd").run(app.power_gift.catalog.editor, a[1], ",".join(a.slice(2)))
		"keep":
			await app.power_gift.catalog._keep(app.power_gift.catalog.editor.powers)
			print("gift: criado ", app.power_gift.catalog.power().get("name"))
		"run": # `gift:run,<s>[,<graus>]` vira o olhar, corre segurando a tecla de correr das preferências e imprime quanto andou
			var hud = app.player_hud
			var from: Vector3 = app.world_view.npc_nodes[hud.npc_id].global_position
			if a.size() > 2:
				app.rig.yaw += deg_to_rad(float(a[2]))
			_press(PlayPrefs.code("forward"), true)
			_press(PlayPrefs.code("run"), true)
			await app.get_tree().create_timer(float(a[1]) if a.size() > 1 else 1.0).timeout
			print("gift: correu %.0f m, a %.0f m/s" % [app.world_view.npc_nodes[hud.npc_id].global_position.distance_to(from), hud.run_mps])
		"fire":
			var use := func() -> void: print("gift: ", await PowerWire.game_use(app, a[1]))
			use.call()
			var shots: Array[Image] = []
			for i in 120:
				await RenderingServer.frame_post_draw
				if i % 3 == 0:
					shots.append(app.get_viewport().get_texture().get_image())
			for i in shots.size():
				shots[i].save_png(OS.get_environment("LW_REEL_DIR").path_join("%s-%02d.png" % [a[2], i]))
		"where": # onde estão o corpo e a câmera
			var body: Node3D = app.world_view.npc_nodes[app.player_hud.npc_id]
			var cam: Camera3D = app.get_viewport().get_camera_3d()
			print("gift: corpo %s visível=%s câmera %s frente %s na_tela=%s" % [body.global_position, body.is_visible_in_tree(), cam.global_position, -cam.global_basis.z, cam.is_position_in_frustum(body.global_position)])
			var skin = body.skin
			var pw = body.power
			print("gift: pele fig=%s vis=%s nível=%s tímida=%s borrado=%s longe=%s bolha=%s 1ªp=%s | " % [skin != null and skin.fig != null, skin != null and skin.visible, skin.level if skin != null else null, skin._shy if skin != null else null, body.blurred, body.far_lod, body.bubble, body._first_person],
				[pw.pose, pw.lift, pw.carry, pw.drawn_at(), cam.is_position_in_frustum(pw.drawn_at())] if pw != null else [], " ", [skin.fig.rig.hip, skin.fig.mesh_node.custom_aabb, skin.fig.global_position, skin.fig.mesh_node.is_visible_in_tree(), skin.fig.mesh_node.transparency, skin.fig.mesh_node.layers] if skin != null and skin.fig != null else [])
		"hold":
			_press(PlayPrefs.code(a[1]), true)
		"stop":
			for action in ["forward", "run", "jump", "descend"]:
				_press(PlayPrefs.code(action), false)
		"close":
			app.power_gift.close()
		_:
			push_error("gift: passo desconhecido " + arg)
