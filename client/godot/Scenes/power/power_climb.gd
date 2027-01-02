extends RefCounted
## #953: quem escala, desenhado sobre o prédio que está na tela (`climb_skin.gd`). O motor diz em que ponto da parede a pessoa está agarrada, a que
## altura e quando pisa no telhado (`power.air`: `climb` e `roof`); aqui o corpo encosta na parede, contorna o beiral por fora e anda nas águas do
## telhado, sem salto entre um e outro. Só existe enquanto alguém escala (`PowerBody.climb`); NPC e jogador passam por aqui do mesmo jeito.
## O caminho na parede é um só, do chão à ponta do beiral: sobe rente, sai por baixo do beiral, passa por fora dele. A altura do motor (0 ao alto da
## parede dele) diz em que ponto do caminho o corpo está; a beira é o fim do caminho e dali ele segue pelo telhado até onde o motor o tem.
## Quem está no ar é o `aloft` do ator que diz (#611): aqui só se sabe em que superfície ele se apoia.

const Grid := preload("res://Scenes/grid.gd")
const Pose := preload("res://Scenes/body_pose.gd")
const Hull := preload("res://Scenes/power/climb_skin.gd")

const KINDS: Array[String] = ["climb", "roof"]
const WALL := "wall"
const ROOF := "roof"
const BACK := "back" ## do telhado à beira, de costas para a rua

## Medidas do boneco (u de 1,15 de altura).
const CLEAR := 0.235 ## do eixo do corpo à parede: o peito e o joelho cabem
const NEAR_EAVE := 0.35
const HOLD := 0.32 ## por fora do beiral, o quanto acima do vão a mão alcança a beira
const GRASP := 1.05 ## a mão alcança até aqui, dos pés para cima, por fora do beiral
const ARM := 0.24 ## até aqui o braço chega à parede sem o tronco se inclinar
const TALL := 1.22 ## dos pés ao alto do cabelo
const FACE := 0.02 ## u: a moldura e a veneziana saem isto da parede; a mão pousa por cima
const CROUCH := 0.91 ## quanto do comprimento da perna em pé o quadril guarda agarrado (`_tall`); o pé de apoio, REST dele
const REST := 0.38
const HAND := Vector3(0.235, 0.92, 0.024) ## x, y e a meia grossura da mão
const FOOT := Vector2(0.165, 0.062) ## x e a meia grossura do pé
const STRIDE := 0.24 ## o quanto cada mão e pé avança por ciclo
const DUTY := 0.62
const OFF := 0.05 ## a mão que troca de lugar sai isto da parede
const HANG := 0.27 ## parede mais longe que isto: a perna pende
const ON_TOP := 0.09 ## u: a mão na beira apoia isto para dentro dela

const SPRING_S := 0.15 ## a altura do motor chega em passos: a mola a alisa
const TOP_SPEED := 4.0 ## u/s ao longo do caminho, quando o motor já está adiante (ele passa a beira de uma vez)
const BACK_SPEED := 2.4
const EASE := 9.0 ## 1/s: a diferença entre o ponto desenhado e o do motor some assim
const EASE_MIN := 0.6 ## u/s
const EASE_MAX := 2.4
const HAND_OUT := 0.1 ## do meio da mão ao que ela não pode tocar
const HEAD_R := 0.14 ## do meio da cabeça à testa
const HEAD_UP := 0.5 ## do quadril ao meio da cabeça
const ASIDE := 0.2 ## de lado para a parede o braço precisa disto a mais
const POST_ASIDE := 0.05 ## #214: e com um poste ali, mais isto: o cotovelo dobrado passa por fora dele
const STEEP := 0.5 ## daqui para cima o passo no telhado encurta
const UPHILL := 0.45 ## o quanto o pé sobe para a água à frente dele
const SHUFFLE := 0.12 ## u: o corpo ainda vai ao lugar do motor: passos curtos, agachado
const TURN := 10.0 ## rad/s
const FACING := 0.7 ## rad: já de frente para a parede o bastante para descer por ela
const FALL := 4.0 ## u/s: o degrau entre a ponta do beiral e a água some nesta pressa
const BESIDE := 0.23 ## u: mais perto que isto da platibanda o corpo já está por cima dela
const RAMP := 1.3 ## inclinação com que se vence o degrau da platibanda
const ROUND := 0.07 ## u: o canto do caminho é arredondado neste tanto

