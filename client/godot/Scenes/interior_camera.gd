extends RefCounted
## #250: o enquadramento da câmera do jogador DENTRO da casa (estilo The Sims): a câmera sobe e olha o cômodo em diagonal, de cima das
## paredes, e o que ficar entre ela e o corpo (parede, móvel) vira translúcido (`interior_view.gd`). Tudo deriva do tamanho real da
## planta que o motor mandou (a caixa do andar); estes são os únicos parâmetros do cliente.

const Grid := preload("res://Scenes/grid.gd")

const PITCH_SMALL := deg_to_rad(-56.0) ## inclinação do olhar em cômodo pequeno: mais a prumo (a vista passa por cima da parede de perto)
const PITCH_LARGE := deg_to_rad(-40.0) ## e em cômodo grande (taverna): mais baixa e mais perto do chão, vê-se o salão inteiro
const PITCH_MIN := deg_to_rad(-64.0) ## o mouse ajusta a inclinação dentro desta faixa
const PITCH_MAX := deg_to_rad(-24.0)
const SMALL_SPAN_M := 4.5 ## lado da planta (m) até o qual vale PITCH_SMALL
const LARGE_SPAN_M := 12.0 ## e a partir do qual vale PITCH_LARGE
const FILL := 0.92 ## fração do campo de visão que o lado maior da planta ocupa (define a distância)
const FOV_DEG := 70.0
const ASPECT := 1.6 ## proporção da tela que o enquadramento garante (a de 16:10; as mais largas só ganham sobra)
const CAP_RATIO := 2.2 ## o braço nunca passa disto vezes o braço da 3ª pessoa de rua
const ROOM_PAD_M := 0.5 ## #268: folga em volta do cômodo enquadrado (vê-se um pouco do que há nas portas)
const CLEARANCE_M := 1.2 ## folga da câmera acima do topo das paredes
const CLEARANCE_NARROW_M := 2.4 ## #517: e no cômodo de até NARROW_M no lado menor, numa casa de vários
const NARROW_M := 3.2
const MIN_SIN := 0.35 ## seno mínimo da inclinação (evita braço infinito com o olhar quase horizontal)
const OUTSIDE_MARGIN_M := 2.2 ## #267: a câmera pode passar da parede da casa até esta folga (ela está acima das paredes cortadas); mais que isso é "de fora e de lado"


## #268: o cômodo do corpo (planta do motor, `rooms`): a caixa do cômodo que contém o olho (x, z) ou, na porta/soleira, a do mais perto. `entry[5]`
## são as caixas dos cômodos do andar; sem cômodos (mundo sem planta de dentro) vale a caixa do andar inteiro.
static func focus(eye: Vector3, entry: Array) -> AABB:
	var best: AABB = entry[1]
	if eye == Vector3.INF or entry.size() < 6 or not (entry[5] is Array) or (entry[5] as Array).is_empty():
		return best
	var near := INF
	for room: AABB in entry[5]:
		var gap := Vector2(maxf(maxf(room.position.x - eye.x, eye.x - room.end.x), 0.0), maxf(maxf(room.position.z - eye.z, eye.z - room.end.z), 0.0)).length()
		if gap < near:
			near = gap
			best = room
	return best


## Lado do quadrado centrado no corpo que cobre o cômodo inteiro (o corpo no centro da tela: o canto mais longe manda); sem corpo, o lado maior da caixa.
static func span(entry: Array, eye: Vector3 = Vector3.INF) -> float:
	var box := focus(eye, entry)
	if eye == Vector3.INF:
		return maxf(box.size.x, box.size.z)
	var reach := maxf(maxf(absf(box.position.x - eye.x), absf(box.end.x - eye.x)), maxf(absf(box.position.z - eye.z), absf(box.end.z - eye.z)))
	return maxf(reach * 2.0, maxf(box.size.x, box.size.z)) + Grid.units(ROOM_PAD_M) * 2.0


## Inclinação do olhar ao entrar: cômodo pequeno olha mais para baixo, grande mais de frente.
static func default_pitch(entry: Array, eye: Vector3 = Vector3.INF) -> float:
	var box := focus(eye, entry) # #268: pelo tamanho do cômodo do corpo, não pelo alcance até o canto
	var meters := maxf(box.size.x, box.size.z) * Grid.cell_meters
	return lerpf(PITCH_SMALL, PITCH_LARGE, smoothstep(SMALL_SPAN_M, LARGE_SPAN_M, meters))


