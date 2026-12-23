extends "res://tests/test_base.gd"
## #510: o ícone do jogo. O .ico e o .icns versionados têm todos os tamanhos, são PNGs válidos do lado certo e batem com o
## SVG (se alguém muda o SVG e não roda `bash scripts/make-icon.sh`, falha aqui); o projeto usa o ícone na janela; e mesmo
## em 16 px a casa (telhado vermelho, janela acesa) ainda aparece. Os caminhos dos presets: scripts/test-package.sh.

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
	var sky: Color = ProjectSettings.get_setting("application/boot_splash/bg_color")
	check(sky.get_luminance() > 0.3, "na cor do céu do título, sem piscar do cinza-escuro do motor")


func test_the_house_still_reads_at_16_px() -> void:
	var image := AppIcon.render(16)
	var roof := 0
	var window := 0
	var ring := 0
	for y in 16:
		for x in 16:
			var c := image.get_pixel(x, y)
			if c.a > 0.9 and c.r > 0.65 and c.g < 0.45 and c.b < 0.35:
				roof += 1
			if c.a > 0.9 and c.r > 0.85 and c.g > 0.7 and c.b < 0.5:
				window += 1
			if c.a > 0.9 and c.r < 0.2 and c.g < 0.3 and c.b < 0.45:
				ring += 1
	check(roof >= 6, "telhado vermelho em 16 px: %d pixels" % roof)
	check(window >= 2, "janela acesa em 16 px: %d pixels" % window)
	check(ring >= 12, "borda escura do planeta em 16 px: %d pixels" % ring)
	eq(image.get_pixel(0, 0).a, 0.0, "canto transparente (o ícone é redondo)")