var skin: Dictionary = {}
var id := -1
var mode := "" ## WALL | ROOF | BACK | "" (soltou: só falta o desenho voltar ao lugar do motor)
var at := Vector3.INF ## os pés desenhados, no plano do lote (é nele que a casca do prédio é medida); no mundo, `drawn`
var lot := 0.0 ## #308: a altura do patamar do lote dele
var yaw := 0.0

const REACH := 1.5 ## do boneco: até onde vai a mão ou o pé, dos pés do corpo
const ROAM := 0.3 ## u: até aqui o corpo anda sem refazer as caixas ao alcance (`_near_at`)
var _size := 1.0
var _mids := PackedVector3Array() ## as caixas da casa ao alcance dele (`Hull.near`)
var _halves := PackedVector3Array()
var _tops := PackedFloat32Array()
var _ups: Array = []
var _near_at := Vector3.INF
var _told: Array = [] ## onde a parede e o beiral foram medidos: [ponto, o que o motor segura, tamanho]
var _hip_y := Pose.HIP_Y ## #592: o quadril em pé de quem escala: a perna do adulto ou a curta da criança
var _foot := Vector2.ZERO ## o ponto da parede em que está
var _out := Vector2.ZERO ## para fora dela
var _lip := {"reach": 0.0, "top": 0.0, "under": 0.0}
var _grip := 0.0 ## a altura em que a mão mais alta segura a beira (na empena uma fica acima da outra)
var _s := 0.0 ## quanto do caminho já andou
var _v := 0.0
var _off := Vector3.ZERO ## do ponto calculado ao desenhado, sumindo
var _basis := Basis()
var _aside := 0.0
var _way := Vector2(0, 1) ## para onde vai na parede (lado, alto)
var _phase := 0.0
var _pace := 0.0
var _round: Dictionary = {} ## a chaminé que está contornando: {box, angle}


## O prédio que a pessoa escala agora; -1 = nenhum.
static func building_of(actor) -> int:
	var power = actor.get("power") if actor != null and is_instance_valid(actor) else null
	return power.climb.id if power != null and power.climb != null and power.climb.mode != "" else -1


## Um quadro. `air` = o do motor; `node` = o prédio desenhado. Devolve se é daqui que sai o lugar do corpo.
func step(actor, air: Dictionary, node, dt: float) -> bool:
	_size = maxf(actor.scale.y, 0.01)
	_hip_y = actor.hip_y
	_basis = actor.basis.orthonormalized()
	var here: Vector3 = actor.position - Vector3(0, lot, 0)
	var kind: String = air.get("kind", "")
	var found := Hull.of(node) if kind in KINDS and node != null else {}
	if found.is_empty():
		_let_go(here, dt)
		return false
	if found.level != lot: # o mesmo lugar do mundo, contado do lote novo
		here.y += lot - found.level
		at.y += lot - found.level
		lot = found.level
	if air.anchor != id: # outro prédio: entra de novo, do ponto em que está
		mode = ""
	id = air.anchor
	if not is_same(skin, found):
		_near_at = Vector3.INF
		_told = []
	skin = found
	var was := at
	if kind == "climb":
		_wall(actor, here, air, dt)
	else:
		_roof(actor, here, dt)
	_stride(was, dt)
	return true


## Os pés desenhados, no mundo.
func drawn() -> Vector3:
	return at + Vector3(0, lot, 0)


## De onde o corpo sai para a parede ou o telhado (mundo).
func start_at(world: Vector3) -> void:
	at = world - Vector3(0, lot, 0)


## O rumo com que o corpo é desenhado neste quadro: é nele que os membros são medidos.
func turned(basis: Basis) -> void:
	_basis = basis.orthonormalized()


## Já não escala: o desenho volta ao lugar do motor aos poucos.
func _let_go(here: Vector3, dt: float) -> void:
	if mode != "":
		_off = (at - here) * Vector3(1, 0, 1)
	mode = ""
	_off = _eased(_off * Vector3(1, 0, 1), dt)


func done() -> bool:
	return mode == "" and _off == Vector3.ZERO


## O quanto o desenho está fora do lugar do motor, no chão.
func carry(here: Vector3) -> Vector3:
	return _off if mode == "" else (at - here) * Vector3(1, 0, 1)


