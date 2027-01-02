extends RefCounted
## #1616: o alcance de visão de Gráficos: até onde um prédio aparece com o modelo completo, pela velocidade de quem anda. Além disto fica a versão
## simples da cidade (#1600), que lê daqui o mesmo nível. Só números: quem desenha é o `building_renderer.gd`.

const NAMES: Array[String] = ["Perto", "Normal", "Longe", "Muito longe"]
const NORMAL := 1
const CELL_M := 1.5
const NEAR_M: Array[float] = [120.0, 210.0, 420.0, 900.0] ## o da cidade vizinha e o da que ficou para trás
const OWN_M: Array[float] = [300.0, INF, INF, INF] ## o da cidade em que se está: de fábrica, toda, como sempre foi
const MOST: Array[float] = [0.6, 1.0, 1.8, INF] ## quantas casas inteiras ao todo, pela conta da cidade em foco: as de perto tomam o lugar das mais longe
const LEAST := 300 ## ... e nunca menos que isto
const LEAD_S := 3.0 ## e mais o que se anda nestes segundos
const LEAD_MAX_M := 450.0
const SLACK := 1.25 ## o que já está de pé só sai além disto: quem anda na beira do alcance não faz a casa ir e vir

static var level := NORMAL


static func use(to: int) -> void:
	level = clampi(to, 0, NAMES.size() - 1)


## Até onde montar (células), com a velocidade `speed` (células por segundo de tela).
static func cells(own: bool, speed := 0.0) -> float:
	return (OWN_M[level] if own else NEAR_M[level]) / CELL_M + minf(speed * LEAD_S, LEAD_MAX_M / CELL_M)


## Quantas casas inteiras cabem à vista, com `own` na cidade em foco: de fábrica, o que ela sozinha já pesava.
static func most(own: int) -> float:
	return maxf(own, LEAST) * MOST[level]


## A vez de um prédio a `away` (do corpo ao meio dele, em células): o de perto e o da frente antes, o de trás por último. Menor = antes.
static func turn_of(away: Vector2, heading: Vector2) -> float:
	var far := away.length()
	return far if far < 0.01 else far * (1.0 - 0.6 * (away / far).dot(heading))
