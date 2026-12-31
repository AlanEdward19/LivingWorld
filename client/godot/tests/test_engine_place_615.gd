extends "res://tests/test_base.gd"
## #615: a pessoa é desenhada onde o motor a tem. O atraso de quem começou a rota tarde (o delta demorado, o trecho até ela) some num passo
## mais vivo, sem salto; antes ficava até o fim da rota.

const Grid := preload("res://Scenes/grid.gd")
const RouteWalk := preload("res://Scenes/route_walk.gd")

const FRAME := 1.0 / 30.0
const ONE_X := 1.0 / 3600.0


## O relógio da rota: saiu 4 s depois do motor; o passo nunca passa de 1,15 vezes o da perna e o atraso acaba. Com o código antigo a
## distância era a mesma do começo ao fim.
func test_a_late_start_is_recovered_at_a_brisk_pace() -> void:
	var cells: Array = []
	for x in range(0, 61):
		cells.append(Vector2i(x, 3))
	var walk = RouteWalk.new()
	check(walk.setup(cells, 11.0, 11.0 + 60.0 * ONE_X, Grid.to_world(cells[0])), "rota de 60 células em 60 s")
	walk.hold(11.0 + 4.0 * ONE_X)
	var last := 0.0
	var fastest := 0.0
	var off := 0.0
	for f in range(int(4.0 / FRAME), int(50.0 / FRAME)):
		walk.step(11.0 + f * FRAME * ONE_X)
		fastest = maxf(fastest, (walk._walked - last) / FRAME)
		last = walk._walked
		off = f * FRAME - walk._walked
	check(off < RouteWalk.SLACK + 0.01, "aos 50 s já está no ponto do motor (faltam %.2f células)" % off)
	check(fastest < 1.15, "sem correr: %.2f do passo" % fastest)
	walk.from_tick = walk.due - 5.0 * ONE_X # adiantado (o relógio voltou com ele à vista): anda mais calmo, nunca para trás
	walk.early = 5.0 * ONE_X
	var back := 0.0
	last = -1.0
	for f in range(int(50.0 / FRAME) + 1, int(58.0 / FRAME)):
		walk.step(11.0 + f * FRAME * ONE_X)
		if last >= 0.0:
			back = minf(back, walk._walked - last)
		last = walk._walked
	check(back >= 0.0 and walk.early < 5.0 * ONE_X, "a dianteira diminui sem recuar (%.4f)" % back)


## Quem esperou por alguém aperta o passo, mas ninguém corre para se acertar: quem anda a 1,5 m/s vai a menos de 2,1; quem já anda a 2 m/s,
## a menos de 2,3. Antes era meio passo a mais: 3 m/s na rua a 1×.
func test_who_waited_hurries_without_running() -> void:
	for seconds in [60.0, 45.0]:
		var cells: Array = []
		for x in range(0, 61):
			cells.append(Vector2i(x, 3))
		var walk = RouteWalk.new()
		check(walk.setup(cells, 11.0, 11.0 + seconds * ONE_X, Grid.to_world(cells[0])), "rota de 60 células")
		var fastest := 0.0
		var last := 0.0
		for f in range(0, int(30.0 / FRAME)):
			if f == int(5.0 / FRAME):
				walk.stand(3.0 * ONE_X)
			walk.step(11.0 + f * FRAME * ONE_X)
			fastest = maxf(fastest, (walk._walked - last) / FRAME * Grid.cell_meters)
			last = walk._walked
		var usual: float = 60.0 * Grid.cell_meters / seconds
		check(fastest > usual * 1.05 and fastest < maxf(2.15, usual * 1.12), "de %.2f a %.2f m/s" % [usual, fastest])


## Fim do pulo do tempo: a perna nasceu com o relógio 37 s à frente do motor (`hold`) e ele voltou. Antes, a pessoa ficava 37 s de pé na porta
## enquanto o motor já a tinha no destino.
func test_who_was_held_by_a_clock_ahead_leaves_with_the_engine() -> void:
	var walk := _long_walk()
	walk.hold(11.0 + 37.0 * ONE_X)
	walk.rewind()
	walk.step(11.0 + 10.0 * ONE_X)
	check(absf(walk._walked - 10.0) < 0.01, "aos 10 s andou %.1f células, como no motor" % walk._walked)


## De 60× para 1× com a pessoa à vista ela fica à frente do motor: quase para até ele a alcançar; antes levava a rota inteira.
func test_who_is_ahead_waits_for_the_engine_without_walking_back() -> void:
	var walk := _long_walk()
	walk.step(11.0 + 20.0 * ONE_X)
	walk.from_tick -= 19.0 * ONE_X
	walk.early = 19.0 * ONE_X
	var back := 0.0
	var last := -1.0
	for f in range(int(20.0 / FRAME) + 1, int(47.0 / FRAME)):
		walk.step(11.0 + f * FRAME * ONE_X)
		back = minf(back, walk._walked - last) if last >= 0.0 else back
		last = walk._walked
	check(back >= 0.0, "nunca anda para trás (%.4f)" % back)
	check(absf(last - 47.0) < 0.5, "27 s depois está com o motor (%.1f de 47)" % last)


## Quem esperou por alguém no vão aperta o passo depois, sem correr: recupera 6 s em 20, a no máximo três décimos de passo a mais.
func test_who_waited_for_someone_makes_up_for_it() -> void:
	var walk := _long_walk()
	walk.step(11.0 + 5.0 * ONE_X)
	walk.stand(6.0 * ONE_X)
	var fastest := 0.0
	var last := -1.0
	for f in range(int(5.0 / FRAME) + 1, int(36.0 / FRAME)):
		walk.step(11.0 + f * FRAME * ONE_X)
		fastest = maxf(fastest, (walk._walked - last) / FRAME) if last >= 0.0 else fastest
		last = walk._walked
	check(absf(last - 36.0) < 0.5, "aos 36 s está com o motor (%.1f)" % last)
	check(fastest < 1.32, "sem correr: %.2f do passo" % fastest)


func _long_walk() -> RouteWalk:
	var cells: Array = []
	for x in range(0, 61):
		cells.append(Vector2i(x, 3))
	var walk := RouteWalk.new()
	walk.setup(cells, 11.0, 11.0 + 60.0 * ONE_X, Grid.to_world(cells[0]))
	return walk
