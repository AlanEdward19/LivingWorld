extends RefCounted
## #315: a animação de cada uso de móvel. O catálogo da casa (`scenarios/catalog/home-*.json`) dá a `pose` de cada uso (com `poseFallback`
## para cliente que não a conhece); aqui o nome vira o corpo: a base (em pé, sentado, deitado, na banheira), o assento, o quanto recosta, se
## dorme, e as mãos de cada uso (mexer a panela, digitar, esfregar a louça...). Só transformações dos nós do boneco (nada de material ou
## shader: o estilo de arte troca sem tocar aqui). Longe (sem rig) as mãos apontam o braço inteiro; de perto o IK do rig põe a mão no alvo.
## Nada aqui decide o que a pessoa faz: o motor diz o uso, o catálogo a pose, o cliente desenha. Ver docs/domain/use-animations.md.

const Grid := preload("res://Scenes/grid.gd")
const Pose := preload("res://Scenes/body_pose.gd")
const UseAnchor := preload("res://Scenes/use_anchor.gd")
const ClipProbe := preload("res://Scenes/clip_probe.gd")
const BedRest := preload("res://Scenes/bed_rest.gd")
const VehicleRider := preload("res://Scenes/render/vehicle_rider.gd")

const STAND := "stand"
const SIT := "sit"
const LIE := "lie"
const TUB := "tub"
const KNEEL := "kneel"
const SLEEP_ACTION := 1 ## ActionType.Sleep: quem dorme sentado (cochilo do sofá, #314) cochila em vez de recostar acordado
## #589: o corpo, não o móvel: a pelve desce 0,075 abaixo da junta do quadril (npc_mesh.pelvis), a canela pende à frente da borda do assento
## com esta folga, e sem peça medida (`use_boxes` vazio) o assento é o que deixa o quadril na altura do joelho, com a canela em pé e a sola no
## chão (#611: faltava descontar a pelve, e o pé ficava 11 cm no ar em qualquer chão)
const PELVIS_LOW := 0.075
const KNEE_CLEAR := 0.07
const SEAT_COVER := 0.25 ## #600: a parte só é assento se cobre este tanto do quadril (cada metade do sofá cobre 45%; a almofada solta, 8%)
const BLEND_RATE := 7.0 ## 1/s: as mãos entram no alvo do uso em ~0,4 s (sem estalo ao chegar e ao levantar)
const BODY_TASKS := ["faint", "aid", "retch", "fire"] ## #320: tarefas do corpo do jogador que não são uso de móvel, mas têm pose do motor (caído, acudindo; #322: vomitando na rua)
const FALLEN_Y := 0.12 ## altura do eixo do corpo caído no chão (unidades do boneco): as costas encostam no piso, sem colchão
const FALLEN_CHEST := Vector3(0.0, 0.2, -0.12) ## o peito de quem caiu no referencial dele (unidades do boneco): onde quem acode põe as mãos
const KNEEL_KNEE := 0.04 ## ajoelhado, a junta do joelho fica a esta altura do chão (a grossura dele) e a coxa quase em pé por cima
const KNEEL_REACH := 0.42 ## quem acode fica a esta distância (unidades do boneco) do peito de quem caiu, de frente para ele
const RETCH_KNEE := Vector3(0.13, 0.25, 0.2) ## #322: onde as mãos de quem vomita na rua se apoiam (sobre o joelho dobrado, referencial do ator; x espelha)
const BACK_HAND := Vector3(0.1, 0.6, -0.11) ## #323: onde as mãos da gestante com dor nas costas se apoiam (a lombar, atrás do corpo, referencial do ator; x espelha)

