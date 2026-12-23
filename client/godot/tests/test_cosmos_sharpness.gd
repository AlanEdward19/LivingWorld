extends "res://tests/test_base.gd"
## #689: a vista nasce na resolução da janela de verdade e cede só quando a placa não aguenta.

const Kit := preload("res://tests/cosmos_kit.gd")
const Sharpness := preload("res://Scenes/cosmos/cosmos_sharpness.gd")
const LOGICAL := Vector2(1600.0, 900.0)


## Uma placa que leva `cost` ms por megapixel, por `seconds`; devolve o tempo do último quadro.
func _run(s, cost: float, seconds: float, window := Vector2(2560.0, 1440.0), shared := false) -> float:
	var ms := 0.0
	for i in int(seconds * 60.0):
		var size: Vector2i = s.size(window, LOGICAL, 1.0)
		ms = cost * size.x * size.y / 1.0e6
		s.feel(ms, 1.0 / 60.0, shared)
	return ms


func test_a_card_with_room_draws_every_pixel_of_the_window() -> void:
	var s := Sharpness.new()
	_run(s, 1.0, 3.0)
	eq(s.size(Vector2(2560.0, 1440.0), LOGICAL, 1.0), Vector2i(2560, 1440), "1440p inteiro, não o tamanho da interface")
	eq(s.size(Vector2(1280.0, 720.0), LOGICAL, 1.0), Vector2i(1280, 720), "janela pequena não paga pelo que não mostra")
	var huge: Vector2i = s.size(Vector2(7680.0, 4320.0), LOGICAL, 1.0)
	check(huge.x * huge.y <= Sharpness.MAX_PIXELS * 1.01, "e há teto (%s)" % huge)


func test_a_slow_card_keeps_the_frame_and_not_the_pixels() -> void:
	var s := Sharpness.new()
	var ms := _run(s, 6.0, 3.0) # 22 ms com tudo
	check(ms <= Sharpness.GOAL_MS * 1.05, "%.1f ms" % ms)
	check(s.step > 0, "sem cair mais que o preciso (degrau %d)" % s.step)
	var settled: int = s.step
	_run(s, 6.0, 10.0)
	eq(s.step, settled, "e não fica indo e voltando")
	_run(s, 1.0, 12.0)
	eq(s.step, Sharpness.STEPS.size() - 1, "aliviou: volta a mostrar tudo")


func test_the_passage_leaves_time_for_the_map() -> void:
	var s := Sharpness.new()
	check(_run(s, 2.2, 3.0, Vector2(2560.0, 1440.0), true) <= Sharpness.SHARED_MS * 1.05, "o mapa também está na tela")


func test_a_card_that_does_not_measure_never_goes_above_the_interface() -> void:
	var s := Sharpness.new()
	s.feel(0.0, 1.0, false)
	eq(s.size(Vector2(3840.0, 2160.0), LOGICAL, 1.0), Vector2i(1600, 900))
	s.pinned = 1.0
	eq(s.size(Vector2(3840.0, 2160.0), LOGICAL, 1.0), Vector2i(3840, 2160), "a captura prende a resolução")


## Na vista de verdade: a imagem cresce com a janela e o traço fino do planeta acompanha.
func test_the_view_follows_the_real_window() -> void:
	var v = await Kit.view(tree)
	v.host.card_ms = 1.0
	for i in v.WARM_FRAMES + 2: # a vista só ouve a placa depois da montagem; quantos quadros a abertura já desenhou depende da pressa da máquina
		Kit.put(v, 1.0)
	var planet: ShaderMaterial = v.bodies.nodes[v.model.body_id].material_override
	var small: Vector2i = v.port_size()
	var fine: float = planet.get_shader_parameter("pixel")
	v.host.window *= 2.0
	Kit.put(v, 1.0)
	eq(v.port_size(), small * 2, "janela em dobro, imagem em dobro")
	check(absf(planet.get_shader_parameter("pixel") / fine - 0.5) < 0.01, "o pixel do relevo é o da imagem")
	var data = v.data
	v.queue_free()
	await tree.process_frame
	data.close()
