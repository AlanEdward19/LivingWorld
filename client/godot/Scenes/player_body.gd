extends RefCounted
## #229: controlador cinemático local do corpo do jogador (células, plano x/z). Só prevê: o motor valida cada passo.
## Aceleração e freio suaves, deslize em paredes, desvio macio de pessoas (desacelera e desliza, nunca bloqueia), degraus baixos pisados por cima e
## reconciliação com a posição do motor sem trancos. Só conhece a vizinhança (set_neighborhood); custo por quadro
## ~ obstáculos ao redor, nunca por NPC da cidade.

const ACCEL_TIME := 0.12 ## s para chegar à velocidade do motor (parado → andando)
const BRAKE_TIME := 0.08 ## s para parar ao soltar a tecla
const RADIUS := 0.2 ## células (0,3 m com 1,5 m por célula)
const PERSON_RADIUS := 0.2
const PERSON_SOFT := 0.35 ## fração da sobreposição com uma pessoa desviada (de lado) por sub-passo
const CROWD_DRAG := 0.1 ## #228: perda de velocidade por pessoa encostada; gente nunca bloqueia: o piso abaixo vale em qualquer multidão
const CROWD_FLOOR := 0.5 ## fração mínima da velocidade que a multidão deixa
const STEP_HEIGHT := 0.3 ## altura (mundo) até a qual um obstáculo é degrau e não parede
const SNAP_DISTANCE := 2.0 ## células: erro maior que isto vira salto (teleporte do motor, erro grande)
const LEAD_ALLOWANCE := 0.35 ## s de dianteira sobre o motor que são latência normal, não erro
const CONVERGE_RATE := 10.0 ## 1/s: quão rápido o erro fora da tolerância é absorvido
const CHUNK := 0.25 ## #248: células por trecho do passo (o mesmo do motor: PlayerWalk.Advance)
const CORRECT_SHARE := 0.25 ## #660: fração do passo do quadro que a correção pode somar enquanto o corpo anda
const CORRECT_FAR := 0.35 ## #660: células de erro a partir das quais a correção não espera (o corpo longe do motor importa mais que o passo parelho)
const HITCH_S := 1.5 ## #1361: um quadro longo deixa o motor até tantos segundos de corrida à frente: a tela o alcança aos poucos, sem salto
const HITCH_SHARE := 0.3 ## e a correção, para qualquer lado, não passa desta fração do passo do quadro
const FRAME_MOST_S := 0.05 ## s: o mais que um quadro travado faz o corpo andar de uma vez
const FRAME_ODD := 2.0 ## travado é o que passa de tantas vezes os quadros de agora: a 10 por segundo todo quadro é longo, e cortá-los deixava a tela cada vez mais atrás do motor
var _frame_s := 0.0 ## quanto duram os quadros de agora
var _frame_most := FRAME_MOST_S
const HITCH_LASTS := 2.0 ## s depois dele em que isso vale
var _hitch_left := 0.0
const DEADBAND := 0.01 ## #248: células de erro que não vale corrigir

## #1361: muito acima de uma pessoa, um tique do motor vale quase um metro: a pose que cai entre dois tiques não é erro, e segurar o corpo por ela fazia a corrida
## engasgar. Entre estas duas velocidades (células por segundo de tela) a correção passa a só empurrar para a frente, e quase nada para trás.
const SWIFT_FROM := 3.0
const SWIFT_FULL := 4.5
const SWIFT_SLACK_S := 0.06 ## s de corrida que a pose pode errar ao longo do rumo
const SWIFT_FAR_S := 0.25 ## s de corrida a partir dos quais é erro de verdade
const SWIFT_BACK := 0.007 ## fração do passo do quadro que a correção pode tirar
const SWIFT_TURN := 0.12 ## 1/s
const SWIFT_CLEAR := 0.36 ## células entre o centro de quem corre e a parede à frente: onde o motor o põe ao começar a subi-la
const SWIFT_AHEAD := 0.016 ## e a que pode somar: mais que isto se via como um arranco e uma freada

