extends "res://tests/test_base.gd"
## #653 (AD-418): quem sai junto da mesma porta não anda um dentro do outro. Na abertura da Vila do menu, 26 pares da mesma família faziam a
## mesma rota no mesmo instante, na mesma posição, até o destino. Agora saem um a um: quem espera fica de pé, e a fila segue espaçada.

const S := preload("res://tests/test_street_life.gd")
const Grid := preload("res://Scenes/grid.gd")
const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")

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


## Um vai por `out` e o outro volta por `back`, partindo com `k` meios segundos de diferença. [a menor distância entre os dois corpos, a das linhas
## sem desvio, o maior passo num quadro, o maior afastamento (células) do corpo à linha das células da rota], no meio do caminho (as pontas não).
func _cross(app, out: Array, back: Array, k: int, id: int, frame := FRAME) -> Array:
	var npcs = app.world_view.npcs
	var t0 := 11 * H + k * 200000
	npcs.clock.tick = float(t0) / H
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(id, S.xy(out), t0, t0 + out.size() * 1150), _leg(id + 1, S.xy(back), t0 + k * 500, t0 + k * 500 + back.size() * 1150)]}))
	var seen := [INF, INF, 0.0, 0.0]
	var was := Vector3.INF
	for f in int((out.size() * 1.15 + k * 0.5) / frame):
		npcs.clock.tick += frame / 3600.0
		npcs.advance(frame, Vector3.ZERO, 40.0, false, false)
		var a = npcs.nodes[id]
		var b = npcs.nodes[id + 1]
		if a.walk == null or b.walk == null or a.walk.taper < 1.0 or b.walk.taper < 1.0:
			was = Vector3.INF
			continue
		seen[0] = minf(seen[0], Vector2(a.position.x - b.position.x, a.position.z - b.position.z).length() * Grid.cell_meters)
		seen[1] = minf(seen[1], Vector2(a.walk.position.x - b.walk.position.x, a.walk.position.z - b.walk.position.z).length() * Grid.cell_meters)
		if was != Vector3.INF:
			seen[2] = maxf(seen[2], Vector2(a.position.x - was.x, a.position.z - was.z).length() * Grid.cell_meters)
		was = a.position
		for node in [a, b]:
			seen[3] = maxf(seen[3], absf((node.position - node.walk.centre).dot(Vector3(-node.walk.heading.z, 0, node.walk.heading.x).normalized())))
	npcs.on_removed(id)
	npcs.on_removed(id + 1)
	return seen


const SLANT := [[0, 12], [1, 12], [2, 12], [3, 12], [4, 12], [5, 13], [6, 13], [7, 13], [8, 14], [9, 14], [10, 14], [11, 15], [12, 15], [13, 15], [14, 16]]
const SLANT_BACK := [[14, 16], [13, 16], [12, 16], [11, 15], [10, 15], [9, 15], [8, 14], [7, 14], [6, 14], [5, 13], [4, 13], [3, 13], [2, 12], [1, 12], [0, 12]]


## A ida e a volta pela mesma estrada em diagonal trocam de célula em pontos diferentes (a reta é traçada de cada ponta): sem abrir para quem
## vem de frente, um atravessava o outro no meio da troca. Controle: as linhas dos dois, sem o desvio, cruzam-se.
func test_two_people_meeting_on_a_slanted_road_open_to_their_right() -> void:
	var app = await S.city_app(tree)
	var control := INF
	for k in 8:
		var seen := _cross(app, SLANT, SLANT_BACK, k, 201 + k * 10)
		control = minf(control, seen[1])
		check(seen[0] >= 0.4, "partida %d: cruzam-se a %.2f m" % [k, seen[0]])
		check(seen[2] < 0.12, "partida %d: sem salto ao abrir e ao voltar: %.2f m num quadro" % [k, seen[2]])
	check(control < 0.3, "controle: sem abrir, as linhas dos dois passam a %.2f m" % control)
	app.queue_free()


## O mesmo de 20 a 144 quadros por segundo: o desvio sai da posição e do passo, e não de quantos quadros passaram. Num computador lento
## a olhada vinha a cada 0,4 s em vez de 0,27 s, e cruzavam-se a 0,12 m. O salto num quadro é o mesmo limite de velocidade do teste acima.
func test_meeting_on_a_slanted_road_is_the_same_at_any_frame_rate() -> void:
	for fps: int in [20, 25, 50, 60, 144]:
		var app = await S.city_app(tree)
		var frame: float = 1.0 / fps
		for k in 8:
			var seen := _cross(app, SLANT, SLANT_BACK, k, 601 + k * 10, frame)
			check(seen[0] >= 0.4, "%d qps, partida %d: cruzam-se a %.2f m" % [fps, k, seen[0]])
			check(seen[2] < minf(0.12, 3.6 * frame), "%d qps, partida %d: sem salto: %.3f m num quadro" % [fps, k, seen[2]])
		app.queue_free()


