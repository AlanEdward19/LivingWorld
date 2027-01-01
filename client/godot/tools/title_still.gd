extends SceneTree
## #575: refaz a imagem parada do título (`Scenes/menu/title_still.webp`) a partir da vila que vem com o jogo, no ângulo de partida da
## câmera e sem a interface. Desenhada no dobro do tamanho e reduzida: ela é ampliada em telas grandes, e o serrilhado apareceria.
## Rode quando a arte do jogo ou a vila mudar (precisa de janela):
##   bash scripts/godot-dev.sh --path client/godot --script tools/title_still.gd

const Backdrop := preload("res://Scenes/menu/menu_backdrop.gd")
const FirstDraw := preload("res://Scenes/render/first_draw.gd")
const SIZE := Vector2i(2560, 1072)
const QUALITY := 0.8


func _initialize() -> void:
	FirstDraw.done() # #1405: as pessoas de agora, e não os bonecos com que a primeira abertura da máquina começa
	var view := SubViewport.new()
	view.size = SIZE * 2
	view.msaa_3d = Viewport.MSAA_4X
	view.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	view.own_world_3d = true
	root.add_child(view)
	var backdrop := Backdrop.new()
	backdrop.spinning = false
	view.add_child(backdrop)
	while backdrop.stage == null:
		await process_frame
	backdrop.stage.set_process(false) # a gente no ponto de partida: é onde a viva a mostra ao tomar o lugar da imagem
	backdrop._drop_still()
	backdrop.veil.modulate.a = 0.0
	while not backdrop.stage.reveal():
		await process_frame
	view.scaling_3d_scale = 1.0
	for i in 5: # a imagem antiga já saiu da árvore, e a sombra e o lume entraram
		await process_frame
	await RenderingServer.frame_post_draw
	var image := view.get_texture().get_image()
	image.convert(Image.FORMAT_RGB8)
	image.resize(SIZE.x, SIZE.y, Image.INTERPOLATE_LANCZOS)
	var saved := image.save_webp(Backdrop.STILL, true, QUALITY)
	print("title_still: %dx%d, erro=%d" % [image.get_width(), image.get_height(), saved])
	quit(0 if saved == OK else 1)
