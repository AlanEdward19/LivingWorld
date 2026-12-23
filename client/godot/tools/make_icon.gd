extends SceneTree
## #510: gera icon/icon.ico, icon/icon.icns e icon/splash.png a partir dos SVGs (tools/app_icon.gd). Rode por `bash scripts/make-icon.sh`.
## Argumentos depois de `--`: `--out <pasta>` grava lá em vez de res://icon; `--preview <pasta>` grava também um PNG por tamanho.

const AppIcon := preload("res://tools/app_icon.gd")


func _init() -> void:
	var out := ProjectSettings.globalize_path(AppIcon.DIR)
	var preview := ""
	var args := OS.get_cmdline_user_args()
	for i in args.size() - 1:
		match args[i]:
			"--out": out = args[i + 1]
			"--preview": preview = args[i + 1]
	DirAccess.make_dir_recursive_absolute(out)
	var code := 0
	code |= _write(out.path_join(AppIcon.ICO.get_file()), AppIcon.build_ico())
	code |= _write(out.path_join(AppIcon.ICNS.get_file()), AppIcon.build_icns())
	code |= _write(out.path_join(AppIcon.SPLASH.get_file()), AppIcon.render(AppIcon.SPLASH_SIDE).save_png_to_buffer())
	if preview != "":
		DirAccess.make_dir_recursive_absolute(preview)
		for size in [16, 24, 32, 48, 64, 128, 256, 512, 1024]:
			AppIcon.render(size).save_png(preview.path_join("icon-%d.png" % size))
	quit(code)


func _write(path: String, bytes: PackedByteArray) -> int:
	var file := FileAccess.open(path, FileAccess.WRITE)
	if file == null:
		printerr("make_icon: não deu para gravar %s" % path)
		return 1
	file.store_buffer(bytes)
	file.close()
	print("make_icon: %s (%d bytes)" % [path, bytes.size()])
	return 0
