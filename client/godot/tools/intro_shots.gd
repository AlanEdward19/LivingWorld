extends SceneTree
## #1374: fotografa a introdução em instantes dados, para conferir o desenho sem assistir (precisa de janela ou do xvfb):
##   bash scripts/godot-dev.sh --path client/godot --script tools/intro_shots.gd -- <pasta> [segundos...]

const Film := preload("res://Scenes/intro/intro_film.gd")


func _initialize() -> void:
	var args := OS.get_cmdline_user_args()
	if args.is_empty():
		printerr("intro_shots: falta a pasta")
		quit(2)
		return
	var film := Film.new()
	root.add_child(film)
	var moments: Array = Array(args.slice(1)).map(func(a): return float(a)) if args.size() > 1 else range(int(Film.LENGTH) + 1)
	for moment in moments:
		film.at = moment
		await process_frame
		await RenderingServer.frame_post_draw
		root.get_texture().get_image().save_png(args[0].path_join("intro-%05.2f.png" % moment))
	quit()
