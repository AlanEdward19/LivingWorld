extends "res://tests/test_base.gd"
## #653 (AD-418): quem sai junto da mesma porta não anda um dentro do outro. Na abertura da Vila do menu, 26 pares da mesma família faziam a
## mesma rota no mesmo instante, na mesma posição, até o destino. Agora saem um a um: quem espera fica de pé, e a fila segue espaçada.

const S := preload("res://tests/test_street_life.gd")
const Grid := preload("res://Scenes/grid.gd")

const H := 3600000
const FRAME := 1.0 / 30.0
const CLOSE_M := 0.3 ## a mesma medida da gravação (`colados_2s`)


func _leg(id: int, cells: Array, departed_ms: int, arrival_ms: int) -> Dictionary:
	var walker := S.walk_payload(id, cells, 0, 0)
	walker["currentAction"] = 2
	walker["actionStartedAtMs"] = departed_ms
	walker["routeDepartedAtMs"] = departed_ms
	walker["routeArrivalAtMs"] = arrival_ms
	return walker


func _line(to_x: int, y := 3) -> Array:
	var cells: Array = []
	for x in to_x + 1:
		cells.append([x, y])
	return S.xy(cells)


## Anda `seconds` a 1×, 30 qps; devolve o maior tempo seguido (s) de um par a menos de CLOSE_M e guarda em `idle` quem ficou parado de pé.
func _walk(npcs, ids: Array, seconds: float, idle := {}) -> float:
	var close := {}
	var worst := 0.0
	for f in int(seconds / FRAME):
		npcs.clock.tick += FRAME / 3600.0
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
		for i in ids.size():
			var a = npcs.nodes[ids[i]]
			if a.walk != null and a.walk.waiting:
				a.pose_now()
				idle[ids[i]] = a._last_effective
			for j in range(i + 1, ids.size()):
				var b = npcs.nodes[ids[j]]
				var gap := Vector2(a.position.x - b.position.x, a.position.z - b.position.z).length() * Grid.cell_meters
				close[Vector2i(i, j)] = close.get(Vector2i(i, j), 0.0) + FRAME if gap < CLOSE_M else 0.0
				worst = maxf(worst, close[Vector2i(i, j)])
	return worst


## Controle: sem a fila, os quatro ficam na mesma posição a rota inteira.
func test_a_family_that_leaves_together_walks_in_file_and_everyone_arrives() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	var ids := [41, 42, 43, 44]
	var home: Array = []
	for id in ids:
		home.append({"id": {"value": id}, "location": {"x": 0, "y": 3}, "currentAction": 2, "city": {"value": "city-a"}, "actionStartedAtMs": 10 * H})
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": home}))
	npcs.clock.tick = 11.0
	npcs.advance(1.0, Vector3.ZERO, 40.0, false, false)
	var legs: Array = []
	for k in ids.size(): # o de id maior é o mais rápido: vai na frente
		legs.append(_leg(ids[k], _line(20), 11 * H, 11 * H + 24000 - k * 1000))
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": legs}))
	var idle := {}
	var worst := _walk(npcs, ids, 15.0, idle)
	check(worst < 0.5, "ninguém anda dentro de ninguém: o par mais colado ficou %.1f s a menos de 0,3 m" % worst)
	eq(idle, {41: "idle", 42: "idle", 43: "idle"}, "quem espera a vez fica de pé, sem marcar passo")
	check(npcs.nodes[44].position.x > npcs.nodes[41].position.x, "o mais rápido vai na frente")
	_walk(npcs, ids, 16.0)
	for id in ids:
		check(npcs.nodes[id].walk == null or npcs.nodes[id].walk.done, "a pessoa %d chegou" % id)
	app.queue_free()


## A cidade abre com a família já na rua, e um deles (o mais rápido) só é desenhado num quadro depois.
func test_a_family_already_on_the_way_is_drawn_in_file_even_when_one_comes_later() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.tick = 11.0 + 6.0 / 3600.0
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(41, _line(20), 11 * H, 11 * H + 24000), _leg(42, _line(20), 11 * H, 11 * H + 24000)]}))
	_walk(npcs, [41, 42], 0.5)
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(43, _line(20), 11 * H, 11 * H + 20000)]}))
	var worst := _walk(npcs, [41, 42, 43], 12.0)
	check(worst < 0.5, "ninguém anda dentro de ninguém: o par mais colado ficou %.1f s a menos de 0,3 m" % worst)
	app.queue_free()


