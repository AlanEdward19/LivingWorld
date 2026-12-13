extends RefCounted
## #315: a animação de cada uso de móvel. O catálogo da casa (`scenarios/catalog/home-*.json`) dá a `pose` de cada uso (com `poseFallback`
## para cliente que não a conhece); aqui o nome vira o corpo: a base (em pé, sentado, deitado, na banheira), o assento, o quanto recosta, se
## dorme, e as mãos de cada uso (mexer a panela, digitar, esfregar a louça...). Só transformações dos nós do boneco (nada de material ou
## shader: o estilo de arte troca sem tocar aqui). Longe (sem rig) as mãos apontam o braço inteiro; de perto o IK do rig põe a mão no alvo.
## Nada aqui decide o que a pessoa faz: o motor diz o uso, o catálogo a pose, o cliente desenha. Ver docs/domain/use-animations.md.

const Grid := preload("res://Scenes/grid.gd")
const Pose := preload("res://Scenes/body_pose.gd")

const STAND := "stand"
const SIT := "sit"
const LIE := "lie"
const TUB := "tub"
const KNEEL := "kneel"
const SLEEP_ACTION := 1 ## ActionType.Sleep: quem dorme sentado (cochilo do sofá, #314) cochila em vez de recostar acordado
const SEAT_M := 0.45 ## altura do assento da casa (cadeira, sofá, poltrona, pufe, vaso e a cadeira da mesa do computador), em metros
const BLEND_RATE := 7.0 ## 1/s: as mãos entram no alvo do uso em ~0,4 s (sem estalo ao chegar e ao levantar)
const BODY_TASKS := ["faint", "aid", "retch"] ## #320: tarefas do corpo do jogador que não são uso de móvel, mas têm pose do motor (caído, acudindo; #322: vomitando na rua)
const FALLEN_Y := 0.12 ## altura do eixo do corpo caído no chão (unidades do boneco): as costas encostam no piso, sem colchão
const FALLEN_CHEST := Vector3(0.0, 0.2, -0.12) ## o peito de quem caiu no referencial dele (unidades do boneco): onde quem acode põe as mãos
const KNEEL_HIP := 0.23 ## quadril de quem está ajoelhado: o joelho no chão e a coxa quase em pé
const KNEEL_REACH := 0.42 ## quem acode fica a esta distância (unidades do boneco) do peito de quem caiu, de frente para ele
const RETCH_KNEE := Vector3(0.13, 0.18, 0.14) ## #322: onde as mãos de quem vomita na rua se apoiam (sobre o joelho dobrado, referencial do ator; x espelha)
const BACK_HAND := Vector3(0.1, 0.5, -0.11) ## #323: onde as mãos da gestante com dor nas costas se apoiam (a lombar, atrás do corpo, referencial do ator; x espelha)

