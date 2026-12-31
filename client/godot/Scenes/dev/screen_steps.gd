extends RefCounted
## #1442: as telas do jogo em vários tamanhos de janela, numa execução só (`--steps "…;screens:<pasta>,<rótulo>[,tela+tela…]"`), e o que
## cada uma põe para fora da janela. As imagens saem na resolução da janela: é delas que se mede a nitidez.

const SIZES: Array[Vector2i] = [Vector2i(1920, 1080), Vector2i(2560, 1440), Vector2i(3840, 2160), Vector2i(3440, 1440), Vector2i(5120, 1440), Vector2i(1024, 600)]
const SCREENS: Array[String] = ["jogo", "pausa", "opcoes", "graficos", "pessoa", "ajuda", "poderes", "mapa", "observacao", "planeta"]


static func run(app, arg: String) -> void:
	var parts := arg.split(",")
	var wanted: Array = Array(parts[2].split("+")) if parts.size() > 2 and parts[2] != "" else SCREENS
	var sizes: Array = SIZES if parts.size() < 4 else Array(parts[3].split("+")).map(func(s: String) -> Vector2i: return Vector2i(int(s.get_slice("x", 0)), int(s.get_slice("x", 1))))
	for screen: String in wanted:
		await _open(app, screen)
		for size: Vector2i in sizes:
			await shot(app.get_tree(), "%s/%s-%s-%dx%d.png" % [parts[0], parts[1], screen, size.x, size.y], size)
		await _close(app, screen)


static func shot(tree: SceneTree, path: String, size: Vector2i) -> void:
	DisplayServer.window_set_size(size)
	for i in 3:
		await tree.process_frame
	await tree.create_timer(0.6).timeout
	await RenderingServer.frame_post_draw
	var image := tree.root.get_texture().get_image()
	image.save_png(path)
	if tree.root.has_meta("lw_space_image"):
		print("espaço: ", tree.root.get_meta("lw_space_image"))
	print("tela: %s imagem=%s interface=%s escala=%.3f 3d=%.2f fora=%s" % [path.get_file(), image.get_size(), tree.root.get_visible_rect().size,
		tree.root.get_final_transform().get_scale().x, tree.root.scaling_3d_scale, outside(tree.root)])


## Os botões à vista que passam da borda da janela (fora de uma lista que rola): [texto…].
static func outside(root: Window) -> Array:
	var view := root.get_visible_rect().grow(1.0)
	var out: Array = []
	for button: BaseButton in root.find_children("*", "BaseButton", true, false):
		if button.is_visible_in_tree() and not view.encloses(button.get_global_rect()) and not _scrolls(button):
			out.append(button.get("text") if button.get("text") != null else String(button.name))
	return out


static func _scrolls(node: Node) -> bool:
	while node != null:
		if node is ScrollContainer:
			return true
		node = node.get_parent()
	return false


static func _open(app, screen: String) -> void:
	match screen:
		"pausa":
			await app.pause_menu.open()
		"opcoes", "graficos":
			await app.pause_menu.open()
			app.pause_menu.show_options()
			app.pause_menu.options.show_tab(1 if screen == "graficos" else 0)
		"pessoa":
			app.player_hud.toggle_tab("goals")
		"ajuda":
			app.first_steps.open_help()
		"poderes":
			await app.open_powers(app.player_hud.npc_id, app.player_hud.npc_name)
		"observacao":
			if app.player_hud.is_active:
				await app.player_hud.logout()
			await app.get_tree().create_timer(3.0).timeout
		"mapa":
			if app.player_hud.is_active:
				await app.player_hud.logout()
			await app.enter_scope("World", "")
			await app.get_tree().create_timer(3.0).timeout
		"planeta":
			await load("res://Scenes/cosmos/cosmos_steps.gd").run(app, "planeta")
	await app.get_tree().create_timer(1.0).timeout


static func _close(app, screen: String) -> void:
	match screen:
		"pausa", "opcoes", "graficos":
			await app.pause_menu.close()
		"pessoa":
			app.player_hud.toggle_tab("goals")
		"ajuda":
			app.first_steps.close_help()
		"poderes":
			app.power_gift.close()
		"planeta":
			await load("res://Scenes/cosmos/cosmos_steps.gd").run(app, "casa")
