extends "res://tests/test_base.gd"
## #689: a vista abre sem travar a vila: um shader, uma camada e uma faixa de textura por quadro.

const Kit := preload("res://tests/cosmos_kit.gd")
const Warm := preload("res://Scenes/cosmos/cosmos_warm.gd")
const Bake := preload("res://Scenes/cosmos/cosmos_bake.gd")


## Um shader novo na pasta que ninguém aquece voltaria a travar a abertura.
func test_every_shader_of_the_cosmos_is_warmed() -> void:
	var known: Array = Warm.names() + [Warm.SEAM]
	for file in DirAccess.get_files_at(Warm.FOLDER):
		if file.ends_with(".gdshader"):
			check(known.has(file.get_basename()), "%s está no aquecimento" % file)
	eq(known.size(), DirAccess.get_files_at(Warm.FOLDER).duplicate().size() - _others(), "e nenhum nome sobra")


func _others() -> int:
	var n := 0
	for file in DirAccess.get_files_at(Warm.FOLDER):
		n += 0 if file.ends_with(".gdshader") else 1
	return n


func test_the_booth_draws_one_shader_at_a_time_and_keeps_the_material() -> void:
	var was: Dictionary = Warm.kept.duplicate()
	Warm.kept.clear()
	var booth := Warm.stage()
	tree.root.add_child(booth)
	eq(booth.size, Warm.SIDE, "quase nada para pintar")
	for shader in ["planet", "stars", "orbit", "sky_bake"]:
		Warm.show(booth, shader)
		await tree.process_frame
		eq(tree.get_nodes_in_group("cosmos_warm").size(), 1, "só %s em cena" % shader)
		check(Warm.kept[shader].shader != null, "o programa fica para a sessão")
	booth.queue_free()
	Warm.kept = was
	await tree.process_frame


func test_a_bake_covers_the_whole_texture_in_strips() -> void:
	var bake := Bake.new()
	bake.setup(preload("res://shaders/cosmos/sky_bake.gdshader"), Vector2i(64, 50), null, 7)
	tree.root.add_child(bake)
	check(not bake.busy(), "parado até mandarem")
	bake.start()
	var at := 0.0
	var frames := 0
	while bake.busy():
		bake.step()
		frames += 1
		eq(bake._window.position.y, at, "sem buraco entre as faixas")
		eq(bake._rect.position.y, -at, "o desenho não anda com a faixa")
		at += bake._window.size.y
	eq(frames, 7, "uma por quadro")
	eq(at, 50.0, "até embaixo")
	bake.queue_free()
	await tree.process_frame


## Nenhum quadro monta mais que uma camada, e o que é assado termina sozinho.
func test_the_view_is_built_step_by_step() -> void:
	var d = Kit.data([])
	await d.open()
	var v = Kit.View.new()
	v.setup(d, Kit.Host.new())
	tree.root.add_child(v)
	v.camera.zoom(1.0)
	var last := 1000
	var frames := 0
	while not v.ready_to_show and frames < 2000:
		await tree.process_frame
		if v._noise_task < 0 and not v.ready_to_show:
			check(last == 1000 or v._todo.size() == last - 1, "um passo por quadro (%d -> %d)" % [last, v._todo.size()])
			last = v._todo.size()
		frames += 1
	check(v.ready_to_show, "e fica pronta")
	var bakes: Array = [v.heavens.sky_view, v.heavens.disk_view, v.heavens.soft_view, v.heavens.cloud_view]
	for i in 200: # 29 faixas; numa máquina lenta a qualidade baixa no meio e as 16 das nebulosas recomeçam, menores
		if bakes.any(func(b) -> bool: return b.busy()):
			await tree.process_frame
	for bake in bakes:
		check(not bake.busy(), "textura assada")
	v.queue_free()
	await tree.process_frame
	d.close()
