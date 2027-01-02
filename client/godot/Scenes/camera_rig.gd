extends Node3D
## Câmera do espectador, componente trocável: isométrica ortográfica para espectador e admin; com personagem encarnado,
## perspectiva em 3ª pessoa (padrão) ou 1ª pessoa (tecla C), o mouse olha (AD-197d, ADR-0049/0051). Mesma interface
## (pan/orbit/zoom_by/follow/release); `look` e `heading` só valem nos modos do jogador.
## NÃO conhece transporte: navegar nunca fala com o servidor. Só pede troca de escopo por sinal.

signal scope_requested(kind: String, ref_id: String)
signal beyond() ## #689: afastar além do mapa inteiro (a porta do cosmos)
signal mode_changed(mode: String) ## AD-197j: o app mostra a mira no centro e solta o cursor ao voltar à isométrica
signal see_through(ids: Dictionary) ## AD-197p: prédios entre a câmera da 3ª pessoa e o corpo (o app os deixa translúcidos)
signal opened(ids: Dictionary) ## AD-197s: prédios em que o corpo está (o telhado some de vez; a câmera olha de cima)

const Veil := preload("res://Scenes/render/arm_veil.gd")
const Grid := preload("res://Scenes/grid.gd")
const Dress := preload("res://Scenes/render/building_dress.gd") ## #641: a altura das paredes sob a caixa do prédio (o telhado começa ali)
const InteriorCamera := preload("res://Scenes/interior_camera.gd")
const ZoomFeel := preload("res://Scenes/zoom_feel.gd") ## #1376: o passo do zoom, igual ao do espaço
const PlayPrefs := preload("res://Scenes/play_prefs.gd") ## #574: sensibilidade, inversão e teclas das Opções
const HoldKey := preload("res://Scenes/hold_key.gd")
const Fallen := preload("res://Scenes/camera_fallen.gd") ## #1443: a vista de quem está caído

const ISO_PITCH := deg_to_rad(-35.264)
const ISO := "iso"
const HILL_TREE_M := 15.0 ## #308: a mata em cima do morro mais alto
const THIRD := "third"
const FIRST := "first"
const THIRD_DISTANCE_M := 4.5 ## metros atrás do personagem (AD-197r; AD-197s3: em metros do motor, a escala do mundo muda)
const OPEN_M := 1.1 ## #214: e mais isto com o caminho de trás livre, na rua: quanto mais longe a câmera, menos o corpo cresce diante do prédio atrás dele
const OPEN_LENS := 11.0 ## a lente fecha o mesmo tanto: o corpo ocupa a tela como antes, e a cidade atrás dele fica perto do tamanho de verdade
const LOD_PX := 1.0 ## a tolerância de detalhe do projeto (`rendering/mesh_lod`), com a lente de sempre
const OPEN_BACK := 0.5 ## por segundo: a câmera se afasta sem se notar
const OPEN_WAIT_S := 3.5 ## s: com espaço de sobra por este tempo seguido ela volta a se afastar; o vão entre duas casas passa antes, e ela não vai e vem
const OPEN_AHEAD_S := 0.5 ## s: a parede que o giro alcança neste tempo já conta
const OPEN_IN := 8.0 ## por segundo: e chega logo (o deslize e o encurtar de sempre começam dos 4,5 m)
## AD-197r: a altura dos olhos sai do corpo (a altura em cm que o motor dá vira a escala do boneco), não de constante:
## olhos a 94% da altura, na escala do motor (adulto mediano de 1,70 m -> 1,6 m -> ~1,07 unidade; criança fica mais baixa).
const ADULT_HEIGHT_CM := 170.0
const EYE_RATIO := 0.94
const SHOULDER_M := 0.5 ## a 3ª pessoa mira acima do ombro (olho + isto, metros do corpo): o corpo cai no terço de baixo da tela e o horizonte aparece
const MIN_PITCH := deg_to_rad(-70.0)
const MAX_PITCH := deg_to_rad(35.0)
const LOOK_SPEED := 0.004 ## rad por pixel do mouse
const NEAR_THIRD_M := 0.075
const NEAR_FIRST_M := 0.05 ## #538: a própria cabeça não se desenha para a 1ª pessoa (camada): o plano perto é o de um olho (a mesa colada não some)
const OWN_HEAD_LAYER := 1 << 19 ## #538: a camada da própria cabeça na 1ª pessoa (npc_actor.gd): a câmera da 1ª pessoa não a vê
const ALL_LAYERS := (1 << 20) - 1
const HEAD_FRONT_M := 0.1 ## #538: o olho fica na frente da cabeça (do centro dela à face), não no meio: olhar para baixo vê o peito
const HILL_CLEAR_M := 0.4 ## #308: a câmera fica ao menos isto acima do chão da encosta
const EYE_CLEAR_M := 0.18 ## e o olho não chega mais perto que isto de uma parede por fora
const AWAIT_LIFT_M := 12.0 ## sem corpo para seguir (a pessoa nova chega no próximo delta) a 3ª pessoa fica no alto, nunca dentro de um prédio
const ROOM_ARM_M := 1.0 ## AD-197s2: dentro de casa a câmera fica no cômodo se couber isto atrás do corpo; senão sobe acima do telhado. #222: 1 m (de ombro, como em RPG); com 2 m quase nenhum cômodo cabia e a câmera ia a prumo
const NEAR_PERSON_M := 1.0 ## na 1ª pessoa quem está a menos disto do olho não se desenha (o espaçamento mínimo entre corpos parados é ~0,9 m)
const CEILING_M := 0.2 ## folga da câmera até o teto do andar
const INDOOR_SHOULDER := 0.3 ## #227: em casa a câmera fica na altura da cabeça (fração do ombro da 3ª pessoa de rua), não sobre o ombro
const INDOOR_ARM_OMEGA := 4.0 ## #250: o braço de dentro de casa (entrar, sair, girar) muda suave nos dois sentidos, sem salto
const INDOOR_ARM_SPEED := 5.0 ## #268: unidades/s: o enquadramento do cômodo muda sem arranco, mesmo ao passar de um cômodo pequeno a um grande
const INDOOR_TRANSITION_S := 0.8 ## depois de entrar ou sair, o braço segue a mola (não o encurtar rápido de quem bate na parede)
const INDOOR_FOV_BONUS := 12.0 ## graus a mais em cômodo apertado (a vista abre sem recuar a câmera)
const INDOOR_OMEGA := 3.5 ## rad/s: altura, FOV e inclinação de dentro de casa mudam suave (~0,8 s, sem salto)
## Distâncias em metros do motor viram unidades da grade (a escala do mundo muda): nada fixo na escala de hoje.
static func third_distance() -> float: return Grid.units(THIRD_DISTANCE_M)
static func near_third() -> float: return Grid.units(NEAR_THIRD_M)
static func min_arm() -> float: return Grid.units(MIN_ARM_M)
static func arm_margin() -> float: return Grid.units(ARM_MARGIN_M)
static func near_first() -> float: return Grid.units(NEAR_FIRST_M)
static func eye_clear() -> float: return Grid.units(EYE_CLEAR_M)
static func await_lift() -> float: return Grid.units(AWAIT_LIFT_M)
static func room_arm() -> float: return Grid.units(ROOM_ARM_M)
static func near_person() -> float: return Grid.units(NEAR_PERSON_M)
const MAX_DOWN := deg_to_rad(-83.0) ## AD-197s: olhando o corpo de cima, a câmera nunca passa da vertical

var mode := ISO
const BUILD_PITCH := deg_to_rad(-64.0) ## #264: a vista do modo comprar: de cima, ainda um pouco de lado para ver a altura dos móveis
var build_view := false ## #264: o modo comprar toma a câmera (o corpo não a segue enquanto ele está aberto)
var build_center := Vector3.ZERO
var build_size := 12.0
var build_yaw := 0.0
var build_pitch := BUILD_PITCH ## #266: só captura (passo `buylook`): a vista de comprar mais de lado para ver a altura dos móveis
var iso_pitch := ISO_PITCH ## #264: o modo comprar olha a casa de cima (mais a prumo que a isométrica); fora dele, a de sempre
var pitch := deg_to_rad(-15.0) ## olhar do jogador (só 1ª/3ª pessoa)

var target := Vector3(15, 0, 15)
var yaw := deg_to_rad(45.0)
var zoom_size := 22.0
var min_size := 3.0
var max_size := 48.0
var bubble_size := 29.0 ## acima disso, no mapa-múndi, NPC vira bolha
var city_enter_size := 9.0
var city_exit_size := 13.0
var scope_kind := "World"
## Injetada pelo app: ponto do mundo -> id da cidade sob ele ("" se nenhuma).
var city_at: Callable = func(_point: Vector3) -> String: return ""

## AD-197p: braço de mola da 3ª pessoa. `blockers` devolve os nós desenhados com a caixa (`meta box`) de cada prédio, qualquer que seja
## o tamanho; a câmera chega perto do corpo quando a parede ou o telhado ficaria no meio e volta devagar quando o caminho abre.
const MIN_ARM_M := 0.75
const ARM_MARGIN_M := 0.375
const ARM_RETURN := 3.0 ## por segundo: a volta é suave; a aproximação, imediata (nunca atravessa a parede)
var blockers: Callable = Callable()
var _boxes: Array = [] ## #641: os `blockers` deste quadro (o `_settle` os pede uma vez; a transição usa os mesmos)
## #641/#655: a fração do caminho da cabeça à câmera livre de prédio do mundo. É a rede de segurança do braço: o plano escolhe subida,
## ombro e braço, e as molas os misturam; a mistura pode passar por uma parede ou pelo telhado. Encurta com mola rápida a partir da folga
## larga (`arm_margin()`) e nunca passa da estreita (REACH_PAD_M: o plano perto, ~0,1 m, fica fora); volta devagar. Sem tremor: a conta
## é no caminho pedido (sem o encurtar), então o encurtar não realimenta a conta.
var _reach := 1.0
var _reach_hold := 0.0
var _reach_d := 0.0 ## #641: a distância desenhada da cabeça à câmera no quadro passado
var _reach_len := 0.0 ## e o tamanho do caminho pedido nele
const REACH_PAD_M := 0.15
const SLIDE_LEAD_M := 0.6 ## o deslize começa a esta folga do prédio: a câmera já vem descendo quando o beiral chega
const SLIDE_OMEGA := 5.0 ## por segundo: o deslize entra e sai suave (o `reach` segura enquanto isso)
const SLIDE_COMFORT := 0.75 ## o braço cheio que só desliza rente ao prédio e guarda isto da distância dispensa subir ou passar a ombro
var _slide := Vector3.ZERO ## #655: o quanto o fim do caminho sai do pedido para correr rente ao prédio (mundo)
const ENTER_S := 0.6
const ENTER_ARM_SPEED := 10.0 ## unidades/s
var _hop := Vector3.ZERO ## #655: o desvio da câmera para fora da parede enquanto entra em casa (mundo)
var _entering := 0.0 ## s restantes da entrada num prédio
var _street_k := 1.0 ## #655: 1 na rua, 0 dentro de casa (suave): entrar em casa não corta de uma vez o deslize nem a mira de rente à parede
var _slide_yaw := 0.0 ## e o giro da vista que isso dá: a câmera continua mirando o corpo
const GROUND_CLEAR_M := 0.25 ## a câmera da 3ª pessoa nunca desce a menos disto do chão
const REACH_SHORTEN := 25.0 ## por segundo (mola exponencial)
const REACH_RETURN := 0.6 ## fração do braço por segundo na volta (devagar: sem degrau quando o caminho fecha de novo)
const REACH_HOLD_S := 0.35 ## #641: segura o encurtar antes de voltar (beco: o caminho pedido mexe, a câmera não vai e volta)
var arm := 3.0 ## inicial; vira third_distance() ao entrar no modo
var third_scale := 1.0 ## #222: + e − (ou a rodinha) aproximam e afastam a 3ª pessoa: 0,4 a 1,8 do braço padrão
const THIRD_SCALE_MIN := 0.4
const THIRD_SCALE_MAX := 1.8
## #231: câmera de jogo. O braço, o seguir do corpo e o olhar são molas críticas (solução exata: o mesmo resultado em qualquer FPS).
const FOLLOW_OMEGA := 22.0 ## rad/s: segue o corpo com inércia curta (sem tremer, sem arrastar)
const AIM_OMEGA := 55.0 ## rad/s: olhar suavizado com atraso < 0,1 s (a mira não fica para trás)
const OTS_OMEGA := 8.0 ## rad/s: troca de ombro e retorno do ombro
const ARM_SHORTEN := 30.0 ## por segundo: ao bater, o braço encurta rápido (e nunca passa de `free + arm_margin()/2`: não atravessa)
const STREET_RETURN := 0.9 ## por segundo, na rua: a volta não se nota
const STREET_SHORTEN := 5.0 ## por segundo, na rua (`_street_arm`)
const ARM_HOLD_S := 0.5 ## s que o braço espera depois de bater antes de voltar (evita pulsar rente à quina)
const OTS_M := 0.45 ## mira por cima do ombro: deslocamento lateral da câmera, metros do corpo
const BASE_FOV := 70.0 ## graus na vertical; só a 3ª pessoa com a rua livre fecha `OPEN_LENS`, e recua o que a lente aproxima (#214)
const RUN_FOV_BONUS := 5.0 ## graus a mais correndo
const BLEND_S := 0.3 ## transição 3ª↔1ª (C)
const REVEAL_S := 0.9 ## chegada em outro lugar (cidade↔mundo): a câmera desce de uma vista recuada
var ots_side := 1.0 ## +1 ombro direito, -1 esquerdo (tecla Q)
var ots_m := OTS_M ## 0 desliga a mira por cima do ombro
var view_yaw := deg_to_rad(45.0) ## o que a câmera mostra (suavizado); `yaw` e `pitch` são a mira pedida
var view_pitch := deg_to_rad(-15.0)
var view_target := Vector3(15, 0, 15)
var _v_yaw := 0.0
var _v_pitch := 0.0
var _v_target := Vector3.ZERO
var _ots := 0.0
var _v_ots := 0.0
var _arm_hold := 0.0
var _run_fov := 0.0
var speed_fov := 0.0 ## #1164: graus que a corrida extrema abre
var speed_lean := 0.0 ## rad: o quanto ela inclina na curva
var fx_fov := 0.0 ## #692: o empurrão do campo de visão dos efeitos de poder (graus; 0 sem efeito)
var fx_lifts := false ## #692: há alguém com poder à vista: só então se olha se o corpo seguido voa
var _blend_t := 1.0
var _blend_dur := BLEND_S
var _blend_k := 1.0 ## #655: o encurtar do último quadro da transição (`blend_reach`)
var _blend_from := Transform3D.IDENTITY
var _blend_from_fov := BASE_FOV
var _reveal := false
var _last_xf := Transform3D.IDENTITY
var _has_xf := false
var _tracked := false ## já seguiu um corpo em quadros reais (só então a chegada em outro lugar é animada)
var lift := 0.0 ## AD-197r: quanto a 3ª pessoa sobe (olhando o corpo de cima) quando o caminho para trás está fechado
var shoulder := 0.0 ## e quanto passa a ombro (deslocamento lateral), em unidades
var _see_through: Dictionary = {}
var _opened: Dictionary = {}
var _indoor := false ## #227: o enquadramento é o da casa em foco (câmera de ombro baixa, olhar limitado, FOV aberto)
var _swing := 0.0 ## #453: giro do braço para o lado aberto dentro de casa (radianos, somado ao giro da câmera; mola)
var _swing_goal := 0.0
var _v_swing := 0.0
const SWING_OMEGA := 3.0 ## rad/s da mola do giro (~1 s, sem arranco)
var _indoor_k := 1.0 ## 1 = ombro de rua; INDOOR_SHOULDER dentro de casa (suave)
var _indoor_fov := 0.0
var _wide := 1.0 ## #214: 0 a 1: quanto do recuo de rua aberta (`OPEN_M`) a câmera tem agora
var _open_wait := 0.0 ## quanto falta do espaço seguido para se afastar
var _lens := 1.0 ## e a lente, que o segue suave
const SCENE_PITCH := deg_to_rad(-58.0) ## #246: durante um uso ou interação em casa a vista fica mais a prumo: parede e móvel da frente não cobrem os corpos
var scene_framing := false ## #246: o corpo está num uso/interação (o app liga); só vale dentro de casa
var _talk_from := NAN ## #665: o rumo de antes da conversa, que volta quando ela fecha (NAN = sem conversa)
var _talk_limit := INF ## o braço que a conversa aceita (antes do zoom), achado uma vez por conversa
var _talk_share := 1.0 ## na rua, a fração do braço em que o par cabe ao lado da parede
var _talk_covers := Callable()
var _talk_zoom := 1.0 ## a roda de quando a conversa abriu: o par aparece do mesmo tamanho com qualquer zoom, e a roda segue valendo dali
var _talk_step := -1 ## a próxima tentativa da conta em curso (-1 = pronta)
var _talk_base := 0.0 ## o rumo de onde a conta procura
var _talk_yaw := 0.0 ## o rumo que a conversa pediu por último: outro rumo agora é giro do jogador, e a câmera não o desfaz
var _turn_goal := NAN ## a volta da câmera por conta própria (abrir e fechar a conversa); NAN = parada
var _v_turn := 0.0
var _turn_from := Vector3.INF ## na volta ao rumo de antes, onde o corpo estava: andou, o rumo é dele
var framing_with: Node3D = null ## #246: o parceiro da interação: a câmera enquadra o ponto médio dos dois
var _indoor_pitch := deg_to_rad(-45.0) ## #250: o olhar de dentro de casa (o mouse o ajusta); o de rua, `pitch`, fica guardado para a saída
var _int_k := 0.0 ## 0 = olhar de rua; 1 = olhar de dentro de casa (suave)
var _trans := 0.0 ## s restantes de transição entrar/sair
var _in_room := false ## AD-197s3: o enquadramento anterior era dentro do cômodo (histerese contra piscar no limite)
var _snap := true ## AD-197s: o próximo enquadramento vai direto ao plano (corpo novo, modo novo): nenhum quadro na posição velha
var walking: Callable ## AD-197e: verdadeiro com personagem encarnado (as teclas de direção são do personagem)
var camera: Camera3D
var following: Node3D = null
var _zoom_goal := 22.0 ## alvo do zoom suave (roda do mouse); `zoom_by` vai direto
var feel := ZoomFeel.new() ## #1376: a mesma mão segue na vista do espaço: um gesto só não vai da cidade ao planeta
var _zoom_pull := Vector3.ZERO ## #1376: quanto o meio da vista anda por unidade de zoom, para o chão sob o ponteiro ficar no lugar
var _map_cells := 0
var covered: Callable ## #1376: há uma janela aberta por cima? (o gatilho segurado ao abri-la não segue mexendo no mapa)
var _pad_in := 0.0 ## gatilhos do controle: aproximar e afastar
var _pad_out := 0.0
var _goal := Vector3.ZERO
var _goal_active := false
var _requested := false
var _pivot: Node3D
const SHAKE_DECAY := 2.4 ## por segundo: um tranco cheio some em ~0,4 s, em qualquer FPS
const SHAKE_M := 0.05 ## deslocamento máximo (metros do corpo) com o tranco cheio
const SHAKE_ROLL := 0.012 ## rad
var shake_enabled := true ## Opções: desligar o tremor
var shake_amount := 0.0 ## 0..1, decai com o tempo real
var shake_offset := Vector3.ZERO
var shake_roll := 0.0
var _shake_t := 0.0