## nome da pose -> corpo. `builtin`: a pose base de sempre (npc_actor desenha); `recline` (rad) recosta (negativo inclina à frente);
## `asleep` fecha os olhos e mostra o "z"; `forward_m`/`turn` levam o corpo para dentro da peça (banheira) a partir do lugar do uso.
const MOTIONS := {
	"sleep": {"base": LIE, "asleep": true, "builtin": true},
	"eat": {"base": STAND, "builtin": true},
	"cuddle": {"base": LIE},
	"sit": {"base": SIT},
	"lounge": {"base": SIT, "recline": 0.24},
	"sit-talk": {"base": SIT, "recline": 0.06},
	"doze": {"base": SIT, "recline": 0.3, "asleep": true},
	"dine": {"base": SIT, "recline": -0.1},
	"toilet": {"base": SIT, "recline": -0.22},
	"type": {"base": SIT, "recline": -0.18},
	"cook": {"base": STAND, "recline": -0.2},
	"fridge": {"base": STAND, "recline": -0.06},
	"wash": {"base": STAND, "recline": -0.2},
	"dishes": {"base": STAND, "recline": -0.2},
	"drink": {"base": STAND},
	"shower": {"base": STAND},
	"bathe": {"base": TUB, "recline": 0.45, "forward_m": 0.52, "along_m": 0.09, "knees": 0.5, "turn": 90.0},
	"watch": {"base": STAND, "recline": 0.07},
	"read": {"base": STAND, "recline": -0.05},
	"switch": {"base": STAND, "recline": -0.22},
	"tidy": {"base": STAND, "recline": -0.5, "crouch": 0.04}, # #297: arrumar a cama, debruçado sobre o colchão
	"water": {"base": STAND, "recline": -0.12}, # #297: regar a planta com o regador
	"fallen": {"base": LIE, "floor": true, "out": true}, # #320: desmaiado no chão onde estava (não é dormir: sem cama, sem "z", largado)
	"kneel": {"base": KNEEL, "recline": -0.8}, # #320: ajoelhado ao lado de quem caiu, inclinado sobre ele
	"dress": {"base": STAND, "recline": -0.04}, # #316: trocando de roupa diante do guarda-roupa
	"vomit": {"base": KNEEL, "recline": -0.95}, # #322: ajoelhado diante do vaso, de frente para ele, debruçado (o lugar e o giro são do dado do uso)
	"retch": {"base": STAND, "recline": -1.25, "crouch": 0.09}, # #322: vomitando na rua, em pé onde parou: joelhos dobrados, curvado para a frente, mãos nos joelhos
	"backache": {"base": STAND, "recline": 0.16}, # #323: a gestante parada com dor nas costas: inclinada para trás, as mãos apoiadas na lombar
	"repair": {"base": KNEEL, "recline": -0.55}, # #427: consertando a peça quebrada: ajoelhado diante dela, curvado, as mãos trabalhando por dentro
}


static func has(name: String) -> bool:
	return MOTIONS.has(name)


## Desenhada aqui (não a pose base de sempre do ator).
static func drawn_here(name: String) -> bool:
	return MOTIONS.has(name) and not bool(MOTIONS[name].get("builtin", false))


static func base_of(name: String) -> String:
	return String(MOTIONS.get(name, {}).get("base", ""))


## Corpo deitado (o rig não planta os pés no chão).
static func lying(name: String) -> bool:
	return base_of(name) in [LIE, TUB]


static func seated(name: String) -> bool:
	return base_of(name) == SIT


static func asleep(name: String) -> bool:
	return bool(MOTIONS.get(name, {}).get("asleep", false))


## Olhos fechados: quem dorme e quem está desacordado (este sem o "z").
static func eyes_closed(name: String) -> bool:
	return asleep(name) or bool(MOTIONS.get(name, {}).get("out", false))


## A pose do uso: a declarada quando o cliente a desenha (`known`: as poses base do ator), senão o fallback do catálogo; dormindo num
## assento (o cochilo do sofá), cochila.
static func resolve(declared: String, fallback: String, action: int, known: Array) -> String:
	var name := declared if (has(declared) or declared in known) else (fallback if fallback != "" else "idle")
	if action == SLEEP_ACTION and seated(name):
		return "doze"
	return name


## A animação do corpo do jogador pela tarefa do motor (`use:<pose>` de body_busy); "" sem animação própria (andando até a peça, ação sem uso).
## #320: desmaiado e acudindo (`faint`, `aid`) não são uso de móvel: a pose vem da tarefa (`pose`); #322: vomitando na rua (`retch`) também.
static func for_kind(kind: String, pose: String = "") -> String:
	if kind in BODY_TASKS:
		return pose if drawn_here(pose) else ""
	if not kind.begins_with("use:") or kind == "use:walk":
		return ""
	var name := kind.substr(4)
	return name if drawn_here(name) else ""


static func _m(a, meters: float) -> float:
	return Grid.units(meters) / maxf(a.scale.y, 0.01)


## Um ponto da peça em metros (x à direita, y do chão, z à frente do lugar do uso) no referencial do ator.
static func _at(a, x: float, y: float, z: float) -> Vector3:
	return Vector3(_m(a, x), _m(a, y), _m(a, z))