## Vindos de casas diferentes para a mesma roça: o mais rápido alcança o outro na estrada e passa ao lado. Controle: 1 s um dentro do outro.
func test_a_faster_walker_overtakes_beside_and_not_through_the_slower_one() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.tick = 11.0
	var slow := _line(30, 13).slice(2) # sai 2 células (3 m) à frente
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(41, slow, 11 * H, 11 * H + 40000), _leg(42, _line(30, 13), 11 * H, 11 * H + 32000)]}))
	var side := 0.0
	var worst := 0.0
	for i in 28:
		worst = maxf(worst, _walk(npcs, [41, 42], 1.0))
		side = maxf(side, absf(npcs.nodes[42].position.z - Grid.to_world(Vector2i(0, 13)).z))
	check(npcs.nodes[42].position.x > npcs.nodes[41].position.x + 0.5, "o mais rápido passou")
	check(worst < 0.5, "sem atravessar o outro: %.1f s a menos de 0,3 m" % worst)
	check(side < 0.5, "sem sair da célula da rua: %.2f célula do meio" % side)
	app.queue_free()


## A cidade abre com a família já de saída: todos chegam ao desenho no mesmo ponto da porta. Controle: 1,6 s um dentro do outro, à espera.
func test_who_waits_at_the_door_when_the_city_opens_does_not_stand_inside_the_others() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.tick = 11.0
	var legs: Array = []
	for id in [41, 42, 43, 44]:
		legs.append(_leg(id, _line(20, 13), 11 * H, 11 * H + 24000))
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": legs}))
	var worst := _walk(npcs, [41, 42, 43, 44], 10.0)
	check(worst < 0.2, "nem à espera, nem andando: %.1f s a menos de 0,3 m" % worst)
	app.queue_free()


## Duas ruas que se juntam: chegam à esquina no mesmo instante e no mesmo passo. Um espera abrir espaço. Controle: 0,7 s um dentro do outro.
func test_two_streets_that_merge_do_not_put_one_person_inside_the_other() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.tick = 11.0
	var south: Array = []
	for y in range(23, 13, -1):
		south.append([10, y])
	for x in range(10, 21):
		south.append([x, 13])
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(41, _line(20, 13), 11 * H, 11 * H + 20000), _leg(42, S.xy(south), 11 * H, 11 * H + 20000)]}))
	var worst := _walk(npcs, [41, 42], 19.0)
	check(worst < 0.4, "a esquina não põe um dentro do outro: %.1f s a menos de 0,3 m" % worst)
	app.queue_free()


## Dois no mesmo rumo e um de frente, na mesma rua: quem é mais rápido só passa com a faixa livre. Em várias distâncias de quem vem, ninguém
## atravessa ninguém. Controle: sem olhar quem vem, os dois ficavam a 0,13 m um do outro.
func test_nobody_overtakes_into_someone_coming_the_other_way() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	var met := 0
	var passed := 0
	for k in 6: # quem vem de frente começa a 12, 15, ... 27 células
		var ids := [101 + k * 10, 102 + k * 10, 103 + k * 10]
		var y := 13
		var t0 := 11 * H + k * 200000
		npcs.clock.tick = float(t0) / H
		var facing := _line(12 + k * 3, y)
		facing.reverse()
		app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(ids[0], _line(30, y).slice(2), t0, t0 + 35000), # 1,2 m/s, 3 m à frente
			_leg(ids[1], _line(30, y), t0, t0 + 30000), _leg(ids[2], facing, t0, t0 + (12 + k * 3) * 1100)]})) # 1,5 e 1,36 m/s
		var nearest := INF
		var close := 0.0
		var worst := 0.0
		for f in int(28.0 / FRAME):
			npcs.clock.tick += FRAME / 3600.0
			npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
			var a = npcs.nodes[ids[1]]
			var b = npcs.nodes[ids[2]]
			if b.walk == null or b.walk.done or b.walk.arriving > 0.0:
				b = null
			if b != null:
				nearest = minf(nearest, Vector2(a.position.x - b.position.x, a.position.z - b.position.z).length() * Grid.cell_meters)
			var slow = npcs.nodes[ids[0]]
			var gap := Vector2(a.position.x - slow.position.x, a.position.z - slow.position.z).length() * Grid.cell_meters
			close = close + FRAME if gap < CLOSE_M else 0.0
			worst = maxf(worst, close)
		met += int(nearest < 2.0)
		passed += int(npcs.nodes[ids[1]].position.x > npcs.nodes[ids[0]].position.x + 0.3)
		check(nearest >= 0.4, "%d células: quem vem de frente passa a %.2f m de quem quer passar" % [12 + k * 3, nearest])
		check(worst < 0.5, "%d células: e quem espera não entra em quem vai à frente: %.1f s" % [12 + k * 3, worst])
		for id in ids:
			npcs.on_removed(id)
	check(met >= 5, "eles se cruzaram de verdade: %d de 6" % met)
	check(passed >= 5, "e, livre a faixa, o mais rápido acaba por passar: %d de 6" % passed)
	app.queue_free()


