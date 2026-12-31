extends RefCounted
## Caminhada de UM boneco pela rota que o motor mandou (AD-181, `npc.route` + `routeArrivalTick`). O motor só move o NPC na
## chegada; quem anda célula a célula é o cliente: a posição é a fração do tempo da viagem (início da ação → chegada) no
## relógio do mundo (`route_clock.gd`), ao longo do comprimento real da rota (diagonal mais longa que reta). Pausa congela
## porque o relógio para; 200× só chega mais rápido. Só visual (autorizado): o boneco anda pela DIREITA da rua (quem vem
## de frente passa ao lado, não por dentro) e sai do lugar em que estava desenhado sem salto. Sem alocação por quadro.
## AD-185: a saída é a `routeDepartedTick` do motor; as células de `routeOver` ficam na altura de quem passa por cima (escada,
## laje, telhado): o trecho entre o chão e a célula alta é a subida.
## #597 (AD-406): o boneco anda no PASSO do motor (comprimento da rota / tempo da perna, com o corpo, a idade e a carga da pessoa), nunca
## mais rápido. Desenhado longe do começo da rota (o posto de trabalho fora do prédio: o motor sai da porta), anda até ela no mesmo
## passo e chega depois da chegada do motor o que esse trecho leva; antes, saltava 20–40 m no quadro da saída. A perna que chega com o
## relógio já depois da saída (o delta atrasado, o relógio da rota à frente do motor) começa de onde o boneco está, sem pular o trecho.

const Grid := preload("res://Scenes/grid.gd")

const LANE := 0.14 ## afastamento para a direita do rumo, no meio do trecho (some nas pontas)
const BLEND := 0.6 ## em quantas células o boneco sai de onde estava desenhado e entra na rota
const NEAR := 0.2 ## #597: até tanto (células) do começo, o BLEND cobre; além, anda até a rota no passo (o BLEND de 1,5 célula em 0,6 corria 3×)
const CORNER := 0.5 ## #660 (AD-418): em quantas células antes e depois de cada esquina o lado da faixa (LANE) vira de um trecho para o outro