var pos := Vector2.INF
var velocity := Vector2.ZERO
var radius := RADIUS
var step_height := STEP_HEIGHT
var walls: Array[Rect2] = [] ## paredes sólidas (células, absolutas) da vizinhança
var people: Array[Vector2] = [] ## quem está ao redor (posição fina), sem o próprio corpo
var furniture: Array[Rect2] = [] ## #538: a planta dos móveis ao redor (células, absolutas): o rumo não entra neles (`steer`)
const FURNITURE_RADIUS := 0.16 ## #538: células (0,24 m) do centro do corpo à borda do móvel: meia largura dos ombros com o braço
var _boost := 0.0 ## #1361: quanto a correção muda agora a velocidade de quem vai depressa (fração): cresce e some aos poucos
var _correction := Vector2.ZERO ## erro pendente a absorver aos poucos
const CARRY_S := 0.15 ## #660: o intervalo entre poses do motor antes de haver um medido (e o teto CARRY_MAX_S quando elas rareiam)
const CARRY_MAX_S := 0.5
const CARRY_SLACK := 1.25 ## folga: a pose que atrasa um quadro não faz o corpo parar à espera
var _carry_left := 0.0 ## #660: segundos em que o resto do trecho até a pose do motor é andado no passo dele (0 = correção exponencial)
var _carry_gap := CARRY_S
const CARRY_WINDOW_S := 1.6 ## #1076: s de poses de que se tira o passo do motor
const CARRY_HURRY := 1.12 ## ... e quanto mais depressa que ele o corpo anda para alcançar a pose
var _carry_log := PackedVector4Array() ## (x, y, quando chegou, chão coberto até ela)
var _carry_path := 0.0
var _carry_clock := 0.0
var _carry_age := INF ## #660: segundos de tela desde a última pose que levou o corpo
## #248: com a máscara do motor (`GroundGrid`) o passo segue as MESMAS regras do motor (parede, porta, canto, borda e célula cheia de gente),
## sem aceleração própria nem paredes finas: o corpo anda onde o motor anda e a reconciliação é só latência. Sem máscara, o controle antigo.
var ground = null
var crowd := {} ## Vector2i (célula) -> quantas pessoas, ao redor


## Troca a vizinhança: `obstacles` = [[Rect2, topo]]; o que não passa de step_height é degrau e não bloqueia.
func set_neighborhood(obstacles: Array, around: Array) -> void:
	walls.clear()
	for entry in obstacles:
		if float(entry[1]) > step_height:
			walls.append(entry[0])
	people.clear()
	crowd.clear()
	for p in around:
		people.append(p)
		var cell := Vector2i(floori(p.x), floori(p.y))
		crowd[cell] = int(crowd.get(cell, 0)) + 1


## #538: o rumo `direction` sem a parte que entra num móvel a menos de FURNITURE_RADIUS + `lead` células (desliza pela borda; de frente,
## para). Quem já está dentro da planta (levantou da cadeira à mesa) sai livre. O mesmo rumo vai ao motor: o corpo de lá não entra na peça.
func steer(direction: Vector2, lead: float) -> Vector2:
	if direction == Vector2.ZERO or pos == Vector2.INF or furniture.is_empty():
		return direction
	var d := direction
	for _pass in 2: # duas passadas: o canto entre dois móveis
		for rect in furniture:
			if rect.has_point(pos):
				continue
			var nearest := Vector2(clampf(pos.x, rect.position.x, rect.end.x), clampf(pos.y, rect.position.y, rect.end.y))
			var away := pos - nearest
			var gap := away.length()
			if gap >= FURNITURE_RADIUS + lead or gap < 0.00001:
				continue
			var normal := away / gap
			var into := d.dot(normal)
			if into < 0.0:
				d -= normal * into
	return d.normalized() if d.length() > 0.25 else Vector2.ZERO


func place(at: Vector2) -> void:
	pos = at
	velocity = Vector2.ZERO
	_correction = Vector2.ZERO
	_carry_left = 0.0


## Ainda se move (freando ou absorvendo um erro do motor)?
func settling() -> bool:
	return velocity.length_squared() > 0.000001 or _correction.length_squared() > 0.000001


func stop() -> void:
	velocity = Vector2.ZERO


## O motor leva o corpo agora (a ida por ordem)?
func carried() -> bool:
	return _carry_age < CARRY_MAX_S


## Passou um quadro, com o corpo andando ou não: o que é longo depende de quanto duram os outros.
func saw_frame(delta: float) -> void:
	_frame_most = maxf(FRAME_MOST_S, _frame_s * FRAME_ODD)
	_frame_s = lerpf(_frame_s, minf(delta, _frame_most), 0.5)