static func _eased(off: Vector3, dt: float) -> Vector3:
	return off.move_toward(Vector3.ZERO, clampf(off.length() * (1.0 - exp(-EASE * dt)), EASE_MIN * dt, EASE_MAX * dt))


## ---- parede ---------------------------------------------------------------------------------------------------------------

func _wall(actor, here: Vector3, air: Dictionary, dt: float) -> void:
	var before := _out
	_measure(Vector2(here.x, here.z), Vector2(air.hold.x, air.hold.z) * Grid.CELL if air.get("hold") != null else null)
	var faces := atan2(-_out.x, -_out.y)
	if treading():
		_back_off(faces, dt)
		return
	_aside = (ASIDE + (POST_ASIDE if _before_head() > 0.0 else 0.0)) * _size * smoothstep(0.25, 1.1, absf(angle_difference(actor.rotation.y if mode != WALL else yaw, faces)))
	var want := _perch(clampf(Grid.units(air.height) / maxf(skin.top, 0.01), 0.0, 1.0) * _long())
	if mode != WALL:
		yaw = actor.rotation.y
		_s = want
		_v = 0.0
		_off = at - _spot(_s) if at != Vector3.INF else Vector3.ZERO
	elif before.dot(_out) < 0.9: # virou a quina: do ponto em que estava
		_off = at - _spot(_s)
	var was := at if mode != WALL or before.dot(_out) >= 0.9 else Vector3.INF
	mode = WALL
	_damp(want, dt)
	_off = _eased(_off, dt)
	yaw = rotate_toward(yaw, faces, TURN * dt)
	var spot := _spot(_s)
	at = spot + _off
	if was != Vector3.INF and _before_head() > 0.0: # #214: ao virar para a parede a folga do braço (`_aside`) some antes do resto, e o corpo passava do lugar dele para dentro do poste
		var out := Vector3(_out.x, 0, _out.y)
		var short := minf((was - at).dot(out), (spot - at).dot(out))
		if short > 0.0:
			_off += out * short
			at = spot + _off
	at.y = maxf(at.y, here.y) # a encosta pode subir até a parede: os pés não entram nela


## Mola criticamente amortecida até `want`, sem passar de TOP_SPEED.
func _damp(want: float, dt: float) -> void:
	if dt <= 0.0:
		return
	var omega := 2.0 / SPRING_S
	var gap := clampf(_s - want, -TOP_SPEED * SPRING_S, TOP_SPEED * SPRING_S)
	var goal_s := _s - gap
	var pull := (_v + omega * gap) * dt
	var fade := exp(-omega * dt)
	_v = (_v - omega * pull) * fade
	_s = clampf(goal_s + (gap + pull) * fade, 0.0, _long())


## A parede ali e o beiral por cima dela, na largura do corpo.
func _measure(point: Vector2, hold: Variant) -> void:
	if not _told.is_empty() and point.distance_squared_to(_told[0]) < 1e-8 and hold == _told[1] and _size == _told[2]: # só sobe ou desce: a parede é a mesma
		return
	_told = [point, hold, _size]
	var found := Hull.wall(skin, point, hold)
	if found.is_empty():
		return
	_foot = found.at
	_out = found.out
	var side := Vector2(-_out.y, _out.x) * 0.16 * _size
	_lip = Hull.lip(skin, _foot, _out)
	for k in [-1.0, 1.0]:
		var other := Hull.lip(skin, _foot + side * k, _out)
		if other.reach > 0.0:
			_lip = {"reach": maxf(_lip.reach, other.reach), "top": maxf(_lip.top, other.top), "under": minf(_lip.under, other.under)}
	_grip = 0.0
	for k in [-1.0, 1.0]:
		var held := Hull.lip(skin, _foot + Vector2(-_out.y, _out.x) * HAND.x * _size * k, _out)
		if held.reach > FACE:
			_grip = maxf(_grip, _hold_y(held))


func _legs() -> Vector3: # rente à parede, por baixo do beiral, por fora dele
	var under: float = clampf(_lip.under - TALL * _size, 0.0, _lip.top) if _lip.reach > FACE else _lip.top
	return Vector3(under, _lip.reach, _lip.top - under)


## O quanto a cabeça de quem está no chão passa da parte de baixo do beiral (u).
func _low() -> float:
	return maxf(TALL * _size - _lip.under, 0.0) if _lip.reach > FACE else 0.0


func _long() -> float:
	var legs := _legs()
	return maxf(legs.x + legs.y + legs.z, 0.01)