## Três no mesmo rumo: enquanto o segundo passa o primeiro, o terceiro espera; ninguém sai da célula da rua (à direita está a parede).
func test_a_third_person_waits_while_another_overtakes_and_nobody_leaves_the_street_cell() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.tick = 11.0
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(41, _line(30, 13).slice(3), 11 * H, 11 * H + 39000), # 1,0 m/s
		_leg(42, _line(30, 13).slice(2), 11 * H, 11 * H + 33750), _leg(43, _line(30, 13), 11 * H, 11 * H + 27200)]})) # 1,2 e 1,6 m/s: os dois alcançam o primeiro aos 7,5 s
	var worst := 0.0
	var right := 0.0
	var left := 0.0
	var axis := Grid.to_world(Vector2i(0, 13)).z
	for i in 26 * 6:
		worst = maxf(worst, _walk(npcs, [41, 42, 43], 1.0 / 6.0))
		for id in [41, 42, 43]:
			if npcs.nodes[id].walk != null and npcs.nodes[id].walk.arriving <= 0.0:
				right = maxf(right, (npcs.nodes[id].position.z - axis) * Grid.cell_meters)
				left = maxf(left, (axis - npcs.nodes[id].position.z) * Grid.cell_meters)
	check(worst < 0.17, "ninguém anda dentro de ninguém")
	check(right <= 0.5 and left <= 0.5, "o corpo (0,45 m) cabe na célula (0,75 m do meio): direita %.2f, esquerda %.2f" % [right, left])
	app.queue_free()


## Duas ruas que se cruzam: chegam juntos ao cruzamento, cada um com o outro à frente na sua faixa, e só um cede. Controle: os dois a um quarto do passo, um dentro do outro.
func test_at_a_crossing_only_one_of_the_two_gives_way() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.tick = 11.0
	var down: Array = []
	for y in range(3, 24):
		down.append([10, y])
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(41, _line(20, 13), 11 * H, 11 * H + 22000), _leg(42, S.xy(down), 11 * H - 310, 11 * H + 21690)]})) # 0,3 célula antes: as faixas ficam à direita do eixo
	var both := 0
	var worst := 0.0
	for f in int(20.0 / FRAME):
		worst = maxf(worst, _walk(npcs, [41, 42], FRAME))
		both += int(npcs.nodes[41].walk.give > 0.0 and npcs.nodes[42].walk.give > 0.0)
	eq(both, 0, "nunca os dois cedem ao mesmo tempo")
	eq(npcs.nodes[41].walk.from_tick, 11.0, "o de id menor não perde o passo")
	check(npcs.nodes[42].walk.from_tick > 11.0 - 310.0 / H + 0.00001, "e o outro cedeu de verdade")
	app.queue_free()


## Quem voa por cima da rua (ou vai pelo telhado) não é estorvo de quem anda, nem entra na fila da porta.
func test_someone_at_another_height_is_neither_overtaken_nor_lined_up_with() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.tick = 11.0
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(41, _line(20, 13), 11 * H, 11 * H + 26000), _leg(42, _line(20, 13).slice(1), 11 * H, 11 * H + 26000)]}))
	for i in npcs.nodes[42].walk.points.size():
		npcs.nodes[42].walk.points[i].y = Grid.units(6.0)
	var give := 0.0
	var side := 0.0
	for f in int(10.0 / FRAME):
		_walk(npcs, [41, 42], FRAME)
		give = maxf(give, npcs.nodes[41].walk.give)
		side = maxf(side, npcs.nodes[41].avoid_goal.length())
	eq([give, side], [0.0, 0.0], "quem anda não cede nem desvia por quem está 6 m acima")
	npcs._leaving.clear()
	npcs._files.clear()
	var ground = npcs.nodes[41]
	var flyer = npcs.nodes[42]
	for pair in [[ground, {}], [flyer, {3: 4.0, 4: 4.0}]]:
		pair[0].clear_route()
		pair[0].set_route([Vector2i(0, 13), Vector2i(1, 13), Vector2i(2, 13), Vector2i(3, 13), Vector2i(4, 13), Vector2i(5, 13)], 12.0, 12.01, pair[1])
		npcs.note_leaving(pair[0], 12.0)
	npcs._line_up()
	eq([ground.walk.from_tick, flyer.walk.from_tick], [12.0, 12.0], "quem vai por cima não espera a vez de quem vai pelo chão")
	app.queue_free()