## Desenha o uso `name` no ator `a` (depois do reset de pose do quadro). `w` = peso das mãos no alvo (0..1, sobe ao chegar).
static func apply(a, name: String, rig_on: bool, w: float) -> void:
	var spec: Dictionary = MOTIONS[name]
	var t: float = a._clock + float(a.npc_id) * 0.37
	match String(spec.base):
		SIT:
			_sit(a, spec, rig_on)
		LIE:
			if bool(spec.get("floor", false)):
				_fallen(a, rig_on)
			else:
				_lie(a)
		KNEEL:
			_kneel(a, spec, rig_on)
		TUB:
			_tub(a, spec)
		_:
			_lean(a, float(spec.get("recline", 0.0)), rig_on)
			if rig_on: # de perto o IK das pernas dobra os joelhos sob o quadril que desce; longe (perna inteira) só a inclinação
				a._body.position.y -= float(spec.get("crouch", 0.0))
	var hip: float = Pose.HIP_Y + a._body.position.y
	match name:
		"cuddle": # deitados juntos, acordados: um braço por cima do peito, a cabeça virada para o lado
			a._arms[1].rotation = Vector3(-0.4, 0.0, 1.1)
			a._arms[0].rotation = Vector3(-0.15, 0.0, -0.2)
			a._head.rotation.y = 0.45 + sin(t * 0.4) * 0.08
		"sit": # sentado reto, mãos nas coxas, olhando em volta devagar
			_both(a, Vector3(0, hip + 0.18, 0.14), 0.15, rig_on, w)
			a._head.rotation.y = sin(t * 0.25) * 0.35
		"lounge": # recostado (ver TV, relaxar): mãos largadas sobre a barriga e a coxa, cabeça apoiada
			_hand(a, 0, Vector3(-0.16, hip + 0.2, 0.1), rig_on, w)
			_hand(a, 1, Vector3(0.16, hip + 0.18, 0.11), rig_on, w)
			a._head.rotation.x = -0.12
			a._head.rotation.y = sin(t * 0.18) * 0.18
		"sit-talk": # conversa sentado: gesticula e vira a cabeça para o lado de quem ouve
			_hand(a, 0, Vector3(-0.1 + sin(t * 2.1) * 0.03, hip + 0.28 + sin(t * 3.0) * 0.04, 0.2), rig_on, w)
			_hand(a, 1, Vector3(0.12, hip + 0.3 + cos(t * 2.6) * 0.05, 0.2 + sin(t * 1.7) * 0.03), rig_on, w)
			a._head.rotation.y = 0.45 * sin(t * 0.5)
		"doze": # cochilo sentado: cabeça caída para o lado, mãos largadas no colo, olhos fechados
			_both(a, Vector3(0, hip + 0.19, 0.1), 0.16, rig_on, w)
			a._head.rotation.x = 0.42
			a._head.rotation.z = 0.22
		"dine": # sentado à mesa: a mão esquerda apoiada na mesa, o garfo do prato à boca em ciclo
			var bite := _cycle(t, 2.6, 0.45)
			_hand(a, 0, _at(a, -0.18, 0.76, 0.3), rig_on, w)
			_hand(a, 1, _plate_to_mouth(a, _at(a, 0.1, 0.78, 0.3), bite, rig_on), rig_on, w)
			a._head.rotation.x = 0.22 - 0.18 * bite
		"toilet": # inclinado à frente, cotovelos nos joelhos, mãos juntas
			_both(a, Vector3(0, hip + 0.2, 0.2), 0.04, rig_on, w)
			a._head.rotation.x = 0.25
		"type": # na mesa do computador: as duas mãos no teclado batendo, a cabeça na tela
			_hand(a, 0, _at(a, -0.01, 0.78, 0.28) + Vector3(0, maxf(0.0, sin(t * 17.0)) * 0.014, 0), rig_on, w)
			_hand(a, 1, _at(a, 0.13, 0.78, 0.28) + Vector3(0, maxf(0.0, sin(t * 19.0 + 1.3)) * 0.014, 0), rig_on, w)
			a._head.rotation.x = -0.08
		"cook": # no fogão: a mão direita mexe a panela em círculo, a esquerda segura o cabo
			_hand(a, 1, _at(a, 0.08, 0.98, 0.34) + Vector3(cos(t * 4.6) * 0.04, 0.0, sin(t * 4.6) * 0.03), rig_on, w)
			_hand(a, 0, _at(a, -0.16, 0.96, 0.28), rig_on, w)
			a._head.rotation.x = 0.3
		"fridge": # porta aberta pela esquerda, a direita pega lá dentro e leva à boca
			var bite := _cycle(t, 3.4, 0.35)
			_hand(a, 0, _at(a, -0.32, 1.05, 0.26), rig_on, w)
			_hand(a, 1, _plate_to_mouth(a, _at(a, 0.08, 1.0, 0.38), bite, rig_on), rig_on, w)
			a._head.rotation.y = -0.15 * (1.0 - bite)
		"wash": # lavar as mãos: as duas na pia, esfregando uma na outra
			var rub := sin(t * 9.0) * 0.03
			_hand(a, 0, _at(a, -0.05, 0.92, 0.33) + Vector3(rub, 0, rub * 0.5), rig_on, w)
			_hand(a, 1, _at(a, 0.05, 0.92, 0.33) + Vector3(rub, 0, -rub * 0.5), rig_on, w)
			a._head.rotation.x = 0.38
		"dishes": # lavar a louça: a esquerda segura o prato, a direita esfrega em círculos
			_hand(a, 0, _at(a, -0.1, 0.93, 0.33), rig_on, w)
			_hand(a, 1, _at(a, 0.07, 0.95, 0.34) + Vector3(cos(t * 7.0) * 0.04, sin(t * 7.0) * 0.02, 0), rig_on, w)
			a._head.rotation.x = 0.36
		"drink": # copo na mão direita: sobe à boca e a cabeça inclina para trás; a esquerda apoiada na pia
			var sip := _cycle(t, 4.0, 0.4)
			_hand(a, 0, _at(a, -0.14, 0.9, 0.3), rig_on, w)
			_hand(a, 1, _plate_to_mouth(a, Vector3(0.1, 0.62, 0.22), sip, rig_on), rig_on, w)
			a._head.rotation.x = -0.32 * sip
		"shower": # debaixo do chuveiro: cabeça para cima, as mãos esfregando o cabelo
			var scrub := sin(t * 6.0) * 0.03
			_hand(a, 0, Vector3(-0.1, 1.05 + scrub, 0.03), rig_on, w)
			_hand(a, 1, Vector3(0.1, 1.05 - scrub, 0.03), rig_on, w)
			a._head.rotation.x = -0.28
		"bathe": # na banheira: recostado na borda, as mãos jogando água nos braços
			var splash := sin(t * 1.6)
			a._arms[0].rotation = Vector3(-0.9 + splash * 0.2, 0.0, -0.25)
			a._arms[1].rotation = Vector3(-1.2 - splash * 0.25, 0.0, 0.35)
			a._head.rotation.x = 0.35
		"watch": # ver TV em pé: recostado, mãos na cintura, cabeça um pouco para cima, o peso de um pé para o outro
			_hand(a, 0, Vector3(-0.2, 0.5, 0.05), rig_on, w)
			_hand(a, 1, Vector3(0.2, 0.5, 0.05), rig_on, w)
			a._head.rotation.x = -0.1
			a._body.rotation.z = sin(t * 0.3) * 0.03
		"read": # livro aberto nas duas mãos, cabeça baixa; de tempos em tempos a direita vira a página
			var page := _cycle(t, 6.0, 0.12)
			_hand(a, 0, Vector3(-0.07, 0.68, 0.25), rig_on, w)
			_hand(a, 1, Vector3(lerpf(0.07, -0.05, page), 0.68 + 0.03 * page, 0.25), rig_on, w)
			a._head.rotation.x = 0.42
		"fallen": # desmaiado: um braço largado acima da cabeça, o outro aberto no chão, a cabeça tombada para o lado, sem tônus
			a._arms[0].rotation = Vector3(-2.9, 0.0, -0.45)
			a._arms[1].rotation = Vector3(-0.35, 0.0, 1.05)
			a._head.rotation = Vector3(0.05, 0.75, 0.0)
		"kneel": # ajoelhado ao lado de quem caiu: as mãos no peito dele, a direita dá tapinhas no ombro; os olhos no rosto
			var pat := maxf(0.0, sin(t * 5.0)) * 0.03
			_hand(a, 0, Vector3(-0.09, 0.27, KNEEL_REACH - 0.03), rig_on, w)
			_hand(a, 1, Vector3(0.1, 0.29 + pat, KNEEL_REACH + 0.02), rig_on, w)
			a._head.rotation.x = 0.35
			a._head.rotation.y = -0.25
		"dress": # #316: diante do guarda-roupa: as duas mãos puxam a peça pela cabeça e descem ajeitando o corpo, em ciclo
			var pull := _cycle(t, 3.2, 0.6)
			_both(a, Vector3(0, lerpf(0.66, 1.14, pull), lerpf(0.16, 0.08, pull)), lerpf(0.17, 0.09, pull), rig_on, w)
			a._head.rotation.x = 0.1 - 0.25 * pull
		"vomit": # #322: ajoelhado diante do vaso, as duas mãos na borda, a cabeça baixa sobre ele dando trancos
			var heave := maxf(0.0, sin(t * 3.4)) * maxf(0.0, sin(t * 0.9 + 0.6))
			_hand(a, 0, Vector3(-0.15, 0.46, 0.36), rig_on, w)
			_hand(a, 1, Vector3(0.15, 0.46, 0.36), rig_on, w)
			a._head.rotation.x = 0.5 + 0.22 * heave
			a._body.rotation.x += 0.08 * heave
		"retch": # #322: na rua, em pé onde parou: curvado, as mãos apoiadas nos joelhos, a cabeça baixa dando trancos
			var heave := maxf(0.0, sin(t * 3.4)) * maxf(0.0, sin(t * 0.9 + 0.6))
			_hand(a, 0, Vector3(-RETCH_KNEE.x, RETCH_KNEE.y, RETCH_KNEE.z), rig_on, w)
			_hand(a, 1, RETCH_KNEE, rig_on, w)
			a._head.rotation.x = 0.15 + 0.25 * heave
			a._body.rotation.x += 0.1 * heave
		"tidy": # #297: arrumar a cama: debruçado sobre o colchão, as duas mãos esticam o lençol de um lado para o outro e alisam
			var sweep := sin(t * 1.8)
			_hand(a, 0, _at(a, -0.14 + sweep * 0.07, 0.6, 0.32), rig_on, w)
			_hand(a, 1, _at(a, 0.14 + sweep * 0.07, 0.6 + maxf(0.0, cos(t * 1.8)) * 0.02, 0.3), rig_on, w)
			a._head.rotation.x = 0.4
			a._head.rotation.y = sweep * 0.2
		"water": # #297: regar a planta: a direita segura o regador inclinado sobre o vaso, balançando devagar; a esquerda na cintura
			var pour := 0.5 + 0.5 * sin(t * 1.3)
			_hand(a, 1, _at(a, 0.08, 0.84 - 0.05 * pour, 0.28 + 0.03 * pour), rig_on, w)
			_hand(a, 0, Vector3(-0.2, 0.52, 0.04), rig_on, w)
			a._head.rotation.x = 0.35
		"backache": # #323: em pé, a barriga à frente e o tronco para trás, as duas mãos na lombar; o corpo balança devagar de um pé para o outro
			var sway := sin(t * 1.1)
			_hand(a, 0, Vector3(-BACK_HAND.x, BACK_HAND.y, BACK_HAND.z), rig_on, w)
			_hand(a, 1, BACK_HAND, rig_on, w)
			a._head.rotation.x = -0.06
			a._body.rotation.z = 0.035 * sway
		"repair": # #427: ajoelhado diante da peça: a esquerda segura firme, a direita aperta (gira a chave em vaivém); a cabeça olha onde as mãos trabalham
			var turn := sin(t * 4.5)
			_hand(a, 0, Vector3(-0.12, 0.5, 0.34), rig_on, w)
			_hand(a, 1, Vector3(0.08 + 0.03 * turn, 0.52 + 0.02 * absf(turn), 0.36), rig_on, w)
			a._head.rotation.x = 0.4
			a._head.rotation.y = -0.1 * turn
		"switch": # estica a mão até o interruptor da luminária e aperta
			var press := 0.5 + 0.5 * sin(t * 3.2)
			_hand(a, 1, _at(a, 0.1, 0.8, 0.36) + Vector3(0, 0, 0.02 * press), rig_on, w)
			a._arms[0].rotation.x = -0.15
			a._head.rotation.x = 0.15