## Ninguém para no vão embaixo do beiral, onde a mão não alcança nem a parede nem a beira: ou ainda está na parede, ou já segura a beira por fora.
func _perch(want: float) -> float:
	var legs := _legs()
	var outside := minf(legs.y + maxf(legs.x + HOLD * _size, _grip - GRASP * _size), _long())
	if legs.y <= FACE or want <= legs.x or want >= outside:
		return want
	return legs.x if want < legs.x + minf(legs.x, legs.y * 0.5) else outside


## A altura em que a mão segura aquela beira.
func _hold_y(lip: Dictionary) -> float:
	return maxf((lip.under + lip.top) * 0.5, lip.top - 0.07 * _size)


## [distância à parede, altura] a `s` do começo do caminho.
func _raw(s: float) -> Vector2:
	var legs := _legs()
	var near := CLEAR * _size
	if s <= legs.x:
		return Vector2(near, s)
	if s <= legs.x + legs.y:
		return Vector2(near + s - legs.x, legs.x)
	return Vector2(near + legs.y, s - legs.y)


func _spot(s: float) -> Vector3:
	var e := maxf(minf(ROUND, minf(s, _long() - s)), 0.0)
	var p := (_raw(s - e) + _raw(s + e)) * 0.5
	if _low() > 0.0: # beiral baixo: já do chão a cabeça fica por fora ou por baixo dele
		p.x = maxf(p.x, minf(NEAR_EAVE * _size, _lip.reach + 0.2 * _size))
	p.x = maxf(p.x, _past(p.y)) + _aside
	return Vector3(_foot.x + _out.x * p.x, p.y, _foot.y + _out.y * p.x)


## O que está encostado na fachada (toldo, placa, barril): o corpo passa por fora.
func _past(y: float) -> float:
	const NEAR := 0.35
	var out := 0.0
	var side := Vector2(-_out.y, _out.x)
	for box: AABB in skin.fronts:
		var half := Vector2(box.size.x, box.size.z) * 0.5
		var to := Vector2(box.get_center().x, box.get_center().z) - _foot
		var far := _far(box)
		var beside := absf(to.dot(side)) - absf(side.x) * half.x - absf(side.y) * half.y - 0.3 * _size
		var apart := maxf(maxf(box.position.y - y - TALL * _size, y - box.end.y), 0.0)
		var k := (1.0 - smoothstep(0.0, NEAR, beside)) * (1.0 - smoothstep(0.0, NEAR, apart))
		if far > 0.0 and k > 0.0:
			out = maxf(out, lerpf(CLEAR * _size, far + 0.17 * _size, k))
	return out


## Quanto a peça da fachada sai da parede.
func _far(box: AABB) -> float:
	return (Vector2(box.get_center().x, box.get_center().z) - _foot).dot(_out) + (absf(_out.x) * box.size.x + absf(_out.y) * box.size.z) * 0.5


## O que há na fachada entre a cabeça e a parede (u, da parede à ponta da peça; 0 = nada).
func _before_head() -> float:
	var out := 0.0
	for part in [0.65, 0.8, 0.95, 1.1]:
		out = maxf(out, _front(_foot, at.y + part * _size))
	return out


const ROUND_TIP := 0.09 ## #1067: a mão e o pé têm tamanho: apoiados rente à beira da peça, a ponta entrava nela
## O que há ali para a mão pousar por fora da parede: a peça da fachada naquele ponto (0 = a própria parede).
func _front(p: Vector2, y: float) -> float:
	var out := 0.0
	var side := Vector2(-_out.y, _out.x)
	for box: AABB in skin.fronts:
		var half := (absf(side.x) * box.size.x + absf(side.y) * box.size.z) * 0.5
		if absf((Vector2(box.get_center().x, box.get_center().z) - p).dot(side)) < half + ROUND_TIP and y > box.position.y - ROUND_TIP and y < box.end.y + ROUND_TIP:
			out = maxf(out, _far(box))
	return out