## Distância até a câmera (unidades): a que enquadra a planta (FILL do campo de visão) e passa por cima do topo das paredes com folga.
## `zoom` multiplica (rodinha: 0,4 a 1,8); `third_arm` é o braço de rua, que dá o teto.
## `limit` (#665): o braço que a conversa aceita antes do zoom (`CameraRig._solve_talk`); por cima das paredes ele passa sempre.
static func arm_for(eye: Vector3, pitch: float, entry: Array, zoom: float, third_arm: float, back: Vector3 = Vector3.ZERO, limit: float = INF) -> float:
	var box: AABB = entry[1]
	var down := maxf(sin(-pitch), MIN_SIN)
	var fit := span(entry, eye) * FILL * 0.5 / tan(deg_to_rad(FOV_DEG) * 0.5)
	if back != Vector3.ZERO and eye != Vector3.INF:
		fit = fit_arm(eye, back, focus(eye, entry))
	var over := (box.end.y + Grid.units(clearance_m(eye, entry) if is_inf(limit) else TALK_CLEARANCE_M) - eye.y) / down
	return minf(maxf(minf(fit, limit), over), third_arm * CAP_RATIO) * zoom # #268: o teto vale antes do zoom (a rodinha sempre aproxima)


## #517: a folga acima do topo das paredes (m): no cômodo raso de casa com vários cômodos a parede do fundo está logo atrás do corpo e, com a câmera
## baixa, tapava um terço da tela; dali a câmera sobe.
static func clearance_m(eye: Vector3, entry: Array) -> float:
	if eye == Vector3.INF or entry.size() < 6 or not (entry[5] is Array) or (entry[5] as Array).size() < 2:
		return CLEARANCE_M
	var box := focus(eye, entry)
	return lerpf(CLEARANCE_NARROW_M, CLEARANCE_M, smoothstep(NARROW_M, SMALL_SPAN_M, minf(box.size.x, box.size.z) * Grid.cell_meters))


## #268: o braço que põe os quatro cantos do chão do cômodo (com a folga `ROOM_PAD_M`) dentro do campo de visão (vertical `FOV_DEG`, tela `ASPECT`, com a sobra
## `FILL`), com a câmera atrás do corpo na direção `back` olhando para ele: o canto de perto (embaixo da tela) manda tanto quanto o de longe.
static func fit_arm(eye: Vector3, back: Vector3, room: AABB) -> float:
	var forward := -back.normalized()
	var right := forward.cross(Vector3.UP).normalized()
	var up := right.cross(forward)
	var tan_v := tan(deg_to_rad(FOV_DEG) * 0.5) * FILL
	var tan_h := tan_v * ASPECT
	var pad := Grid.units(ROOM_PAD_M)
	var need := 0.0
	for corner_x in [room.position.x - pad, room.end.x + pad]:
		for corner_z in [room.position.z - pad, room.end.z + pad]:
			var d := Vector3(corner_x, room.position.y, corner_z) - eye
			var depth_y := absf(d.dot(up)) / tan_v
			var depth_x := absf(d.dot(right)) / tan_h
			need = maxf(need, maxf(depth_y, depth_x) - d.dot(forward))
	return need


## Plano da câmera para o olho `eye` dentro da casa `entry` ([-1, caixa, caixa, painéis, true]): {arm, lift, shoulder, room, indoor, pitch, swing}.
## `others` são as outras entradas (prédios vizinhos): a câmera não entra na casca deles. #453: se o braço teria de encurtar (vizinho colado,
## borda da casa), o braço gira para o lado aberto (`swing`, radianos somados ao giro da câmera) antes de encurtar; `swing_was` é o giro de antes
## (fica do mesmo lado enquanto servir: nada de vaivém).
static func plan(eye: Vector3, back: Vector3, pitch: float, entry: Array, zoom: float, third_arm: float, others: Array, min_arm: float, swing_was: float = 0.0, limit: float = INF) -> Dictionary:
	var arm := arm_for(eye, pitch, entry, zoom, third_arm, back, limit)
	var best := _free_arm(eye, back, arm, entry, others, min_arm)
	var swing := 0.0
	if best < arm * SWING_KEEP:
		var ratio := best / maxf(arm, 0.001)
		for step in SWING_STEPS_DEG:
			var found := false
			for side in ([1.0, -1.0] if swing_was >= 0.0 else [-1.0, 1.0]):
				var turned := Basis(Vector3.UP, deg_to_rad(step) * side) * back
				var want := arm_for(eye, pitch, entry, zoom, third_arm, turned, limit)
				var free := _free_arm(eye, turned, want, entry, others, min_arm)
				if free / maxf(want, 0.001) > ratio + 0.05:
					ratio = free / maxf(want, 0.001)
					best = free
					swing = deg_to_rad(step) * side
					found = ratio >= SWING_KEEP
				if found:
					break
			if found:
				break
	return {"arm": maxf(best, min_arm), "lift": 0.0, "shoulder": 0.0, "room": true, "indoor": true, "pitch": default_pitch(entry, eye), "swing": swing}