## `outs` pessoas pela ida e `backs` pela volta da mesma estrada, uma a cada 1,1 s, a volta `delay_ms` depois, a partir do quadro `phase` da
## volta das olhadas. Devolve o par (um de cada lado) que mais se chegou, desenhado e sem o desvio, o que entrou na parede e quem chegou.
func _groups(app, outs: int, backs: int, delay_ms: int, first: int, frame: float, phase := 0, speed := 1.0, walls: Array = [], seconds := 26.0, out_way := SLANT, back_way := SLANT_BACK) -> Dictionary:
	var npcs = app.world_view.npcs
	var t0 := 11 * H + (first % 1000) * 100000
	npcs.clock.set_status(float(t0) / H, speed / 3600.0, false)
	npcs.clock.tick = float(t0) / H
	npcs.clock.jumped = 0.0
	npcs.clock.leapt = false # a hora de um caso para o outro não é pulo do mundo: o véu (#782) segurava os dois na saída
	npcs._files.clear()
	npcs._frame += phase
	var legs: Array = []
	for n in outs + backs:
		var going := n < outs
		var left := t0 + (n * 1100 if going else (n - outs) * 1100 + delay_ms)
		legs.append(_leg(first + n, S.xy(out_way if going else back_way), left, left + out_way.size() * 1150))
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": legs}))
	var out := {"gap": INF, "control": INF, "wall": 0.0, "arrived": 0}
	var there := {}
	var engine := float(t0) / H
	for f in int(seconds / speed / frame):
		engine += frame * speed / 3600.0
		npcs.clock.set_status(engine, speed / 3600.0, false)
		npcs.clock.tick = engine
		npcs.advance(frame, Vector3.ZERO, 60.0, false, false)
		for n in outs + backs:
			var a = npcs.nodes[first + n]
			if a.walk == null or a.walk.done:
				there[n] = true
				continue
			if not walls.is_empty() and a.walk.taper >= 1.0:
				out.wall = maxf(out.wall, _inside(a, walls))
			for m in range(maxi(n + 1, outs), outs + backs):
				var b = npcs.nodes[first + m]
				if n >= outs or b.walk == null or a.walk.taper < 1.0 or b.walk.taper < 1.0:
					continue
				out.gap = minf(out.gap, Vector2(a.position.x - b.position.x, a.position.z - b.position.z).length() * Grid.cell_meters)
				out.control = minf(out.control, Vector2(a.walk.position.x - b.walk.position.x, a.walk.position.z - b.walk.position.z).length() * Grid.cell_meters)
	out.arrived = there.size()
	for n in outs + backs:
		npcs.on_removed(first + n)
	return out


## Dois contra dois, um contra três e três contra três na mesma estrada, em várias fases da volta das olhadas: quem abre para um não entra na
## frente de outro, e todos chegam (uma espera sem fim não passa aqui). Controle, em cada grupo: as linhas de alguém, sem o desvio, cruzam-se.
func test_groups_meeting_on_a_slanted_road_pass_beside_each_other_at_any_frame_rate() -> void:
	var groups := [[2, 2, 1000], [1, 3, 1500], [3, 3, 2500], [1, 3, 3000]]
	for fps: int in [20, 25, 30, 50, 60, 144]:
		var app = await S.city_app(tree)
		for k in groups.size():
			var g: Array = groups[k]
			for phase in ([0, 5, 11] if fps < 144 else [3]):
				var seen := _groups(app, g[0], g[1], g[2], 1000 + k * 40 + int(phase) * 10, 1.0 / fps, phase)
				var who := "%d qps, %d contra %d, fase %d" % [fps, g[0], g[1], phase]
				check(seen.gap >= CLOSE_M, "%s: o par mais perto passa a %.2f m" % [who, seen.gap])
				check(seen.control < CLOSE_M, "%s, controle: sem abrir, passavam a %.2f m" % [who, seen.control])
				eq(seen.arrived, g[0] + g[1], "%s: todos chegam" % who)
		app.queue_free()


## A 10×, a 30 e a 60 quadros: anda-se dez vezes mais entre duas olhadas. Dois, em 16 fases: o alcance passa de 12 trechos da rota, e o
## encontro contado pela metade e guardado os deixava a 0,07 m.
func test_at_10x_two_people_and_two_groups_still_pass_beside_each_other() -> void:
	for fps: int in [30, 60]:
		var app = await S.city_app(tree)
		for k in 4:
			var many := 1 + k % 2
			var seen := _groups(app, many, many, [1000, 1500, 2500, 3000][k], 2000 + k * 40, 1.0 / fps, k * 3, 10.0)
			check(seen.gap >= CLOSE_M, "10×, %d qps, %d contra %d: passam a %.2f m" % [fps, many, many, seen.gap])
			eq(seen.arrived, many * 2, "10×: todos chegam")
		for phase in 16:
			var seen := _groups(app, 1, 1, 1000 + phase * 125, 2200 + phase * 10, 1.0 / fps, 1, 10.0)
			check(seen.gap >= CLOSE_M, "10×, %d qps, fase %d: os dois passam a %.2f m" % [fps, phase, seen.gap])
		app.queue_free()