## Rua de uma célula entre duas paredes.
func _alley(npcs, y: int) -> void:
	for x in range(-1, 40):
		npcs.walls[Vector2i(x, y - 1)] = true
		npcs.walls[Vector2i(x, y + 1)] = true


## Na viela, alguém parado no meio da faixa (conversando, caído): quem vem dá a volta sem esperar, sem encostar nele nem na parede. Controle:
## com o desvio de sempre (1,05 m para a direita), o corpo entrava 0,7 m na parede.
func test_in_an_alley_someone_standing_still_is_walked_around_without_touching_the_wall() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	_alley(npcs, 13)
	npcs.clock.tick = 11.0
	for where in [0.0, 0.14, -0.14]: # no meio da rua, na faixa de quem vem, na faixa contrária
		app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 50}, "location": {"x": 8, "y": 13}, "currentAction": 5, "city": {"value": "city-a"}, "actionStartedAtMs": 10 * H},
			_leg(51, _line(16, 13), 11 * H, 11 * H + 17000)]}))
		npcs.clock.tick = 11.0
		var still = npcs.nodes[50]
		still.move_to(Vector2i(8, 13), 0.01)
		still.advance_motion(1.0)
		still.position = Grid.to_world(Vector2i(8, 13)) + Vector3(0, 0, where)
		var axis := Grid.to_world(Vector2i(0, 13)).z
		var nearest := INF
		var out := 0.0
		for f in int(17.5 / FRAME):
			npcs.clock.tick += FRAME / 3600.0
			npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
			var walker = npcs.nodes[51]
			nearest = minf(nearest, Vector2(walker.position.x - still.position.x, walker.position.z - still.position.z).length() * Grid.cell_meters)
			if walker.position.x < 15.0:
				out = maxf(out, absf(walker.position.z - axis) * Grid.cell_meters)
		check(nearest >= 0.45, "parado a %.2f do meio: passa a %.2f m dele" % [where, nearest])
		check(out <= 0.75 - 0.22, "e o corpo não entra na parede: %.2f m do meio da rua (a parede está a 0,75)" % out)
		check(npcs.nodes[51].walk == null or npcs.nodes[51].walk.from_tick - 11.0 < 1.0 / 3600.0, "sem perder tempo")
		npcs.on_removed(50)
		npcs.on_removed(51)
	app.queue_free()


## Na viela, atrás de quem anda devagar (carregado), com gente a vir de frente: espera, nunca para, e passa logo que a faixa abre.
func test_in_an_alley_the_wait_behind_a_slow_carrier_ends_when_the_lane_opens() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	_alley(npcs, 13)
	npcs.clock.tick = 11.0
	var legs := [_leg(61, _line(30, 13).slice(2), 11 * H, 11 * H + 84000), _leg(62, _line(30, 13), 11 * H, 11 * H + 32000)] # 0,5 e 1,4 m/s
	for k in 3: # três pessoas de frente, uma a cada 4 células
		var back := _line(9 + k * 4, 13)
		back.reverse()
		back = back.slice(0, back.size() - k) # cada um chega a uma célula: a primeira pessoa, à mais longe
		legs.append(_leg(63 + k, back, 11 * H, 11 * H + (9 + k * 4) * 1100))
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": legs}))
	var fast = npcs.nodes[62]
	var clear_at := INF # quando a última pessoa de frente cruzou com quem espera
	var passed_at := INF
	var slowest := INF
	var before: float = fast.position.x
	for i in 40:
		check(_walk(npcs, [61, 62, 63, 64, 65], 1.0) < 0.4, "ninguém dentro de ninguém no segundo %d" % i)
		if fast.walk == null or fast.walk.arriving > 0.0:
			break
		slowest = minf(slowest, (fast.position.x - before) * Grid.cell_meters)
		before = fast.position.x
		var last = npcs.nodes[65]
		if clear_at == INF and (last.walk == null or last.walk.done or last.position.x < fast.position.x):
			clear_at = i
		if passed_at == INF and fast.position.x > npcs.nodes[61].position.x + 0.3:
			passed_at = i
	check(slowest > 0.15, "quem espera nunca para: o segundo mais lento andou %.2f m" % slowest)
	check(passed_at - clear_at <= 6.0, "a faixa abriu aos %.0f s e ele passou aos %.0f s" % [clear_at, passed_at])
	app.queue_free()