## Do telhado para a parede: vira de costas para a rua ainda em cima e recua até a ponta do beiral.
func _back_off(faces: float, dt: float) -> void:
	mode = BACK
	_aside = 0.0
	_s = _long()
	_v = 0.0
	var edge := _spot(_s)
	yaw = rotate_toward(yaw, faces, TURN * dt)
	var gap := (edge - at) * Vector3(1, 0, 1)
	if absf(angle_difference(yaw, faces)) < FACING or is_nan(Hull.surface(skin, at.x, at.z)):
		var go := gap.limit_length(BACK_SPEED * dt)
		at += go
		gap -= go
	at.y = _ease_y(at, _tread(at, edge.y), dt)
	if gap.length() < 0.01:
		mode = WALL
		_off = Vector3.ZERO
		at = edge


## ---- telhado --------------------------------------------------------------------------------------------------------------

func _roof(actor, here: Vector3, dt: float) -> void:
	if mode == WALL and _s < _long() - 0.02: # o motor já pisou: o corpo ainda passa a beira
		_damp(_long() + 0.3, dt)
		_off = _eased(_off, dt)
		yaw = rotate_toward(yaw, atan2(-_out.x, -_out.y), TURN * dt)
		at = _spot(_s) + _off
		return
	var spot := _around(here, dt)
	if mode != ROOF:
		_off = at - spot if at != Vector3.INF else Vector3.ZERO
		_off.y = maxf(at.y - _tread(at, at.y), 0.0) if at != Vector3.INF else 0.0
	mode = ROOF
	yaw = actor.rotation.y
	_off = _eased(_off, dt)
	spot += _off * Vector3(1, 0, 1)
	spot.y = _ease_y(spot, _tread(spot, _lip.top if _lip.top > 0.0 else skin.base) + _off.y, dt)
	at = spot


## A ponta do beiral é medida na largura do corpo, a água só sob ele: entre uma e outra a altura passa sem degrau, sempre por cima da água.
func _ease_y(p: Vector3, want: float, dt: float) -> float:
	if at == Vector3.INF:
		return want
	var y := Hull.surface(skin, p.x, p.z)
	var now := move_toward(at.y, want, FALL * dt)
	return now if is_nan(y) else maxf(now, y)


func _tread(p: Vector3, otherwise: float) -> float:
	var y := Hull.surface(skin, p.x, p.z)
	if is_nan(y):
		return otherwise
	if skin.stepped: # a platibanda é um degrau: o corpo sobe e desce dela em rampa, e os pés acham cada um o seu
		for dir in Hull.DIRS:
			for k in [0.1, BESIDE, 0.29, 0.35]:
				var beside := Hull.surface(skin, p.x + dir.x * k, p.z + dir.y * k)
				if not is_nan(beside):
					y = maxf(y, beside - maxf(k - BESIDE, 0.0) * RAMP)
	return y


## O motor anda reto por dentro da chaminé: o desenho dá a volta nela.
func _around(here: Vector3, dt: float) -> Vector3:
	for box: AABB in skin.stacks:
		var middle := Vector2(box.get_center().x, box.get_center().z)
		var from := Vector2(here.x, here.z) - middle
		var tight := Vector2(box.size.x, box.size.z).length() * 0.5 + 0.2 * _size
		var wide := tight * 2.0
		var r := from.length()
		if r >= wide:
			continue
		var angle := from.angle() if r > 0.01 else float(_round.get("angle", 0.0))
		if _round.get("box") == box:
			angle = rotate_toward(_round.angle, angle, TURN * dt)
		_round = {"box": box, "angle": angle}
		var p := middle + Vector2.from_angle(angle) * lerpf(tight, wide, r / wide)
		return Vector3(p.x, here.y, p.y)
	if not _round.is_empty(): # saiu de perto antes de dar a volta toda: o que falta some aos poucos
		_round = {}
		if mode == ROOF:
			_off = (at - here) * Vector3(1, 0, 1)
	return here


## Apoiado no telhado (e não na parede)?
func treading() -> bool:
	return mode == ROOF or mode == BACK


## O quanto o telhado sobe (u do boneco) sob um ponto do boneco, a partir de onde ele pisa. `beyond` = passando a beira, o ponto ainda fora dela já
## conta a altura da beira à frente: na empena o pé do lado alto passa por cima dela, não através.
func rise(local: Vector3, beyond := false) -> float:
	if not treading():
		return 0.0
	var p := at + _basis * Vector3(local.x, 0, local.z) * _size
	var y := Hull.surface(skin, p.x, p.z)
	if beyond and is_nan(y) and shuffling():
		for k: float in [0.03, 0.07, 0.12, 0.18, 0.25, 0.35, 0.5]:
			y = Hull.surface(skin, p.x - _out.x * k, p.z - _out.y * k)
			if not is_nan(y):
				break
	return 0.0 if is_nan(y) else clampf((y - at.y + (_off.y if mode == ROOF else 0.0)) / _size, -Pose.MAX_STEP, UPHILL)