## A 60× ninguém procura quem vem de frente (o cruzamento dura menos de um quadro). De volta a 1× no meio dele, ninguém salta de lado: o
## desvio abre no passo de sempre, e com 3 m ou mais entre os dois ainda dá tempo de passar um ao lado do outro.
func test_back_from_60x_to_1x_in_the_middle_of_a_crossing_nobody_jumps_sideways() -> void:
	for fps: int in [30, 60]:
		var app = await S.city_app(tree)
		var npcs = app.world_view.npcs
		var frame: float = 1.0 / fps
		var late := 0
		var early := 0
		for k in 12:
			var id := 5000 + k * 2
			var t0 := 11 * H + k * 200000
			var engine := float(t0) / H
			npcs._frame += k
			npcs.clock.set_status(engine, 60.0 / 3600.0, false)
			npcs.clock.tick = engine
			npcs.clock.jumped = 0.0
			npcs.clock.leapt = false # como em `_groups`
			app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(id, S.xy(SLANT), t0, t0 + SLANT.size() * 1150), _leg(id + 1, S.xy(SLANT_BACK), t0, t0 + SLANT.size() * 1150)]}))
			var speed := 60.0
			var world := 0.0
			var turn_at := 3.0 + k * 0.45 # segundos de mundo a 60× antes de voltar a 1×: de longe a em cima um do outro
			var left := 0.0
			var gap := INF
			var jump := 0.0
			var was := {}
			while world < 14.0:
				var step := frame * speed
				if speed > 1.0 and world + step > turn_at:
					step = turn_at - world
					speed = 1.0
				world += step
				engine += step / 3600.0
				npcs.clock.set_status(engine, speed / 3600.0, false)
				npcs.clock.tick = engine
				npcs.clock.jumped = 0.0
				npcs.advance(frame, Vector3.ZERO, 60.0, false, false)
				var a = npcs.nodes[id]
				var b = npcs.nodes[id + 1]
				if speed > 1.0:
					check(not a.walk.meeting and a.avoid_goal == Vector3.ZERO, "a 60× ninguém procura quem vem")
					continue
				var apart: float = Vector2(a.position.x - b.position.x, a.position.z - b.position.z).length() * Grid.cell_meters
				if left == 0.0:
					left = apart
				for node in [a, b]:
					if node.walk == null or node.walk.taper < 1.0:
						was.erase(node)
						continue
					if was.has(node):
						jump = maxf(jump, (node.avoid - was[node]).length() * Grid.cell_meters)
					was[node] = node.avoid
				if was.size() == 2:
					gap = minf(gap, apart)
			check(jump <= 0.7 * frame * 1.05, "%d qps, a %.1f m um do outro: o desvio anda %.3f m num quadro" % [fps, left, jump])
			if left >= 3.0:
				early += 1
				check(gap >= CLOSE_M, "%d qps, de volta a 1× a %.1f m: passam a %.2f m" % [fps, left, gap])
			else:
				late += 1
			npcs.on_removed(id)
			npcs.on_removed(id + 1)
		check(early > 0 and late > 0, "controle: há voltas de longe (%d) e de perto (%d)" % [early, late])
		app.queue_free()


## Na mesma estrada entre paredes, onde às vezes não cabem dois: alguém espera, ninguém entra na parede e a espera acaba, mesmo com três de
## cada lado e quem espera à frente de quem não espera.
func test_between_walls_the_wait_of_three_or_more_people_ends() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	var walls: Array = []
	for x in range(-1, 16):
		for y in range(10, 19):
			if not [x, y] in SLANT and not [x, y] in SLANT_BACK:
				walls.append(Vector2i(x, y))
	_town(npcs, walls)
	var k := 0
	for g in [[1, 1, 1500], [1, 3, 1500], [2, 2, 2500], [3, 3, 1500], [3, 3, 3000]]:
		var seen := _groups(app, g[0], g[1], g[2], 3000 + k * 40, FRAME, k * 3, 1.0, walls, 60.0)
		var who := "entre paredes, %d contra %d" % [g[0], g[1]]
		eq(seen.arrived, g[0] + g[1], "%s: todos chegam" % who)
		check(seen.gap >= CLOSE_M, "%s: o par mais perto passa a %.2f m" % [who, seen.gap])
		check(seen.wall < 0.02, "%s: %.2f m dentro da parede" % [who, seen.wall])
		k += 1
	app.queue_free()