var cells: Array = [] ## Vector2i da rota, como veio
var points := PackedVector3Array()
var ground := PackedFloat32Array() ## #308: a altura do chão em cada ponto; vazio no mundo plano
var along := PackedFloat32Array() ## distância acumulada até cada ponto
var total := 0.0
var start_tick := 0.0
var end_tick := 0.0
var cursor := 0 ## trecho atual (só avança: busca O(1) amortizada)
var position := Vector3.ZERO
var centre := Vector3.ZERO ## o ponto no eixo da rota, sem a faixa
var heading := Vector3.ZERO
var start_offset := Vector3.ZERO
var done := false
const ARRIVE := 1.2 ## #653: em quantas células do fim o boneco vai da rota para o lugar dele na célula
var arriving := 0.0 ## 0 longe do fim, 1 na chegada
var done_at := INF ## #1129: o tick em que se viu a chegada: dali em diante o ponto não muda e `step` não refaz a conta; INF de novo quando a hora ou o passo da rota mudam
var taper := 0.0 ## 0 nas pontas e 1 no meio (o desvio de AD-197r some nas pontas: chega e sai do lugar exato)
var pace := 0.0 ## #597: células por hora do mundo (o passo da perna do motor); a caminhada inteira anda nele
var lead := 0.0 ## #597: o trecho de onde estava desenhado até o começo da rota (0 quando perto: o BLEND cobre)
const YIELD := 0.75 ## #653: quem dá passagem anda a um quarto do passo (nunca para trás)
var lane := LANE ## #653: a faixa de quem anda na rua; 0 para quem vai pelo ar
var lane_goal := LANE ## #653: para onde a faixa vai aos poucos quando a pessoa decola ou pousa no meio da rota
const LANE_MPS := 0.7 ## m/s de mundo com que ela vai (o mesmo do desvio, `NpcActor.AVOID_MPS`): de uma vez eram 0,21 m de lado num quadro
var give := 0.0 ## #653: horas de mundo que ainda atrasa para abrir espaço atrás de quem está logo à frente (`npc_renderer._passing`)
var halt := 0.0 ## #653: horas de mundo que ainda fica de pé, à espera de quem está onde não cabem dois; cada olhada (`npc_renderer._fit`) renova
var meet := 0.0 ## #653: o desvio (células, + = direita) que escolheu na última olhada para quem vem de frente (`npc_renderer._meeting`)
var meet_right := Vector3.ZERO ## ... e para que lado é a direita dele no ponto do encontro
var meeting := false ## ... e se vinha alguém
const MEET_LEGS := 24 ## trechos, dos dois juntos, que `closest` olha no máximo
const FACING := -0.3 ## cosseno entre os rumos: abaixo disto, um vem de frente para o outro
var early := 0.0 ## #653: horas que anda à frente do motor, porque estava à vista quando o relógio voltou a ele (`npc_renderer._keep_place`)
var due := 0.0 ## #615: a hora de saída que o põe onde o motor o tem agora (descontado o trecho até a rota; na fila, atrás de quem vai na frente)
const CATCH := 0.10 ## #615: quanto do passo a mais (ou a menos, se está adiantado) para voltar ao ponto do motor: um passo vivo, sem corrida nem salto
const HURRY := 0.3 ## ... enquanto deve o que esperou por alguém: aperta o passo, como quem se atrasou
const BRISK_MPS := 2.1 ## ... sem passar disto (m/s de mundo): quem já anda depressa só anda vivo (`CATCH`), ninguém corre para se acertar com o motor
const EASE := 0.4 ## ... e quanto do passo deixa de andar quem está adiantado (o relógio voltou com ele à vista): anda devagar, ainda um passo de gente
const AHEAD_S := 2.0 ## ... mais adiantado que isto (segundos de mundo), para de pé até o motor o alcançar, em vez de arrastar o passo
var owed := 0.0 ## horas de mundo que perdeu a esperar e a ceder e ainda não recuperou
const SLACK := 0.3 ## unidades: a menos disto do ponto do motor ninguém corrige o passo
const CLEAR_S := 4.0 ## segundos de mundo sem esperar nem ceder a ninguém, antes de recuperar: senão encostava de novo em quem deixou passar
var _crowded := -INF ## o tick em que esperou ou cedeu pela última vez
var _last_tick := INF
var own := false ## #653: a perna nasceu no cliente (`npc_renderer._go`: da entrada ao posto), na hora do desenho: a hora do motor não diz nada dela
var _walked := 0.0 ## #653: quanto já andou (unidades), no último `step`
var waiting := false ## #653: de pé onde está: espera a vez atrás de quem sai junto (`leave_after`) ou quem está no vão (`stand`)
var from_tick := 0.0: ## #597: de quando o boneco anda (a saída do motor; `hold` a adia para a hora em que a perna chegou ao desenho)
	set(value):
		if value != from_tick:
			from_tick = value
			done_at = INF # #1129: a rota andou no tempo: a chegada vista antes já não vale


## Monta a caminhada; false se não dá para andar (menos de duas células ou chegada antes da saída). `via`: por onde o boneco ainda passa
## até o começo da rota (#838: o fim da perna anterior, que ele não acabou de andar); vazio = em linha reta.
func setup(route_cells: Array, start: float, arrival: float, from: Vector3, heights: Dictionary = {}, via := PackedVector3Array()) -> bool:
	if route_cells.size() < 2 or arrival <= start:
		return false
	cells = route_cells
	_segment = -1
	start_tick = start
	from_tick = start
	end_tick = arrival
	var offset: Vector3 = from - Grid.to_world(route_cells[0], float(heights.get(0, 0.0)))
	offset.y = 0.0
	var first := 0 if offset.length() <= NEAR else 1 + via.size() # #597: fora do começo (o lugar no anel da célula, o posto): o ponto desenhado entra na frente da rota
	points.resize(route_cells.size() + first)
	along.resize(route_cells.size() + first)
	if first > 0:
		points[0] = Grid.on_ground(from, minf(float(heights.get(0, 0.0)), 0.0)) # #308: quem sai de um lugar de gruta parte do piso dela
		for i in via.size():
			points[i + 1] = via[i]
	for i in route_cells.size():
		points[i + first] = Grid.to_world(route_cells[i], float(heights.get(i, 0.0)))
	for i in points.size():
		along[i] = 0.0 if i == 0 else along[i - 1] + points[i].distance_to(points[i - 1])
	ground = PackedFloat32Array()
	if Grid.hilly():
		for point in points:
			ground.append(Grid.lift_at(point.x, point.z))
	total = along[points.size() - 1]
	lead = along[first]
	pace = (total - lead) / (arrival - start)
	if pace <= 0.0: # rota sem comprimento (células repetidas): o trecho de chegada no tempo da perna
		pace = total / (arrival - start)
	due = start - lead / pace if pace > 0.0 else start
	start_offset = offset if first == 0 else Vector3.ZERO
	position = from
	centre = from
	return true