## Um quadro: `direction` (unitária ou zero) na `speed` (células/s do motor). Devolve a posição.
func advance(direction: Vector2, speed: float, delta: float) -> Vector2:
	if pos == Vector2.INF or delta <= 0.0:
		return pos
	if speed > SWIFT_FROM: # o quadro que travou não vira salto
		_hitch_left = HITCH_LASTS if delta > _frame_most else maxf(0.0, _hitch_left - delta)
		delta = minf(delta, _frame_most)
	if ground != null and ground.is_valid():
		return _advance_on_ground(direction, speed, delta)
	var rate: float
	if direction == Vector2.ZERO:
		rate = maxf(velocity.length(), 0.5) / BRAKE_TIME
	else:
		rate = maxf(speed, 0.5) / ACCEL_TIME
	velocity = velocity.move_toward(direction * speed, rate * delta)
	var nudge := _absorb(delta, speed if direction != Vector2.ZERO else 0.0)
	var move := velocity * delta * _crowd_factor() + nudge
	var pieces := maxi(1, ceili(move.length() / (radius * 0.5)))
	for i in pieces:
		pos += move / float(pieces)
		_resolve()
	return pos


## O pedaço da correção deste quadro: exponencial, ou parelho enquanto o motor leva o corpo (`carry_to`).
## #660: andando, a correção pequena nunca soma mais que CORRECT_SHARE do passo do quadro: a pose que chegava com 0,2 m de erro dava um quadro a 3,6 m/s.
func _absorb(delta: float, speed := 0.0) -> Vector2:
	_carry_age += delta
	_carry_clock += delta
	var share := 1.0 - exp(-CONVERGE_RATE * delta)
	if _carry_left > 0.0:
		share = minf(1.0, delta / _carry_left)
		_carry_left = maxf(0.0, _carry_left - delta)
	var nudge := _correction * share
	if speed > 0.0 and _carry_left <= 0.0 and share < 1.0 and _correction.length() < CORRECT_FAR:
		nudge = nudge.limit_length(speed * delta * CORRECT_SHARE)
	var swift := smoothstep(SWIFT_FROM, SWIFT_FULL, speed)
	var late := _hitch_left > 0.0 and _hitch_left < HITCH_LASTS and nudge.dot(velocity) > 0.0 # ficou para trás num quadro travado: alcança já nos seguintes, e não só ao parar
	if swift > 0.0 and not late and _carry_left <= 0.0 and velocity.length_squared() > 0.0001 and _correction.length() < speed * SWIFT_FAR_S:
		var way := velocity.normalized()
		var along := nudge.dot(way)
		_boost = move_toward(_boost, clampf(along / (speed * delta), -SWIFT_BACK, SWIFT_AHEAD), SWIFT_TURN * delta)
		nudge += way * (lerpf(along, _boost * speed * delta, swift) - along)
	else:
		_boost = 0.0
		if swift > 0.0 and _carry_left <= 0.0 and _hitch_left > 0.0:
			nudge = nudge.limit_length(lerpf(nudge.length(), speed * delta * HITCH_SHARE, swift))
	_correction -= nudge
	return nudge


func _resolve() -> void:
	for pass_index in 2: # duas passadas: o canto entre duas paredes
		for wall in walls:
			var nearest := Vector2(clampf(pos.x, wall.position.x, wall.end.x), clampf(pos.y, wall.position.y, wall.end.y))
			var away := pos - nearest
			var distance := away.length()
			if distance >= radius:
				continue
			var normal: Vector2
			if distance > 0.0001:
				normal = away / distance
				pos = nearest + normal * radius
			else: # o centro entrou na parede: sai pelo lado mais raso
				var to_left := pos.x - wall.position.x
				var to_right := wall.end.x - pos.x
				var to_top := pos.y - wall.position.y
				var to_bottom := wall.end.y - pos.y
				var shallow := minf(minf(to_left, to_right), minf(to_top, to_bottom))
				if shallow == to_left:
					normal = Vector2.LEFT
				elif shallow == to_right:
					normal = Vector2.RIGHT
				elif shallow == to_top:
					normal = Vector2.UP
				else:
					normal = Vector2.DOWN
				pos = nearest + normal * (shallow + radius)
			var into := velocity.dot(normal)
			if into < 0.0:
				velocity -= normal * into # desliza ao longo da parede
	var reach := radius + PERSON_RADIUS
	var heading := velocity.normalized() if velocity.length_squared() > 0.0001 else Vector2.ZERO
	for other in people:
		var apart := pos - other
		var gap := apart.length()
		if gap >= reach:
			continue
		var direction := apart / gap if gap > 0.0001 else Vector2.RIGHT
		if heading != Vector2.ZERO:
			# #228: as pessoas abrem passagem: o jogador desvia de lado (deslizando entre elas), nunca é empurrado para trás
			var side := direction - heading * direction.dot(heading)
			if side.length_squared() < 0.01: # a pessoa está de frente: escolhe o lado por uma regra fixa (determinística)
				side = Vector2(-heading.y, heading.x)
			direction = side.normalized()
		pos += direction * (reach - gap) * PERSON_SOFT