## Em pé com o tronco inclinado (`recline` < 0 inclina à frente, sobre a peça). Sem rig, a coluna gira no quadril (o rig faz isso no fim).
static func _lean(a, recline: float, rig_on: bool) -> void:
	a._body.rotation.x = -recline
	if not rig_on:
		_pivot(a)


static func _pivot(a) -> void:
	var pivot := Vector3(0, Pose.HIP_Y, 0)
	a._body.position += pivot - Basis(Vector3.RIGHT, a._body.rotation.x) * pivot


## Sentado no assento (SEAT_M): o quadril desce (ou sobe, criança) à altura do assento, as coxas para a frente; de perto os pés vão ao chão
## à frente pelo IK (criança: pendurados); longe a perna inteira aponta para lá.
static func _sit(a, spec: Dictionary, rig_on: bool) -> void:
	var hip := _m(a, float(spec.get("seat_m", SEAT_M))) + 0.04
	a._body.position.y = hip - Pose.HIP_Y
	a._body.rotation.x = -float(spec.get("recline", 0.0))
	var foot_y := maxf(Pose.ANKLE_H, hip - 0.245)
	var foot_z := 0.17
	if rig_on:
		a._rig.seat(foot_y, foot_z)
	else:
		_pivot(a)
		for i in a._legs.size():
			a._legs[i].position.y = hip
			a._legs[i].rotation.x = -atan2(foot_z + 0.03, hip - foot_y)