func _init() -> void:
	_pivot = Node3D.new()
	add_child(_pivot)
	camera = Camera3D.new()
	camera.projection = Camera3D.PROJECTION_ORTHOGONAL
	camera.far = 400.0
	camera.position = Vector3(0, 0, 80)
	_pivot.add_child(camera)
	_apply()


## #1361: a distância até o corpo é da placa, não desta cena: sem câmera de jogador, as copas do próximo mundo e do menu ficam inteiras.
func _exit_tree() -> void:
	Veil.tell(0.0)
	get_viewport().mesh_lod_threshold = LOD_PX


func _apply() -> void:
	_same_detail()
	if mode != THIRD or build_view:
		Veil.tell(0.0)
	if build_view: # #264: o modo comprar olha a casa de cima, em projeção ortogonal, sem seguir o corpo
		position = build_center
		rotation = Vector3(0, build_yaw, 0)
		_pivot.position = Vector3.ZERO
		_pivot.rotation = Vector3(build_pitch, 0, 0)
		camera.size = build_size
		camera.near = 0.05
		camera.position = Vector3(0, 0, build_reach()) # #536: onde a perspectiva enquadra a casa igual à ortogonal (antes a 80: salto de 109 m)
		camera.rotation = Vector3.ZERO
		_last_xf = _world_xf()
		_has_xf = true
		if _blend_t < 1.0: # #536: a câmera do corpo sobe até a vista de comprar em perspectiva e só no fim vira ortogonal, sem corte seco
			camera.projection = Camera3D.PROJECTION_PERSPECTIVE
			camera.fov = BASE_FOV
			_apply_blend()
		else:
			camera.projection = Camera3D.PROJECTION_ORTHOGONAL
		return
	if mode == ISO:
		position = target
		rotation = Vector3(0, yaw, 0)
		_pivot.rotation = Vector3(iso_pitch, 0, 0)
		frame_iso(zoom_size)
		return
	position = view_target
	rotation = Vector3(0, view_yaw + (_swing if mode == THIRD else 0.0), 0)
	_pivot.rotation = Vector3(view_pitch, 0, 0)
	if mode == THIRD:
		var up := lift if following != null and is_instance_valid(following) else maxf(lift, await_lift())
		var k := _reach # #641/#655: a câmera nunca passa do primeiro prédio na linha da cabeça até ela (mesma direção, mais perto)
		_pivot.position = Vector3(_ots * k, eye_height() + shoulder_height() + up * k, 0)
		camera.position = Vector3(shoulder * k, 0, arm * k + open_arm())
		camera.rotation = Vector3(maxf(-atan2(up, maxf(arm, 0.01)), MAX_DOWN - view_pitch), atan2(shoulder, maxf(arm, 0.01)), 0) # AD-197s4: a ombro, gira para mirar o corpo # sobe olhando para o corpo, sem passar da vertical
		_aim_from_the_slide(k)
		if _hop != Vector3.ZERO:
			camera.position += Basis(Vector3.RIGHT, -view_pitch) * (Basis(Vector3.UP, -rotation.y) * _hop)
	else:
		_pivot.position = Vector3(0, eye_height(), -eye_front())
		camera.position = eye_push
		camera.rotation = Vector3(0, 0, _fallen.roll)
	if Grid.hilly() and not riding: # #308: a câmera do jogador nunca entra na encosta atrás dele
		var at := _world_xf().origin
		position.y += maxf(0.0, Grid.lift_at(at.x, at.z) + Grid.units(HILL_CLEAR_M) - at.y)
	camera.fov = BASE_FOV + open_lens() + _run_fov + _indoor_fov + fx_fov + speed_fov
	if speed_lean != 0.0:
		camera.rotation.z += speed_lean
	_last_xf = _world_xf()
	_has_xf = true
	if _blend_t < 1.0:
		_apply_blend()
	elif shake_amount > 0.0: # #232: o tremor entra por cima da câmera já posta (as molas e o enquadramento não o veem)
		camera.position += shake_offset
		camera.rotation.z += shake_roll
	if mode == THIRD:
		Veil.tell(_last_xf.origin.distance_to((_spot(following) if following != null and is_instance_valid(following) else view_target) + Vector3(0, eye_height(), 0)))


## #655: a câmera que desliza rente ao prédio, ou que ele encurta até quase a cabeça, mira o corpo de onde ela está: a vista gira o que o
## caminho girou e, entre CLOSE_FAR_M e CLOSE_NEAR_M da cabeça, desce até o corpo (a direção do braço inteiro passava por cima dele).
const CLOSE_FAR_M := 1.7
const CLOSE_NEAR_M := 0.7
const CHEST_EDGE := deg_to_rad(27.0) ## a cabeça e o peito do corpo não passam disto do centro da vista, para cima e para baixo (a borda fica a 35°)


func _aim_from_the_slide(k: float) -> void:
	_slide_yaw = 0.0
	if _street_k <= 0.0 and _slide == Vector3.ZERO:
		return
	var tilt := Basis(Vector3.RIGHT, view_pitch)
	var turned := 0.0
	if _slide.length_squared() > 0.000001:
		var from := Vector3(_ots, lift, 0) + tilt * Vector3(shoulder, 0, arm)
		var to := from + Basis(Vector3.UP, -rotation.y) * _slide
		camera.position += tilt.inverse() * (to - from) * k
		var flat_from := Vector2(from.x, from.z)
		var flat_to := Vector2(to.x, to.z)
		_slide_yaw = flat_to.angle_to(flat_from) * clampf(minf(flat_from.length(), flat_to.length()) / Grid.units(0.1), 0.0, 1.0)
		turned = atan2(from.y, flat_from.length()) - atan2(to.y, flat_to.length())
	var spot := _pivot.position + tilt * camera.position
	var close := 1.0 - smoothstep(Grid.units(CLOSE_NEAR_M), Grid.units(CLOSE_FAR_M), spot.distance_to(Vector3(0, eye_height() + shoulder_height(), 0)))
	var look := Basis(Vector3.UP, _slide_yaw) * tilt * camera.basis
	var pitch_now := asin(clampf(-look.z.y, -1.0, 1.0))
	var goal := pitch_now + turned
	var down := atan2(eye_height() * 0.7 - spot.y, maxf(Vector2(spot.x, spot.z).length(), 0.01))
	var up := atan2(eye_height() * 1.05 - spot.y, maxf(Vector2(spot.x, spot.z).length(), 0.01)) # o alto da cabeça
	goal = lerpf(goal, minf(down, goal), close)
	goal = (up + down) * 0.5 if up - down > CHEST_EDGE * 2.0 else clampf(goal, up - CHEST_EDGE, down + CHEST_EDGE)
	goal = lerpf(pitch_now + turned, maxf(goal, MAX_DOWN), _street_k)
	if _slide_yaw == 0.0 and absf(goal - pitch_now) < 0.0001:
		return
	camera.basis = tilt.inverse() * look * Basis(Vector3.RIGHT, goal - pitch_now)


## Onde a câmera está no mundo, pelas propriedades (vale fora da árvore, onde `global_transform` não vale).
func _world_xf() -> Transform3D:
	return transform * _pivot.transform * camera.transform


## Transição: do enquadramento anterior (ou, em `_reveal`, de uma vista recuada e alta) ao de agora, com ease; a câmera fica no transform
## do mundo até acabar (o rig e o pivô vão à identidade, a conta de `_world_xf` continua valendo).
func _apply_blend() -> void:
	var to := _last_xf
	var s := smoothstep(0.0, 1.0, _blend_t)
	var from := _blend_from
	var fov_from := _blend_from_fov
	if _reveal:
		var back := to.basis * Vector3(0, 0, 1)
		var flat := Vector3(back.x, 0, back.z).normalized()
		from = Transform3D(to.basis.rotated(to.basis.x.normalized(), -0.3), to.origin + Vector3.UP * Grid.units(7.0) + flat * Grid.units(5.0))
		from.origin.y = maxf(above_shells(from.origin, _boxes, arm_margin()), Grid.lift_at(from.origin.x, from.origin.z) + arm_margin()) # #308: nem dentro do morro; #655: a vista recuada de onde a câmera desce nunca nasce num prédio alto
		fov_from = BASE_FOV + 8.0
	position = Vector3.ZERO
	rotation = Vector3.ZERO
	_pivot.position = Vector3.ZERO
	_pivot.rotation = Vector3.ZERO
	camera.transform = from.interpolate_with(to, s)
	if (not _boxes.is_empty() or Grid.hilly()) and not build_view: # #655: a transição (e a chegada animada) vai em linha reta: nunca por dentro de um prédio no caminho
		var head := view_target + Vector3(0, eye_height() + (shoulder_height() if mode == THIRD else 0.0), 0)
		_blend_k = blend_reach(head, from.origin, to.origin, s, _boxes, Grid.units(REACH_PAD_M))
		camera.position = head + (camera.position - head) * _blend_k
	camera.fov = lerpf(fov_from, camera.fov, s)
	_last_xf = to


## Começa uma transição a partir do quadro mostrado agora (sem quadro anterior: sem transição).
func begin_blend(duration: float = BLEND_S, reveal: bool = false) -> void:
	if mode == ISO or not _has_xf:
		return
	_blend_from = _last_xf
	_blend_from_fov = camera.fov
	_blend_dur = maxf(duration, 0.01)
	_blend_t = 0.0
	_blend_k = 1.0
	_reveal = reveal


func blending() -> bool:
	return _blend_t < 1.0


## Mola críticamente amortecida, solução exata (independe do passo de quadro para alvo constante): devolve [posição, velocidade].
static func spring(x: float, v: float, goal: float, omega: float, dt: float) -> Array:
	var d := x - goal
	var e := exp(-omega * dt)
	var t := (v + omega * d) * dt
	return [goal + (d + t) * e, (v - omega * t) * e]


func _snap_view() -> void:
	view_target = target
	view_yaw = yaw
	view_pitch = pitch
	_v_target = Vector3.ZERO
	_v_yaw = 0.0
	_v_pitch = 0.0


var riding := false ## #1505: o corpo seguido viaja num vagão: a câmera vai dentro dele, sem mola (a 90 m/s a mola ficaria vários metros para trás)
var _ride_way := 0.0
const CABIN_MARGIN_M := 0.2


## #1505: a câmera dentro do vagão. `feet` = onde o corpo pisa (mundo), `cabin` = o vagão (mundo), `room` = o vão livre dele, `way` = o rumo da viagem em radianos.
## O olhar é de quem joga e vira junto com o trem; o braço acaba na parede do vagão.
func ride(feet: Vector3, cabin: Transform3D, room: AABB, way: float, delta: float) -> void:
	if mode == ISO:
		stop_riding()
		return
	if not riding:
		riding = true
		yaw = way
		view_yaw = way
		_ride_way = way
		if not _see_through.is_empty():
			_see_through = {}
			see_through.emit(_see_through)
	var turned := wrapf(way - _ride_way, -PI, PI)
	if absf(turned) < PI * 0.5: # a volta do trem na ponta da linha não vira a vista
		yaw = wrapf(yaw + turned, -PI, PI)
		view_yaw = wrapf(view_yaw + turned, -PI, PI)
	_ride_way = way
	target = feet
	view_target = feet
	_v_target = Vector3.ZERO
	_tracked = true
	_advance_view(delta)
	lift = 0.0
	shoulder = 0.0
	_ots = 0.0
	_swing = 0.0
	_slide = Vector3.ZERO
	_hop = Vector3.ZERO
	_street_k = 0.0
	_reach = 1.0
	_wide = 0.0 # #214: o recuo de rua aberta é da rua: no vagão, o braço e a lente de sempre
	_lens = 0.0
	_open_wait = OPEN_WAIT_S
	eye_push = Vector3.ZERO
	if mode == THIRD:
		var head := feet + Vector3(0, eye_height() + shoulder_height(), 0)
		var back := Basis(Vector3.UP, view_yaw) * Basis(Vector3.RIGHT, view_pitch) * Vector3.BACK
		arm = cabin_arm(cabin, room, head, back, third_distance() * arm_scale())
	_apply()


func stop_riding() -> void:
	if riding:
		riding = false
		_street_k = 1.0
		_snap = true
		_snap_view()


## Até onde o braço vai sem sair do vão do vagão.
static func cabin_arm(cabin: Transform3D, room: AABB, head: Vector3, back: Vector3, most: float) -> float:
	var inverse := cabin.affine_inverse()
	var from := inverse * head
	var way := (inverse.basis * back).normalized()
	var out := most
	var free := room.grow(-Grid.units(CABIN_MARGIN_M))
	for k in 3:
		if absf(way[k]) > 0.0001:
			out = minf(out, maxf(0.0, ((free.end[k] if way[k] > 0.0 else free.position[k]) - from[k]) / way[k]))
	return out


## Avança o seguir do corpo e o olhar pelo tempo do quadro (molas exatas); corpo longe demais (outro lugar) vai direto, com chegada animada.
func _advance_view(delta: float) -> void:
	if view_target.distance_to(target) > Grid.units(40.0):
		begin_blend(REVEAL_S, true)
		_snap_view()
		_snap = true
		return
	if delta <= 0.0:
		return
	var out := Vector3.ZERO
	var vel := Vector3.ZERO
	for k in 3:
		var r := spring(view_target[k], _v_target[k], target[k], FOLLOW_OMEGA, delta)
		out[k] = r[0]
		vel[k] = r[1]
	view_target = out
	_v_target = vel
	var ry := spring(view_yaw, _v_yaw, view_yaw + wrapf(yaw - view_yaw, -PI, PI), AIM_OMEGA, delta)
	view_yaw = wrapf(ry[0], -PI, PI)
	_v_yaw = ry[1]
	_int_k = lerpf(_int_k, 1.0 if _indoor else 0.0, 1.0 - exp(-INDOOR_OMEGA * delta))
	var goal_pitch := lerpf(maxf(pitch, pitch_floor()), scene_pitch(), _int_k) if mode == THIRD else pitch
	var rp := spring(view_pitch, _v_pitch, goal_pitch, AIM_OMEGA, delta)
	view_pitch = rp[0]
	_v_pitch = rp[1]
	var speed_m := _v_target.length() * Grid.cell_meters
	_run_fov = lerpf(_run_fov, RUN_FOV_BONUS * smoothstep(2.4, 3.6, speed_m), 1.0 - exp(-4.0 * delta))
	var blend_in := 1.0 - exp(-INDOOR_OMEGA * delta)
	_indoor_k = lerpf(_indoor_k, INDOOR_SHOULDER if _indoor else 1.0, blend_in)
	var tight := clampf(1.0 - arm / (third_distance() * arm_scale() * COMFORT), 0.0, 1.0) if _indoor else 0.0
	_indoor_fov = lerpf(_indoor_fov, INDOOR_FOV_BONUS * tight, blend_in)
	_lens = lerpf(_lens, _wide, 1.0 - exp(-4.0 * delta))
	if _blend_t < 1.0:
		_blend_t = minf(1.0, _blend_t + delta / (REVEAL_S if _reveal else _blend_dur))
		if _blend_t >= 1.0: # #655: ainda encurtada no fim da transição: a volta é a do braço (devagar), sem degrau
			_reach_d *= _blend_k
			_blend_k = 1.0