## #308: o relevo mudou no meio da caminhada (um lote nivelado): cada ponto fica à mesma altura do chão de agora.
func relift() -> void:
	for i in ground.size():
		var now := Grid.lift_at(points[i].x, points[i].z)
		points[i].y += now - ground[i]
		ground[i] = now
	_segment = -1 # o rumo guardado do trecho era o das alturas de antes
	done_at = INF # #1129: e o ponto de quem já chegou também


## #597: o passo da perna em m/s de mundo (o que o boneco anda; o mesmo com o trecho de chegada até a rota).
func pace_mps() -> float:
	return pace * Grid.cell_meters / 3600.0


## #597: a perna chegou ao boneco já desenhado com o relógio em `now`, depois da saída: anda dali no passo da perna (atrás do motor o que
## o atraso leva) em vez de saltar o que o motor já andou. A 60×, meio segundo real de atraso eram 30 s de mundo: 40 m num quadro.
func hold(now: float) -> void:
	from_tick = maxf(start_tick, now)


## #653: sai `gap` células atrás de quem está na frente na fila (`ahead`: quando ele saiu e o passo dele). Quem sai junto da mesma porta fazia
## a mesma rota no mesmo instante e a família ia uma pessoa dentro da outra o caminho todo. Quem é mais rápido e chegou depois à fila vai no passo de quem está na
## frente até o mesmo destino, em vez de atravessá-lo.
func leave_after(ahead: RefCounted, gap: float) -> void:
	if pace > ahead.pace and cells[cells.size() - 1] == ahead.cells[ahead.cells.size() - 1]:
		pace = ahead.pace
		done_at = INF
	from_tick = maxf(from_tick, ahead.from_tick + gap / minf(ahead.pace, pace))
	due = maxf(due, ahead.due + gap / minf(ahead.pace, pace))


func same(route_cells: Array, start: float, arrival: float) -> bool:
	return is_equal_approx(start, start_tick) and is_equal_approx(arrival, end_tick) and route_cells == cells


## Fração da caminhada no tick do mundo (0 na saída, 1 no fim; sem trecho de chegada, o fim é a chegada do motor).
func fraction(tick: float) -> float:
	return clampf((tick - from_tick) * pace / total, 0.0, 1.0) if total > 0.0 else 1.0


## Põe `position`/`heading` no ponto da rota em que o boneco está neste tick: o que o passo da perna anda desde a saída.
func step(tick: float) -> void:
	if done and tick >= done_at:
		return
	if lane != lane_goal:
		lane = move_toward(lane, lane_goal, maxf(tick - _last_tick, 0.0) * 3600.0 * LANE_MPS / Grid.cell_meters)
	if halt > 0.0 or give > 0.0: # quem anda sozinho não espera nem cede
		_fall_back(tick)
		_crowded = tick
	elif from_tick != due and not own and tick > maxf(_last_tick, from_tick) and tick > _crowded + CLEAR_S / 3600.0:
		_catch_up(tick - maxf(_last_tick, from_tick))
	_last_tick = tick
	waiting = tick < from_tick or halt > 0.0
	var d := clampf((tick - from_tick) * pace, 0.0, total)
	if d > _ends or cursor != _segment: # noutro trecho: o rumo e os lados dele são contados uma vez, e não a cada quadro
		_enter(d)
	var into := maxf(d - _begins, 0.0) # o relógio que volta sem `rewind` deixa `d` antes do trecho (o cursor só avança): fica no começo dele
	var left_here := _ends - d
	position = points[cursor] + heading * clampf(into * _per_length, 0.0, 1.0) if _per_length > 0.0 else points[cursor + 1]
	centre = position
	var to_go := total - d
	taper = 1.0
	if d < 0.5 or to_go < 0.5:
		taper = maxf(minf(d, to_go) / 0.5, 0.0)
	if _walks_side: # #660 (AD-418): o lado da faixa é o do trecho, e perto da esquina vai até o ponto em que as duas faixas se cruzam (`_corner`)
		if into < _reach:
			position += _here.lerp(_before, 1.0 - into / _reach) * lane * taper
		elif left_here < _reach:
			position += _here.lerp(_after, 1.0 - left_here / _reach) * lane * taper
		else:
			position += _here * lane * taper
	if d < BLEND:
		position += start_offset * (1.0 - d / BLEND)
	if not ground.is_empty(): # #308: entre duas células o corpo pisa a encosta, não a corda reta entre elas
		position.y += Grid.lift_at(position.x, position.z) - (lerpf(ground[cursor], ground[cursor + 1], clampf(into * _per_length, 0.0, 1.0)) if _per_length > 0.0 else ground[cursor + 1])
	arriving = 0.0 if to_go >= ARRIVE else clampf(1.0 - to_go / ARRIVE, 0.0, 1.0)
	_walked = d
	done = d >= total
	done_at = tick if done else INF