## A 60 quadros: quem vinha de frente e para de repente (a rota acabou no meio) é contornado, e o corpo de quem joga, a andar de frente, também.
func test_at_60_fps_someone_who_stops_and_the_player_walking_are_gone_around() -> void:
	var frame := 1.0 / 60.0
	for player in [false, true]:
		for phase in [0, 5, 10]:
			var app = await S.city_app(tree)
			var npcs = app.world_view.npcs
			_town(npcs, [])
			npcs.clock.tick = 11.0
			npcs._frame += phase
			var back := _line(20, 13)
			back.reverse()
			app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(61, _line(20, 13), 11 * H, 11 * H + 21400), _leg(62, back, 11 * H, 11 * H + 21400)]}))
			var a = npcs.nodes[61]
			var b = npcs.nodes[62]
			var stopped := false
			var near := INF
			for f in int(16.0 / frame):
				npcs.clock.tick += frame / 3600.0
				if not stopped and f > 60 and absf(a.position.x - b.position.x) * Grid.cell_meters < 3.0:
					stopped = true
					var cell := Grid.to_cell(b.position)
					var spot: Vector3 = a.position + Vector3(Grid.units(3.0), 0, 0) # na linha de quem vem
					app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 62}, "location": {"x": cell.x, "y": cell.y}, "currentAction": 5, "city": {"value": "city-a"}, "actionStartedAtMs": 11 * H + 1000}]}))
					b.clear_route()
					b.position = spot
					b._from = spot
					b._to = spot
					b._t = 1.0
					b.driven = player
				if stopped and player:
					b.position.x -= Grid.units(1.4) * frame
				npcs.advance(frame, Vector3.ZERO, 60.0, false, false)
				if stopped and a.walk != null:
					near = minf(near, Vector2(a.position.x - b.position.x, a.position.z - b.position.z).length() * Grid.cell_meters)
			check(near >= CLOSE_M, "%s, fase %d: passa a %.2f m" % ["o corpo de quem joga" if player else "quem parou", phase, near])
			b.driven = false
			app.queue_free()


## O mesmo na esquina, e na viela (parede dos dois lados), onde o corpo não entra na parede; com água dos dois lados, ninguém pisa nela.
func test_two_people_meeting_at_a_corner_in_an_alley_or_between_water_stay_on_free_ground() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	var corner: Array = []
	for x in 8:
		corner.append([x, 3])
	for y in range(4, 11):
		corner.append([7, y])
	var corner_back := corner.duplicate()
	corner_back.reverse()
	for k in 8:
		var seen := _cross(app, corner, corner_back, k, 301 + k * 10)
		check(seen[0] >= 0.3, "esquina, partida %d: cruzam-se a %.2f m" % [k, seen[0]])
	var straight: Array = []
	for x in 15:
		straight.append([x, 13])
	var straight_back := straight.duplicate()
	straight_back.reverse()
	_alley(npcs, 13)
	for k in 4:
		var seen := _cross(app, straight, straight_back, k, 401 + k * 10)
		check(seen[0] >= 0.3, "viela, partida %d: cruzam-se a %.2f m" % [k, seen[0]])
		check(seen[3] * Grid.cell_meters <= 0.75 - 0.22, "viela, partida %d: o corpo fica a %.2f m do meio (a parede está a 0,75)" % [k, seen[3] * Grid.cell_meters])
	npcs.room.walls = {}
	npcs.room.forget()
	npcs.room.water = func(cell: Vector2i) -> bool: return cell.y != 13
	for k in 4:
		var seen := _cross(app, straight, straight_back, k, 501 + k * 10)
		check(seen[0] >= 0.3, "entre a água, partida %d: cruzam-se a %.2f m" % [k, seen[0]])
		check(seen[3] * Grid.cell_meters <= 0.75 - 0.22, "entre a água, partida %d: o corpo fica a %.2f m do meio (a água está a 0,75)" % [k, seen[3] * Grid.cell_meters])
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


## Rua de uma célula entre duas paredes, da coluna `from` em diante.
func _alley(npcs, y: int, from := -1) -> void:
	var cells: Array = []
	for x in range(from, 40):
		cells.append_array([Vector2i(x, y - 1), Vector2i(x, y + 1)])
	_town(npcs, cells)


## Só estes prédios (células) e cercas (célula -> bits de `SwingRoom.DIRS`) na rua.
func _town(npcs, cells: Array, fences := {}) -> void:
	npcs.room.walls = {}
	for cell in cells:
		npcs.room.walls[cell] = 900
	npcs.room.fences = fences
	npcs.room.forget()


## Quanto (m) o corpo de `actor` (meia largura BODY_M / 2) está dentro das células `cells`.
func _inside(actor, cells: Array) -> float:
	var worst := 0.0
	var half: float = Grid.units(NpcRenderer.BODY_M) * 0.5
	for cell: Vector2i in cells:
		var gap := Vector2(maxf(maxf(cell.x - actor.position.x, actor.position.x - cell.x - 1.0), 0.0), maxf(maxf(cell.y - actor.position.z, actor.position.z - cell.y - 1.0), 0.0))
		worst = maxf(worst, half - gap.length())
	return worst * Grid.cell_meters


