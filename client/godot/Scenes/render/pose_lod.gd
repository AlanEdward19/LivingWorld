## #564 (AD-394): LOD da pose pelo tamanho na TELA, não pelo zoom da isométrica nem pelo número de pessoas da cidade. Antes, na vista
## de gente (3ª/1ª pessoa), a vila de até 150 pessoas posava todo mundo a cada quadro (até quem estava atrás da câmera: ~150 poses,
## 25 a 38 FPS) e a cidade de mais de 150 virava tronco sem braços até colado no corpo (o zoom da isométrica valia na 3ª pessoa).
## Agora, por quadro: fora da tela ninguém posa; quem ocupa ≥ FULL_FRAC da altura da tela posa todo quadro (perto da câmera: pose e
## animação completas); menor que isso posa a cada 2 a 4 quadros (o tempo pulado se acumula: o passo não muda, só a frequência) e
## no máximo `BUDGET` desses por quadro. Na vista de gente, numa multidão, quem fica menor que FAR_FRAC vira a figura de longe (AD-189).
extends RefCounted

const FULL_FRAC := 0.09 ## fração da altura da tela a partir da qual a pose é refeita todo quadro (~100 px em 1080p; ~9 células na 3ª pessoa)
const HALF_FRAC := 0.045 ## acima disso, a cada 2 quadros
const QUARTER_FRAC := 0.022 ## acima disso, a cada 3; abaixo, a cada 4 (parado, o dobro: a respiração é lenta)
const FAR_FRAC := 0.035 ## vista de gente, multidão: abaixo disso a pessoa é a figura de longe (tronco e cabeça, juntada na malha da #527)
const FAR_BACK := 1.3 ## histerese: volta a ter braços e pernas só acima de FAR_FRAC × isto (não pisca na borda)
const MIN_FRAC := 0.008 ## menor que isto (~9 px) ninguém vê o gesto: não posa
const SPRINT_MPS := 9.0 ## #1188: m/s de mundo acima dos quais ninguém corre a pé (o `FAST_MPS` de `speed_feel.gd`)
const SPRINTERS := 6 ## quantos desses, os maiores na tela, posam em todo quadro (como o rastro inteiro, `speed_streaks.MOST`); saem do BUDGET
const BUDGET := 24 ## poses de quem NÃO está perto por quadro (as de perto não entram na conta)
const BODY_UNITS := 1.15 ## altura do boneco adulto (escala 1) em unidades, do pé ao topo da cabeça
const MARGIN := 0.6 ## unidades a mais em volta do corpo no teste da tela: braço estendido e a câmera que gira no quadro

var active := false ## há câmera: sem ela (testes sem árvore, servidor) vale o raio de antes
var ortho := true
var _inv := Transform3D.IDENTITY
var _half_h := 1.0 ## ortogonal: meia altura vista (unidades)
var _half_w := 1.0
var _tan_v := 1.0 ## perspectiva: tangente do meio campo vertical
var _tan_h := 1.0
var _slack_v := 1.0 ## sqrt(1 + tan²): a distância ao plano lateral do tronco de visão, para a esfera do corpo
var _slack_h := 1.0
var _size := 1.0


## Uma vez por quadro, antes de classificar as pessoas. `camera` nula desliga (todos "na tela", como antes).
func begin(camera: Camera3D, aspect: float) -> void:
	active = camera != null and camera.is_inside_tree()
	if not active:
		return
	aspect = aspect if aspect > 0.01 else 16.0 / 9.0
	_inv = camera.global_transform.affine_inverse()
	ortho = camera.projection == Camera3D.PROJECTION_ORTHOGONAL
	_size = maxf(camera.size, 0.01)
	_half_h = _size * 0.5
	_half_w = _half_h * aspect
	_tan_v = tan(deg_to_rad(clampf(camera.fov, 1.0, 179.0)) * 0.5)
	_tan_h = _tan_v * aspect
	_slack_v = sqrt(1.0 + _tan_v * _tan_v)
	_slack_h = sqrt(1.0 + _tan_h * _tan_h)