## Escala do corpo seguido (a que a altura do motor deu ao boneco); sem corpo, o adulto mediano.
func body_scale() -> float:
	return scale_of(following)


static func scale_of(body) -> float: # sem tipo: o corpo pode já ter sido apagado, e passá-lo a um parâmetro Node3D é erro de script
	return body.scale.y if is_instance_valid(body) and body.scale.y > 0.0 else 1.0


## #538: do centro da cabeça aos olhos, em unidades da grade, pelo corpo.
func eye_front() -> float:
	return Grid.units(HEAD_FRONT_M) * body_scale()


## Altura dos olhos em unidades da grade, pelo corpo (AD-197r).
func eye_height() -> float:
	return eye_height_for(body_scale() * ADULT_HEIGHT_CM)


static func eye_height_for(height_cm: float) -> float:
	return Grid.units(height_cm / 100.0 * EYE_RATIO)


func shoulder_height() -> float:
	return Grid.units(SHOULDER_M) * body_scale() * _indoor_k


## #246: a inclinação de dentro de casa de agora: a do jogador, ou a mais a prumo enquanto um uso/interação enquadra a cena.
func scene_pitch() -> float:
	return minf(_indoor_pitch, SCENE_PITCH) if scene_framing else _indoor_pitch


## #246: liga/desliga o enquadramento de cena (uso de móvel, interação social); `partner` entra no quadro (ponto médio dos dois).
func set_scene_framing(on: bool, partner: Node3D = null) -> void:
	if on and _frame_freed:
		return # #1504: o jogador mexeu na câmera: é dele até o quadro acabar
	_frame_freed = _frame_freed and on
	scene_framing = on
	framing_with = partner if on else null
	if framing_with == null and not is_nan(_talk_from): # #665: fechou a conversa: o rumo de antes volta, se o jogador não girou a vista
		if yaw == _talk_yaw and mode != ISO and is_instance_valid(following):
			_turn_to(_talk_from)
			_turn_from = following.position
		_talk_from = NAN
		_talk_limit = INF
		_talk_share = 1.0
		_talk_step = -1


## #1504: o primeiro movimento do mouse solta o quadro, sem voltar ao rumo de antes: o olhar é o do jogador.
var _frame_freed := false


func free_frame() -> void:
	if not scene_framing and is_nan(_talk_from):
		return
	_talk_from = NAN
	_talk_limit = INF
	_talk_share = 1.0
	_talk_step = -1
	_turn_goal = NAN
	set_scene_framing(false)
	_frame_freed = true


const TALK_TURN := deg_to_rad(50.0) ## #631: na rua a 3ª pessoa olha o par de lado (50° do eixo entre os dois): nenhum atrás do outro
const TURN_OMEGA := 6.0 ## rad/s da mola do giro da conversa
const TURN_MAX := 3.0 ## rad/s: o teto dela (um giro de 180° leva cerca de 1,2 s)
const TALK_TRIES := 24 ## enquadramentos conferidos por quadro: o caso em que nada cabe (150) não pesa num quadro só


## #631: o rumo da câmera para a conversa na rua: na 1ª pessoa, o olhar em quem fala; na 3ª, o par visto de lado, para o lado mais perto do
## olhar de agora (dentro de casa quem escolhe é `_solve_talk`). `own` e `other` em x/z do mundo.
static func talk_yaw(own: Vector2, other: Vector2, current: float, first: bool) -> float:
	var toward := other - own
	if toward.length() < 0.001:
		return current
	var straight := atan2(-toward.x, -toward.y)
	if first:
		return straight
	var left := straight + TALK_TURN
	var right := straight - TALK_TURN
	return left if absf(wrapf(left - current, -PI, PI)) <= absf(wrapf(right - current, -PI, PI)) else right


## #665: a conversa: a câmera gira o mínimo para os dois corpos aparecerem inteiros, separados e fora do que cobre a tela (`covers`: devolve
## os retângulos dos painéis), sem se afastar mais do que estava. `again` = o modo mudou (C): refaz tudo do rumo de agora. Se o jogador já
## girou a vista nesta conversa, o rumo é dele e só o braço é refeito.
func frame_talk(partner: Node3D, covers: Callable = Callable(), again: bool = false) -> void:
	if _frame_freed:
		return
	var opening := is_nan(_talk_from)
	var held := not opening and yaw != _talk_yaw
	set_scene_framing(true, partner)
	_talk_covers = covers
	_talk_limit = INF
	_talk_share = 1.0
	if opening:
		_talk_zoom = third_scale
	if opening or (held and again):
		_talk_from = _turn_goal if opening and yaw == _talk_yaw and not is_nan(_turn_goal) else yaw # reaberta no meio da volta: o rumo de antes é o mesmo
		held = false
	_talk_base = yaw
	if not held:
		_talk_yaw = yaw
		_turn_goal = NAN
	_talk_step = 0 if mode == THIRD else -1
	if mode == FIRST and not held:
		_turn_to(talk_yaw(_flat(following.position), _flat(partner.position), yaw, true))


## O lugar do corpo no mundo: quem a casa em foco desenha está no espaço dela, e a casa fica no patamar do lote (#308).
static func _spot(body: Node3D) -> Vector3:
	return body.global_position if body.is_inside_tree() else body.position


static func _flat(point: Vector3) -> Vector2:
	return Vector2(point.x, point.z)


func _turn_to(goal: float) -> void:
	_turn_goal = goal
	_v_turn = 0.0
	_turn_from = Vector3.INF
	_talk_yaw = yaw


## #665: a volta da câmera por conta própria: mola com teto de velocidade. Qualquer outro que mexa no rumo (o mouse, a chegada) fica com ele.
func _step_turn(delta: float) -> void:
	if is_nan(_turn_goal) or delta <= 0.0:
		return
	if yaw != _talk_yaw or (_turn_from != Vector3.INF and is_instance_valid(following) and following.position.distance_to(_turn_from) > Grid.units(0.3)):
		_turn_goal = NAN
		return
	var left := wrapf(_turn_goal - yaw, -PI, PI)
	var r := spring(-left, _v_turn, 0.0, TURN_OMEGA, delta)
	var most := TURN_MAX * delta
	_v_turn = clampf(r[1], -TURN_MAX, TURN_MAX)
	if absf(left) < 0.001 and absf(_v_turn) < 0.05:
		yaw = wrapf(_turn_goal, -PI, PI)
		_turn_goal = NAN
	else:
		yaw = wrapf(yaw + clampf(r[0] + left, -most, most), -PI, PI)
	_talk_yaw = yaw


## #665: a conta da conversa, de TALK_TRIES em TALK_TRIES por quadro: o menor giro em que o par cabe, com qualquer braço até o de antes (mais
## TALK_GROW); só se nenhum giro serve o braço passa dele (o par está longe demais um do outro). Com o rumo do jogador, só o braço muda.
func _solve_talk(eye: Vector3, boxes: Array) -> void:
	var before := plan_third(eye, _talk_from, scene_pitch(), third_distance(), boxes, body_scale(), _in_room, _swing_goal)
	var most: float = float(before.arm) * InteriorCamera.TALK_GROW
	var near := minf(most, InteriorCamera.TALK_ARM * minf(body_scale(), scale_of(framing_with)))
	var bodies := [[_spot(following), body_scale()], [_spot(framing_with), scale_of(framing_with)]]
	var screen := camera.get_viewport().get_visible_rect().size if camera.is_inside_tree() else Vector2(1600, 900)
	var covers: Array = _talk_covers.call() if _talk_covers.is_valid() else []
	var held := yaw != _talk_yaw
	for i in range(_talk_step, mini(_talk_step + TALK_TRIES, TALK_SIDES * 6)):
		_talk_step = i + 1
		var grown := i >= TALK_SIDES * 3
		var side := (i - TALK_SIDES * 3) % TALK_SIDES if grown else i / 3
		if held and side != 0:
			continue
		var limit: float = most * [1.25, 1.6, 2.0][i / TALK_SIDES - 3] if grown else lerpf(near, most, (i % 3) * 0.5)
		var turned: float = (yaw if held else _talk_base) + deg_to_rad(15.0) * ((side + 1) / 2) * (1.0 if side % 2 == 1 else -1.0)
		var plan := plan_third(eye, turned, scene_pitch(), third_distance(), boxes, body_scale(), _in_room, _swing_goal, limit)
		var look := Basis(Vector3.UP, turned + float(plan.get("swing", 0.0))) * Basis(Vector3.RIGHT, scene_pitch())
		if InteriorCamera.talk_fits(Transform3D(look, eye + look.z * float(plan.arm)), camera.fov, screen, bodies, covers):
			_talk_found(limit, turned, held)
			return
	if _talk_step >= TALK_SIDES * 6: # nada coube: de lado, que é o mais separado
		var axis := _flat(framing_with.position) - _flat(following.position)
		_talk_found(most, atan2(-axis.x, -axis.y) + PI / 2.0, held)


const TALK_SIDES := 25 ## o rumo de agora e 12 passos de 15° para cada lado


func _talk_found(limit: float, turned: float, held: bool) -> void:
	_talk_limit = limit
	_talk_step = -1
	if not held:
		_turn_to(turned)


const TALK_SHARES := [1.0, 0.75, 0.55, 0.4] ## na rua, as frações do braço: no beco, mais perto é o que mostra os dois


## #665: na rua: o par visto de lado, do lado em que o braço cabe (rente à parede, o giro do #655 punha um corpo atrás do outro); se o braço
## cheio não cabe em lado nenhum, um mais curto.
func _solve_street(eye: Vector3, boxes: Array) -> void:
	_talk_step = -1
	if yaw != _talk_yaw:
		return
	var own := _flat(following.position)
	var other := _flat(framing_with.position)
	var straight := talk_yaw(own, other, _talk_base, true)
	var tries: Array = []
	for off in [50.0, 70.0, 90.0, 110.0, 130.0]:
		tries.append_array([straight + deg_to_rad(off), straight - deg_to_rad(off)])
	tries.sort_custom(func(a, b): return absf(wrapf(a - _talk_base, -PI, PI)) < absf(wrapf(b - _talk_base, -PI, PI)))
	tries.push_front(talk_yaw(own, other, _talk_base, false)) # com espaço, sempre a 50° do eixo
	for share: float in TALK_SHARES:
		var full := {"arm": third_distance() * arm_scale() * share, "lift": 0.0, "shoulder": 0.0}
		for turned: float in tries:
			if _arm_room(eye, turned - view_yaw, full, boxes) >= float(full.arm) * SLIDE_COMFORT:
				_talk_share = share
				_turn_to(turned)
				return
	_turn_to(tries[0])


## O zoom do braço: a roda; na conversa, a roda desde que ela abriu.
func arm_scale() -> float:
	return third_scale if is_nan(_talk_from) else clampf(third_scale / _talk_zoom, THIRD_SCALE_MIN, THIRD_SCALE_MAX)


## Menor inclinação do olhar de rua (rad). Dentro de casa o mouse ajusta `_indoor_pitch` (faixa de InteriorCamera), não este.
func pitch_floor() -> float:
	return MIN_PITCH


const BUILD_BLEND_S := 0.4 ## #536: a subida até a vista de comprar


## #536: distância da câmera de comprar ao centro da casa: a da perspectiva (`BASE_FOV`) que mostra `build_size` de altura, como a
## ortogonal mostra; a troca de projeção no fim da subida não muda o enquadramento. Nunca abaixo de 6 (o telhado fica atrás da câmera).
func build_reach() -> float:
	return maxf(build_size / (2.0 * tan(deg_to_rad(BASE_FOV) * 0.5)), 6.0)


## #264: liga o modo comprar (olha `center` de cima, `size` unidades de altura na tela) ou o solta: a câmera do jogador volta no próximo quadro, sem transição seca.
func set_build_view(on: bool, center: Vector3 = Vector3.ZERO, size: float = 12.0, yaw_rad: float = 0.0) -> void:
	if on == build_view and not on:
		return
	if on and not build_view:
		begin_blend(BUILD_BLEND_S) # #536: da vista do corpo até a de comprar (a volta já tinha a sua)
	build_view = on
	build_center = center
	build_size = size
	build_yaw = yaw_rad
	if not on:
		camera.projection = Camera3D.PROJECTION_ORTHOGONAL if mode == ISO else Camera3D.PROJECTION_PERSPECTIVE
		camera.fov = BASE_FOV
		camera.near = 0.05 if mode == ISO else (near_first() if mode == FIRST else near_third())
		if mode != ISO:
			_snap = true
			_snap_view()
			begin_blend(0.35)
	_apply()


## Troca o modo da câmera: ISO (espectador e admin), THIRD ou FIRST (personagem encarnado).
func set_mode(value: String) -> void:
	if value == mode:
		return
	mode = value
	if mode == ISO:
		_tracked = false
		_blend_t = 1.0
		arm = third_distance()
		lift = 0.0
		shoulder = 0.0
		if not _see_through.is_empty():
			_see_through = {}
			see_through.emit({})
		if not _opened.is_empty():
			_opened = {}
			opened.emit({})
		set_cursor_captured(false)
		camera.projection = Camera3D.PROJECTION_ORTHOGONAL
		camera.position = Vector3(0, 0, 80)
		camera.rotation = Vector3.ZERO
		camera.near = 0.05
		_pivot.position = Vector3.ZERO
	else:
		set_cursor_captured(true) # AD-197k (emenda do dono ao ADR-0051): o mouse olha só de mexer, sem botão
		camera.projection = Camera3D.PROJECTION_PERSPECTIVE
		camera.fov = BASE_FOV
		camera.near = near_first() if mode == FIRST else near_third()
		pitch = clampf(pitch, MIN_PITCH, MAX_PITCH)
		_snap = true
		if following != null and is_instance_valid(following): # #655: o olhar nasce no corpo, não no alvo velho da isométrica (que vinha
			target = following.position # devagar até ele): senão a mola que segue o corpo voava dezenas de metros na altura da cabeça, por dentro dos prédios
		_snap_view()
		eye_push = Vector3.ZERO
		if not Fallen.stands_in(following): # quem morreu caído continua no chão, também depois de o olhar de fora
			_fallen.clear()
		if mode == THIRD:
			arm = third_distance()
			lift = 0.0
			shoulder = 0.0
			_reach = 1.0
			_hop = Vector3.ZERO
		if following != null and is_instance_valid(following):
			_settle()
	camera.cull_mask = ALL_LAYERS & ~OWN_HEAD_LAYER if mode == FIRST else ALL_LAYERS
	_apply()
	mode_changed.emit(mode)


var _fallen := Fallen.new() ## #1443
var eye_push := Vector3.ZERO ## AD-197s: na 1ª pessoa, o quanto o olho recua para não encostar na parede (espaço do pivô)
var cursor_captured := false ## AD-197k: preso ao entrar no modo jogador (o mouse olha sem botão); Z solta e prende de novo


func set_cursor_captured(value: bool) -> void:
	cursor_captured = value and mode != ISO
	if DisplayServer.get_name() != "headless":
		Input.mouse_mode = Input.MOUSE_MODE_CAPTURED if cursor_captured else Input.MOUSE_MODE_VISIBLE


## C alterna 1ª e 3ª pessoa (só encarnado).
func toggle_person() -> void:
	if mode != ISO:
		begin_blend()
		set_mode(FIRST if mode == THIRD else THIRD)


## Q troca o ombro da mira por cima do ombro (a câmera passa para o outro lado do corpo, animada).
func swap_shoulder() -> void:
	ots_side = -ots_side