## #615: o atraso (o delta que chegou tarde, o trecho até a rota, a espera) some aos poucos num passo mais vivo, e a dianteira num passo mais
## calmo. Antes ficava até o fim da rota: a pessoa era desenhada dezenas de metros atrás de onde o motor a tem.
func _catch_up(passed: float) -> void:
	var was := from_tick
	if (due - from_tick) * 3600.0 > AHEAD_S:
		stand(0.0)
		waiting = true
		return
	var goal := clampf(from_tick, due - SLACK / pace, due + SLACK / pace)
	from_tick = move_toward(from_tick, goal, passed * (EASE if goal > from_tick else (_hurry() if owed > 0.0 else CATCH)))
	owed = 0.0 if from_tick == goal else maxf(0.0, owed - absf(from_tick - was))
	if early > 0.0:
		early = maxf(0.0, early - maxf(from_tick - was, 0.0))


## #615: quanto do passo a mais anda quem deve uma espera.
func _hurry() -> float:
	return clampf(BRISK_MPS * 3600.0 / (Grid.cell_meters * pace) - 1.0, CATCH, HURRY)


## #653: o que a espera (`halt`) e a passagem (`give`) atrasam desde o último quadro.
func _fall_back(tick: float) -> void:
	var passed := tick - maxf(_last_tick, from_tick)
	if halt > 0.0 and passed > 0.0:
		var stood := minf(halt, passed)
		var over := maxf(due - from_tick, 0.0) # o que a espera devolve ao motor não é atraso
		from_tick += stood
		owed += maxf(stood - over, 0.0)
		early = maxf(0.0, early - stood)
		halt -= stood
		passed -= stood
	if give > 0.0 and passed > 0.0:
		var late := minf(give, passed * YIELD)
		from_tick += late
		owed += late
		give -= late


var _segment := -1 ## #653: o trecho destes números (muda a cada célula andada, não a cada quadro)
var _begins := 0.0
var _ends := -1.0
var _per_length := 0.0 ## 1 / comprimento; 0 no trecho sem comprimento
var _reach := 0.0 ## até onde, das pontas do trecho, o lado é misturado com o do vizinho; 0 se os três são o mesmo (a reta)
var _walks_side := false
var _here := Vector3.ZERO ## a direita deste trecho, a da esquina de antes e a da de depois
var _before := Vector3.ZERO
var _after := Vector3.ZERO


## O trecho em que está o ponto `d` da rota, daqui para a frente, e o que dele não muda de um quadro para outro.
func _enter(d: float) -> void:
	var last := points.size() - 1
	while cursor < last - 1 and along[cursor + 1] < d:
		cursor += 1
	_segment = cursor
	_begins = along[cursor]
	_ends = along[cursor + 1]
	heading = points[cursor + 1] - points[cursor]
	var length := _ends - _begins
	_per_length = 1.0 / length if length > 0.0 else 0.0
	_walks_side = total > 0.0 and heading.length_squared() > 0.0001
	_reach = 0.0
	if _walks_side:
		_here = _side(cursor)
		_before = _corner(_here, _side(cursor, -1))
		_after = _corner(_here, _side(cursor, 1))
		if _before != _here or _after != _here:
			_reach = minf(CORNER, length * 0.5)