## Fração da altura da tela que a pessoa ocupa (0 = fora da tela). `scale_y` é a escala do corpo (criança menor).
func screen_frac(at: Vector3, scale_y: float) -> float:
	if not active:
		return 1.0
	var height := BODY_UNITS * maxf(scale_y, 0.1)
	var local := _inv * (at + Vector3(0, height * 0.5, 0))
	var radius := height * 0.6 + MARGIN
	if ortho:
		if absf(local.x) > _half_w + radius or absf(local.y) > _half_h + radius:
			return 0.0
		return height / _size
	var depth := -local.z
	if depth < -radius:
		return 0.0 # atrás da câmera
	if absf(local.x) > maxf(depth, 0.0) * _tan_h + radius * _slack_h or absf(local.y) > maxf(depth, 0.0) * _tan_v + radius * _slack_v:
		return 0.0
	return height / (2.0 * maxf(depth, 0.05) * _tan_v)


## #1188: o mesmo tamanho na tela, para a malha do corpo, também de quem está fora dela (`screen_frac` dá zero): em perspectiva, o que teria de
## frente àquela distância, sem passar de `UNSEEN` (a malha cheia é de quem se vê); na isométrica, cai depressa com o quanto ela teria de abrir (no
## zoom máximo a cidade inteira pedia a malha de perto).
const UNSEEN := 0.43
static func size_frac(camera: Camera3D, at: Vector3, scale_y: float, aspect: float) -> float:
	var height := BODY_UNITS * maxf(scale_y, 0.1)
	var local := camera.global_transform.affine_inverse() * (at + Vector3(0, height * 0.5, 0))
	if camera.projection == Camera3D.PROJECTION_ORTHOGONAL:
		var size := maxf(camera.size, 0.01)
		var open := maxf(size, 2.0 * maxf(absf(local.y) - height, (absf(local.x) - height) / maxf(aspect, 0.01)))
		return height / size * pow(size / open, 6.0)
	var tan_v := tan(deg_to_rad(clampf(camera.fov, 1.0, 179.0)) * 0.5)
	var seen := -local.z > 0.0 and absf(local.x) < -local.z * tan_v * aspect + height and absf(local.y) < -local.z * tan_v + height
	var frac := height / (2.0 * maxf(-local.z if seen else local.length(), 0.05) * tan_v)
	return frac if seen else minf(frac, UNSEEN)


const POSE_S := 0.008 ## #1188: perto da câmera, nenhuma pose dura menos que isto

## #1188: de quantos em quantos quadros posa quem está perto, com o quadro de `beat` s: todo quadro até 125 FPS; acima disso as poses se
## revezam, sempre mais de 60 por segundo. O corpo anda em todo quadro.
static func skip_for(beat: float) -> int:
	return clampi(ceili(POSE_S / maxf(beat, 0.0001)), 1, 8)


const SPREAD_S := 0.0168 ## #1188: a fila de quem não está perto se divide pelos quadros que cabem num quadro de 60 FPS (até 6). Como entra gente o
## tempo todo, a espera de cada um pode passar disso; o teste não deixa chegar a 0,1 s.

## #1188: por quantos quadros se divide a fila de quem não está perto: todos de uma vez até 60 FPS; acima disso, aos poucos (as poses que caíam juntas
## num quadro só eram os quadros mais lentos).
static func spread_for(beat: float) -> int:
	return clampi(floori(SPREAD_S / maxf(beat, 0.0001)), 1, 6)


## A cada quantos quadros a pose é refeita para quem ocupa `frac` da tela (1 = todo quadro). Parado, o dobro fora de perto.
static func stride_for(frac: float, moving: bool) -> int:
	if frac >= FULL_FRAC:
		return 1
	var stride := 2 if frac >= HALF_FRAC else (3 if frac >= QUARTER_FRAC else 4)
	return stride if moving else stride * 2


## Vista de gente: a pessoa é a figura de longe? (`was` = já era; a histerese evita piscar na borda.)
static func far_for(frac: float, was: bool) -> bool:
	return frac < FAR_FRAC * (FAR_BACK if was else 1.0)
