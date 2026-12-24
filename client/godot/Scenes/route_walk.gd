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

var cells: Array = [] ## Vector2i da rota, como veio
var points := PackedVector3Array()
var ground := PackedFloat32Array() ## #308: a altura do chão em cada ponto; vazio no mundo plano
var along := PackedFloat32Array() ## distância acumulada até cada ponto
var total := 0.0
var start_tick := 0.0
var end_tick := 0.0
var cursor := 0 ## trecho atual (só avança: busca O(1) amortizada)
var position := Vector3.ZERO
var heading := Vector3.ZERO
var start_offset := Vector3.ZERO
var done := false
var done_at := INF ## #1129: o tick em que se viu a chegada: dali em diante o ponto não muda e `step` não refaz a conta
var taper := 0.0 ## 0 nas pontas e 1 no meio (o desvio de AD-197r some nas pontas: chega e sai do lugar exato)
var pace := 0.0 ## #597: células por hora do mundo (o passo da perna do motor); a caminhada inteira anda nele
var lead := 0.0 ## #597: o trecho de onde estava desenhado até o começo da rota (0 quando perto: o BLEND cobre)
var from_tick := 0.0 ## #597: de quando o boneco anda (a saída do motor; `hold` a adia para a hora em que a perna chegou ao desenho)


## Monta a caminhada; false se não dá para andar (menos de duas células ou chegada antes da saída). `via`: por onde o boneco ainda passa
## até o começo da rota (#838: o fim da perna anterior, que ele não acabou de andar); vazio = em linha reta.
func setup(route_cells: Array, start: float, arrival: float, from: Vector3, heights: Dictionary = {}, via := PackedVector3Array()) -> bool:
	if route_cells.size() < 2 or arrival <= start:
		return false
	cells = route_cells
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
	start_offset = offset if first == 0 else Vector3.ZERO
	position = from
	return true


## #308: o relevo mudou no meio da caminhada (um lote nivelado): cada ponto fica à mesma altura do chão de agora.
func relift() -> void:
	for i in ground.size():
		var now := Grid.lift_at(points[i].x, points[i].z)
		points[i].y += now - ground[i]
		ground[i] = now


## #597: o passo da perna em m/s de mundo (o que o boneco anda; o mesmo com o trecho de chegada até a rota).
func pace_mps() -> float:
	return pace * Grid.cell_meters / 3600.0


## #597: a perna chegou ao boneco já desenhado com o relógio em `now`, depois da saída: anda dali no passo da perna (atrás do motor o que
## o atraso leva) em vez de saltar o que o motor já andou. A 60×, meio segundo real de atraso eram 30 s de mundo: 40 m num quadro.
func hold(now: float) -> void:
	from_tick = maxf(start_tick, now)


func same(route_cells: Array, start: float, arrival: float) -> bool:
	return is_equal_approx(start, start_tick) and is_equal_approx(arrival, end_tick) and route_cells == cells


## Fração da caminhada no tick do mundo (0 na saída, 1 no fim; sem trecho de chegada, o fim é a chegada do motor).
func fraction(tick: float) -> float:
	return clampf((tick - from_tick) * pace / total, 0.0, 1.0) if total > 0.0 else 1.0


## Põe `position`/`heading` no ponto da rota em que o boneco está neste tick: o que o passo da perna anda desde a saída.
func step(tick: float) -> void:
	if done and tick >= done_at:
		return
	var d := fraction(tick) * total
	var last := points.size() - 1
	while cursor < last - 1 and along[cursor + 1] < d:
		cursor += 1
	var a := points[cursor]
	var b := points[cursor + 1]
	var segment := along[cursor + 1] - along[cursor]
	var f := clampf((d - along[cursor]) / segment, 0.0, 1.0) if segment > 0.0 else 1.0
	heading = b - a
	position = a.lerp(b, f)
	taper = clampf(minf(d, total - d) / 0.5, 0.0, 1.0) if total > 0.0 else 0.0
	if total > 0.0 and heading.length_squared() > 0.0001:
		position += Vector3(-heading.z, 0, heading.x).normalized() * LANE * taper
	if d < BLEND:
		position += start_offset * (1.0 - d / BLEND)
	if not ground.is_empty(): # #308: entre duas células o corpo pisa a encosta, não a corda reta entre elas
		position.y += Grid.lift_at(position.x, position.z) - lerpf(ground[cursor], ground[cursor + 1], f)
	done = d >= total
	done_at = tick if done else INF


## #838: os pontos desta rota que o boneco ainda não alcançou, sem o último, se a próxima (`next_cells`) sai de onde esta acaba.
func tail_to(next_cells: Array) -> PackedVector3Array:
	if done or cells[cells.size() - 1] != next_cells[0]:
		return PackedVector3Array()
	return points.slice(cursor + 1, points.size() - 1)


## O que falta andar: o ponto desenhado agora e as células adiante (para a linha da rota no chão).
func remaining(from: Vector3) -> PackedVector3Array:
	var out := PackedVector3Array([from])
	for i in range(cursor + 1, points.size()):
		out.append(points[i])
	return out