const TALK_ARM := 3.0 ## #665: unidades: dali um adulto tem uns 170 px dos 900 da tela com a vista da cena; quem é menor pede mais perto, na proporção
const TALK_CLEARANCE_M := 0.8 ## a câmera da conversa passa mais rente ao topo das paredes: com a criança ela chega mais perto
const TALK_GROW := 1.05 ## o braço de antes do giro da conversa só cresce até isto (o aceite pede 10%)
const TALK_TALL := 0.14 ## altura mínima de cada corpo, em frações da altura da tela (126 px de 900)
const TALK_GAP := 0.03 ## e a folga mínima entre os dois, até a borda da tela e até os painéis (27 px de 900)
const BODY_M := 1.7
const BODY_HALF_M := 0.25


## #665: a câmera `at` mostra os dois corpos (`bodies`: [posição dos pés, escala]) inteiros, separados e fora de `covers` (retângulos da tela)?
static func talk_fits(at: Transform3D, fov_deg: float, screen: Vector2, bodies: Array, covers: Array) -> bool:
	var gap := TALK_GAP * screen.y
	var inside := Rect2(Vector2.ZERO, screen).grow(-gap)
	var rects: Array = []
	for body in bodies:
		var rect := body_on_screen(at, fov_deg, screen, body[0], body[1])
		if rect.size.y < TALK_TALL * screen.y or not inside.encloses(rect) or covers.any(func(cover: Rect2): return cover.grow(gap).intersects(rect)):
			return false
		rects.append(rect)
	return not (rects[0] as Rect2).grow(gap).intersects(rects[1])


## O retângulo na tela da caixa do corpo (pés à cabeça, ombro a ombro) visto de `at`; vazio se algum canto está atrás da câmera.
static func body_on_screen(at: Transform3D, fov_deg: float, screen: Vector2, feet: Vector3, scale: float) -> Rect2:
	var focal := screen.y * 0.5 / tan(deg_to_rad(fov_deg) * 0.5)
	var half := Grid.units(BODY_HALF_M) * scale
	var lo := Vector2(INF, INF)
	var hi := Vector2(-INF, -INF)
	for x in [-half, half]:
		for z in [-half, half]:
			for y in [0.0, Grid.units(BODY_M) * scale]:
				var p := at.affine_inverse() * (feet + Vector3(x, y, z))
				if p.z > -0.05:
					return Rect2()
				var point := screen * 0.5 + Vector2(p.x, -p.y) * (focal / -p.z)
				lo = lo.min(point)
				hi = hi.max(point)
	return Rect2(lo, hi - lo)


const SWING_KEEP := 0.85 ## #453: o braço livre abaixo desta fração do enquadramento faz o braço girar para o lado aberto
const SWING_STEPS_DEG := [30.0, 60.0, 90.0] ## giros tentados, do menor ao maior (primeiro o lado de antes)


## O braço livre na direção `back`: até a casca de um vizinho (com folga) e sem passar da borda da casa (`keep_in_house`).
static func _free_arm(eye: Vector3, back: Vector3, arm: float, entry: Array, others: Array, min_arm: float) -> float:
	var best := arm
	var far := eye + back * arm
	for other in others:
		var shell: AABB = other[2] if other.size() > 2 else other[1]
		if shell.has_point(eye):
			continue
		var hit = shell.intersects_segment(eye, far)
		if hit != null:
			best = minf(best, eye.distance_to(hit) - Grid.units(0.25))
	return keep_in_house(eye, back, best, entry[1], min_arm)


## #267: o braço encurtado até a câmera ficar sobre a casa (a caixa da planta com a folga `OUTSIDE_MARGIN_M`): sem isso, com o olhar de lado, a câmera ia para fora da casa e via
## só a parede ou a fachada. Nunca menor que `min_arm`. Só olha o plano horizontal (a altura já é a do corte das paredes).
static func keep_in_house(eye: Vector3, back: Vector3, arm: float, box: AABB, min_arm: float) -> float:
	var limit := box.grow(Grid.units(OUTSIDE_MARGIN_M))
	var best := arm
	for axis in [0, 2]:
		var direction := back.x if axis == 0 else back.z
		if absf(direction) < 0.001:
			continue
		var start := eye.x if axis == 0 else eye.z
		var low := limit.position.x if axis == 0 else limit.position.z
		var high := low + (limit.size.x if axis == 0 else limit.size.z)
		var bound := high if direction > 0.0 else low
		var reach := (bound - start) / direction
		if reach >= 0.0:
			best = minf(best, reach)
	return maxf(best, min_arm)