## As paredes vêm dos prédios da cidade e saem com eles.
func test_the_walls_follow_the_buildings_of_the_city() -> void:
	var city := S.city()
	city.payload.buildings[0]["groundFootprint"] = [{"cell": {"x": 0, "y": 0}, "material": 1}]
	var app = await S.city_app(tree, city)
	var npcs = app.world_view.npcs
	var id: int = app.store.buildings.keys()[0]
	var info: Dictionary = app.store.buildings[id]
	check(not info.footprint.is_empty() and npcs.walls.has(info.cell + info.footprint[0].cell), "o prédio do retrato marca as células dele")
	app.store.buildings.erase(id)
	app.store.building_removed.emit(id)
	check(not npcs.walls.has(info.cell + info.footprint[0].cell), "e, demolido, deixa de marcar")
	app.queue_free()


## Quem voa, salta ou balança (`power.air` do motor, ADR-0073) segue a rota dele: sem a faixa da rua, sem desviar, sem fila na porta e sem
## ceder; e ninguém na rua desvia dele. Ao pousar, volta às regras de quem anda. Controle: a mesma pessoa sem `power.air`.
func test_someone_in_the_air_neither_uses_the_street_lane_nor_dodges_pedestrians() -> void:
	for flying in [true, false]:
		var app = await S.city_app(tree)
		var npcs = app.world_view.npcs
		npcs.clock.tick = 11.0
		var flyer := _leg(71, _line(20, 13), 11 * H, 11 * H + 20000)
		var power := {"manifested": true, "charge": 0.0, "energy": 5, "energyMax": 5, "casts": []}
		if flying:
			power["air"] = {"kind": "flight", "height": 6.0}
		flyer["power"] = power # quem porta poder e está no chão traz `power` sem `air`
		app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [flyer, _leg(72, _line(20, 13), 11 * H, 11 * H + 26000), # sai da mesma porta, mais devagar
			_leg(73, _line(20, 13).slice(3), 11 * H, 11 * H + 26000), # à frente, na mesma rua
			{"id": {"value": 74}, "location": {"x": 12, "y": 13}, "currentAction": 5, "city": {"value": "city-a"}, "actionStartedAtMs": 10 * H}]})) # parado no caminho
		var axis := Grid.to_world(Vector2i(0, 13)).z
		var off := 0.0
		var give := 0.0
		var dodged := 0.0 # quanto 73 sai do lado por causa de quem vem voando, antes de chegar ao parado
		for f in int(14.0 / FRAME):
			_walk(npcs, [71, 72, 73], FRAME)
			var walk = npcs.nodes[71].walk
			if npcs.nodes[71].position.x > 1.5:
				off = maxf(off, absf(npcs.nodes[71].position.z - axis))
				give = maxf(give, walk.give)
			if npcs.nodes[73].position.x < 8.0:
				dodged = maxf(dodged, npcs.nodes[73].avoid_goal.length() + npcs.nodes[73].walk.give)
		if flying:
			check(off < 0.01, "voando, vai pelo meio da rota dele: saiu %.2f célula" % off)
			eq([give, npcs.nodes[71].walk.from_tick], [0.0, 11.0], "não cede nem espera a vez na porta")
			eq(npcs.nodes[72].walk.from_tick, 11.0, "e quem sai a pé da mesma porta não espera por ele")
			eq(dodged, 0.0, "quem anda não sai da frente dele")
			power.erase("air") # pousou no meio da ida
			app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [flyer]}))
			check(not npcs.nodes[71].aloft, "o pouso chega ao boneco")
			_walk(npcs, [71], 0.5)
			check(absf(npcs.nodes[71].position.z - axis) > 0.05, "no chão, volta à faixa da rua")
		else:
			check(off > 0.1, "controle: a pé, a mesma pessoa usa a faixa e desvia: %.2f célula" % off)
		app.queue_free()