## #1121: onde a faixa dobra, na esquina entre os lados `a` e `b`: o ponto em que as duas faixas se cruzam. A meio caminho entre os lados, como era,
## ela encolhia para 0,7 da largura e quem se encontrava na quina passava a 0,25 m. Na volta em U não há esse ponto: a meio.
static func _corner(a: Vector3, b: Vector3) -> Vector3:
	var turn := a.dot(b)
	return (a + b) / (1.0 + turn if turn > -0.2 else 2.0)


## A direita do trecho `i` (`by` 0), ou do primeiro trecho com comprimento antes (-1) ou depois (+1) dele, pulando as células repetidas.
## Sem vizinho (a ponta da rota), a do próprio trecho.
func _side(i: int, by := 0) -> Vector3:
	var j := i + by
	while j >= 0 and j + 1 < points.size():
		var h := points[j + 1] - points[j]
		h.y = 0.0
		if h.length_squared() > 0.0001:
			return Vector3(-h.z, 0, h.x).normalized()
		if by == 0:
			return Vector3.ZERO
		j += by
	return _side(i) if by != 0 else Vector3.ZERO


## #653: não cabe ao lado de quem está parado à frente: fica de pé mais `hours`. Não atravessa ninguém: espera enquanto a olhada seguinte pedir.
func stand(hours: float) -> void:
	var over := 0.0 if own else due - from_tick # #615: quem está adiantado fica de pé até o motor o alcançar
	halt = maxf(hours, over if over * 3600.0 > AHEAD_S else 0.0)


## #653: o relógio voltou e esta pessoa vai com ele: o trecho em que está é procurado de novo desde o começo.
func rewind() -> void:
	cursor = 0
	done_at = INF
	from_tick = due # adiantada porque alguém a via, ou presa à hora de antes (`hold` com o relógio à frente: esperava dezenas de segundos de pé): sai na hora do motor
	halt = 0.0
	give = 0.0
	owed = 0.0
	early = 0.0


## #653: a perna do cliente segue de onde está, a contar de `now`. Nascida no pulo do tempo, com o relógio à frente do motor, ela sairia no
## futuro quando ele volta, e a pessoa ficava parada na entrada até o motor chegar lá.
func resume(now: float) -> void:
	var shift := now - _walked / pace - from_tick
	from_tick += shift
	start_tick += shift
	end_tick += shift
	due += shift
	_crowded = -INF
	early = 0.0


## #653: quanto falta andar (células).
func left() -> float:
	return maxf(0.0, total - along[cursor] - centre.distance_to(points[cursor]))