## Mouse olha: giro livre, inclinação limitada (não vira de cabeça para baixo).
## #574: a sensibilidade e a inversão das Opções multiplicam o movimento (LOOK_SPEED segue a única base).
func look(relative: Vector2) -> void:
	if mode == ISO:
		return
	relative *= Vector2(PlayPrefs.look_scale, -PlayPrefs.look_scale if PlayPrefs.invert_y else PlayPrefs.look_scale)
	yaw = wrapf(yaw - relative.x * LOOK_SPEED, -PI, PI)
	if mode == THIRD and _indoor: # #250: o mouse gira em volta do corpo e ajusta a inclinação da vista de dentro; a de rua fica guardada
		_indoor_pitch = clampf(_indoor_pitch - relative.y * LOOK_SPEED, InteriorCamera.PITCH_MIN, InteriorCamera.PITCH_MAX)
		return
	pitch = clampf(pitch - relative.y * LOOK_SPEED, pitch_floor(), MAX_PITCH)
	if mode == FIRST and _fallen.down: # #1443: do chão se olha em volta, num limite
		var held := _fallen.hold(yaw, pitch)
		yaw = held.x
		pitch = held.y


## #453: o giro do braço para o lado aberto agora (radianos; 0 fora de casa e fora da 3ª pessoa).
func swing() -> float:
	return _swing + _slide_yaw if mode == THIRD else 0.0


## Para onde a câmera olha no chão (x, z), unitário: WASD anda relativo a isto.
func heading() -> Vector2:
	var forward := Vector3.FORWARD.rotated(Vector3.UP, yaw + swing()) # #453: WASD segue a câmera como ela está (com o giro para o lado aberto)
	return Vector2(forward.x, forward.z).normalized()


## Movimento em coordenadas de tela (x direita, y para baixo), convertido pelo giro atual.
func pan(screen_delta: Vector2) -> void:
	var scale := zoom_size / 18.0 * 0.04
	var right := Vector3.RIGHT.rotated(Vector3.UP, yaw)
	var forward := Vector3.FORWARD.rotated(Vector3.UP, yaw)
	following = null
	_goal_active = false
	target += (right * -screen_delta.x + forward * screen_delta.y) * scale
	target.y = Grid.lift_at(target.x, target.z) # #308: a vista sobe a serra e desce o vale (0 no mundo plano)
	_apply()


## O ponto passa a ser o meio da vista já neste quadro, sem viagem (quem chega do espaço pousa ali, #1181).
func center_on(point: Vector3) -> void:
	following = null
	_goal_active = false
	target = Vector3(point.x, Grid.lift_at(point.x, point.z), point.z)
	_apply()


func orbit(delta_yaw: float) -> void:
	yaw = wrapf(yaw + delta_yaw, -PI, PI)
	_apply()


const ISO_BACK := 80.0 ## distância da câmera isométrica ao foco (unidades)
const ISO_FAR := 400.0


## #689: a vista de cima mostra `size` unidades de altura. Inclinada, o chão do pé da tela fica mais perto da câmera que o foco: com um mapa
## grande ele passava para trás dela e sumia num corte reto. Ela recua o que for preciso (na ortogonal isso não muda o enquadramento).
func frame_iso(size: float) -> void:
	camera.size = size
	camera.position.z = maxf(iso_back(size, iso_pitch), over_hills(size))
	camera.far = maxf(ISO_FAR, camera.position.z * 2.0 + ISO_BACK)


## #308: com relevo, o recuo que leva a borda de baixo da tela por cima do morro mais alto e da mata dele (antes a serra da frente era cortada e
## se via o fundo por dentro dela). 0 no mundo plano.
func over_hills(size: float) -> float:
	if not Grid.hilly():
		return 0.0
	return (Grid.hill_top + Grid.units(HILL_TREE_M) - target.y + size * 0.5 * cos(iso_pitch)) / maxf(sin(-iso_pitch), 0.2)


static func iso_back(size: float, pitch: float = ISO_PITCH) -> float:
	return maxf(ISO_BACK, size * 0.5 / maxf(tan(-pitch), 0.2) + 30.0)


## Alcance do zoom acompanha o tamanho do mapa: tudo visível no máximo; a bolha começa em 60% dele.
func fit_to_map(map_cells: int) -> void:
	_map_cells = map_cells
	max_size = maxf(48.0, map_cells * 1.4)
	bubble_size = maxf(24.0, max_size * 0.6)
	_zoom_goal = clampf(_zoom_goal, min_size, max_size)


func zoom_by(factor: float) -> void:
	_zoom_goal = clampf(zoom_size * factor, min_size, max_size)
	_apply_zoom(_zoom_goal)


## Roda do mouse: soma ao alvo e o `_process` aproxima o zoom devagar (zoom contínuo, sem saltos).
func zoom_smooth(factor: float) -> void:
	if factor > 1.0 and scope_kind == "World" and zoom_size >= max_size * 0.995:
		beyond.emit()
	_zoom_goal = clampf(_zoom_goal * factor, min_size, max_size)


## #1376: a mão do jogador (roda, teclas, touchpad, gatilhos): passo proporcional, para o lado do ponteiro (`at`, na tela). Na beira de uma
## escala (sair da cidade, entrar nela, subir ao espaço) a câmera para, e só passa com um pouco mais de giro.
func wheel(clicks: float, at := Vector2.INF) -> void:
	var goal := _zoom_goal * pow(10.0, feel.turn(clicks))
	if scope_kind == "City" and clicks > 0.0 and goal >= city_exit_size and not _requested:
		goal = maxf(goal, city_exit_size * 1.001) if feel.may_pass(clicks) else city_exit_size * 0.999
	elif scope_kind == "World" and clicks > 0.0 and zoom_size >= max_size * 0.995:
		if feel.may_pass(clicks):
			beyond.emit()
	elif scope_kind == "World" and clicks < 0.0 and zoom_size > city_enter_size and goal <= city_enter_size and not _requested \
			and city_at.is_valid() and city_at.call(target) != "" and not feel.may_pass(clicks):
		goal = city_enter_size * 1.001
	_zoom_goal = clampf(goal, min_size, max_size)
	_zoom_pull = _pull_of(at)


## Solta os gatilhos: com o espaço na frente este nó não ouve o controle, e o que se soltou lá ficaria apertado aqui.
func let_go() -> void:
	_pad_in = 0.0
	_pad_out = 0.0
	_pad_move = Vector2.ZERO
	_pad_turn = 0.0


## O chão sob o ponto `at` da tela, a partir do meio da vista, por unidade de zoom.
func _pull_of(at: Vector2) -> Vector3:
	if not at.is_finite() or not is_inside_tree():
		return Vector3.ZERO
	var screen := get_viewport().get_visible_rect().size
	var off := (at - screen * 0.5) / screen.y
	return Vector3.RIGHT.rotated(Vector3.UP, yaw) * off.x - Vector3.FORWARD.rotated(Vector3.UP, yaw) * (off.y / maxf(sin(-iso_pitch), 0.2))


func _pull(change: float) -> void:
	if _zoom_pull == Vector3.ZERO or following != null or _goal_active:
		return
	var to := target + _zoom_pull * change
	if _map_cells > 0: # perto da borda o mapa segue na tela
		to.x = clampf(to.x, minf(target.x, 0.0), maxf(target.x, _map_cells))
		to.z = clampf(to.z, minf(target.z, 0.0), maxf(target.z, _map_cells))
	target = Vector3(to.x, Grid.lift_at(to.x, to.z), to.z)


func _apply_zoom(size: float) -> void:
	zoom_size = clampf(size, min_size, max_size)
	_apply()
	_check_scope()


func _check_scope() -> void:
	if scope_kind == "World" and not _requested and zoom_size <= city_enter_size:
		var city_id: String = city_at.call(target)
		if city_id != "":
			_requested = true
			scope_requested.emit("City", city_id)
	elif scope_kind == "City" and not _requested and zoom_size >= city_exit_size:
		_requested = true
		scope_requested.emit("World", "")


## O app avisa qual escopo está ativo; libera novos pedidos de troca.
func set_scope(kind: String) -> void:
	scope_kind = kind
	_requested = false


func focus(point: Vector3) -> void:
	_goal = Grid.on_ground(point) if point.y == 0.0 else point # #308: quem só sabe o lugar mira o chão dali
	_goal_active = true


func set_zoom(size: float) -> void:
	_zoom_pull = Vector3.ZERO
	_zoom_goal = clampf(size, min_size, max_size)
	_apply_zoom(_zoom_goal)


func follow(node: Node3D) -> void:
	var was = following
	following = node
	if node != null and mode != ISO: # AD-197s: corpo novo (encarnou, chegou no delta): vai direto ao enquadramento, sem quadro na posição velha
		var far := node.position.distance_to(view_target) > Grid.units(3.0)
		if far or not (is_same(was, node) or Fallen.stands_in(node) or Fallen.stands_in(was)): # #1443: a vista do chão é de um corpo só, e fica com o ponto de apoio dele
			_fallen.clear()
		if _tracked and far:
			begin_blend(REVEAL_S, true) # #231: outro lugar: a câmera chega descendo, sem corte seco
		target = node.position
		_snap = true
		_snap_view()
		_settle()
		_apply()


## #1443: a vista de quem está caído acaba aqui (a câmera vai a outra pessoa).
func stand_up() -> void:
	_fallen.clear()


func release() -> void:
	following = null
	_boxes = [] # #641: os prédios eram os de perto do corpo solto


## #232: tranco curto (golpe, pouso forte). Soma até 1; nada em 1ª/3ª pessoa fora do modo jogador ou com a opção desligada.
func add_shake(amount: float) -> void:
	if shake_enabled and mode != ISO:
		shake_amount = minf(shake_amount + amount, 1.0)


## Decai o tranco e calcula o deslocamento deste quadro (independe do FPS: só `delta`).
func step_shake(delta: float) -> void:
	if shake_amount <= 0.0:
		return
	shake_amount = maxf(shake_amount - SHAKE_DECAY * delta, 0.0)
	_shake_t += delta
	var k := shake_amount * shake_amount
	shake_offset = Vector3(sin(_shake_t * 47.0), sin(_shake_t * 61.0 + 1.3), 0.0) * (k * Grid.units(SHAKE_M))
	shake_roll = sin(_shake_t * 53.0 + 0.7) * k * SHAKE_ROLL
	if shake_amount <= 0.0:
		shake_offset = Vector3.ZERO
		shake_roll = 0.0


func _process(delta: float) -> void:
	step_shake(delta)
	if shake_amount > 0.0 and following == null and mode != ISO:
		_apply()
	if (_pad_out > 0.0 or _pad_in > 0.0 or _pad_turn != 0.0 or _pad_move != Vector2.ZERO) and covered.is_valid() and covered.call():
		let_go()
	_step_sticks(delta)
	var pad := ZoomFeel.pad_clicks(_pad_out, _pad_in, delta)
	if pad != 0.0 and mode == ISO:
		wheel(pad)
	if absf(_zoom_goal - zoom_size) > 0.001:
		var next := zoom_size * pow(_zoom_goal / zoom_size, clampf(delta * 9.0, 0.0, 1.0))
		_pull(zoom_size - next)
		_apply_zoom(next)
	if _goal_active:
		target = target.lerp(_goal, clampf(delta * 5.0, 0.0, 1.0))
		_apply()
		if target.distance_to(_goal) < 0.02:
			_goal_active = false
	_step_turn(delta)
	if riding:
		pass # #1505: quem viaja num vagão tem a câmera posta por `ride`, depois que o trem andou neste quadro
	elif following != null and is_instance_valid(following):
		# no modo do jogador a câmera cola no corpo (o corpo já anda suave pela previsão); na isométrica, segue devagar
		var aim := _spot(following)
		if fx_lifts and following.get("power") != null: # #692: quem voa leva a câmera junto
			aim += following.power.drawn_at() - following.position # a altura da casa no lote (#308) mais a do poder
		if scene_framing and framing_with != null and is_instance_valid(framing_with) and framing_with != following:
			aim = aim.lerp(_spot(framing_with), 0.5) # #246: os dois corpos da interação no quadro
		target = aim if mode != ISO else target.lerp(aim, clampf(delta * 6.0, 0.0, 1.0))
		if mode != ISO:
			_tracked = true
			_advance_view(delta)
		_settle(delta)
		_apply()
	elif mode != ISO and (_blend_t < 1.0 or view_yaw != yaw or view_pitch != pitch):
		_advance_view(delta)
		_apply()


## Prédios que cobrem o corpo agora (a conta da 3ª pessoa); o app os deixa translúcidos a cada quadro.
func seen_ids() -> Dictionary:
	return _see_through


## Prédios em que o corpo está agora (a câmera olha de cima ou do cômodo).
func opened_ids() -> Dictionary:
	return _opened


## Enquadramento do modo do jogador a cada quadro: 3ª pessoa (braço de mola) ou 1ª (olho afastado da parede). `delta` 0 = ir direto.
func _settle(delta: float = 0.0) -> void:
	_boxes = blockers.call() if mode != ISO and blockers.is_valid() else []
	if mode == THIRD:
		_spring_arm(delta)
	elif mode == FIRST and blockers.is_valid():
		# #598: a conta é no ponto onde o olho é desenhado (`view_target`, a mola que segue o corpo), não no corpo: num pulo do corpo a mola
		# fica para trás e passaria pela parede
		var eye := view_target + Basis(Vector3.UP, view_yaw) * Vector3(0, eye_height(), -eye_front())
		var boxes: Array = _boxes
		var pushed := clear_of_walls(push_out(eye, boxes), view_target + Vector3(0, eye_height(), 0), boxes) # #598: nem fora (prédio) nem dentro (painel da casa)
		_fallen.step(following, target + (eye - view_target), view_yaw, delta)
		pitch = _fallen.settle(pitch, delta)
		if _fallen.offset != Vector3.ZERO:
			var low := pushed + _fallen.offset
			pushed = clear_of_walls(push_out(pushed.lerp(low, reach(pushed, low, boxes, eye_clear())), boxes), pushed, boxes)
			if _fallen.down and not Fallen.stands_in(following):
				pushed.y = maxf(pushed.y, _fallen.lowest(following.loose, pushed))
		eye_push = (Basis(Vector3.UP, view_yaw) * Basis(Vector3.RIGHT, view_pitch)).inverse() * (pushed - eye)


