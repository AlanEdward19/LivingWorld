extends "res://tests/test_base.gd"
## #510: o ícone do jogo. O .ico e o .icns versionados têm todos os tamanhos, são PNGs válidos do lado certo e batem com o
## SVG (se alguém muda o SVG e não roda `bash scripts/make-icon.sh`, falha aqui); o projeto usa o ícone na janela; e mesmo
## em 16 px as portas uma dentro da outra ainda aparecem. Os caminhos dos presets: scripts/test-package.sh.

const AppIcon := preload("res://tools/app_icon.gd")

## Diferença máxima de canal aceita entre o arquivo versionado e o SVG rasterizado agora (outra CPU pode arredondar
## diferente o antisserrilhado). Mudança de desenho passa de 100 em algum pixel.
const TOLERANCE := 24


func _close_enough(stored: Image, side: int, what: String) -> void:
	var fresh := AppIcon.render(side)
	if stored.get_data() == fresh.get_data():
		return
	var diff := AppIcon.max_channel_diff(stored, fresh)
	check(diff <= TOLERANCE, "%s (%d px) não bate com o SVG (diferença %d): rode bash scripts/make-icon.sh" % [what, side, diff])


func test_the_ico_has_every_windows_size_and_matches_the_svg() -> void:
	var images := AppIcon.read_ico(FileAccess.get_file_as_bytes(AppIcon.ICO))
	eq(images.keys().size(), AppIcon.ICO_SIZES.size(), "um PNG por tamanho no .ico")
	for side in AppIcon.ICO_SIZES:
		check(images.has(side), ".ico sem %d px" % side)
		if images.has(side):
			eq(images[side].get_size(), Vector2i(side, side), "PNG de %d px do .ico" % side)
	for side in [16, 32, 48, 256]: # os dois SVGs (o pequeno até 32 px)
		if images.has(side):
			_close_enough(images[side], side, "icon.ico")


func test_the_icns_has_every_macos_size_up_to_1024_and_matches_the_svg() -> void:
	var images := AppIcon.read_icns(FileAccess.get_file_as_bytes(AppIcon.ICNS))
	eq(images.keys().size(), AppIcon.ICNS_TYPES.size(), "um PNG por tipo no .icns")
	for type in AppIcon.ICNS_TYPES:
		var side: int = AppIcon.ICNS_TYPES[type]
		check(images.has(type), ".icns sem %s" % type)
		if images.has(type):
			eq(images[type].get_size(), Vector2i(side, side), "PNG %s do .icns" % type)
	for type in ["icp4", "ic07", "ic08"]:
		if images.has(type):
			_close_enough(images[type], AppIcon.ICNS_TYPES[type], "icon.icns " + type)


func test_the_window_uses_the_game_icon() -> void:
	eq(ProjectSettings.get_setting("application/config/icon"), AppIcon.SVG, "ícone da janela (Windows, macOS, Linux)")
	eq(ProjectSettings.get_setting("application/config/windows_native_icon"), AppIcon.ICO, "ícone nativo da janela no Windows")
	check(FileAccess.file_exists(AppIcon.SVG) and FileAccess.file_exists(AppIcon.ICO), "os arquivos da janela existem")


## #546: enquanto o motor parte (segundos com a máquina ocupada), a janela mostra o ícone do jogo na cor do céu do título.
func test_the_window_opens_with_the_game_icon_and_not_empty() -> void:
	eq(ProjectSettings.get_setting("application/boot_splash/image"), AppIcon.SPLASH, "imagem da partida")
	var stored := Image.new()
	eq(stored.load_png_from_buffer(FileAccess.get_file_as_bytes(AppIcon.SPLASH)), OK, "PNG válido")
	_close_enough(stored, AppIcon.SPLASH_SIDE, "splash.png")
	var ground: Color = ProjectSettings.get_setting("application/boot_splash/bg_color")
	check(ground.is_equal_approx(preload("res://Scenes/intro/intro_film.gd").INK), "na cor do espaço da introdução (#1374), sem piscar do cinza-escuro do motor")


func test_the_doors_still_read_at_16_px() -> void:
	var image := AppIcon.render(16)
	var violet := 0
	var teal := 0
	var light := 0
	for y in 16:
		for x in 16:
			var c := image.get_pixel(x, y)
			if c.a > 0.9 and c.b > 0.7 and c.r < 0.45 and c.g < 0.4:
				violet += 1
			if c.a > 0.9 and c.b > 0.6 and c.g > 0.55 and c.r < 0.4:
				teal += 1
			if c.a > 0.9 and c.r > 0.9 and c.g > 0.8 and c.b < 0.7:
				light += 1
	check(violet >= 30, "a porta de fora em 16 px: %d pixels" % violet)
	check(teal >= 24, "a do meio: %d pixels" % teal)
	check(light >= 16, "e a acesa, no centro: %d pixels" % light)
	eq(image.get_pixel(0, 0).a, 0.0, "canto transparente (a porta é em arco)")