## #653: onde e quando esta pessoa e a de `its` ficam mais perto, nas próximas `hours` horas de mundo, se cada uma seguir a sua rota no seu
## passo e na sua faixa, sem desvio: x = (de cá para lá no chão, daqui a quantas horas), y = o rumo desta ali (e 1 se parou nos MEET_LEGS
## trechos antes do fim das horas: mais adiante pode haver outro ponto mais perto), z = o da outra. INF nas horas
## se ali não vêm de frente. Quem espera de pé (`halt`) conta parado. Só posição e passo: o ritmo dos quadros não entra.
func closest(its: RefCounted, hours: float) -> Basis:
	var none := Basis(Vector3(0.0, 0.0, INF), Vector3.ZERO, Vector3.ZERO)
	var its_pace: float = its.pace if its.halt <= 0.0 else its.pace * 0.0001
	if pace <= 0.0 or its_pace <= 0.0:
		return none
	var i := cursor
	var j: int = its.cursor
	var mine := _walked
	var theirs: float = its._walked
	var left_hours := hours
	var best := INF
	var at := Vector2.ZERO
	var when := 0.0
	var u_best := Vector2.ZERO
	var v_best := Vector2.ZERO
	var cut := 1.0
	for _n in MEET_LEGS:
		while i < points.size() - 2 and along[i + 1] - mine < 0.0001:
			i += 1
		while j < its.points.size() - 2 and its.along[j + 1] - theirs < 0.0001:
			j += 1
		var length := along[i + 1] - along[i]
		var its_length: float = its.along[j + 1] - its.along[j]
		if length <= 0.0 or its_length <= 0.0:
			cut = 0.0
			break
		var u := Vector2(points[i + 1].x - points[i].x, points[i + 1].z - points[i].z) / length
		var v := Vector2(its.points[j + 1].x - its.points[j].x, its.points[j + 1].z - its.points[j].z) / its_length
		var span := minf(minf((along[i + 1] - mine) / pace, (its.along[j + 1] - theirs) / its_pace), left_hours)
		var lane_here := lane * clampf(minf(mine + span * pace, total - mine) / 0.5, 0.0, 1.0)
		var its_lane: float = its.lane * clampf(minf(theirs + span * its_pace, its.total - theirs) / 0.5, 0.0, 1.0)
		var from := Vector2(points[i].x, points[i].z) + u * (mine - along[i]) + Vector2(-u.y, u.x) * lane_here
		var to: Vector2 = Vector2(its.points[j].x, its.points[j].z) + v * (theirs - its.along[j]) + Vector2(-v.y, v.x) * its_lane
		var rel := to - from
		var closing: Vector2 = v * its_pace - u * pace
		var speed := closing.length_squared()
		var t := clampf(-rel.dot(closing) / speed, 0.0, maxf(span, 0.0)) if speed > 0.0 else 0.0
		rel += closing * t
		var gap := rel.length_squared()
		if gap < best:
			best = gap
			at = rel
			when = hours - left_hours + t
			u_best = u
			v_best = v
		left_hours -= span
		mine += span * pace
		theirs += span * its_pace
		if left_hours <= 0.0 or mine >= total or theirs >= its.total:
			cut = 0.0
			break
	if best == INF or u_best.dot(v_best) > FACING:
		return none
	return Basis(Vector3(at.x, at.y, when), Vector3(u_best.x, u_best.y, cut), Vector3(v_best.x, v_best.y, 0.0))


## #653: o caminho daqui até `reach` células adiante, no eixo da rota: o ponto de agora e as esquinas. Para numa virada de mais de 60°: dali
## em diante o que é lado aqui passa a ser frente ou costas (`turns`: segue pelas viradas, para saber por onde ele ainda passa).
func ahead(reach: float, turns := false) -> PackedVector3Array:
	var out := PackedVector3Array([centre])
	var dir := Vector3(heading.x, 0, heading.z).normalized()
	var at := centre
	for i in range(cursor + 1, points.size()):
		var step_to := points[i] - at
		step_to.y = 0.0
		var length := step_to.length()
		if length < 0.0001:
			continue
		if not turns and step_to.dot(dir) < 0.5 * length:
			break
		out.append(at + step_to * minf(1.0, reach / length))
		reach -= length
		if reach <= 0.0:
			break
		at = points[i]
	if out.size() == 1:
		out.append(centre)
	return out


## #838: os pontos desta rota que o boneco ainda não alcançou, sem o último, se a próxima (`next_cells`) sai de onde esta acaba.
func tail_to(next_cells: Array) -> PackedVector3Array:
	if done or cells[cells.size() - 1] != next_cells[0]:
		return PackedVector3Array()
	return points.slice(cursor + 1, points.size() - 1)


## #653: os pontos desta rota por onde o boneco já passou, do mais perto ao mais longe, se a próxima (`next_cells`) sai de onde esta começou:
## quem é chamado de volta a meio do caminho volta por ele.
func back_to(next_cells: Array) -> PackedVector3Array:
	var first := points.size() - cells.size()
	if cells[0] != next_cells[0] or cursor <= first:
		return PackedVector3Array()
	var back := points.slice(first + 1, cursor + 1)
	back.reverse()
	return back


## #653: as células por onde o boneco já passou, da de agora à primeira (para voltar ao começo sem ir antes até o fim).
func passed_cells() -> Array:
	var out: Array = cells.slice(0, maxi(cursor - (points.size() - cells.size()), 0) + 1)
	out.append(Grid.to_cell(centre))
	out.reverse()
	if out.size() > 1 and out[0] == out[1]:
		out.pop_front()
	return out


## O que falta andar: o ponto desenhado agora e as células adiante (para a linha da rota no chão).
func remaining(from: Vector3) -> PackedVector3Array:
	var out := PackedVector3Array([from])
	for i in range(cursor + 1, points.size()):
		out.append(points[i])
	return out