## Deitado de costas, como a pose de dormir; `lie_lift` (o interior diz, pela cama do catálogo) o põe sobre o colchão.
static func _lie(a) -> void:
	a._body.rotation.x = -PI / 2.0
	a._body.position = Vector3(0, 0.27 + a.lie_lift, a.LYING_SHIFT - 0.28)
	a._head.rotation.x = 0.2
	for i in a._legs.size():
		a._legs[i].position = Vector3(a.LEG_X * (-1 if i == 0 else 1), 0.27 + a.lie_lift, a.LYING_SHIFT - 0.64)
		a._legs[i].rotation.x = -PI / 2.0


## #320: caído no chão onde estava: de costas e meio virado de lado (rola no eixo da coluna), uma perna esticada e a outra com o joelho
## dobrado caído para fora. No piso (sem `lie_lift`, sem a cama do NPC): a altura é a das costas encostadas.
static func _fallen(a, rig_on: bool) -> void:
	a._body.basis = Basis(Vector3.BACK, 0.32) * Basis(Vector3.RIGHT, -PI / 2.0)
	a._body.position = Vector3(0, FALLEN_Y, a.LYING_SHIFT - 0.28)
	for i in a._legs.size():
		a._legs[i].position = Vector3(a.LEG_X * (-1 if i == 0 else 1), FALLEN_Y, a.LYING_SHIFT - 0.64)
		a._legs[i].rotation = Vector3(-PI / 2.0, 0.0, 0.08 if i == 0 else 0.0)
	a._legs[1].rotation = Vector3(-PI / 2.0 - 0.55, 0.0, 0.55)
	if rig_on:
		a._rig._knees[1].basis = Basis(Vector3.RIGHT, 1.15)


