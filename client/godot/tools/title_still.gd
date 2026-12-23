extends SceneTree
## #575: refaz a imagem parada do título (`Scenes/menu/title_still.webp`) a partir da vila que vem com o jogo, no ângulo de partida da
## câmera e sem a interface. Rode quando a arte do jogo ou a vila mudar (precisa de janela):
##   bash scripts/godot-dev.sh --path client/godot --resolution 1720x720 --script tools/title_still.gd

const Backdrop := preload("res://Scenes/menu/menu_backdrop.gd")
const QUALITY := 0.8


func _initialize() -> void:
	var backdrop := Backdrop.new()
	backdrop.spinning = false
	root.add_child(backdrop)
	backdrop._drop_still()
	root.scaling_3d_scale = 1.0
	while backdrop.stage == null or backdrop.veil.modulate.a > 0.0:
		await process_frame
	await RenderingServer.frame_post_draw
	var image := root.get_texture().get_image()
	var saved := image.save_webp(Backdrop.STILL, true, QUALITY)
	print("title_still: %dx%d, erro=%d" % [image.get_width(), image.get_height(), saved])
	quit(0 if saved == OK else 1)