## AD-197p/197r/197s: a 3ª pessoa escolhe o primeiro enquadramento livre (reto atrás; mais alto; mais alto e a ombro); sem nenhum livre,
## fica o de caminho mais longo, sempre subindo para olhar o corpo de cima. Com o corpo dentro de um prédio, a câmera sobe para
## fora dele (acima do telhado) e o prédio abre. O que ainda cobrir o corpo fica translúcido.
func _spring_arm(delta: float) -> void:
	if not blockers.is_valid():
		return
	var was_snap := _snap or delta <= 0.0
	var eye := target + Vector3(0, eye_height() + shoulder_height(), 0)
	var cap := third_distance() * arm_scale() * _talk_share
	var inside := not interior_entry(eye, _boxes).is_empty()
	if _talk_step >= 0 and is_instance_valid(framing_with) and is_instance_valid(following): # #665
		if inside and _indoor:
			_solve_talk(eye, _boxes)
		elif not inside:
			_solve_street(eye, _boxes)
			cap *= _talk_share
	var boxes := within_arm(target, view_target, maxf(cap, arm) + Grid.units(OPEN_M) * arm_scale() + Grid.units(ARM_AROUND_M), _boxes)
	var full := {"arm": cap, "lift": 0.0, "shoulder": 0.0}
	var street := not inside and roof_lift(eye, boxes) <= 0.0
	var row := _filled(eye, boxes, delta) if street else boxes # #1443: para escolher o enquadramento, o vão entre duas casas é parede
	var plan := full if street else plan_third(eye, view_yaw, scene_pitch() if _indoor else view_pitch, cap, boxes, body_scale(), _in_room, _swing_goal, _talk_limit)
	var now_indoor := bool(plan.get("indoor", false))
	if now_indoor and not _indoor: # #250: entrou na casa: o olhar de dentro nasce da planta e o braço é refeito com ele
		_indoor_pitch = float(plan.pitch)
		plan = plan_third(eye, view_yaw, scene_pitch(), cap, boxes, body_scale(), _in_room, _swing_goal, _talk_limit)
	if now_indoor != _indoor:
		_trans = INDOOR_TRANSITION_S
	_in_room = bool(plan.get("room", false))
	_indoor = now_indoor
	if street:
		if was_snap or absf(wrapf(view_yaw - _yaw_was, -PI, PI)) + absf(cap - _cap_was) > 0.12 * delta:
			_still = 0.0
		_still += delta
		_calm = clampf((_still - STILL_S) * 2.0, 0.0, 1.0)
		_cap_was = cap
		_street_side(eye, cap, row, 0.0 if was_snap else delta)
		plan = {"arm": _street_arm_goal, "lift": _street_lift, "shoulder": 0.0}
		_way_wait -= delta
		if not was_snap and _way_wait <= 0.0 and absf(_swing - _swing_goal) > PI * 0.5: # #1443: num giro curto a volta inteira é sempre pior
			var by := _open_way(eye, cap, row, _swing, _swing_goal)
			if by != _swing: # #1443: escolhida a volta, ela se completa: reescolher no meio dela deixava o braço indo e vindo para sempre
				_way_wait = WAY_S
			_swing = by
	else:
		_swing_goal = float(plan.get("swing", 0.0))
		_street_lift = 0.0
	if fx_lifts and following != null and following.get("power") != null and following.power.climb != null: # #953
		plan = following.power.climb.clear_arm(plan, eye, view_yaw + (_swing if street else 0.0), view_pitch, boxes)
	var free: float = plan.arm
	var body_center := target + Vector3(0, eye_height() * 0.55, 0)
	var within := containing(body_center, boxes)
	if _snap:
		_snap = false
		_indoor_k = INDOOR_SHOULDER if _indoor else 1.0
		_int_k = 1.0 if _indoor else 0.0
		_trans = 0.0
		if _indoor:
			view_pitch = _indoor_pitch
			_v_pitch = 0.0
		eye = target + Vector3(0, eye_height() + shoulder_height(), 0)
		arm = free
		lift = plan.lift
		shoulder = plan.shoulder
		_arm_hold = 0.0
		_ots = _ots_goal(eye, boxes, cap, not within.is_empty())
		_v_ots = 0.0
		_swing = _swing_goal
		_v_swing = 0.0
	else:
		if _indoor or _trans > 0.0: # #250: dentro de casa a câmera é de enquadramento (não de colisão): mola nos dois sentidos
			_trans = maxf(0.0, _trans - delta)
			arm = move_toward(arm, lerpf(arm, free, 1.0 - exp(-INDOOR_ARM_OMEGA * delta)), INDOOR_ARM_SPEED * delta) # #268: e nunca mais rápido que isto (cômodo grande ↔ pequeno)
			_arm_hold = 0.0
		else:
			var was := arm
			_entering = 0.0 if within.is_empty() else (ENTER_S if _opened.is_empty() else maxf(0.0, _entering - delta))
			arm = _next_arm(free, cap, delta) if within else _street_arm(free, cap, delta)
			if _entering > 0.0: # #655: acabou de entrar num prédio (a casa ainda não está em foco): o braço vem do tamanho da rua ao do cômodo sem salto
				arm = maxf(arm, was - ENTER_ARM_SPEED * delta)
		var blend := 1.0 - exp(-(4.0 if _trans > 0.0 else 8.0) * delta)
		lift = lerpf(lift, plan.lift, blend)
		shoulder = lerpf(shoulder, plan.shoulder, blend)
		var r := spring(_ots, _v_ots, _ots_steady(_ots_goal(eye, row, cap, not within.is_empty()), delta), OTS_OMEGA, delta)
		_ots = r[0]
		_v_ots = r[1]
		if street and _swing_goal != 0.0: # #655: quem gira o olhar contra a parede não leva a câmera para dentro do aperto: ela segura o rumo no mundo
			_swing -= wrapf(view_yaw - _yaw_was, -PI, PI)
		var rs := spring(_swing, _v_swing, _swing_goal, SWING_OMEGA if _indoor else STREET_SWING_OMEGA, delta) # #453: o braço gira para o lado aberto pela mola (sem salto)
		_swing = rs[0]
		_v_swing = rs[1]
	_yaw_was = view_yaw
	# #655: o prédio em que o corpo já entrou não é obstáculo: a cabeça que a mola segue ainda está do lado de fora por alguns quadros, e a
	# própria casa colava a câmera nela (e a volta devagar passava pela verga da porta)
	var ahead := boxes.filter(func(entry): return not (entry[1] as AABB).has_point(eye)) if not within.is_empty() or _indoor else boxes
	_reach = _next_reach(ahead, row if street else ahead, 0.0 if was_snap else delta)
	_next_open(row if street else boxes, street and _talk_step < 0 and arm > cap * 0.995 and _reach > 0.999 and _slide.length_squared() < 0.0004 and _swing_goal == 0.0 and lift < 0.01, 0.0 if was_snap else delta)
	var head := view_target + Vector3(0, eye_height() + shoulder_height(), 0)
	var spot := head + (third_offset() + _slide) * _reach
	_hop = _past_walls(spot, body_center, boxes) if (_entering > 0.0 or _trans > 0.0) and not was_snap else Vector3.ZERO
	var seen := covering(spot + _hop, body_center, boxes, _see_through) # #641: da câmera desenhada (com o encurtar) ao corpo
	if not was_snap:
		_keep_through(seen, delta)
	if seen != _see_through:
		_see_through = seen
		see_through.emit(seen)
	if within != _opened:
		_opened = within
		opened.emit(within)


## #231: o braço ao bater encurta rápido (exponencial, e nunca acima de `free + metade da folga`: não atravessa a parede); depois de bater
## espera ARM_HOLD_S e volta devagar (linear). `free` é o que o plano deixa livre; `cap` o braço cheio (com o zoom).
func _next_arm(free: float, cap: float, delta: float) -> float:
	if free < arm - 0.0005:
		_arm_hold = ARM_HOLD_S
		var soft := free + (arm - free) * exp(-ARM_SHORTEN * delta)
		return minf(soft, free + arm_margin() * 0.5)
	if free < cap - 0.0005:
		_arm_hold = ARM_HOLD_S
	if _arm_hold > 0.0:
		_arm_hold = maxf(0.0, _arm_hold - delta)
		return minf(arm, free)
	return minf(free, arm + (cap - min_arm()) * ARM_RETURN * delta)


## #655: na rua quem segura a câmera fora do prédio é o deslize e o `reach`, na hora; o braço só muda de enquadramento, então vai suave.
func _street_arm(free: float, cap: float, delta: float) -> float:
	if free < arm - 0.0005:
		_arm_hold = _wait(ARM_HOLD_S)
		return free + (arm - free) * exp(-STREET_SHORTEN * delta)
	if free < cap - 0.0005 and arm > free - 0.0005: # encostado no que o plano dá
		_arm_hold = _wait(ARM_HOLD_S)
	_arm_hold = maxf(0.0, _arm_hold - delta)
	return arm if _arm_hold > 0.0 else minf(free, arm + (cap - min_arm()) * STREET_RETURN * _pace_back() * delta)


## Deslocamento lateral da mira por cima do ombro: some (suave) onde a lateral não cabe: câmera curta, subida, desvio, dentro de prédio
## ou lateral dentro de uma casca. Poucas contas de caixa, nenhum raycast.
func _ots_goal(eye: Vector3, boxes: Array, cap: float, inside: bool) -> float:
	if ots_m <= 0.0 or inside or absf(lift) > 0.01 or absf(shoulder) > 0.01:
		return 0.0
	var side := Grid.units(ots_m) * body_scale() * ots_side
	var right := Basis(Vector3.UP, view_yaw + _swing) * Vector3.RIGHT
	var spot := third_spot(eye)
	var pad := Grid.units(REACH_PAD_M)
	for point in [eye, (eye + spot) * 0.5, spot]:
		if inside_any(point + right * side, boxes) or in_solid(point + right * side, boxes, pad): # #641: no beco o beiral também tira o ombro
			return 0.0
	return side * clampf(arm / (cap * COMFORT), 0.0, 1.0)


## Onde a câmera da 3ª pessoa está agora (mundo): do olho, sobe `lift`, passa `shoulder` à direita e recua `arm` pelo olhar.
func third_spot(eye: Vector3) -> Vector3:
	var back := Basis(Vector3.UP, view_yaw + _swing) * Basis(Vector3.RIGHT, view_pitch) * Vector3(0, 0, 1)
	var right := Basis(Vector3.UP, view_yaw + _swing) * Vector3.RIGHT
	return eye + Vector3(0, lift, 0) + right * shoulder + back * arm


## #655: o giro (radianos) do braço na rua: o menor que deixa a câmera a STREET_VIEW_M da cabeça, deslizando rente à parede. Sem ele, com a
## parede logo atrás do corpo, a câmera parava colada na cabeça e quem é seguido saía do quadro. 0 com o caminho de trás livre: a vista só
## gira quando não há outra. Fica no lado em que está até o outro ganhar por muito; refaz a conta a cada SIDE_EVERY_S.
## #1443: quem só anda não vê a câmera ir e voltar: o que uma casa tirou dela só volta depois de CALM_S com o caminho livre, e devagar. Quem gira o
## olhar ou muda a distância (`_calm` 0) a tem de volta logo.
const CALM_S := 4.0
const CALM_SLOW := 0.3 ## fração do ritmo da volta
const STILL_S := 2.0 ## tanto tempo sem girar o olhar, e já arrumada, a câmera passa a esperar
var _calm := 0.0
var _still := 0.0
var _cap_was := 0.0
var _slide_hold := 0.0


func _wait(quick: float) -> float:
	return lerpf(quick, maxf(CALM_S, quick), _calm)


func _pace_back() -> float:
	return lerpf(1.0, CALM_SLOW, _calm)


const STREET_SWING_OMEGA := 5.0 ## rad/s: na rua a troca de lado é mais curta (no meio dela a parede deixa a câmera perto do corpo)
const SIDE_EVERY_S := 0.1
var _side_wait := 0.0
const WAY_S := 0.8
var _way_wait := 0.0


## #1443: um giro só, escolhido com folga e mantido: a rua (com os vãos tapados) é olhada de onde o corpo está e de onde ele vai estar em
## AHEAD_S, o de agora fica enquanto couber, e um menor só o troca depois de caber por EASE_S seguidos. Quem passa por uma fileira de casas
## não vê a câmera ir e voltar a cada quina.
func _street_side(eye: Vector3, cap: float, row: Array, delta: float) -> void:
	_side_wait -= delta
	if delta > 0.0 and _side_wait > 0.0 and eye.distance_to(_side_at) < Grid.units(SIDE_MOVED_M) and absf(wrapf(view_yaw - _side_yaw, -PI, PI)) < SIDE_TURNED and is_same(_side_row, _gaps_of):
		return # o corpo e o olhar quase não mudaram de lugar: vale a resposta de há pouco
	if delta <= 0.0: # outro lugar ou outro corpo: a subida e a espera eram de lá
		_street_lift = 0.0
		_ease = 0.0
	_side_at = eye
	_side_yaw = view_yaw
	_side_row = _gaps_of
	var going := (_v_target * AHEAD_S).limit_length(Grid.units(AHEAD_MOST_M))
	var next := eye + Vector3(going.x, 0.0, going.z)
	if reach(eye, next, row, Grid.units(REACH_PAD_M)) < 1.0:
		next = eye
	var asked := [eye, next, view_yaw, view_pitch, cap, snappedf(_ots, 0.001), body_scale()]
	if asked != _side_asked or not is_same(_side_asked_row, row): # parado, o que já foi medido vale
		_side_asked = asked
		_side_asked_row = row
		_side_seen.clear()
		_rise_seen = -1.0
	var held := _swing_goal
	var here := _side(eye, next, held, cap, row)
	var now := here[0]
	_street_arm_goal = here[1] if _street_lift <= 0.0 else cap
	if delta > 0.0 and _side_wait > 0.0 and (_poor or now >= cap * SIDE_KEEP): # o que deixou de servir se troca na hora
		return
	var spent := SIDE_EVERY_S - _side_wait
	_side_wait = SIDE_EVERY_S
	if held == 0.0:
		var rise := 0.0 if now >= cap * SLIDE_COMFORT else _rise_over(eye, next, cap, row)
		if rise > 0.0 or _street_lift > 0.0: # a subida também fica até caber por baixo por EASE_S
			_ease = _ease + spent if rise < _street_lift else 0.0
			if rise >= _street_lift or _ease >= _wait(EASE_S) or now < cap * SLIDE_COMFORT:
				_street_lift = rise
		if _street_lift > 0.0:
			_street_arm_goal = cap
			return
	if held == 0.0 and now >= cap * SLIDE_COMFORT:
		_ease = 0.0
		return
	var serves := now >= cap * SIDE_KEEP and delta > 0.0 # o de agora ainda serve
	var best := held
	var best_cost := INF
	var most := held
	var most_room := now + cap * 0.15
	for turn: float in SIDES:
		for sign: float in [ots_side, -ots_side]:
			var at := deg_to_rad(turn) * sign
			var cost := absf(at) + (0.0 if serves else absf(at - held) * 0.5) + (0.0 if sign == ots_side else 0.05)
			if cost >= best_cost:
				continue
			var needs := cap * (STRAIGHT_KEEP if turn == 0.0 else SLIDE_COMFORT)
			var room := _side(eye, next, at, cap, row, minf(needs, most_room))[0]
			if turn == 0.0 and room < cap * SLIDE_COMFORT:
				cost += 0.15 # curto, mas sem girar a vista: só perde para quem quase não a mexe
			if room >= needs and cost < best_cost:
				best = at
				best_cost = cost
			elif room > most_room:
				most = at
				most_room = room
			if turn == 0.0:
				break
	if best_cost == INF: # nenhum dá a distância: o que dá mais, e só se ganha de verdade do de agora
		best = most
	elif serves:
		_ease = _ease + spent if absf(best) < absf(held) - deg_to_rad(4.0) else 0.0
		if _ease < _wait(EASE_S):
			return
	_ease = 0.0
	_swing_goal = best
	var chosen := _side(eye, next, best, cap, row)
	_poor = chosen[0] < cap * SIDE_KEEP # nem o melhor serve: não se refaz a conta a cada quadro
	_street_arm_goal = chosen[1]


const SIDE_MOVED_M := 0.3 ## a conta dos lados se refaz a cada tanto que o corpo anda, a cada SIDE_TURNED que o olhar gira, ou a cada SIDE_EVERY_S
const SIDE_TURNED := deg_to_rad(4.0)
var _side_at := Vector3.INF
var _side_yaw := 0.0
var _side_row: Array = []
const STRAIGHT_KEEP := 0.55 ## fração do braço com que a câmera reta vale mais que girar a vista
const SIDE_KEEP := 0.45 ## e a com que o enquadramento de agora ainda fica
const SIDES := [0.0, 5.0, 10.0, 15.0, 20.0, 30.0, 40.0, 50.0, 60.0, 70.0, 80.0, 90.0, 105.0, 120.0, 140.0, 160.0]
const AHEAD_S := 0.35
const AHEAD_MOST_M := 4.0
const EASE_S := 0.9
var _ease := 0.0
var _street_arm_goal := 3.0
var _street_lift := 0.0
var _poor := false


var _row_shut := [] ## os vãos tapados de `_row`
var _side_asked := [] ## de onde e para onde se olhou a rua
var _side_asked_row: Array = []
var _side_seen := {} ## giro -> `_side`
var _rise_seen := -1.0


## (distância que o giro dá, braço que ele pede). O braço é o que sobra para trás depois do deslize; o quase cheio é cheio (o deslize e o `reach` cuidam do resto).
## Quem já dá menos que `least` perdeu: o resto só tiraria mais, e a resposta incompleta não se guarda.
func _side(eye: Vector3, next: Vector3, turn: float, cap: float, row: Array, least := 0.0) -> PackedFloat64Array:
	if _side_seen.has(turn):
		return _side_seen[turn]
	var full := _slid_way(eye, turn, cap, row)
	var room := full[0]
	var kept := full[1]
	if room < least:
		return full
	if next != eye:
		full = _slid_way(next, turn, cap, row)
		room = minf(room, full[0])
		kept = minf(kept, full[1])
	var pull := cap if kept >= SLIDE_COMFORT else clampf(kept * cap, min_arm(), cap)
	if room < cap * SLIDE_COMFORT:
		room = minf(room, _slid_way(eye, turn, pull, row)[0]) # o braço curto desliza por outra face: vale a distância que ele dá, não a que o cheio daria
	var out := PackedFloat64Array([room, pull]) # não `Vector2`: em 32 bits dois lados iguais deixam de empatar
	_side_seen[turn] = out
	return out


## A subida que passa por cima de um muro baixo com o braço cheio, sem girar a vista; 0 se nenhuma passa.
func _rise_over(eye: Vector3, next: Vector3, cap: float, row: Array) -> float:
	if _rise_seen >= 0.0:
		return _rise_seen
	_rise_seen = 0.0
	var asked := Basis(Vector3.UP, view_yaw) * Basis(Vector3.RIGHT, view_pitch) * Vector3(0, 0, cap)
	for option in third_options(body_scale()):
		var up := Vector3(0, option[0], 0)
		if option[0] <= 0.0 or option[1] != 0.0:
			continue
		if reach(eye, eye + up + asked, row, arm_margin()) >= 1.0 and reach(next, next + up + asked, row, arm_margin()) >= 1.0:
			_rise_seen = option[0]
			break
	return _rise_seen


func _slid(eye: Vector3, turn: float, length: float, row: Array) -> Vector3:
	return slide(eye, Basis(Vector3.UP, view_yaw + turn) * (Vector3(_ots, 0, 0) + Basis(Vector3.RIGHT, view_pitch) * Vector3(0, 0, length)), row, Grid.units(SLIDE_LEAD_M))