## O ponto está fora de todas as caixas da casa, ou acima das águas delas? Quase todos estão, e aí não há o que medir. Na dúvida, não.
func _outside(q: Vector3, r: float) -> bool:
	if not _near_at.distance_squared_to(at) < ROAM * ROAM:
		_near_at = at
		var near := Hull.near(skin, at, REACH * _size + ROAM)
		_mids = near.mids
		_halves = near.halves
		_tops = near.tops
		_ups = near.ups
	for k in _mids.size():
		var half := _halves[k]
		var gap := (q - _mids[k]).abs() - half
		if gap.x >= r or gap.z >= r or gap.y >= r * _tops[k]:
			continue
		var over := false
		if not (_ups[k] as Array).is_empty():
			var on := q.clamp(Vector3(_mids[k].x - half.x, -INF, _mids[k].z - half.z), Vector3(_mids[k].x + half.x, INF, _mids[k].z + half.z))
			for plane: Plane in _ups[k]:
				if plane.distance_to(on) >= r:
					over = true
					break
		if not over:
			return false
	return true


## Quanto os pontos do boneco ([ponto, grossura], contados de `from` e virados por `turn`) têm de andar para nenhum ficar dentro da casa (u do boneco): o
## maior deslocamento; `back` = deles ao lugar em que estavam.
func push(points: Array, from: Vector3, turn: Basis, back: Vector3) -> Vector3:
	var to_house := _basis.scaled(Vector3.ONE * _size)
	var origin := at + to_house * from
	var turned_ := to_house * turn
	var worst := Vector3.ZERO
	for point: Array in points:
		var q: Vector3 = origin + turned_ * (point[0] as Vector3)
		var r: float = point[1] * _size
		if _outside(q, r):
			continue
		var out := Hull.push(skin, q, r, to_house * back)
		if out.length_squared() > worst.length_squared():
			worst = out
	return worst if worst == Vector3.ZERO else _basis.inverse() * worst / _size


## Algum destes pontos do boneco já não está fora da casa?
func touches(points: Array) -> bool:
	for point: Array in points:
		if not _outside(at + _basis * (point[0] as Vector3) * _size, point[1] * _size):
			return true
	return false


## Vai do ponto desenhado ao do motor sem ele andar: de costas para a beira ou acabando de passá-la?
func shuffling() -> bool:
	return mode == BACK or mode == ROOF and Vector2(_off.x, _off.z).length() > SHUFFLE


## O quanto o telhado sobe ou desce por unidade no rumo do corpo.
func _steep() -> float:
	return absf(Hull.slope(skin, at.x, at.z).dot(Vector2(_basis.z.x, _basis.z.z))) if treading() and not skin.stepped else 0.0


## Na água íngreme a passada é esta parte da do chão.
func short_step() -> float:
	return minf(1.0, STEEP / maxf(_steep(), 0.01))


## O quanto o quadril desce, no máximo, para o pé achar o telhado (u do boneco).
func most_drop() -> float:
	return lerpf(0.235, 0.147, minf(_steep() / STEEP, 1.0)) * (_hip_y - Pose.ANKLE_H) if treading() else INF


## A sola acompanha a água do telhado; na ponta do beiral, a da água à frente: reta, o bico do pé entraria nela.
func tilt() -> Basis:
	var s := Hull.slope(skin, at.x, at.z)
	if s == Vector2.ZERO and shuffling() and not skin.stepped: # o degrau da platibanda não é inclinação
		for k: float in [0.08, 0.16, 0.3]:
			s = Hull.slope(skin, at.x - _out.x * k, at.z - _out.y * k)
			if s != Vector2.ZERO:
				break
	return Basis(Quaternion(Vector3.UP, (_basis.inverse() * Vector3(-s.x, 1.0, -s.y)).normalized()))


## ---- pose na parede -------------------------------------------------------------------------------------------------------

