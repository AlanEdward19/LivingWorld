extends RefCounted
## #689: a escada de escalas. Um só número, o NÍVEL (0 = o mapa do mundo, 1 = planeta inteiro, 2 = sistema, 3 = galáxia, 4 = multiverso),
## diz a altura visível em metros (interpolação monótona no LOGARITMO: a roda anda sempre o mesmo na tela) e, por ela, onde a câmera
## olha. Os vazios (do sistema às estrelas vizinhas são 5 ordens de grandeza) passam depressa; as cenas, devagar.

const MAP := 0.0
const PLANET := 1.0
const SYSTEM := 2.0
const STARS := 2.5
const GALAXY := 3.0
const MULTIVERSE := 4.0
const EDGE := 0.002 ## a beira de uma escala, do lado de baixo dela
const INNER_DISK := 0.74 ## raio do disco da galáxia dentro da bolha (raios de bolha)

## [botão, nível de destino, até que nível vale, título]
const RUNGS := [["Mapa", MAP, 0.35, "Região"], ["Planeta", PLANET, 1.35, "Planeta"], ["Sistema", SYSTEM, 2.25, "Sistema"], ["Estrelas", STARS, 2.7, "Estrelas vizinhas"], ["Galáxia", GALAXY, 3.45, "Galáxia"], ["Multiverso", MULTIVERSE, INF, "Multiverso"]]

## Inclinação de cada estação da viagem (rad): [nível, inclinação]. O jogador gira a partir daqui.
const PITCH := [[0.0, -0.61547], [0.35, -0.62], [1.0, -1.02], [2.0, -0.56], [2.5, -0.40], [3.0, -0.72], [4.0, -0.58]]
const FOV := [[0.0, 14.0], [0.45, 42.0], [4.0, 42.0]] ## começa quase ortogonal (a do mapa é) e abre ao subir
const TANGENT_SYSTEM := 4.0 ## décadas por nível no nó do sistema e no da galáxia: fixas, para a troca de alvo ali não mexer no zoom
const TANGENT_GALAXY := 2.0

var levels := PackedFloat64Array()
var logs := PackedFloat64Array()
var slopes := PackedFloat64Array()


## `map_height`: altura visível do mapa no zoom máximo; `radius`: raio do corpo em foco; `moons`: distância da lua mais longe (0 = sem);
## `system`: raio do sistema como desenhado; `galaxy`: raio da galáxia; `multiverse`: raio do conjunto de universos (m).
func setup(map_height: float, radius: float, moons: float, system: float, galaxy: float, multiverse: float) -> void:
	var full := radius * 2.9
	var top := maxf(system * 0.5, full * 2.0)
	var near_space := clampf(maxf(moons * 2.3, radius * 40.0), minf(full * 3.0, top), maxf(system * 0.12, full * 1.6))
	var knots := [[0.0, maxf(map_height, 1.0)], [0.62, radius * 0.30], [PLANET, full], [1.32, near_space], [SYSTEM, maxf(system * 2.1, near_space * 1.2)],
		[STARS, 6.5e17], [GALAXY, galaxy * 2.35], [MULTIVERSE, multiverse * 1.72]]
	levels.clear()
	logs.clear()
	for k in knots:
		levels.append(k[0])
		logs.append(log(float(k[1])) / log(10.0))
	slopes = _monotone_slopes()


## Fritsch-Carlson: inclinações que nunca deixam a curva voltar.
func _monotone_slopes() -> PackedFloat64Array:
	var n := levels.size()
	var out := PackedFloat64Array()
	out.resize(n)
	var d := PackedFloat64Array()
	for i in n - 1:
		d.append((logs[i + 1] - logs[i]) / (levels[i + 1] - levels[i]))
	for i in n:
		if i == 0:
			out[i] = d[0]
		elif i == n - 1:
			out[i] = d[n - 2]
		elif d[i - 1] * d[i] <= 0.0:
			out[i] = 0.0
		else:
			out[i] = 2.0 * d[i - 1] * d[i] / (d[i - 1] + d[i])
			if levels[i] == SYSTEM:
				out[i] = minf(TANGENT_SYSTEM, 3.0 * minf(d[i - 1], d[i]))
			elif levels[i] == GALAXY:
				out[i] = minf(TANGENT_GALAXY, 3.0 * minf(d[i - 1], d[i]))
	return out


## O nível (<= 0) em que a vista tem `h` metros de altura: quem abre com o mapa aproximado sobe primeiro pelo próprio mapa.
func level_below(h: float) -> float:
	return minf(0.0, (log(maxf(h, 1e-3)) / log(10.0) - logs[0]) / slopes[0])