## (a distância que a câmera ganha, a fração (0..1) do braço que fica para trás do corpo) depois do deslize e do `reach`.
func _slid_way(eye: Vector3, turn: float, length: float, row: Array) -> PackedFloat64Array:
	var path := _slid(eye, turn, length, row)
	var open := reach(eye, eye + path, row, arm_margin())
	var room := minf(path.length() * open, length)
	var back3 := Basis(Vector3.UP, view_yaw + turn).z
	var back := Vector2(back3.x, back3.z)
	var kept := Vector2(path.x, path.z)
	var behind := kept.dot(back)
	if behind < length * cos(view_pitch) * 0.3: # por cima da cabeça não é longe
		room = minf(room, length * 0.3)
	elif absf(kept.cross(back)) >= length * 0.35: # o deslize curto é de graça; o longo já é outro enquadramento
		room = minf(room, length * 0.5)
	return PackedFloat64Array([room, clampf(behind / (length * cos(view_pitch)), 0.0, 1.0) * open])


## #1443: o ombro que saiu porque o lado apertou só volta depois de o lado ficar livre por OTS_BACK_S.
const OTS_BACK_S := 0.9
var _ots_wait := 0.0


func _ots_steady(goal: float, delta: float) -> float:
	_ots_wait = _wait(OTS_BACK_S) if goal == 0.0 else maxf(0.0, _ots_wait - delta)
	return 0.0 if _ots_wait > 0.0 else goal


## A troca de lado vai por onde há espaço: pela frente do corpo se o caminho curto a espreme entre ele e a parede (o giro volta com uma
## volta a mais ou a menos e a mola faz o resto).
func _open_way(eye: Vector3, cap: float, boxes: Array, from: float, to: float) -> float:
	while absf(to - from) > TAU:
		from += TAU * signf(to - from)
	var full := {"arm": cap, "lift": 0.0, "shoulder": 0.0}
	var other := from + TAU * signf(to - from)
	var short := INF
	var long := INF
	for i in 5:
		var t := (i + 1) / 6.0
		short = minf(short, _arm_room(eye, lerpf(from, to, t), full, boxes))
		long = minf(long, _arm_room(eye, lerpf(other, to, t), full, boxes))
	var open := Grid.units(STREET_VIEW_M)
	return other if short < open * 0.5 and long > open * 0.8 else from # só por um caminho aberto de verdade: no beco os dois apertam, e trocar a cada conferência fazia a câmera ir e voltar


## #1443: o vão estreito entre dois prédios. Quem passa por uma fileira de casas via a câmera entrar em cada vão e sair dele: para escolher
## o enquadramento o vão conta como parede (a trava de não atravessar, não). Quem entra nele, ou fica olhando por ele, o abre (OPEN_S);
## ele se fecha de novo quando deixa de valer pelo mesmo tempo.
const GAP_M := 4.2
const OPEN_S := 2.0
var _gaps: Array = [] ## [vão, entrada]: a entrada (como a de um prédio) vai de uma casa à outra, com o vão dentro: fachada sem quina
var _gaps_of: Array = [] ## os prédios de que saíram
var _row: Array = [] ## a última resposta, e quando e onde foi dada
var _row_s := 0.0
var _row_at := Vector3.INF
var _open := {} ## id do vão -> segundos (até OPEN_S) de quem está nele ou olha por ele


func _filled(eye: Vector3, boxes: Array, delta: float) -> Array:
	var same := _gaps_of.size() == boxes.size()
	for i in boxes.size():
		if not same or not is_same(_gaps_of[i], boxes[i]):
			same = false
			break
	_row_s += delta
	if not same:
		_gaps_of = boxes
		_gaps = gaps_between(boxes, Grid.units(GAP_M))
		var kept := {} # só os vãos daqui: os que ficaram para trás se esquecem
		for gap in _gaps:
			kept[gap[1][0]] = _open.get(gap[1][0], 0.0)
		_open = kept
	elif delta > 0.0 and _row_s < SIDE_EVERY_S and eye.distance_to(_row_at) < Grid.units(SIDE_MOVED_M):
		return _row
	delta = _row_s
	_row_s = 0.0
	_row_at = eye
	if _gaps.is_empty():
		if not same:
			_row = boxes
		return _row
	var out := []
	var shut := []
	var far := eye + third_offset()
	var way := -1.0 # o caminho é um só para todos os vãos: mede-se uma vez
	for gap in _gaps:
		var wide: AABB = gap[0]
		var id: String = gap[1][0]
		var spent: float = _open.get(id, 0.0)
		if wide.has_point(eye):
			spent = OPEN_S * 2.0
		else:
			var looks := wide.intersects_segment(eye, far) != null
			if looks and way < 0.0:
				way = reach(eye, far, boxes, Grid.units(REACH_PAD_M))
			spent = minf(spent + delta, OPEN_S * 2.0) if looks and way >= 1.0 else maxf(spent - delta, 0.0)
		_open[id] = spent
		if spent < OPEN_S:
			out.append(gap[1])
			shut.append(id)
	if same and shut == _row_shut: # a mesma lista: quem mediu por ela não mede de novo
		return _row
	_row_shut = shut
	out.append_array(boxes) # as fachadas inteiras primeiro: o deslize corre por elas
	_row = out
	return out


static func gaps_between(boxes: Array, most: float) -> Array:
	var out := []
	for i in boxes.size():
		for j in range(i + 1, boxes.size()):
			if boxes[i].size() > 4 or boxes[j].size() > 4:
				continue
			var a: AABB = boxes[i][1]
			var b: AABB = boxes[j][1]
			for axis in [0, 2]:
				var other: int = 2 - axis
				var from := minf(a.end[axis], b.end[axis])
				var to := maxf(a.position[axis], b.position[axis])
				var low := maxf(a.position[other], b.position[other])
				var high := minf(a.end[other], b.end[other])
				if to <= from or to - from > most or high - low < most * 0.5:
					continue
				var box := AABB()
				box.position[axis] = from
				box.size[axis] = to - from
				box.position[other] = low
				box.size[other] = high - low
				box.position.y = maxf(a.position.y, b.position.y)
				box.size.y = maxf(minf(a.end.y, b.end.y) - box.position.y, 0.0)
				var both := box
				both.position[axis] = minf(a.position[axis], b.position[axis])
				both.size[axis] = maxf(a.end[axis], b.end[axis]) - both.position[axis]
				out.append([box, ["%s|%s" % [boxes[i][0], boxes[j][0]], both, both, []]])
	return out


## A distância da cabeça à câmera que o plano dá de fato com o braço girado de `turn`: deslizando nos prédios, até o primeiro que o corta.
func _arm_room(eye: Vector3, turn: float, plan: Dictionary, boxes: Array) -> float:
	var path := Basis(Vector3.UP, view_yaw + turn) * (Vector3(0, plan.lift, 0) + Basis(Vector3.RIGHT, view_pitch) * Vector3(plan.shoulder, 0, plan.arm))
	path = slide(eye, path, boxes, arm_margin())
	return path.length() * reach(eye, eye + path, boxes, arm_margin())


## #655: o caminho da cabeça à câmera desliza no prédio em que bate em vez de parar nele: o fim perde só o que entra pela face (parede ou
## parte de baixo do beiral). Rente à parede, encurtar em linha reta colava a câmera na cabeça de um quadro para o outro.
static func slide(from: Vector3, path: Vector3, boxes: Array, pad: float) -> Vector3:
	var to := over_hill(from, from + path, pad) # #308: a encosta atrás do corpo primeiro: a câmera sobe com ela
	var span := AABB(from, Vector3.ZERO).expand(to).grow(pad)
	for again in 2: # a segunda volta pega a quina que o primeiro deslize encontra
		var moved := false
		for entry in boxes:
			if not span.intersects(shell_of(entry)) or entry.size() > 4 and bool(entry[4]) or (entry[1] as AABB).has_point(from):
				continue
			for solid: AABB in [entry[1], roof_of(entry)]:
				if solid.size.y <= 0.0 or solid.has_point(from):
					continue
				var axis := -1 # #1443: a face que pede o menor desvio, das que separam a cabeça do sólido
				var low := true
				var near := 0.0
				var least := INF
				for a in 3:
					var under := solid.position[a] - from[a]
					var over := from[a] - solid.end[a]
					var gap := maxf(under, over)
					if gap <= 0.0:
						continue
					var room := minf(pad if a == 1 else minf(pad, arm_margin()), gap) # a cabeça já dentro da folga: a face passa por ela, e o caminho corre rente
					var push := maxf(to[a] - solid.position[a] + room, 0.0) if under > over else maxf(solid.end[a] + room - to[a], 0.0)
					if push < least:
						least = push
						axis = a
						low = under > over
						near = room
				if axis < 0:
					continue
				var side := Vector3(pad, pad, pad)
				side[axis] = near * 0.99
				if AABB(solid.position - side, solid.size + side * 2.0).intersects_segment(from, to) == null:
					continue
				if low:
					to[axis] = minf(to[axis], solid.position[axis] - near)
				else:
					to[axis] = maxf(to[axis], solid.end[axis] + near)
				moved = true
		if not moved:
			break
	return to - from


const HILL_LOOKS := 10 ## #308: pontos do caminho em que se olha o chão (o braço cheio tem ~2 células)


## #308: o fim do caminho sobe o que a encosta sobe além da folga que ele já tinha sobre o chão do corpo, até HILL_RISE do tamanho dele (o
## barranco a pique fica para o `reach`). Só a subida conta: no plano, e com o morro descendo atrás, o caminho é o pedido.
const HILL_RISE := 1.0


static func over_hill(from: Vector3, to: Vector3, pad: float) -> Vector3:
	if not Grid.hilly():
		return to
	var floor_y := Grid.lift_at(from.x, from.z)
	if from.y < floor_y: # na gruta: a encosta está por cima
		return to
	var up := 0.0
	for i in range(1, HILL_LOOKS + 1):
		var t := float(i) / HILL_LOOKS
		var at := from.lerp(to, t)
		var rise := Grid.lift_at(at.x, at.z) - floor_y
		if rise > 0.0:
			up = maxf(up, (rise - maxf(at.y - floor_y - pad, 0.0)) / t)
	return to + Vector3(0, minf(up, from.distance_to(to) * HILL_RISE), 0)


## #308: a fração do segmento `from` → `to` antes de ele chegar a menos de `pad` do chão da encosta (1 = livre, e sempre no mundo plano).
static func hill_reach(from: Vector3, to: Vector3, pad: float) -> float:
	if not Grid.hilly():
		return 1.0
	var gap := from.y - Grid.lift_at(from.x, from.z) - pad
	if gap <= 0.0: # na gruta, ou a cabeça rente ao chão: não é a encosta de trás que segura
		return 1.0
	for i in range(1, HILL_LOOKS + 1):
		var at := from.lerp(to, float(i) / HILL_LOOKS)
		var left := at.y - Grid.lift_at(at.x, at.z) - pad
		if left < 0.0:
			return (i - 1 + gap / (gap - left)) / HILL_LOOKS
		gap = left
	return 1.0


## #655: entrando em casa, a câmera cruza a espessura da parede de uma vez: quando cairia dentro dela, fica na face mais próxima. Devolve o
## desvio (mundo). Recuar pelo braço até sair dela custava quase o braço todo quando ele corre ao longo da fachada.
static func _past_walls(spot: Vector3, body: Vector3, boxes: Array) -> Vector3:
	var pad := Grid.units(REACH_PAD_M)
	var at := spot
	for entry in boxes:
		if entry.size() < 4 or not (entry[1] as AABB).grow(pad).has_point(body):
			continue
		for again in 2: # a segunda volta pega a parede que faz quina com a primeira
			for wall: AABB in entry[3]:
				var thick := wall.grow(pad)
				if not thick.has_point(at):
					continue
				var axis := 0 if wall.size.x < wall.size.z else 2
				at[axis] = thick.position[axis] - 0.001 if at[axis] < thick.get_center()[axis] else thick.end[axis] + 0.001
	return at - spot


## #641: o caminho da cabeça à câmera da 3ª pessoa no mundo (giro, inclinação, ombro, subida e braço de agora, sem o encurtar).
func third_offset() -> Vector3:
	return Basis(Vector3.UP, view_yaw + _swing) * (Vector3(_ots, lift, 0) + Basis(Vector3.RIGHT, view_pitch) * Vector3(shoulder, 0, arm))


## #214: quanto a lente fecha (graus) enquanto a 3ª pessoa está recuada: o corpo ocupa o mesmo na tela.
func open_lens() -> float:
	return -OPEN_LENS * _lens if mode == THIRD else 0.0


## #214: a lente que fecha aumenta tudo na tela, e o motor gráfico trocaria gente, serra e árvore por malhas mais cheias. A tolerância (pontos da tela) cresce o mesmo
## tanto: a cada distância, a malha é a que a lente de sempre escolhe.
func _same_detail() -> void:
	if not is_inside_tree():
		return
	var lens := 0.0 if build_view else open_lens()
	var wanted := LOD_PX * tan(deg_to_rad(BASE_FOV) * 0.5) / tan(deg_to_rad(BASE_FOV + lens) * 0.5)
	var screen := get_viewport()
	if absf(screen.mesh_lod_threshold - wanted) > 0.005 or lens == 0.0 and screen.mesh_lod_threshold != LOD_PX:
		screen.mesh_lod_threshold = wanted


## #214: o recuo de rua aberta, em unidades.
func open_arm() -> float:
	return Grid.units(OPEN_M) * arm_scale() * _wide if _wide > 0.0 else 0.0


## Quanto do recuo cabe (0 a 1) atrás de onde a câmera está, a `pad` de qualquer prédio e acima do chão.
func _open_room(row: Array, pad: float) -> float:
	var more := Grid.units(OPEN_M) * arm_scale()
	var from := view_target + Vector3(0, eye_height() + shoulder_height(), 0) + (third_offset() + _slide) * _reach
	var back := Basis(Vector3.UP, view_yaw + _swing) * Basis(Vector3.RIGHT, view_pitch) * Vector3(0, 0, 1)
	var free := more
	if back.y < -0.001: # olhando para cima, o recuo desce
		free = clampf((from.y - maxf(view_target.y, Grid.lift_at(from.x, from.z)) - Grid.units(HILL_CLEAR_M)) / -back.y, 0.0, more)
	var far := from + back * more
	var head := view_target + Vector3(0, eye_height(), 0)
	for entry in row:
		var solids: Array = [shell_of(entry)]
		if (entry[1] as AABB).has_point(head): # a casa em que se está entrando: contam as paredes
			solids = entry[3] if entry.size() > 3 else []
		for solid: AABB in solids:
			var thick := solid.grow(pad)
			if thick.has_point(from):
				return 0.0
			var hit = thick.intersects_segment(from, far)
			if hit != null:
				free = minf(free, from.distance_to(hit))
	return clampf(free / more, 0.0, 1.0)


## A câmera só se afasta com o braço cheio, sem giro, subida, deslize nem encurtar. Quem gira o olhar varre o que está ao lado: a folga pedida cresce com o giro,
## e o recuo já se foi, suave, quando a parede chega. Nunca fica além do que cabe.
func _next_open(row: Array, steady: bool, delta: float) -> void:
	if not steady and _wide <= 0.0 and delta > 0.0:
		_open_wait = OPEN_WAIT_S
		return
	var goal := _open_room(row, arm_margin() + absf(_v_yaw) * Grid.units(THIRD_DISTANCE_M + OPEN_M) * OPEN_AHEAD_S) if steady else 0.0
	if delta <= 0.0:
		_wide = goal
		_lens = goal
		_open_wait = 0.0
	elif goal < _wide:
		_open_wait = OPEN_WAIT_S
		_wide = minf(goal + (_wide - goal) * exp(-OPEN_IN * delta), _open_room(row, Grid.units(REACH_PAD_M)))
		_wide = _wide if _wide > 0.002 else 0.0
	elif goal <= _wide + 0.02:
		_open_wait = maxf(_open_wait, OPEN_WAIT_S if goal < 0.98 else 0.0)
	elif _open_wait > 0.0:
		_open_wait -= delta
	else:
		_wide = minf(goal, _wide + OPEN_BACK * delta)