## #320: ajoelhado: os joelhos no chão (o quadril em KNEEL_HIP), as canelas para trás no piso e o tronco inclinado à frente sobre quem caiu.
## De perto o IK do rig leva o tornozelo para trás do quadril (o joelho dobra no chão); longe a perna inteira aponta para lá.
static func _kneel(a, spec: Dictionary, rig_on: bool) -> void:
	a._body.position.y = KNEEL_HIP - Pose.HIP_Y
	a._body.rotation.x = -float(spec.get("recline", 0.0))
	if rig_on:
		a._rig.seat(Pose.ANKLE_H + 0.02, -Pose.SHIN + 0.01, 2.5)
	else:
		_pivot(a)
		for i in a._legs.size():
			a._legs[i].position.y = KNEEL_HIP
			a._legs[i].rotation.x = acos(clampf((KNEEL_HIP - 0.04) / 0.36, -1.0, 1.0))


## Na banheira: o corpo entra na peça (`forward_m` à frente do lugar do uso), vira ao comprido dela (`turn`), senta no fundo recostado e
## estica as pernas. Tudo no referencial do ator (o mesmo para o NPC e o corpo do jogador, que o motor põe no lugar do uso).
static func _tub(a, spec: Dictionary) -> void:
	var yaw := deg_to_rad(float(spec.get("turn", 0.0)))
	var hip := Vector3(0, _m(a, 0.14), _m(a, float(spec.get("forward_m", 0.0)))) + Basis(Vector3.UP, yaw) * Vector3(0, 0, _m(a, float(spec.get("along_m", 0.0))))
	var basis := Basis.from_euler(Vector3(-float(spec.get("recline", 0.0)), yaw, 0.0))
	a._body.basis = basis
	a._body.position = hip - basis * Vector3(0, Pose.HIP_Y, 0)
	for i in a._legs.size():
		a._legs[i].position = hip + Basis(Vector3.UP, yaw) * Vector3(a.LEG_X * (-1 if i == 0 else 1), 0, 0)
		a._legs[i].rotation = Vector3(-PI / 2.0 - float(spec.get("knees", 0.0)), yaw, 0.0) # joelhos para cima: o corpo cabe na banheira