## Altura visível (m) no nível `u`. Abaixo de 0 a escada segue reta, na mesma inclinação: é o mapa se afastando até caber na tela.
func height(u: float) -> float:
	if u < 0.0:
		return pow(10.0, logs[0] + u * slopes[0])
	var x := minf(u, MULTIVERSE)
	var i := 0
	while i < levels.size() - 2 and x > levels[i + 1]:
		i += 1
	var w := levels[i + 1] - levels[i]
	var t := (x - levels[i]) / w
	var t2 := t * t
	var t3 := t2 * t
	var y := (2.0 * t3 - 3.0 * t2 + 1.0) * logs[i] + (t3 - 2.0 * t2 + t) * w * slopes[i] \
		+ (3.0 * t2 - 2.0 * t3) * logs[i + 1] + (t3 - t2) * w * slopes[i + 1]
	return pow(10.0, y)


## O nível (de 0 para cima) em que a vista tem `h` metros de altura.
func level_of(h: float) -> float:
	var low := 0.0
	var high := MULTIVERSE
	for _i in 24:
		var mid := (low + high) * 0.5
		if height(mid) < h:
			low = mid
		else:
			high = mid
	return high


## #1376: o nível depois de a altura mudar `decades` (log10): o mesmo tanto da tela em qualquer escala.
func stepped(u: float, decades: float) -> float:
	if decades == 0.0:
		return u
	var h := height(u) * pow(10.0, decades)
	return level_below(h) if h <= height(MAP) * (1.0 + 1e-6) else level_of(h)


## #1376: indo de um nível a outro, onde parar antes de trocar de escala (INF = é a mesma). Uma passagem por vez: a primeira do caminho.
static func edge(from: float, to: float) -> float:
	var out := INF
	for rung in RUNGS:
		var line: float = rung[2]
		if from < line and to >= line:
			return maxf(from, line - EDGE) # já encostado nela, fica onde está
		if from >= line and to < line:
			out = line
	return out


## Quantas vezes 10 a altura muda por nível em `u`.
func steepness(u: float) -> float:
	return absf(log(height(u + 0.005) / height(u - 0.005)) / log(10.0)) / 0.01


## O foco sai de um ponto e chega a outro a `distance` metros: fração já andada quando a vista tem `h` metros de altura. Cresce com
## h² e termina, já devagar, em h = k·distance: quanto maior o `k`, mais zoom a passagem ocupa e menos ela corre na tela (~1,8/k).
static func focus_share(h: float, distance: float, k: float) -> float:
	if distance <= 0.0:
		return 1.0
	var x := clampf(h / (k * distance), 0.0, 1.0)
	return x * x * (6.0 + x * (3.0 * x - 8.0))


## O maior `k` útil: a passagem precisa acabar antes de a vista ter `end` metros de altura.
static func ease_over(end: float, distance: float) -> float:
	return clampf(0.95 * end / maxf(distance, 1.0), 1.6, 6.0)


static func track(points: Array, u: float) -> float:
	if u <= points[0][0]:
		return points[0][1]
	for i in points.size() - 1:
		if u <= points[i + 1][0]:
			return lerpf(points[i][1], points[i + 1][1], smoothstep(0.0, 1.0, (u - points[i][0]) / (points[i + 1][0] - points[i][0])))
	return points[-1][1]


static func pitch_at(u: float) -> float:
	return track(PITCH, u)


static func fov_at(u: float) -> float:
	return track(FOV, u)


## Quanto a galáxia em foco ainda é a de volume (1) e não o disco dentro da bolha do universo dela (0): a soma dos dois é sempre uma só.
static func whole_galaxy(u: float) -> float:
	return smoothstep(2.66, 2.84, u) * (1.0 - smoothstep(3.30, 3.52, u))


## Raio do disco dentro da bolha em foco (raios de bolha): nasce do tamanho da galáxia de verdade, no lugar dela, e daí cresce com o zoom
## até o das outras.
static func disk_in_bubble(u: float, real: float) -> float:
	return lerpf(real, INNER_DISK, settled(u))


## 0 = a galáxia da bolha em foco como na vista da galáxia; 1 = no jeito próprio de cada bolha (giro e inclinação).
static func settled(u: float) -> float:
	return smoothstep(3.46, 3.95, u)


## Presença 0..1 de uma camada que entra entre `a`..`b` e sai entre `c`..`d`.
static func window(u: float, a: float, b: float, c: float, d: float) -> float:
	return smoothstep(a, b, u) * (1.0 - smoothstep(c, d, u))


## O degrau da escada em que a vista está (índice em RUNGS): o título e o botão aceso saem daqui, nunca discordam.
static func rung(u: float) -> int:
	var i := 0
	while i < RUNGS.size() - 1 and u >= RUNGS[i][2]:
		i += 1
	return i


## O nome da escala na tela.
static func title(u: float) -> String:
	return RUNGS[rung(u)][3]