## Uma pessoa parada em (`at`, 13), de lado `aside`, e outra que anda de (`from`, 13) a (16, 13) a ~1,4 m/s. Devolve {near: o mais perto que
## passaram, wall: o quanto o corpo entrou em `cells` antes do fim, late: segundos perdidos, arrived, stood: segundos de pé, jamb: o quanto
## saiu da linha no vão `door`, freed: segundos entre o parado ir embora e quem esperava andar, moved: até onde o parado saiu do lugar, home: a que distância dele acabou 4 s depois}. `leave_s`: quando o
## parado vai embora; `back`: anda de 16 para `from`; `prepare`: o que fazer com o parado antes; `limit_s`: até quando esperar.
func _pass_by(app, at: int, aside: float, from: int, cells: Array, leave_s := INF, door := INF, back := false, prepare := Callable(), limit_s := 0.0) -> Dictionary:
	var npcs = app.world_view.npcs
	npcs.clock.tick = 11.0
	var line := _line(16, 13).slice(from)
	if back:
		line.reverse()
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 50}, "location": {"x": at, "y": 13}, "currentAction": 5, "city": {"value": "city-a"}, "actionStartedAtMs": 10 * H},
		_leg(51, line, 11 * H, 11 * H + (line.size() - 1) * 1070)]}))
	var still = npcs.nodes[50]
	still.move_to(Vector2i(at, 13), 0.01)
	still.advance_motion(1.0)
	still.position = Grid.to_world(Vector2i(at, 13)) + Vector3(0, 0, aside)
	if prepare.is_valid():
		prepare.call(still)
	var spot: Vector3 = still.position
	var walker = npcs.nodes[51]
	var out := {"near": INF, "wall": 0.0, "late": 0.0, "arrived": false, "jamb": 0.0, "stood": 0.0, "moved": 0.0, "home": 0.0, "freed": INF}
	for f in int(maxf(line.size() * 1.07 + 12.0, limit_s) / FRAME):
		if f * FRAME >= leave_s and npcs.nodes.has(50):
			npcs.nodes[50].driven = false # o corpo do jogador não some com o escopo (#249): larga-se antes
			npcs.on_removed(50)
		npcs.clock.tick += FRAME / 3600.0
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
		if walker.walk == null or walker.walk.done:
			out.arrived = true
			break
		out.late = (walker.walk.from_tick - 11.0) * 3600.0
		if walker.walk.waiting:
			out.stood += FRAME
		elif f * FRAME >= leave_s:
			out.freed = minf(out.freed, f * FRAME - leave_s)
		if npcs.nodes.has(50):
			out.near = minf(out.near, Vector2(walker.position.x - still.position.x, walker.position.z - still.position.z).length() * Grid.cell_meters)
			out.moved = maxf(out.moved, still.position.distance_to(spot) * Grid.cell_meters)
		if walker.walk.arriving <= 0.0:
			out.wall = maxf(out.wall, _inside(walker, cells))
		if absf(walker.position.x - door) < Grid.units(NpcRenderer.BODY_M) * 0.5: # no vão: quanto está fora da faixa da rota
			out.jamb = maxf(out.jamb, absf(walker.position.z - walker.walk.position.z) * Grid.cell_meters)
	if npcs.nodes.has(50) and out.arrived: # quem deu passagem volta ao lugar
		for f in int(4.0 / FRAME):
			npcs.clock.tick += FRAME / 3600.0
			npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
		out.home = still.position.distance_to(spot) * Grid.cell_meters
	for id in [50, 51]:
		if npcs.nodes.has(id):
			npcs.on_removed(id)
	npcs._files.clear() # o próximo caso não sai na fila deste
	return out


## A conta da revisão do #703: o desvio começa na rua aberta e a parede só começa adiante. Na boca da viela e na quina o corpo entrava
## 0,4–0,5 m nela por cerca de 1 s. Controle: olhando só a célula em que a pessoa está.
func test_at_the_mouth_of_an_alley_and_at_a_corner_the_dodge_does_not_enter_the_wall_ahead() -> void:
	var app = await S.city_app(tree)
	var both: Array = []
	var right: Array = []
	var left: Array = []
	for x in range(8, 40):
		both.append_array([Vector2i(x, 12), Vector2i(x, 14)])
		right.append(Vector2i(x, 14))
		left.append(Vector2i(x, 12))
	for scene in [["boca, parado na 1ª célula", both, 8], ["boca, parado uma célula antes", both, 7], ["boca, parado duas células antes", both, 6],
			["quina à direita, parado antes", right, 7], ["quina à direita, parado nela", right, 8], ["quina à esquerda, parado antes", left, 7]]:
		for aside in [0.0, 0.14, -0.14]:
			_town(app.world_view.npcs, scene[1])
			var got := _pass_by(app, scene[2], aside, 0, scene[1])
			var tag := "%s, a %.2f do meio" % [scene[0], aside]
			check(got.wall <= 0.02, "%s: o corpo entra %.2f m na parede" % [tag, got.wall])
			check(got.near >= 0.45, "%s: passa a %.2f m de quem está parado" % [tag, got.near])
			check(got.arrived and got.late < 1.0, "%s: chega sem perder tempo (%.1f s)" % [tag, got.late])
	app.queue_free()


