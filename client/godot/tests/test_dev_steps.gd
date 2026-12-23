extends "res://tests/test_base.gd"

const DevSteps := preload("res://Scenes/dev_steps.gd")
const Grid := preload("res://Scenes/grid.gd")


func test_the_argument_is_everything_after_the_first_colon() -> void:
	# #280: `until:2 07:30` virava "2 07" (get_slice parava no segundo ":") e esperava 07:00
	eq(DevSteps.split_step("until:2 07:30"), ["until", "2 07:30"], "os minutos do until ficam")
	eq(DevSteps.split_step("until:2 07:30 60"), ["until", "2 07:30 60"], "o limite em horas também")
	eq(DevSteps.split_step("wait:2"), ["wait", "2"], "passo simples")
	eq(DevSteps.split_step("shot"), ["shot", ""], "sem argumento")


func test_the_clock_of_the_screen_is_read_in_world_minutes() -> void:
	# #271: o `until` lê o relógio do quadro do jogador ("Dia 2 · 07:30 · Manhã"), não o tempo real
	eq(DevSteps.clock_minutes("Dia 2 · 07:30 · Manhã · 1×"), 2 * 24 * 60 + 7 * 60 + 30, "dia e hora em minutos de mundo")
	eq(DevSteps.clock_minutes("Pausado"), -1, "sem relógio na tela: nada lido")


func test_until_waits_for_the_world_clock_and_its_limit_is_in_world_hours() -> void:
	# #271: `until:2 07:00` para quando o relógio de MUNDO chega lá; o limite (3º termo, padrão 72) conta horas de mundo desde a 1ª leitura, nunca segundos reais
	var first := 1 * 24 * 60 + 22 * 60 # dia 1, 22:00
	eq(DevSteps.until_verdict("2 07:00", first, 2 * 24 * 60 + 6 * 60 + 59), "", "06:59 do dia 2: ainda espera")
	eq(DevSteps.until_verdict("2 07:00", first, 2 * 24 * 60 + 7 * 60), "chegou", "07:00 do dia 2: chegou")
	eq(DevSteps.until_verdict("9 07:00 60", first, first + 59 * 60), "", "59 h de mundo: dentro do limite de 60")
	eq(DevSteps.until_verdict("9 07:00 60", first, first + 61 * 60), "limite de 60 h de mundo", "61 h de mundo: passou do limite")
	eq(DevSteps.until_verdict("9 07:00", first, first + 71 * 60), "", "sem 3º termo o limite é 72 h de mundo")
	eq(DevSteps.until_verdict("9 07:00", first, first + 73 * 60), "limite de 72 h de mundo", "e passa dele com 73 h")


func test_the_plaza_scene_opens_on_someone_standing_in_the_square_641() -> void:
	# o quintal cheio de gente em volta (as casas) não é o largo: a cena abre em quem está no largo, com mais gente ao ar livre perto
	var roads := {}
	for x in 5:
		for y in 5:
			roads[Vector2i(x, y)] = {"square": true}
	roads[Vector2i(6, 2)] = {"square": false}
	var spots := {1: Vector2i(30, 30), 2: Vector2i(31, 30), 3: Vector2i(30, 31), 4: Vector2i(31, 31), 5: Vector2i(1, 1), 6: Vector2i(2, 1), 7: Vector2i(6, 2)}
	var nodes := {}
	for id in spots:
		nodes[id] = Node3D.new()
		tree.root.add_child(nodes[id])
		nodes[id].position = Grid.to_world(spots[id])
	eq(DevSteps.plaza_spot(nodes, 3.0)[0], 1, "o raio sozinho pega o grupo do quintal")
	var spot := DevSteps.square_spot(nodes, roads, 20.0)
	eq([spot[0], spot[1], spot[2]], [5, 3, 2], "quem está no largo, com os dois ao ar livre perto dele")
	for id in [5, 6]:
		nodes[id].position = Grid.to_world(Vector2i(40, 40))
	eq(DevSteps.square_spot(nodes, roads, 20.0)[0], 7, "largo vazio: quem está na rua mais perto dele")
	eq(DevSteps.square_spot(nodes, {}, 20.0)[0], -1, "cidade sem largo: ninguém")
	for id in nodes:
		nodes[id].free()