## #228: quanto da velocidade a gente encostada deixa (desacelera, nunca bloqueia): CROWD_FLOOR a 1.
func _crowd_factor() -> float:
	var touching := 0
	var reach := radius + PERSON_RADIUS
	for other in people:
		if pos.distance_squared_to(other) < reach * reach:
			touching += 1
	return maxf(CROWD_FLOOR, 1.0 - CROWD_DRAG * float(touching))


## A pose do motor chegou. Erro pequeno ao longo do rumo é latência (o corpo está à frente) e fica; o resto converge aos poucos.
func reconcile(server: Vector2) -> void:
	if pos == Vector2.INF or pos.distance_to(server) > SNAP_DISTANCE:
		place(server)
		return
	var error := server - pos
	var speed := velocity.length()
	if speed > 0.05:
		var forward := velocity / speed
		var along := error.dot(forward)
		var lead := speed * LEAD_ALLOWANCE
		error -= forward * clampf(along, -lead, 0.0)
	_correction = error


## #248: um quadro pelas regras do motor: velocidade cheia no rumo (o motor não acelera), passo por trechos, a máscara decide cada troca de célula.
func _advance_on_ground(direction: Vector2, speed: float, delta: float) -> Vector2:
	var nudge := _absorb(delta, speed if direction != Vector2.ZERO else 0.0)
	var start := pos
	if direction != Vector2.ZERO and speed > 0.0:
		pos = walk_through(pos, direction, speed * delta)
		if speed > SWIFT_FROM:
			pos = _clear_of_walls(start, pos)
	velocity = (pos - start) / delta
	if nudge.length_squared() > 0.0:
		var walked := pos
		pos = walk_through(pos, nudge.normalized(), nudge.length())
		if speed > SWIFT_FROM:
			pos = _clear_of_walls(walked, pos)
	return pos


## #1361: a célula em que se pode estar vai até a parede, e de perto dela o corpo entrava pela casa num quadro e voltava no outro. Quem corre depressa para onde cabe.
func _clear_of_walls(from: Vector2, to: Vector2) -> Vector2:
	var cell := Vector2i(floori(to.x), floori(to.y))
	if to.x > from.x and not ground.can_step(cell, cell + Vector2i.RIGHT):
		to.x = maxf(from.x, minf(to.x, cell.x + 1.0 - SWIFT_CLEAR))
	elif to.x < from.x and not ground.can_step(cell, cell + Vector2i.LEFT):
		to.x = minf(from.x, maxf(to.x, cell.x + SWIFT_CLEAR))
	if to.y > from.y and not ground.can_step(cell, cell + Vector2i.DOWN):
		to.y = maxf(from.y, minf(to.y, cell.y + 1.0 - SWIFT_CLEAR))
	elif to.y < from.y and not ground.can_step(cell, cell + Vector2i.UP):
		to.y = minf(from.y, maxf(to.y, cell.y + SWIFT_CLEAR))
	return to


## #248: anda `distance` células de `from` no rumo unitário `heading`, como o motor: trechos de no máximo CHUNK; em cada um tenta o passo
## inteiro e, barrado, desliza pelo eixo livre; barrado nos dois, para onde está. Pura (não mexe no corpo).
func walk_through(from: Vector2, heading: Vector2, distance: float) -> Vector2:
	var at := from
	var walked := 0.0
	while walked < distance - 0.000001:
		var chunk := minf(CHUNK, distance - walked)
		var target := Vector2(at.x + chunk * heading.x, at.y + chunk * heading.y)
		var next := _try_enter(at, target)
		if next == Vector2.INF:
			next = _try_enter(at, Vector2(target.x, at.y))
		if next == Vector2.INF:
			next = _try_enter(at, Vector2(at.x, target.y))
		if next == Vector2.INF:
			break
		at = next
		walked += chunk
	return at