## #641/#655: a fração do caminho de agora (`_reach`). A conta é na distância desenhada (da cabeça à câmera): encurta com mola rápida até
## a pedida pela folga larga, segura um pouco e volta devagar; nunca além da folga estreita nem do caminho pedido. Distância, não fração:
## no beco o caminho pedido muda de tamanho e de rumo (ombro, subida) e a câmera não vai e volta com ele. `delta` 0 = direto.
func _next_reach(boxes: Array, row: Array, delta: float) -> float:
	var head := view_target + Vector3(0, eye_height() + shoulder_height(), 0)
	var offset := third_offset()
	var home := _indoor or _in_room
	var clear := not home and _slide == Vector3.ZERO and not Grid.hilly() and not _near_path(head, offset, row) # rua livre: nada disto pede conta
	var glide := Vector3.ZERO if clear else slide(head, offset, boxes if home else row, Grid.units(REACH_PAD_M if home else SLIDE_LEAD_M)) - offset # em casa só o vizinho conta, e só se o plano o tocar
	var street_goal := 0.0 if home else 1.0
	_street_k = street_goal if delta <= 0.0 else move_toward(_street_k, street_goal, delta / INDOOR_TRANSITION_S)
	var back := 1.0
	if not home and delta > 0.0 and _calm > 0.0 and absf(_swing - _swing_goal) < 0.05 and glide.length_squared() < _slide.length_squared() * 0.98:
		_slide_hold -= delta
		back = 0.0 if _slide_hold > 0.0 else 0.25 * _pace_back()
	else:
		_slide_hold = CALM_S
	_slide = glide if delta <= 0.0 else _slide.lerp(glide, 1.0 - exp(-(INDOOR_ARM_OMEGA if home else SLIDE_OMEGA * back) * delta))
	var sliding := glide != Vector3.ZERO or _slide.length_squared() > 0.0000001
	if not sliding:
		_slide = Vector3.ZERO
	else: # enquanto o deslize suave não chega, o que passa da folga estreita desliza na hora
		_slide = slide(head, offset + _slide, boxes, Grid.units(REACH_PAD_M)) - offset
	if delta > 0.0 and not home:
		_slide = _steady_way(offset, offset + _slide, delta) - offset
	_way = atan2(offset.x + _slide.x, offset.z + _slide.z)
	var goal := head + offset + glide # aonde o deslize chega: a folga larga conta ali, não no meio do caminho
	offset += _slide
	var length := offset.length()
	var hard := 1.0 if clear else reach(head, head + offset, boxes, Grid.units(REACH_PAD_M))
	if offset.y < 0.0: # olhando para cima o braço desce: para antes do chão em que o corpo pisa
		hard = minf(hard, maxf(head.y - view_target.y - Grid.units(GROUND_CLEAR_M), 0.0) / -offset.y)
	var soft := hard if clear else minf(reach(head, goal, row, arm_margin()), hard)
	if delta <= 0.0 or length < 0.0001:
		_reach_hold = 0.0
		_reach_d = soft * length
		_reach_len = length
		return soft
	var want := soft * length
	var d := want
	if _indoor or _in_room: # #655: dentro de casa o braço já tem a mola dele: o que a rua encurtou volta no mesmo ritmo, sem parar no vão da porta
		d = minf(want, _reach_d + maxf((want - _reach_d) * (1.0 - exp(-INDOOR_ARM_OMEGA * 2.0 * delta)), length - _reach_len)) if want > _reach_d else want + (_reach_d - want) * exp(-REACH_SHORTEN * delta)
	elif soft < 1.0 and want < _reach_d:
		d = want + (_reach_d - want) * exp(-REACH_SHORTEN * delta)
		_reach_hold = REACH_HOLD_S if home else _wait(REACH_HOLD_S)
	elif _reach_hold > 0.0 and (soft < 1.0 or _calm > 0.5 and not home):
		_reach_hold = maxf(0.0, _reach_hold - delta)
		d = _reach_d
	elif want > _reach_d:
		_reach_hold = 0.0
		d = minf(want, _reach_d + REACH_RETURN * (1.0 if home else _pace_back()) * length * delta)
	d = minf(d, minf(hard, 1.0) * length)
	_reach_d = d
	_reach_len = length
	return d / length


## Algum prédio toca a caixa que envolve o caminho, com a folga larga?
static func _near_path(from: Vector3, path: Vector3, boxes: Array) -> bool:
	var span := AABB(from, Vector3.ZERO).expand(from + path).grow(Grid.units(SLIDE_LEAD_M))
	for entry in boxes:
		if span.intersects(shell_of(entry)):
			return true
	return false


## A câmera não dá a volta na cabeça mais rápido que VIEW_TURN_MAX, fora o que o próprio olhar girou: espremida contra a parede (ou no
## beco) a troca de lado virava meia volta da vista em poucos quadros. Só muda o rumo do caminho; o `reach` o encurta se ele tocar em algo.
const VIEW_TURN_MAX := 6.0 ## rad/s: meia volta em ~0,5 s
var _way := 0.0
var _yaw_was := 0.0
var _aim_was := 0.0


func _steady_way(asked: Vector3, path: Vector3, delta: float) -> Vector3:
	var aim := absf(wrapf(view_yaw - _aim_was, -PI, PI))
	_aim_was = view_yaw
	if asked == path and absf(_swing - _swing_goal) < 0.01:
		return path
	var turned := wrapf(atan2(path.x, path.z) - _way, -PI, PI)
	var most := VIEW_TURN_MAX * delta + aim
	return path if absf(turned) <= most else path.rotated(Vector3.UP, signf(turned) * most - turned)


## #641/#655: a fração (0..1) do segmento `from` → `to` antes do primeiro sólido de prédio do mundo (a caixa e o volume do telhado, com o
## beiral) crescido de `pad`. A casa em foco não conta (dentro dela valem os painéis); o prédio em que `from` está (o corpo dentro dele)
## não encurta. Rente à parede, sob o beiral, o ar sob ele é livre, mas o beiral não; com `from` na folga de um sólido, conta o sólido.
static func reach(from: Vector3, to: Vector3, boxes: Array, pad: float) -> float:
	var length := from.distance_to(to)
	if length < 0.0001:
		return 1.0
	var best := hill_reach(from, to, pad) # #308
	var span := AABB(from, Vector3.ZERO).expand(to).grow(pad)
	for entry in boxes:
		if not span.intersects(shell_of(entry)) or entry.size() > 4 and bool(entry[4]):
			continue
		var box: AABB = entry[1]
		if box.has_point(from):
			continue
		for solid: AABB in [box, roof_of(entry)]:
			if solid.size.y <= 0.0 or solid.has_point(from):
				continue
			var grown := solid.grow(pad)
			if grown.has_point(from):
				grown = solid
			else: # #1443: a face de que a cabeça já está mais perto que a folga cresce só até ela (como no `slide`): sair rente à quina do beiral não é bater nele
				for a in [0, 2]:
					var gap := maxf(solid.position[a] - from[a], from[a] - solid.end[a])
					if gap > 0.0 and gap < pad:
						grown.position[a] = solid.position[a] - gap * 0.99
						grown.size[a] = solid.size[a] + gap * 1.98
			var hit = grown.intersects_segment(from, to)
			if hit != null:
				best = minf(best, from.distance_to(hit) / length)
	return best


## #655: o encurtar da transição no ponto `s` (0..1) do caminho `from` → `to`: nunca além do que `reach` deixa ali e sem degrau. A linha da
## cabeça que passa pela quina de um telhado abre ou fecha de uma vez (a câmera saltava até 3,5 m num quadro na chegada animada): o
## caminho é conhecido, então o encurtar começa antes e acaba depois, no máximo BLEND_SLOPE por unidade de `s`.
const BLEND_SLOPE := 1.2
const BLEND_SAMPLES := 32


static func blend_reach(head: Vector3, from: Vector3, to: Vector3, s: float, boxes: Array, pad: float) -> float:
	var span := AABB(head, Vector3.ZERO).expand(from).expand(to)
	var near := boxes.filter(func(entry): return not (entry.size() > 4 and bool(entry[4])) and shell_of(entry).grow(pad).intersects(span))
	if near.is_empty() and not Grid.hilly():
		return 1.0
	var best := reach(head, from.lerp(to, s), near, pad)
	for i in BLEND_SAMPLES + 1:
		var t := float(i) / BLEND_SAMPLES
		var ramp := BLEND_SLOPE * absf(t - s)
		if ramp < best:
			best = minf(best, reach(head, from.lerp(to, t), near, pad) + ramp)
	return best


## #641: os prédios que o braço da câmera pode tocar agora: a planta da casca a menos de `arm` do corpo (ou de onde a mola o segue). A
## lista do app é larga (dezenas de prédios, para durar vários passos) e o plano a percorre muitas vezes por quadro. A casa em foco fica.
const ARM_AROUND_M := 3.0 ## o ombro, o beiral e as folgas, além do braço


static func within_arm(body: Vector3, seen: Vector3, arm: float, boxes: Array) -> Array:
	var from := Vector2(minf(body.x, seen.x) - arm, minf(body.z, seen.z) - arm)
	var to := Vector2(maxf(body.x, seen.x) + arm, maxf(body.z, seen.z) + arm)
	var out: Array = []
	for entry in boxes:
		var shell: AABB = entry[2] if entry.size() > 2 else entry[1]
		if entry.size() > 4 or (shell.position.x < to.x and shell.position.z < to.y and shell.end.x > from.x and shell.end.z > from.y):
			out.append(entry)
	return out


## #641: `point` está num sólido de prédio do mundo (a caixa ou o volume do telhado, com o beiral) crescido de `pad`? A casa em foco não conta.
static func in_solid(point: Vector3, boxes: Array, pad: float) -> bool:
	for entry in boxes:
		if entry.size() > 4 and bool(entry[4]):
			continue
		var box: AABB = entry[1]
		if box.grow(pad).has_point(point) or roof_of(entry).grow(pad).has_point(point):
			return true
	return false


## #641: o volume do telhado de um prédio do mundo: da altura das paredes (a caixa vai `Dress.u(0.9)` acima delas) ao topo da casca, com o
## beiral. Abaixo do beiral, fora da caixa, é ar (quem anda rente à parede fica ali).
static func roof_of(entry: Array) -> AABB:
	var box: AABB = entry[1]
	var shell := shell_of(entry)
	var wall_top := maxf(box.end.y - Dress.u(0.9), box.position.y)
	return AABB(Vector3(shell.position.x, wall_top, shell.position.z), Vector3(shell.size.x, maxf(shell.end.y - wall_top, 0.0), shell.size.z))


## #655: a altura em que `point` fica acima de toda casca de prédio do mundo (com `pad`) em cuja planta ele está; a própria altura se fora.
static func above_shells(point: Vector3, boxes: Array, pad: float) -> float:
	var y := point.y
	for entry in boxes:
		if entry.size() > 4 and bool(entry[4]):
			continue
		var shell := shell_of(entry).grow(pad)
		if point.x > shell.position.x and point.x < shell.end.x and point.z > shell.position.z and point.z < shell.end.z and y < shell.end.y:
			y = shell.end.y
	return y


const COMFORT := 0.6 ## fração do braço cheio que já basta para a vista ser boa (abaixo disso tenta subir e passar a ombro)


## Enquadramentos tentados, na ordem: [subida em unidades da grade, ombro em unidades]. O corpo é escalado (criança sobe menos).
static func third_options(scale: float) -> Array:
	var up := Grid.units(1.0) * scale
	var side := Grid.units(0.6) * scale
	var wide := Grid.units(1.2) * scale # AD-197s3: passar a ombro, nos dois lados, ANTES de subir (prédio colado atrás: dobra a esquina)
	return [[0.0, 0.0], [0.0, wide], [0.0, -wide], [up, 0.0], [up * 2.0, 0.0], [up * 2.0, side], [up * 2.0, -side], [up * 3.0, 0.0]]


## Escolhe {arm, lift, shoulder} da 3ª pessoa: o primeiro enquadramento com caminho livre >= COMFORT do braço cheio e câmera fora de
## qualquer caixa; senão o de maior caminho (empate: o menos deslocado), com a subida mínima de quem ficou colado ao corpo.
## Cada entrada de `boxes` é [id, caixa] ou [id, caixa, casca]: a caixa diz onde o corpo está; a casca (caixa + beiral e cumeeira do
## telhado) é o que a câmera não pode tocar. Corpo dentro de um prédio: câmera acima da casca (AD-197s), nunca dentro das paredes.
static func plan_third(eye: Vector3, yaw: float, pitch: float, length: float, boxes: Array, scale: float = 1.0, was_room: bool = false, swing_was: float = 0.0, limit: float = INF) -> Dictionary:
	var back := Basis(Vector3.UP, yaw) * Basis(Vector3.RIGHT, pitch) * Vector3(0, 0, 1)
	var inner := interior_entry(eye, boxes) # #227: a casa em foco (sem casca de prédio)
	if not inner.is_empty(): # #250: de dentro, a câmera sobe e olha o cômodo em diagonal (parede e móvel no caminho ficam translúcidos)
		var others: Array = boxes.filter(func(entry): return not (entry.size() > 4 and bool(entry[4])))
		return InteriorCamera.plan(eye, back, pitch, inner, length / third_distance(), third_distance(), others, min_arm(), swing_was, limit)
	var room := roof_lift(eye, boxes)
	if room > 0.0:
		# histerese (AD-197s3): quem já está no cômodo só sai com 15% a menos de espaço; quem está em cima só entra com 15% a mais
		var inside := room_plan(eye, back, length, boxes, room_arm() * (0.85 if was_room else 1.15))
		if not inside.is_empty():
			inside["room"] = true
			return inside
	if room > 0.0: # #222: corte de RPG: a câmera fica atrás, na distância cheia, fora da casca (a parede entre ela e o corpo fica
		# translúcida e o telhado abre); sobe só o necessário: no olho, acima da parede do andar, metade do telhado, o telhado todo
		for rise in [floor_lift(eye, boxes), room * 0.5]:
			if rise <= room and not inside_any(eye + Vector3(0, rise, 0) + back * length, boxes):
				return {"arm": length, "lift": rise, "shoulder": 0.0, "cut": true}
	if room > 0.0: # #228: com paredes conhecidas nunca há vista aérea: o corpo está num cômodo apertado, a câmera fica nele, curta e na altura de gente
		var close := close_plan(eye, back, length, boxes)
		if not close.is_empty():
			return close
	if room > 0.0: # por cima do telhado e um pouco atrás (olhar inclinado, não a prumo), enquanto o ponto estiver livre de casca
		var arm := min_arm()
		for reach in [length * 0.5, Grid.units(1.5)]:
			if not inside_any(eye + Vector3(0, room, 0) + back * reach, boxes):
				arm = reach
				break
		return {"arm": arm, "lift": room, "shoulder": 0.0}
	var right := Basis(Vector3.UP, yaw) * Vector3.RIGHT
	boxes = under_eave(eye, boxes) # #222: encostado na parede, o olho fica sob o beiral: dali conta a parede, não o beiral
	var best := {"arm": -1.0, "lift": 0.0, "shoulder": 0.0}
	for option in third_options(scale):
		var origin: Vector3 = eye + Vector3(0, option[0], 0) + right * option[1]
		var free := free_arm(origin, back, length, boxes)
		if inside_any(origin + back * free, boxes):
			free = min_arm()
		if free >= length * COMFORT:
			return {"arm": free, "lift": option[0], "shoulder": option[1]}
		if free > float(best.arm) + length * 0.15: # só troca por um enquadramento deslocado se ele ganha caminho de verdade (nada de subir à toa)
			best = {"arm": free, "lift": option[0], "shoulder": option[1]}
	if float(best.arm) < length * COMFORT: # nada abriu: curta e um pouco acima, olhando o corpo (o que cobrir fica translúcido); só sobe a prumo se colada
		var shallow := float(best.arm) * tan(deg_to_rad(SHALLOW_DEG))
		var view := Grid.units(STREET_VIEW_M) * scale # #268: colado à parede ou ao portal, a câmera não fica sobre a cabeça: sobe até ficar a esta distância do corpo (o que cobrir fica translúcido)
		var rise := sqrt(maxf(0.0, view * view - float(best.arm) * float(best.arm)))
		best.lift = maxf(float(best.lift), maxf(shallow, rise))
	return best


const STREET_VIEW_M := 2.1 ## #268/#269: distância mínima do olho à câmera de rua colada em parede ou na soleira (a mola sobe, em vez de grudar na cabeça: a 1,3 m a cabeça cobria um quarto da tela)
const SHALLOW_DEG := 35.0 ## sem caminho livre, a subida extra mantém a inclinação até este ângulo (não olha a prumo para a cabeça)