## nome da pose -> corpo. `builtin`: a pose base de sempre (npc_actor desenha); `recline` (rad) recosta (negativo inclina à frente);
## `asleep` fecha os olhos e mostra o "z"; `forward_m`/`turn` levam o corpo para dentro da peça (banheira) a partir do lugar do uso.
const MOTIONS := {
	"sleep": {"base": LIE, "asleep": true, "builtin": true},
	"eat": {"base": STAND, "builtin": true},
	"cuddle": {"base": LIE},
	"sit": {"base": SIT},
	"steer": {"base": SIT}, # #1426: ao volante, montado na moto e na bicicleta (`VehicleRider`)
	"straddle": {"base": SIT},
	"pedal": {"base": SIT},
	"lounge": {"base": SIT, "recline": 0.24},
	"sit-talk": {"base": SIT, "recline": 0.06},
	"pray": {"base": SIT, "recline": -0.12}, # #305: rezando sentado
	"doze": {"base": SIT, "recline": 0.3, "asleep": true},
	"dine": {"base": SIT, "recline": -0.1},
	"toilet": {"base": SIT, "recline": -0.22},
	"type": {"base": SIT, "recline": -0.18},
	"cook": {"base": STAND, "recline": -0.2},
	"fridge": {"base": STAND, "recline": -0.06},
	"wash": {"base": STAND, "recline": -0.2},
	"dishes": {"base": STAND, "recline": -0.2},
	"drink": {"base": STAND},
	"shower": {"base": STAND, "head_x": -0.28}, # a cabeça para cima já antes de medir a nuca contra o vidro
	"bathe": {"base": TUB, "recline": 0.24, "forward_m": 0.52, "along_m": 0.09, "knees": 0.5, "turn": 90.0},
	"watch": {"base": STAND, "recline": 0.07},
	"read": {"base": STAND, "recline": -0.05},
	"switch": {"base": STAND, "recline": -0.22, "step_past": -1.0}, # #589: de lado da cúpula (a cabeça não entra nela), a direita no interruptor
	"tidy": {"base": STAND, "recline": -0.5, "crouch": 0.01}, # #297: arrumar a cama, debruçado sobre o colchão
	"water": {"base": STAND, "recline": -0.12}, # #297: regar a planta com o regador
	"fallen": {"base": LIE, "floor": true, "out": true}, # #320: desmaiado no chão onde estava (não é dormir: sem cama, sem "z", largado)
	"kneel": {"base": KNEEL, "recline": -0.8}, # #320: ajoelhado ao lado de quem caiu, inclinado sobre ele
	"dress": {"base": STAND, "recline": -0.04}, # #316: trocando de roupa diante do guarda-roupa
	"vomit": {"base": KNEEL, "recline": -0.75, "heave": 0.08}, # #322: ajoelhado diante do vaso, de frente para ele, debruçado (o lugar e o giro são do dado do uso)
	"retch": {"base": STAND, "recline": -1.25, "crouch": 0.09, "heave": 0.1}, # #322: vomitando na rua, em pé onde parou: joelhos dobrados, curvado para a frente, mãos nos joelhos
	"backache": {"base": STAND, "recline": 0.16}, # #323: a gestante parada com dor nas costas: inclinada para trás, as mãos apoiadas na lombar
	"douse": {"base": STAND, "recline": -0.14}, # #210: jogando água no fogo: as duas mãos no balde, de baixo para a frente
	"handsup": {"base": STAND, "recline": 0.05}, # #1369: rendido: as duas mãos para o alto
	"threaten": {"base": STAND, "recline": -0.06}, # #1369: apontando para quem está à frente
	"ledge": {"base": STAND, "recline": -0.03}, # #1369: parado à beira do telhado, abraçado ao próprio corpo
	"carry": {"base": STAND, "recline": 0.05}, # #869: com alguém no colo (os braços são do ator, também andando)
	"riding": {"base": STAND, "recline": 0.0}, # #869: às costas de quem já leva outra no colo
	"carried": {"base": STAND, "recline": 0.0}, # #869: as pernas soltas, no colo de quem o tira do fogo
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


## Deitado numa cama (dormindo ou não), não caído no chão: ali ninguém fica de chapéu (#1249).
static func abed(name: String) -> bool:
	return base_of(name) == LIE and not bool(MOTIONS.get(name, {}).get("floor", false))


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


## #592: o quadril (z, referencial do ator) de quem está deitado: os pés ficam no mesmo lugar com a perna comprida ou curta.
const LYING_FEET := 0.28
static func lying_hip(a) -> float:
	return a.LYING_SHIFT - LYING_FEET - a.hip_y


## O quadril (y) de quem está ajoelhado: a coxa em pé sobre o joelho no chão.
static func kneel_hip(a) -> float:
	return a.thigh + KNEEL_KNEE


## A altura acima do quadril (`up`, medida no corpo de perna curta) no tronco de quem senta: o do adulto é mais curto (#592).
static func _lap(a, up: float) -> float:
	return Pose.fit_y(Pose.CHILD_HIP_Y + up, a.hip_y) - a.hip_y


static func _m(a, meters: float) -> float:
	return Grid.units(meters) / maxf(a.scale.y, 0.01)


## Um ponto da peça em metros (x à direita, y do chão, z à frente do lugar do uso) no referencial do ator.
static func _at(a, x: float, y: float, z: float) -> Vector3:
	return Vector3(_m(a, x), _m(a, y), _m(a, z))


## Desenha o uso `name` no ator `a` (depois do reset de pose do quadro). `w` = peso das mãos no alvo (0..1, sobe ao chegar).
static func apply(a, name: String, rig_on: bool, w: float) -> void:
	if VehicleRider.LEAN.has(name) and not a.ride.is_empty():
		VehicleRider.apply(a, rig_on, w, _aim_hand)
		return
	var spec: Dictionary = MOTIONS[name]
	var t: float = a._clock + float(a.npc_id) * 0.37
	if rig_on:
		a._rig.step_x = 0.0
	var hz := 0.0 # #589: quanto o corpo recua (ou avança, sentado) no lugar do uso para não entrar na peça (unidades do boneco)
	match String(spec.base):
		SIT:
			hz = _sit(a, spec, rig_on)
		LIE:
			if bool(spec.get("floor", false)):
				_fallen(a, rig_on)
			else:
				lie(a)
		KNEEL:
			_kneel(a, spec, rig_on)
			hz = _settle(a, rig_on, true, -INF, float(spec.get("heave", 0.0)))
		TUB:
			_tub(a, spec, rig_on)
		_:
			_stand_on(a, rig_on)
			_lean(a, float(spec.get("recline", 0.0)), rig_on)
			if spec.has("step_past"):
				_step_past(a, float(spec.step_past), rig_on)
			if spec.has("head_x"):
				a._head.rotation.x = float(spec.head_x)
			if rig_on: # de perto o IK das pernas dobra os joelhos sob o quadril que desce; longe (perna inteira) só a inclinação
				a._body.position.y -= float(spec.get("crouch", 0.0))
			hz = _clear_back(a, rig_on, true)
			hz += _settle(a, rig_on, true, -INF, float(spec.get("heave", 0.0)))
	if rig_on:
		_side_room(a)
		if String(spec.base) == STAND:
			_clear_sides(a)
	var hip: float = a.hip_y + a._body.position.y
	var back := Vector3(0, 0, hz) # os alvos presos ao corpo (colo, cintura, joelho) vão com ele; os da peça (_at) ficam na peça
	match name:
		"cuddle": # deitados juntos, acordados: um braço por cima do peito, a cabeça virada para o lado
			a._arms[1].rotation = Vector3(-0.4, 0.0, 1.1)
			a._arms[0].rotation = Vector3(-0.15, 0.0, -0.2)
			a._head.rotation.y = 0.45 + sin(t * 0.4) * 0.08
		"sit": # sentado reto, mãos nas coxas, olhando em volta devagar
			_both(a, Vector3(0, hip + _lap(a, 0.18), 0.14) + back, 0.15, rig_on, w)
			a._head.rotation.y = sin(t * 0.25) * 0.35
		"lounge": # recostado (ver TV, relaxar): mãos largadas sobre a barriga e a coxa, cabeça apoiada
			_hand(a, 0, Vector3(-0.16, hip + _lap(a, 0.2), 0.1) + back, rig_on, w)
			_hand(a, 1, Vector3(0.16, hip + _lap(a, 0.18), 0.11) + back, rig_on, w)
			a._head.rotation.x = -0.12
			a._head.rotation.y = sin(t * 0.18) * 0.18
		"sit-talk": # conversa sentado: gesticula e vira a cabeça para o lado de quem ouve
			_hand(a, 0, Vector3(-0.1 + sin(t * 2.1) * 0.03, hip + _lap(a, 0.28) + sin(t * 3.0) * 0.04, 0.2) + back, rig_on, w)
			_hand(a, 1, Vector3(0.12, hip + _lap(a, 0.3) + cos(t * 2.6) * 0.05, 0.2 + sin(t * 1.7) * 0.03) + back, rig_on, w)
			a._head.rotation.y = 0.45 * sin(t * 0.5)
		"pray": # #305: rezando sentado: as mãos juntas diante do peito, a cabeça baixa, quase parado
			_both(a, Vector3(0, hip + 0.36 + sin(t * 0.8) * 0.004, 0.19) + back, 0.025, rig_on, w)
			a._head.rotation.x = 0.36 + sin(t * 0.5) * 0.02
		"doze": # cochilo sentado: cabeça caída para o lado, mãos largadas no colo, olhos fechados
			_both(a, Vector3(0, hip + _lap(a, 0.19), 0.1) + back, 0.16, rig_on, w)
			a._head.rotation.x = 0.42
			a._head.rotation.z = 0.22
		"dine": # sentado à mesa: a mão esquerda apoiada na mesa, o garfo do prato à boca em ciclo
			var bite := _cycle(t, 2.6, 0.45)
			_hand(a, 0, _at(a, -0.18, 0.76, 0.3), rig_on, w)
			_hand(a, 1, _plate_to_mouth(a, _at(a, 0.1, 0.78, 0.3), bite, rig_on), rig_on, w)
			a._head.rotation.x = 0.22 - 0.18 * bite
		"toilet": # inclinado à frente, cotovelos nos joelhos, mãos juntas
			_both(a, Vector3(0, hip + _lap(a, 0.2), 0.2) + back, 0.04, rig_on, w)
			a._head.rotation.x = 0.25
		"type": # na mesa do computador: as duas mãos no teclado batendo, a cabeça na tela
			_hand(a, 0, _at(a, -0.01, 0.78, 0.28), rig_on, w, Vector3(0, maxf(0.0, sin(t * 17.0)) * 0.014, 0))
			_hand(a, 1, _at(a, 0.13, 0.78, 0.28), rig_on, w, Vector3(0, maxf(0.0, sin(t * 19.0 + 1.3)) * 0.014, 0))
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
			_hand(a, 1, _plate_to_mouth(a, Vector3(0.1, 0.62, 0.22) + back, sip, rig_on), rig_on, w)
			a._head.rotation.x = -0.32 * sip
		"shower": # debaixo do chuveiro: cabeça para cima, as mãos esfregando o cabelo
			var scrub := sin(t * 6.0) * 0.03
			var top: float = 1.05 + a._body.position.y # o alto da cabeça
			_hand(a, 0, Vector3(-0.1, top + scrub, 0.03) + back, rig_on, w)
			_hand(a, 1, Vector3(0.1, top - scrub, 0.03) + back, rig_on, w)
			a._head.rotation.x = -0.28
		"bathe": # na banheira: recostado na borda, as mãos jogando água nos braços
			var splash := sin(t * 1.6)
			var over: Array = _arms_on_rim(a, deg_to_rad(float(spec.get("turn", 0.0))), splash)
			var chest: Transform3D = a._body.transform # #589: as mãos na água diante do peito (dentro da banheira), não abertas pela louça
			if over.is_empty():
				_hand(a, 0, chest * Vector3(-0.12, Pose.fit_y(0.52, a.hip_y) + splash * 0.04, 0.16), rig_on, maxf(w, 0.6))
				_hand(a, 1, chest * Vector3(0.12, Pose.fit_y(0.5, a.hip_y) - splash * 0.05, 0.17), rig_on, maxf(w, 0.6))
			for i in over.size():
				_aim_hand(a, i, over[i], rig_on, maxf(w, 0.6))
			a._head.rotation.x = 0.35
		"watch": # ver TV em pé: recostado, mãos na cintura, cabeça um pouco para cima, o peso de um pé para o outro
			_hand(a, 0, Vector3(-0.2, Pose.fit_y(0.5, a.hip_y), 0.05) + back, rig_on, w)
			_hand(a, 1, Vector3(0.2, Pose.fit_y(0.5, a.hip_y), 0.05) + back, rig_on, w)
			a._head.rotation.x = -0.1
			a._body.rotation.z = sin(t * 0.3) * 0.03
		"read": # livro aberto nas duas mãos, cabeça baixa; de tempos em tempos a direita vira a página
			var page := _cycle(t, 6.0, 0.12)
			_hand(a, 0, Vector3(-0.07, 0.68, 0.25) + back, rig_on, w)
			_hand(a, 1, Vector3(lerpf(0.07, -0.05, page), 0.68 + 0.03 * page, 0.25) + back, rig_on, w)
			a._head.rotation.x = 0.42
		"fallen": # desmaiado: um braço largado acima da cabeça, o outro aberto no chão, a cabeça tombada para o lado, sem tônus
			a._arms[0].rotation = Vector3(-2.9, 0.0, -0.45)
			a._arms[1].rotation = Vector3(-0.35, 0.0, 1.05)
			a._head.rotation = Vector3(0.05, 0.75, 0.0)
		"kneel": # ajoelhado ao lado de quem caiu: as mãos no peito dele, a direita dá tapinhas no ombro; os olhos no rosto
			var pat := maxf(0.0, sin(t * 5.0)) * 0.03
			_hand(a, 0, Vector3(-0.09, 0.27, KNEEL_REACH - 0.03) + back, rig_on, w)
			_hand(a, 1, Vector3(0.1, 0.29 + pat, KNEEL_REACH + 0.02) + back, rig_on, w)
			a._head.rotation.x = 0.35
			a._head.rotation.y = -0.25
		"dress": # #316: diante do guarda-roupa: as duas mãos puxam a peça pela cabeça e descem ajeitando o corpo, em ciclo
			var pull := _cycle(t, 3.2, 0.6)
			_both(a, Vector3(0, lerpf(0.66, 1.14, pull), lerpf(0.16, 0.08, pull)) + back, lerpf(0.17, 0.09, pull), rig_on, w)
			a._head.rotation.x = 0.1 - 0.25 * pull
		"vomit": # #322: ajoelhado diante do vaso, as duas mãos na borda, a cabeça baixa sobre ele dando trancos
			var heave := maxf(0.0, sin(t * 3.4)) * maxf(0.0, sin(t * 0.9 + 0.6))
			_hand(a, 0, _at(a, -0.17, 0.45, 0.36), rig_on, w) # #592: na borda medida da louça (a altura em unidades passava dela)
			_hand(a, 1, _at(a, 0.17, 0.45, 0.36), rig_on, w)
			a._head.rotation.x = 0.5 + 0.22 * heave
			a._body.rotation.x += 0.08 * heave
		"retch": # #322: na rua, em pé onde parou: curvado, as mãos apoiadas nos joelhos, a cabeça baixa dando trancos
			var heave := maxf(0.0, sin(t * 3.4)) * maxf(0.0, sin(t * 0.9 + 0.6))
			_hand(a, 0, Vector3(-RETCH_KNEE.x, RETCH_KNEE.y, RETCH_KNEE.z) + back, rig_on, w)
			_hand(a, 1, RETCH_KNEE + back, rig_on, w)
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
			_hand(a, 0, Vector3(-0.2, Pose.fit_y(0.52, a.hip_y), 0.04) + back, rig_on, w)
			a._head.rotation.x = 0.35
		"backache": # #323: em pé, a barriga à frente e o tronco para trás, as duas mãos na lombar; o corpo balança devagar de um pé para o outro
			var sway := sin(t * 1.1)
			_hand(a, 0, Vector3(-BACK_HAND.x, BACK_HAND.y, BACK_HAND.z) + back, rig_on, w)
			_hand(a, 1, BACK_HAND + back, rig_on, w)
			a._head.rotation.x = -0.06
			a._body.rotation.z = 0.035 * sway
		"douse": # #210: apagando o incêndio: as duas mãos trazem o balde de baixo, ao lado do corpo, e o lançam para a frente e para cima
			var swing := fposmod(t * 0.62 + float(a.npc_id % 7) * 0.143, 1.0)
			var throw := smoothstep(0.35, 0.55, swing) * (1.0 - smoothstep(0.7, 1.0, swing))
			_both(a, Vector3(0.06 * (1.0 - throw), 0.46 + 0.26 * throw, 0.16 + 0.2 * throw) + back, 0.2, rig_on, w)
			a._head.rotation.x = -0.12 * throw
		"handsup": # #1369: as mãos abertas acima dos ombros, tremendo de leve
			var shake := sin(t * 11.0 + float(a.npc_id)) * 0.008
			_hand(a, 0, Vector3(-0.24, 1.06 + shake, 0.1) + back, rig_on, w)
			_hand(a, 1, Vector3(0.24, 1.06 - shake, 0.1) + back, rig_on, w)
			a._head.rotation.x = 0.12
		"threaten": # #1369: a direita estendida para a frente, a esquerda recolhida; a cabeça vigia os lados
			_hand(a, 1, Vector3(0.1, 0.84, 0.42) + back, rig_on, w)
			_hand(a, 0, Vector3(-0.2, 0.6, 0.16) + back, rig_on, w)
			a._head.rotation.y = 0.5 * sin(t * 0.8) * maxf(0.0, sin(t * 0.31))
		"ledge": # #1369: os braços cruzados sobre o peito, a cabeça baixa, o corpo balançando devagar
			_hand(a, 0, Vector3(0.08, 0.72, 0.17) + back, rig_on, w)
			_hand(a, 1, Vector3(-0.08, 0.68, 0.18) + back, rig_on, w)
			a._head.rotation.x = 0.34
			a._body.rotation.z = 0.025 * sin(t * 0.9)
		"carried", "riding": # #869: agarrado ao pescoço de quem o leva, a cabeça no ombro
			_hand(a, 0, Vector3(-0.14, 0.72, 0.2) + back, rig_on, w)
			_hand(a, 1, Vector3(0.14, 0.72, 0.2) + back, rig_on, w)
			a._head.rotation.y = 0.5
		"repair": # #427: ajoelhado diante da peça: a esquerda segura firme, a direita aperta (gira a chave em vaivém); a cabeça olha onde as mãos trabalham
			var turn := sin(t * 4.5)
			_hand(a, 0, Vector3(-0.12, 0.5, 0.34) + back, rig_on, w)
			_hand(a, 1, Vector3(0.08, 0.52, 0.36) + back, rig_on, w, Vector3(0.03 * turn, 0.02 * absf(turn), 0))
			a._head.rotation.x = 0.4
			a._head.rotation.y = -0.1 * turn
		"switch": # estica a mão até o interruptor da luminária e aperta
			var press := 0.5 + 0.5 * sin(t * 3.2)
			_hand(a, 1, _at(a, 0.1, 0.8, 0.36) + Vector3(0, 0, 0.02 * press), rig_on, w)
			a._arms[0].rotation.x = -0.15
			a._head.rotation.x = 0.15
	if String(spec.base) == LIE and bool(spec.get("floor", false)):
		_rest_on_floor(a)


## #589: o corpo largado no chão (caído) encosta no piso pela malha desenhada: o tronco (girado de lado) desce ou sobe até tocar o chão, e a
## cabeça, se a nuca e o cabelo ainda entram nele (a cabeça e o cabelo da criança são maiores que as costas dela), gira o mínimo no pescoço
## até pousar; o que ainda faltar ergue o corpo. Só para quem está caído (raro): mede os vértices da malha (cache por malha).
const REST_TURNS := [0.15, 0.3, 0.45, 0.6, 0.8]
static func _rest_on_floor(a) -> void:
	var inv: Transform3D = a.global_transform.affine_inverse()
	a._body.position.y -= _lowest(inv, [a._torso])
	var rest := rest_head(a, inv)
	a._head.rotation = rest[0]
	a._body.position.y += float(rest[1])


## #589/#612: a cabeça deitada no chão (o plano y = 0 do ator) pousa nele pela malha de cada um (a nuca, o cabelo volumoso, o coque, o
## chapéu): se ainda entra, gira o mínimo no pescoço; devolve [a rotação da cabeça, o quanto o corpo ainda sobe]. Mede vértices: quem chama
## e repete a pose a cada quadro guarda o resultado (`npc_actor.lying_rest`).
static func rest_head(a, inv: Transform3D) -> Array:
	var heads: Array = a._head.find_children("*", "MeshInstance3D", true, false)
	var low := _lowest(inv, heads)
	var base: Vector3 = a._head.rotation
	if low >= 0.0:
		return [base, 0.0]
	var best := base
	for turn in REST_TURNS:
		for axis in [Vector3.RIGHT, Vector3.LEFT, Vector3.BACK, Vector3.FORWARD]:
			a._head.rotation = base + axis * float(turn)
			var now := _lowest(inv, heads)
			if now > low:
				low = now
				best = a._head.rotation
		if low >= 0.0:
			break
	a._head.rotation = base
	return [best, maxf(0.0, -low)]


## O ponto mais baixo (unidades do boneco, referencial do ator) das malhas visíveis `parts`.
static func _lowest(inv: Transform3D, parts: Array) -> float:
	var low := INF
	for found in parts:
		var part := found as MeshInstance3D
		if part == null or part.mesh == null or not part.is_visible_in_tree():
			continue
		var xf: Transform3D = inv * part.global_transform
		for p in ClipProbe.mesh_points(part.mesh):
			low = minf(low, (xf * p).y)
	return low if low < INF else 0.0


## Em pé com o tronco inclinado (`recline` < 0 inclina à frente, sobre a peça). Sem rig, a coluna gira no quadril (o rig faz isso no fim).
static func _lean(a, recline: float, rig_on: bool) -> void:
	a._body.rotation.x = -recline
	if not rig_on:
		_pivot(a)


static func _pivot(a) -> void:
	var pivot := Vector3(0, a.hip_y, 0)
	a._body.position += pivot - Basis(Vector3.RIGHT, a._body.rotation.x) * pivot


## Metros por unidade do boneco (a altura dele muda a conta: a peça mede em metros, o corpo em unidades).
static func _k(a) -> float:
	return Grid.cell_meters * maxf(a.scale.y, 0.01)


## #589: sentado no topo MEDIDO do assento sob o quadril (`use_boxes`: as peças desenhadas; o macio afunda), a pelve apoiada nele; o quadril
## avança só o que falta para o joelho passar da borda (o sofá fundo), e a canela pende à frente dela. Sem peça medida, o assento da altura
## do joelho. De perto os pés vão ao chão pelo IK (criança: pendurados); longe a perna inteira aponta para lá. Devolve o avanço (unidades).
static func _sit(a, spec: Dictionary, rig_on: bool) -> float:
	var k := _k(a)
	var seat: Dictionary = {"top": -1.0, "front": 0.0, "soft": false}
	if not a.use_boxes.is_empty():
		seat = UseAnchor.top_under(a.use_boxes, -0.12, 0.12, -0.1, 0.1, a.hip_y * k * 1.6, SEAT_COVER)
	var found: bool = float(seat.top) > 0.0
	var top: float = float(seat.top) / k if found else Pose.ANKLE_H + float(a.shin)
	var hip := top + PELVIS_LOW
	var hz := 0.0
	var give := (THIGH_SOFT_M if bool(seat.soft) else THIGH_HARD_M) / k
	if found:
		var edge := float(seat.front) / k
		hz = clampf(edge + KNEE_CLEAR - a.thigh, 0.0, maxf(edge - PELVIS_LOW, 0.0))
		var need: float = hip - Pose.ANKLE_H - a.shin
		if need > 0.0 and a.hip_y >= Pose.HIP_Y: # #592: o adulto de perna mais curta que o assento senta mais para a beirada, para o pé pisar
			hz = maxf(hz, edge - _perch(a, need, give))
	a._body.position = Vector3(0, hip - a.hip_y, hz)
	a._body.rotation.x = -float(spec.get("recline", 0.0))
	if found: # as costas e a saia longe do encosto (avança) e o tronco longe da mesa à frente (recua: vale mais, a mesa é o que se vê)
		var support: float = float(seat.top) + UseAnchor.SINK_M + 0.01 # #600: o assento apoia, não empurra (a saia encosta nele)
		hz += _clear_back(a, rig_on, false, support)
		a._body.position.z = hz
		var ahead := _settle(a, rig_on, false, support)
		hz += ahead
		a._body.position.z = hz
	# a coxa deita no assento (o joelho na altura do quadril, logo além da borda) e a canela pende dela. #592: se o assento é mais alto que
	# a canela, a coxa desce da borda o que falta (`_sink`) até a sola pisar; o que ela não pode descer sem atravessar o assento (a criança,
	# de perna curta) fica de pé pendurado
	var sink := clampf(hip - Pose.ANKLE_H - a.shin, 0.0, _knee_drop(a, float(seat.front) / k - hz, give) if found else a.thigh)
	var foot_y := maxf(Pose.ANKLE_H, hip - a.shin - sink)
	var foot_z := sqrt(maxf(a.thigh * a.thigh - sink * sink, 0.0)) + (0.0 if sink > 0.0 else 0.01)
	if found: # o joelho que não passa da borda (a criança no pufe): a canela sai em diagonal à frente dela, não para dentro do assento
		foot_z = maxf(foot_z, float(seat.front) / k - hz + KNEE_CLEAR)
	if rig_on:
		a._rig.seat(foot_y, foot_z)
		a._rig.hip_z = hz
		a._rig.drape_floor = top
	else:
		_pivot(a)
		for i in a._legs.size():
			a._legs[i].position.y = hip
			a._legs[i].position.z = hz
			a._legs[i].rotation.x = -atan2(foot_z + 0.03, hip - foot_y)
	return hz


## #592: a distância (unidades) do quadril à borda do assento com que a coxa, descendo `drop` até o joelho, passa pela borda encostada nela
## (o assento cede `give`); e o inverso, o quanto o joelho pode descer com a borda a `edge` do quadril.
const THIGH_R := 0.066 ## a grossura da coxa na borda do assento
const THIGH_SOFT_M := 0.022 ## o quanto a borda macia ainda cede sob a coxa (m), além do que o assento já afundou; a dura, o contato
const THIGH_HARD_M := -0.002
const PERCH_MIN := 0.022 ## o quadril nunca passa da borda: a metade de trás da pelve segue no assento
static func _perch(a, drop: float, give: float) -> float:
	var angle := asin(clampf(drop / a.thigh, 0.0, 0.95))
	return maxf((PELVIS_LOW + give - THIGH_R * float(a.form.get("leg_girth", 1.0)) / cos(angle)) / maxf(tan(angle), 0.001), PERCH_MIN)


static func _knee_drop(a, edge: float, give: float) -> float:
	var drop := 0.0
	while drop < a.thigh * 0.9 and _perch(a, drop + 0.005, give) >= edge - 0.001:
		drop += 0.005
	return drop


## Deitado de costas (dormir, abraçados): numa peça medida, as costas, a nuca, a coxa e o pé encostam no que está embaixo de cada um
## (#1249, `bed_rest.gd`; a conta fica guardada no ator). Sem peça medida, no chão do corpo.
static func lie(a, own: Array = []) -> void:
	var boxes: Array = own if not own.is_empty() else a.use_boxes
	var hip_z: float = lying_hip(a)
	var axis := 0.27
	var tilt := 0.0
	var legs: Array = []
	if not boxes.is_empty():
		var rest: Dictionary = a.bed_rest(boxes, hip_z, _k(a))
		hip_z = rest.hip_z
		axis = rest.axis
		tilt = rest.tilt
		legs = rest.legs
		a._head.position = rest.head[0]
		a._head.rotation.x = rest.head[1]
		for i in a._arms.size():
			a._arms[i].rotation.x = rest.arms[i]
	var basis := Basis(Vector3.RIGHT, -PI / 2.0 + tilt)
	a._body.basis = basis
	a._body.position = Vector3(0, axis, hip_z) - basis * Vector3(0, a.hip_y, 0)
	if boxes.is_empty():
		a._head.rotation.x = BedRest.NAPE
	for i in a._legs.size():
		a._legs[i].position = Vector3(a.LEG_X * (-1 if i == 0 else 1), axis if legs.is_empty() else float(legs[i][0]), hip_z)
		a._legs[i].rotation.x = -PI / 2.0 + (0.0 if legs.is_empty() else float(legs[i][1]))
	a.bare_floor = boxes.is_empty()
	if a.bare_floor: # #612: no chão, o corpo e a cabeça de cada um (o porte, o cabelo, o chapéu) pousam nele, não abaixo dele
		var rest: Array = a.lying_rest()
		a._head.rotation = rest[0]
		a._body.position.y += float(rest[1])
		for leg in a._legs:
			leg.position.y += float(rest[1])


## #589: em pé sobre o que está sob os pés (o piso do box do chuveiro): o corpo sobe o topo medido; o rig planta os pés nele.
static func _stand_on(a, rig_on: bool) -> void:
	if a.use_boxes.is_empty():
		return
	var k := _k(a)
	var under := UseAnchor.top_under(a.use_boxes, -0.12, 0.12, -0.1, 0.1, 0.25)
	if float(under.top) <= 0.0:
		return
	var lift := float(under.top) / k
	a._body.position.y += lift
	if rig_on:
		a._rig.floor_lift = lift
	else:
		for leg in a._legs:
			leg.position.y += lift


const LEG_FRONT := 0.066 ## a frente da coxa e do joelho de quem está em pé (unidades)
const LEG_AT: Array[float] = [0.2, 0.35, 0.5, 0.65, 0.8, 0.95] ## alturas da perna conferidas (fração do quadril)
## #589: o corpo (tronco, cabeça, barra da saia, já inclinado sobre a peça) recua no lugar do uso até cada ponto da frente ficar atrás da
## face da peça na altura dele (o fogão, a geladeira, o abajur de pé, a cama que se arruma); nunca avança. Devolve o recuo (unidades, <= 0).
static func _settle(a, rig_on: bool, apply_legs: bool = true, support: float = -INF, heave: float = 0.0) -> float:
	if a.use_boxes.is_empty():
		return 0.0
	var k := _k(a)
	var xf: Transform3D = a._body.transform
	if heave > 0.0: # o tranco (vomitar) inclina mais o tronco depois: o recuo vale para o tranco inteiro
		xf.basis = Basis(Vector3.RIGHT, a._body.rotation.x + heave)
	if rig_on: # o rig ainda gira a coluna no quadril no fim do quadro: o ponto é o de depois disso
		var pivot := Vector3(0, a.hip_y, 0)
		xf.origin += pivot - Basis(Vector3.RIGHT, a._body.rotation.x + heave) * pivot
	var shift := 0.0
	for p: Vector3 in _front_points(a):
		var q: Vector3 = xf * p
		var face := UseAnchor.face_at(a.use_boxes, q.y * k, q.z * k, 0.17, -0.35, support, _side(a, rig_on) * k)
		if face < INF:
			shift = minf(shift, face - UseAnchor.CLEAR_M - q.z * k)
	if apply_legs: # #592: as pernas em pé sob o tronco inclinado (a do adulto passa da altura da cama): a coxa e o joelho dobrado também recuam
		var drop: float = maxf(-a._body.position.y, 0.0)
		var leg: float = maxf(a.thigh + a.shin - drop, 0.01)
		var along: float = (a.thigh * a.thigh - a.shin * a.shin + leg * leg) / (2.0 * leg)
		var bend := sqrt(maxf(a.thigh * a.thigh - along * along, 0.0))
		var front: float = (LEG_FRONT + (bend if drop < KNEEL_KNEE else 0.0)) * k
		for f in LEG_AT:
			var face := UseAnchor.face_at(a.use_boxes, (a.hip_y + a._body.position.y) * f * k, front, 0.1, -0.35, support, _side(a, rig_on) * k)
			if face < INF:
				shift = minf(shift, face - UseAnchor.CLEAR_M - front)
	var hz := shift / k
	if hz < 0.0 and apply_legs:
		a._body.position.z += hz
		if rig_on:
			a._rig.hip_z += hz
		else:
			for leg in a._legs:
				leg.position.z += hz
	return hz


## #589: sentado, quanto o corpo avança para as costas e a roda da saia não entrarem no encosto e nos braços do assento (unidades, >= 0).
static func _clear_back(a, rig_on: bool, apply_legs: bool = false, support: float = -INF) -> float:
	if a.use_boxes.is_empty():
		return 0.0
	var k := _k(a)
	var xf: Transform3D = a._body.transform
	if rig_on:
		var pivot := Vector3(0, a.hip_y, 0)
		xf.origin += pivot - Basis(Vector3.RIGHT, a._body.rotation.x) * pivot
	var torso: AABB = a._torso.transform * a._torso.mesh.get_aabb()
	var points: Array = []
	var y := torso.position.y + 0.02
	while y < torso.end.y:
		points.append(Vector3(0, y, torso.position.z))
		y += 0.02
	for part in a._head.get_children(): # a nuca (a esfera da cabeça com o cabelo) longe do vidro do box atrás
		var mesh := part as MeshInstance3D
		if mesh != null and mesh.mesh != null and mesh.visible:
			var box: AABB = (a._head.transform * mesh.transform) * mesh.mesh.get_aabb()
			points.append(Vector3(0, box.get_center().y, box.position.z)) # a caixa já girada com a cabeça: a nuca é o fundo dela
	if a._rig != null and a._rig.active and a._rig._hem.visible:
		var hem: AABB = a._rig._hem.transform * a._rig._hem.mesh.get_aabb()
		points.append(Vector3(0, hem.position.y + 0.01, hem.position.z))
	var shift := 0.0
	for p: Vector3 in points:
		var q: Vector3 = xf * p
		# o que começa atrás do ponto, ou atrás do meio do corpo (o ponto que já passou do vidro fino ainda é empurrado de volta por ele)
		var cx := _side(a, rig_on) * k
		var face := UseAnchor.face_behind(a.use_boxes, q.y * k, cx - 0.12, cx + 0.12, maxf(q.z * k + 0.05, a._body.position.z * k - 0.05), support)
		if face > -INF:
			shift = maxf(shift, face + UseAnchor.CLEAR_M - q.z * k)
	var hz := shift / k
	if hz > 0.0 and apply_legs:
		a._body.position.z += hz
		if rig_on:
			a._rig.hip_z += hz
		else:
			for leg in a._legs:
				leg.position.z += hz
	return hz


## #589: o passo de lado (`dir` -1 esquerda, +1 direita) até a esfera da cabeça (com o cabelo) sair de trás do que está à frente na
## altura dela (a cúpula do abajur): a mão alcança o interruptor no pé da peça sem a cabeça entrar na cúpula. Quem passa por baixo (a
## criança) não se mexe. Dado da pose (`step_past`), o mesmo para o jogador e os NPCs.
static func _step_past(a, dir: float, rig_on: bool) -> void:
	if a.use_boxes.is_empty():
		return
	var k := _k(a)
	var need := 0.0
	for part in a._head.get_children():
		var mesh := part as MeshInstance3D
		if mesh == null or mesh.mesh == null or not mesh.visible:
			continue
		# a cabeça sem o giro dela (olhar para o lado não faz o corpo balançar de lado)
		var box: AABB = (Transform3D(Basis(), a._head.position) * mesh.transform) * mesh.mesh.get_aabb()
		var c: Vector3 = (a._body.transform * box.get_center()) * k
		var r := box.size.length() * 0.5 * k
		for entry in a.use_boxes:
			var piece: AABB = entry.box
			if piece.position.y >= c.y + r or piece.end.y <= c.y - r or piece.end.z <= c.z - r or piece.position.x >= c.x + r or piece.end.x <= c.x - r:
				continue
			var past := (piece.end.x + r + UseAnchor.CLEAR_M - c.x) if dir > 0.0 else (piece.position.x - r - UseAnchor.CLEAR_M - c.x)
			need = maxf(need, past) if dir > 0.0 else minf(need, past)
	var step := need / k
	a._body.position.x += step
	if rig_on:
		a._rig.step_x = step
	else:
		for leg in a._legs:
			leg.position.x += step


## O passo de lado do corpo no lugar do uso (unidades): o recuo e o encosto valem para a faixa onde o corpo está.
static func _side(a, rig_on: bool) -> float:
	return float(a._rig.side()) if rig_on and a._rig != null else 0.0


## #589: o recuo da pose base desenhada pelo ator (comer em pé à mesa): o mesmo de `_settle`, para quem não é desenhado aqui; e a mão
## que a pose dele leva para dentro do tampo (o braço da criança que balança à altura da mesa) fica na superfície.
static func settle(a, rig_on: bool) -> void:
	_settle(a, rig_on)
	if a.base_pose() == "eat": # comer em pé à mesa: a esquerda no tampo MEDIDO, a direita do prato à boca (não balança pelo tampo)
		var t: float = a._clock + float(a.npc_id) * 0.37
		var bite := _cycle(t, 2.6, 0.45)
		var top := _top_at(a, 0.0, 0.3, 0.76)
		_hand(a, 0, _at(a, -0.18, top, 0.3), rig_on, 1.0)
		_hand(a, 1, _plate_to_mouth(a, _at(a, 0.1, top + 0.02, 0.3), bite, rig_on), rig_on, 1.0)


## O topo (m) do que é duro sob o ponto (x, z) do uso, em metros (o tampo da mesa); `fallback` sem peça medida ali.
static func _top_at(a, x: float, z: float, fallback: float) -> float:
	var under := UseAnchor.top_under(a.use_boxes.filter(func(e): return not bool(e.soft)), x - 0.15, x + 0.15, z - 0.1, z + 0.1, 1.3)
	return float(under.top) if float(under.top) > 0.0 else fallback


## #589: em pé no lugar do uso, o corpo dá um passo de lado até os braços (a malha deles como o quadro anterior a desenhou) ficarem longe
## das peças dos lados (o vidro do box para quem ergue as mãos ao cabelo). O passo persiste no uso (`side_x` do rig) e volta devagar ao meio.
const SIDE_MAX := 0.25 ## o passo de lado que o braço pede, no máximo (unidades): fica no lugar do uso
static func _clear_sides(a) -> void:
	var k := _k(a)
	var inverse: Transform3D = a.global_transform.affine_inverse()
	var push_pos := 0.0
	var push_neg := 0.0
	var surplus := INF
	for arm in a._arms:
		# só o braço de cima, que vai com o corpo: o antebraço e a mão seguem o alvo preso à peça (a torneira junto à parede) e empurrariam o
		# corpo para o lado sem fim
		for mesh: MeshInstance3D in arm.find_children("*", "MeshInstance3D", false, false):
			if mesh.mesh == null or not mesh.is_visible_in_tree():
				continue
			var b: AABB = inverse * (mesh.global_transform * mesh.mesh.get_aabb())
			# o corpo deste quadro ainda não deu o passo (`side_x` entra no fim): o braço medido vai para onde o passo o leva
			b = AABB((b.position + Vector3(a._rig.side_x, 0, 0)) * k, b.size * k)
			for entry in a.use_boxes:
				var box: AABB = entry.box
				if bool(entry.soft) or box.position.y > b.end.y or box.end.y < b.position.y or box.position.z > b.end.z or box.end.z < b.position.z:
					continue
				if box.position.z > b.get_center().z or box.end.z < b.get_center().z:
					continue # à frente (a parede do fundo para o braço que se estende) ou atrás do braço: não é peça do lado
				if box.get_center().x < 0.0 and box.end.x <= b.get_center().x: # à esquerda
					push_pos = maxf(push_pos, box.end.x + UseAnchor.CLEAR_M - b.position.x)
					surplus = minf(surplus, b.position.x - box.end.x)
				elif box.get_center().x > 0.0 and box.position.x >= b.get_center().x:
					push_neg = minf(push_neg, box.position.x - UseAnchor.CLEAR_M - b.end.x)
					surplus = minf(surplus, box.position.x - b.end.x)
	var step := (push_pos + push_neg) / k
	if step == 0.0 and surplus > UseAnchor.CLEAR_M * 2.0: # longe de tudo: volta ao meio do lugar aos poucos
		step = -signf(a._rig.side_x) * minf(absf(a._rig.side_x), 0.002)
	a._rig.side_x = clampf(a._rig.side_x + step, -SIDE_MAX, SIDE_MAX)
	a._body.position.x += a._rig.side_x # o passo do uso (`step_x`) já foi dado em `_step_past`


## #589: o espaço dos lados da barra da saia (o vidro do box, o braço da poltrona): a roda fecha até caber, como o pano que encosta.
static func _side_room(a) -> void:
	if a.use_boxes.is_empty() or not a._rig._hem.visible:
		return
	var k := _k(a)
	var hem_y: float = (a._body.position.y + a._rig._waist_y - a._rig._hem_len) * k
	var z: float = a._body.position.z * k
	var room := INF
	for entry in a.use_boxes:
		var box: AABB = entry.box
		if box.end.y < hem_y or box.position.y > hem_y + 0.35 or box.end.z < z - 0.3 or box.position.z > z + 0.3:
			continue
		if box.position.x > 0.0:
			room = minf(room, box.position.x)
		elif box.end.x < 0.0:
			room = minf(room, -box.end.x)
	if room < INF:
		a._rig.hem_room = (room - UseAnchor.CLEAR_M) / k


## Pontos da frente do corpo no referencial do tronco (unidades): a frente do tronco em três alturas, a da cabeça e a barra da saia.
static func _front_points(a) -> Array:
	var out: Array = []
	var torso: AABB = a._torso.transform * a._torso.mesh.get_aabb()
	var y := torso.position.y + 0.005
	while y < torso.end.y: # a cada 0,02 do tronco (2 a 3 cm): o tampo fino da mesa (4 cm) não passa entre dois pontos
		out.append(Vector3(0, y, torso.end.z))
		y += 0.02
	for part in a._head.get_children():
		var mesh := part as MeshInstance3D
		if mesh != null and mesh.mesh != null and mesh.visible:
			var box: AABB = (a._head.transform * mesh.transform) * mesh.mesh.get_aabb()
			# a esfera que contém a cabeça (com o cabelo): vale para qualquer inclinação que a pose dê ao pescoço depois
			var radius := box.size.length() * 0.5
			out.append(Vector3(0, box.get_center().y, box.get_center().z + radius))
			for up in [0.7, -0.7]: # #592: e para baixo: o rosto debruçado sobre o vaso não entra na caixa d'água
				out.append(Vector3(0, box.get_center().y + radius * up, box.get_center().z + radius * 0.7))
			out.append(Vector3(0, box.get_center().y + radius, box.get_center().z))
	if a._rig != null and a._rig.active and a._rig._hem.visible:
		var hem: AABB = a._rig._hem.transform * a._rig._hem.mesh.get_aabb()
		out.append(Vector3(0, hem.position.y + 0.01, hem.end.z))
		for f in [0.25, 0.5, 0.75]: # #592: a roda da saia do cós à barra: o tampo da mesa fica à altura do quadril do adulto
			out.append(Vector3(0, lerpf(hem.position.y, hem.end.y, f), lerpf(hem.end.z, a._rig._hem_waist * 0.8 * a._rig._hem.scale.z, f)))
	return out


## #320: caído no chão onde estava: de costas e meio virado de lado (rola no eixo da coluna), uma perna esticada e a outra com o joelho
## dobrado caído para fora. No piso (sem `lie_lift`, sem a cama do NPC): a altura é a das costas encostadas.
static func _fallen(a, rig_on: bool) -> void:
	a._body.basis = Basis(Vector3.BACK, 0.32) * Basis(Vector3.RIGHT, -PI / 2.0)
	a._body.position = Vector3(0, FALLEN_Y, a.LYING_SHIFT - LYING_FEET)
	for i in a._legs.size():
		a._legs[i].position = Vector3(a.LEG_X * (-1 if i == 0 else 1), FALLEN_Y, lying_hip(a))
		a._legs[i].rotation = Vector3(-PI / 2.0, 0.0, 0.08 if i == 0 else 0.0)
	a._legs[1].rotation = Vector3(-PI / 2.0 - 0.55, 0.0, 0.55)
	if rig_on:
		a._rig._knees[1].basis = Basis(Vector3.RIGHT, 1.15)


## #320: ajoelhado: os joelhos no chão (o quadril em `kneel_hip`), as canelas para trás no piso e o tronco inclinado à frente sobre quem caiu.
## De perto o IK do rig leva o tornozelo para trás do quadril (o joelho dobra no chão) e o peito do pé deita no piso (#589: a altura do
## tornozelo sai da malha do sapato com a ponta virada para trás, sem enterrar os dedos); longe a perna inteira aponta para lá.
static func _kneel(a, spec: Dictionary, rig_on: bool) -> void:
	a._body.position.y = kneel_hip(a) - a.hip_y
	a._body.rotation.x = -float(spec.get("recline", 0.0))
	if rig_on:
		a._rig.seat(_ankle_lying(a, KNEEL_TOE), -a.shin + 0.01, KNEEL_TOE)
	else:
		_pivot(a)
		for i in a._legs.size():
			a._legs[i].position.y = kneel_hip(a)
			a._legs[i].rotation.x = acos(clampf(a.thigh / a.hip_y, -1.0, 1.0))


const KNEEL_TOE := 2.5 ## giro do pé ajoelhado (rad): a ponta para trás e para baixo, o peito do pé no chão


## A altura do tornozelo (unidades) para o pé girado `pitch` encostar a parte mais baixa do sapato no chão.
static func _ankle_lying(a, pitch: float) -> float:
	return a._rig._ankle_for(pitch)


## Na banheira: o corpo entra na peça (`forward_m` à frente do lugar do uso), vira ao comprido dela (`turn`), senta no FUNDO MEDIDO dela
## recostado (#589: a pelve no fundo, sem atravessá-lo; a saia dobra sobre ele) e estica as pernas. Tudo no referencial do ator (o mesmo
## para o NPC e o corpo do jogador, que o motor põe no lugar do uso).
static func _tub(a, spec: Dictionary, rig_on: bool) -> void:
	var yaw := deg_to_rad(float(spec.get("turn", 0.0)))
	var k := _k(a)
	var at := Vector3(0, 0, _m(a, float(spec.get("forward_m", 0.0)))) + Basis(Vector3.UP, yaw) * Vector3(0, 0, _m(a, float(spec.get("along_m", 0.0))))
	var floor_u := 0.0
	if not a.use_boxes.is_empty():
		var bottom := UseAnchor.top_under(a.use_boxes, at.x * k - 0.1, at.x * k + 0.1, at.z * k - 0.1, at.z * k + 0.1, 0.3)
		floor_u = maxf(float(bottom.top), 0.0) / k
	var hip := at + Vector3(0, floor_u + PELVIS_LOW, 0)
	var basis := Basis.from_euler(Vector3(-float(spec.get("recline", 0.0)), yaw, 0.0))
	var knees := float(spec.get("knees", 0.0))
	if not a.use_boxes.is_empty(): # #589: o corpo cabe na banheira MEDIDA: dobra mais os joelhos e escorrega ao comprido até pés, costas e
		# nuca ficarem dentro das paredes (o adulto alto numa banheira curta encolhe as pernas, não as passa pela louça)
		var fit := _tub_fit(a, hip, basis, yaw, knees, k, rig_on)
		hip = fit[0]
		knees = fit[1]
	a._body.basis = basis
	a._body.position = hip - basis * Vector3(0, a.hip_y, 0)
	if rig_on:
		a._rig.drape_floor = floor_u
	for i in a._legs.size():
		a._legs[i].position = hip + Basis(Vector3.UP, yaw) * Vector3(a.LEG_X * (-1 if i == 0 else 1), 0, 0)
		a._legs[i].rotation = Vector3(-PI / 2.0 - knees, yaw, 0.0) # joelhos para cima: o corpo cabe na banheira
		if rig_on: # #592: o joelho dobra e o pé volta ao fundo (a perna esticada para cima saía da água)
			a._rig._knees[i].basis = Basis(Vector3.RIGHT, knees + _shin_down(a, knees))


## [quadril, joelhos] em que pés, costas e nuca ficam longe das paredes da banheira; sem encaixe, o mais perto disso (o de menos pontos dentro).
static func _tub_fit(a, hip: Vector3, basis: Basis, yaw: float, knees0: float, k: float, bent: bool) -> Array:
	var head_y: float = a._head.position.y - a.hip_y
	var torso: AABB = a._torso.transform * a._torso.mesh.get_aabb()
	var best := [hip, knees0]
	var best_bad := 99
	var knees := knees0
	while knees <= 1.31:
		var legs := Basis(Vector3.UP, yaw) * Basis(Vector3.RIGHT, -PI / 2.0 - knees)
		var along := Vector3((legs * Vector3(0, -1, 0)).x, 0, (legs * Vector3(0, -1, 0)).z).normalized()
		for n in 41:
			var slide := (0.005 * float((n + 1) / 2) * (1.0 if n % 2 == 1 else -1.0)) / k # 0, +0,5 cm, -0,5 cm, ...
			var at := hip + along * slide
			var knee := at + legs * Vector3(0, -a.thigh, 0)
			var lower := legs * Basis(Vector3.RIGHT, knees + _shin_down(a, knees)) if bent else legs
			var ankle := knee + lower * Vector3(0, -a.shin, 0)
			var points := [ankle + lower * Vector3(0, 0, 0.13), ankle + lower * Vector3(0, -0.03, 0.04), ankle, at + basis * Vector3(0, head_y, -0.13),
				at + basis * Vector3(0, torso.get_center().y - a.hip_y, torso.position.z)]
			for f in [0.3, 0.6, 1.0]: # a perna inteira (a canela não atravessa a parede com o pé já do lado de fora)
				points.append(at.lerp(knee, f))
				points.append(knee.lerp(ankle, f))
			var bad := 0
			for p in points:
				if UseAnchor.inside_hard(a.use_boxes, p * k, UseAnchor.CLEAR_M):
					bad += 1
			if bad < best_bad:
				best_bad = bad
				best = [at, knees]
			if bad == 0:
				return best
		knees += 0.1
	return best


## #592: na banheira estreita, o ombro do adulto fica à altura da borda e em cima dela: os braços descansam ao comprido dela (dobrados para
## dentro o cotovelo entrava na louça), a mão direita erguendo-se de leve com a água. Vazio para quem tem o ombro abaixo da borda (a criança).
const RIM_ARM := 0.06 ## do meio do braço à louça (unidades)
const RIM_NEAR_M := 0.1 ## a borda sob o ombro ou a um palmo dele
static func _arms_on_rim(a, yaw: float, splash: float) -> Array:
	var k := _k(a)
	var out: Array = []
	for i in 2:
		var shoulder: Vector3 = a._body.transform * a._arms[i].position
		var at := shoulder * k
		var rim := UseAnchor.top_under(a.use_boxes, at.x - RIM_NEAR_M, at.x + RIM_NEAR_M, at.z - RIM_NEAR_M, at.z + RIM_NEAR_M, 0.9)
		if float(rim.top) <= 0.2 or at.y < float(rim.top):
			return []
		var hand := shoulder + Basis(Vector3.UP, yaw) * Vector3(0.02 * (-1.0 if i == 0 else 1.0), 0, Pose.UPPER_ARM + Pose.FOREARM + 0.024)
		hand.y = maxf(shoulder.y, float(rim.top) / k + RIM_ARM) + (0.03 * maxf(splash, 0.0) if i == 1 else 0.0)
		out.append(hand)
	return out


## Na banheira, o quanto a canela desce da horizontal para o pé voltar à altura do quadril com a coxa erguida `knees` rad.
static func _shin_down(a, knees: float) -> float:
	return asin(clampf(a.thigh * sin(knees) / a.shin, -1.0, 1.0))


## 0..1..0 em `period` s: sobe e segura por `hold` do ciclo (a garfada, o gole, a página).
static func _cycle(t: float, period: float, hold: float) -> float:
	var u := fposmod(t / period, 1.0)
	return Pose.plateau(clampf(u / maxf(hold, 0.01), 0.0, 1.0)) if u < hold else 0.0


## Da mão no prato à boca (`k` 0..1): a boca no referencial do ator como o tronco estará no fim do quadro.
static func _plate_to_mouth(a, plate: Vector3, k: float, rig_on: bool) -> Vector3:
	var xf: Transform3D = a._body.transform
	if rig_on: # o rig ainda gira a coluna no quadril: a boca é a de depois disso
		var pivot := Vector3(0, a.hip_y, 0)
		xf.origin += pivot - Basis(Vector3.RIGHT, a._body.rotation.x) * pivot
	return plate.lerp(xf * Vector3(0.035, 0.93, 0.115), k)


const HAND_SKIN_M := 0.03 ## #589: do alvo da mão (o meio da palma) à pele: a mão pousada fica a isto da face da peça


static func _both(a, center: Vector3, apart: float, rig_on: bool, w: float) -> void:
	_hand(a, 0, center + Vector3(-apart, 0, 0), rig_on, w)
	_hand(a, 1, center + Vector3(apart, 0, 0), rig_on, w)


## A mão `i` (0 esquerda, 1 direita) no alvo (referencial do ator): longe o braço inteiro aponta para lá; de perto o IK do rig a leva.
## `wiggle`: o movimento da mão sobre o ponto em que ela pousa (a tecla batida, a chave girada), somado depois de a pousar na superfície
## da peça (#589: dentro da pele da peça o vaivém seria achatado na face e a mão pararia).
static func _hand(a, i: int, target: Vector3, rig_on: bool, w: float, wiggle: Vector3 = Vector3.ZERO) -> void:
	if not a.use_boxes.is_empty(): # #589: a mão encosta na superfície da peça (a porta da geladeira, o tampo), não entra nela; e o braço que
		# cruzaria a peça no caminho (a criança diante do fogão mais alto que o ombro) para a mão onde o braço a encontra
		var k := _k(a)
		var shoulder: Vector3 = (a._body.transform * a._arms[i].position) * k
		var on := UseAnchor.above_tops(a.use_boxes, UseAnchor.onto_surface(a.use_boxes, target * k, HAND_SKIN_M), HAND_SKIN_M * 3.5)
		target = UseAnchor.reach(a.use_boxes, shoulder, on, HAND_SKIN_M * 2.5) / k
	_aim_hand(a, i, target + wiggle, rig_on, w)


static func _aim_hand(a, i: int, target: Vector3, rig_on: bool, w: float) -> void:
	var arm: Node3D = a._arms[i]
	var xf: Transform3D = a._body.transform
	var d: Vector3 = xf.basis.inverse() * (target - xf * arm.position)
	if d.length() > 0.001:
		d = d.normalized()
		var aim := Vector3(atan2(-d.z, -d.y), 0.0, asin(clampf(d.x, -1.0, 1.0)))
		arm.rotation = arm.rotation.lerp(aim, w)
	if rig_on:
		a._rig._aim(i, target, w)