## Com o mundo mais depressa, quem anda faz mais caminho entre duas olhadas e olha mais longe: a 3× e a 10× contorna quem está parado como a
## 1×. Controle: com o alcance de 1×, a 10× passava a menos de 0,3 m.
func test_at_3x_and_10x_who_walks_still_goes_around_who_stands() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	_town(npcs, [])
	for speed in [3.0, 10.0]:
		for aside in [0.0, 0.14, -0.14]:
			npcs.clock.set_status(11.0, speed / 3600.0, false)
			npcs.clock.tick = 11.0
			npcs.clock.jumped = 0.0
			app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 50}, "location": {"x": 12, "y": 13}, "currentAction": 5, "city": {"value": "city-a"}, "actionStartedAtMs": 10 * H},
				_leg(51, _line(24, 13), 11 * H, 11 * H + 24 * 1070)]}))
			npcs.nodes[50].position = Grid.to_world(Vector2i(12, 13)) + Vector3(0, 0, aside)
			var engine := 11.0
			var near := INF
			for f in int(30.0 / speed / FRAME):
				engine += FRAME * speed / 3600.0
				npcs.clock.set_status(engine, speed / 3600.0, false)
				npcs.advance(FRAME, Vector3.ZERO, 60.0, false, false)
				var gap: Vector3 = npcs.nodes[51].position - npcs.nodes[50].position
				near = minf(near, Vector2(gap.x, gap.z).length() * Grid.cell_meters)
			check(near >= 0.45, "a %d×, parado a %.2f do meio: passa a %.2f m" % [speed, aside, near])
			for id in [50, 51]:
				npcs.on_removed(id)
			npcs._files.clear()
	app.queue_free()


## No pulo do tempo (acima de 300×) quem anda faz mais de 7 m por quadro: ninguém procura de quem se desviar, e o desvio começado desfaz-se.
## Controle: a 10×, no mesmo lugar, desvia-se.
func test_in_a_time_skip_nobody_dodges_and_back_at_10x_they_do() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	_town(npcs, [])
	npcs.clock.set_status(11.0 + 4.0 / 3600.0, 10.0 / 3600.0, false)
	npcs.clock.tick = 11.0 + 4.0 / 3600.0
	npcs.clock.jumped = 0.0
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [
		{"id": {"value": 95}, "location": {"x": 6, "y": 13}, "currentAction": 5, "city": {"value": "city-a"}, "actionStartedAtMs": 10 * H},
		_leg(96, _line(16, 13), 11 * H, 11 * H + 16000)]}))
	npcs.advance(0.0, Vector3.ZERO, 40.0, false, false)
	var walker = npcs.nodes[96]
	for f in 4 * npcs._every: # o índice de parados é refeito a cada duas voltas
		npcs._separate()
		npcs._frame += 1
	check(walker.avoid_goal != Vector3.ZERO, "controle: a 10× desvia-se de quem está parado adiante (%s, parado em %s, relógio %.1f s)" % [walker.position, npcs.nodes[95].position, (npcs.clock.tick - 11.0) * 3600.0])
	npcs.clock.set_status(npcs.clock.tick, 1.0, false)
	for f in 4 * npcs._every: # o índice de parados é refeito a cada duas voltas
		npcs._separate()
		npcs._frame += 1
	eq(walker.avoid_goal, Vector3.ZERO, "a 1 h por segundo não")
	check(walker.walk.give == 0.0 and walker.walk.meet == 0.0 and not walker.walk.meeting, "nem cede nem espera")
	app.queue_free()


## Uma casa de x 4 a 7; a porta é a face x = 8, na linha 13.
func _house() -> Array:
	var house: Array = []
	for x in range(4, 8):
		for y in range(10, 17):
			house.append(Vector2i(x, y))
	return house


## No vão da porta não cabem dois e ninguém atravessa ninguém: quem está parado na soleira (fora) ou logo dentro dá um passo para o lado e
## volta; quem passa não vai contra o batente. Nos dois sentidos, em todo quadro a 0,45 m ou mais. Controle: sem dar passagem, não chega.
func test_in_a_doorway_who_stands_there_steps_aside_and_nobody_walks_through_anybody() -> void:
	var app = await S.city_app(tree)
	var house := _house()
	_town(app.world_view.npcs, house)
	for back in [false, true]:
		for at in [8, 7]:
			for aside in [0.0, 0.14, -0.14]:
				var got := _pass_by(app, at, aside, 5, [], INF, 8.0, back)
				var tag := "%s, parado %s, a %.2f do meio" % ["entrando" if back else "saindo", "na soleira" if at == 8 else "logo dentro", aside]
				check(got.near >= 0.45, "%s: chegam a %.2f m um do outro" % [tag, got.near])
				check(got.jamb <= 0.03, "%s: no vão, o corpo sai %.2f m da linha da porta" % [tag, got.jamb])
				check(got.arrived and got.late < 3.0, "%s: chega, tendo perdido %.1f s" % [tag, got.late])
				check(got.moved > 0.2 and got.moved < 2.2, "%s: quem estava parado deu um passo de %.2f m" % [tag, got.moved])
				check(got.home < 0.05, "%s: e voltou ao lugar (a %.2f m)" % [tag, got.home])
	app.queue_free()