## AD-197s2: corpo dentro de um prédio com paredes conhecidas (4ª coluna da entrada: caixas das células de parede): a câmera fica DENTRO do
## cômodo se couber `room_arm()` atrás do corpo (até a parede com folga, o teto do andar e a caixa do prédio); senão {} e a câmera sobe.
static func room_plan(eye: Vector3, back: Vector3, length: float, boxes: Array, need: float = -1.0) -> Dictionary:
	for entry in boxes:
		var raw: AABB = entry[1]
		if not raw.has_point(eye):
			continue
		var walls: Array = entry[3] if entry.size() > 3 else []
		if walls.is_empty():
			return {}
		for wall in walls:
			if (wall as AABB).has_point(eye):
				return {}
		var floor_h := Grid.floor_height()
		var ceiling := raw.position.y + (floorf((eye.y - raw.position.y) / floor_h) + 1.0) * floor_h - Grid.units(CEILING_M)
		var free := minf(length, exit_distance(eye, back, raw) - arm_margin())
		if back.y > 0.0001:
			free = minf(free, (ceiling - eye.y) / back.y)
		var far := eye + back * length
		for wall in walls:
			var hit = (wall as AABB).intersects_segment(eye, far)
			if hit != null:
				free = minf(free, eye.distance_to(hit) - arm_margin())
		if free >= (need if need > 0.0 else room_arm()):
			return {"arm": free, "lift": 0.0, "shoulder": 0.0}
		return {}
	return {}


## #228: último recurso dentro de um prédio com paredes: arma curta no cômodo (até a parede mais próxima atrás, com folga; nunca menos
## que meio braço mínimo), com subida de gente. O que cobrir o corpo fica translúcido. {} sem paredes conhecidas (aí vale o telhado).
static func close_plan(eye: Vector3, back: Vector3, length: float, boxes: Array) -> Dictionary:
	for entry in boxes:
		var raw: AABB = entry[1]
		if not raw.has_point(eye):
			continue
		var walls: Array = entry[3] if entry.size() > 3 else []
		if walls.is_empty():
			return {}
		var free := minf(length, exit_distance(eye, back, raw) - arm_margin())
		if back.y > 0.0001: # o forro também limita (a câmera sobe com o olhar para baixo)
			var floor_h := Grid.floor_height()
			var ceiling := raw.position.y + (floorf((eye.y - raw.position.y) / floor_h) + 1.0) * floor_h - Grid.units(CEILING_M)
			free = minf(free, (ceiling - eye.y) / back.y)
		var far := eye + back * length
		for wall in walls:
			if (wall as AABB).has_point(eye):
				continue # encostado ou na porta: a parede do próprio olho não encurta (ela fica translúcida)
			var hit = (wall as AABB).intersects_segment(eye, far)
			if hit != null:
				free = minf(free, eye.distance_to(hit) - arm_margin())
		return {"arm": maxf(free, min_arm() * 0.6), "lift": Grid.units(CLOSE_LIFT_M), "shoulder": 0.0, "room": true}
	return {}


## O ponto está dentro de algum painel de parede da entrada da casa em foco.
static func inside_any_wall(point: Vector3, entry: Array) -> bool:
	var walls: Array = entry[3] if entry.size() > 3 else []
	for wall in walls:
		if (wall as AABB).has_point(point):
			return true
	return false


## #227: a entrada da casa em foco ([-1, caixa, caixa, painéis, true]): o quinto elemento a distingue da casca de um prédio do mundo.
static func interior_entry(eye: Vector3, boxes: Array) -> Array:
	for entry in boxes:
		if entry.size() > 4 and bool(entry[4]) and (entry[1] as AABB).has_point(eye):
			return entry
	return []


const CLOSE_LIFT_M := 0.0 ## sobre o olho, (0: a câmera fica na altura da cabeça, nunca olha o topo dela)


## Quanto o raio sai de dentro da caixa (eixos x e z; o teto vem da conta do andar).
static func exit_distance(from: Vector3, dir: Vector3, box: AABB) -> float:
	var best := INF
	if absf(dir.x) > 0.0001:
		best = minf(best, ((box.end.x if dir.x > 0.0 else box.position.x) - from.x) / dir.x)
	if absf(dir.z) > 0.0001:
		best = minf(best, ((box.end.z if dir.z > 0.0 else box.position.z) - from.z) / dir.z)
	return best


## Quanto subir (sobre o olho) para a câmera ficar acima da casca do prédio em que o olho está; 0 se o olho não está em prédio.
static func roof_lift(eye: Vector3, boxes: Array) -> float:
	var need := 0.0
	for entry in boxes:
		if (entry[1] as AABB).has_point(eye):
			need = maxf(need, shell_of(entry).end.y + arm_margin() - eye.y)
	return need


## #222: quanto subir (sobre o olho) para passar do teto do andar em que o olho está, na caixa que o contém; 0 se fora.
static func floor_lift(eye: Vector3, boxes: Array) -> float:
	for entry in boxes:
		var raw: AABB = entry[1]
		if raw.has_point(eye):
			var floor_h := Grid.floor_height()
			var ceiling := raw.position.y + (floorf((eye.y - raw.position.y) / floor_h) + 1.0) * floor_h
			return maxf(0.0, ceiling + arm_margin() - eye.y)
	return 0.0


## #222: o olho fora da caixa mas dentro da casca (rente à parede, sob o beiral): a casca desse prédio vira a própria caixa. Antes o raio
## ignorava o prédio e o ponto final caía no beiral, e o braço ia ao mínimo (câmera colada no corpo).
static func under_eave(eye: Vector3, boxes: Array) -> Array:
	var out: Array = []
	for entry in boxes:
		if not (entry[1] as AABB).has_point(eye) and shell_of(entry).has_point(eye):
			out.append([entry[0], entry[1], entry[1]] + (entry.slice(3) if entry.size() > 3 else []))
		else:
			out.append(entry)
	return out


## A casca de uma entrada: a 3ª coluna se houver, senão a própria caixa.
static func shell_of(entry: Array) -> AABB:
	return entry[2] if entry.size() > 2 else entry[1]


## Ids dos prédios (caixa) que contêm o ponto: o corpo está dentro deles.
static func containing(point: Vector3, boxes: Array) -> Dictionary:
	var out := {}
	for entry in boxes:
		if (entry[1] as AABB).has_point(point):
			out[entry[0]] = true
	return out


static func inside_any(point: Vector3, boxes: Array) -> bool:
	for entry in boxes:
		if shell_of(entry).has_point(point):
			return true
	return false


## Comprimento livre do braço: até a primeira casca que o segmento olho → câmera cruza, menos uma folga; nunca menos que min_arm().
static func free_arm(eye: Vector3, back: Vector3, length: float, boxes: Array) -> float:
	var best := length
	var far := eye + back * length
	for entry in boxes:
		var box := shell_of(entry)
		if box.has_point(eye):
			continue
		var hit = box.intersects_segment(eye, far)
		if hit != null:
			best = minf(best, eye.distance_to(hit) - arm_margin())
	return clampf(best, min_arm(), length)


## AD-197s: o olho da 1ª pessoa fora de um prédio não chega a eye_clear() da parede: sai pelo lado mais próximo (dentro, não mexe).
static func push_out(eye: Vector3, boxes: Array) -> Vector3:
	var at := eye
	for entry in boxes:
		var box: AABB = entry[1]
		if box.has_point(at) or at.y > box.end.y or at.y < box.position.y:
			continue
		var wide := AABB(box.position - Vector3(eye_clear(), 0, eye_clear()), box.size + Vector3(eye_clear() * 2.0, 0, eye_clear() * 2.0))
		if not wide.has_point(at):
			continue
		var gaps := [at.x - box.position.x, box.end.x - at.x, at.z - box.position.z, box.end.z - at.z]
		var side := 0 # a face de que o olho está por fora: a de menor folga (negativa)
		for k in 4:
			if gaps[k] < gaps[side]:
				side = k
		match side:
			0: at.x = box.position.x - eye_clear()
			1: at.x = box.end.x + eye_clear()
			2: at.z = box.position.z - eye_clear()
			_: at.z = box.end.z + eye_clear()
	return at


## #598: o olho da 1ª pessoa dentro de um prédio com paredes conhecidas (a casa em foco: os painéis finos da 4ª coluna) não chega a
## eye_clear() de nenhum painel da altura dele: o plano perto (a ~9 cm do olho) nunca entra na parede, no batente nem na quina da porta.
## O corpo anda pelas regras do motor (a parede é a aresta da célula; o painel ocupa a borda de dentro dela): rente à parede, a cabeça
## e o olho à frente dela chegam a entrar no painel. Sai pelo ponto do painel mais perto; de dentro dele (ou do outro lado, vindo da
## cabeça `head`), pela face do eixo fino que dá para dentro da casa (a de fora tem um lado só) ou, na divisória, para o lado da cabeça.
## Nunca para o outro lado da parede. Duas passadas: o canto de dois painéis.
static func clear_of_walls(eye: Vector3, head: Vector3, boxes: Array) -> Vector3:
	var at := eye
	var clear := eye_clear()
	for entry in boxes:
		var walls: Array = entry[3] if entry.size() > 3 else []
		if walls.is_empty() or not ((entry[1] as AABB).has_point(at) or (entry[1] as AABB).has_point(head)):
			continue
		for _pass in 2:
			for wall: AABB in walls:
				if at.y < wall.position.y or at.y > wall.end.y:
					continue
				var near := Vector2(clampf(at.x, wall.position.x, wall.end.x), clampf(at.z, wall.position.z, wall.end.z))
				var off := Vector2(at.x, at.z) - near
				var gap := off.length()
				if gap >= clear:
					continue
				var crossed := wall.intersects_segment(Vector3(head.x, at.y, head.z), at) != null and not wall.has_point(Vector3(head.x, at.y, head.z))
				if gap > 0.00001 and not crossed:
					var out := near + off / gap * clear
					at.x = out.x
					at.z = out.y
					continue
				var thin := 0 if wall.size.x < wall.size.z else 2 # dentro (ou do outro lado): sai pela face do eixo fino que dá para o cômodo
				var low := wall.position[thin] - clear
				var high := wall.end[thin] + clear
				var room: AABB = entry[1]
				var low_in := low > room.position[thin] and low < room.end[thin] # a parede de fora só tem um lado dentro da casa
				var high_in := high > room.position[thin] and high < room.end[thin]
				if low_in != high_in:
					at[thin] = low if low_in else high
				else:
					at[thin] = high if head[thin] >= wall.get_center()[thin] else low
	return at


## #641: o prédio que deixou de tapar segue na conta por SEE_HOLD_S (mais que o CUT_HOLD_S das peças dele): o recorte não pisca na quina.
const SEE_HOLD_S := 0.8
var _see_left := {} ## id -> segundos que ainda fica


func _keep_through(seen: Dictionary, delta: float) -> void:
	for id in _see_through:
		if seen.has(id):
			_see_left.erase(id)
			continue
		var left: float = _see_left.get(id, SEE_HOLD_S) - delta
		if left > 0.0:
			_see_left[id] = left
			seen[id] = true
		else:
			_see_left.erase(id)


## Prédios cujas caixas cortam a linha da câmera ao corpo (ids, para a translucidez).
## #641: o que já cobria (`kept`) só deixa de cobrir a COVER_KEEP da casca: na beira do telhado o recorte não pisca.
const COVER_KEEP := 0.3
static func covering(from: Vector3, body: Vector3, boxes: Array, kept: Dictionary = {}) -> Dictionary:
	var out := {}
	for entry in boxes:
		if entry.size() > 4 and bool(entry[4]):
			continue # a casa em foco não tem casca a deixar translúcida
		var box: AABB = entry[1]
		var shell := shell_of(entry) # o beiral e a cumeeira também cobrem
		if kept.has(entry[0]):
			shell = shell.grow(COVER_KEEP)
		# o prédio em que o corpo está (ou em que a câmera ficou) também abre: de dentro, a parede e o telhado cobririam tudo
		if box.has_point(body) or shell.has_point(from) or shell.intersects_segment(from, body) != null:
			out[entry[0]] = true
	return out


func _unhandled_input(event: InputEvent) -> void:
	if event is InputEventJoypadMotion and event.axis in [JOY_AXIS_TRIGGER_LEFT, JOY_AXIS_TRIGGER_RIGHT] and PlayPrefs.pad_watches(PlayPrefs.PAD_CODE + PlayPrefs.PAD_AXIS + event.axis):
		return # o gatilho a que o jogador deu outra ação não aproxima
	if event is InputEventJoypadMotion: # #1376, #1308: só a vista de cima os lê: os gatilhos aproximam, o esquerdo move, o direito gira
		match event.axis:
			JOY_AXIS_TRIGGER_RIGHT: _pad_in = event.axis_value
			JOY_AXIS_TRIGGER_LEFT: _pad_out = event.axis_value
			JOY_AXIS_LEFT_X: _pad_move.x = event.axis_value
			JOY_AXIS_LEFT_Y: _pad_move.y = event.axis_value
			JOY_AXIS_RIGHT_X: _pad_turn = event.axis_value
		return
	if mode != ISO:
		_player_input(event)
		return
	if event is InputEventMouseMotion and event.button_mask & MOUSE_BUTTON_MASK_MIDDLE:
		orbit(-event.relative.x * 0.008)
	elif event is InputEventMouseMotion and event.button_mask & MOUSE_BUTTON_MASK_RIGHT:
		pan(event.relative)
	elif event is InputEventMagnifyGesture:
		wheel(-log(event.factor) / log(ZoomFeel.STEP), event.position)
	elif event is InputEventPanGesture:
		wheel(event.delta.y * 0.5, event.position)
	elif not event.is_pressed():
		return
	elif _zoom_way(event) != 0:
		var way := _zoom_way(event)
		if event is InputEventMouseButton and floor_wheel.is_valid() and _wants_floor(event) and floor_wheel.call(-way):
			return
		if event is InputEventMouseButton:
			wheel(ZoomFeel.clicks_of(event) if event.button_index in [MOUSE_BUTTON_WHEEL_UP, MOUSE_BUTTON_WHEEL_DOWN] else float(way), event.position)
		else:
			wheel(float(way))
	elif PlayPrefs.is_key(event, "watch_rotate"):
		orbit(deg_to_rad(15))
	elif PlayPrefs.is_key(event, "watch_rotate_back") and not _walked():
		orbit(deg_to_rad(-15))
	elif event is InputEventKey:
		if walking.is_valid() and walking.call() and PlayPrefs.step_keys().has(event.keycode):
			return # encarnado, as teclas de direção andam com o personagem (player_hud), não movem a câmera
		if PlayPrefs.step_keys().has(event.keycode):
			pan(Vector2(PlayPrefs.step_keys()[event.keycode]) * 30.0)


func _walked() -> bool:
	return walking.is_valid() and walking.call()


var floor_wheel: Callable = Callable() ## #1308: (degrau) -> bool: com a tecla dos andares segurada, a roda troca o andar do prédio aberto
var _pad_move := Vector2.ZERO
var _pad_turn := 0.0
const PAD_DEAD := 0.25
const PAD_PAN := 900.0 ## px de arrasto por segundo no fim do curso
const PAD_ORBIT := 1.8 ## radianos por segundo


## O Shift vem no próprio evento da roda; outra tecla que o jogador tenha posto é lida como está.
static func _wants_floor(event: InputEventMouseButton) -> bool:
	return event.shift_pressed if PlayPrefs.code("watch_floor") == KEY_SHIFT else PlayPrefs.held("watch_floor")


## -1 aproxima, 1 afasta, 0 não é do zoom.
static func _zoom_way(event: InputEvent) -> int:
	return -1 if PlayPrefs.is_key(event, "zoom_in") else (1 if PlayPrefs.is_key(event, "zoom_out") else 0)


func _step_sticks(delta: float) -> void:
	if mode != ISO:
		return
	if _pad_move.length() > PAD_DEAD:
		pan(-_pad_move.limit_length(1.0) * PAD_PAN * delta)
	if absf(_pad_turn) > PAD_DEAD:
		orbit(-_pad_turn * PAD_ORBIT * delta)


## #222: aproxima (<1) ou afasta (>1) a câmera da 3ª pessoa, entre os limites.
func zoom_third(factor: float) -> void:
	third_scale = clampf(third_scale * factor, THIRD_SCALE_MIN, THIRD_SCALE_MAX)




## Conduzindo um corpo: o mouse olha com o cursor preso (solto, ele é do ponteiro, e o botão direito é só da guarda: #1308).
func _player_input(event: InputEvent) -> void:
	if event is InputEventMouseMotion:
		if cursor_captured:
			free_frame() # #1504
			look(event.relative)
		return
	if window_open.is_valid() and window_open.call():
		return # as teclas são da janela, e o cursor segue solto
	if keys.handle(event, "camera", self, toggle_person, func(): if mode == THIRD: swap_shoulder()):
		return
	if not event.is_pressed():
		return
	var way := _zoom_way(event)
	if way != 0:
		if mode == THIRD: # com o Shift na supervelocidade a roda já foi gasta no esforço (`wheel_turn.gd`)
			zoom_third(pow(0.85 if way < 0 else 1.18, PlayPrefs.zoom_scale))
	elif PlayPrefs.down(event, "shoulder") and mode == THIRD:
		swap_shoulder()
	elif PlayPrefs.down(event, "cursor"):
		set_cursor_captured(not cursor_captured)


var window_open: Callable = Callable() ## há janela aberta sobre a cena
var keys := HoldKey.new()