## As mãos e os pés trocam de lugar com o que o corpo andou de verdade: parado, tudo fica onde está.
func _stride(was: Vector3, dt: float) -> void:
	if mode == "" or was == Vector3.INF or dt <= 0.0:
		_pace = 0.0
		return
	var moved := at - was
	if mode != WALL:
		_phase = fposmod(_phase + moved.dot(_basis.z) / _size * DUTY / STRIDE, 1.0)
		_pace = 1.0
		return
	var step_ := Vector2(moved.dot(_basis.x), moved.y)
	var length := step_.length()
	if length < 2.0: # um salto de cena não é passo
		_phase = fposmod(_phase + length / _size * DUTY / STRIDE, 1.0)
	_pace = lerpf(_pace, clampf(length / dt / 0.4, 0.0, 1.0), 1.0 - exp(-10.0 * dt))
	if length / dt > 0.05:
		_way = _way.lerp(step_ / length, 1.0 - exp(-9.0 * dt))


## A altura a que chega esta parte da perna em pé (0 = o tornozelo no chão, 1 = o quadril), em u do boneco.
func _tall(part: float) -> float:
	return Pose.ANKLE_H + (_hip_y - Pose.ANKLE_H) * part


## Agachado, em passos curtos, para trás ou para a frente conforme o corpo anda (o chão de cada pé entra depois: `rise`).
func shuffle() -> Dictionary:
	var out := {"hip": Vector3(0, _tall(CROUCH + (0.06 if skin.stepped else -0.09)), 0), "body": Vector3(0.38, 0, 0), "head": Vector3(-0.25, 0, 0), "hands": [Vector3(-0.27, 0.42, 0.24), Vector3(0.27, 0.42, 0.24)],
		"feet": [], "toes": [0.0, 0.0], "knees": [Vector3(-0.3, 0, 1), Vector3(0.3, 0, 1)]}
	for i in 2:
		var path := Pose.foot_path(fposmod(_phase + 0.5 * i, 1.0), STRIDE, OFF, DUTY)
		out.feet.append(Vector3(-0.11 if i == 0 else 0.11, Pose.ANKLE_H + path.y, path.x))
	return out


func _depth() -> float: # do eixo do corpo à parede (u)
	return (Vector2(at.x, at.z) - _foot).dot(_out)


## A pose de agora em alvos (o formato de `power_poses.gd`), já com as solas.
func goal(t: float) -> Dictionary:
	var over := smoothstep(_lip.top - 0.45 * _size, _lip.top - 0.05 * _size, at.y) # debruçado na beira
	var sway := 0.05 * sin(_phase * TAU) * _pace
	var out := {"hip": Vector3(sway * 0.3, _tall(CROUCH) + 0.004 * sin(t * 1.9) * (1.0 - _pace), 0.0), "body": Vector3(0.05 + 0.42 * over, 0.0, sway),
		"head": Vector3(-0.30 * clampf(_way.y, -0.5, 1.0) * (1.0 - over), -0.35 * _way.x * _pace, 0.0), "hands": [], "feet": [], "soles": [],
		"toes": [0.0, 0.0], "knees": [Vector3(-1, 0.35, -0.15), Vector3(1, 0.35, -0.15)]}
	if at.y + TALL * _size > _lip.under and _lip.reach > FACE: # por baixo do beiral, a caminho de fora: encolhe o que a cabeça passaria dele
		var under := 1.0 - smoothstep(_lip.reach + 0.08 * _size, _lip.reach + 0.18 * _size, _depth())
		out.hip.y -= minf((at.y + TALL * _size - _lip.under) / _size, 0.16) * under
	var far := 0.0
	for i in 2:
		var side := -1.0 if i == 0 else 1.0
		var hand := _reach(i, 0.0, side, HAND)
		far = maxf(far, hand.z)
		out.hands.append(hand if hand.y > 0.3 else Vector3(side * 0.30, 0.56, 0.12)) # a beira já ficou para baixo: solta e equilibra
		var foot := _reach(i, 0.5, side, Vector3(FOOT.x, _tall(REST), FOOT.y))
		out.feet.append(foot)
		var flat: bool = at.y + foot.y * _size > _lip.top
		out.soles.append((Basis() if flat else Basis(Vector3.BACK, -side * 0.45) * Basis(Vector3.RIGHT, -1.35)).get_rotation_quaternion())
	var post := _before_head()
	if post > 0.0 and _aside > 0.0: # #214: enquanto vira, o braço varre a frente do corpo: fica por fora do poste até estar de frente
		var turning := minf(_aside / (ASIDE * _size) * 5.0, 1.0)
		for hand in 2:
			out.hands[hand].z = minf(out.hands[hand].z, lerpf(out.hands[hand].z, (_depth() - post) / _size - HAND_OUT, turning))
	if far > ARM and (_s <= _legs().x + 0.02 and _low() == 0.0 or at.y + 0.75 * _size > _lip.top): # a parede ficou longe (o corpo passa por fora de um toldo): o tronco se debruça até a mão chegar
		var back := Pose.SHOULDER_Y - _hip_y
		var lean := asin(clampf((far - ARM) / back, 0.0, 0.7))
		if post > 0.0: # #214: com o globo do lampião na frente da cabeça, debruçar a poria dentro dele (conta o lugar de repouso: a pose demora mais que o corpo a chegar)
			lean = minf(lean, asin(clampf(((minf(_depth(), _past(at.y)) - post) / _size - HEAD_R) / HEAD_UP, 0.0, 0.7)))
		out.body.x = maxf(out.body.x, lean)
		for i in 2:
			out.hands[i].y -= back * (1.0 - cos(lean))
	return out