## Quem dorme, está sentado ou é conduzido pelo jogador não é empurrado, e numa viela sem lugar de lado ninguém sai: quem chega espera o
## tempo que for, sem encostar, e segue assim que o vão fica livre.
func test_in_a_doorway_who_cannot_step_aside_is_waited_for_and_never_pushed() -> void:
	var app = await S.city_app(tree)
	var tight := _house()
	for x in range(8, 40):
		tight.append_array([Vector2i(x, 12), Vector2i(x, 14)])
	for scene in [["dorme", _house(), func(a): a.use_motion = "sleep"], ["está sentado", _house(), func(a): a.use_motion = "sit"],
			["é o corpo do jogador", _house(), func(a): a.driven = true], ["não tem para onde ir", tight, func(_a): pass]]:
		_town(app.world_view.npcs, scene[1])
		var got := _pass_by(app, 8, 0.0, 5, [], 25.0, 8.0, false, scene[2], 50.0)
		check(got.moved < 0.01, "quem %s não sai do lugar (%.2f m)" % [scene[0], got.moved])
		check(got.near >= 0.45, "quem %s: quem chega fica a %.2f m" % [scene[0], got.near])
		check(got.stood > 15.0, "quem %s: quem chega espera de pé (%.1f s)" % [scene[0], got.stood])
		check(got.arrived and got.freed <= 1.2, "quem %s foi embora aos 25 s: quem esperava anda %.1f s depois" % [scene[0], got.freed])
	app.queue_free()


## Dois que chegam à mesma porta de lados opostos com alguém na soleira: um só se afasta de cada vez e os dois passam (a espera de um pelo
## outro não vira fila presa).
func test_two_people_waiting_for_each_other_at_a_doorway_both_get_through() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	_town(npcs, _house())
	npcs.clock.tick = 11.0
	var out := _line(16, 13).slice(5)
	var into := out.duplicate()
	into.reverse()
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 50}, "location": {"x": 8, "y": 13}, "currentAction": 5, "city": {"value": "city-a"}, "actionStartedAtMs": 10 * H},
		_leg(51, out, 11 * H, 11 * H + 11770), _leg(52, into, 11 * H - 5000, 11 * H + 6770)]}))
	var near := INF
	var arrived := {}
	for f in int(40.0 / FRAME):
		npcs.clock.tick += FRAME / 3600.0
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
		for id in [51, 52]:
			var actor = npcs.nodes[id]
			if actor.walk == null or actor.walk.done:
				arrived[id] = true
			else:
				near = minf(near, Vector2(actor.position.x - npcs.nodes[50].position.x, actor.position.z - npcs.nodes[50].position.z).length() * Grid.cell_meters)
	check(arrived.size() == 2, "os dois chegam em 40 s: %s" % [arrived.keys()])
	check(near >= 0.45, "e nenhum passa por dentro de quem estava na soleira: %.2f m" % near)
	app.queue_free()


## A cerca do quintal conta como a parede. Controle: sem ela, o mesmo desvio a atravessa.
func test_the_dodge_does_not_cross_a_garden_fence() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	var fences := {}
	for x in range(8, 40):
		fences[Vector2i(x, 14)] = 1 << 3 # o lado -y da célula de baixo
		fences[Vector2i(x, 12)] = 1 << 2 # o lado +y da de cima
	var across := {}
	for fenced in [true, false]:
		_town(npcs, [], fences if fenced else {})
		npcs.room.walls[Vector2i(200, 200)] = 900 # há prédio na cidade, longe
		var worst := 0.0
		npcs.clock.tick = 11.0
		app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 50}, "location": {"x": 8, "y": 13}, "currentAction": 5, "city": {"value": "city-a"}, "actionStartedAtMs": 10 * H},
			_leg(51, _line(16, 13), 11 * H, 11 * H + 17000)]}))
		for f in int(14.0 / FRAME):
			npcs.clock.tick += FRAME / 3600.0
			npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
			if npcs.nodes[51].position.x > 7.9:
				worst = maxf(worst, absf(npcs.nodes[51].position.z - 13.5))
		across[fenced] = worst
		npcs.on_removed(50)
		npcs.on_removed(51)
	check(across[true] <= 0.5 + (0.5 - NpcRenderer.SwingRoom.FENCE_AT) - Grid.units(NpcRenderer.BODY_M) * 0.5 + 0.01, "o corpo fica do lado de cá da cerca: %.2f célula do meio" % across[true])
	check(across[false] > 0.4, "controle: sem cerca, o desvio passa de lá: %.2f" % across[false])
	app.queue_free()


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