## Vai a `to` se a célula de lá é a mesma ou se o chão (e a célula cheia) deixa passar; senão INF.
func _try_enter(from: Vector2, to: Vector2) -> Vector2:
	if to == from:
		return Vector2.INF
	var a := Vector2i(floori(from.x), floori(from.y))
	var b := Vector2i(floori(to.x), floori(to.y))
	if a != b:
		if not ground.can_step(a, b):
			return Vector2.INF
		var here := int(crowd.get(b, 0))
		if here > 0 and here >= ground.crowd_limit:
			return Vector2.INF
	return to


## #248: onde o motor estará depois de `segments` ([[rumo unitário, células/s, segundos], ...]) partindo de `from`, pela mesma regra do chão.
func replay(from: Vector2, segments: Array) -> Vector2:
	var at := from
	if ground == null or not ground.is_valid():
		return at
	for segment in segments:
		var heading: Vector2 = segment[0]
		if heading != Vector2.ZERO and float(segment[2]) > 0.0:
			at = walk_through(at, heading, float(segment[1]) * float(segment[2]))
	return at


## #248: `target` é onde o motor deve estar AGORA (pose dele mais o que ele ainda não viu, reaplicado): o corpo converge a isso aos poucos;
## erro grande salta (teleporte do motor).
func reconcile_to(target: Vector2) -> void:
	var fast := velocity.length() if ground != null else 0.0
	if pos == Vector2.INF or pos.distance_to(target) > maxf(SNAP_DISTANCE, fast * (HITCH_S if _hitch_left > 0.0 else SWIFT_FAR_S * 1.5)):
		place(target)
		return
	var error := target - pos
	if fast > SWIFT_FROM:
		var way := velocity / fast
		var slack := fast * SWIFT_SLACK_S * smoothstep(SWIFT_FROM, SWIFT_FULL, fast)
		var along := error.dot(way)
		error -= way * clampf(along, -slack, 0.0 if _hitch_left > 0.0 else slack)
	_correction = error if error.length() > DEADBAND else Vector2.ZERO
	_carry_left = 0.0


const SETTLE_PACE := 2.0 ## células/s: o passo de uma pessoa
const SETTLE_MOST := 12.0 ## células: mais longe que isto não é o resto de uma freada


## #1361: o corpo parou fora do lugar em que o motor o tem: vai até lá andando. Verdadeiro = já está lá.
func settle_to(target: Vector2) -> bool:
	var left := pos.distance_to(target)
	if left <= DEADBAND or left > SETTLE_MOST:
		place(target)
		return true
	_correction = target - pos
	_carry_left = left / SETTLE_PACE
	return false


## #660: o motor leva o corpo pela rota (clique para ir) e manda uma pose a cada poucos quadros: o trecho até ela é andado parelho no tempo
## entre duas poses. Pela correção exponencial cada pose dava um arranco de até 4 m/s num quadro e o corpo quase parava até a seguinte.
func carry_to(target: Vector2) -> void:
	var gap := CARRY_S if _carry_age > CARRY_MAX_S else _carry_age
	_carry_age = 0.0
	reconcile_to(target)
	if _correction != Vector2.ZERO:
		_carry_left = maxf(gap, _carry_gap) * CARRY_SLACK # o maior dos dois últimos intervalos: a cadência oscila
		var pace := _carried_pace(target)
		if pace > 0.0 and _correction.length() < maxf(CORRECT_FAR, pace * CARRY_MAX_S):
			_carry_left = maxf(_carry_left, _correction.length() / (pace * CARRY_HURRY))
	_carry_gap = gap


## #1076: o passo (células/s) em que o motor leva o corpo, pelas poses do último segundo e pouco; 0 = ainda não se sabe. A pose que atrasa e a que
## chega logo atrás dela trazem dois passos de uma vez: medido só pelo intervalo entre as duas, o corpo os andava no tempo de um.
func _carried_pace(target: Vector2) -> float:
	if _carry_log.is_empty() or _carry_clock - _carry_log[-1].z > CARRY_MAX_S:
		_carry_log.clear()
		_carry_path = 0.0
	else:
		_carry_path += target.distance_to(Vector2(_carry_log[-1].x, _carry_log[-1].y))
	_carry_log.append(Vector4(target.x, target.y, _carry_clock, _carry_path))
	while _carry_log.size() > 2 and _carry_clock - _carry_log[1].z >= CARRY_WINDOW_S:
		_carry_log.remove_at(0)
	var span := _carry_clock - _carry_log[0].z
	return (_carry_path - _carry_log[0].w) / (span + CARRY_S * 0.5) # a primeira pode ter chegado tarde: com poucas, melhor devagar que depressa