## 0..1..0 em `period` s: sobe e segura por `hold` do ciclo (a garfada, o gole, a página).
static func _cycle(t: float, period: float, hold: float) -> float:
	var u := fposmod(t / period, 1.0)
	return Pose.plateau(clampf(u / maxf(hold, 0.01), 0.0, 1.0)) if u < hold else 0.0


## Da mão no prato à boca (`k` 0..1): a boca no referencial do ator como o tronco estará no fim do quadro.
static func _plate_to_mouth(a, plate: Vector3, k: float, rig_on: bool) -> Vector3:
	var xf: Transform3D = a._body.transform
	if rig_on: # o rig ainda gira a coluna no quadril: a boca é a de depois disso
		var pivot := Vector3(0, Pose.HIP_Y, 0)
		xf.origin += pivot - Basis(Vector3.RIGHT, a._body.rotation.x) * pivot
	return plate.lerp(xf * Vector3(0.035, 0.93, 0.115), k)


static func _both(a, center: Vector3, apart: float, rig_on: bool, w: float) -> void:
	_hand(a, 0, center + Vector3(-apart, 0, 0), rig_on, w)
	_hand(a, 1, center + Vector3(apart, 0, 0), rig_on, w)


## A mão `i` (0 esquerda, 1 direita) no alvo (referencial do ator): longe o braço inteiro aponta para lá; de perto o IK do rig a leva.
static func _hand(a, i: int, target: Vector3, rig_on: bool, w: float) -> void:
	var arm: Node3D = a._arms[i]
	var xf: Transform3D = a._body.transform
	var d: Vector3 = xf.basis.inverse() * (target - xf * arm.position)
	if d.length() > 0.001:
		d = d.normalized()
		var aim := Vector3(atan2(-d.z, -d.y), 0.0, asin(clampf(d.x, -1.0, 1.0)))
		arm.rotation = arm.rotation.lerp(aim, w)
	if rig_on:
		a._rig._aim(i, target, w)