## As paredes vêm dos prédios da cidade (as do chão, #673) e saem com eles.
func test_the_walls_follow_the_buildings_of_the_city() -> void:
	var city := S.city()
	city.payload.buildings[0]["groundFootprint"] = [{"cell": {"x": 0, "y": 0}, "material": 1}]
	var app = await S.city_app(tree, city)
	var npcs = app.world_view.npcs
	var id: int = app.store.buildings.keys()[0]
	var info: Dictionary = app.store.buildings[id]
	var cell: Vector2i = info.cell + info.footprint[0].cell
	check(not info.footprint.is_empty() and npcs.room.walls.get(cell, -1) == id, "o prédio do retrato marca as células dele")
	check(not npcs.room.edges(cell).is_empty(), "e a face da parede está lá")
	app.store.buildings.erase(id)
	app.world_view.ground.rebuild_lots()
	check(not npcs.room.walls.has(cell) and npcs.room.edges(cell).is_empty(), "e, demolido, deixa de marcar")
	app.queue_free()


## Anda `seconds` e devolve o maior passo de lado (células, eixo z) de `id` num quadro. A 0,7 m/s a faixa dá 0,016 e, com o desvio junto, 0,031.
func _sideways(npcs, id: int, seconds: float) -> float:
	var worst := 0.0
	for f in int(seconds / FRAME):
		var before: float = npcs.nodes[id].position.z
		_walk(npcs, [id], FRAME * 1.01)
		worst = maxf(worst, absf(npcs.nodes[id].position.z - before))
	return worst


## #692 com #653: a viagem voando segue a rota do voo na altura do motor, sem a faixa da rua e sem som de passo; e quem paira ou pousa sem
## rota muda de regra também quando a notícia vem no retrato novo (o canal que caiu).
func test_a_flying_trip_keeps_its_heights_and_makes_no_footsteps() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.tick = 11.0
	var flyer := _leg(71, _line(12, 13), 11 * H, 11 * H + 20000)
	var way: Array = _line(12, 13).map(func(c): return {"x": c[0], "y": c[1]} if c is Array else c)
	flyer["power"] = {"manifested": true, "charge": 0.0, "energy": 5, "energyMax": 5, "casts": [], "air": {"kind": "flight", "height": 6.0,
		"startMs": 11 * H, "endMs": 11 * H + 20000, "route": way, "routeHeights": way.map(func(_c): return 6.0)}}
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [flyer, _leg(72, _line(12, 15), 11 * H, 11 * H + 20000)]}))
	for id in [71, 72]:
		npcs.nodes[id].full_rig = true
	_walk(npcs, [71, 72], 6.0)
	var axis := Grid.to_world(Vector2i(0, 13)).z
	check(absf(npcs.nodes[71].position.y - Grid.units(6.0)) < 0.05, "vai na altura do motor (%.2f)" % npcs.nodes[71].position.y)
	check(npcs.nodes[71].position.x > 1.5 and absf(npcs.nodes[71].position.z - axis) < 0.01, "pelo meio da rota do voo")
	eq(npcs.nodes[71].step_state(), [], "no ar não há passo para soar")
	check(not npcs.nodes[72].step_state().is_empty(), "controle: quem anda na rua tem")
	var info: Dictionary = app.store.npcs[72] # o retrato novo traz quem andava já no ar, sem célula nem ação novas
	npcs.nodes[72].clear_route()
	info.route = []
	info.cell = npcs.nodes[72].cell
	info.action = npcs.nodes[72].action
	info["power"] = app.store.npcs[71].power.duplicate(true)
	info.power.air.route = []
	info.aloft = true
	npcs.sync()
	check(npcs.nodes[72].aloft, "quem paira sem rota sai das regras da rua")
	info.power.air = {}
	info.aloft = false
	npcs.sync()
	check(not npcs.nodes[72].aloft, "e volta a elas ao pousar")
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
			check(_sideways(npcs, 71, 0.5) < 0.035, "pousa sem salto de lado")
			check(absf(npcs.nodes[71].position.z - axis) > 0.05, "no chão, volta à faixa da rua")
			power["air"] = {"kind": "flight", "height": 6.0} # e decola de novo na mesma rota
			app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [flyer]}))
			check(npcs.nodes[71].aloft and npcs.nodes[71].walk != null and not npcs.nodes[71].walk.done, "decola com a rota em curso")
			check(_sideways(npcs, 71, 0.5) < 0.035, "decola sem salto de lado")
			check(absf(npcs.nodes[71].walk.lane) < 0.001, "e larga a faixa da rua")
		else:
			check(off > 0.1, "controle: a pé, a mesma pessoa usa a faixa e desvia: %.2f célula" % off)
		app.queue_free()