## O apoio daquela mão (ou pé): sobe com o passo, solta da parede, e pousa no que houver naquela altura.
func _reach(i: int, late: float, side: float, rest: Vector3) -> Vector3:
	var path := Pose.foot_path(fposmod(_phase + 0.5 * i + late, 1.0), STRIDE, OFF * _pace, DUTY)
	var p := Vector3(side * rest.x + _way.x * path.x, rest.y + _way.y * path.x, 0.0)
	var y := at.y + p.y * _size
	var body := _depth()
	var legs := _legs()
	var across := _basis * Vector3(p.x, 0, 0) * _size
	var spot := _foot + Vector2(across.x, across.z) - _out * Vector2(across.x, across.z).dot(_out)
	var lip := _lip
	var eave: bool = _lip.reach > FACE
	if eave: # a empena sobe: cada mão tem a sua altura de beira
		var mine := Hull.lip(skin, spot, _out)
		if mine.reach > FACE:
			lip = mine
	if rest.y > 0.5 and eave and y < lip.top + 0.15 * _size: # sob o beiral a mão fica na parede; a caminho de fora a parede fica longe e ela segura a beira
		y = minf(y, lip.under - 0.1 * _size) if _s <= legs.x + legs.y * 0.4 else _hold_y(lip)
		p.y = (y - at.y) / _size
	if y > lip.top - 0.02: # por cima da beira: apoia no telhado
		var inside: float = lip.reach - ON_TOP
		var on := Hull.surface(skin, spot.x + _out.x * inside, spot.y + _out.y * inside)
		return Vector3(p.x, ((lip.top if is_nan(on) else on) - at.y) / _size + rest.z + path.y, (body - inside) / _size)
	var face: float = lip.reach if eave and y >= lip.under else 0.0
	face = maxf(face, _front(spot, y))
	p.z = (body - face - FACE) / _size - rest.z - path.y
	if p.z > HANG and rest.y < 0.5: # as pernas pendem enquanto o corpo passa por fora do beiral
		p.z = 0.03
	return p


## A câmera de quem está agarrado de costas para a rua: sem lugar atrás, ela encosta no corpo em vez de entrar na parede. `plan` é o de `CameraRig.plan_third`.
static func clear_arm(plan: Dictionary, eye: Vector3, yaw_: float, pitch: float, boxes: Array) -> Dictionary:
	const GAP := 0.06
	var turned := Basis(Vector3.UP, yaw_)
	var from := eye + Vector3(0, float(plan.get("lift", 0.0)), 0)
	var origin := from + turned * Vector3.RIGHT * float(plan.get("shoulder", 0.0))
	for entry in boxes:
		if (entry[1] as AABB).has_point(origin):
			plan.shoulder = 0.0
			origin = from
	var back := turned * Basis(Vector3.RIGHT, pitch) * Vector3(0, 0, 1)
	for entry in boxes:
		var hit = (entry[1] as AABB).intersects_segment(origin, origin + back * (float(plan.arm) + GAP))
		if hit != null:
			plan.arm = minf(plan.arm, maxf(origin.distance_to(hit) - GAP, 0.0))
	return plan


## A palma na parede, os dedos para cima, no referencial do boneco.
static func palm(i: int) -> Basis:
	return Basis(Vector3.BACK, PI + (0.25 if i == 0 else -0.25))
